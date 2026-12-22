using System.IO.Enumeration;
using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Caches;

/// <summary>A row before it has been measured.</summary>
internal sealed record Row
{
    public required string Id { get; init; }
    public required LText Title { get; init; }
    public required LText Explanation { get; init; }
    public required SafetyLevel Safety { get; init; }
    public string? Brand { get; init; }
    public string Glyph { get; init; } = "folder";
    public bool ContentsOnly { get; init; }
    public IReadOnlyList<string> OwnerProcesses { get; init; } = [];
    public string Kind { get; init; } = "";
    public TimeSpan? MinAge { get; init; }
    public DeletionGate Gate { get; init; } = DeletionGate.Cache;
    public string? Group { get; init; }
    public LText? Caption { get; init; }
    public long MinBytes { get; init; } = CacheEngine.MinimumBytes;
    public List<string> Paths { get; } = [];
}

internal static class CacheEngine
{
    public const long MinimumBytes = 1_000_000;

    static readonly HashSet<string> TempKeep = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ssh", ".gnupg", ".aws", ".azure", ".kube", ".git", "Credentials", "Vault", "Protect", "Crypto", "Cookies", "History",
    };

    public static Row RowFor(CacheRule rule) => new()
    {
        Id = rule.Key, Title = rule.Title, Explanation = rule.Explanation, Safety = rule.Safety, Brand = rule.Brand, Glyph = rule.Glyph,
        ContentsOnly = rule.ContentsOnly, OwnerProcesses = rule.OwnerProcesses, MinAge = rule.MinAge,
        Kind = rule.Tab == CacheTab.DevTools ? "tools" : "",
    };

    /// <summary>Not excluded, holding nothing excluded, and not reached through a link.</summary>
    public static bool Permitted(string path, ScanContext context) =>
        !context.IsExcluded(path)
        && !context.Excluded.Any(e => PathRules.IsInside(e, path))
        && !PathRules.HasLinkOnTheWay(path)
        && !PathRules.IsSameOrInside(AppContext.BaseDirectory, path);

    public static IEnumerable<string> Expand(CacheRule rule, string pattern, CacheRoots roots, ScanContext context)
    {
        var (token, segments) = Split(pattern);
        foreach (var root in roots.Resolve(token))
        {
            IEnumerable<string> current = [root];
            for (var i = 0; i < segments.Length; i++)
            {
                var segment = segments[i];
                var last = i == segments.Length - 1;
                current = current.SelectMany(dir => Step(dir, segment, last, rule.Match)).ToList();
            }
            foreach (var path in current)
                if (TypeMatches(path, rule.Match) && Permitted(path, context) && Usable(rule, path))
                    yield return path;
        }
    }

    static IEnumerable<string> Step(string dir, string segment, bool last, MatchKind match)
    {
        if (!segment.Contains('*'))
        {
            var next = Path.Combine(dir, segment);
            return Directory.Exists(next) || (last && File.Exists(next)) ? [next] : [];
        }
        try
        {
            var all = !last || match == MatchKind.Any ? Directory.EnumerateFileSystemEntries(dir)
                : match == MatchKind.File ? Directory.EnumerateFiles(dir) : Directory.EnumerateDirectories(dir);
            return all.Where(e => Matches(segment, Path.GetFileName(e))).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Whether the rule's pattern describes exactly this path, and the disk still agrees.</summary>
    public static bool Offers(CacheRule rule, string path, CacheRoots roots, ScanContext context)
    {
        foreach (var pattern in rule.Patterns)
        {
            var (token, segments) = Split(pattern);
            foreach (var root in roots.Resolve(token))
            {
                string[] relative;
                if (segments.Length == 0) { if (!PathRules.Same(path, root)) continue; relative = []; }
                else
                {
                    if (!PathRules.IsInside(path, root)) continue;
                    relative = path[PathRules.Normalize(root)!.Length..].TrimStart('\\').Split('\\');
                }
                if (relative.Length != segments.Length) continue;
                if (!segments.Zip(relative).All(p => Matches(p.First, p.Second))) continue;
                if (TypeMatches(path, rule.Match) && Permitted(path, context) && Usable(rule, path)
                    && (rule.MinAge is not { } age || OldEnough(path, age, FolderSizer.Measure(path))))
                    return true;
            }
        }
        return false;
    }

    static bool Usable(CacheRule rule, string path)
    {
        if (rule.MinAge is null) return true;
        var name = Path.GetFileName(path);
        return !TempKeep.Contains(name) && !Directory.Exists(Path.Combine(path, ".git")) && !File.Exists(Path.Combine(path, ".git"));
    }

    /// <summary>Nothing inside was written, and the entry itself wasn't created, within the given time.</summary>
    public static bool OldEnough(string path, TimeSpan age, FolderSize size)
    {
        if (size.Incomplete) return false;
        try
        {
            var newest = File.GetLastWriteTime(path);
            var created = File.GetCreationTime(path);
            if (created > newest) newest = created;
            if (size.NewestWrite is { } inner && inner > newest) newest = inner;
            return DateTime.Now - newest > age;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static (string Token, string[] Segments) Split(string pattern)
    {
        var colon = pattern.IndexOf(':');
        return (pattern[..colon], pattern[(colon + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries));
    }

    static bool Matches(string pattern, string name) => pattern.Contains('*')
        ? FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true)
        : string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase);

    static bool TypeMatches(string path, MatchKind match) => match switch
    {
        MatchKind.Folder => Directory.Exists(path),
        MatchKind.File => File.Exists(path),
        _ => Directory.Exists(path) || File.Exists(path),
    };

    /// <summary>Measures every path, six at a time, and reports each row as soon as its last path is done.</summary>
    public static IReadOnlyList<ScanItem> Measure(IReadOnlyList<Row> rows, ScanContext context, CancellationToken ct)
    {
        var sizes = rows.Select(r => new FolderSize?[r.Paths.Count]).ToArray();
        var pending = rows.Select(r => r.Paths.Count).ToArray();
        var work = rows.SelectMany((r, i) => r.Paths.Select((p, j) => (Row: i, Index: j, Path: p))).ToList();
        var items = new List<ScanItem>();

        Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, w =>
        {
            var row = rows[w.Row];
            context.Visiting?.Invoke(w.Path);
            var size = FolderSizer.Measure(w.Path, ct);
            if (row.MinAge is not { } age || OldEnough(w.Path, age, size)) sizes[w.Row][w.Index] = size;
            if (Interlocked.Decrement(ref pending[w.Row]) != 0) return;
            if (Finish(row, sizes[w.Row]) is not { } item) return;
            lock (items)
            {
                items.Add(item);
                context.OnFound?.Invoke(item);
            }
        });
        return items.OrderByDescending(i => i.SizeBytes).ToList();
    }

    static ScanItem? Finish(Row row, FolderSize?[] sizes)
    {
        List<string> paths = [];
        long bytes = 0;
        DateTime? newest = null;
        for (var i = 0; i < sizes.Length; i++)
        {
            if (sizes[i] is not { } s || s.Bytes <= 0) continue;
            paths.Add(row.Paths[i]);
            bytes += s.Bytes;
            if (s.NewestWrite is { } w && (newest is null || w > newest)) newest = w;
        }
        if (bytes < row.MinBytes) return null;
        return new ScanItem
        {
            Id = row.Id, Title = row.Title, Explanation = row.Explanation, Safety = row.Safety, Gate = row.Gate, Paths = paths,
            ContentsOnly = row.ContentsOnly, SizeBytes = bytes, Modified = newest, Brand = row.Brand, Glyph = row.Glyph,
            Kind = row.Kind, Group = row.Group, Caption = row.Caption, OwnerProcesses = row.OwnerProcesses,
        };
    }
}
