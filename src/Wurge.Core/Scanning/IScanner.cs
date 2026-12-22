using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning;

public sealed record ScanContext
{
    public required KnownPaths Paths { get; init; }
    /// <summary>Folders the user excluded. A scanner never returns anything inside one.</summary>
    public IReadOnlyList<string> Excluded { get; init; } = [];
    /// <summary>Extra folders or drives the user added for Large Files and projects.</summary>
    public IReadOnlyList<string> ExtraFolders { get; init; } = [];
    public int StaleProjectMonths { get; init; } = 6;
    public long LargeFileMinBytes { get; init; } = 100_000_000;

    /// <summary>Optional: called with items as they are found so the list can fill in.</summary>
    public Action<ScanItem>? OnFound { get; init; }

    /// <summary>Optional: the folder or file being read right now, so a long scan can show where it is.</summary>
    public Action<string>? Visiting { get; init; }

    /// <summary>Optional: the large-file walk also hands over smaller photos, videos and the like, to compare for copies.</summary>
    public Action<ScanItem>? SmallFile { get; init; }
    public const long DuplicateMinBytes = 5_000_000;

    public bool IsExcluded(string path) => Excluded.Any(e => PathRules.IsSameOrInside(path, e) );
}

/// <summary>Finds rows for one tab.</summary>
public interface IItemScanner
{
    Task<IReadOnlyList<ScanItem>> ScanAsync(ScanContext context, CancellationToken ct);

    /// <summary>
    /// Asked right before a path moves: would this scanner offer exactly this path now? Reads the disk again,
    /// never trusts an earlier scan, and says false when unsure.
    /// </summary>
    bool StillOffers(string path, ScanContext context);
}
