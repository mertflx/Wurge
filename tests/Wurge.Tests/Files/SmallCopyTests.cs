using Wurge.Core.Models;
using Wurge.Core.Scanning;
using Wurge.Core.Scanning.Files;

namespace Wurge.Tests.Files;

public sealed class SmallCopyTests : IDisposable
{
    readonly TestTree _t = new();
    readonly LargeFileScanner _scanner = new(_ => null);
    const int Over = (int)ScanContext.DuplicateMinBytes + 100;

    public void Dispose() => _t.Dispose();

    [Fact]
    public async Task Smaller_photos_and_videos_are_compared_for_copies_but_not_listed_and_program_files_are_not()
    {
        var one = _t.Home(@"Pictures\a.jpg", Over);
        var two = _t.Home(@"Downloads\a (1).jpg", Over);
        _t.Home(@"Documents\x.dll", Over);
        _t.Home(@"Downloads\y.dll", Over);
        var context = _t.Context with { LargeFileMinBytes = 100_000_000 };
        var small = new List<ScanItem>();

        var listed = await _scanner.ScanAsync(context with { SmallFile = small.Add }, default);

        Assert.Empty(listed);
        Assert.Equal(new[] { one, two }.Order(), small.Select(i => i.Paths[0]).Order());
        Assert.Single(await new DuplicateFinder().FindAsync(small, default));
        Assert.True(_scanner.StillOffers(two, context));
        Assert.False(_scanner.StillOffers(_t.At(@"Downloads\y.dll"), context));
    }
}
