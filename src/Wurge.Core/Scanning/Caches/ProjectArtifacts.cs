using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Caches;

/// <summary>
/// Folders a project can rebuild (node_modules, target, obj...). A folder counts only with proof beside it,
/// and how freely it may go depends on when the project itself was last worked on.
/// </summary>
internal sealed class ProjectArtifacts(ScanContext context)
{
    const long ActiveMinimumBytes = 100_000_000;
    const int HomeDepth = 5, DriveDepth = 6, ExtraDepth = 12, ActivityLimit = 20_000;

    /// <param name="Folder">Relative to the project folder.</param>
    /// <param name="Proof">Given the project folder, is this really that artifact?</param>
    /// <param name="Rebuildable">Given the project folder, can it be recreated exactly? Needed for Safe.</param>
    sealed record Kind(string Folder, Func<string, bool> Proof, Func<string, bool> Rebuildable, SafetyLevel Level, LText Why);

    static readonly Func<string, bool> Always = _ => true;

    static readonly Kind[] Kinds =
    [
        new("node_modules", d => Has(d, "package.json"),
            d => Above(d, "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "bun.lock", "bun.lockb", "npm-shrinkwrap.json"), SafetyLevel.Safe,
            new("Installed packages. Run your package manager's install command to bring them back.",
                "Yüklü paketler. Geri getirmek için paket yöneticinizin kurulum komutunu çalıştırın.")),
        Web(".next", "Next.js"), Web(".nuxt", "Nuxt"), Web(".turbo", "Turborepo"), Web(".vite", "Vite"),
        Web(".parcel-cache", "Parcel"), Web(".svelte-kit", "SvelteKit"),
        new(@".angular\cache", d => Has(d, "angular.json"), Always, SafetyLevel.Safe, Built("Angular")),
        new("target", d => Has(d, "Cargo.toml"), d => Above(d, "Cargo.lock"), SafetyLevel.Safe, Built("Cargo")),
        new("target", d => Has(d, "pom.xml"), Always, SafetyLevel.Safe, Built("Maven")),
        Venv(".venv"), Venv("venv"),
        PyCache(".pytest_cache"), PyCache(".mypy_cache"), PyCache(".ruff_cache"),
        new("obj", DotNet, Always, SafetyLevel.Safe, Built(".NET")),
        new("bin", DotNet, Always, SafetyLevel.Medium,
            new("Compiled .NET output. A build recreates it, but settings or data files placed here by hand are not restored.",
                "Derlenmiş .NET çıktısı. Derleme yeniden oluşturur; ancak elle buraya konan ayar veya veri dosyaları geri gelmez.")),
        new(".gradle", Gradle, Always, SafetyLevel.Safe, Built("Gradle")),
        new("build", Gradle, Always, SafetyLevel.Safe, Built("Gradle")),
        new(".dart_tool", d => Has(d, "pubspec.yaml"), d => Above(d, "pubspec.lock"), SafetyLevel.Safe, Built("Dart")),
        new("build", d => Has(d, "pubspec.yaml"), Always, SafetyLevel.Safe, Built("Flutter")),
        Unity("Library"), Unity("Temp"), Unreal("Intermediate"), Unreal("DerivedDataCache"),
        new("vendor", d => Has(d, "composer.json") && Has(d, "composer.lock") && Has(d, @"vendor\autoload.php"), Always, SafetyLevel.Safe,
            new("PHP packages. Run 'composer install' to bring them back.", "PHP paketleri. Geri getirmek için 'composer install' çalıştırın.")),
    ];

    static Kind Web(string folder, string tool) => new(folder, d => Has(d, "package.json"), Always, SafetyLevel.Safe, Built(tool));

    static Kind Venv(string folder) => new(folder, d => Has(d, folder + @"\pyvenv.cfg"),
        d => Has(d, "requirements.txt") || Has(d, "poetry.lock") || Has(d, "uv.lock") || Has(d, "Pipfile.lock"), SafetyLevel.Safe,
        new("A Python virtual environment. Recreate it and install the requirements to bring it back.",
            "Bir Python sanal ortamı. Geri getirmek için yeniden oluşturup bağımlılıkları kurun."));

    static Kind PyCache(string folder) => new(folder,
        d => Has(d, folder + @"\CACHEDIR.TAG") || Has(d, "pyproject.toml") || Has(d, "setup.py"), Always, SafetyLevel.Safe,
        new("Cache of a Python checking tool. It is rebuilt on the next run.", "Bir Python denetim aracının önbelleği. Sonraki çalıştırmada yeniden oluşur."));

    static Kind Unity(string folder) => new(folder, d => Has(d, "Assets") && Has(d, "ProjectSettings"), Always, SafetyLevel.Medium,
        new("Unity's imported assets and working files. Unity rebuilds them when the project opens, which can take a long time.",
            "Unity'nin içe aktardığı varlıklar ve çalışma dosyaları. Proje açılınca yeniden oluşturulur; uzun sürebilir."));

    static Kind Unreal(string folder) => new(folder, d => HasFile(d, "*.uproject"), Always, SafetyLevel.Medium,
        new("Unreal Engine working files. They are rebuilt when the project opens, which can take a long time.",
            "Unreal Engine çalışma dosyaları. Proje açılınca yeniden oluşturulur; uzun sürebilir."));

    static LText Built(string tool) => new($"{tool} build output and cache. The next build recreates it.",
        $"{tool} derleme çıktısı ve önbelleği. Sonraki derleme yeniden oluşturur.");

    static bool DotNet(string d) => HasFile(d, "*.csproj") || HasFile(d, "*.fsproj") || HasFile(d, "*.vbproj");
    static bool Gradle(string d) => Has(d, "build.gradle") || Has(d, "build.gradle.kts");

    /// <summary>Never walked into: dependency trees, app data, cloud folders, system and installed-software folders.</summary>
    static readonly HashSet<string> NoDescend = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "venv", "AppData", "Application Data", "Library", "scoop", "anaconda3", "miniconda3", "miniforge3", "site-packages",
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information",
        "SteamLibrary", "steamapps", "iCloudDrive", "Dropbox", "Google Drive",
    };

    sealed record Found(string Project, string Path, Kind Kind, bool Extra);

    // ── Where to look ──

    IEnumerable<(string Root, int Depth, bool Extra)> Roots()
    {
        var p = context.Paths;
        foreach (var dir in Children(p.Home))
            if (CanEnter(dir)) yield return (dir, HomeDepth, false);
        foreach (var dir in new[] { p.Desktop, p.Documents, Path.Combine(p.Home, "source", "repos") })
            if (dir.Length > 0 && Directory.Exists(dir)) yield return (dir, HomeDepth, false);
        foreach (var extra in context.ExtraFolders)
            if (PathRules.Normalize(extra) is { Length: > 0 } e && Directory.Exists(e)) yield return (e, Path.GetPathRoot(e) == e ? DriveDepth : ExtraDepth, true);
    }

    /// <summary>Where projects tend to live is read first, game libraries and media last, so finds show up early.</summary>
    static int Likelihood(string dir)
    {
        var name = Path.GetFileName(dir);
        if (Likely.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase))) return 0;
        return Unlikely.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase)) ? 2 : 1;
    }

    static readonly string[] Likely = ["proje", "project", "code", "kod", "dev", "repo", "source", "src", "git", "work", "web", "app", "desktop", "masaüstü", "documents", "belgeler", "site"];
    static readonly string[] Unlikely = ["steam", "games", "oyun", "xbox", "epic", "movie", "film", "music", "müzik", "photo", "foto", "video", "backup", "yedek"];

    bool CanEnter(string dir)
    {
        var name = Path.GetFileName(dir);
        if (name.StartsWith('.') || NoDescend.Contains(name) || name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var attributes = File.GetAttributes(dir);
            if (PathRules.IsLink(dir, attributes)) return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        // A program folder (its exe beside "resources") ships its own node_modules.
        return !context.IsExcluded(dir) && !(Has(dir, "resources") && HasFile(dir, "*.exe"));
    }

    static Kind? Match(string project, string relative) =>
        Array.Find(Kinds, k => k.Folder.Equals(relative, StringComparison.OrdinalIgnoreCase) && k.Proof(project));

    // ── Scan ──

    /// <param name="batch">Gets the rows of each part of the disk as soon as that part is read.</param>
    public void Find(Action<IReadOnlyList<Row>> batch, CancellationToken ct)
    {
        Dictionary<string, Found> found = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> visited = new(StringComparer.OrdinalIgnoreCase);

        void Walk(string dir, int left, bool extra)
        {
            ct.ThrowIfCancellationRequested();
            if (visited.TryGetValue(dir, out var before) && before >= left) return;
            visited[dir] = left;
            context.Visiting?.Invoke(dir);

            var children = Children(dir);
            HashSet<string> artifacts = new(StringComparer.OrdinalIgnoreCase);
            foreach (var kind in Kinds)
            {
                var first = kind.Folder.Split('\\')[0];
                if (!children.Any(c => Path.GetFileName(c).Equals(first, StringComparison.OrdinalIgnoreCase))) continue;
                var path = Path.Combine(dir, kind.Folder);
                if (!Directory.Exists(path) || !kind.Proof(dir)) continue;
                artifacts.Add(Path.Combine(dir, first));
                if (CacheEngine.Permitted(path, context)) found.TryAdd(path, new Found(dir, path, kind, extra || InExtra(dir)));
            }
            if (left == 0) return;
            foreach (var child in children)
                if (!artifacts.Contains(child) && CanEnter(child)) Walk(child, left - 1, extra);
        }

        Dictionary<string, (bool InUse, DateTime? Used)> activity = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> handed = new(StringComparer.OrdinalIgnoreCase);
        void Flush()
        {
            List<Row> rows = [];
            foreach (var f in found.Values)
            {
                if (!handed.Add(f.Path)) continue;
                ct.ThrowIfCancellationRequested();
                if (!activity.TryGetValue(f.Project, out var a)) activity[f.Project] = a = Activity(f.Project, ct);
                if (!a.InUse) rows.Add(RowFor(f, a.Used));
            }
            if (rows.Count > 0) batch(rows);
        }

        foreach (var (root, depth, extra) in Roots())
        {
            if (context.IsExcluded(root) || PathRules.HasLinkOnTheWay(root)) continue;
            // A whole drive is read one top folder at a time, the likeliest first.
            if (Path.GetPathRoot(root) != root) Walk(root, depth, extra);
            else
            {
                Walk(root, 0, extra);
                foreach (var child in Children(root).OrderBy(Likelihood))
                {
                    if (CanEnter(child)) Walk(child, depth - 1, extra);
                    Flush();
                }
            }
            Flush();
        }
    }

    Row RowFor(Found f, DateTime? used)
    {
        var stale = IsStale(used);
        var p = context.Paths;
        var personal = !f.Extra && new[] { p.Home, p.Desktop, p.Documents }.Any(r => r.Length > 0 && PathRules.IsSameOrInside(f.Project, r))
            && !f.Project.Contains(@"\OneDrive", StringComparison.OrdinalIgnoreCase);
        var safety = f.Kind.Level == SafetyLevel.Safe && stale && personal && f.Kind.Rebuildable(f.Project) ? SafetyLevel.Safe : SafetyLevel.Medium;
        var name = Path.GetFileName(f.Project);
        var row = new Row
        {
            Id = "path:" + f.Path.ToLowerInvariant(),
            Title = new($"{name} · {f.Kind.Folder}", $"{name} · {f.Kind.Folder}"),
            Explanation = f.Kind.Why,
            Safety = safety,
            Gate = DeletionGate.ProjectArtifact,
            Glyph = "hammer",
            Kind = "projects",
            Group = f.Project,
            Caption = Caption(used),
            MinBytes = stale ? CacheEngine.MinimumBytes : ActiveMinimumBytes + 1,
        };
        row.Paths.Add(f.Path);
        return row;
    }

    bool IsStale(DateTime? used) => used is { } u && u < DateTime.Now.AddMonths(-context.StaleProjectMonths);

    static LText? Caption(DateTime? used)
    {
        if (used is not { } u) return null;
        var months = Math.Max(0, (int)((DateTime.Now - u).TotalDays / 30.44));
        return months switch
        {
            0 => new("Used this month", "Bu ay kullanıldı"),
            1 => new("Last used 1 month ago", "1 ay önce kullanıldı"),
            _ => new($"Last used {months} months ago", $"{months} ay önce kullanıldı"),
        };
    }

    bool InExtra(string project) => context.ExtraFolders.Any(e => PathRules.IsSameOrInside(project, e));

    // ── Delete-time check: the same questions, asked of one path ──

    public bool StillOffers(string path)
    {
        if (!Directory.Exists(path) || !CacheEngine.Permitted(path, context)) return false;
        foreach (var relative in Kinds.Select(k => k.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!path.EndsWith("\\" + relative, StringComparison.OrdinalIgnoreCase)) continue;
            var project = path[..^(relative.Length + 1)];
            if (Match(project, relative) is not { } kind || !Reachable(project)) continue;
            var (inUse, used) = Activity(project, CancellationToken.None);
            if (inUse) return false;
            var row = RowFor(new Found(project, path, kind, InExtra(project)), used);
            return FolderSizer.Measure(path).Bytes >= row.MinBytes;
        }
        return false;
    }

    /// <summary>Whether the walk would arrive at this folder from one of its starting points.</summary>
    bool Reachable(string project)
    {
        foreach (var (root, depth, _) in Roots())
        {
            if (context.IsExcluded(root) || !PathRules.IsSameOrInside(project, root) || PathRules.HasLinkOnTheWay(root)) continue;
            if (PathRules.Same(project, root)) return true;
            var parts = project[PathRules.Normalize(root)!.Length..].TrimStart('\\').Split('\\');
            if (parts.Length > depth) continue;
            var current = PathRules.Normalize(root)!;
            var ok = true;
            foreach (var part in parts)
            {
                var parent = current;
                current = Path.Combine(current, part);
                var insideArtifact = Kinds.Any(k => k.Folder.Split('\\')[0].Equals(part, StringComparison.OrdinalIgnoreCase)
                    && Directory.Exists(Path.Combine(parent, k.Folder)) && k.Proof(parent));
                if (insideArtifact || !CanEnter(current)) { ok = false; break; }
            }
            if (ok) return true;
        }
        return false;
    }

    // ── When was the project last worked on ──

    static readonly HashSet<string> NotEdited = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "venv", "DerivedDataCache",
    };

    (bool InUse, DateTime? Used) Activity(string project, CancellationToken ct)
    {
        DateTime? newest = null;
        void See(DateTime t) { if (newest is null || t > newest) newest = t; }

        // Git may sit above the project in a monorepo; a repository at home itself says nothing.
        for (var dir = project; dir is not null && !PathRules.Same(dir, context.Paths.Home) && Path.GetPathRoot(dir) != dir; dir = Path.GetDirectoryName(dir))
        {
            var git = Path.Combine(dir, ".git");
            if (!Directory.Exists(git) && !File.Exists(git)) continue;
            if (File.Exists(Path.Combine(git, "index.lock"))) return (true, null);
            foreach (var file in new[] { "index", "HEAD", @"logs\HEAD", "FETCH_HEAD", "ORIG_HEAD" })
                if (File.Exists(Path.Combine(git, file))) See(File.GetLastWriteTime(Path.Combine(git, file)));
            break;
        }

        var cutoff = DateTime.Now.AddMonths(-context.StaleProjectMonths);
        var read = 0;
        Stack<string> stack = new([project]);
        while (stack.Count > 0 && !(newest > cutoff))
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            context.Visiting?.Invoke(dir);
            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    // Too big to read through: treat it as in recent use, so it is only ever "Check First".
                    if (++read > ActivityLimit) return (false, DateTime.Now);
                    if (entry is DirectoryInfo sub)
                    {
                        if ((sub.Attributes & FileAttributes.ReparsePoint) != 0 && PathRules.IsLink(sub.FullName, sub.Attributes)) continue;
                        if (NotEdited.Contains(sub.Name) || Match(dir, sub.Name) is not null
                            || (sub.Name.Equals(".angular", StringComparison.OrdinalIgnoreCase) && Has(dir, "angular.json"))) continue;
                        stack.Push(sub.FullName);
                    }
                    else See(entry.LastWriteTime);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return (false, newest);
    }

    static bool Has(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        return File.Exists(path) || Directory.Exists(path);
    }

    static bool HasFile(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A lockfile here or, for workspaces, a few folders up.</summary>
    static bool Above(string dir, params string[] names)
    {
        var current = dir;
        for (var i = 0; i < 4 && current is not null; i++, current = Path.GetDirectoryName(current))
            if (names.Any(n => File.Exists(Path.Combine(current, n)))) return true;
        return false;
    }

    static string[] Children(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
