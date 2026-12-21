using Microsoft.Win32;
using Wurge.Core.Models;
using Wurge.Core.Scanning;
using Wurge.Core.Scanning.Apps;
using Wurge.Core.Util;

namespace Wurge.Tests.Apps;

sealed class FakeRegistry : IRegistrySource
{
    public readonly Dictionary<(RegistryRoot, string), Dictionary<string, object?>> Keys = new();
    public const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public Dictionary<string, object?> Key(RegistryRoot root, string path)
    {
        if (!Keys.TryGetValue((root, path), out var v)) Keys[(root, path)] = v = new(StringComparer.OrdinalIgnoreCase);
        return v;
    }

    public void App(string key, string name, string command = @"C:\x\unins.exe", RegistryRoot root = RegistryRoot.Machine64,
        params (string, object)[] extra)
    {
        var v = Key(root, Uninstall + "\\" + key);
        v["DisplayName"] = name;
        v["UninstallString"] = command;
        foreach (var (n, value) in extra) v[n] = value;
    }

    public IReadOnlyList<string> SubKeys(RegistryRoot root, string path) => Keys.Keys
        .Where(k => k.Item1 == root && k.Item2.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase))
        .Select(k => k.Item2[(path.Length + 1)..].Split('\\')[0]).Distinct().ToList();

    public IReadOnlyDictionary<string, object?>? Values(RegistryRoot root, string path) => Keys.GetValueOrDefault((root, path));
}

sealed class FakeStore : IStorePackageSource
{
    public List<StorePackage> Packages = [];
    public IReadOnlyList<StorePackage> List(CancellationToken ct) => Packages.ToList();
    public bool IsInstalled(string fullName) => Packages.Any(p => p.FullName == fullName);
    public Task<string?> RemoveAsync(string fullName, CancellationToken ct)
    {
        Packages.RemoveAll(p => p.FullName == fullName);
        return Task.FromResult<string?>(null);
    }
}

sealed class FakeProcesses : IProcessSource
{
    public List<RunningProcess> Running = [];
    public IReadOnlyList<RunningProcess> List(bool withPaths) => Running.ToList();
}

sealed class Tree : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "wurge-apps-" + Guid.NewGuid().ToString("N"));
    public KnownPaths Paths { get; }

    public Tree()
    {
        string D(params string[] parts) => Directory.CreateDirectory(Path.Combine([Root, .. parts])).FullName;
        var home = D("home");
        Paths = new KnownPaths
        {
            Home = home,
            LocalAppData = D("home", "AppData", "Local"),
            RoamingAppData = D("home", "AppData", "Roaming"),
            ProgramData = D("ProgramData"),
            Windows = D("Windows"),
            ProgramFiles = D("Program Files"),
            ProgramFilesX86 = D("Program Files (x86)"),
            Desktop = D("home", "Desktop"),
            Documents = D("home", "Documents"),
            Downloads = D("home", "Downloads"),
            Pictures = D("home", "Pictures"),
            Videos = D("home", "Videos"),
            Music = D("home", "Music"),
            Temp = D("home", "AppData", "Local", "Temp"),
        };
    }

    public ScanContext Context => new() { Paths = Paths };

    public string File(string path, int bytes = 200_000, int daysOld = 90)
    {
        var full = Path.IsPathRooted(path) ? path : Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, new byte[bytes]);
        System.IO.File.SetLastWriteTime(full, DateTime.Now.AddDays(-daysOld));
        return full;
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch { }
    }
}

static class Make
{
    public static InstalledApp App(string name, string? publisher = null, string? location = null) =>
        new() { Id = "t:" + name, Name = name, Publisher = publisher, InstallLocation = location, Source = "win32" };
}
