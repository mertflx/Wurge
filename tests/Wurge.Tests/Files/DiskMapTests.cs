using Wurge.Core.Models;
using Wurge.Core.Scanning.Files;

namespace Wurge.Tests.Files;

public sealed class DiskMapTests : IDisposable
{
    readonly TestTree _t = new();
    public void Dispose() => _t.Dispose();

    Task<IReadOnlyList<MapTile>> Build(params string[] counted) =>
        new DiskMapBuilder().BuildAsync(_t.Root, _t.Paths, counted, default);

    [Fact]
    public async Task Sorts_the_drive_into_buckets_without_counting_twice()
    {
        _t.Drive(@"Windows\System32\a.dll", 100);
        _t.Drive(@"Program Files\App\app.exe", 200);
        _t.Drive(@"Program Files (x86)\Steam\steamapps\common\Portal\pak.bin", 300);
        _t.Drive(@"Program Files (x86)\Steam\steam.exe", 50);
        _t.Drive("pagefile.sys", 400);
        _t.Drive(@"ProgramData\Vendor\x", 500);
        _t.Home(@"AppData\Local\SomeApp\x", 600);
        _t.Home(@"AppData\Local\Docker\wsl\disk\data.vhdx", 700);
        _t.Home(@".tool\x", 800);
        _t.Home(@"Documents\Work\x", 900);
        _t.Home(@"Documents\loose.txt", 10);
        _t.Home(@"Projects\x", 1000);
        _t.Home(@"Documents\mail.pst", 1100);
        var counted = _t.Home(@"Downloads\big.zip", 9000);
        var countedFolder = Path.GetDirectoryName(_t.Home(@"AppData\Local\SomeApp\Cache\c", 7000))!;

        var tiles = await Build(counted, countedFolder);

        long Size(string bucket, string name) => tiles.Where(t => t.Bucket == bucket && t.Name == name).Sum(t => t.Bytes);
        Assert.Equal(100, Size("managedByWindows", "Windows"));
        Assert.Equal(200, Size("managedByWindows", "Program Files"));
        Assert.Equal(50, Size("managedByWindows", "Program Files (x86)"));
        Assert.Equal(400, Size("managedByWindows", "pagefile.sys"));
        Assert.Equal(300, Size("managedInApps", "Portal"));
        Assert.Equal(700, Size("managedInApps", "Docker"));
        Assert.Equal(1100, Size("managedInApps", "Outlook"));
        Assert.Equal(500, Size("leftAlone", "Vendor"));
        Assert.Equal(600, Size("leftAlone", "SomeApp"));
        Assert.Equal(800, Size("leftAlone", ".tool"));
        Assert.Equal(900, Size("yourFiles", "Work"));
        Assert.Equal(10, Size("yourFiles", "Documents"));
        Assert.Equal(1000, Size("yourFiles", "Projects"));
        Assert.Equal(6660, tiles.Sum(t => t.Bytes));
        Assert.Equal(340, DiskMapBuilder.UnaccountedBytes(7000, tiles));
        Assert.Equal(0, DiskMapBuilder.UnaccountedBytes(10, tiles));
    }

    [Fact]
    public async Task Can_be_cancelled()
    {
        _t.Home(@"Documents\x");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DiskMapBuilder().BuildAsync(_t.Root, _t.Paths, [], new CancellationToken(true)));
    }
}

public sealed class TrailingSpaceTests : IDisposable
{
    readonly TestTree _t = new();
    public void Dispose()
    {
        var odd = @"\\?\" + Path.Combine(_t.Root, "Windows ");
        if (Directory.Exists(odd)) Directory.Delete(odd, true);
        _t.Dispose();
    }

    [Fact]
    public async Task A_folder_with_a_trailing_space_is_not_counted_as_its_namesake()
    {
        _t.Drive(@"Windows\a.dll", 100);
        Directory.CreateDirectory(@"\\?\" + Path.Combine(_t.Root, "Windows "));

        var tiles = await new DiskMapBuilder().BuildAsync(_t.Root, _t.Paths, [], default);

        Assert.Equal(100, tiles.Sum(t => t.Bytes));
    }
}
