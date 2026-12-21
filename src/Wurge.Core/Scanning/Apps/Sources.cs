using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace Wurge.Core.Scanning.Apps;

public enum RegistryRoot { Machine64, Machine32, User }

/// <summary>Read-only registry access, so tests can fake it. Every method swallows access errors.</summary>
public interface IRegistrySource
{
    IReadOnlyList<string> SubKeys(RegistryRoot root, string path);
    /// <summary>All values of a key (default value under ""), or null when the key can't be opened.</summary>
    IReadOnlyDictionary<string, object?>? Values(RegistryRoot root, string path);
}

public sealed class WindowsRegistrySource : IRegistrySource
{
    static RegistryKey Base(RegistryRoot root) => root switch
    {
        RegistryRoot.Machine64 => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
        RegistryRoot.Machine32 => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32),
        _ => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default),
    };

    public IReadOnlyList<string> SubKeys(RegistryRoot root, string path)
    {
        try
        {
            using var hive = Base(root);
            using var key = hive.OpenSubKey(path);
            return key?.GetSubKeyNames() ?? [];
        }
        catch { return []; }
    }

    public IReadOnlyDictionary<string, object?>? Values(RegistryRoot root, string path)
    {
        try
        {
            using var hive = Base(root);
            using var key = hive.OpenSubKey(path);
            if (key is null) return null;
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in key.GetValueNames())
                values[name] = key.GetValue(name);
            return values;
        }
        catch { return null; }
    }
}

internal static class RegistryValues
{
    public static string? Text(this IReadOnlyDictionary<string, object?> values, string name) =>
        values.TryGetValue(name, out var v) && v is string s && !string.IsNullOrWhiteSpace(s) ? s.Trim('\0', ' ') : null;

    public static long Number(this IReadOnlyDictionary<string, object?> values, string name) =>
        !values.TryGetValue(name, out var v) ? 0 : v switch
        {
            int i => (uint)i,
            long l => l,
            string s when long.TryParse(s, out var p) => p,
            _ => 0,
        };
}

public sealed record StorePackage
{
    public required string FullName { get; init; }
    public required string FamilyName { get; init; }
    public required string PackageName { get; init; }
    public required string DisplayName { get; init; }
    public string? Publisher { get; init; }
    public string? Version { get; init; }
    public string? InstalledPath { get; init; }
    public string? LogoPath { get; init; }
    public DateTime? InstalledOn { get; init; }
}

public interface IStorePackageSource
{
    /// <summary>Store apps a person may remove. Never throws except for cancellation.</summary>
    IReadOnlyList<StorePackage> List(CancellationToken ct);
    /// <summary>Removes a package for the current user; returns an error message or null.</summary>
    Task<string?> RemoveAsync(string fullName, CancellationToken ct);
    bool IsInstalled(string fullName);
}

public sealed class WindowsStorePackageSource : IStorePackageSource
{
    static readonly string[] NotRemovable =
    [
        "Microsoft.Windows.", "MicrosoftWindows.", "Windows.", "windows.", "Microsoft.UI.", "Microsoft.VCLibs", "Microsoft.NET.",
        "Microsoft.SecHealthUI", "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller",
        "Microsoft.XboxGameCallableUI", "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl", "Microsoft.MicrosoftEdge",
        "Microsoft.Win32WebViewHost", "MicrosoftCorporationII.WinAppRuntime", "Microsoft.WinAppRuntime", "Microsoft.WindowsAppRuntime", "Microsoft.Winget.", "Microsoft.LockApp", "Microsoft.CredDialogHost", "Microsoft.ECApp", "Microsoft.AsyncTextService",
    ];

    public IReadOnlyList<StorePackage> List(CancellationToken ct)
    {
        var result = new List<StorePackage>();
        try
        {
            foreach (var p in new PackageManager().FindPackagesForUser(""))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (p.IsFramework || p.IsResourcePackage || p.IsOptional) continue;
                    if (p.SignatureKind == Windows.ApplicationModel.PackageSignatureKind.System) continue;
                    var name = p.Id.Name;
                    if (NotRemovable.Any(n => name.StartsWith(n, StringComparison.Ordinal))) continue;
                    var path = p.InstalledPath;
                    // Outside WindowsApps it is a helper another program registered for itself (context menus and the like).
                    if (!path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) continue;
                    // Packages without an app of their own (codecs, language packs) aren't apps to a person.
                    var manifest = Path.Combine(path, "AppxManifest.xml");
                    if (File.Exists(manifest) && !File.ReadAllText(manifest).Contains("<Application ", StringComparison.Ordinal)) continue;
                    var display = p.DisplayName;
                    if (string.IsNullOrWhiteSpace(display) || display.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) || display == name && Guid.TryParse(name, out _))
                        continue;
                    var v = p.Id.Version;
                    string? logo = null, publisher = null;
                    DateTime? installed = null;
                    try { logo = p.Logo is { IsFile: true } u ? LogoFile(u.LocalPath) : null; } catch { }
                    try { publisher = p.PublisherDisplayName; } catch { }
                    try { installed = p.InstalledDate.LocalDateTime; } catch { }
                    result.Add(new StorePackage
                    {
                        FullName = p.Id.FullName, FamilyName = p.Id.FamilyName, PackageName = name, DisplayName = display,
                        Publisher = publisher, Version = $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                        InstalledPath = path, LogoPath = logo, InstalledOn = installed,
                    });
                }
                catch { }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return result;
    }

    /// <summary>Manifests name "Logo.png" while the disk holds "Logo.scale-200.png".</summary>
    static string? LogoFile(string path)
    {
        if (File.Exists(path)) return path;
        var folder = Path.GetDirectoryName(path);
        if (folder is null || !Directory.Exists(folder)) return null;
        return Directory.EnumerateFiles(folder, Path.GetFileNameWithoutExtension(path) + ".*" + Path.GetExtension(path))
            .Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    public bool IsInstalled(string fullName)
    {
        try { return new PackageManager().FindPackageForUser("", fullName) is not null; }
        catch { return true; }
    }

    public async Task<string?> RemoveAsync(string fullName, CancellationToken ct)
    {
        try
        {
            var result = await new PackageManager().RemovePackageAsync(fullName).AsTask(ct);
            return result.ExtendedErrorCode is null ? null : result.ErrorText is { Length: > 0 } t ? t : result.ExtendedErrorCode.Message;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { return e.Message; }
    }
}

public sealed record RunningProcess(int Id, int ParentId, string Name, string? Path);

public interface IProcessSource
{
    IReadOnlyList<RunningProcess> List(bool withPaths);
}

public sealed class WindowsProcessSource : IProcessSource
{
    public IReadOnlyList<RunningProcess> List(bool withPaths)
    {
        var result = new List<RunningProcess>();
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == -1) return result;
        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            if (!Process32FirstW(snapshot, ref entry)) return result;
            do
            {
                var name = entry.ExeFile;
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                result.Add(new((int)entry.ProcessId, (int)entry.ParentId, name, withPaths ? PathOf(entry.ProcessId) : null));
            }
            while (Process32NextW(snapshot, ref entry));
        }
        finally { CloseHandle(snapshot); }
        return result;
    }

    static string? PathOf(uint id)
    {
        var handle = OpenProcess(0x1000, false, id);
        if (handle == 0) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var length = 1024u;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref length) ? buffer.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry
    {
        public uint Size, Usage, ProcessId;
        public nint DefaultHeapId;
        public uint ModuleId, Threads, ParentId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll")] static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] static extern nint OpenProcess(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref uint size);
}
