using System.Text.RegularExpressions;
using Wurge.Core.Models;

namespace Wurge.Core.Scanning.Apps;

/// <summary>Which installed apps a person might want gone: an older year of one they also have newer, or one not opened for months.</summary>
public static partial class AppSuggestions
{
    const int UnusedMonths = 6;

    public static IReadOnlyList<InstalledApp> Apply(IReadOnlyList<InstalledApp> apps, DateTime now)
    {
        var dated = apps.Select(a => a with { Year = YearOf(a) }).ToList();

        var newest = dated.Select(a => (App: a, Line: LineOf(a))).Where(x => x.Line is not null)
            .GroupBy(x => x.Line!, x => x.App, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MaxBy(a => a.Year)!, StringComparer.OrdinalIgnoreCase);

        return dated.Select(a =>
        {
            if (LineOf(a) is { } line && newest[line] is var latest && latest.Year > a.Year)
            {
                var en = $"A newer version is installed: {latest.Name}. If your plug-ins and settings have moved over, this one can go.";
                var tr = $"Daha yeni sürümü yüklü: {latest.Name}. Eklenti ve ayarlarınızı yenisine taşıdıysanız bunu kaldırabilirsiniz.";
                if (a.LastUsed > now.AddMonths(-1))
                {
                    en += " You did open this older one in the last month.";
                    tr += " Yine de bu eski sürümü son bir ay içinde açmışsınız.";
                }
                return a with { Suggestion = new(en, tr), SuggestionKind = "old" };
            }
            // Only a date Windows actually recorded counts: no record says nothing.
            if (a.LastUsed is { } used && used < now.AddMonths(-UnusedMonths) && !(a.InstalledOn > now.AddMonths(-UnusedMonths)) && !Needed(a))
            {
                var months = (int)((now - used).TotalDays / 30.44);
                return a with
                {
                    Suggestion = new($"Not opened for {months} months, as far as Windows recorded.", $"Windows kayıtlarına göre {months} aydır açılmadı."),
                    SuggestionKind = "unused",
                };
            }
            return a;
        }).ToList();
    }

    /// <summary>The year in the name, in the install folder's name, or behind Adobe's version number.</summary>
    static int? YearOf(InstalledApp app)
    {
        if (Year().Match(app.Name) is { Success: true } inName) return int.Parse(inName.Value);
        if (app.Publisher?.StartsWith("Adobe", StringComparison.OrdinalIgnoreCase) != true) return null;
        if (app.InstallLocation is { } folder && Year().Match(Path.GetFileName(folder.TrimEnd('\\'))) is { Success: true } inFolder)
            return int.Parse(inFolder.Value);
        if (!int.TryParse(app.Version?.Split('.')[0], out var major)) return null;
        // The number each program carried in its 2024 release.
        foreach (var (name, in2024) in AdobeMajors)
            if (app.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                return major >= in2024 - 4 && major <= in2024 + 8 ? 2024 + major - in2024 : null;
        return null;
    }

    static readonly (string Name, int Major)[] AdobeMajors =
    [
        ("Photoshop", 25), ("Premiere Pro", 24), ("After Effects", 24), ("Media Encoder", 24), ("Audition", 24),
        ("Illustrator", 28), ("InDesign", 19), ("Bridge", 14), ("Animate", 24),
    ];

    /// <summary>"Adobe Photoshop 2026" and "Adobe Photoshop 2027" are one line. Null when versions are meant to sit side by side.</summary>
    static string? LineOf(InstalledApp app)
    {
        if (app.Year is null || Needed(app)) return null;
        var m = TrailingYear().Match(app.Name);
        if (m.Success) return m.Groups["name"].Value + m.Groups["tail"].Value;
        return app.Publisher?.StartsWith("Adobe", StringComparison.OrdinalIgnoreCase) == true && !Year().IsMatch(app.Name) ? app.Name : null;
    }

    /// <summary>Runtimes, drivers and Windows' own parts: other programs lean on them, whatever their age.</summary>
    static bool Needed(InstalledApp app) =>
        app.Publisher?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) == true
        || app.Publisher is { } p && AppNames.IsReserved(p)
        || Support().IsMatch(app.Name);

    [GeneratedRegex(@"\b20[12]\d\b")]
    private static partial Regex Year();

    [GeneratedRegex(@"^(?<name>.+?)\s+20[12]\d(?<tail>\s*\([^)]*\))?$")]
    private static partial Regex TrailingYear();

    [GeneratedRegex(@"redistributable|runtime|\bSDK\b|framework|driver|visual c\+\+|\.net\b|\bjava\b|\bpython\b|creative cloud", RegexOptions.IgnoreCase)]
    private static partial Regex Support();
}
