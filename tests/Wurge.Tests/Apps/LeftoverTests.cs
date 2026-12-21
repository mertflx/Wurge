using Wurge.Core.Scanning.Apps;

namespace Wurge.Tests.Apps;

public class AppLeftoverTests
{
    static LeftoverScanner Scanner(FakeRegistry r) => new(r, new FakeStore(), new FakeProcesses(), _ => true);

    [Fact]
    public void MatchesExactNamesOnly()
    {
        using var t = new Tree();
        var roaming = t.Paths.RoamingAppData;
        t.File(Path.Combine(roaming, "Zed", "a.db"));
        t.File(Path.Combine(roaming, "Zedge", "a.db"));
        t.File(Path.Combine(roaming, "My Zed", "a.db"));
        t.File(Path.Combine(t.Paths.LocalAppData, "Zed Industries", "Zed", "a.db"));
        t.File(Path.Combine(t.Paths.LocalAppData, "Zed Industries", "Other", "a.db"));
        t.File(Path.Combine(t.Paths.ProgramData, "zed", "small.txt"), 10);
        var app = Make.App("Zed 1.2.3", "Zed Industries, Inc.");
        var found = Scanner(new FakeRegistry()).FindForApp(app, [app], t.Context, default);
        Assert.Equal(
            [Path.Combine(t.Paths.LocalAppData, "Zed Industries", "Zed"), Path.Combine(roaming, "Zed")],
            found.Select(i => i.Paths.Single()).Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void NeverASharedPublisherFolder()
    {
        using var t = new Tree();
        t.File(Path.Combine(t.Paths.RoamingAppData, "Acme", "a.db"));
        t.File(Path.Combine(t.Paths.RoamingAppData, "Microsoft", "a.db"));
        var app = Make.App("Acme", "Acme Ltd");
        var other = Make.App("Acme Studio", "Acme Ltd");
        Assert.Empty(Scanner(new FakeRegistry()).FindForApp(app, [app, other], t.Context, default));
        var ms = Make.App("Microsoft");
        Assert.Empty(Scanner(new FakeRegistry()).FindForApp(ms, [ms], t.Context, default));
    }

    [Fact]
    public void StillOffersTurnsFalseWhenTheAppIsBack()
    {
        using var t = new Tree();
        var folder = Path.Combine(t.Paths.RoamingAppData, "Foobar");
        t.File(Path.Combine(folder, "a.db"));
        var r = new FakeRegistry();
        r.App("other", "Unrelated");
        var s = Scanner(r);
        Assert.True(s.StillOffers(folder, t.Context));
        Assert.False(s.StillOffers(t.Paths.RoamingAppData, t.Context));
        Assert.False(s.StillOffers(Path.Combine(folder, "x", "y"), t.Context));
        r.App("foo", "Foobar");
        Assert.False(s.StillOffers(folder, t.Context));
    }
}

public class OrphanTests
{
    const string Mui = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";

    static (Tree, FakeRegistry, string) Setup()
    {
        var t = new Tree();
        var folder = Path.Combine(t.Paths.RoamingAppData, "Foobar");
        t.File(Path.Combine(folder, "settings.json"));
        var r = new FakeRegistry();
        r.App("other", "Unrelated");
        return (t, r, folder);
    }

    static void Trace(FakeRegistry r, string exe) => r.Key(RegistryRoot.User, Mui)[exe + ".FriendlyAppName"] = "Foobar";

    static async Task<string[]> Scan(Tree t, FakeRegistry r, FakeProcesses? p = null) =>
        (await new LeftoverScanner(r, new FakeStore(), p ?? new FakeProcesses(), _ => true).ScanAsync(t.Context, default))
        .Select(i => i.Paths.Single()).ToArray();

    [Fact]
    public async Task NeedsEvidence()
    {
        var (t, r, folder) = Setup();
        using var _ = t;
        Assert.Empty(await Scan(t, r));
        Trace(r, Path.Combine(t.Paths.ProgramFiles, "Foobar", "Foobar.exe"));
        Assert.Equal([folder], await Scan(t, r));
    }

    [Fact]
    public async Task EmptyProgramsFolderIsEvidence()
    {
        var (t, r, folder) = Setup();
        using var _ = t;
        t.File(Path.Combine(t.Paths.LocalAppData, "Programs", "Foobar", "unins000.exe"), 10);
        Assert.Equal([folder], await Scan(t, r));
    }

    [Fact]
    public async Task InstalledRunningOrExistingKeepsIt()
    {
        var (t, r, _) = Setup();
        using var __ = t;
        Trace(r, Path.Combine(t.Paths.ProgramFiles, "Foobar", "Foobar.exe"));
        Assert.Empty(await Scan(t, r, new FakeProcesses { Running = [new(1, 0, "Foobar", null)] }));
        Trace(r, t.File(@"Elsewhere\Foobar.exe", 10));
        Assert.Empty(await Scan(t, r));
        r.Keys.Remove((RegistryRoot.User, Mui));
        Trace(r, Path.Combine(t.Paths.ProgramFiles, "Foobar", "Foobar.exe"));
        r.App("foo", "Foobar Pro");
        Assert.Empty(await Scan(t, r));
    }

    [Fact]
    public async Task RecentOrDownloadedOrMissingDriveIsNotOffered()
    {
        var (t, r, folder) = Setup();
        using var _ = t;
        Trace(r, Path.Combine(t.Paths.Downloads, "Foobar.exe"));
        Assert.Empty(await Scan(t, r));
        Trace(r, Path.Combine(t.Paths.ProgramFiles, "Foobar", "Foobar.exe"));
        var absent = new LeftoverScanner(r, new FakeStore(), new FakeProcesses(), _ => false);
        Assert.Empty(await absent.ScanAsync(t.Context, default));
        t.File(Path.Combine(folder, "new.txt"), 10, daysOld: 1);
        Assert.Empty(await Scan(t, r));
    }
}
