using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.Core.Scanning.Apps;

/// <summary>Globally installed command-line tools, read from each manager's own folders.</summary>
public sealed partial class CommandLineToolScanner(string? searchPath = null)
{
    readonly string _searchPath = searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? "";

    public Task<IReadOnlyList<CommandLineTool>> ScanAsync(KnownPaths paths, CancellationToken ct) => Task.Run<IReadOnlyList<CommandLineTool>>(() =>
    {
        var found = new List<(string Manager, string Name, string? Version, string Path, long? Size)>();
        Npm(paths, found);
        Pnpm(paths, found);
        Uv(paths, found);
        Pipx(paths, found);
        Cargo(paths, found);
        DotNet(paths, found);
        Scoop(paths, found);

        var result = new List<CommandLineTool>();
        var managers = new Dictionary<string, string?>();
        foreach (var t in found)
        {
            ct.ThrowIfCancellationRequested();
            if (!IsValidName(t.Manager, t.Name)) continue;
            if (!managers.TryGetValue(t.Manager, out var exe)) managers[t.Manager] = exe = Find(t.Manager, paths);
            if (exe is null) continue;
            result.Add(new CommandLineTool
            {
                Id = $"{t.Manager}:{t.Name}", Name = t.Name, Version = t.Version, Manager = t.Manager, Path = t.Path,
                SizeBytes = t.Size ?? FolderSizer.Measure(t.Path, ct).Bytes,
                RemoveCommand = [exe, .. Verb(t.Manager), t.Name],
            });
        }
        return result.OrderBy(t => t.Manager, StringComparer.Ordinal).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }, ct);

    static string[] Verb(string manager) => manager switch
    {
        "npm" => ["uninstall", "-g"],
        "pnpm" => ["remove", "-g"],
        "uv" => ["tool", "uninstall"],
        "dotnet" => ["tool", "uninstall", "-g"],
        _ => ["uninstall"],
    };

    static string[] FileNames(string manager) => manager switch
    {
        "npm" => ["npm.cmd"],
        "scoop" => ["scoop.cmd"],
        "cargo" => ["cargo.exe"],
        "dotnet" => ["dotnet.exe"],
        _ => [manager + ".exe", manager + ".cmd"],
    };

    string? Find(string manager, KnownPaths paths)
    {
        var folders = _searchPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).AsEnumerable();
        if (manager == "scoop") folders = folders.Append(System.IO.Path.Combine(paths.Home, "scoop", "shims"));
        foreach (var folder in folders)
        {
            var clean = folder.Trim('"');
            if (!System.IO.Path.IsPathFullyQualified(clean)) continue;
            foreach (var name in FileNames(manager))
            {
                var file = System.IO.Path.Combine(clean, name);
                if (File.Exists(file)) return file;
            }
        }
        return null;
    }

    /// <summary>Only names a package registry would accept, so nothing can ride into a .cmd argument.</summary>
    public static bool IsValidName(string manager, string name) =>
        name.Length is > 0 and <= 214 && (manager is "npm" or "pnpm" ? NodeName() : PlainName()).IsMatch(name);

    [GeneratedRegex(@"^(@[a-zA-Z0-9~][a-zA-Z0-9._~-]*/)?[a-zA-Z0-9~][a-zA-Z0-9._~-]*\z")]
    private static partial Regex NodeName();

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9._+-]*\z")]
    private static partial Regex PlainName();

    public async Task<(bool Ok, string Output)> RemoveAsync(CommandLineTool tool, CancellationToken ct)
    {
        var verb = tool.RemoveCommand.Count > 0 ? Verb(tool.Manager) : [];
        var exe = tool.RemoveCommand.FirstOrDefault() ?? "";
        // The command must be exactly the one this scanner builds.
        if (!IsValidName(tool.Manager, tool.Name) || !Path.IsPathFullyQualified(exe)
            || !FileNames(tool.Manager).Contains(Path.GetFileName(exe), StringComparer.OrdinalIgnoreCase)
            || !tool.RemoveCommand.Skip(1).SequenceEqual([.. verb, tool.Name])
            || tool.Manager is not ("npm" or "pnpm" or "uv" or "pipx" or "cargo" or "dotnet" or "scoop")
            || (tool.Manager is "npm" && tool.Name is "npm" or "corepack") || (tool.Manager == "scoop" && tool.Name == "scoop"))
            return (false, "Refused: not a command Wurge builds.");
        if (!File.Exists(exe)) return (false, $"{exe} was not found.");

        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        foreach (var argument in tool.RemoveCommand.Skip(1)) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start)!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromMinutes(5));
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(limit.Token);
                var error = process.StandardError.ReadToEndAsync(limit.Token);
                await process.WaitForExitAsync(limit.Token);
                var text = new StringBuilder(await output).Append(await error).ToString().Trim();
                return (process.ExitCode == 0, text);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { }
                ct.ThrowIfCancellationRequested();
                return (false, "Timed out.");
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { return (false, e.Message); }
    }

    // ---- Readers ----

    static IEnumerable<string> Folders(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return [];
            return new DirectoryInfo(root)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
                .Where(d => !PathRules.IsLink(d.FullName, d.Attributes)).Select(d => d.FullName).ToList();
        }
        catch { return []; }
    }

    static JsonElement? Json(string file)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.Clone();
        }
        catch { return null; }
    }

    static string? Property(JsonElement? element, params string[] names)
    {
        foreach (var name in names)
            if (element is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var next)) element = next;
            else return null;
        return element is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;
    }

    static void Npm(KnownPaths p, List<(string, string, string?, string, long?)> found)
    {
        var modules = Path.Combine(p.RoamingAppData, "npm", "node_modules");
        foreach (var folder in Folders(modules))
        {
            var leaf = Path.GetFileName(folder);
            var packages = leaf.StartsWith('@') ? Folders(folder).Select(f => (Folder: f, Name: leaf + "/" + Path.GetFileName(f))) : [(folder, leaf)];
            foreach (var (path, name) in packages)
            {
                if (Path.GetFileName(path).StartsWith('.') || name is "npm" or "corepack") continue;
                if (Json(Path.Combine(path, "package.json")) is not { } json) continue;
                found.Add(("npm", name, Property(json, "version"), path, null));
            }
        }
    }

    static void Pnpm(KnownPaths p, List<(string, string, string?, string, long?)> found)
    {
        // pnpm keeps one folder per store layout version: global\5\package.json.
        foreach (var layout in Folders(Path.Combine(p.LocalAppData, "pnpm", "global")))
        {
            if (Json(Path.Combine(layout, "package.json")) is not { ValueKind: JsonValueKind.Object } json
                || !json.TryGetProperty("dependencies", out var deps) || deps.ValueKind != JsonValueKind.Object) continue;
            foreach (var dep in deps.EnumerateObject())
            {
                if (!IsValidName("pnpm", dep.Name) || dep.Name is "pnpm" or "npm" or "corepack") continue;
                // node_modules entries are links into the store; only the manifest is read through them.
                var path = Path.Combine(layout, "node_modules", dep.Name.Replace('/', '\\'));
                var version = Property(Json(Path.Combine(path, "package.json")), "version");
                found.Add(("pnpm", dep.Name, version, path, null));
            }
        }
    }

    static void Uv(KnownPaths p, List<(string, string, string?, string, long?)> found)
    {
        foreach (var folder in Folders(Path.Combine(p.RoamingAppData, "uv", "tools")))
        {
            if (!File.Exists(Path.Combine(folder, "uv-receipt.toml"))) continue;
            var name = Path.GetFileName(folder);
            var prefix = name.Replace('-', '_') + "-";
            var info = Folders(Path.Combine(folder, "Lib", "site-packages")).Select(Path.GetFileName)
                .FirstOrDefault(d => d!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && d.EndsWith(".dist-info", StringComparison.Ordinal));
            found.Add(("uv", name, info?[prefix.Length..^".dist-info".Length], folder, null));
        }
    }

    static void Pipx(KnownPaths p, List<(string, string, string?, string, long?)> found)
    {
        foreach (var root in new[] { Path.Combine(p.Home, "pipx", "venvs"), Path.Combine(p.LocalAppData, "pipx", "pipx", "venvs") })
            foreach (var folder in Folders(root))
            {
                if (Json(Path.Combine(folder, "pipx_metadata.json")) is not { } json) continue;
                found.Add(("pipx", Path.GetFileName(folder), Property(json, "main_package", "package_version"), folder, null));
            }
    }

    static void Cargo(KnownPaths p, List<(string, string, string?, string, long?)> found)
    {
        var home = Path.Combine(p.Home, ".cargo");
        string[] lines;
        try { lines = File.ReadAllLines(Path.Combine(home, ".crates.toml")); }
        catch { return; }
        foreach (var line in lines)
        {
            var m = Crate().Match(line);
            if (!m.Success) continue;
            var bins = Binary().Matches(m.Groups["bins"].Value).Select(b => Path.Combine(home, "bin", Path.GetFileName(b.Groups[1].Value))).ToList();
            var size = bins.Sum(b => FolderSizer.Measure(b).Bytes);
            found.Add(("cargo", m.Groups["name"].Value, m.Groups["version"].Value, bins.FirstOrDefault() ?? home, size));
        }
    }

    [GeneratedRegex(@"^""(?<name>[^ ""]+) (?<version>[^ ""]+) \([^""]*\)""\s*=\s*\[(?<bins>.*)\]")]
    private static partial Regex Crate();

    [GeneratedRegex(@"""([^""]+)""")]
    private static partial Regex Binary();

    static void DotNet(KnownPaths p, List<(string, string, string?, string, long?)> found)
    {
        foreach (var folder in Folders(Path.Combine(p.Home, ".dotnet", "tools", ".store")))
        {
            var name = Path.GetFileName(folder);
            if (name.StartsWith('.')) continue;
            var version = Folders(folder).Select(Path.GetFileName).FirstOrDefault();
            if (version is null) continue;
            found.Add(("dotnet", name, version, folder, null));
        }
    }

    static void Scoop(KnownPaths p, List<(string, string, string?, string, long?)> found)
    {
        foreach (var folder in Folders(Path.Combine(p.Home, "scoop", "apps")))
        {
            var name = Path.GetFileName(folder);
            if (name.Equals("scoop", StringComparison.OrdinalIgnoreCase)) continue;
            // "current" is a junction and is skipped; the newest real version folder stands for it.
            var newest = Folders(folder).Where(f => File.Exists(Path.Combine(f, "manifest.json")) || File.Exists(Path.Combine(f, "install.json")))
                .OrderByDescending(Directory.GetLastWriteTimeUtc).FirstOrDefault();
            if (newest is null) continue;
            var version = Property(Json(Path.Combine(newest, "manifest.json")), "version") ?? Path.GetFileName(newest);
            found.Add(("scoop", name, version, folder, null));
        }
    }
}
