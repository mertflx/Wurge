using System.IO.Enumeration;

namespace Wurge.Core.Util;

public readonly record struct FolderSize(long Bytes, long Files, DateTime? NewestWrite, bool Incomplete);

/// <summary>Adds up a folder without following links or counting cloud-only files.</summary>
public static class FolderSizer
{
    static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = 0, ReturnSpecialDirectories = false,
    };

    readonly record struct Entry(string Path, bool IsDirectory, bool IsReparse, long Length, DateTime Write, FileAttributes Attributes);

    static IEnumerable<Entry> Read(string folder) => new FileSystemEnumerable<Entry>(folder,
        (ref FileSystemEntry e) => new Entry(e.IsDirectory ? e.ToFullPath() : "", e.IsDirectory,
            (e.Attributes & FileAttributes.ReparsePoint) != 0, e.Length, e.LastWriteTimeUtc.LocalDateTime, e.Attributes), Options);

    /// <summary>Size of a file or folder. Missing paths are 0.</summary>
    public static FolderSize Measure(string path, CancellationToken ct = default)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if (PathRules.IsLink(path, attributes)) return default;
            if ((attributes & FileAttributes.Directory) == 0)
            {
                var f = new FileInfo(path);
                return new(PathRules.IsCloudOnly(attributes) ? 0 : f.Length, 1, f.LastWriteTime, false);
            }
        }
        catch { return default; }

        long bytes = 0, files = 0, newest = 0; int failed = 0;
        void Walk(string folder, int depth)
        {
            ct.ThrowIfCancellationRequested();
            List<string>? children = null;
            long b = 0, n = 0, w = 0;
            try
            {
                foreach (var e in Read(folder))
                {
                    if (e.IsDirectory)
                    {
                        if (!e.IsReparse || !PathRules.IsLink(e.Path, e.Attributes)) (children ??= []).Add(e.Path);
                    }
                    else
                    {
                        n++;
                        if (!PathRules.IsCloudOnly(e.Attributes)) b += e.Length;
                        if (e.Write.Ticks > w) w = e.Write.Ticks;
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { Interlocked.Exchange(ref failed, 1); }
            Interlocked.Add(ref bytes, b);
            Interlocked.Add(ref files, n);
            long seen;
            while (w > (seen = Interlocked.Read(ref newest)) && Interlocked.CompareExchange(ref newest, w, seen) != seen) { }
            if (children is null) return;
            if (depth < 3 && children.Count > 1)
                Parallel.ForEach(children, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 6 }, c => Walk(c, depth + 1));
            else
                foreach (var c in children) Walk(c, depth + 1);
        }
        Walk(path, 0);
        return new(bytes, files, newest == 0 ? null : new DateTime(newest, DateTimeKind.Local), failed != 0);
    }
}
