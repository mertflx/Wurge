using System.Text.RegularExpressions;
using Wurge.Core.Models;

namespace Wurge.Core.Scanning.Apps;

/// <summary>How app, publisher and folder names are compared. Always whole names, never substrings.</summary>
internal static partial class AppNames
{
    /// <summary>Folder or program names that say nothing about who owns them.</summary>
    static readonly HashSet<string> Generic = Set(
        "app", "apps", "application", "applications", "application data", "data", "bin", "lib", "x64", "x86", "win32", "win64",
        "common", "common files", "commonfiles", "shared", "programs", "packages", "package cache", "temp", "tmp", "cache", "caches",
        "logs", "log", "config", "settings", "resources", "plugins", "extensions", "downloads", "documents", "history",
        "temporary internet files", "virtualstore", "publishers", "comms", "connecteddevicesplatform", "crashdumps", "d3dscache",
        "placeholdertilelogofolder", "peerdistrepub", "isolatedstorage", "elevateddiagnostics", "usoshared", "usoprivate",
        "softwaredistribution", "ssh", "regid.1991-06.com.microsoft", "start menu", "desktop", "templates", "default",
        "launcher", "update", "updater", "setup", "install", "installer", "uninstall", "uninstaller", "unins000", "client",
        "server", "service", "helper", "host", "game", "games", "tools", "utility", "main", "start", "run", "current",
        "node", "nodejs", "python", "java", "electron", "cef", "sentry", "crashreporter", "crashpad", "squirreltemp",
        "github", "software", "local", "locallow", "roaming", "wurge", "npm", "npm-cache", "nuget", "pip", "dotnet");

    /// <summary>Windows itself and driver vendors: their folders are never offered.</summary>
    static readonly HashSet<string> Reserved = Set(
        "microsoft", "windows", "windowsapps", "microsoft corporation", "nvidia", "nvidia corporation", "amd", "ati",
        "advanced micro devices", "intel", "intel corporation", "realtek", "asus", "asustek", "asustek computer",
        "logitech", "logi", "lghub", "g hub", "logitech g hub", "packages", "programs");

    static HashSet<string> Set(params string[] names) => new(names.Select(Key), StringComparer.Ordinal);

    public static bool IsReserved(string name)
    {
        var key = Key(name);
        return Reserved.Contains(key) || name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Windows", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("AMD", StringComparison.Ordinal) || name.StartsWith("Intel", StringComparison.Ordinal)
            || name.StartsWith("asus", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Logi", StringComparison.Ordinal) || name.StartsWith("Realtek", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsGeneric(string name) => name.StartsWith('.') || Key(name).Length < 3 || Generic.Contains(Key(name));

    public static bool IsUsable(string name) => !IsGeneric(name) && !IsReserved(name) && !Guid.TryParse(name.Trim('{', '}'), out _);

    /// <summary>Lower case, no spaces.</summary>
    public static string Key(string name) => string.Concat(name.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

    /// <summary>Drops "(x64)", "(User)", "version 1.2", " 2.3.4" and the like from the end.</summary>
    public static string StripVersion(string name)
    {
        var current = name.Trim();
        while (true)
        {
            var next = VersionSuffix().Replace(current, "").TrimEnd(' ', '-', ',');
            if (next == current || next.Length == 0) return current;
            current = next;
        }
    }

    [GeneratedRegex(@"(\s*\((x64|x86|64[- ]?bit|32[- ]?bit|user|machine|arm64|remove only|[a-z]{2}-[A-Z]{2}|v?\d+(\.\d+)*)\)|\s+(version\s+)?v?\d+(\.\d+)+[a-z]?|\s+(x64|x86|64[- ]?bit|32[- ]?bit|version|sürümü))$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionSuffix();

    /// <summary>"Spotify AB" and "Spotify" are the same vendor.</summary>
    public static string PublisherKey(string publisher)
    {
        var p = publisher.Trim();
        while (true)
        {
            var next = CompanySuffix().Replace(p, "").TrimEnd(' ', ',', '.');
            if (next == p || next.Length == 0) return Key(p);
            p = next;
        }
    }

    [GeneratedRegex(@"[\s,]+(inc|llc|ltd|limited|gmbh|ab|corp|corporation|co|company|s\.a|sa|s\.r\.o|oy|bv|b\.v|pty|sas|sl|ag|as)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex CompanySuffix();

    /// <summary>The exe a person would recognise as this app, or null.</summary>
    public static string? ProgramName(InstalledApp app)
    {
        if (app.IconPath is null || !app.IconPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var stem = Path.GetFileNameWithoutExtension(app.IconPath);
        return IsGeneric(stem) || stem.StartsWith("unins", StringComparison.OrdinalIgnoreCase) || stem.EndsWith("setup", StringComparison.OrdinalIgnoreCase) ? null : stem;
    }

    /// <summary>Normalised names a data folder of this app may carry.</summary>
    public static HashSet<string> MatchKeys(InstalledApp app)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal) { Key(app.Name), Key(StripVersion(app.Name)) };
        if (ProgramName(app) is { } exe) keys.Add(Key(exe));
        return keys;
    }
}
