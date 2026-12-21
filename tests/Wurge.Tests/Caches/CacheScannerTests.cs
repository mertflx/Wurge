using Wurge.Core.Models;
using Wurge.Core.Scanning;
using Wurge.Core.Scanning.Caches;
using Wurge.Core.Util;

namespace Wurge.Tests.Caches;

public sealed class CacheScannerTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "wurge-caches-" + Guid.NewGuid().ToString("N"));
    readonly KnownPaths _paths;

    public CacheScannerTests()
    {
        var home = Path.Combine(_root, "home");
        string H(params string[] p) => Path.Combine([home, .. p]);
        _paths = new KnownPaths
        {
            Home = home,
            LocalAppData = H("AppData", "Local"),
            RoamingAppData = H("AppData", "Roaming"),
            ProgramData = Path.Combine(_root, "ProgramData"),
            Windows = Path.Combine(_root, "Windows"),
            ProgramFiles = Path.Combine(_root, "Program Files"),
            ProgramFilesX86 = Path.Combine(_root, "Program Files (x86)"),
            Desktop = H("Desktop"),
            Documents = H("Documents"),
            Downloads = H("Downloads"),
            Pictures = H("Pictures"),
            Videos = H("Videos"),
            Music = H("Music"),
            Temp = H("AppData", "Local", "Temp"),
        };
        foreach (var d in new[] { _paths.Home, _paths.LocalAppData, _paths.RoamingAppData, _paths.Temp, _paths.Documents, _paths.Desktop })
            Directory.CreateDirectory(d);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    ScanContext Context(params string[] excluded) => new() { Paths = _paths, Excluded = excluded };

    static string Write(string path, int bytes = 2_000_000, int ageDays = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        if (ageDays > 0) Age(path, ageDays);
        return path;
    }

    static void Age(string path, int days)
    {
        var t = DateTime.Now.AddDays(-days);
        if (Directory.Exists(path))
        {
            Directory.SetCreationTime(path, t);
            Directory.SetLastWriteTime(path, t);
        }
        else
        {
            File.SetCreationTime(path, t);
            File.SetLastWriteTime(path, t);
        }
    }

    static string Text(string path, int ageDays = 0) => Write(path, 10, ageDays);

    static DevToolScanner Dev(params (string, string)[] env) =>
        new(name => env.FirstOrDefault(e => e.Item1 == name).Item2);

    static List<string> AllPaths(IEnumerable<ScanItem> items) => items.SelectMany(i => i.Paths).ToList();

    static void AssertExact(IItemScanner scanner, ScanContext context, IReadOnlyList<ScanItem> items)
    {
        var paths = AllPaths(items);
        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            Assert.True(scanner.StillOffers(path, context), "should offer " + path);
            var parent = Path.GetDirectoryName(path)!;
            if (!paths.Contains(parent)) Assert.False(scanner.StillOffers(parent, context), "parent " + parent);
            Assert.False(scanner.StillOffers(path + "x", context), "lookalike of " + path);
            Assert.False(scanner.StillOffers(Path.Combine(parent, "sibling"), context), "sibling of " + path);
            Assert.False(scanner.StillOffers(Path.Combine(path, "child"), context), "child of " + path);
        }
    }

    [Fact]
    public async Task Chrome_offers_cache_but_never_profile_data()
    {
        var profile = Path.Combine(_paths.LocalAppData, "Google", "Chrome", "User Data", "Default");
        var cache = Path.GetDirectoryName(Write(Path.Combine(profile, "Cache", "data_1")))!;
        var cookies = Write(Path.Combine(profile, "Network", "Cookies"));
        var login = Write(Path.Combine(profile, "Login Data"));
        var storage = Path.GetDirectoryName(Write(Path.Combine(profile, "Local Storage", "x.ldb")))!;
        var scanner = new AppCacheScanner();

        var items = await scanner.ScanAsync(Context(), default);

        var chrome = Assert.Single(items);
        Assert.Equal("chrome", chrome.Id);
        Assert.Equal([cache], chrome.Paths);
        Assert.Equal(DeletionGate.Cache, chrome.Gate);
        AssertExact(scanner, Context(), items);
        foreach (var no in new[] { cookies, login, storage, profile, Path.GetDirectoryName(profile)! })
            Assert.False(scanner.StillOffers(no, Context()), no);
    }

    [Fact]
    public async Task Electron_apps_need_both_a_settings_file_and_a_cache()
    {
        var app = Path.Combine(_paths.RoamingAppData, "SomeApp");
        Text(Path.Combine(app, "Preferences"));
        Write(Path.Combine(app, "Cache", "Cache_Data", "f_1"));
        Write(Path.Combine(app, "Partitions", "main", "Code Cache", "js", "a"));
        Write(Path.Combine(app, "Local Storage", "a.ldb"));
        var notElectron = Path.Combine(_paths.RoamingAppData, "Other");
        Write(Path.Combine(notElectron, "Cache", "Cache_Data", "f_1"));
        var ownData = Path.Combine(_paths.RoamingAppData, "Editor");
        Text(Path.Combine(ownData, "Preferences"));
        Write(Path.Combine(ownData, "Cache", "my-drawing.bin"));
        var scanner = new AppCacheScanner();

        var items = await scanner.ScanAsync(Context(), default);

        var item = Assert.Single(items);
        Assert.Equal("path:" + app.ToLowerInvariant(), item.Id);
        Assert.Equal(2, item.Paths.Count);
        AssertExact(scanner, Context(), items);
        Assert.False(scanner.StillOffers(Path.Combine(ownData, "Cache"), Context()));
        Assert.False(scanner.StillOffers(Path.Combine(notElectron, "Cache"), Context()));
    }

    [Fact]
    public async Task Temp_offers_only_entries_older_than_a_week()
    {
        var old = Write(Path.Combine(_paths.Temp, "old.tmp"), ageDays: 9);
        var fresh = Write(Path.Combine(_paths.Temp, "fresh.tmp"));
        var mixed = Path.Combine(_paths.Temp, "mixed");
        Write(Path.Combine(mixed, "new.bin"));
        Age(mixed, 3);
        var scanner = new AppCacheScanner();

        var items = await scanner.ScanAsync(Context(), default);

        Assert.Equal([old], AllPaths(items));
        Assert.True(scanner.StillOffers(old, Context()));
        foreach (var no in new[] { fresh, mixed, _paths.Temp })
            Assert.False(scanner.StillOffers(no, Context()), no);
    }

    [Fact]
    public async Task Excluded_folders_are_left_alone()
    {
        var cache = Path.GetDirectoryName(Write(Path.Combine(_paths.LocalAppData, "CrashDumps", "a.dmp")))!;
        var scanner = new AppCacheScanner();
        Assert.Equal([cache], AllPaths(await scanner.ScanAsync(Context(), default)));

        foreach (var context in new[] { Context(cache), Context(_paths.LocalAppData), Context(Path.Combine(cache, "a.dmp")) })
        {
            Assert.Empty(await scanner.ScanAsync(context, default));
            Assert.False(scanner.StillOffers(cache, context));
        }
    }

    string Project(string name, int ageDays, bool lockfile = true, bool manifest = true, long size = 2_000_000)
    {
        var dir = Path.Combine(_paths.Home, "code", name);
        Text(Path.Combine(dir, "index.js"), ageDays);
        if (manifest) Text(Path.Combine(dir, "package.json"), ageDays);
        if (lockfile) Text(Path.Combine(dir, "package-lock.json"), ageDays);
        Write(Path.Combine(dir, "node_modules", "dep", "index.js"), (int)size);
        return Path.Combine(dir, "node_modules");
    }

    [Fact]
    public async Task Project_safety_follows_age_and_lockfile()
    {
        var stale = Project("stale", 400);
        var noLock = Project("nolock", 400, lockfile: false);
        var activeSmall = Project("active", 0);
        var activeBig = Project("big", 0, size: 101_000_000);
        var noManifest = Project("bare", 400, manifest: false);
        var scanner = Dev();

        var items = await scanner.ScanAsync(Context(), default);

        Assert.Equal(new[] { activeBig, noLock, stale }.Order(), AllPaths(items).Order());
        ScanItem For(string p) => items.Single(i => i.Paths[0] == p);
        Assert.Equal(SafetyLevel.Safe, For(stale).Safety);
        Assert.Equal(SafetyLevel.Medium, For(noLock).Safety);
        Assert.Equal(SafetyLevel.Medium, For(activeBig).Safety);
        Assert.Equal("projects", For(stale).Kind);
        Assert.Equal(DeletionGate.ProjectArtifact, For(stale).Gate);
        Assert.Equal(Path.GetDirectoryName(stale), For(stale).Group);
        Assert.EndsWith("ay önce kullanıldı", For(stale).Caption!.Tr);
        AssertExact(scanner, Context(), items);
        Assert.False(scanner.StillOffers(activeSmall, Context()));
        Assert.False(scanner.StillOffers(noManifest, Context()));
        Assert.False(scanner.StillOffers(stale, Context(Path.GetDirectoryName(stale)!)));
    }

    [Fact]
    public async Task Extra_folders_are_always_check_first()
    {
        var dir = Path.Combine(_root, "drive", "p");
        Text(Path.Combine(dir, "package.json"), 400);
        Text(Path.Combine(dir, "package-lock.json"), 400);
        Write(Path.Combine(dir, "node_modules", "a"));
        var context = Context() with { ExtraFolders = [Path.Combine(_root, "drive")] };

        var item = Assert.Single(await Dev().ScanAsync(context, default));

        Assert.Equal(SafetyLevel.Medium, item.Safety);
        Assert.True(Dev().StillOffers(item.Paths[0], context));
        Assert.False(Dev().StillOffers(item.Paths[0], Context()));
    }

    [Fact]
    public async Task Tool_caches_are_found_and_exact()
    {
        Write(Path.Combine(_paths.LocalAppData, "npm-cache", "_cacache", "content-v2", "a"));
        Write(Path.Combine(_paths.Home, ".cargo", "registry", "cache", "a.crate"));
        Write(Path.Combine(_paths.Home, ".nuget", "packages", "a", "1.0.0", "a.dll"));
        var moved = Path.Combine(_root, "moved-pip");
        Write(Path.Combine(moved, "wheels", "a.whl"));
        var scanner = Dev(("PIP_CACHE_DIR", moved));

        var items = await scanner.ScanAsync(Context(), default);

        Assert.Equal(["cargo-registry", "npm-cache", "nuget-packages", "pip-cache"], items.Select(i => i.Id).Order());
        Assert.All(items, i => Assert.Equal("tools", i.Kind));
        AssertExact(scanner, Context(), items);
    }

    [Theory]
    [InlineData("home")]
    [InlineData("documents")]
    [InlineData("inside documents")]
    [InlineData("drive")]
    public async Task Environment_override_pointing_at_user_folders_is_ignored(string where)
    {
        var target = where switch
        {
            "home" => _paths.Home,
            "documents" => _paths.Documents,
            "inside documents" => Path.Combine(_paths.Documents, "cache"),
            _ => Path.GetPathRoot(_paths.Home)!,
        };
        if (where != "drive")
        {
            // Make it look like a cache, so only the location rules it out.
            Write(Path.Combine(target, "wheels", "a.whl"));
            Write(Path.Combine(target, "cache", "download", "a"));
        }
        var scanner = Dev(("PIP_CACHE_DIR", target), ("GOMODCACHE", target), ("NUGET_PACKAGES", target));

        var items = await scanner.ScanAsync(Context(), default);

        Assert.Empty(items);
        Assert.False(scanner.StillOffers(target, Context()));
        Assert.False(scanner.StillOffers(Path.Combine(target, "wheels"), Context()));
    }

    [Fact]
    public void Every_rule_has_both_languages_and_a_real_icon()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        var repo = Environment.GetEnvironmentVariable("WURGE_REPO");
        while (repo is null && dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "Wurge.App", "ui", "icons", "brand"))) repo = dir.FullName;
            dir = dir.Parent;
        }
        Assert.NotNull(repo);
        foreach (var rule in CacheCatalog.Rules)
        {
            Assert.False(string.IsNullOrWhiteSpace(rule.Title.En) || string.IsNullOrWhiteSpace(rule.Title.Tr), rule.Key);
            Assert.False(string.IsNullOrWhiteSpace(rule.Explanation.En) || string.IsNullOrWhiteSpace(rule.Explanation.Tr), rule.Key);
            if (rule.Brand is { } brand)
                Assert.True(File.Exists(Path.Combine(repo, "src", "Wurge.App", "ui", "icons", "brand", brand + ".png")), brand);
        }
        Assert.Equal(CacheCatalog.Rules.Count, CacheCatalog.Rules.Select(r => r.Key).Distinct().Count());
    }
}
