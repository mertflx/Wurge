using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Caches;

/// <summary>Rows for the App Caches tab.</summary>
public sealed class AppCacheScanner : IItemScanner
{
    static IEnumerable<CacheRule> Rules => CacheCatalog.Rules.Where(r => r.Tab == CacheTab.AppCaches);

    public Task<IReadOnlyList<ScanItem>> ScanAsync(ScanContext context, CancellationToken ct) => Task.Run(() =>
    {
        var roots = new CacheRoots(context.Paths, Environment.GetEnvironmentVariable);
        List<Row> rows = [];
        foreach (var rule in Rules)
        {
            ct.ThrowIfCancellationRequested();
            var row = CacheEngine.RowFor(rule);
            row.Paths.AddRange(rule.Patterns.SelectMany(p => CacheEngine.Expand(rule, p, roots, context))
                .Distinct(StringComparer.OrdinalIgnoreCase));
            if (row.Paths.Count > 0) rows.Add(row);
        }
        rows.AddRange(ElectronApps.Find(context));
        return CacheEngine.Measure(rows, context, ct);
    }, ct);

    public bool StillOffers(string path, ScanContext context)
    {
        if (PathRules.Normalize(path) is not { } target) return false;
        var roots = new CacheRoots(context.Paths, Environment.GetEnvironmentVariable);
        return Rules.Any(r => CacheEngine.Offers(r, target, roots, context)) || ElectronApps.StillOffers(target, context);
    }
}
