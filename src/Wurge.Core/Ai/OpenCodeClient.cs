using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Wurge.Core.Models;

namespace Wurge.Core.Ai;

public sealed record OpenCodeModel(string Id, bool Free);
public sealed record OpenCodeReply(string? Text, LText? Error, bool Limited = false, TimeSpan? RetryAfter = null);

/// <summary>
/// Runs the opencode the user already has, the way they would in a terminal. Wurge holds no key and asks for none:
/// opencode's own free models need none, and a user's own providers stay inside opencode.
/// </summary>
public sealed partial class OpenCodeClient(string workFolder, string? executable)
{
    /// <summary>
    /// Folder names reach the model, and a folder can be named anything. So the agent gets no tools at all:
    /// whatever a name says, it can only answer with text.
    /// opencode 1 knows only "permission" and refuses to start when it sees version 2's "permissions".
    /// </summary>
    internal static string Config(bool version1) => $$"""
        {
          "$schema": "https://opencode.ai/config.json",
          "share": "disabled",
          "permission": {
            "*": "deny",
            "bash": "deny", "edit": "deny", "read": "deny", "glob": "deny", "grep": "deny", "list": "deny",
            "webfetch": "deny", "websearch": "deny", "task": "deny", "skill": "deny", "external_directory": "deny"
          }{{(version1 ? "" : ",\n  \"permissions\": [{ \"action\": \"*\", \"resource\": \"*\", \"effect\": \"deny\" }]")}}
        }
        """;

    public string? Executable => executable;
    public string WorkFolder => workFolder;

    public static OpenCodeClient Detect(string workFolder) => new(workFolder, Locate());

    public static string? Locate()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"))
            .Append(Path.Combine(home, ".opencode", "bin"))
            .Append(Path.Combine(home, ".bun", "bin"))
            .Append(Path.Combine(home, "scoop", "shims"));
        foreach (var folder in folders)
        {
            try
            {
                if (!Path.IsPathFullyQualified(folder)) continue;
                var exe = Path.Combine(folder, "opencode.exe");
                if (File.Exists(exe)) return exe;
                var cmd = Path.Combine(folder, "opencode.cmd");
                if (File.Exists(cmd) && BehindShim(cmd) is { } real) return real;
            }
            catch { }
        }
        return null;
    }

    /// <summary>npm puts a .cmd in front of the program. Starting the program itself keeps cmd.exe, and its quoting, out of it.</summary>
    internal static string? BehindShim(string cmd)
    {
        var match = ShimTarget().Match(File.ReadAllText(cmd));
        if (!match.Success) return null;
        var exe = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(cmd)!, match.Groups[1].Value.TrimStart('\\')));
        return File.Exists(exe) ? exe : null;
    }

    [GeneratedRegex("""%(?:~dp0|dp0%)([^"\r\n]*?opencode\.exe)""", RegexOptions.IgnoreCase)]
    private static partial Regex ShimTarget();

    public async Task<IReadOnlyList<OpenCodeModel>> ModelsAsync(CancellationToken ct)
    {
        var (_, output) = await RunAsync(["models"], null, TimeSpan.FromSeconds(30), ct);
        return ParseModels(output);
    }

    internal static IReadOnlyList<OpenCodeModel> ParseModels(string output) =>
        [.. output.Split('\n').Select(l => l.Trim()).Where(l => ModelId().IsMatch(l)).Distinct()
            .Select(id => new OpenCodeModel(id, IsFree(id))).OrderByDescending(m => m.Free).ThenBy(m => m.Id == "opencode/big-pickle" ? 0 : 1)];

    [GeneratedRegex(@"^[\w.\-]+(/[\w.\-:@]+)+$")]
    private static partial Regex ModelId();

    static bool IsFree(string id) => id.StartsWith("opencode/") && (id.EndsWith("-free") || id == "opencode/big-pickle");

    public static string CommandLine(string model) => $"opencode run --agent plan --format json --title Wurge -m {model}";

    bool? _version1;

    async Task<bool> IsVersion1Async(CancellationToken ct)
    {
        if (_version1 is { } known) return known;
        var (_, output) = await RunAsync(["--version"], null, TimeSpan.FromSeconds(30), ct);
        return (_version1 = Version1().IsMatch(output)).Value;
    }

    [GeneratedRegex(@"^\s*(opencode\s+)?v?[01]\.\d+\.\d+", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Version1();

    public async Task<OpenCodeReply> AskAsync(string model, string prompt, Action<string>? log, CancellationToken ct)
    {
        Directory.CreateDirectory(workFolder);
        await File.WriteAllTextAsync(Path.Combine(workFolder, "opencode.json"), Config(await IsVersion1Async(ct)), ct);
        var text = new StringBuilder();
        OpenCodeReply? error = null;
        var (code, output) = await RunAsync(["run", "--agent", "plan", "--format", "json", "--title", "Wurge", "-m", model, prompt], line =>
        {
            var (part, problem) = ParseEvent(line);
            if (part is not null) { text.Append(part); log?.Invoke($"  … {text.Length} chars"); }
            if (problem is not null) error = problem;
        }, TimeSpan.FromMinutes(4), ct);
        if (error is not null) return error;
        if (text.Length > 0) return new(text.ToString(), null);
        var tail = output.Trim();
        if (tail.Length > 300) tail = tail[^300..];
        return new(null, code == -1
            ? new("opencode took too long to answer.", "opencode çok geç yanıt verdi.")
            : new($"opencode gave no answer. {tail}", $"opencode yanıt vermedi. {tail}"));
    }

    /// <summary>One line of `--format json`: a piece of the answer, or what went wrong.</summary>
    internal static (string? Text, OpenCodeReply? Error) ParseEvent(string line)
    {
        if (!line.StartsWith('{')) return default;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "text":
                    return (root.GetProperty("part").GetProperty("text").GetString(), null);
                case "error":
                    var e = root.GetProperty("error");
                    // Version 1 puts the details one level deeper, under "data".
                    var data = e.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : e;
                    var message = data.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                    var limited = (data.TryGetProperty("status", out var s) || data.TryGetProperty("statusCode", out s)) && s.ValueKind == JsonValueKind.Number && s.GetInt32() == 429;
                    TimeSpan? retry = null;
                    foreach (var holder in new[] { root, e })
                        if (holder.TryGetProperty("retryAfterMs", out var r) && r.ValueKind == JsonValueKind.Number) retry = TimeSpan.FromMilliseconds(r.GetDouble());
                    if (!limited) return (null, new(null, new("opencode: " + message, "opencode: " + message)));
                    var minutes = retry is { } t ? (int)Math.Ceiling(t.TotalMinutes) : 0;
                    return (null, new(null, minutes > 0
                        ? new($"opencode's free limit is used up. Try again in about {minutes} min, or pick a model from your own account.",
                              $"opencode'un ücretsiz kullanım sınırı doldu. Yaklaşık {minutes} dk sonra yeniden deneyin veya kendi hesabınızdan bir model seçin.")
                        : new("opencode's free limit is used up. Try again later, or pick a model from your own account.",
                              "opencode'un ücretsiz kullanım sınırı doldu. Daha sonra yeniden deneyin veya kendi hesabınızdan bir model seçin."),
                        true, retry));
            }
        }
        catch (Exception x) when (x is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return default;
    }

    async Task<(int Code, string Output)> RunAsync(IReadOnlyList<string> args, Action<string>? onLine, TimeSpan timeout, CancellationToken ct)
    {
        if (executable is null) return (-2, "");
        Directory.CreateDirectory(workFolder);
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workFolder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var output = new StringBuilder();
        async Task Pump(StreamReader reader, bool parse)
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                lock (output) if (output.Length < 200_000) output.AppendLine(line);
                if (parse) onLine?.Invoke(line);
            }
        }
        var pumps = Task.WhenAll(Pump(process.StandardOutput, true), Pump(process.StandardError, false));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try { await process.WaitForExitAsync(limit.Token); await pumps.WaitAsync(TimeSpan.FromSeconds(5), limit.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            ct.ThrowIfCancellationRequested();
            return (-1, output.ToString());
        }
        catch (TimeoutException) { }
        lock (output) return (process.ExitCode, output.ToString());
    }
}
