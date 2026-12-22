using Wurge.Core.Models;
using Wurge.Core.Scanning.Apps;

namespace Wurge.Tests.Apps;

public sealed class AppSuggestionTests
{
    static readonly DateTime Now = new(2027, 1, 15);

    static InstalledApp App(string name, string publisher = "Adobe Inc.", string? version = null, DateTime? used = null, string? folder = null) =>
        new() { Id = name + version, Name = name, Publisher = publisher, Version = version, LastUsed = used, InstallLocation = folder, Source = "win32" };

    static IReadOnlyList<InstalledApp> Apply(params InstalledApp[] apps) => AppSuggestions.Apply(apps, Now);

    [Fact]
    public void The_older_year_is_put_forward_and_the_newer_one_is_not()
    {
        var apps = Apply(App("Adobe Photoshop 2026"), App("Adobe Photoshop 2027"), App("Adobe Illustrator 2027"));

        Assert.Equal(["old", null, null], apps.Select(a => a.SuggestionKind));
        Assert.Equal([2026, 2027, 2027], apps.Select(a => a.Year));
        Assert.Contains("Adobe Photoshop 2027", apps[0].Suggestion!.Tr);
    }

    [Fact]
    public void An_adobe_name_without_a_year_gets_one_from_the_folder_or_the_version()
    {
        var apps = Apply(
            App("Adobe Premiere Pro", version: "26.1"),
            App("Adobe Media Encoder", folder: @"D:\Adobe\Adobe Media Encoder 2025"),
            App("Adobe Acrobat (64-bit)", version: "26.001"));

        Assert.Equal([2026, 2025, null], apps.Select(a => a.Year));
    }

    [Fact]
    public void Runtimes_microsoft_parts_and_editions_named_mid_way_are_left_alone()
    {
        var apps = Apply(
            App("Microsoft Visual C++ 2013 Redistributable (x64)", "Microsoft Corporation"),
            App("Microsoft Visual C++ 2015 Redistributable (x64)", "Microsoft Corporation"),
            App("Some Runtime 2024", "Contoso"), App("Some Runtime 2025", "Contoso"),
            App("Soundtrack - 2024 Edition", "Rare"), App("Soundtrack - 2026 Edition", "Rare"));

        Assert.All(apps, a => Assert.Null(a.Suggestion));
    }

    [Fact]
    public void Only_a_recorded_old_launch_counts_as_unused()
    {
        var apps = Apply(
            App("Blender", "Blender", used: Now.AddMonths(-14)),
            App("Figma", "Figma", used: Now.AddMonths(-2)),
            App("Vlc", "VideoLAN"));

        Assert.Equal(["unused", null, null], apps.Select(a => a.SuggestionKind));
    }
}
