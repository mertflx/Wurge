using System.Collections.Concurrent;
using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Files;

/// <summary>The user's own big files, plus downloaded AI models listed as whole models.</summary>
public sealed class LargeFileScanner(Func<string, string?>? environment = null) : IItemScanner
{
    readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    public Task<IReadOnlyList<ScanItem>> ScanAsync(ScanContext context, CancellationToken ct) =>
        Task.Run(() => Scan(context, ct), ct);

    IReadOnlyList<ScanItem> Scan(ScanContext context, CancellationToken ct)
    {
        var found = new ConcurrentDictionary<string, ScanItem>(StringComparer.Ordinal);
        var report = new object();
        void Add(ScanItem item)
        {
            if (!found.TryAdd(item.Id, item)) return;
            lock (report) context.OnFound?.Invoke(item);
        }

        var models = new AiModelStores(context.Paths, _environment);
        foreach (var model in models.Find(context, ct))
            if (model.SizeBytes >= context.LargeFileMinBytes) Add(model);

        var roots = Roots(context);
        ParallelWalk.Run(roots.Select(r => (Folder: r, IsRoot: true)), (work, push) =>
        {
            context.Visiting?.Invoke(work.Folder);
            var entries = ParallelWalk.List(work.Folder);
            if (entries is null || (!work.IsRoot && SkipRules.SkipByContents(entries))) return;
            foreach (var e in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (context.Excluded.Count > 0 && context.IsExcluded(e.Path)) continue;
                if (e.IsDirectory)
                {
                    if (!SkipRules.SkipByName(e.Path, e.Name, e.Attributes, context.Paths)
                        && !SkipRules.IsUnityCache(e.Name, entries) && !models.Owns(e.Path))
                        push((e.Path, false));
                }
                else if (e.Length >= context.LargeFileMinBytes && !SkipRules.SkipFile(e.Name, e.Attributes)
                         && !e.IsLink && !models.Owns(e.Path) && !SkipRules.IsDiskInUse(e.Path))
                {
                    Add(Item(e, context.Paths));
                }
                else if (context.SmallFile is not null && e.Length >= ScanContext.DuplicateMinBytes && ComparedWhenSmall(e.Path)
                         && !SkipRules.SkipFile(e.Name, e.Attributes) && !e.IsLink && !models.Owns(e.Path))
                {
                    lock (report) context.SmallFile(Item(e, context.Paths));
                }
            }
        }, 6, ct);

        return found.Values.OrderByDescending(i => i.SizeBytes).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>Below the large-file size only a person's own kinds of file are compared, never program files.</summary>
    static bool ComparedWhenSmall(string path) => FileKinds.Of(path) is "video" or "image" or "audio" or "pdf" or "archive" or "installer" or "document";

    /// <summary>The folders walked, none inside another.</summary>
    internal static List<string> Roots(ScanContext context)
    {
        var p = context.Paths;
        var candidates = new List<string?> { p.Documents, p.Desktop, p.Downloads, p.Videos, p.Music, p.Pictures };

        foreach (var e in ParallelWalk.List(p.Home) ?? [])
            if (e.IsDirectory && !SkipRules.SkipByName(e.Path, e.Name, e.Attributes, p))
            {
                var entries = ParallelWalk.List(e.Path);
                if (entries is not null && !SkipRules.SkipByContents(entries)) candidates.Add(e.Path);
            }

        candidates.AddRange(context.ExtraFolders);

        var roots = new List<string>();
        foreach (var root in candidates.Select(PathRules.Normalize).OfType<string>().OrderBy(r => r.Length))
        {
            if (!Directory.Exists(root) || PathRules.HasLinkOnTheWay(root)) continue;
            // "D:\" is a root; its own components are never judged by name.
            if (root.Split('\\').Skip(1).Any(n => SkipRules.IsManagedName(n) && !n.Equals("AppData", StringComparison.OrdinalIgnoreCase))) continue;
            if (SkipRules.SystemTrees(p).Any(t => PathRules.IsSameOrInside(root, t))) continue;
            if (context.IsExcluded(root)) continue;
            // A folder the walk of an earlier root already reaches is not walked twice.
            if (roots.Any(r => PathRules.Same(r, root) || (PathRules.IsInside(root, r) && Reaches(r, root, p)))) continue;
            roots.Add(root);
        }
        return roots;
    }

    /// <summary>Whether walking <paramref name="root"/> would arrive in <paramref name="folder"/> and offer from it.</summary>
    static bool Reaches(string root, string folder, KnownPaths paths)
    {
        var parent = root;
        List<Node>? siblings = ParallelWalk.List(parent);
        foreach (var name in Path.GetRelativePath(root, folder).Split('\\'))
        {
            if (name == ".") break;
            var next = Path.Combine(parent, name);
            FileAttributes attributes;
            try { attributes = File.GetAttributes(next); } catch { return false; }
            if (siblings is null || SkipRules.SkipByName(next, name, attributes, paths) || SkipRules.IsUnityCache(name, siblings)) return false;
            siblings = ParallelWalk.List(next);
            if (siblings is null || SkipRules.SkipByContents(siblings)) return false;
            parent = next;
        }
        return true;
    }

    static ScanItem Item(Node file, KnownPaths paths)
    {
        var kind = FileKinds.Of(file.Path);
        var why = FileKinds.Explain(kind);
        var inOneDrive = Path.GetRelativePath(paths.Home, file.Path).StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase);
        if (inOneDrive)
            why = new(why.En + " It is in OneDrive, so removing it also removes it from your other devices.",
                      why.Tr + " OneDrive içinde olduğundan, kaldırırsanız diğer cihazlarınızdan da silinir.");
        return new ScanItem
        {
            Id = "path:" + file.Path.ToLowerInvariant(),
            Title = new(file.Name, file.Name),
            Explanation = why,
            Safety = SafetyLevel.Medium,
            Gate = DeletionGate.UserFile,
            Paths = [file.Path],
            SizeBytes = file.Length,
            Modified = LastUsed(file.Created, file.Accessed, file.Written),
            Kind = kind,
            Glyph = FileKinds.Glyph(kind),
        };
    }

    /// <summary>The later of the last write and a last access that looks real.</summary>
    internal static DateTime LastUsed(DateTime createdUtc, DateTime accessedUtc, DateTime writtenUtc)
    {
        var plausible = accessedUtc > createdUtc && accessedUtc <= DateTime.UtcNow.AddDays(1) && accessedUtc.Year >= 1990;
        return (plausible && accessedUtc > writtenUtc ? accessedUtc : writtenUtc).ToLocalTime();
    }

    public bool StillOffers(string path, ScanContext context)
    {
        try
        {
            var target = PathRules.Normalize(path);
            if (target is null || path.Split('\\').Any(part => part.EndsWith(' ') || part.EndsWith('.')) || context.IsExcluded(target)) return false;
            var attributes = File.GetAttributes(target);
            if (PathRules.IsLink(target, attributes) || PathRules.HasLinkOnTheWay(target)) return false;

            var models = new AiModelStores(context.Paths, _environment);
            if (models.Owns(target)) return models.StillOffers(target, context);

            if (SkipRules.SkipFile(Path.GetFileName(target), attributes)) return false;
            var length = new FileInfo(target).Length;
            if (length < context.LargeFileMinBytes && (length < ScanContext.DuplicateMinBytes || !ComparedWhenSmall(target))) return false;
            var folder = Path.GetDirectoryName(target);
            if (folder is null) return false;
            return Roots(context).Any(root => PathRules.IsSameOrInside(folder, root) && Reaches(root, folder, context.Paths))
                   && !SkipRules.IsDiskInUse(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
