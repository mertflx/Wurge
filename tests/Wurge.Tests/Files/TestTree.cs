using System.Runtime.InteropServices;
using Wurge.Core.Scanning;
using Wurge.Core.Util;

namespace Wurge.Tests.Files;

/// <summary>A throw-away drive under the temp folder with its own KnownPaths. Nothing real is read or touched.</summary>
public sealed class TestTree : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "wurge-files-" + Guid.NewGuid().ToString("N"));
    public KnownPaths Paths { get; }

    public TestTree()
    {
        var home = Path.Combine(Root, "Users", "me");
        Paths = new KnownPaths
        {
            Home = home,
            LocalAppData = Path.Combine(home, "AppData", "Local"),
            RoamingAppData = Path.Combine(home, "AppData", "Roaming"),
            ProgramData = Path.Combine(Root, "ProgramData"),
            Windows = Path.Combine(Root, "Windows"),
            ProgramFiles = Path.Combine(Root, "Program Files"),
            ProgramFilesX86 = Path.Combine(Root, "Program Files (x86)"),
            Desktop = Path.Combine(home, "Desktop"),
            Documents = Path.Combine(home, "Documents"),
            Downloads = Path.Combine(home, "Downloads"),
            Pictures = Path.Combine(home, "Pictures"),
            Videos = Path.Combine(home, "Videos"),
            Music = Path.Combine(home, "Music"),
            Temp = Path.Combine(home, "AppData", "Local", "Temp"),
        };
        Directory.CreateDirectory(home);
    }

    public ScanContext Context => new() { Paths = Paths, LargeFileMinBytes = 1000 };

    /// <summary>A file at a path relative to the profile folder; content depends on the seed.</summary>
    public string Home(string relative, int size = 2000, int seed = 0) => Write(Path.Combine(Paths.Home, relative), size, seed);
    public string Drive(string relative, int size = 2000, int seed = 0) => Write(Path.Combine(Root, relative), size, seed);
    public string At(string relative) => Path.Combine(Paths.Home, relative);

    static string Write(string path, int size, int seed)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static bool HardLink(string link, string existing) => CreateHardLink(link, existing, 0);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string fileName, string existingFileName, nint security);

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
