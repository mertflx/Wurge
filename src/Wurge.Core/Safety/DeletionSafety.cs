using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Safety;

public readonly record struct SafetyDecision(bool Allowed, LText? Reason)
{
    public static readonly SafetyDecision Yes = new(true, null);
    public static SafetyDecision No(string en, string tr) => new(false, new LText(en, tr));
}

/// <summary>
/// The last word before anything moves. Scanners decide what to offer; this decides, again and from disk,
/// what may actually go. Nothing in the app may delete a path without asking here first.
/// </summary>
public sealed class DeletionSafety(KnownPaths paths)
{
    /// <summary>Names that hold work, keys, or history. Refused as a target or on the way below an app-data folder.</summary>
    static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ssh", ".gnupg", ".aws", ".azure", ".kube", ".git", "Credentials", "Vault", "Protect", "Crypto",
        "SystemCertificates", "IdentityCRX", "IdentityCache", "Login Data", "Bookmarks", "History", "Cookies", "Local State",
        "Preferences", "User Data", "Sync Data", "IndexedDB", "Local Storage", "Session Storage", "Saved Games", "saves", "savegames",
        "OneDrive", "Outlook", "Signatures", "Wallets", "wallet.dat", "Start Menu", "Startup",
    };

    /// <summary>Folders the app may look inside but never remove, nor anything that contains them.</summary>
    public IEnumerable<string> NeverRemove()
    {
        yield return paths.Home;
        yield return Path.Combine(paths.Home, "AppData");
        yield return paths.LocalAppData;
        yield return paths.RoamingAppData;
        yield return paths.LocalLow;
        yield return Path.Combine(paths.LocalAppData, "Microsoft");
        yield return Path.Combine(paths.LocalAppData, "Microsoft", "Windows");
        yield return Path.Combine(paths.LocalAppData, "Packages");
        yield return Path.Combine(paths.LocalAppData, "Programs");
        yield return Path.Combine(paths.RoamingAppData, "Microsoft");
        yield return Path.Combine(paths.RoamingAppData, "Microsoft", "Windows");
        yield return paths.ProgramData;
        yield return Path.Combine(paths.ProgramData, "Microsoft");
        yield return Path.Combine(paths.ProgramData, "Package Cache");
        yield return paths.ProgramFiles;
        yield return paths.ProgramFilesX86;
        yield return paths.Windows;
        yield return paths.Temp;
        yield return paths.Desktop;
        yield return paths.Documents;
        yield return paths.Downloads;
        yield return paths.Pictures;
        yield return paths.Videos;
        yield return paths.Music;
    }

    /// <summary>System trees where nothing at all may be removed.</summary>
    IEnumerable<string> Untouchable()
    {
        yield return paths.Windows;
        yield return paths.ProgramFiles;
        yield return paths.ProgramFilesX86;
        yield return Path.Combine(paths.ProgramData, "Microsoft");
        yield return Path.Combine(paths.ProgramData, "Package Cache");
    }

    /// <summary>Folder names at the top of a disk that belong to Windows.</summary>
    public static readonly string[] SystemFolders =
        ["Windows", "Program Files", "Program Files (x86)", "ProgramData", "Recovery", "$Recycle.Bin", "System Volume Information"];

    /// <summary>A model can mislabel a whole profile as a cache, so look two levels down for names that give it away.</summary>
    static bool HoldsProtected(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder, "*", new EnumerationOptions
            { RecurseSubdirectories = true, MaxRecursionDepth = 1, AttributesToSkip = 0, IgnoreInaccessible = false })
                .Any(e => ProtectedNames.Contains(Path.GetFileName(e)));
        }
        catch { return true; }
    }

    /// <summary>
    /// Checks one target. <paramref name="offered"/> is the item's own scanner re-asked at delete time:
    /// true only when it would offer this exact path again now.
    /// </summary>
    public SafetyDecision Evaluate(string path, DeletionGate gate, bool contentsOnly, Func<string, bool> offered)
    {
        var target = PathRules.Normalize(path);
        if (target is null || target.Length <= 3)
            return SafetyDecision.No("This isn't a location Wurge may clean.", "Wurge'ün temizleyebileceği bir konum değil.");

        FileAttributes attributes;
        try { attributes = File.GetAttributes(target); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        { return SafetyDecision.No("It's already gone.", "Zaten silinmiş."); }
        catch { return SafetyDecision.No("Windows wouldn't let Wurge read it.", "Windows, Wurge'ün bunu okumasına izin vermedi."); }

        if (PathRules.HasLinkOnTheWay(target))
            return SafetyDecision.No("The path goes through a link to another folder.", "Yol, başka bir klasöre giden bir bağlantıdan geçiyor.");
        if ((attributes & FileAttributes.System) != 0 && gate != DeletionGate.Cache)
            return SafetyDecision.No("Windows marks this as a system file.", "Windows bunu sistem dosyası olarak işaretliyor.");

        foreach (var root in Untouchable())
            if (PathRules.IsSameOrInside(target, root))
                return SafetyDecision.No("This belongs to Windows or an installed program.", "Bu, Windows'a veya yüklü bir programa ait.");

        // Every disk can hold a Windows or programs of its own; files and projects are never taken from those.
        if (gate is DeletionGate.UserFile or DeletionGate.ProjectArtifact)
        {
            var root = Path.GetPathRoot(target)!;
            foreach (var name in SystemFolders)
                if (PathRules.IsSameOrInside(target, root + name))
                    return SafetyDecision.No("This belongs to Windows or an installed program.", "Bu, Windows'a veya yüklü bir programa ait.");
        }

        foreach (var keep in NeverRemove())
        {
            // Emptying Temp is fine; removing Temp, or a folder that holds a protected one, is not.
            if (PathRules.IsInside(keep, target) || (PathRules.Same(keep, target) && !(contentsOnly && PathRules.Same(target, paths.Temp))))
                return SafetyDecision.No("This folder holds more than junk.", "Bu klasörde gereksiz dosyalardan fazlası var.");
        }

        if (gate is DeletionGate.AiSuggestion or DeletionGate.AppLeftover or DeletionGate.Cache)
        {
            var name = Path.GetFileName(target);
            if (ProtectedNames.Contains(name))
                return SafetyDecision.No("It can hold passwords, history or settings.", "Parola, geçmiş veya ayar içerebilir.");
        }

        if (gate is DeletionGate.AiSuggestion && HoldsProtected(target))
            return SafetyDecision.No("It holds passwords, history or settings.", "İçinde parola, geçmiş veya ayar var.");

        if (gate is DeletionGate.UserFile && (attributes & FileAttributes.Directory) != 0)
            return SafetyDecision.No("Only single files can be removed here.", "Burada yalnızca tek tek dosyalar kaldırılabilir.");

        // An app must never remove itself.
        if (PathRules.IsSameOrInside(AppContext.BaseDirectory, target))
            return SafetyDecision.No("Wurge is running from here.", "Wurge buradan çalışıyor.");

        return offered(target)
            ? SafetyDecision.Yes
            : SafetyDecision.No("It changed since the scan. Scan again.", "Taramadan sonra değişti. Yeniden tarayın.");
    }
}
