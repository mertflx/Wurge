using System.Security.Principal;
using System.Text;
using Wurge.Core.Cleaning;

namespace Wurge.Tests.Core;

/// <summary>Uses the REAL Recycle Bin, with one tiny file and one tiny folder made here. They stay in the bin.</summary>
public sealed class RecycleBinTests
{
    [Fact]
    public void A_file_and_a_folder_leave_the_disk_and_appear_in_the_bin()
    {
        var id = Guid.NewGuid().ToString("N");
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wurge-bin-" + id)).FullName;
        var file = Path.Combine(root, $"wurge-test-file-{id}.txt");
        var folder = Path.Combine(root, $"wurge-test-folder-{id}");
        File.WriteAllText(file, "wurge");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "wurge");

        var bin = new RecycleBin();
        Assert.NotNull(bin.RoomFor(file));
        var failed = bin.Move([file, folder]);

        Assert.Empty(failed);
        Assert.False(File.Exists(file));
        Assert.False(Directory.Exists(folder));
        var binned = Originals(Path.GetPathRoot(root)!);
        Assert.Contains(binned, p => p.EndsWith(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(binned, p => p.EndsWith(Path.GetFileName(folder), StringComparison.OrdinalIgnoreCase));
        Directory.Delete(root);
    }

    [Fact]
    public void A_path_that_does_not_exist_is_not_reported_as_stuck() =>
        Assert.Empty(new RecycleBin().Move([Path.Combine(Path.GetTempPath(), "wurge-none-" + Guid.NewGuid().ToString("N"))]));

    /// <summary>Original paths of what the current user's bin holds, read from its $I records.</summary>
    static List<string> Originals(string drive)
    {
        var folder = Path.Combine(drive, "$Recycle.Bin", WindowsIdentity.GetCurrent().User!.Value);
        var found = new List<string>();
        foreach (var record in Directory.EnumerateFiles(folder, "$I*", new EnumerationOptions { AttributesToSkip = 0 }))
        {
            try
            {
                var data = File.ReadAllBytes(record);
                // version, size, time, then (version 2) a length before the path.
                if (data.Length > 28) found.Add(Encoding.Unicode.GetString(data, 28, data.Length - 28).TrimEnd('\0'));
            }
            catch (IOException) { }
        }
        return found;
    }
}
