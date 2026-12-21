using System.Text.RegularExpressions;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Apps;

/// <summary>A program Windows remembers, and whether its file is still there.</summary>
internal sealed record ProgramTrace(string Path, IReadOnlyList<string> Names, string? Publisher, bool Gone);

/// <summary>Collects every place Windows keeps the path of a program that ran or was installed.</summary>
internal sealed partial class ProgramEvidence(IRegistrySource registry, KnownPaths paths, Func<string, bool> isFixedDrive)
{
    public List<ProgramTrace> Collect(IReadOnlyList<(string Name, DateTime When)> userAssist, CancellationToken ct)
    {
        var traces = new List<ProgramTrace>();
        var companies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? file, string? publisher, params string?[] names)
        {
            if (file is null) return;
            file = Environment.ExpandEnvironmentVariables(file.Trim().Trim('"'));
            if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || PathRules.Normalize(file) is not { } full) return;
            if (full.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return;
            var gone = IsGone(full);
            if (gone is null) return;

            var all = new List<string>();
            var stem = System.IO.Path.GetFileNameWithoutExtension(full);
            all.Add(stem);
            var parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(full));
            // The folder names the app only when the program is called the same, or sits in an install root.
            if (parent is { Length: > 0 } && (AppNames.Key(parent) == AppNames.Key(stem) || IsInstallRoot(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(full)))))
                all.Add(parent);
            foreach (var n in names)
                if (n is { Length: > 0 }) all.Add(AppNames.StripVersion(n));
            traces.Add(new(full, all, publisher, gone.Value && LooksInstalled(full)));
        }

        // MuiCache: "C:\x\app.exe.FriendlyAppName" and ".ApplicationCompany".
        if (registry.Values(RegistryRoot.User, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache") is { } mui)
        {
            const string friendly = ".FriendlyAppName", company = ".ApplicationCompany";
            foreach (var (name, value) in mui)
                if (name.EndsWith(company, StringComparison.OrdinalIgnoreCase) && value is string c) companies[name[..^company.Length]] = c;
            foreach (var (name, value) in mui)
                if (name.EndsWith(friendly, StringComparison.OrdinalIgnoreCase))
                {
                    var file = name[..^friendly.Length];
                    Add(file, companies.GetValueOrDefault(file), value as string);
                }
        }

        foreach (var (name, _) in userAssist) Add(name, null);

        foreach (var root in new[] { RegistryRoot.Machine64, RegistryRoot.Machine32, RegistryRoot.User })
        {
            ct.ThrowIfCancellationRequested();
            const string appPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
            foreach (var sub in registry.SubKeys(root, appPaths))
                Add(registry.Values(root, appPaths + "\\" + sub)?.Text(""), null);

            if (registry.Values(root, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run") is { } run)
                foreach (var (name, value) in run)
                    Add(ProgramIn(value as string), null, name);

            foreach (var sub in registry.SubKeys(root, InstalledAppScanner.UninstallPath))
            {
                if (registry.Values(root, InstalledAppScanner.UninstallPath + "\\" + sub) is not { } v) continue;
                if (v.Text("DisplayName") is not { } display) continue;
                var icon = v.Text("DisplayIcon") is { } i ? IconIndex().Replace(i, "") : null;
                Add(icon, v.Text("Publisher"), display);
                if (ProgramIn(v.Text("UninstallString")) is { } u) Add(u, v.Text("Publisher"), display);
            }
        }

        foreach (var menu in new[] { StartMenu(paths.RoamingAppData), StartMenu(paths.ProgramData), paths.Desktop })
            foreach (var link in Files(menu, "*.lnk", 3))
            {
                ct.ThrowIfCancellationRequested();
                Add(ShortcutReader.Target(link), null, System.IO.Path.GetFileNameWithoutExtension(link));
            }
        return traces;
    }

    static string StartMenu(string root) => System.IO.Path.Combine(root, "Microsoft", "Windows", "Start Menu", "Programs");

    static string? ProgramIn(string? command)
    {
        if (command is null) return null;
        var m = Program().Match(command.Trim());
        return m.Success ? m.Groups["exe"].Value : null;
    }

    [GeneratedRegex(@"^(""(?<exe>[^""]+?\.exe)""|(?<exe>[a-z%][^""]*?\.exe)(?=$|\s|/))", RegexOptions.IgnoreCase)]
    private static partial Regex Program();

    [GeneratedRegex(@",\s*-?\d+$")]
    private static partial Regex IconIndex();

    /// <summary>True: definitely not there. False: there. Null: can't tell (drive absent, access denied).</summary>
    bool? IsGone(string file)
    {
        try
        {
            var root = System.IO.Path.GetPathRoot(file);
            if (root is null || !isFixedDrive(root)) return null;
            File.GetAttributes(file);
            return false;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch { return null; }
    }

    bool IsInstallRoot(string? folder) => folder is not null && new[]
    {
        paths.ProgramFiles, paths.ProgramFilesX86, paths.LocalAppData, paths.RoamingAppData, System.IO.Path.Combine(paths.LocalAppData, "Programs"),
    }.Any(r => PathRules.Same(r, folder));

    /// <summary>Installers and one-off downloads vanish all the time; that says nothing about an app.</summary>
    bool LooksInstalled(string file)
    {
        if (new[] { paths.Temp, paths.Downloads, paths.Desktop, paths.Documents, paths.Windows }.Any(f => PathRules.IsInside(file, f))) return false;
        if (file.Contains(@"\Downloads\", StringComparison.OrdinalIgnoreCase)
            || file.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase)) return false;
        var stem = System.IO.Path.GetFileNameWithoutExtension(file);
        return !stem.Contains("setup", StringComparison.OrdinalIgnoreCase) && !stem.Contains("install", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Files below a folder, not through links, down to a depth.</summary>
    internal static IEnumerable<string> Files(string folder, string pattern, int depth)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = depth, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        IEnumerator<string> e;
        try
        {
            if (!Directory.Exists(folder)) yield break;
            e = Directory.EnumerateFiles(folder, pattern, options).GetEnumerator();
        }
        catch { yield break; }
        using (e)
            while (true)
            {
                try { if (!e.MoveNext()) yield break; }
                catch { yield break; }
                yield return e.Current;
            }
    }
}
