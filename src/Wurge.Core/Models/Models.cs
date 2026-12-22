using System.Text.Json.Serialization;

namespace Wurge.Core.Models;

/// <summary>Text shown to the user, in both languages the app ships.</summary>
public sealed record LText(string En, string Tr)
{
    public static implicit operator LText((string En, string Tr) t) => new(t.En, t.Tr);
    public string For(string lang) => lang == "tr" ? Tr : En;
}

/// <summary>
/// Safe: only data its app rebuilds by itself; "Clean Safe Items" and scheduled cleans may take it.
/// Medium: "Check First". Unknown: never offered by a scan.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<SafetyLevel>))]
public enum SafetyLevel { Safe, Medium, Unknown }

/// <summary>Which deletion gate re-checks the item right before it moves.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeletionGate>))]
public enum DeletionGate { Cache, ProjectArtifact, UserFile, AiModel, AppLeftover, AiSuggestion }

[JsonConverter(typeof(JsonStringEnumConverter<ScanStep>))]
public enum ScanStep { Caches, DevTools, LargeFiles, Apps, Leftovers, CommandLineTools, EverythingElse, Ai }

/// <summary>One row in a list. Immutable; the UI only ever refers to it by Id.</summary>
public sealed record ScanItem
{
    /// <summary>Stable across scans: rule key, or "path:" + lower-case path.</summary>
    public required string Id { get; init; }
    public required LText Title { get; init; }
    public LText? Explanation { get; init; }
    public SafetyLevel Safety { get; init; } = SafetyLevel.Medium;
    public required DeletionGate Gate { get; init; }
    /// <summary>Absolute paths removed when this row is cleaned.</summary>
    public required IReadOnlyList<string> Paths { get; init; }
    /// <summary>True: empty each folder in Paths entry by entry and leave the folder itself.</summary>
    public bool ContentsOnly { get; init; }
    public long SizeBytes { get; init; }
    public DateTime? Modified { get; init; }
    /// <summary>File name (no extension) in ui/icons/brand, or null.</summary>
    public string? Brand { get; init; }
    /// <summary>An exe/ico whose shell icon is shown when there is no Brand.</summary>
    public string? IconPath { get; init; }
    /// <summary>Generic glyph name when neither exists: folder, globe, hammer, drive, log, chip, film, image, archive, doc, box, music, disk.</summary>
    public string Glyph { get; init; } = "folder";
    /// <summary>List section: "tools", "projects", or a category such as "video".</summary>
    public string Kind { get; init; } = "";
    /// <summary>Rows with the same Group are shown under one header (project path, duplicate hash).</summary>
    public string? Group { get; init; }
    public LText? Caption { get; init; }
    /// <summary>Process names (no .exe) that hold this cache open while they run.</summary>
    public IReadOnlyList<string> OwnerProcesses { get; init; } = [];
}

public sealed record InstalledApp
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Publisher { get; init; }
    public string? Version { get; init; }
    public string? InstallLocation { get; init; }
    public string? IconPath { get; init; }
    public long SizeBytes { get; init; }
    public DateTime? InstalledOn { get; init; }
    public DateTime? LastUsed { get; init; }
    /// <summary>The release year the app goes by, when it has one.</summary>
    public int? Year { get; init; }
    /// <summary>Why the app is put forward for removal, or null.</summary>
    public LText? Suggestion { get; init; }
    /// <summary>"old" or "unused".</summary>
    public string? SuggestionKind { get; init; }
    /// <summary>"win32", "msi" or "store".</summary>
    public required string Source { get; init; }
    public string? UninstallCommand { get; init; }
    public string? RegistryKey { get; init; }
    public string? PackageFullName { get; init; }
}

public sealed record CommandLineTool
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Version { get; init; }
    /// <summary>npm, pnpm, uv, pipx, cargo, dotnet, scoop.</summary>
    public required string Manager { get; init; }
    public string? Path { get; init; }
    public long SizeBytes { get; init; }
    /// <summary>Executable and arguments, run without a shell string.</summary>
    public required IReadOnlyList<string> RemoveCommand { get; init; }
}

/// <summary>A tile on the read-only "Everything else" map.</summary>
public sealed record MapTile(string Name, string? Path, long Bytes, string Bucket);

public sealed record RemovedItem(string Title, string Path, long Bytes);
public sealed record FailedItem(string Title, string Path, long Bytes, LText Reason);

public sealed record CleanReport
{
    public DateTime At { get; init; } = DateTime.Now;
    /// <summary>manual, scheduled, uninstall, leftovers, largeFiles, ai.</summary>
    public string Source { get; init; } = "manual";
    /// <summary>True: deleted for good instead of moved to the Recycle Bin.</summary>
    public bool Permanent { get; init; }
    public long BytesMoved { get; init; }
    public double Seconds { get; init; }
    public IReadOnlyList<RemovedItem> Moved { get; init; } = [];
    public IReadOnlyList<FailedItem> Failed { get; init; } = [];
}
