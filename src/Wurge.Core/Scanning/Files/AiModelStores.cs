using System.Text.Json;
using System.Text.RegularExpressions;
using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Files;

/// <summary>
/// Downloaded AI models, reported as whole models rather than as files. Ollama and the Hugging Face hub keep
/// files that several models share, so a model only takes the ones nothing else refers to.
/// </summary>
internal sealed partial class AiModelStores
{
    enum Shape { Ollama, Hub, Folders, Files }
    sealed record Store(string Tool, string Root, Shape Shape, string Extensions = Weights);

    const string Weights = ".gguf .safetensors .bin .pt .pth .onnx .ckpt .ggml .h5 .pte";
    const int FolderDepth = 4;

    readonly List<Store> _stores = [];
    /// <summary>Folders the plain file walk stays out of.</summary>
    readonly List<string> _owned = [];

    public AiModelStores(KnownPaths paths, Func<string, string?> environment)
    {
        string Env(string name, string fallback) => PathRules.Normalize(environment(name)) ?? fallback;
        var home = paths.Home;
        var cache = Path.Combine(home, ".cache");

        Add("Ollama", Env("OLLAMA_MODELS", Path.Combine(home, ".ollama", "models")), Shape.Ollama);
        Add("Hugging Face", Env("HF_HUB_CACHE", Path.Combine(Env("HF_HOME", Path.Combine(cache, "huggingface")), "hub")), Shape.Hub);
        Add("LM Studio", Path.Combine(home, ".lmstudio", "models"), Shape.Folders);
        Add("LM Studio", Path.Combine(cache, "lm-studio", "models"), Shape.Folders);
        Add("Whisper", Path.Combine(cache, "whisper"), Shape.Files, ".pt");
        Add("GPT4All", Path.Combine(paths.LocalAppData, "nomic.ai", "GPT4All"), Shape.Files, ".gguf .bin");
        Add("Jan", Path.Combine(paths.RoamingAppData, "Jan", "data", "models"), Shape.Folders);
        Add("Jan", Path.Combine(paths.RoamingAppData, "Jan", "data", "llamacpp", "models"), Shape.Folders);
        Add("Jan", Path.Combine(home, "jan", "models"), Shape.Folders);
        Add("rembg", Path.Combine(home, ".u2net"), Shape.Files, ".onnx .pth");
        Add("rembg", Path.Combine(home, ".rembg"), Shape.Folders);
        Add("EasyOCR", Path.Combine(home, ".EasyOCR", "model"), Shape.Files, ".pth");
        Add("PyTorch Hub", Path.Combine(Env("TORCH_HOME", Path.Combine(cache, "torch")), "hub", "checkpoints"), Shape.Files);

        _owned.Add(Path.Combine(home, "jan"));
    }

    void Add(string tool, string root, Shape shape, string extensions = Weights)
    {
        if (PathRules.Normalize(root) is not { Length: > 3 } full) return;
        _stores.Add(new Store(tool, full, shape, extensions));
        _owned.Add(full);
    }

    public bool Owns(string path) => _owned.Any(r => PathRules.IsSameOrInside(path, r));

    static bool IsWeight(Store store, string name) =>
        store.Extensions.Split(' ').Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    static bool Usable(string root) => Directory.Exists(root) && !PathRules.HasLinkOnTheWay(root);

    public IEnumerable<ScanItem> Find(ScanContext context, CancellationToken ct)
    {
        foreach (var store in _stores)
        {
            ct.ThrowIfCancellationRequested();
            if (!Usable(store.Root)) continue;
            var items = store.Shape switch
            {
                Shape.Ollama => Ollama(store, ct),
                Shape.Hub => Hub(store, ct),
                Shape.Folders => Folders(store, store.Root, 0, ct).Concat(Loose(store)),
                _ => Loose(store),
            };
            foreach (var item in items)
                // A model goes whole or not at all: an exclusion anywhere in it, or inside it, hides it.
                if (item.SizeBytes > 0 && !item.Paths.Any(p => context.IsExcluded(p) || context.Excluded.Any(x => PathRules.IsInside(x, p))))
                    yield return item;
        }
    }

    static ScanItem Model(Store store, string id, string name, IReadOnlyList<string> paths, long bytes, DateTime? modified) => new()
    {
        Id = id,
        Title = new(name, name),
        Explanation = new(
            $"A local AI model used by {store.Tool}. Removing it frees the space; you would have to download it again to use it.",
            $"{store.Tool} tarafından kullanılan yerel bir yapay zekâ modeli. Kaldırırsanız yer açılır; yeniden kullanmak için tekrar indirmeniz gerekir."),
        Safety = SafetyLevel.Medium,
        Gate = DeletionGate.AiModel,
        Paths = paths,
        SizeBytes = bytes,
        Modified = modified,
        Kind = "aimodel",
        Glyph = "chip",
        Caption = new(store.Tool, store.Tool),
    };

    static string PathId(string path) => "path:" + path.ToLowerInvariant();

    // Loose weight files.

    static IEnumerable<ScanItem> Loose(Store store)
    {
        foreach (var e in ParallelWalk.List(store.Root) ?? [])
            if (!e.IsDirectory && IsWeight(store, e.Name) && !PathRules.IsCloudOnly(e.Attributes) && !e.IsLink)
                yield return Model(store, PathId(e.Path), e.Name, [e.Path], e.Length,
                    LargeFileScanner.LastUsed(e.Created, e.Accessed, e.Written));
    }

    // One folder per model: the first folder that holds weight files itself.

    static bool HoldsWeights(Store store, IReadOnlyList<Node> entries) =>
        entries.Any(e => !e.IsDirectory && IsWeight(store, e.Name));

    static IEnumerable<ScanItem> Folders(Store store, string folder, int depth, CancellationToken ct)
    {
        foreach (var e in ParallelWalk.List(folder) ?? [])
        {
            if (!e.IsDirectory || e.IsLink) continue;
            ct.ThrowIfCancellationRequested();
            var entries = ParallelWalk.List(e.Path);
            if (entries is null) continue;
            if (HoldsWeights(store, entries))
            {
                var size = FolderSizer.Measure(e.Path, ct);
                var name = Path.GetRelativePath(store.Root, e.Path).Replace('\\', '/');
                if (name.StartsWith("huggingface.co/", StringComparison.OrdinalIgnoreCase)) name = name["huggingface.co/".Length..];
                yield return Model(store, PathId(e.Path), name, [e.Path], size.Bytes, size.NewestWrite);
            }
            else if (depth + 1 < FolderDepth)
            {
                foreach (var item in Folders(store, e.Path, depth + 1, ct)) yield return item;
            }
        }
    }

    // Hugging Face hub: models--org--name folders, newer ones linking into a shared "blobs" folder.

    static IEnumerable<ScanItem> Hub(Store store, CancellationToken ct)
    {
        var users = SharedBlobUsers(store.Root);
        foreach (var e in ParallelWalk.List(store.Root) ?? [])
        {
            if (!e.IsDirectory || !e.Name.StartsWith("models--", StringComparison.OrdinalIgnoreCase) || e.IsLink) continue;
            var size = FolderSizer.Measure(e.Path, ct);
            var paths = new List<string> { e.Path };
            var bytes = size.Bytes;
            var newest = size.NewestWrite;
            foreach (var (blob, repos) in users ?? [])
            {
                if (repos.Count != 1 || !repos.Contains(e.Name) || !File.Exists(blob) || PathRules.HasLinkOnTheWay(blob)) continue;
                var info = new FileInfo(blob);
                paths.Add(info.FullName);
                bytes += info.Length;
                if (newest is null || info.LastWriteTime > newest) newest = info.LastWriteTime;
                if (File.Exists(blob + ".refs")) paths.Add(blob + ".refs");
            }
            yield return Model(store, PathId(e.Path), e.Name["models--".Length..].Replace("--", "/"), paths, bytes, newest);
        }
    }

    /// <summary>Shared blob path to the repo folders linking to it, or null when any repo can't be read.</summary>
    static Dictionary<string, HashSet<string>>? SharedBlobUsers(string root)
    {
        var users = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var shared = Path.Combine(root, "blobs");
        if (!Directory.Exists(shared)) return users;
        var top = ParallelWalk.List(root);
        if (top is null) return null;
        foreach (var repo in top)
        {
            if (!repo.IsDirectory || !repo.Name.Contains("--")) continue;
            var pending = new Stack<string>([repo.Path]);
            while (pending.TryPop(out var folder))
            {
                var entries = ParallelWalk.List(folder);
                if (entries is null) return null;
                foreach (var e in entries)
                {
                    if (e.IsDirectory) { if (!e.IsLink) pending.Push(e.Path); continue; }
                    if ((e.Attributes & FileAttributes.ReparsePoint) == 0) continue;
                    string? link;
                    try { link = new FileInfo(e.Path).LinkTarget; }
                    catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return null; }
                    if (link is null) continue;
                    var target = Path.GetFullPath(link, folder);
                    if (!PathRules.IsInside(target, shared)) continue;
                    if (!users.TryGetValue(target, out var set)) users[target] = set = new(StringComparer.OrdinalIgnoreCase);
                    set.Add(repo.Name);
                }
            }
        }
        return users;
    }

    // Ollama: manifests/<host>/<namespace>/<model>/<tag> list the blobs a model needs.

    [GeneratedRegex("^sha256[-:][0-9a-fA-F]{64}$")]
    private static partial Regex Digest();

    sealed record Manifest(string File, string Name, IReadOnlyList<string> Blobs);

    static Manifest? ReadManifest(string root, string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Length > 1_000_000 || PathRules.IsCloudOnly(info.Attributes)) return null;
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllBytes(file));
            var digests = new List<string?>();
            if (doc.RootElement.TryGetProperty("config", out var config) && config.TryGetProperty("digest", out var c))
                digests.Add(c.GetString());
            foreach (var layer in doc.RootElement.GetProperty("layers").EnumerateArray())
                digests.Add(layer.GetProperty("digest").GetString());
            if (digests.Count == 0 || digests.Any(d => d is null || !Digest().IsMatch(d))) return null;

            var parts = Path.GetRelativePath(Path.Combine(root, "manifests"), file).Split('\\');
            if (parts.Length < 3) return null;
            var model = parts[..^1];
            if (model[0].Equals("registry.ollama.ai", StringComparison.OrdinalIgnoreCase))
                model = model.Length > 2 && model[1].Equals("library", StringComparison.OrdinalIgnoreCase) ? model[2..] : model[1..];
            var blobs = digests.Select(d => Path.Combine(root, "blobs", d!.Replace(':', '-').ToLowerInvariant()))
                               .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return new Manifest(file, string.Join('/', model) + ":" + parts[^1], blobs);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every manifest, or null when one can't be read or understood: then we don't know which blobs are shared.
    /// </summary>
    static List<Manifest>? Manifests(string root, CancellationToken ct = default)
    {
        var result = new List<Manifest>();
        var pending = new Stack<string>([Path.Combine(root, "manifests")]);
        while (pending.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(folder)) continue;
            var entries = ParallelWalk.List(folder);
            if (entries is null) return null;
            foreach (var e in entries)
            {
                if (e.IsLink) return null;
                if (e.IsDirectory) { pending.Push(e.Path); continue; }
                if (e.Name.StartsWith('.') || e.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                if (ReadManifest(root, e.Path) is not { } manifest) return null;
                result.Add(manifest);
            }
        }
        return result;
    }

    static IEnumerable<ScanItem> Ollama(Store store, CancellationToken ct)
    {
        if (Manifests(store.Root, ct) is not { } manifests) yield break;
        var uses = manifests.SelectMany(m => m.Blobs).GroupBy(b => b, StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var manifest in manifests)
        {
            var own = new FileInfo(manifest.File);
            var paths = new List<string> { manifest.File };
            var bytes = own.Length;
            var newest = own.LastWriteTime;
            var present = 0;
            foreach (var blob in manifest.Blobs)
            {
                var info = new FileInfo(blob);
                if (!info.Exists || PathRules.HasLinkOnTheWay(blob)) continue;
                present++;
                if (info.LastWriteTime > newest) newest = info.LastWriteTime;
                if (uses[blob] != 1) continue;
                paths.Add(blob);
                bytes += info.Length;
            }
            // A manifest with none of its blobs is not an installed model.
            if (present > 0) yield return Model(store, "ollama:" + manifest.Name, manifest.Name, paths, bytes, newest);
        }
    }

    // The delete-time re-check.

    public bool StillOffers(string target, ScanContext context)
    {
        if (context.Excluded.Any(x => PathRules.IsInside(x, target))) return false;
        var directory = Directory.Exists(target);
        foreach (var store in _stores)
        {
            if (!PathRules.IsInside(target, store.Root) || !Usable(store.Root)) continue;
            var parts = Path.GetRelativePath(store.Root, target).Split('\\');
            var name = parts[^1];
            switch (store.Shape)
            {
                case Shape.Ollama:
                    if (directory) break;
                    if (parts[0].Equals("manifests", StringComparison.OrdinalIgnoreCase))
                    {
                        if (ReadManifest(store.Root, target) is not null) return true;
                    }
                    else if (parts.Length == 2 && parts[0].Equals("blobs", StringComparison.OrdinalIgnoreCase) && Digest().IsMatch(name))
                    {
                        if (Manifests(store.Root) is { } manifests
                            && manifests.Count(m => m.Blobs.Contains(target, StringComparer.OrdinalIgnoreCase)) <= 1) return true;
                    }
                    break;

                case Shape.Hub:
                    if (parts.Length == 1 && directory && name.StartsWith("models--", StringComparison.OrdinalIgnoreCase)) return true;
                    if (!directory && parts.Length >= 2 && parts[0].Equals("blobs", StringComparison.OrdinalIgnoreCase)
                        && !name.StartsWith('.'))
                    {
                        var blob = name.EndsWith(".refs", StringComparison.OrdinalIgnoreCase) ? target[..^5] : target;
                        if (SharedBlobUsers(store.Root) is { } users && (!users.TryGetValue(blob, out var repos) || repos.Count <= 1)) return true;
                    }
                    break;

                case Shape.Files:
                    if (!directory && parts.Length == 1 && IsWeight(store, name)) return true;
                    break;

                case Shape.Folders:
                    if (!directory) { if (parts.Length == 1 && IsWeight(store, name)) return true; break; }
                    if (parts.Length > FolderDepth) break;
                    var current = store.Root;
                    for (var i = 0; i < parts.Length; i++)
                    {
                        current = Path.Combine(current, parts[i]);
                        var entries = ParallelWalk.List(current);
                        if (entries is null) break;
                        // The model is the first folder down that holds weights, and no folder above it.
                        if (HoldsWeights(store, entries)) { if (i == parts.Length - 1) return true; break; }
                    }
                    break;
            }
        }
        return false;
    }
}
