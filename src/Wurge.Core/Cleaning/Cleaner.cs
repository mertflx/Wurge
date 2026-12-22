using System.Diagnostics;
using Wurge.Core.Models;
using Wurge.Core.Safety;
using Wurge.Core.Util;

namespace Wurge.Core.Cleaning;

public sealed record CleanProgress(int Done, int Total, string Title, long BytesMoved);

/// <summary>The only code in Wurge that removes anything. Every path passes DeletionSafety right before it moves.</summary>
public sealed class Cleaner(DeletionSafety safety, IRecycleBin bin)
{
    static readonly LText BinFull = new(
        "It doesn't fit in the Recycle Bin. Empty the bin or raise its limit, then try again.",
        "Geri Dönüşüm Kutusu'na sığmıyor. Kutuyu boşaltın veya sınırını artırın, sonra yeniden deneyin.");

    public CleanReport Clean(IReadOnlyList<ScanItem> items, string source, string lang,
        Func<ScanItem, string, bool> stillOffered, Action<CleanProgress>? progress = null, CancellationToken ct = default, bool permanent = false)
    {
        var clock = Stopwatch.StartNew();
        var moved = new List<RemovedItem>();
        var failed = new List<FailedItem>();
        long bytes = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (ct.IsCancellationRequested) break;
            var item = items[i];
            var title = item.Title.For(lang);
            progress?.Invoke(new(i, items.Count, title, bytes));
            foreach (var path in item.Paths)
            {
                var decision = safety.Evaluate(path, item.Gate, item.ContentsOnly, p => stillOffered(item, p));
                var size = FolderSizer.Measure(path, ct).Bytes;
                if (!decision.Allowed) { failed.Add(new(title, path, size, decision.Reason!)); continue; }
                var (gone, reason) = permanent ? EraseOne(path, size, item) : MoveOne(path, size, item);
                if (gone > 0 || reason is null) { moved.Add(new(title, path, gone)); bytes += gone; }
                if (reason is not null) failed.Add(new(title, path, Math.Max(0, size - gone), reason));
            }
        }
        progress?.Invoke(new(items.Count, items.Count, "", bytes));
        return new CleanReport { Source = source, Permanent = permanent, BytesMoved = bytes, Seconds = clock.Elapsed.TotalSeconds, Moved = moved, Failed = failed };
    }

    static (long Gone, LText? Reason) EraseOne(string path, long size, ScanItem item)
    {
        LText? reason = null;
        if (!item.ContentsOnly) reason = Eraser.Erase(path);
        else
        {
            string[] children;
            try { children = Directory.GetFileSystemEntries(path); } catch { return (0, new("Windows wouldn't let Wurge read it.", "Windows, Wurge'ün bunu okumasına izin vermedi.")); }
            foreach (var child in children)
            {
                try { if (PathRules.IsLink(child, File.GetAttributes(child))) continue; } catch { continue; }
                var failed = Eraser.Erase(child);
                reason ??= failed;
            }
        }
        var left = Directory.Exists(path) || File.Exists(path) ? FolderSizer.Measure(path).Bytes : 0;
        return (Math.Max(0, size - left), reason);
    }

    (long Gone, LText? Reason) MoveOne(string path, long size, ScanItem item)
    {
        if (bin.RoomFor(path) is not { } room || room < size) return (0, BinFull);

        if (!item.ContentsOnly)
        {
            var failure = bin.Move([path]);
            if (failure.Count == 0) return (size, null);
            // A running app keeps a file or two of its cache open. Take the rest of a cache folder, never of anything else.
            if (item.Gate != DeletionGate.Cache || !Directory.Exists(path)) return (0, failure.Values.First());
        }

        string[] children;
        try { children = Directory.GetFileSystemEntries(path); } catch { return (0, new("Windows wouldn't let Wurge read it.", "Windows, Wurge'ün bunu okumasına izin vermedi.")); }
        // Links inside the folder are left where they are.
        children = [.. children.Where(c => { try { return !PathRules.IsLink(c, File.GetAttributes(c)); } catch { return false; } })];
        var stayed = children.Length == 0 ? new Dictionary<string, LText>() : bin.Move(children);
        var left = FolderSizer.Measure(path).Bytes;
        return (Math.Max(0, size - left), stayed.Count == 0 ? null : stayed.Values.First());
    }
}
