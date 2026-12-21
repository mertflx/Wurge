using System.Text.RegularExpressions;

namespace Wurge.Core.Scanning.Files;

/// <summary>
/// Suggests which copy of identical files to keep. Only a suggestion, decided from the path alone:
/// where it lives, then whether the name looks like a copy, then how deep it is.
/// </summary>
public static partial class DuplicateKeeper
{
    [GeneratedRegex(@"^.+( \(\d+\)| - (Copy|Kopya|Copie|Kopie)( \(\d+\))?| (copy|kopya)( \d+)?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CopyName();

    public static string? SuggestedKeeperPath(IEnumerable<string> paths) =>
        paths.OrderBy(LocationRank)
             .ThenBy(p => CopyName().IsMatch(Path.GetFileNameWithoutExtension(p).Normalize()) ? 1 : 0)
             .ThenBy(p => p.Count(c => c == '\\'))
             .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
             .FirstOrDefault();

    /// <summary>0 for a real home, 1 for a landing place (Downloads, Desktop), 2 for a throw-away one.</summary>
    static int LocationRank(string path)
    {
        var folders = path.Split('\\')[..^1];
        bool Has(params string[] names) => folders.Any(f => names.Contains(f, StringComparer.OrdinalIgnoreCase));
        if (Has("Temp", "tmp", "Cache", "Caches", ".cache")) return 2;
        return Has("Downloads", "Desktop") ? 1 : 0;
    }
}
