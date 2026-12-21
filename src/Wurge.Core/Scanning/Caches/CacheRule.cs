using Wurge.Core.Models;

namespace Wurge.Core.Scanning.Caches;

public enum CacheTab { AppCaches, DevTools }

public enum MatchKind { Folder, File, Any }

/// <summary>
/// One row's worth of cache locations. A pattern is "ROOT:segment/segment", where ROOT is a KnownPaths folder
/// (L, R, LL, H, T) or a package-manager cache root that an environment variable can move, and a segment may
/// use "*" to match within that one segment.
/// </summary>
public sealed record CacheRule
{
    public required string Key { get; init; }
    public required LText Title { get; init; }
    public required LText Explanation { get; init; }
    public SafetyLevel Safety { get; init; } = SafetyLevel.Safe;
    public string? Brand { get; init; }
    public string Glyph { get; init; } = "folder";
    public required IReadOnlyList<string> Patterns { get; init; }
    public bool ContentsOnly { get; init; }
    public IReadOnlyList<string> OwnerProcesses { get; init; } = [];
    public CacheTab Tab { get; init; } = CacheTab.AppCaches;
    public MatchKind Match { get; init; } = MatchKind.Folder;
    /// <summary>Only entries with nothing written or created inside for this long.</summary>
    public TimeSpan? MinAge { get; init; }
}
