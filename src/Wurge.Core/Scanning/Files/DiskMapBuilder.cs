using System.Collections.Concurrent;
using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Files;

/// <summary>Adds up a whole drive into the tiles of the read-only "Everything else" map, in one walk.</summary>
public sealed class DiskMapBuilder
{
    public const string ManagedInApps = "managedInApps";
    public const string YourFiles = "yourFiles";
    public const string LeftAlone = "leftAlone";
    public const string ManagedByWindows = "managedByWindows";

    sealed record Tile(string Name, string? Path, string Bucket)
    {
        public long Bytes;
    }

    sealed record Work(string Folder, Tile Tile);

    /// <summary>Folders whose children are each one game.</summary>
    static readonly string[] GameContainers =
    [
        @"steamapps\common", "XboxGames", "Epic Games", "Riot Games", "EA Games", "Origin Games", "GOG Games",
        @"GOG Galaxy\Games", @"Ubisoft Game Launcher\games",
    ];

    public static long UnaccountedBytes(long used, IEnumerable<MapTile> tiles) => Math.Max(0, used - tiles.Sum(t => t.Bytes));

    public Task<IReadOnlyList<MapTile>> BuildAsync(
        string driveRoot, KnownPaths paths, IReadOnlyCollection<string> alreadyCounted, CancellationToken ct, Action<string>? visiting = null) =>
        Task.Run(() => Build(driveRoot, paths, alreadyCounted, visiting, ct), ct);

    static IReadOnlyList<MapTile> Build(string driveRoot, KnownPaths paths, IReadOnlyCollection<string> alreadyCounted, Action<string>? visiting, CancellationToken ct)
    {
        var root = Path.GetFullPath(driveRoot).TrimEnd('\\');
        var counted = new HashSet<string>(alreadyCounted.Select(PathRules.Normalize).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        var tiles = new ConcurrentDictionary<(string, string, string?), Tile>();
        Tile Get(string bucket, string name, string? path) =>
            tiles.GetOrAdd((bucket, name, path), static k => new Tile(k.Item2, k.Item3, k.Item1));

        if (PathRules.IsSameOrInside(root + "\\", paths.Home) && counted.Contains(root)) return [];

        var top = Get(YourFiles, root + "\\", root + "\\");
        ParallelWalk.Run([new Work(root, top)], (work, push) =>
        {
            ct.ThrowIfCancellationRequested();
            visiting?.Invoke(work.Folder);
            var entries = ParallelWalk.List(work.Folder);
            if (entries is null) return;
            var games = IsGameContainer(work.Folder);
            long bytes = 0;
            foreach (var e in entries)
            {
                if (counted.Contains(e.Path)) continue;
                if (e.IsDirectory)
                {
                    if (e.IsLink) continue;
                    var tile = games ? Get(ManagedInApps, e.Name, e.Path) : Place(e.Path, e.Name, e.Attributes, work, root, paths, Get);
                    push(new Work(e.Path, tile));
                }
                else if (!PathRules.IsCloudOnly(e.Attributes))
                {
                    var own = Special(e, work.Folder, root, paths, Get);
                    if (own is null) bytes += e.Length;
                    else Interlocked.Add(ref own.Bytes, e.Length);
                }
            }
            Interlocked.Add(ref work.Tile.Bytes, bytes);
        }, 6, ct);

        return tiles.Values.Where(t => t.Bytes > 0)
            .OrderByDescending(t => t.Bytes)
            .Select(t => new MapTile(t.Name, t.Path, t.Bytes, t.Bucket))
            .ToList();
    }

    static bool IsGameContainer(string folder) =>
        GameContainers.Any(c => folder.EndsWith("\\" + c, StringComparison.OrdinalIgnoreCase));

    /// <summary>The tile a folder's own files are added to.</summary>
    static Tile Place(string path, string name, FileAttributes attributes, Work parent, string root, KnownPaths p,
        Func<string, string, string?, Tile> tile)
    {
        var at = parent.Folder;
        Tile Own(string bucket) => tile(bucket, name, path);
        bool Is(string a, string b) => PathRules.Same(a, b);

        // Windows and installed programs are one tile each, wherever the walk meets them.
        if (Is(path, p.Windows) || Is(path, p.ProgramFiles) || Is(path, p.ProgramFilesX86)) return Own(ManagedByWindows);
        // Containers whose children are the tiles.
        if (Is(path, p.ProgramData) || Is(path, p.LocalAppData) || Is(path, p.RoamingAppData) || Is(path, p.LocalLow)
            || Is(path, Path.Combine(p.Home, "AppData")))
            return Own(LeftAlone);
        if (Is(at, p.ProgramData) || Is(at, p.LocalAppData) || Is(at, p.RoamingAppData) || Is(at, p.LocalLow)
            || Is(at, Path.Combine(p.Home, "AppData")))
            return Own(LeftAlone);

        if (Is(at, p.Home))
            return name.StartsWith('.') ? Own(LeftAlone) : Own(YourFiles);

        string[] mine = [p.Desktop, p.Documents, p.Downloads, p.Pictures, p.Videos, p.Music];
        if (mine.Any(m => Is(at, m)) || PathRules.Same(Path.GetDirectoryName(at) ?? at, p.Home) && Path.GetFileName(at).StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase))
            return Own(YourFiles);

        // Top of the drive, and other people's profiles.
        if (Is(at, root) || Is(at, Path.Combine(root + "\\", "Users")))
        {
            if (name.Equals("Recovery", StringComparison.OrdinalIgnoreCase) || name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)
                || name.Equals("PerfLogs", StringComparison.OrdinalIgnoreCase) || name.StartsWith('$')
                || (attributes & FileAttributes.System) != 0 && (attributes & FileAttributes.Hidden) != 0)
                return Own(ManagedByWindows);
            return Own(YourFiles);
        }

        return parent.Tile;
    }

    /// <summary>Files that get a tile of their own: Windows' paging files, Outlook mailboxes, virtual disks.</summary>
    static Tile? Special(Node e, string folder, string root, KnownPaths p, Func<string, string, string?, Tile> tile)
    {
        var extension = Path.GetExtension(e.Name).ToLowerInvariant();
        if (PathRules.Same(folder, root) && e.Name.ToLowerInvariant() is "pagefile.sys" or "hiberfil.sys" or "swapfile.sys")
            return tile(ManagedByWindows, e.Name, e.Path);
        if (PathRules.IsSameOrInside(folder, p.Windows)) return null;
        if (extension is ".pst" or ".ost") return tile(ManagedInApps, "Outlook", null);
        if (extension is ".vhdx" or ".vhd" or ".vmdk" or ".vdi" or ".qcow2" or ".avhdx")
        {
            var parts = folder.Split('\\');
            var packages = Array.FindIndex(parts, x => x.Equals("Packages", StringComparison.OrdinalIgnoreCase));
            var name = parts.Contains("Docker", StringComparer.OrdinalIgnoreCase) ? "Docker"
                : parts.Contains("wsl", StringComparer.OrdinalIgnoreCase) ? "WSL"
                : packages >= 0 && packages + 1 < parts.Length ? parts[packages + 1].Split('_')[0]
                : parts[^1];
            return tile(ManagedInApps, name, folder);
        }
        return null;
    }
}
