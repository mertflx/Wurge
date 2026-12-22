using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Cleaning;

/// <summary>
/// Deletes for good, only when the user asked for it. A link is removed as a link: what it points to is never touched.
/// Whatever is locked or refused stays, and the reason is returned.
/// </summary>
static class Eraser
{
    static readonly LText InUse = new("An app is still using this. Close it and clean again.", "Bir uygulama bunu hâlâ kullanıyor. Kapatıp yeniden temizleyin.");
    static readonly LText Denied = new("Windows didn't allow it. It may need administrator rights.", "Windows izin vermedi. Yönetici yetkisi gerekebilir.");

    public static LText? Erase(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            var folder = (attributes & FileAttributes.Directory) != 0;
            LText? reason = null;
            if (folder && !PathRules.IsLink(path, attributes))
                foreach (var child in Directory.GetFileSystemEntries(path))
                {
                    var failed = Erase(child);
                    reason ??= failed;
                }
            if (reason is not null) return reason;
            // Package folders and Git objects are often read-only.
            if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            if (folder) Directory.Delete(path, false); else File.Delete(path);
            return null;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (UnauthorizedAccessException) { return Denied; }
        catch (IOException) { return InUse; }
    }
}
