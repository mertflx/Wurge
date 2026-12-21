using System.Diagnostics;
using Wurge.Core.Cleaning;
using Wurge.Core.Models;
using Wurge.Core.Util;
using Wurge.Tests.Files;

namespace Wurge.Tests.Core;

/// <summary>Moves into a folder inside the test tree. It has no room for, and never touches, anything outside the tree.</summary>
sealed class FakeBin(TestTree tree) : IRecycleBin
{
    public static readonly LText Stuck = new("stuck", "takıldı");
    public long Room { get; set; } = long.MaxValue;
    public Func<string, bool> Refuses { get; set; } = _ => false;
    public List<string> Moved { get; } = [];
    public List<string> Asked { get; } = [];

    bool Mine(string path) => PathRules.IsInside(path, tree.Root);

    public IReadOnlyDictionary<string, LText> Move(IReadOnlyList<string> paths)
    {
        var failed = new Dictionary<string, LText>();
        var bin = Path.Combine(tree.Root, "bin");
        Directory.CreateDirectory(bin);
        foreach (var path in paths)
        {
            Asked.Add(path);
            if (!Mine(path) || Refuses(path)) { failed[path] = Stuck; continue; }
            var target = Path.Combine(bin, Guid.NewGuid().ToString("N"));
            try
            {
                if (Directory.Exists(path)) Directory.Move(path, target); else File.Move(path, target);
                Moved.Add(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed[path] = Stuck; }
        }
        return failed;
    }

    public long? RoomFor(string path) => Mine(path) ? Room : null;
    public long TotalBytes() => 0;
}

static class Make
{
    public static void Junction(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "/c", "mklink", "/J", link, target }) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "junction was not created");
    }

    /// <summary>A file with a length but no written content, for size thresholds.</summary>
    public static string Big(string path, long bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var f = new FileStream(path, FileMode.CreateNew);
        f.SetLength(bytes);
        return path;
    }

    public static ScanItem Item(string path, DeletionGate gate = DeletionGate.Cache, bool contentsOnly = false, string id = "row") => new()
    {
        Id = id, Title = new(id, id), Gate = gate, Paths = [path], ContentsOnly = contentsOnly, Safety = SafetyLevel.Safe,
    };
}
