using Wurge.Core.Models;
using Wurge.Core.Safety;
using Wurge.Tests.Files;

namespace Wurge.Tests.Core;

public sealed class DeletionSafetyTests : IDisposable
{
    readonly TestTree tree = new();
    readonly DeletionSafety safety;

    public DeletionSafetyTests() => safety = new(tree.Paths);
    public void Dispose() => tree.Dispose();

    bool Allowed(string path, DeletionGate gate = DeletionGate.Cache, bool contentsOnly = false) =>
        safety.Evaluate(path, gate, contentsOnly, _ => true).Allowed;

    string Folder(params string[] parts)
    {
        var path = Path.Combine(parts);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void An_ordinary_cache_folder_is_allowed_only_while_still_offered()
    {
        var cache = Folder(tree.Paths.LocalAppData, "App", "Cache");
        Assert.True(Allowed(cache));
        Assert.False(safety.Evaluate(cache, DeletionGate.Cache, false, _ => false).Allowed);
    }

    [Fact]
    public void Folders_on_the_never_remove_list_and_their_parents_are_refused()
    {
        var keep = safety.NeverRemove().ToList();
        foreach (var path in keep) Directory.CreateDirectory(path);
        foreach (var path in keep.Append(tree.Root))
        {
            Assert.False(Allowed(path), path);
            Assert.False(Allowed(path, contentsOnly: true) && path != tree.Paths.Temp, path);
        }
    }

    [Fact]
    public void Temp_may_be_emptied_but_not_removed()
    {
        Folder(tree.Paths.Temp);
        Assert.False(Allowed(tree.Paths.Temp));
        Assert.True(Allowed(tree.Paths.Temp, contentsOnly: true));
    }

    [Fact]
    public void Nothing_inside_windows_or_program_files_goes()
    {
        Assert.False(Allowed(Folder(tree.Paths.Windows, "Temp", "Cache")));
        Assert.False(Allowed(Folder(tree.Paths.ProgramFiles, "App", "Cache")));
        Assert.False(Allowed(Folder(tree.Paths.ProgramFilesX86, "App", "Cache")));
        Assert.False(Allowed(Folder(tree.Paths.ProgramData, "Package Cache", "x")));
    }

    [Theory]
    [InlineData(DeletionGate.Cache)]
    [InlineData(DeletionGate.AiSuggestion)]
    [InlineData(DeletionGate.AppLeftover)]
    public void Protected_names_are_refused(DeletionGate gate)
    {
        foreach (var name in new[] { ".ssh", "Cookies", "User Data", "local storage" })
            Assert.False(Allowed(Folder(tree.Paths.LocalAppData, "App", name), gate), name);
    }

    [Fact]
    public void An_ai_suggestion_holding_protected_data_two_levels_down_is_refused()
    {
        var folder = Folder(tree.Paths.LocalAppData, "App", "Cache");
        Folder(folder, "profile", "Cookies");
        Assert.False(Allowed(folder, DeletionGate.AiSuggestion));
    }

    [Fact]
    public void Large_files_gate_takes_single_files_only()
    {
        var file = tree.Home("Videos/clip.mp4");
        Assert.True(Allowed(file, DeletionGate.UserFile));
        Assert.False(Allowed(Path.GetDirectoryName(file)!, DeletionGate.UserFile));
    }

    [Fact]
    public void A_system_file_is_refused_outside_the_cache_gate()
    {
        var file = tree.Home("Videos/sys.bin");
        File.SetAttributes(file, FileAttributes.System);
        Assert.False(Allowed(file, DeletionGate.UserFile));
        File.SetAttributes(file, FileAttributes.Normal);
    }

    [Fact]
    public void Junctions_and_paths_through_them_are_refused()
    {
        var target = Folder(tree.Paths.LocalAppData, "Real", "Cache");
        Folder(target, "inner");
        var link = Path.Combine(tree.Paths.LocalAppData, "App", "Link");
        Make.Junction(link, target);
        Assert.False(Allowed(link));
        Assert.False(Allowed(Path.Combine(link, "inner")));
    }

    [Fact]
    public void Missing_and_unusable_paths_are_refused()
    {
        Assert.False(Allowed(Path.Combine(tree.Paths.LocalAppData, "nothing", "here")));
        Assert.False(Allowed(Path.GetPathRoot(tree.Root)!));
        Assert.False(Allowed(@"\\server\share\cache"));
        Assert.False(Allowed("relative\\cache"));
        Assert.False(Allowed(""));
    }

    [Fact]
    public void Wurge_never_removes_the_folder_it_runs_from() => Assert.False(Allowed(AppContext.BaseDirectory));
}
