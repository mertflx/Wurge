using System.Runtime.InteropServices;

namespace Wurge.Core.Util;

/// <summary>Every well-known folder the app reasons about. Tests build their own instance over a throw-away root.</summary>
public sealed record KnownPaths
{
    public required string Home { get; init; }
    public required string LocalAppData { get; init; }
    public required string RoamingAppData { get; init; }
    public required string ProgramData { get; init; }
    public required string Windows { get; init; }
    public required string ProgramFiles { get; init; }
    public required string ProgramFilesX86 { get; init; }
    public required string Desktop { get; init; }
    public required string Documents { get; init; }
    public required string Downloads { get; init; }
    public required string Pictures { get; init; }
    public required string Videos { get; init; }
    public required string Music { get; init; }
    public required string Temp { get; init; }
    public string LocalLow => Path.Combine(Home, "AppData", "LocalLow");

    public static KnownPaths Current { get; } = Load();

    static KnownPaths Load()
    {
        static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var home = F(Environment.SpecialFolder.UserProfile);
        var local = F(Environment.SpecialFolder.LocalApplicationData);
        return new KnownPaths
        {
            Home = home,
            LocalAppData = local,
            RoamingAppData = F(Environment.SpecialFolder.ApplicationData),
            ProgramData = F(Environment.SpecialFolder.CommonApplicationData),
            Windows = F(Environment.SpecialFolder.Windows),
            ProgramFiles = F(Environment.SpecialFolder.ProgramFiles),
            ProgramFilesX86 = F(Environment.SpecialFolder.ProgramFilesX86),
            Desktop = F(Environment.SpecialFolder.DesktopDirectory),
            Documents = F(Environment.SpecialFolder.MyDocuments),
            Downloads = DownloadsFolder() ?? Path.Combine(home, "Downloads"),
            Pictures = F(Environment.SpecialFolder.MyPictures),
            Videos = F(Environment.SpecialFolder.MyVideos),
            Music = F(Environment.SpecialFolder.MyMusic),
            Temp = Path.Combine(local, "Temp"),
        };
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);

    static string? DownloadsFolder()
    {
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }
}
