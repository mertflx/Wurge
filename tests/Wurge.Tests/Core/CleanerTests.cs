using Wurge.Core.Cleaning;
using Wurge.Core.Models;
using Wurge.Core.Safety;
using Wurge.Tests.Files;

namespace Wurge.Tests.Core;

public sealed class CleanerTests : IDisposable
{
    readonly TestTree tree = new();
    readonly FakeBin bin;
    readonly Cleaner cleaner;

    public CleanerTests()
    {
        bin = new(tree);
        cleaner = new(new DeletionSafety(tree.Paths), bin);
    }

    public void Dispose() => tree.Dispose();

    CleanReport Clean(ScanItem item, bool offered = true) => cleaner.Clean([item], "manual", "en", (_, _) => offered);

    string Cache => tree.At(@"AppData\Local\App\Cache");
    string Add(string name, int size = 1000) => tree.Home(@"AppData\Local\App\Cache\" + name, size);

    [Fact]
    public void A_cache_folder_moves_whole()
    {
        Add("a");
        var report = Clean(Make.Item(Cache));
        Assert.False(Directory.Exists(Cache));
        Assert.Equal(1000, report.BytesMoved);
        Assert.Empty(report.Failed);
        Assert.Single(report.Moved);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public void A_full_bin_leaves_everything_in_place(long room)
    {
        var file = Add("a");
        bin.Room = room;
        var report = Clean(Make.Item(Cache));
        Assert.True(File.Exists(file));
        Assert.Empty(bin.Asked);
        Assert.Equal(0, report.BytesMoved);
        Assert.Contains("Recycle Bin", Assert.Single(report.Failed).Reason.En);
    }

    [Fact]
    public void Something_no_longer_offered_stays()
    {
        var file = Add("a");
        var report = Clean(Make.Item(Cache), offered: false);
        Assert.True(File.Exists(file));
        Assert.Empty(bin.Asked);
        Assert.Contains("changed", Assert.Single(report.Failed).Reason.En);
    }

    [Fact]
    public void A_partly_locked_cache_folder_loses_the_rest()
    {
        var locked = Add("locked", 300);
        var free = Add("free", 700);
        using var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);
        var report = Clean(Make.Item(Cache));
        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(free));
        Assert.Equal(700, report.BytesMoved);
        Assert.Equal(700, Assert.Single(report.Moved).Bytes);
        Assert.Equal(300, Assert.Single(report.Failed).Bytes);
    }

    [Fact]
    public void A_stuck_folder_that_is_not_a_cache_is_not_taken_apart()
    {
        var file = tree.Home(@"code\app\node_modules\x.js", 500);
        var folder = Path.GetDirectoryName(file)!;
        bin.Refuses = p => p == folder;
        var report = Clean(Make.Item(folder, DeletionGate.ProjectArtifact));
        Assert.True(File.Exists(file));
        Assert.Equal([folder], bin.Asked);
        Assert.Single(report.Failed);
    }

    [Fact]
    public void Contents_only_keeps_the_folder()
    {
        Add("a");
        Add(@"sub\b");
        var report = Clean(Make.Item(Cache, contentsOnly: true));
        Assert.True(Directory.Exists(Cache));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Cache));
        Assert.Equal(2000, report.BytesMoved);
    }

    [Fact]
    public void A_junction_inside_is_left_and_its_target_is_untouched()
    {
        var precious = tree.Home(@"Documents\precious.txt", 400);
        Add("a");
        var link = Path.Combine(Cache, "link");
        Make.Junction(link, Path.GetDirectoryName(precious)!);
        var report = Clean(Make.Item(Cache, contentsOnly: true));
        Assert.True(Directory.Exists(link));
        Assert.True(File.Exists(precious));
        Assert.DoesNotContain(link, bin.Asked);
        Assert.Equal(1000, report.BytesMoved);
        Assert.Empty(report.Failed);
    }

    [Fact]
    public void Progress_ends_with_the_total()
    {
        Add("a");
        var seen = new List<CleanProgress>();
        cleaner.Clean([Make.Item(Cache)], "manual", "en", (_, _) => true, seen.Add);
        Assert.Equal((1, 1, 1000L), (seen[^1].Done, seen[^1].Total, seen[^1].BytesMoved));
    }
}
