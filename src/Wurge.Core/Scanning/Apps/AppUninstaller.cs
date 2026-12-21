using System.ComponentModel;
using System.Diagnostics;
using Wurge.Core.Models;

namespace Wurge.Core.Scanning.Apps;

public enum UninstallOutcome { Removed, StillInstalled, Cancelled, Failed }

public sealed record UninstallResult(UninstallOutcome Outcome, LText Message);

/// <summary>A started uninstaller.</summary>
public interface IUninstallProcess
{
    int Id { get; }
    bool HasExited { get; }
    int? ExitCode { get; }
}

public interface IUninstallLauncher
{
    /// <summary>Throws Win32Exception 1223 when the UAC prompt is declined.</summary>
    IUninstallProcess Start(string executable, string arguments);
}

public sealed class ShellUninstallLauncher : IUninstallLauncher
{
    sealed class Handle(Process? process) : IUninstallProcess
    {
        public int Id => process?.Id ?? 0;
        public bool HasExited { get { try { return process?.HasExited ?? true; } catch { return false; } } }
        public int? ExitCode { get { try { return process?.ExitCode; } catch { return null; } } }
    }

    public IUninstallProcess Start(string executable, string arguments) => new Handle(Process.Start(new ProcessStartInfo
    {
        FileName = executable, Arguments = arguments, UseShellExecute = true,
        WorkingDirectory = Path.GetDirectoryName(executable) ?? "",
    }));
}

/// <summary>Runs an app's own uninstaller and reports whether it went. Never deletes program files itself.</summary>
public sealed class AppUninstaller(
    IRegistrySource? registry = null, IStorePackageSource? store = null,
    IUninstallLauncher? launcher = null, IProcessSource? processes = null)
{
    readonly IRegistrySource _registry = registry ?? new WindowsRegistrySource();
    readonly IStorePackageSource _store = store ?? new WindowsStorePackageSource();
    readonly IUninstallLauncher _launcher = launcher ?? new ShellUninstallLauncher();
    readonly IProcessSource _processes = processes ?? new WindowsProcessSource();

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(15);
    public TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan Poll { get; init; } = TimeSpan.FromMilliseconds(500);
    public Func<string, bool> FileExists { get; init; } = File.Exists;

    static UninstallResult Removed => new(UninstallOutcome.Removed, new LText("Removed.", "Kaldırıldı."));
    static UninstallResult Cancelled => new(UninstallOutcome.Cancelled, new LText("The uninstall was cancelled.", "Kaldırma iptal edildi."));
    static UninstallResult Still => new(UninstallOutcome.StillInstalled, new LText(
        "The app is still installed. Its uninstaller may have been closed or may need a restart.",
        "Uygulama hâlâ yüklü. Kaldırıcısı kapatılmış olabilir veya bilgisayarın yeniden başlatılması gerekebilir."));
    static UninstallResult Failed(string en, string tr) => new(UninstallOutcome.Failed, new LText(en, tr));

    public async Task<UninstallResult> RunAsync(InstalledApp app, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (app.Source == "store") return await RemoveStoreAsync(app, ct);

        if (!InstalledAppScanner.TryParseKey(app.RegistryKey, out var root, out var path))
            return Failed("This app has no uninstaller Wurge can run.", "Bu uygulamanın Wurge'ün çalıştırabileceği bir kaldırıcısı yok.");
        var values = _registry.Values(root, path);
        if (values is null) return Removed;
        if (!string.Equals(values.Text("UninstallString"), app.UninstallCommand, StringComparison.Ordinal))
            return Failed("The uninstaller changed since the scan. Scan again.", "Kaldırıcı taramadan sonra değişti. Yeniden tarayın.");
        var command = UninstallCommand.Parse(app.UninstallCommand, Environment.SystemDirectory, FileExists);
        if (command is null)
            return Failed("The uninstaller is missing or can't be run safely. Try Windows Settings.",
                "Kaldırıcı bulunamıyor veya güvenli şekilde çalıştırılamıyor. Windows Ayarları'nı deneyin.");

        IUninstallProcess process;
        try { process = _launcher.Start(command.Executable, command.Arguments); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return Cancelled; }
        catch (Exception e) { return Failed($"The uninstaller didn't start: {e.Message}", $"Kaldırıcı başlatılamadı: {e.Message}"); }

        // Inno and NSIS copy themselves to Temp and exit, so their children count too.
        var family = new HashSet<int>();
        if (process.Id != 0) family.Add(process.Id);
        var clock = Stopwatch.StartNew();
        TimeSpan? quietSince = null;
        while (true)
        {
            var childRunning = false;
            var running = _processes.List(false);
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var p in running)
                    if (p.Id != 0 && family.Contains(p.ParentId) && family.Add(p.Id)) grew = true;
            }
            foreach (var p in running)
                if (p.Id != process.Id && family.Contains(p.Id)) { childRunning = true; break; }

            if (_registry.Values(root, path) is not { } now || now.Text("DisplayName") is null) return Removed;

            if (process.HasExited && !childRunning)
            {
                if (process.ExitCode == 1602) return Cancelled;
                quietSince ??= clock.Elapsed;
                if (clock.Elapsed - quietSince >= Grace) return Still;
            }
            else quietSince = null;

            if (clock.Elapsed >= Timeout) return Still;
            await Task.Delay(Poll, ct);
        }
    }

    async Task<UninstallResult> RemoveStoreAsync(InstalledApp app, CancellationToken ct)
    {
        if (app.PackageFullName is not { Length: > 0 } name) return Failed("Unknown package.", "Bilinmeyen paket.");
        // Only packages the scan itself would list (never frameworks or system apps).
        if (_store.List(ct).All(p => p.FullName != name))
            return _store.IsInstalled(name)
                ? Failed("Windows doesn't allow removing this app.", "Windows bu uygulamanın kaldırılmasına izin vermiyor.")
                : Removed;
        var error = await _store.RemoveAsync(name, ct);
        if (error is not null) return Failed($"Windows couldn't remove it: {error}", $"Windows kaldıramadı: {error}");
        return _store.IsInstalled(name) ? Still : Removed;
    }
}
