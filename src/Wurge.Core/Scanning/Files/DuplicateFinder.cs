using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Files;

public sealed record DuplicateGroup(string Id, long EachBytes, IReadOnlyList<string> ItemIds, string KeeperId);

/// <summary>Files with identical content: same size, then same ends, then same SHA-256.</summary>
public sealed class DuplicateFinder
{
    const int Edge = 64 * 1024;

    sealed record Candidate(string Id, string Path, long Length, DateTime Written);

    public async Task<IReadOnlyList<DuplicateGroup>> FindAsync(IReadOnlyList<ScanItem> files, CancellationToken ct, Action<string>? reading = null)
    {
        await Task.Yield();
        Func<Candidate, CancellationToken, Task<string?>> Told(Func<Candidate, CancellationToken, Task<string?>> hash) =>
            (c, token) => { reading?.Invoke(c.Path); return hash(c, token); };
        var sameSize = files
            .Where(f => f.Gate == DeletionGate.UserFile && f.Paths.Count == 1)
            .Select(Look).OfType<Candidate>()
            .DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .GroupBy(c => c.Length)
            .Where(g => g.Count() > 1)
            .SelectMany(OnePerFile)
            .ToList();

        var sameEnds = await Narrow(sameSize, c => c.Length.ToString(), Told(EndsHash), ct);
        var identical = await Narrow(sameEnds.SelectMany(g => g).ToList(), c => c.Length.ToString(), Told(FullHash), ct);

        return identical.Select(g =>
            {
                var members = g.OrderBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
                var keeper = DuplicateKeeper.SuggestedKeeperPath(members.Select(m => m.Path));
                return new DuplicateGroup("dup:" + g.Key, members[0].Length, members.Select(m => m.Id).ToList(),
                    members.First(m => m.Path == keeper).Id);
            })
            .OrderByDescending(g => g.EachBytes * (g.ItemIds.Count - 1)).ThenBy(g => g.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Null for anything we must not open: gone, a folder, a link, or only in the cloud.</summary>
    static Candidate? Look(ScanItem item)
    {
        try
        {
            var path = item.Paths[0];
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || PathRules.IsCloudOnly(info.Attributes) || PathRules.IsLink(path, info.Attributes))
                return null;
            return new Candidate(item.Id, info.FullName, info.Length, info.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Hard links are one file under several names: only the best name stays.</summary>
    static IEnumerable<Candidate> OnePerFile(IEnumerable<Candidate> sameSize)
    {
        var byId = sameSize.GroupBy(c => FileId(c.Path) ?? c.Path.ToLowerInvariant()).ToList();
        return byId.Select(g =>
        {
            var best = DuplicateKeeper.SuggestedKeeperPath(g.Select(c => c.Path));
            return g.First(c => c.Path == best);
        });
    }

    static async Task<List<IGrouping<string, Candidate>>> Narrow(
        List<Candidate> candidates, Func<Candidate, string> key, Func<Candidate, CancellationToken, Task<string?>> hash, CancellationToken ct)
    {
        var hashed = new ConcurrentBag<(string Key, Candidate File)>();
        await Parallel.ForEachAsync(candidates, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = ct }, async (c, token) =>
        {
            try
            {
                if (await hash(c, token) is { } h) hashed.Add((key(c) + ":" + h, c));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        });
        return hashed.GroupBy(h => h.Key, h => h.File).Where(g => g.Count() > 1).ToList();
    }

    static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);

    static async Task<string?> EndsHash(Candidate c, CancellationToken ct)
    {
        await using var stream = Open(c.Path);
        var buffer = ArrayPool<byte>.Shared.Rent(Edge * 2);
        try
        {
            var head = (int)Math.Min(Edge, c.Length);
            await stream.ReadExactlyAsync(buffer.AsMemory(0, head), ct);
            var tail = (int)Math.Min(Edge, c.Length - head);
            stream.Seek(-tail, SeekOrigin.End);
            await stream.ReadExactlyAsync(buffer.AsMemory(head, tail), ct);
            return Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, head + tail)));
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    static async Task<string?> FullHash(Candidate c, CancellationToken ct)
    {
        await using var stream = Open(c.Path);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            int read;
            long total = 0;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                sha.AppendData(buffer, 0, read);
                total += read;
            }
            // A file that changed while we read it proves nothing.
            if (total != c.Length || File.GetLastWriteTimeUtc(c.Path) != c.Written) return null;
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileIdInfo { public ulong Volume; public ulong Low; public ulong High; }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out FileIdInfo info, int size);

    static string? FileId(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandleEx(handle, 18, out var id, Marshal.SizeOf<FileIdInfo>())
                ? $"{id.Volume:x}:{id.High:x}:{id.Low:x}" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
