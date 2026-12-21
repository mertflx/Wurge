using System.IO.Enumeration;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Caches;

/// <summary>
/// Turns the ROOT of a pattern into real folders. A root moved by an environment variable is only believed
/// when it looks like that tool's cache and is nowhere near the user's own files.
/// </summary>
internal sealed class CacheRoots(KnownPaths paths, Func<string, string?> env)
{
    readonly Dictionary<string, IReadOnlyList<string>> _cache = [];

    public IReadOnlyList<string> Resolve(string token)
    {
        lock (_cache)
        {
            if (!_cache.TryGetValue(token, out var found)) _cache[token] = found = Find(token);
            return found;
        }
    }

    IReadOnlyList<string> Find(string token)
    {
        var home = paths.Home;
        var local = paths.LocalAppData;
        return token switch
        {
            "L" => [local],
            "R" => [paths.RoamingAppData],
            "LL" => [paths.LocalLow],
            "H" => [home],
            "T" => [paths.Temp],
            "NPM" => With([Path.Combine(local, "npm-cache")], Env("npm_config_cache"), d => Has(d, "_cacache")),
            "PIP" => With([Path.Combine(local, "pip", "cache")], Env("PIP_CACHE_DIR"), d => Has(d, "http") || Has(d, "http-v2") || Has(d, "wheels")),
            "UV" => With([Path.Combine(local, "uv", "cache")], Env("UV_CACHE_DIR"), d => File.Exists(Path.Combine(d, "CACHEDIR.TAG")) && AnyChild(d, "*-v*")),
            "NUGET" => With([Path.Combine(home, ".nuget", "packages")], Env("NUGET_PACKAGES"), LooksLikeNuGet),
            "GRADLE" => With([Path.Combine(home, ".gradle")], Env("GRADLE_USER_HOME"),
                d => Has(d, "caches/modules-2") || AnyChild(Path.Combine(d, "caches"), "jars-*") || AnyChild(Path.Combine(d, "caches"), "transforms-*")),
            "CARGO" => With([Path.Combine(home, ".cargo")], Env("CARGO_HOME"), d => Has(d, "registry/index") || Has(d, "registry/cache")),
            "GOMOD" => With(
                With([Path.Combine(home, "go", "pkg", "mod")], Env("GOPATH") is { } gp ? Path.Combine(gp, "pkg", "mod") : null, d => Has(d, "cache/download")),
                Env("GOMODCACHE"), d => Has(d, "cache/download")),
            "GOCACHE" => With([Path.Combine(local, "go-build")], Env("GOCACHE"), d => File.Exists(Path.Combine(d, "trim.txt")) && Has(d, "00")),
            "BUN" => With([Path.Combine(home, ".bun")], Env("BUN_INSTALL"), d => Has(d, "install/cache")),
            "YARN" => With([Path.Combine(local, "Yarn", "Cache")], Env("YARN_CACHE_FOLDER"), d => AnyChild(d, "v*") && AnyChild(d, "v?")),
            "PW" => With([Path.Combine(local, "ms-playwright")], Env("PLAYWRIGHT_BROWSERS_PATH"),
                d => AnyChild(d, "chromium-*") || AnyChild(d, "firefox-*") || AnyChild(d, "webkit-*") || AnyChild(d, "chromium_headless_shell-*")),
            "PNPMSTORE" => PnpmStores(),
            _ => [],
        };
    }

    string? Env(string name)
    {
        var value = env(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim().Trim('"');
    }

    List<string> With(List<string> defaults, string? moved, Func<string, bool> looksRight)
    {
        var dir = PathRules.Normalize(moved);
        if (dir is not null && !defaults.Any(d => PathRules.Same(d, dir)) && IsAcceptable(dir) && Safely(() => looksRight(dir)))
            defaults.Add(dir);
        return defaults;
    }

    /// <summary>Not a drive, not a folder that holds the user's things, and not inside their documents or media.</summary>
    bool IsAcceptable(string dir)
    {
        if (dir.Length <= 3 || !Directory.Exists(dir)) return false;
        string[] containers = [paths.Home, paths.LocalAppData, paths.RoamingAppData, paths.LocalLow, paths.ProgramData, paths.Temp,
            paths.Windows, paths.ProgramFiles, paths.ProgramFilesX86];
        string[] personal = [paths.Desktop, paths.Documents, paths.Downloads, paths.Pictures, paths.Videos, paths.Music];
        foreach (var c in containers.Concat(personal))
            if (c.Length > 0 && PathRules.IsSameOrInside(c, dir)) return false;
        foreach (var p in personal)
            if (p.Length > 0 && PathRules.IsInside(dir, p)) return false;
        return !(paths.Windows.Length > 0 && PathRules.IsInside(dir, paths.Windows)) && !PathRules.HasLinkOnTheWay(dir);
    }

    List<string> PnpmStores()
    {
        List<string> stores = [Path.Combine(paths.LocalAppData, "pnpm", "store"), Path.Combine(paths.Home, ".pnpm-store")];
        List<string?> configured = [];
        if (Env("PNPM_HOME") is { } pnpmHome) configured.Add(Path.Combine(pnpmHome, "store"));
        foreach (var rc in new[] { Path.Combine(paths.Home, ".npmrc"), Path.Combine(paths.LocalAppData, "pnpm", "config", "rc") })
        {
            try
            {
                if (!File.Exists(rc)) continue;
                foreach (var line in File.ReadLines(rc))
                {
                    var at = line.IndexOf('=');
                    if (at > 0 && line[..at].Trim() == "store-dir") configured.Add(line[(at + 1)..].Trim().Trim('"').Replace('/', '\\'));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // pnpm keeps a store at the root of each other drive it has linked from.
        try
        {
            var homeDrive = Path.GetPathRoot(paths.Home);
            if (PathRules.Same(paths.Home, KnownPaths.Current.Home))
                foreach (var drive in DriveInfo.GetDrives())
                    if (drive.DriveType == DriveType.Fixed && !string.Equals(drive.Name, homeDrive, StringComparison.OrdinalIgnoreCase))
                        configured.Add(Path.Combine(drive.Name, ".pnpm-store"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var c in configured)
            stores = With(stores, c, d => new DirectoryInfo(d).EnumerateDirectories("v*").Any(v => Has(v.FullName, "files")));
        return stores;
    }

    static bool LooksLikeNuGet(string dir) =>
        Directory.EnumerateDirectories(dir).Take(20).Any(package =>
            Safely(() => Directory.EnumerateDirectories(package).Take(5).Any(version => File.Exists(Path.Combine(version, ".nupkg.metadata")))));

    static bool Has(string dir, string sub) => Directory.Exists(Path.Combine(dir, sub));

    static bool AnyChild(string dir, string pattern) => Directory.Exists(dir) &&
        Directory.EnumerateDirectories(dir).Any(d => FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(d)));

    static bool Safely(Func<bool> check)
    {
        try { return check(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}
