using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Caches;

/// <summary>Rows for the Dev Tools tab: package caches ("tools") and rebuildable project folders ("projects").</summary>
public sealed class DevToolScanner(Func<string, string?>? environment = null) : IItemScanner
{
    readonly Func<string, string?> _env = environment ?? Environment.GetEnvironmentVariable;

    static IEnumerable<CacheRule> Rules => CacheCatalog.Rules.Where(r => r.Tab == CacheTab.DevTools);

    public Task<IReadOnlyList<ScanItem>> ScanAsync(ScanContext context, CancellationToken ct) => Task.Run(() =>
    {
        var roots = new CacheRoots(context.Paths, _env);
        List<Row> rows = [];
        foreach (var rule in Rules)
        {
            ct.ThrowIfCancellationRequested();
            var row = CacheEngine.RowFor(rule);
            row.Paths.AddRange(rule.Patterns.SelectMany(p => CacheEngine.Expand(rule, p, roots, context))
                .Distinct(StringComparer.OrdinalIgnoreCase));
            if (row.Paths.Count > 0) rows.Add(row);
        }
        var items = CacheEngine.Measure(rows, context, ct).ToList();
        new ProjectArtifacts(context).Find(found => items.AddRange(CacheEngine.Measure(found.ToList(), context, ct)), ct);
        return (IReadOnlyList<ScanItem>)items.OrderByDescending(i => i.SizeBytes).ToList();
    }, ct);

    public bool StillOffers(string path, ScanContext context)
    {
        if (PathRules.Normalize(path) is not { } target) return false;
        var roots = new CacheRoots(context.Paths, _env);
        return Rules.Any(r => CacheEngine.Offers(r, target, roots, context)) || new ProjectArtifacts(context).StillOffers(target);
    }
}
