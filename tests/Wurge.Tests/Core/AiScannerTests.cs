using System.Text.Json;
using Wurge.Core.Ai;
using Wurge.Core.Models;
using Wurge.Core.Safety;
using Wurge.Core.Scanning;
using Wurge.Tests.Files;

namespace Wurge.Tests.Core;

public sealed class AiScannerTests : IDisposable
{
    readonly TestTree tree = new();
    public void Dispose() => tree.Dispose();

    AiScanner Scanner(string? executable = null) =>
        new(new OpenCodeClient(Path.Combine(tree.Root, "ai"), executable), new DeletionSafety(tree.Paths));

    string Local(string relative) => Path.Combine(tree.Paths.LocalAppData, relative);
    string Fill(string folder, long bytes = 40_000_000) => Path.GetDirectoryName(Make.Big(Path.Combine(folder, "data.bin"), bytes))!;

    [Fact]
    public void ParseAnswers_reads_the_array_and_drops_what_was_not_asked()
    {
        const string text = """
            Here you go:
            ```json
            [{"id":1,"verdict":"cache","app":"A","why":"line\none"},
             {"id":1,"verdict":"keep"},
             {"id":9,"verdict":"cache"},
             {"id":2,"verdict":"delete"},
             {"id":3,"verdict":"log","app":5},]
            ```
            """;
        var answers = AiScanner.ParseAnswers(text, new HashSet<int> { 1, 2, 3 });
        Assert.Equal([1, 3], answers.Select(a => a.Id).Order());
        var first = answers.Single(a => a.Id == 1);
        Assert.Equal(("cache", "A", "line one"), (first.Verdict, first.App, first.Why));
        Assert.Null(answers.Single(a => a.Id == 3).App);
        Assert.Single(AiScanner.ParseAnswers(text, new HashSet<int> { 1, 2 }));
    }

    [Fact]
    public void ParseAnswers_survives_an_id_that_is_a_string()
    {
        var answers = AiScanner.ParseAnswers("""[{"id":"1","verdict":"cache"},{"id":2,"verdict":"cache"}]""", new HashSet<int> { 1, 2 });
        Assert.Equal(2, Assert.Single(answers).Id);
    }

    [Theory]
    [InlineData("no array here")]
    [InlineData("]oops[")]
    [InlineData("[{\"id\":1,")]
    [InlineData("[not json]")]
    public void ParseAnswers_gives_nothing_for_garbage(string text) => Assert.Empty(AiScanner.ParseAnswers(text, new HashSet<int> { 1 }));

    [Fact]
    public void ParseAnswers_clips_long_text()
    {
        var text = JsonSerializer.Serialize(new[] { new { id = 1, verdict = "cache", app = new string('a', 100), why = new string('w', 400) } });
        var answer = Assert.Single(AiScanner.ParseAnswers(text, new HashSet<int> { 1 }));
        Assert.Equal((60, 260), (answer.App!.Length, answer.Why!.Length));
    }

    [Fact]
    public void Prompt_sends_the_shown_path_size_and_age_only()
    {
        var batch = new[] { new AiCandidate(7, @"C:\Users\secretname\AppData\Local\App", @"%LOCALAPPDATA%\App", 45_000_000, DateTime.Now.AddDays(-10)) };
        var english = AiScanner.Prompt(batch, "en");
        Assert.DoesNotContain("secretname", english);
        Assert.Contains("\"id\":7", english);
        Assert.Contains("\"mb\":45", english);
        Assert.Contains("\"unusedDays\":10", english);
        Assert.Contains("App", english);
        Assert.Contains("English", english);
        Assert.Contains("Turkish", AiScanner.Prompt(batch, "tr"));
    }

    [Fact]
    public void Hide_takes_the_user_name_out()
    {
        var paths = tree.Paths with { Home = @"C:\Users\Secretname", LocalAppData = @"C:\Users\Secretname\AppData\Local", RoamingAppData = @"C:\Users\Secretname\AppData\Roaming" };
        Assert.Equal(@"%LOCALAPPDATA%\App", AiScanner.Hide(@"C:\Users\Secretname\AppData\Local\App", paths));
        Assert.Equal(@"%APPDATA%\App", AiScanner.Hide(@"C:\Users\Secretname\AppData\Roaming\App", paths));
        Assert.Equal(@"%USERPROFILE%\.tool", AiScanner.Hide(@"C:\Users\Secretname\.tool", paths));
        Assert.DoesNotContain("secretname", AiScanner.Hide(@"C:\Users\Secretname\AppData\Local\App\secretname-cache", paths), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secretname", AiScanner.Hide(@"D:\data\SECRETNAME\x", paths), StringComparison.OrdinalIgnoreCase);
    }

    ScanContext Excluding(params string[] folders) => new() { Paths = tree.Paths, Excluded = folders };

    [Fact]
    public void MayOffer_takes_only_app_data_inside_one_app_or_folders_named_like_junk()
    {
        bool May(string path) { Directory.CreateDirectory(path); return AiScanner.MayOffer(path, tree.Context); }
        Assert.True(May(Local(@"App\stuff")));
        Assert.True(May(Local("app-cache")));
        Assert.True(May(Path.Combine(tree.Paths.RoamingAppData, "App", "blobs")));
        Assert.True(May(Path.Combine(tree.Paths.Home, ".tool", "stuff")));
        Assert.False(May(Local("App")));
        Assert.False(May(Local(@"Microsoft\Cache")));
        Assert.False(May(Local(@"a\b\c\d\e")));
        Assert.False(May(Path.Combine(tree.Paths.Documents, "App", "cache")));
        Assert.False(May(Path.Combine(tree.Paths.Home, ".ssh", "cache")));
        Assert.False(May(Path.Combine(tree.Paths.Temp, "x")));
        Assert.False(AiScanner.MayOffer(Local(@"App\missing"), tree.Context));
    }

    [Fact]
    public void MayOffer_refuses_an_excluded_folder_and_what_is_inside_it()
    {
        var folder = Directory.CreateDirectory(Local(@"App\stuff\inner")).FullName;
        Assert.False(AiScanner.MayOffer(folder, Excluding(Local(@"App\stuff"))));
        Assert.False(AiScanner.MayOffer(folder, Excluding(folder)));
    }

    /// <summary>Cleaning the outer folder would take the excluded one with it (CacheEngine.Permitted refuses this).</summary>
    [Fact]
    public void MayOffer_refuses_a_folder_that_holds_an_excluded_folder()
    {
        var keep = Directory.CreateDirectory(Local(@"App\stuff\keep")).FullName;
        Assert.False(AiScanner.MayOffer(Local(@"App\stuff"), Excluding(keep)));
    }

    [Fact]
    public void Candidates_come_from_the_temp_tree_with_hidden_paths()
    {
        var big = Fill(Local(@"Vendor\blobs"));
        var cache = Fill(Local("thing-cache"), 35_000_000);
        Fill(Local(@"Vendor\small"), 1_000);
        Fill(Local("WholeApp"));
        Fill(Local(@"Microsoft\Edge"));
        var known = Fill(Local(@"Known\stuff"));
        Fill(Local(@"Secrets\profile\Cookies"));

        var found = Scanner().Candidates(tree.Context, [known], default);

        Assert.Equal([big, cache], found.Select(f => f.Path));
        Assert.Equal([1, 2], found.Select(f => f.Id));
        Assert.All(found, f => Assert.StartsWith("%LOCALAPPDATA%", f.Shown));
    }

    [Fact]
    public async Task Suggestions_are_always_medium_and_keep_is_dropped()
    {
        var first = Fill(Local(@"Vendor\blobs"), 50_000_000);
        Fill(Local(@"Other\stuff"), 40_000_000);
        var answer = """[{"id":1,"verdict":"cache","app":"Vendor","why":"safe to delete","safety":"Safe"},{"id":2,"verdict":"keep"}]""";
        var fake = FakeOpenCode.Create(tree, FakeOpenCode.TextEvent(answer));

        var result = await Scanner(fake).ScanAsync(tree.Context, [], "opencode/x-free", "en", null, default);

        Assert.Null(result.Error);
        Assert.Equal(2, result.Asked);
        var item = Assert.Single(result.Items);
        Assert.Equal((SafetyLevel.Medium, DeletionGate.AiSuggestion, first), (item.Safety, item.Gate, item.Paths[0]));
    }
}
