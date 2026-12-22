using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Files;

/// <summary>
/// Where Large Files never looks. The walk and the delete-time re-check both ask here, so they can't disagree.
/// </summary>
internal static class SkipRules
{
    static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        // Projects and dependencies.
        "node_modules", "bower_components", "Pods", "DerivedData", "vendor", "venv", "__pycache__", "site-packages",
        "target", "build", "SourcePackages", "intermediates", "dist", "out",
        // Windows and app-managed.
        "AppData", "$RECYCLE.BIN", "System Volume Information", "WindowsApps", "Program Files", "Program Files (x86)",
        "Windows.old",
    };

    static readonly HashSet<string> GameNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "steamapps", "SteamLibrary", "XboxGames", "Epic Games", "Riot Games", "EA Games", "Origin Games", "GOG Games",
        "GOG Galaxy", "Ubisoft Game Launcher",
    };

    const int ProgramDllCount = 8;

    /// <summary>Names that rule out a folder wherever it is, including in the path of a folder the user added.</summary>
    public static bool IsManagedName(string name) =>
        Names.Contains(name) || GameNames.Contains(name)
        || name.EndsWith(".lrdata", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".photoslibrary", StringComparison.OrdinalIgnoreCase)
        || name.Equals(".git", StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<string> SystemTrees(KnownPaths p) =>
        [p.Windows, p.ProgramFiles, p.ProgramFilesX86, p.ProgramData, p.LocalAppData, p.RoamingAppData, p.LocalLow,
         AppContext.BaseDirectory];

    /// <summary>A folder below a scan root that is not entered, judged from its name and attributes.</summary>
    public static bool SkipByName(string path, string name, FileAttributes attributes, KnownPaths paths)
    {
        if (name.StartsWith('.') || (attributes & FileAttributes.Hidden) != 0 || IsManagedName(name)) return true;
        // "D:\Windows" or "E:\ProgramData": the same folders on any other disk.
        if (Path.GetDirectoryName(path) == Path.GetPathRoot(path) && Safety.DeletionSafety.SystemFolders.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        if (SystemTrees(paths).Any(t => PathRules.IsSameOrInside(path, t))) return true;
        return (attributes & FileAttributes.ReparsePoint) != 0 && PathRules.IsLink(path, attributes);
    }

    /// <summary>A folder that is not offered from, judged from what it holds: a program, a game project, a running VM.</summary>
    public static bool SkipByContents(IReadOnlyList<Node> entries)
    {
        int dlls = 0;
        bool exe = false;
        foreach (var e in entries)
        {
            if (e.IsDirectory)
            {
                // VMware holds "<file>.lck" folders while a machine runs.
                if (e.Name.EndsWith(".lck", StringComparison.OrdinalIgnoreCase)) return true;
                continue;
            }
            if (e.Name.EndsWith(".uproject", StringComparison.OrdinalIgnoreCase)) return true;
            if (e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = true;
            else if (e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) dlls++;
        }
        return exe && dlls >= ProgramDllCount;
    }

    /// <summary>Unity rebuilds these inside a project; they are many and belong to the project.</summary>
    public static bool IsUnityCache(string name, IReadOnlyList<Node> siblings) =>
        (name.Equals("Library", StringComparison.OrdinalIgnoreCase) || name.Equals("Temp", StringComparison.OrdinalIgnoreCase))
        && siblings.Any(s => s.IsDirectory && s.Name.Equals("Assets", StringComparison.OrdinalIgnoreCase))
        && siblings.Any(s => s.IsDirectory && s.Name.Equals("ProjectSettings", StringComparison.OrdinalIgnoreCase));

    public static bool SkipFile(string name, FileAttributes attributes) =>
        (attributes & (FileAttributes.System | FileAttributes.Directory | FileAttributes.Device)) != 0
        || PathRules.IsCloudOnly(attributes)
        || Path.GetExtension(name).ToLowerInvariant() is ".pst" or ".ost" or ".lrcat" or ".sys";

    /// <summary>True when a virtual disk is open by a running machine, or we can't tell.</summary>
    public static bool IsDiskInUse(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".vmdk" or ".vdi" or ".vhd" or ".vhdx" or ".avhdx" or ".qcow2" or ".hdd" or ".vmem"))
            return false;
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 1);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }
}
