using System.Text.Json;
using System.Text.Json.Serialization;
using Wurge.Core.Models;

namespace Wurge.Core.Util;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

public sealed record Settings
{
    public string Language { get; init; } = "system";
    public string Theme { get; init; } = "auto";
    public bool KeepInTray { get; init; } = true;
    public bool LaunchAtLogin { get; init; }
    public bool ScanOnOpen { get; init; } = true;
    public bool AutoClean { get; init; }
    /// <summary>daily, weekly, monthly.</summary>
    public string AutoCleanEvery { get; init; } = "monthly";
    public DateTime? LastAutoClean { get; init; }
    public int StaleProjectMonths { get; init; } = 6;
    public long LargeFileMinBytes { get; init; } = 100_000_000;
    public List<string> Excluded { get; init; } = [];
    public List<string> ExtraFolders { get; init; } = [];
    /// <summary>The picked disk ("D:\\"); null is the one Windows is on.</summary>
    public string? Drive { get; init; }
    public bool Onboarded { get; init; }
    public bool AiConsent { get; init; }
    public string? AiModel { get; init; }
    public Dictionary<string, StepRecord> LastScan { get; init; } = [];

    [JsonIgnore]
    public string EffectiveLanguage => Language is "tr" or "en" ? Language
        : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
}

/// <summary>What the last finished scan of a step found, for the dimmed figures after a restart.</summary>
public sealed record StepRecord(DateTime At, int Count, long Bytes, long SafeBytes, long? SystemBytes = null);

/// <summary>A small JSON file, written to a temporary name first so a crash never leaves half a file.</summary>
public sealed class JsonFile<T>(string path, Func<T> fallback) where T : class
{
    readonly Lock gate = new();
    T? value;

    public T Value { get { lock (gate) return value ??= Read(); } }

    T Read()
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json.Options) ?? fallback(); }
        catch { return fallback(); }
    }

    public T Update(Func<T, T> change)
    {
        lock (gate)
        {
            value = change(value ??= Read());
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json.Options));
            File.Move(temp, path, true);
            return value;
        }
    }
}

public sealed record History
{
    public long LifetimeBytes { get; init; }
    public List<CleanReport> Entries { get; init; } = [];
}
