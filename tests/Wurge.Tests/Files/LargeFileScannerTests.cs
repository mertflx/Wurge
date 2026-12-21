using Wurge.Core.Models;
using Wurge.Core.Scanning.Files;

namespace Wurge.Tests.Files;

public sealed class LargeFileScannerTests : IDisposable
{
    readonly TestTree _t = new();
    readonly LargeFileScanner _scanner = new(_ => null);

    public void Dispose() => _t.Dispose();

    Task<IReadOnlyList<ScanItem>> Scan() => _scanner.ScanAsync(_t.Context, default);

    [Fact]
    public async Task Lists_big_files_with_kinds_and_sizes()
    {
        var video = _t.Home(@"Videos\clip.mp4", 5000);
        var zip = _t.Home(@"Downloads\a.zip", 3000);
        var disk = _t.Home(@"Stuff\machine.vmdk", 4000);
        var odd = _t.Home(@"Documents\data.xyz", 2000);
        _t.Home(@"Documents\small.pdf", 500);

        var items = await Scan();

        Assert.Equal([video, disk, zip, odd], items.Select(i => i.Paths.Single()));
        Assert.Equal(["video", "vm", "archive", "other"], items.Select(i => i.Kind));
        Assert.Equal(["film", "disk", "archive", "doc"], items.Select(i => i.Glyph));
        Assert.Equal([5000L, 4000, 3000, 2000], items.Select(i => i.SizeBytes));
        Assert.All(items, i =>
        {
            Assert.Equal(DeletionGate.UserFile, i.Gate);
            Assert.Equal(SafetyLevel.Medium, i.Safety);
            Assert.Null(i.Caption);
            Assert.Equal("path:" + i.Paths[0].ToLowerInvariant(), i.Id);
            Assert.True(_scanner.StillOffers(i.Paths[0], _t.Context));
        });
    }

    [Fact]
    public async Task Skips_project_app_managed_and_program_places()
    {
        string[] skipped =
        [
            _t.Home(@"Documents\web\node_modules\x.bin"), _t.Home(@"Documents\repo\.git\pack.bin"),
            _t.Home(@"AppData\Local\app\cache.bin"), _t.Home(@".hidden\x.bin"),
            _t.Home(@"Documents\lib\steamapps\common\g\data.bin"), _t.Home(@"Documents\Game\Game.uproject"),
            _t.Home(@"Documents\Game\Content\big.uasset"), _t.Home(@"Pictures\Cat.lrdata\x.bin"),
            _t.Home(@"Documents\mail.pst"), _t.Home(@"Documents\vm\disk.vmdk"), _t.Home(@"Tool\payload.bin"),
        ];
        _t.Home(@"Documents\vm\disk.vmdk.lck\m.lck", 10);
        _t.Home(@"Tool\tool.exe", 10);
        for (var i = 0; i < 10; i++) _t.Home($@"Tool\lib{i}.dll", 10);
        var hidden = _t.Home(@"Documents\secret.bin");
        File.SetAttributes(hidden, FileAttributes.Hidden | FileAttributes.System);

        Assert.Empty(await Scan());
        Assert.All(skipped.Append(hidden), p => Assert.False(_scanner.StillOffers(p, _t.Context), p));
    }

    [Fact]
    public async Task Excluded_folders_are_left_out()
    {
        var path = _t.Home(@"Downloads\keep\a.zip");
        var context = _t.Context with { Excluded = [_t.At(@"Downloads\keep")] };

        Assert.Empty(await _scanner.ScanAsync(context, default));
        Assert.False(_scanner.StillOffers(path, context));
    }

    [Fact]
    public async Task Extra_folders_are_walked_and_reported_once()
    {
        var outside = _t.Drive(@"Extra\movie.mkv");
        var inside = _t.Home(@"Downloads\sub\b.zip");
        var reported = new List<ScanItem>();
        var context = _t.Context with
        {
            ExtraFolders = [Path.Combine(_t.Root, "Extra"), _t.At(@"Downloads\sub")],
            OnFound = reported.Add,
        };

        var items = await _scanner.ScanAsync(context, default);

        Assert.Equal(2, items.Count);
        Assert.Equal(2, reported.Count);
        Assert.True(_scanner.StillOffers(outside, context));
        Assert.True(_scanner.StillOffers(inside, context));
        Assert.False(_scanner.StillOffers(outside, _t.Context));
    }

    [Fact]
    public async Task StillOffers_is_false_for_folders_others_and_shrunk_files()
    {
        var path = _t.Home(@"Downloads\a.zip");
        var other = _t.Home(@"Downloads\small.zip", 10);
        await Scan();

        Assert.True(_scanner.StillOffers(path, _t.Context));
        Assert.False(_scanner.StillOffers(_t.At("Downloads"), _t.Context));
        Assert.False(_scanner.StillOffers(_t.Paths.Home, _t.Context));
        Assert.False(_scanner.StillOffers(other, _t.Context));
        Assert.False(_scanner.StillOffers(_t.At(@"Downloads\gone.zip"), _t.Context));
        File.WriteAllBytes(path, new byte[10]);
        Assert.False(_scanner.StillOffers(path, _t.Context));
    }

    [Fact]
    public async Task Cancellation_is_respected()
    {
        _t.Home(@"Downloads\a.zip");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _scanner.ScanAsync(_t.Context, new CancellationToken(true)));
    }

    // AI models.

    string Blob(char c, int size = 2000) => _t.Home($@".ollama\models\blobs\sha256-{new string(c, 64)}", size);

    string Manifest(string model, string tag, params char[] blobs)
    {
        var path = _t.At($@".ollama\models\manifests\registry.ollama.ai\library\{model}\{tag}");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var layers = string.Join(",", blobs.Select(b => $$"""{"digest":"sha256:{{new string(b, 64)}}"}"""));
        File.WriteAllText(path, $$"""{"layers":[{{layers}}]}""");
        return path;
    }

    [Fact]
    public async Task Ollama_models_do_not_take_shared_blobs()
    {
        var shared = Blob('a');
        var own1 = Blob('b', 3000);
        var own2 = Blob('c');
        var m1 = Manifest("llama", "8b", 'a', 'b');
        var m2 = Manifest("llama", "70b", 'a', 'c');

        var items = await Scan();

        var one = items.Single(i => i.Id == "ollama:llama:8b");
        Assert.Equal([m1, own1], one.Paths);
        Assert.Equal(3000 + new FileInfo(m1).Length, one.SizeBytes);
        Assert.Equal("Ollama", one.Caption!.En);
        Assert.Equal((DeletionGate.AiModel, "aimodel", "chip"), (one.Gate, one.Kind, one.Glyph));
        Assert.All(items.SelectMany(i => i.Paths), p => Assert.True(_scanner.StillOffers(p, _t.Context), p));
        Assert.False(_scanner.StillOffers(shared, _t.Context));
        Assert.False(_scanner.StillOffers(_t.At(@".ollama\models"), _t.Context));

        // Once the other model is gone the shared blob belongs to this one.
        File.Delete(m2);
        File.Delete(own2);
        Assert.True(_scanner.StillOffers(shared, _t.Context));
    }

    [Fact]
    public async Task Unreadable_manifest_hides_all_Ollama_blobs()
    {
        var blob = Blob('a');
        Manifest("llama", "8b", 'a');
        _t.Home(@".ollama\models\manifests\registry.ollama.ai\library\broken\latest", 50);

        Assert.Empty(await Scan());
        Assert.False(_scanner.StillOffers(blob, _t.Context));
    }

    [Fact]
    public async Task Model_folders_and_files_are_listed_whole()
    {
        var lm = Path.GetDirectoryName(_t.Home(@".lmstudio\models\org\repo\m.gguf", 4000))!;
        _t.Home(@".lmstudio\models\org\repo\config.json", 100);
        var hub = Path.GetDirectoryName(Path.GetDirectoryName(_t.Home(@".cache\huggingface\hub\models--org--name\blobs\abc", 3000)))!;
        var whisper = _t.Home(@".cache\whisper\base.pt", 2000);

        var items = await Scan();

        Assert.Equal([lm, hub, whisper], items.Select(i => i.Paths.Single()));
        Assert.Equal(["org/repo", "org/name", "base.pt"], items.Select(i => i.Title.En));
        Assert.Equal(4100, items[0].SizeBytes);
        Assert.All(items, i => Assert.True(_scanner.StillOffers(i.Paths[0], _t.Context), i.Paths[0]));
        Assert.False(_scanner.StillOffers(Path.GetDirectoryName(lm)!, _t.Context));
        Assert.False(_scanner.StillOffers(Path.Combine(lm, "config.json"), _t.Context));
        Assert.False(_scanner.StillOffers(_t.At(@".cache\huggingface\hub"), _t.Context));
    }

    [Fact]
    public async Task Shared_hub_blobs_go_only_with_their_single_user()
    {
        var shared = _t.Home(@".cache\huggingface\hub\blobs\ab\abcd", 5000);
        _t.Home(@".cache\huggingface\hub\models--o--one\refs\main", 10);
        var link = _t.At(@".cache\huggingface\hub\models--o--one\blobs\x");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        try { File.CreateSymbolicLink(link, @"..\..\blobs\ab\abcd"); }
        catch (IOException) { return; } // Symbolic links need Developer Mode.

        var item = Assert.Single(await Scan());
        Assert.Contains(shared, item.Paths);
        Assert.Equal(5010, item.SizeBytes);
        Assert.True(_scanner.StillOffers(shared, _t.Context));

        var second = _t.At(@".cache\huggingface\hub\models--o--two\blobs\y");
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);
        File.CreateSymbolicLink(second, @"..\..\blobs\ab\abcd");
        Assert.False(_scanner.StillOffers(shared, _t.Context));
    }

    [Fact]
    public async Task Model_root_can_come_from_the_environment()
    {
        var root = Path.Combine(_t.Root, "models-elsewhere");
        _t.Drive($@"models-elsewhere\blobs\sha256-{new string('d', 64)}");
        var manifest = Path.Combine(root, @"manifests\registry.ollama.ai\user\m\latest");
        Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        File.WriteAllText(manifest, $$"""{"layers":[{"digest":"sha256:{{new string('d', 64)}}"}]}""");
        var scanner = new LargeFileScanner(name => name == "OLLAMA_MODELS" ? root : null);

        var item = Assert.Single(await scanner.ScanAsync(_t.Context, default));
        Assert.Equal("ollama:user/m:latest", item.Id);
    }
}
