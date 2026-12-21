using System.Text.Json;
using Wurge.Core.Ai;
using Wurge.Tests.Files;

namespace Wurge.Tests.Core;

/// <summary>A .cmd that stands in for opencode: it writes down its first arguments and prints a canned reply.</summary>
static class FakeOpenCode
{
    public static string Create(TestTree tree, params string[] lines) => Create(tree, "opencode v2.0.32", lines);

    public static string CreateVersion(TestTree tree, string version, params string[] lines) => Create(tree, version, lines);

    static string Create(TestTree tree, string version, string[] lines)
    {
        var folder = Directory.CreateDirectory(Path.Combine(tree.Root, "fake-" + Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllLines(Path.Combine(folder, "reply.txt"), lines);
        var cmd = Path.Combine(folder, "fake.cmd");
        File.WriteAllText(cmd, "@echo off\r\nif \"%~1\"==\"--version\" (echo " + version + "& exit /b)\r\n>args.txt echo %1 %2 %3 %4 %5 %6 %7 %8 %9\r\ntype \"%~dp0reply.txt\"\r\n");
        return cmd;
    }

    public static string TextEvent(string text) => JsonSerializer.Serialize(new { type = "text", part = new { text } });
}

public sealed class OpenCodeClientTests : IDisposable
{
    readonly TestTree tree = new();
    public void Dispose() => tree.Dispose();

    string Work => Path.Combine(tree.Root, "work");
    Task<OpenCodeReply> Ask(params string[] lines) =>
        new OpenCodeClient(Work, FakeOpenCode.Create(tree, lines)).AskAsync("opencode/x-free", "hello there", null, default);

    [Fact]
    public void ParseEvent_reads_text_and_ignores_the_rest()
    {
        Assert.Equal("hi", OpenCodeClient.ParseEvent(FakeOpenCode.TextEvent("hi")).Text);
        foreach (var line in new[] { "", "plain log", "{broken", "{}", """{"type":"step_start"}""", """{"type":5}""", """{"type":"text"}""" })
            Assert.Equal((null, null), OpenCodeClient.ParseEvent(line));
    }

    [Fact]
    public void ParseEvent_reports_errors()
    {
        var error = OpenCodeClient.ParseEvent("""{"type":"error","error":{"message":"boom","status":500}}""").Error!;
        Assert.False(error.Limited);
        Assert.Contains("boom", error.Error!.En);
    }

    [Theory]
    [InlineData("""{"type":"error","error":{"status":429,"retryAfterMs":90000}}""", 2)]
    [InlineData("""{"type":"error","retryAfterMs":600000,"error":{"status":429}}""", 10)]
    [InlineData("""{"type":"error","error":{"status":429}}""", null)]
    [InlineData("""{"type":"error","error":{"name":"APIError","data":{"message":"slow down","statusCode":429}}}""", null)]
    public void ParseEvent_knows_the_free_limit(string line, int? minutes)
    {
        var error = OpenCodeClient.ParseEvent(line).Error!;
        Assert.True(error.Limited);
        Assert.Equal(minutes is not null, error.RetryAfter is not null);
        Assert.Contains(minutes is { } m ? $"about {m} min" : "later", error.Error!.En);
    }

    [Fact]
    public void ParseModels_keeps_model_ids_and_puts_free_ones_first()
    {
        var models = OpenCodeClient.ParseModels("Models:\r\nanthropic/claude-x\r\nopencode/a-free\r\nopencode/big-pickle\r\n\u001b[0m\r\nopencode/a-free\r\nnot a model\r\nopencode/paid\r\n");
        Assert.Equal(["opencode/big-pickle", "opencode/a-free", "anthropic/claude-x", "opencode/paid"], models.Select(m => m.Id));
        Assert.Equal([true, true, false, false], models.Select(m => m.Free));
    }

    [Theory]
    [InlineData("""
        "%_prog%"  "%dp0%\node_modules\opencode-ai\bin\opencode.exe" %*
        """)]
    [InlineData("""
        @"%~dp0\node_modules\opencode-ai\bin\opencode.exe" %*
        """)]
    public void BehindShim_finds_the_program(string line)
    {
        var exe = tree.Home(@"npm\node_modules\opencode-ai\bin\opencode.exe", 10);
        var shim = tree.At(@"npm\opencode.cmd");
        File.WriteAllText(shim, "@ECHO off\r\n" + line + "\r\n");
        Assert.Equal(exe, OpenCodeClient.BehindShim(shim), ignoreCase: true);
    }

    [Fact]
    public void BehindShim_gives_nothing_without_a_real_program()
    {
        var shim = tree.At("opencode.cmd");
        File.WriteAllText(shim, "\"%~dp0\\missing\\opencode.exe\" %*");
        Assert.Null(OpenCodeClient.BehindShim(shim));
        File.WriteAllText(shim, "node something.js");
        Assert.Null(OpenCodeClient.BehindShim(shim));
    }

    [Fact]
    public async Task AskAsync_joins_the_text_and_runs_the_plan_agent_in_the_work_folder()
    {
        var reply = await Ask("some log line", FakeOpenCode.TextEvent("[1,"), FakeOpenCode.TextEvent("2] ş"));
        Assert.Null(reply.Error);
        Assert.Equal("[1,2] ş", reply.Text);
        Assert.Equal("run --agent plan --format json --title Wurge -m opencode/x-free", File.ReadAllText(Path.Combine(Work, "args.txt")).Trim());
    }

    [Theory]
    [InlineData("1.18.30", true)]
    [InlineData("0.9.1", true)]
    [InlineData("opencode v2.0.32", false)]
    [InlineData("opencode v10.1.0", false)]
    public async Task AskAsync_writes_a_config_the_installed_version_accepts_and_denies_every_tool(string version, bool version1)
    {
        var exe = FakeOpenCode.CreateVersion(tree, version, FakeOpenCode.TextEvent("ok"));
        Assert.Equal("ok", (await new OpenCodeClient(Work, exe).AskAsync("opencode/x-free", "hello there", null, default)).Text);
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(Work, "opencode.json")));
        Assert.Equal("deny", config.RootElement.GetProperty("permission").GetProperty("*").GetString());
        Assert.Equal(!version1, config.RootElement.TryGetProperty("permissions", out var rules));
        if (!version1) Assert.Equal("deny", rules[0].GetProperty("effect").GetString());
    }

    [Fact]
    public async Task AskAsync_returns_the_limit_error_over_partial_text()
    {
        var reply = await Ask(FakeOpenCode.TextEvent("partial"), """{"type":"error","error":{"status":429,"retryAfterMs":60000}}""");
        Assert.Null(reply.Text);
        Assert.True(reply.Limited);
        Assert.Equal(TimeSpan.FromMinutes(1), reply.RetryAfter);
    }

    [Fact]
    public async Task AskAsync_with_no_answer_says_so()
    {
        var reply = await Ask("something went wrong");
        Assert.Contains("something went wrong", reply.Error!.En);
    }

    [Fact]
    public async Task ModelsAsync_reads_the_list_and_no_program_means_no_models()
    {
        var models = await new OpenCodeClient(Work, FakeOpenCode.Create(tree, "opencode/a-free")).ModelsAsync(default);
        Assert.Equal("opencode/a-free", Assert.Single(models).Id);
        Assert.Empty(await new OpenCodeClient(Work, null).ModelsAsync(default));
    }

    async Task<JsonElement> Config()
    {
        await Ask(FakeOpenCode.TextEvent("ok"));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Work, "opencode.json")));
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task The_work_folder_config_denies_the_built_in_tools()
    {
        var config = await Config();
        Assert.Equal("disabled", config.GetProperty("share").GetString());
        var permissions = config.GetProperty("permission").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        Assert.All(permissions.Values, v => Assert.Equal("deny", v));
        foreach (var tool in new[] { "bash", "edit", "read", "glob", "grep", "list", "webfetch", "websearch", "task", "skill", "external_directory" })
            Assert.Contains(tool, permissions.Keys);
    }

    /// <summary>opencode allows what isn't listed, including the tools of MCP servers in the user's own config.</summary>
    [Fact]
    public async Task The_work_folder_config_denies_every_other_tool_too()
    {
        var config = await Config();
        var map = config.GetProperty("permission").TryGetProperty("*", out var all) && all.GetString() == "deny";
        var list = config.TryGetProperty("permissions", out var rules) && rules.EnumerateArray().Any(r =>
            r.GetProperty("action").GetString() == "*" && r.GetProperty("resource").GetString() == "*" && r.GetProperty("effect").GetString() == "deny");
        Assert.True(map || list, "no rule that denies every tool");
    }
}
