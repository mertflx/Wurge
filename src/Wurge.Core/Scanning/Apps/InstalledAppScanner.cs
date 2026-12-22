using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Apps;

/// <summary>What is installed: the registry's Uninstall keys plus Store packages.</summary>
public sealed partial class InstalledAppScanner(IRegistrySource? registry = null, IStorePackageSource? store = null, KnownPaths? paths = null)
{
    internal const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    readonly IRegistrySource _registry = registry ?? new WindowsRegistrySource();
    readonly IStorePackageSource _store = store ?? new WindowsStorePackageSource();
    readonly KnownPaths _paths = paths ?? KnownPaths.Current;

    /// <summary>"Machine64|SOFTWARE\...\Uninstall\Key", as stored in InstalledApp.RegistryKey.</summary>
    internal static bool TryParseKey(string? registryKey, out RegistryRoot root, out string path)
    {
        root = default; path = "";
        var bar = registryKey?.IndexOf('|') ?? -1;
        if (bar <= 0 || !Enum.TryParse(registryKey![..bar], out root)) return false;
        path = registryKey[(bar + 1)..];
        return path.StartsWith(UninstallPath + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Longest a scan spends adding up install folders.</summary>
    public TimeSpan MeasureBudget { get; init; } = TimeSpan.FromSeconds(16);

    public Task<IReadOnlyList<InstalledApp>> ScanAsync(CancellationToken ct) => Task.Run<IReadOnlyList<InstalledApp>>(() =>
    {
        var apps = List(ct);
        var usage = ReadUserAssist();
        var locations = apps.Select(a => PathRules.Normalize(a.InstallLocation)).ToList();
        // A folder several apps share (D:\Adobe) says nothing about which of them was opened.
        var result = apps.Select((a, i) => a with
        {
            LastUsed = LastUsed(a, locations[i] is { } l && IsOwnFolder(l, i, locations) ? l : null, usage),
        }).ToArray();

        // Huge trees (Visual Studio, games) can take minutes: past the budget the registry's estimate stands.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(MeasureBudget);
        // Apps with no estimate at all go first, then small ones.
        var order = Enumerable.Range(0, apps.Count).OrderBy(i => apps[i].SizeBytes).ToArray();
        Parallel.ForEach(Partitioner.Create(order, loadBalance: true), new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 6 }, i =>
        {
            var location = locations[i];
            if (budget.IsCancellationRequested || location is null || !IsOwnFolder(location, i, locations) || PathRules.HasLinkOnTheWay(location)) return;
            try
            {
                var measured = FolderSizer.Measure(location, budget.Token).Bytes;
                if (measured > 0) result[i] = result[i] with { SizeBytes = measured };
            }
            catch (Exception) when (!ct.IsCancellationRequested && budget.IsCancellationRequested) { }
        });
        ct.ThrowIfCancellationRequested();
        return AppSuggestions.Apply([.. result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)], DateTime.Now);
    }, ct);

    /// <summary>The list without measuring anything: SizeBytes is the registry's estimate.</summary>
    internal List<InstalledApp> List(CancellationToken ct)
    {
        var apps = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { RegistryRoot.Machine64, RegistryRoot.Machine32, RegistryRoot.User })
            foreach (var sub in _registry.SubKeys(root, UninstallPath))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var path = UninstallPath + "\\" + sub;
                    if (_registry.Values(root, path) is not { } values) continue;
                    if (Read(root, sub, path, values) is not { } app) continue;
                    if (seen.Add($"{app.Name}\n{app.Version}\n{app.UninstallCommand}")) apps.Add(app);
                }
                catch { }
            }

        foreach (var p in _store.List(ct))
            apps.Add(new InstalledApp
            {
                Id = "store:" + p.FullName, Name = p.DisplayName, Publisher = p.Publisher, Version = p.Version,
                InstallLocation = p.InstalledPath, IconPath = p.LogoPath, InstalledOn = p.InstalledOn,
                Source = "store", PackageFullName = p.FullName,
            });
        return apps;
    }

    InstalledApp? Read(RegistryRoot root, string sub, string path, IReadOnlyDictionary<string, object?> values)
    {
        var name = values.Text("DisplayName");
        var command = values.Text("UninstallString");
        if (name is null || command is null) return null;
        if (values.Number("SystemComponent") == 1) return null;
        if (values.Text("ParentKeyName") is not null || values.Text("ParentDisplayName") is not null) return null;
        var release = values.Text("ReleaseType");
        if (release is not null && (release.Contains("Update", StringComparison.OrdinalIgnoreCase) || release.Contains("Hotfix", StringComparison.OrdinalIgnoreCase))) return null;
        if (UpdateName().IsMatch(name)) return null;

        var location = Folder(values.Text("InstallLocation"));
        DateTime? installedOn = DateTime.TryParseExact(values.Text("InstallDate"), "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
        return new InstalledApp
        {
            Id = $"reg:{root}:{sub}".ToLowerInvariant(),
            Name = name,
            Publisher = values.Text("Publisher"),
            Version = values.Text("DisplayVersion"),
            InstallLocation = location,
            IconPath = Icon(values.Text("DisplayIcon"), location, name),
            SizeBytes = values.Number("EstimatedSize") * 1024,
            InstalledOn = installedOn,
            Source = values.Number("WindowsInstaller") == 1 ? "msi" : "win32",
            UninstallCommand = command,
            RegistryKey = $"{root}|{path}",
        };
    }

    [GeneratedRegex(@"(\bKB\d{6,}\b|^(Security Update|Update|Hotfix) for )", RegexOptions.IgnoreCase)]
    private static partial Regex UpdateName();

    static string? Folder(string? value) =>
        value is null ? null : PathRules.Normalize(Environment.ExpandEnvironmentVariables(value.Trim().Trim('"')));

    static string? Icon(string? displayIcon, string? location, string name)
    {
        if (displayIcon is not null)
        {
            var icon = IconIndex().Replace(displayIcon.Trim(), "").Trim().Trim('"');
            icon = Environment.ExpandEnvironmentVariables(icon);
            if (PathRules.Normalize(icon) is { } full && File.Exists(full)) return full;
        }
        if (location is null || location.Length <= 3 || !Directory.Exists(location)) return null;
        try
        {
            var key = AppNames.Key(AppNames.StripVersion(name));
            return Directory.EnumerateFiles(location, "*.exe")
                .FirstOrDefault(f => AppNames.Key(Path.GetFileNameWithoutExtension(f)) == key);
        }
        catch { return null; }
    }

    [GeneratedRegex(@",\s*-?\d+$")]
    private static partial Regex IconIndex();

    /// <summary>A folder that is this app's alone, so its size is the app's size.</summary>
    bool IsOwnFolder(string location, int index, List<string?> locations)
    {
        if (location.Length <= 3) return false;
        var p = _paths;
        string[] shared =
        [
            p.ProgramFiles, p.ProgramFilesX86, p.ProgramData, p.Home, p.LocalAppData, p.RoamingAppData, p.LocalLow, p.Temp,
            Path.Combine(p.LocalAppData, "Programs"), Path.Combine(p.Home, "AppData"), p.Desktop, p.Documents, p.Downloads,
        ];
        if (shared.Any(s => s.Length > 0 && (PathRules.Same(location, s) || PathRules.IsInside(s, location)))) return false;
        if (PathRules.IsSameOrInside(location, p.Windows)) return false;
        var leaf = Path.GetFileName(location);
        if (leaf.Equals("common", StringComparison.OrdinalIgnoreCase) || leaf.Equals("steamapps", StringComparison.OrdinalIgnoreCase)
            || leaf.Equals("Common Files", StringComparison.OrdinalIgnoreCase)) return false;
        for (var i = 0; i < locations.Count; i++)
            if (i != index && locations[i] is { } other && PathRules.IsSameOrInside(other, location)) return false;
        return true;
    }

    // ---- UserAssist: when Explorer last started a program. ----

    internal List<(string Name, DateTime When)> ReadUserAssist()
    {
        const string root = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";
        var result = new List<(string, DateTime)>();
        foreach (var guid in _registry.SubKeys(RegistryRoot.User, root))
        {
            if (_registry.Values(RegistryRoot.User, $@"{root}\{guid}\Count") is not { } values) continue;
            foreach (var (name, data) in values)
            {
                if (data is not byte[] { Length: >= 68 } bytes) continue;
                var time = BitConverter.ToInt64(bytes, 60);
                if (time <= 0) continue;
                try { result.Add((ExpandKnownFolder(Rot13(name)), DateTime.FromFileTime(time))); } catch { }
            }
        }
        return result;
    }

    internal static string Rot13(string text)
    {
        var b = new StringBuilder(text.Length);
        foreach (var c in text)
            b.Append(c is >= 'a' and <= 'z' ? (char)('a' + (c - 'a' + 13) % 26)
                : c is >= 'A' and <= 'Z' ? (char)('A' + (c - 'A' + 13) % 26) : c);
        return b.ToString();
    }

    string ExpandKnownFolder(string name)
    {
        if (!name.StartsWith('{') || name.IndexOf('}') is not (> 0 and var end)) return name;
        var folder = name[..(end + 1)].ToUpperInvariant() switch
        {
            "{6D809377-6AF0-444B-8957-A3773F02200E}" => _paths.ProgramFiles,
            "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}" => _paths.ProgramFilesX86,
            "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}" => Path.Combine(_paths.Windows, "System32"),
            "{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}" => Path.Combine(_paths.Windows, "SysWOW64"),
            "{F38BF404-1D43-42F2-9305-67DE0B28FC23}" => _paths.Windows,
            _ => null,
        };
        return folder is null ? name : folder + name[(end + 1)..];
    }

    static DateTime? LastUsed(InstalledApp app, string? location, List<(string Name, DateTime When)> usage)
    {
        DateTime? last = null;
        var family = app.PackageFullName?.Split('_') is { Length: >= 2 } parts ? (Name: parts[0] + "_", Publisher: "_" + parts[^1] + "!") : default;
        foreach (var (name, when) in usage)
        {
            var mine = family.Name is not null
                ? name.StartsWith(family.Name, StringComparison.OrdinalIgnoreCase) && name.Contains(family.Publisher, StringComparison.OrdinalIgnoreCase)
                : (location is { Length: > 3 } && PathRules.IsInside(name, location)) || (app.IconPath is not null && PathRules.Same(name, app.IconPath));
            if (mine && (last is null || when > last)) last = when;
        }
        return last;
    }
}
