using System.Text.Json;
using Wurge.Core;
using Wurge.Core.Ai;
using Wurge.Core.Models;
using Wurge.Tests.Files;

namespace Wurge.Tests.Core;

public sealed class EngineTests : IDisposable
{
    readonly TestTree tree = new();
    readonly FakeBin bin;
    readonly string safeFile, mediumFile;

    public EngineTests()
    {
        bin = new(tree);
        safeFile = tree.Home(@"AppData\Local\CrashDumps\app.dmp", 2_000_000);
        mediumFile = tree.Home(@".m2\repository\lib.jar", 2_000_000);
    }

    public void Dispose() => tree.Dispose();

    Engine Make() => new(Path.Combine(tree.Root, "data"), tree.Paths, bin, new OpenCodeClient(Path.Combine(tree.Root, "ai"), null));

    static void Patch(Engine engine, string json)
    {
        using var doc = JsonDocument.Parse(json);
        engine.Patch(doc.RootElement);
    }

    static Task Scan(Engine engine) => engine.ScanAsync([ScanStep.Caches, ScanStep.DevTools]);

    static List<ScanItem> Items(Engine engine) =>
        [.. new[] { ScanStep.Caches, ScanStep.DevTools }.SelectMany(s => engine.StateOf(s)?.Items ?? [])];

    ScanItem RowOf(Engine engine, string file) =>
        Items(engine).Single(i => i.Paths.Any(p => file.StartsWith(p + @"\", StringComparison.OrdinalIgnoreCase)));

    [Fact]
    public async Task The_scan_finds_one_safe_and_one_medium_row()
    {
        var engine = Make();
        await Scan(engine);
        Assert.Equal(SafetyLevel.Safe, RowOf(engine, safeFile).Safety);
        Assert.Equal(SafetyLevel.Medium, RowOf(engine, mediumFile).Safety);
    }

    [Theory]
    [InlineData("safe")]
    [InlineData("scheduled")]
    public async Task One_click_and_schedule_take_safe_rows_only(string source)
    {
        var engine = Make();
        await Scan(engine);
        var report = await engine.CleanAsync([RowOf(engine, mediumFile).Id, RowOf(engine, safeFile).Id], source);
        Assert.False(File.Exists(safeFile));
        Assert.True(File.Exists(mediumFile));
        Assert.Equal(2_000_000, report.BytesMoved);
        Assert.DoesNotContain(bin.Asked, p => mediumFile.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_picked_clean_may_take_a_medium_row()
    {
        var engine = Make();
        await Scan(engine);
        await engine.CleanAsync([RowOf(engine, mediumFile).Id], "manual");
        Assert.False(File.Exists(mediumFile));
        Assert.True(File.Exists(safeFile));
    }

    [Fact]
    public async Task A_due_schedule_cleans_safe_rows_and_notes_the_time()
    {
        var engine = Make();
        Assert.Null(await engine.RunScheduleIfDueAsync());
        // Turning it on starts the clock, so nothing runs right away.
        Patch(engine, """{"autoClean":true,"autoCleanEvery":"daily"}""");
        Assert.Null(await engine.RunScheduleIfDueAsync());
        Assert.True(File.Exists(safeFile));
        Patch(engine, """{"lastAutoClean":"2000-01-01T00:00:00"}""");
        var report = await engine.RunScheduleIfDueAsync();
        Assert.Equal("scheduled", report!.Source);
        Assert.False(File.Exists(safeFile));
        Assert.True(File.Exists(mediumFile));
        Assert.True(engine.Settings.LastAutoClean > DateTime.Now.AddMinutes(-5));
    }

    [Fact]
    public async Task Cleaned_rows_leave_the_list_and_the_rest_stay()
    {
        var engine = Make();
        await Scan(engine);
        var safe = RowOf(engine, safeFile).Id;
        var medium = RowOf(engine, mediumFile).Id;
        await engine.CleanAsync([safe], "manual");
        Assert.DoesNotContain(Items(engine), i => i.Id == safe);
        Assert.Contains(Items(engine), i => i.Id == medium);
    }

    [Fact]
    public async Task A_row_that_could_not_move_stays_in_the_list()
    {
        var engine = Make();
        await Scan(engine);
        var safe = RowOf(engine, safeFile).Id;
        bin.Room = 0;
        var report = await engine.CleanAsync([safe], "manual");
        Assert.Single(report.Failed);
        Assert.Contains(Items(engine), i => i.Id == safe);
    }

    [Fact]
    public async Task History_is_kept_across_restarts_and_can_be_cleared()
    {
        var engine = Make();
        await Scan(engine);
        await engine.CleanAsync([RowOf(engine, safeFile).Id], "safe");
        var again = Make();
        Assert.Equal(2_000_000, again.History.LifetimeBytes);
        Assert.Equal("safe", Assert.Single(again.History.Entries).Source);
        again.ClearHistory();
        Assert.Empty(Make().History.Entries);
        Assert.Equal(2_000_000, Make().History.LifetimeBytes);
    }

    [Fact]
    public async Task Cleaning_nothing_leaves_no_history()
    {
        var engine = Make();
        await engine.CleanAsync(["unknown"], "manual");
        Assert.Empty(engine.History.Entries);
    }

    [Fact]
    public void A_settings_patch_changes_only_what_it_names_and_is_saved()
    {
        var engine = Make();
        Patch(engine, """{"language":"tr","excluded":["C:\\x"]}""");
        Patch(engine, """{"aiConsent":true,"aiModel":"opencode/a-free"}""");
        Patch(engine, """{"aiModel":null}""");
        var saved = Make().Settings;
        Assert.Equal(("tr", true, null, 6), (saved.Language, saved.AiConsent, saved.AiModel, saved.StaleProjectMonths));
        Assert.Equal([@"C:\x"], saved.Excluded);
    }

    [Fact]
    public async Task An_excluded_folder_is_not_listed()
    {
        var engine = Make();
        Patch(engine, JsonSerializer.Serialize(new { excluded = new[] { Path.GetDirectoryName(safeFile) } }));
        await Scan(engine);
        Assert.DoesNotContain(Items(engine).SelectMany(i => i.Paths), p => p.EndsWith("CrashDumps"));
        Assert.Equal(SafetyLevel.Medium, RowOf(engine, mediumFile).Safety);
    }

    [Fact]
    public async Task A_folder_excluded_after_the_scan_is_not_cleaned()
    {
        var engine = Make();
        await Scan(engine);
        var id = RowOf(engine, safeFile).Id;
        Patch(engine, JsonSerializer.Serialize(new { excluded = new[] { Path.GetDirectoryName(safeFile) } }));
        var report = await engine.CleanAsync([id], "safe");
        Assert.True(File.Exists(safeFile));
        Assert.Single(report.Failed);
    }

    [Fact]
    public async Task The_ai_step_needs_opencode()
    {
        var engine = Make();
        await engine.ScanAsync([ScanStep.Ai]);
        Assert.Contains("opencode", engine.StateOf(ScanStep.Ai)!.Error!.En);
    }
}
