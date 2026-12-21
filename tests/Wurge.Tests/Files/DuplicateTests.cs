using Wurge.Core.Models;
using Wurge.Core.Scanning.Files;

namespace Wurge.Tests.Files;

public sealed class DuplicateTests : IDisposable
{
    readonly TestTree _t = new();
    public void Dispose() => _t.Dispose();

    static ScanItem Item(string path) => new()
    {
        Id = "path:" + path.ToLowerInvariant(),
        Title = new(Path.GetFileName(path), Path.GetFileName(path)),
        Gate = DeletionGate.UserFile,
        Paths = [path],
    };

    static Task<IReadOnlyList<DuplicateGroup>> Find(params string[] paths) =>
        new DuplicateFinder().FindAsync(paths.Select(Item).ToList(), default);

    [Fact]
    public async Task Groups_only_identical_content()
    {
        var a = _t.Home(@"Documents\a.bin", 300_000, 1);
        var copy = _t.Home(@"Documents\a (1).bin", 300_000, 1);
        var other = _t.Home(@"Documents\b.bin", 300_000, 2);
        // Same ends, different middle: only the full hash tells them apart.
        var middle = _t.Home(@"Documents\c.bin", 300_000, 1);
        using (var s = File.OpenWrite(middle)) { s.Position = 150_000; s.Write([1, 2, 3, 4]); }

        var group = Assert.Single(await Find(a, copy, other, middle));

        Assert.Equal(300_000, group.EachBytes);
        Assert.Equal([Item(copy).Id, Item(a).Id], group.ItemIds);
        Assert.Equal(Item(a).Id, group.KeeperId);
    }

    [Fact]
    public async Task Hard_links_are_not_duplicates()
    {
        var a = _t.Home(@"Documents\a.bin", 5000, 1);
        var link = _t.At(@"Documents\link.bin");
        Assert.True(TestTree.HardLink(link, a));

        Assert.Empty(await Find(a, link));

        var copy = _t.Home(@"Downloads\a.bin", 5000, 1);
        Assert.Equal(2, Assert.Single(await Find(a, link, copy)).ItemIds.Count);
    }

    [Theory]
    [InlineData(@"C:\u\Documents\deep\er\a.txt", @"C:\u\Downloads\a.txt")]
    [InlineData(@"C:\u\Documents\deep\er\a.txt", @"C:\u\Desktop\a.txt")]
    [InlineData(@"C:\u\Downloads\a.txt", @"C:\u\AppData\Local\Temp\a.txt")]
    [InlineData(@"C:\u\Documents\x\report.txt", @"C:\u\Documents\report (1).txt")]
    [InlineData(@"C:\u\Documents\x\report.txt", @"C:\u\Documents\report - Copy.txt")]
    [InlineData(@"C:\u\Documents\x\rapor.txt", @"C:\u\Documents\rapor - Kopya (2).txt")]
    [InlineData(@"C:\u\Documents\a.txt", @"C:\u\Documents\x\a.txt")]
    public void Keeps_the_better_copy(string keep, string other)
    {
        Assert.Equal(keep, DuplicateKeeper.SuggestedKeeperPath([other, keep]));
        Assert.Equal(keep, DuplicateKeeper.SuggestedKeeperPath([keep, other]));
    }
}
