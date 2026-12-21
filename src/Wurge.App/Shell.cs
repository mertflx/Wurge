using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Wurge.App;

/// <summary>Small Windows jobs: Explorer, the bin, sign-in start, icons.</summary>
static partial class Shell
{
    static readonly string[] Links = ["https://github.com/jithin-sabu/purge-app", "https://opencode.ai", "ms-settings:storagesense"];

    public static void OpenLink(string url)
    {
        if (!Links.Contains(url)) throw new InvalidOperationException("Unknown link");
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public static void OpenBin() => Process.Start(new ProcessStartInfo(Explorer, "shell:RecycleBinFolder"))?.Dispose();

    /// <summary>Shows the item in its folder. It never opens the item itself.</summary>
    public static void Reveal(string path)
    {
        if (path.Contains('"') || !Path.IsPathFullyQualified(path)) return;
        while (!File.Exists(path) && !Directory.Exists(path)) { if (Path.GetDirectoryName(path) is not { } up) return; path = up; }
        Process.Start(new ProcessStartInfo(Explorer, $"/select,\"{path}\""))?.Dispose();
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static void LaunchAtSignIn(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue("Wurge", $"\"{Environment.ProcessPath}\" --tray"); else key.DeleteValue("Wurge", false);
    }

    public static bool SystemDark =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    // ---- Icons ----
    static readonly ConcurrentDictionary<string, byte[]?> icons = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> IconTypes = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".ico", ".dll", ".png", ".jpg", ".lnk" };

    public static byte[]? Icon(string path) => icons.GetOrAdd(path, static p =>
    {
        try
        {
            if (!Path.IsPathFullyQualified(p) || p.StartsWith(@"\\") || !IconTypes.Contains(Path.GetExtension(p)) || !File.Exists(p)) return null;
            if (Path.GetExtension(p).Equals(".png", StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(p);
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(p, 0, iid, out var factory);
            if (factory.GetImage(new Point2(96, 96), 0, out var bitmap) != 0) return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(source) } };
                using var memory = new MemoryStream();
                png.Save(memory);
                return memory.ToArray();
            }
            finally { DeleteObject(bitmap); Marshal.ReleaseComObject(factory); }
        }
        catch { return null; }
    });

    [StructLayout(LayoutKind.Sequential)] readonly struct Point2(int x, int y) { readonly int x = x, y = y; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(Point2 size, int flags, out nint bitmap); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, nint context, in Guid iid, out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
}
