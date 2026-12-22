using Wurge.Core.Cleaning;
using Wurge.Core.Models;
using Wurge.Core.Safety;
using Wurge.Tests.Files;

namespace Wurge.Tests.Core;

public sealed class EraseTests : IDisposable
{
    readonly TestTree tree = new();
    readonly FakeBin bin;
    readonly Cleaner cleaner;

    public EraseTests()
    {
        bin = new(tree);
        cleaner = new(new DeletionSafety(tree.Paths), bin);
    }

    public void Dispose() => tree.Dispose();

    CleanReport Erase(ScanItem item, bool offered = true) => cleaner.Clean([item], "manual", "en", (_, _) => offered, permanent: true);

    string Cache => tree.At(@"AppData\Local\App\Cache");
    string Add(string name, int size = 1000) => tree.Home(@"AppData\Local\App\Cache\" + name, size);

    [Fact]
    public void A_folder_is_deleted_without_the_bin_read_only_files_too()
    {
        File.SetAttributes(Add(@"sub\a"), FileAttributes.ReadOnly);
        bin.Room = 0;
        var report = Erase(Make.Item(Cache));
        Assert.False(Directory.Exists(Cache));
        Assert.Empty(bin.Asked);
        Assert.True(report.Permanent);
        Assert.Equal(1000, report.BytesMoved);
        Assert.Empty(report.Failed);
    }

    [Fact]
    public void A_link_is_removed_but_what_it_points_to_stays()
    {
        var kept = tree.Home(@"Documents\keep.txt");
        Add("a");
        Make.Junction(Path.Combine(Cache, "link"), Path.GetDirectoryName(kept)!);
        Erase(Make.Item(Cache));
        Assert.False(Directory.Exists(Cache));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void Contents_only_keeps_the_folder_and_its_links()
    {
        var kept = tree.Home(@"Documents\keep.txt");
        var file = Add("a");
        var link = Path.Combine(Cache, "link");
        Make.Junction(link, Path.GetDirectoryName(kept)!);
        Erase(Make.Item(Cache, contentsOnly: true));
        Assert.False(File.Exists(file));
        Assert.True(Directory.Exists(link));
        Assert.True(File.Exists(kept));
        Directory.Delete(link);
    }

    [Fact]
    public void A_locked_file_stays_and_is_reported()
    {
        var locked = Add("locked", 300);
        var free = Add("free", 700);
        using var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);
        var report = Erase(Make.Item(Cache));
        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(free));
        Assert.Equal(700, report.BytesMoved);
        Assert.Equal(300, Assert.Single(report.Failed).Bytes);
    }

    [Fact]
    public void The_safety_checks_still_apply()
    {
        var file = Add("a");
        Erase(Make.Item(Cache), offered: false);
        Erase(Make.Item(tree.Paths.Home));
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData(@"D:\Windows\big.iso")]
    [InlineData(@"E:\Program Files\App\data.bin")]
    public void Files_in_another_disks_system_folders_are_refused(string path)
    {
        var decision = new DeletionSafety(tree.Paths).Evaluate(path, DeletionGate.UserFile, false, _ => true);
        Assert.False(decision.Allowed);
    }
}
