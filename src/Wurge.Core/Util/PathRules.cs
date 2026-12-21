namespace Wurge.Core.Util;

/// <summary>Path comparison and link checks. All comparisons ignore case, like NTFS.</summary>
public static class PathRules
{
    /// <summary>Full path without a trailing separator, or null when it can't be one we'd act on.</summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        // Device paths, UNC shares and alternate streams are never touched.
        if (path.Length > 1 && path[0] is '\\' or '/' && path[1] is '\\' or '/') return null;
        if (!Path.IsPathFullyQualified(path)) return null;
        // Windows drops a trailing space or dot from a name, so "C:\Windows \x" would be checked, and hit, as "C:\Windows\x".
        if (path.Split('\\', '/').Any(n => n.Length > 0 && n[^1] is ' ' or '.')) return null;
        string full;
        try { full = Path.GetFullPath(path); } catch { return null; }
        if (full.Length > 2 && full.IndexOf(':', 2) >= 0) return null;
        return full.Length > 3 ? full.TrimEnd('\\', '/') : full;
    }

    public static bool Same(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    public static bool IsInside(string path, string folder)
    {
        var p = Normalize(path); var f = Normalize(folder);
        if (p is null || f is null) return false;
        var prefix = f.EndsWith('\\') ? f : f + "\\";
        return p.Length > prefix.Length && p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSameOrInside(string path, string folder) => Same(path, folder) || IsInside(path, folder);

    /// <summary>True when the path itself or any folder above it is a junction or symbolic link, or can't be read.</summary>
    public static bool HasLinkOnTheWay(string path)
    {
        var current = Normalize(path);
        while (current is not null && Path.GetPathRoot(current) != current)
        {
            try
            {
                if (IsLink(current, File.GetAttributes(current))) return true;
            }
            catch { return true; }
            current = Path.GetDirectoryName(current);
        }
        return false;
    }

    /// <summary>Junctions and symlinks redirect; OneDrive placeholders are also reparse points but don't.</summary>
    public static bool IsLink(string path, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) == 0) return false;
        try
        {
            FileSystemInfo info = (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(path) : new FileInfo(path);
            return info.LinkTarget is not null;
        }
        catch { return true; }
    }

    /// <summary>Content lives in the cloud: opening it would download it, and it takes no space here.</summary>
    public static bool IsCloudOnly(FileAttributes a) => ((int)a & (0x400000 | 0x40000 | 0x1000)) != 0;
}
