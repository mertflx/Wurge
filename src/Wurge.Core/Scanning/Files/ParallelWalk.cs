using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Runtime.ExceptionServices;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Files;

/// <summary>One entry of a folder listing, taken from the listing itself (no extra disk calls).</summary>
internal readonly record struct Node(string Path, string Name, FileAttributes Attributes, long Length, DateTime Created, DateTime Accessed, DateTime Written)
{
    public bool IsDirectory => (Attributes & FileAttributes.Directory) != 0;
    public bool IsLink => (Attributes & FileAttributes.ReparsePoint) != 0 && PathRules.IsLink(Path, Attributes);
}

internal static class ParallelWalk
{
    static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = 0, ReturnSpecialDirectories = false,
    };

    /// <summary>The folder's entries, or null when it can't be read.</summary>
    public static List<Node>? List(string folder)
    {
        try
        {
            // "C:" alone would mean the current folder of the drive.
            if (folder.EndsWith(':')) folder += "\\";
            return new FileSystemEnumerable<Node>(folder, static (ref FileSystemEntry e) => new Node(
                e.ToFullPath(), e.FileName.ToString(), e.Attributes, e.IsDirectory ? 0 : e.Length,
                e.CreationTimeUtc.UtcDateTime, e.LastAccessTimeUtc.UtcDateTime, e.LastWriteTimeUtc.UtcDateTime), Options)
            {
                // Win32 drops a trailing space or dot, so "C:\Windows " would be read as, and counted as, "C:\Windows".
                ShouldIncludePredicate = static (ref FileSystemEntry e) => e.FileName.Length > 0 && e.FileName[^1] is not (' ' or '.'),
            }.ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Visits work items on at most <paramref name="degree"/> threads; a visit may push more.</summary>
    public static void Run<T>(IEnumerable<T> seeds, Action<T, Action<T>> visit, int degree, CancellationToken ct)
    {
        var stack = new ConcurrentStack<T>(seeds);
        var pending = stack.Count;
        Exception? failure = null;
        if (pending == 0) return;
        using var available = new SemaphoreSlim(pending);
        using var done = CancellationTokenSource.CreateLinkedTokenSource(ct);

        void Push(T item)
        {
            Interlocked.Increment(ref pending);
            stack.Push(item);
            available.Release();
        }

        void Work()
        {
            try
            {
                while (true)
                {
                    available.Wait(done.Token);
                    if (!stack.TryPop(out var item)) continue;
                    visit(item, Push);
                    if (Interlocked.Decrement(ref pending) == 0) done.Cancel();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Interlocked.CompareExchange(ref failure, e, null); done.Cancel(); }
        }

        var threads = Enumerable.Range(0, degree).Select(_ => new Thread(Work) { IsBackground = true }).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        ct.ThrowIfCancellationRequested();
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }
}
