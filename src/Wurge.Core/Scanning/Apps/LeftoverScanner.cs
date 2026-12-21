using Wurge.Core.Models;
using Wurge.Core.Safety;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Apps;

/// <summary>Data folders apps leave behind. Every rule leans towards "somebody still owns this".</summary>
public sealed class LeftoverScanner(
    IRegistrySource? registry = null, IStorePackageSource? store = null, IProcessSource? processes = null,
    Func<string, bool>? isFixedDrive = null) : IItemScanner
{
    const long MinBytes = 100_000;
    static readonly TimeSpan Untouched = TimeSpan.FromDays(30);

    readonly IRegistrySource _registry = registry ?? new WindowsRegistrySource();
    readonly IStorePackageSource _store = store ?? new WindowsStorePackageSource();
    readonly IProcessSource _processes = processes ?? new WindowsProcessSource();
    readonly Func<string, bool> _isFixedDrive = isFixedDrive ?? FixedDrive;

    static bool FixedDrive(string root)
    {
        try { var d = new DriveInfo(root); return d.DriveType == DriveType.Fixed && d.IsReady; }
        catch { return false; }
    }

    static string[] Roots(KnownPaths p) =>
        [p.RoamingAppData, p.LocalAppData, p.LocalLow, p.ProgramData, Path.Combine(p.LocalAppData, "Programs")];

    // ---- What installed apps claim ----

    sealed class Claims
    {
        public readonly HashSet<string> Names = new(StringComparer.Ordinal);
        public readonly HashSet<string> Publishers = new(StringComparer.Ordinal);
        public readonly List<string> Locations = [];

        public void Add(InstalledApp app)
        {
            foreach (var key in AppNames.MatchKeys(app)) Names.Add(key);
            // Every word too: "Visual Studio Code" keeps "Code", "Firefox Nightly" keeps "Firefox".
            var words = AppNames.StripVersion(app.Name).Split([' ', '-', '_', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < words.Length; i++)
            {
                Names.Add(AppNames.Key(words[i]));
                if (i > 0) Names.Add(AppNames.Key(string.Concat(words[..(i + 1)])));
            }
            if (app.Publisher is { } publisher) Publishers.Add(AppNames.PublisherKey(publisher));
            if (app.PackageFullName?.Split('_')[0] is { } package)
                foreach (var part in package.Split('.')) Names.Add(AppNames.Key(part));
            foreach (var path in new[] { app.InstallLocation, app.IconPath })
                if (PathRules.Normalize(path) is { Length: > 3 } full) Locations.Add(full);
        }

        public bool Name(string folder) => Names.Contains(AppNames.Key(folder)) || Names.Contains(AppNames.Key(AppNames.StripVersion(folder)));
        public bool Publisher(string folder) => Publishers.Contains(AppNames.PublisherKey(folder));
        public bool Path(string folder) => Locations.Any(l => PathRules.IsSameOrInside(l, folder));
    }

    static Claims ClaimsOf(IEnumerable<InstalledApp> apps)
    {
        var claims = new Claims();
        foreach (var app in apps) claims.Add(app);
        return claims;
    }

    // ---- Uninstalling one app ----

    /// <summary>Folders that carry exactly this app's name. Shown right after its uninstaller ran.</summary>
    public IReadOnlyList<ScanItem> FindForApp(InstalledApp app, IReadOnlyList<InstalledApp> allApps, ScanContext ctx, CancellationToken ct)
    {
        var others = ClaimsOf(allApps.Where(a => a.Id != app.Id));
        var keys = AppNames.MatchKeys(app);
        var publisher = app.Publisher is null ? null : AppNames.PublisherKey(app.Publisher);
        var safety = new DeletionSafety(ctx.Paths);
        var result = new Dictionary<string, ScanItem>(StringComparer.OrdinalIgnoreCase);

        bool Matches(string name) => AppNames.IsUsable(name)
            && (keys.Contains(AppNames.Key(name)) || keys.Contains(AppNames.Key(AppNames.StripVersion(name))));

        void Offer(string folder)
        {
            if (others.Path(folder) || !Allowed(folder, ctx, safety)) return;
            var size = FolderSizer.Measure(folder, ct);
            if (size.Bytes < MinBytes) return;
            result[folder] = Item(folder, size,
                new LText($"Data folder {app.Name} created. It can hold settings, so check it before removing.",
                    $"{app.Name} uygulamasının oluşturduğu veri klasörü. Ayarları barındırabilir; kaldırmadan önce kontrol edin."));
        }

        foreach (var root in Roots(ctx.Paths))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var child in Folders(root))
            {
                var name = Path.GetFileName(child);
                if (Matches(name) && !others.Name(name) && !others.Publisher(name)) Offer(child);
                else if (publisher is not null && !AppNames.IsReserved(name) && AppNames.PublisherKey(name) == publisher)
                    foreach (var grand in Folders(child))
                    {
                        var leaf = Path.GetFileName(grand);
                        if (Matches(leaf) && !others.Name(leaf)) Offer(grand);
                    }
            }
        }
        return result.Values.OrderByDescending(i => i.SizeBytes).ToList();
    }

    // ---- Orphans ----

    public Task<IReadOnlyList<ScanItem>> ScanAsync(ScanContext context, CancellationToken ct) => Task.Run<IReadOnlyList<ScanItem>>(() =>
    {
        var apps = new InstalledAppScanner(_registry, _store, context.Paths);
        var installed = apps.List(ct);
        // A broken view of what is installed would turn everything into an orphan.
        if (installed.Count == 0) return [];
        var claims = ClaimsOf(installed);
        var traces = new ProgramEvidence(_registry, context.Paths, _isFixedDrive).Collect(apps.ReadUserAssist(), ct);

        // Every program that still exists claims its names.
        var alive = new HashSet<string>(StringComparer.Ordinal);
        var alivePublishers = new HashSet<string>(StringComparer.Ordinal);
        var alivePaths = new List<string>();
        void Alive(string name) => alive.Add(AppNames.Key(name));
        foreach (var t in traces.Where(t => !t.Gone && File.Exists(t.Path)))
        {
            foreach (var n in t.Names) Alive(n);
            if (t.Publisher is not null) alivePublishers.Add(AppNames.PublisherKey(t.Publisher));
            alivePaths.Add(t.Path);
        }
        foreach (var p in _processes.List(true))
        {
            Alive(p.Name);
            if (p.Path is not null) alivePaths.Add(p.Path);
        }
        var programs = Path.Combine(context.Paths.LocalAppData, "Programs");
        var remnants = new List<string>();
        var installFolders = new[] { context.Paths.ProgramFiles, context.Paths.ProgramFilesX86, programs }
            .SelectMany(root => Folders(root).Select(folder => (Root: root, Folder: folder))).ToList();
        Parallel.ForEach(installFolders, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 6 }, entry =>
        {
            var exes = ProgramEvidence.Files(entry.Folder, "*.exe", 2).Take(100)
                .Where(e => !Path.GetFileName(e).StartsWith("unins", StringComparison.OrdinalIgnoreCase)).ToList();
            lock (alive)
            {
                // An empty folder, or one with only its uninstaller, under Local\Programs is what a removed app leaves.
                if (exes.Count == 0 && PathRules.Same(entry.Root, programs) && !ProgramEvidence.Files(entry.Folder, "*.exe", 8).Any(e => !Path.GetFileName(e).StartsWith("unins", StringComparison.OrdinalIgnoreCase)))
                {
                    remnants.Add(Path.GetFileName(entry.Folder));
                    return;
                }
                Alive(Path.GetFileName(entry.Folder));
                foreach (var e in exes) Alive(Path.GetFileNameWithoutExtension(e));
            }
        });

        var gone = new Dictionary<string, string?>(StringComparer.Ordinal); // name -> publisher
        foreach (var t in traces.Where(t => t.Gone))
            foreach (var n in t.Names.Where(AppNames.IsUsable))
            {
                var key = AppNames.Key(n);
                if (!gone.TryGetValue(key, out var known) || known is null) gone[key] = t.Publisher;
            }
        foreach (var r in remnants.Where(AppNames.IsUsable)) gone.TryAdd(AppNames.Key(r), null);

        var goneVendors = gone.Values.OfType<string>().Select(AppNames.PublisherKey).ToHashSet(StringComparer.Ordinal);
        var safety = new DeletionSafety(context.Paths);
        var result = new List<ScanItem>();
        var cutoff = DateTime.Now - Untouched;

        void Offer(string folder)
        {
            var name = Path.GetFileName(folder);
            if (!AppNames.IsUsable(name) || !gone.ContainsKey(AppNames.Key(name))) return;
            if (claims.Name(name) || claims.Publisher(name) || claims.Path(folder)) return;
            if (alive.Contains(AppNames.Key(name)) || alivePublishers.Contains(AppNames.PublisherKey(name))) return;
            if (alivePaths.Any(p => PathRules.IsInside(p, folder))) return;
            if (!Allowed(folder, context, safety)) return;
            var size = FolderSizer.Measure(folder, ct);
            if (size.Bytes < MinBytes || size.Incomplete) return;
            var newest = size.NewestWrite ?? SafeWriteTime(folder);
            if (newest > cutoff || HoldsProgramOrSaves(folder, ct)) return;
            var item = Item(folder, size, new LText(
                $"Left behind by {name}, a program that is no longer on this PC. It may still hold settings or work.",
                $"Artık bu bilgisayarda bulunmayan {name} programından kalan klasör. Hâlâ ayar veya çalışma dosyası içerebilir."));
            lock (result) result.Add(item);
            context.OnFound?.Invoke(item);
        }

        foreach (var root in Roots(context.Paths).Where(r => !PathRules.Same(r, programs)))
            foreach (var child in Folders(root))
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(child);
                if (!gone.ContainsKey(AppNames.Key(name)) && !AppNames.IsReserved(name) && goneVendors.Contains(AppNames.PublisherKey(name)))
                    foreach (var grand in Folders(child)) Offer(grand);
                else Offer(child);
            }
        return result.OrderByDescending(i => i.SizeBytes).ToList();
    }, ct);

    static DateTime SafeWriteTime(string folder)
    {
        try { return Directory.GetLastWriteTime(folder); } catch { return DateTime.Now; }
    }

    /// <summary>A program still living inside, or game saves: not an orphan we may offer.</summary>
    static bool HoldsProgramOrSaves(string folder, CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
        };
        try
        {
            var seen = 0;
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
            {
                ct.ThrowIfCancellationRequested();
                if (++seen > 50_000) return true;
                if (entry is DirectoryInfo)
                {
                    if (entry.Name.ToLowerInvariant() is "saves" or "savegames" or "saved games" or "savedata" or ".git" or "wallets") return true;
                }
                else if (entry.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) || entry.Name.Equals("wallet.dat", StringComparison.OrdinalIgnoreCase)
                    || entry.Extension.Equals(".sav", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch (OperationCanceledException) { throw; }
        catch { return true; }
    }

    // ---- Delete-time check ----

    public bool StillOffers(string path, ScanContext context)
    {
        try
        {
            if (PathRules.Normalize(path) is not { } folder || !Directory.Exists(folder)) return false;
            var parent = Path.GetDirectoryName(folder);
            if (parent is null) return false;
            var roots = Roots(context.Paths);
            var direct = roots.Any(r => PathRules.Same(r, parent));
            var name = Path.GetFileName(folder);
            string? vendor = null;
            if (!direct)
            {
                var grand = Path.GetDirectoryName(parent);
                if (grand is null || !roots.Any(r => PathRules.Same(r, grand))) return false;
                vendor = Path.GetFileName(parent);
                if (AppNames.IsReserved(vendor) || AppNames.IsGeneric(vendor)) return false;
            }
            if (!AppNames.IsUsable(name) || !Allowed(folder, context, new DeletionSafety(context.Paths))) return false;

            var installed = new InstalledAppScanner(_registry, _store, context.Paths).List(CancellationToken.None);
            if (installed.Count == 0) return false;
            var claims = ClaimsOf(installed);
            if (claims.Name(name) || claims.Path(folder)) return false;
            if (direct && claims.Publisher(name)) return false;
            return !_processes.List(true).Any(p => AppNames.Key(p.Name) == AppNames.Key(name)
                || p.Path is not null && PathRules.IsInside(p.Path, folder));
        }
        catch { return false; }
    }

    // ---- Shared ----

    static bool Allowed(string folder, ScanContext ctx, DeletionSafety safety)
    {
        if (ctx.IsExcluded(folder) || ctx.Excluded.Any(e => PathRules.IsInside(e, folder))) return false;
        return safety.Evaluate(folder, DeletionGate.AppLeftover, false, _ => true).Allowed;
    }

    static ScanItem Item(string folder, FolderSize size, LText explanation)
    {
        var name = Path.GetFileName(folder);
        return new ScanItem
        {
            Id = "path:" + folder.ToLowerInvariant(),
            Title = new LText(name, name),
            Explanation = explanation,
            Caption = name.Contains("cache", StringComparison.OrdinalIgnoreCase)
                ? new LText("Caches", "Önbellek") : new LText("Settings and data", "Ayarlar ve veriler"),
            Safety = SafetyLevel.Medium,
            Gate = DeletionGate.AppLeftover,
            Paths = [folder],
            SizeBytes = size.Bytes,
            Modified = size.NewestWrite,
        };
    }

    /// <summary>Real sub-folders: links and unreadable ones are left out.</summary>
    static IEnumerable<string> Folders(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return [];
            return new DirectoryInfo(root)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System })
                .Select(d => d.FullName).ToList();
        }
        catch { return []; }
    }
}
