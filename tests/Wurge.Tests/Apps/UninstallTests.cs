using System.ComponentModel;
using Wurge.Core.Scanning.Apps;

namespace Wurge.Tests.Apps;

public class CommandParsingTests
{
    const string Sys = @"C:\Windows\System32";

    static UninstallCommand? Parse(string command) => UninstallCommand.Parse(command, Sys, f =>
        new[]
        {
            @"C:\Program Files\X Y\unins000.exe", @"C:\Program Files\App\uninstall.exe", @"C:\A.exe B\u.exe",
            Sys + @"\msiexec.exe", Sys + @"\rundll32.exe", Sys + @"\cmd.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"),
        }.Contains(f, StringComparer.OrdinalIgnoreCase));

    [Theory]
    [InlineData(@"C:\Program Files\X Y\unins000.exe /SILENT", @"C:\Program Files\X Y\unins000.exe", "/SILENT")]
    [InlineData(@"C:\Program Files\X Y\unins000.exe", @"C:\Program Files\X Y\unins000.exe", "")]
    [InlineData(@"""C:\Program Files\X Y\unins000.exe"" /SILENT /x=""a b""", @"C:\Program Files\X Y\unins000.exe", @"/SILENT /x=""a b""")]
    [InlineData(@"""C:\Program Files\App\uninstall.exe""", @"C:\Program Files\App\uninstall.exe", "")]
    [InlineData(@"C:\A.exe B\u.exe --uninstall", @"C:\A.exe B\u.exe", "--uninstall")]
    [InlineData(@"MsiExec.exe /I{0A1B2C3D-0000-0000-0000-000000000000}", Sys + @"\msiexec.exe", "/X{0A1B2C3D-0000-0000-0000-000000000000}")]
    [InlineData(@"MsiExec.exe/X{0A1B2C3D-0000-0000-0000-000000000000}", Sys + @"\msiexec.exe", "/X{0A1B2C3D-0000-0000-0000-000000000000}")]
    [InlineData(@"msiexec /i {0A1B2C3D-0000-0000-0000-000000000000} /qb", Sys + @"\msiexec.exe", "/X{0A1B2C3D-0000-0000-0000-000000000000} /qb")]
    [InlineData(@"C:\Windows\System32\msiexec.exe /x {G}", Sys + @"\msiexec.exe", "/x {G}")]
    [InlineData(@"winget uninstall --product-code X_Y", "winget", "uninstall --product-code X_Y")]
    [InlineData(@"rundll32.exe dfshim.dll,ShArpMaintain App.application", Sys + @"\rundll32.exe", "dfshim.dll,ShArpMaintain App.application")]
    [InlineData(@"RunDll32 ""C:\Program Files\Common\x.dll"",Setup -l0x9", Sys + @"\rundll32.exe", @"""C:\Program Files\Common\x.dll"",Setup -l0x9")]
    public void Splits(string command, string exe, string args)
    {
        var parsed = Parse(command);
        Assert.NotNull(parsed);
        if (exe == "winget") Assert.EndsWith(@"\WindowsApps\winget.exe", parsed.Executable);
        else Assert.Equal(exe, parsed.Executable, ignoreCase: true);
        Assert.Equal(args, parsed.Arguments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("uninstall.exe /S")]
    [InlineData(@"C:\Missing\u.exe")]
    [InlineData(@"C:\Windows\System32\cmd.exe /c del x")]
    [InlineData(@"""C:\Program Files\App\remove.cmd""")]
    [InlineData(@"\\server\share\u.exe")]
    public void Refuses(string command) => Assert.Null(Parse(command));
}

public class AppListTests
{
    static async Task<IReadOnlyList<Wurge.Core.Models.InstalledApp>> Scan(FakeRegistry r, Tree t, FakeStore? s = null) =>
        await new InstalledAppScanner(r, s ?? new FakeStore(), t.Paths).ScanAsync(default);

    [Fact]
    public async Task SkipsWhatIsNotAnApp()
    {
        using var t = new Tree();
        var r = new FakeRegistry();
        r.App("good", "Good", extra: [("EstimatedSize", 10)]);
        r.App("sys", "Sys", extra: [("SystemComponent", 1)]);
        r.App("child", "Child", extra: [("ParentKeyName", "x")]);
        r.App("hot", "Hot", extra: [("ReleaseType", "Hotfix")]);
        r.App("kb", "Security Update for Thing (KB1234567)");
        r.Key(RegistryRoot.User, FakeRegistry.Uninstall + @"\noname")["UninstallString"] = "x";
        r.Key(RegistryRoot.User, FakeRegistry.Uninstall + @"\nocmd")["DisplayName"] = "No command";
        r.App("good", "Good", root: RegistryRoot.Machine32);
        var app = Assert.Single(await Scan(r, t));
        Assert.Equal("Good", app.Name);
        Assert.Equal(10 * 1024, app.SizeBytes);
    }

    [Fact]
    public async Task MeasuresOnlyOwnFolderAndReadsLastUsed()
    {
        using var t = new Tree();
        var exe = t.File(@"Program Files\Mine\mine.exe", 5000);
        var r = new FakeRegistry();
        r.App("mine", "Mine", extra: [("InstallLocation", Path.GetDirectoryName(exe)!), ("DisplayIcon", exe + ",0")]);
        r.App("shared", "Shared", extra: [("InstallLocation", t.Paths.ProgramFiles), ("EstimatedSize", 2)]);
        var data = new byte[72];
        var when = new DateTime(2026, 1, 2, 3, 4, 5);
        BitConverter.GetBytes(when.ToFileTime()).CopyTo(data, 60);
        var rot = new string(exe.Select(c => char.IsAsciiLetter(c) ? (char)((c & 0x20) + 'A' + ((c & ~0x20) - 'A' + 13) % 26) : c).ToArray());
        r.Key(RegistryRoot.User, @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{G}\Count")[rot] = data;

        var apps = await Scan(r, t);
        var mine = apps.Single(a => a.Name == "Mine");
        Assert.Equal(5000, mine.SizeBytes);
        Assert.Equal(exe, mine.IconPath);
        Assert.Equal(when, mine.LastUsed);
        Assert.Equal(2048, apps.Single(a => a.Name == "Shared").SizeBytes);
    }
}

public class UninstallerTests
{
    sealed class Handle : IUninstallProcess
    {
        public int Id => 100;
        public bool HasExited { get; set; } = true;
        public int? ExitCode { get; set; } = 0;
    }

    sealed class Launcher(Func<IUninstallProcess> start) : IUninstallLauncher
    {
        public int Calls;
        public IUninstallProcess Start(string executable, string arguments) { Calls++; return start(); }
    }

    static (FakeRegistry, Wurge.Core.Models.InstalledApp) Setup()
    {
        var r = new FakeRegistry();
        r.App("a", "A", @"C:\x\unins000.exe");
        var app = Make.App("A") with { UninstallCommand = @"C:\x\unins000.exe", RegistryKey = "Machine64|" + FakeRegistry.Uninstall + @"\a" };
        return (r, app);
    }

    static AppUninstaller Uninstaller(FakeRegistry r, Launcher l, FakeProcesses? p = null) => new(r, new FakeStore(), l, p ?? new FakeProcesses())
    {
        Grace = TimeSpan.FromMilliseconds(50), Poll = TimeSpan.FromMilliseconds(5), Timeout = TimeSpan.FromMilliseconds(400), FileExists = _ => true,
    };

    [Fact]
    public async Task RemovedWhenKeyGoes()
    {
        var (r, app) = Setup();
        var l = new Launcher(() => { r.Keys.Clear(); return new Handle(); });
        Assert.Equal(UninstallOutcome.Removed, (await Uninstaller(r, l).RunAsync(app, default)).Outcome);
    }

    [Fact]
    public async Task WaitsForTheCopyInTemp()
    {
        var (r, app) = Setup();
        var p = new FakeProcesses { Running = [new(101, 100, "_iu14D2N", null)] };
        var l = new Launcher(() => new Handle());
        var run = Uninstaller(r, l, p).RunAsync(app, default);
        await Task.Delay(150);
        Assert.False(run.IsCompleted);
        r.Keys.Clear();
        Assert.Equal(UninstallOutcome.Removed, (await run).Outcome);
    }

    [Fact]
    public async Task StillInstalledCancelledAndChanged()
    {
        var (r, app) = Setup();
        Assert.Equal(UninstallOutcome.StillInstalled, (await Uninstaller(r, new(() => new Handle())).RunAsync(app, default)).Outcome);
        Assert.Equal(UninstallOutcome.Cancelled, (await Uninstaller(r, new(() => throw new Win32Exception(1223))).RunAsync(app, default)).Outcome);
        var l = new Launcher(() => new Handle());
        var changed = app with { UninstallCommand = @"C:\evil.exe" };
        Assert.Equal(UninstallOutcome.Failed, (await Uninstaller(r, l).RunAsync(changed, default)).Outcome);
        Assert.Equal(0, l.Calls);
    }
}
