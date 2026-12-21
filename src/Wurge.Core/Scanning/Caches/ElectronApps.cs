using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Caches;

/// <summary>
/// Electron and embedded-Chromium apps, recognised by shape: a settings file ("Local State" or "Preferences")
/// beside a Chromium cache folder, directly under Roaming or Local AppData.
/// </summary>
internal static class ElectronApps
{
    sealed record Known(string Key, string Name, string? Brand, string[] Processes);

    static readonly Dictionary<string, Known> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["discord"] = new("discord", "Discord", "discord", ["Discord"]),
        ["discordcanary"] = new("discord-canary", "Discord Canary", "discord", ["DiscordCanary"]),
        ["discordptb"] = new("discord-ptb", "Discord PTB", "discord", ["DiscordPTB"]),
        ["Slack"] = new("slack", "Slack", "slack", ["slack"]),
        ["Teams"] = new("teams-classic", "Microsoft Teams (classic)", null, ["Teams"]),
        ["Code"] = new("vscode", "VS Code", null, ["Code"]),
        ["Code - Insiders"] = new("vscode-insiders", "VS Code Insiders", null, ["Code - Insiders"]),
        ["Cursor"] = new("cursor", "Cursor", "cursor", ["Cursor"]),
        ["Claude"] = new("claude", "Claude", "anthropic", ["claude"]),
        ["Notion"] = new("notion", "Notion", "notion", ["Notion"]),
        ["obsidian"] = new("obsidian", "Obsidian", null, ["Obsidian"]),
        ["Figma"] = new("figma", "Figma", "figma", ["Figma"]),
        ["Postman"] = new("postman", "Postman", null, ["Postman"]),
        ["Signal"] = new("signal", "Signal", null, ["Signal"]),
        ["WhatsApp"] = new("whatsapp", "WhatsApp", "whatsapp", ["WhatsApp"]),
        ["Linear"] = new("linear", "Linear", "linear", ["Linear"]),
        ["GitHub Desktop"] = new("github-desktop", "GitHub Desktop", "github", ["GitHubDesktop"]),
    };

    /// <summary>Folders with their own rules, or that hold many apps' data.</summary>
    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "Google", "Microsoft", "BraveSoftware", "Vivaldi", "Opera Software", "Mozilla", "zen", "Packages", "Temp", "Programs",
        "Spotify", "Steam", "EpicGamesLauncher", "Battle.net",
    };

    // The three that prove the shape come last, so they are still there while the others are removed.
    static readonly string[] Subs =
    [
        "Service Worker/CacheStorage", "Service Worker/ScriptCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache",
        "GrShaderCache", "ShaderCache", "GraphiteDawnCache", "Cache", "Code Cache", "GPUCache",
    ];

    public static IEnumerable<Row> Find(ScanContext context)
    {
        var rows = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { context.Paths.RoamingAppData, context.Paths.LocalAppData })
        {
            foreach (var app in Folders(root))
            {
                var name = Path.GetFileName(app);
                if (Skip.Contains(name) || !IsChromiumApp(app)) continue;
                var known = Names.GetValueOrDefault(name);
                var owners = new[] { app }.Concat(Folders(Path.Combine(app, "Partitions")));
                var found = owners.SelectMany(o => Subs.Select(s => Path.GetFullPath(Path.Combine(o, s))))
                    .Where(p => Offered(app, p, known is not null, context)).ToList();
                if (found.Count == 0) continue;
                var row = NewRow(app, name, known);
                if (!rows.TryGetValue(row.Id, out var existing)) rows[row.Id] = existing = row;
                existing.Paths.AddRange(found);
            }
        }
        return rows.Values;
    }

    public static bool StillOffers(string path, ScanContext context)
    {
        foreach (var root in new[] { context.Paths.RoamingAppData, context.Paths.LocalAppData })
        {
            if (!PathRules.IsInside(path, root)) continue;
            var parts = path[PathRules.Normalize(root)!.Length..].TrimStart('\\').Split('\\');
            if (parts.Length < 2 || Skip.Contains(parts[0])) continue;
            var app = Path.Combine(root, parts[0]);
            var start = parts.Length > 3 && parts[1].Equals("Partitions", StringComparison.OrdinalIgnoreCase) ? 3 : 1;
            var sub = string.Join('/', parts[start..]);
            if (Subs.Contains(sub, StringComparer.OrdinalIgnoreCase) && IsChromiumApp(app)
                && Offered(app, path, Names.ContainsKey(parts[0]), context))
                return true;
        }
        return false;
    }

    static bool Offered(string app, string path, bool known, ScanContext context)
    {
        if (!Directory.Exists(path) || !CacheEngine.Permitted(path, context)) return false;
        if (known) return true;
        // An app we don't know may use these names for its own data: ask for Chromium's own layout.
        var name = Path.GetFileName(path);
        if (path.Contains(@"\Service Worker\", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Equals("Cache", StringComparison.OrdinalIgnoreCase))
            return Directory.Exists(Path.Combine(path, "Cache_Data")) || File.Exists(Path.Combine(path, "data_0"));
        if (name.Equals("Code Cache", StringComparison.OrdinalIgnoreCase))
            return Directory.Exists(Path.Combine(path, "js")) || Directory.Exists(Path.Combine(path, "wasm"));
        return File.Exists(Path.Combine(path, "data_0")) || File.Exists(Path.Combine(path, "index"))
            || Directory.Exists(Path.Combine(path, "data")) || IsEmpty(path);
    }

    static bool IsChromiumApp(string app) =>
        (File.Exists(Path.Combine(app, "Local State")) || File.Exists(Path.Combine(app, "Preferences")))
        && (Directory.Exists(Path.Combine(app, "Cache")) || Directory.Exists(Path.Combine(app, "Code Cache"))
            || Directory.Exists(Path.Combine(app, "GPUCache")));

    static Row NewRow(string app, string folder, Known? known)
    {
        var name = known?.Name ?? folder;
        return new Row
        {
            Id = known?.Key ?? "path:" + app.ToLowerInvariant(),
            Title = new($"{name} Cache", $"{name} Önbelleği"),
            Explanation = new($"Web content and graphics {name} has cached. Safe to clean; your settings and sign-in stay, and it rebuilds as you use the app.",
                $"{name} uygulamasının önbelleğe aldığı web içeriği ve görseller. Temizlemek güvenlidir; ayarlarınız ve oturumunuz kalır, uygulamayı kullandıkça yeniden oluşur."),
            Safety = SafetyLevel.Safe,
            Brand = known?.Brand,
            Glyph = "globe",
            OwnerProcesses = known?.Processes ?? [folder],
        };
    }

    static bool IsEmpty(string path)
    {
        try { return !Directory.EnumerateFileSystemEntries(path).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static IEnumerable<string> Folders(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
