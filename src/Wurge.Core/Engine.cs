using System.Diagnostics;
using System.Text.Json;
using Wurge.Core.Ai;
using Wurge.Core.Cleaning;
using Wurge.Core.Models;
using Wurge.Core.Safety;
using Wurge.Core.Scanning;
using Wurge.Core.Scanning.Apps;
using Wurge.Core.Scanning.Caches;
using Wurge.Core.Scanning.Files;
using Wurge.Core.Util;

namespace Wurge.Core;

public sealed record StepUpdate(ScanStep Step, string Phase)
{
    /// <summary>waiting, scanning, ready, idle.</summary>
    public string Phase { get; init; } = Phase;
    public IReadOnlyList<ScanItem>? Items { get; init; }
    public IReadOnlyList<InstalledApp>? Apps { get; init; }
    public IReadOnlyList<CommandLineTool>? Tools { get; init; }
    public IReadOnlyList<MapTile>? Tiles { get; init; }
    public IReadOnlyList<DuplicateGroup>? Duplicates { get; init; }
    /// <summary>Copies too small for the Large Files list, named by Duplicates.</summary>
    public IReadOnlyList<ScanItem>? Extras { get; init; }
    public LText? Error { get; init; }
    public int? Asked { get; init; }
    public DateTime? At { get; init; }
}

/// <summary>What a running scan is doing: which step of which plan, and where on the disk.</summary>
public sealed record ScanStatus(bool Running, ScanStep Step, IReadOnlyList<ScanStep> Plan, string? Path, int Folders, int Seconds, bool Comparing);

public sealed record AppPlan(InstalledApp App, bool Running, IReadOnlyList<ScanItem> Leftovers);

/// <summary>Everything the window, the tray and the command line do goes through here. No UI types.</summary>
public sealed class Engine
{
    readonly string dataFolder;
    readonly KnownPaths paths;
    readonly DeletionSafety safety;
    readonly IRecycleBin bin;
    readonly Cleaner cleaner;
    readonly JsonFile<Settings> settings;
    readonly JsonFile<History> history;
    readonly AppCacheScanner caches = new();
    readonly DevToolScanner devTools = new();
    readonly LargeFileScanner largeFiles = new();
    readonly LeftoverScanner leftovers = new();
    readonly InstalledAppScanner appScanner = new();
    readonly CommandLineToolScanner toolScanner = new();
    readonly AiScanner ai;

    readonly Lock gate = new();
    readonly SemaphoreSlim scanning = new(1, 1), cleaning = new(1, 1);
    readonly Dictionary<ScanStep, StepUpdate> state = [];
    readonly Dictionary<string, ScanItem> planned = new(StringComparer.Ordinal);
    CancellationTokenSource stop = new();
    /// <summary>Which scan asked for each step last.</summary>
    readonly Dictionary<ScanStep, int> queuedBy = [];
    int scans;
    readonly Stopwatch scanClock = new();
    ScanStep running;
    IReadOnlyList<ScanStep> plan = [];
    int folders;
    long told;
    volatile bool comparing;

    public OpenCodeClient OpenCode { get; }
    public event Action<string, object?>? Event;

    public static string DefaultDataFolder => Path.Combine(KnownPaths.Current.LocalAppData, "Wurge");

    public Engine(string? dataFolder = null, KnownPaths? paths = null, IRecycleBin? bin = null, OpenCodeClient? openCode = null)
    {
        this.dataFolder = dataFolder ?? DefaultDataFolder;
        this.paths = paths ?? KnownPaths.Current;
        this.bin = bin ?? new RecycleBin();
        safety = new(this.paths);
        cleaner = new(safety, this.bin);
        settings = new(Path.Combine(this.dataFolder, "settings.json"), () => new());
        history = new(Path.Combine(this.dataFolder, "history.json"), () => new());
        OpenCode = openCode ?? OpenCodeClient.Detect(Path.Combine(this.dataFolder, "ai"));
        ai = new(OpenCode, safety);
    }

    public Settings Settings => settings.Value;
    public History History => history.Value;
    public string Lang => Settings.EffectiveLanguage;
    public bool IsCleaning => cleaning.CurrentCount == 0;

    string SystemRoot => Path.GetPathRoot(paths.Windows)!;

    /// <summary>The disk the user picked, or the one Windows is on when none is picked or it is gone.</summary>
    public string SelectedRoot => Settings.Drive is { Length: > 0 } d && Drives.Local().Any(x => x.Root.Equals(d, StringComparison.OrdinalIgnoreCase)) ? d : SystemRoot;

    public DiskInfo Disk()
    {
        var root = SelectedRoot;
        try { var d = new DriveInfo(root); return new(root, d.TotalSize, d.TotalFreeSpace); } catch { return new(root, 0, 0); }
    }

    public long BinBytes() => bin.TotalBytes();

    /// <summary>Applies only the fields present in the patch.</summary>
    public Settings Patch(JsonElement patch) => settings.Update(s =>
    {
        var node = JsonSerializer.SerializeToNode(s, Json.Options)!.AsObject();
        foreach (var p in patch.EnumerateObject()) node[p.Name] = System.Text.Json.Nodes.JsonNode.Parse(p.Value.GetRawText());
        var changed = node.Deserialize<Settings>(Json.Options)!;
        // The first scheduled clean comes one full period after switching it on.
        // The remembered figures belong to the disk they were measured on.
        if (changed.Drive != s.Drive) changed = changed with { LastScan = [] };
        return changed.AutoClean && !s.AutoClean ? changed with { LastAutoClean = DateTime.Now } : changed;
    });

    public ScanContext Context(Action<ScanItem>? found = null)
    {
        var s = Settings;
        var root = SelectedRoot;
        // Another disk has no home folders, so the whole of it is searched for large files and old projects.
        IReadOnlyList<string> extra = root.Equals(SystemRoot, StringComparison.OrdinalIgnoreCase) ? s.ExtraFolders : [.. s.ExtraFolders, root];
        return new()
        {
            Paths = paths, Excluded = s.Excluded, ExtraFolders = extra,
            StaleProjectMonths = s.StaleProjectMonths, LargeFileMinBytes = s.LargeFileMinBytes, OnFound = found,
        };
    }

    public StepUpdate? StateOf(ScanStep step) { lock (gate) return state.GetValueOrDefault(step); }

    void Publish(StepUpdate u) { lock (gate) state[u.Step] = u; Event?.Invoke("step", u); }
    void Phase(ScanStep step, string phase) => Event?.Invoke("step", new StepUpdate(step, phase));

    // ---- Scanning -------------------------------------------------------

    public void Stop() { lock (gate) { stop.Cancel(); stop = new(); } }

    public async Task ScanAsync(IReadOnlyList<ScanStep> steps)
    {
        CancellationToken ct;
        int scan;
        lock (gate)
        {
            ct = stop.Token;
            scan = ++scans;
            foreach (var s in steps) queuedBy[s] = scan;
        }
        foreach (var s in steps) Phase(s, "waiting");
        var left = new Queue<ScanStep>(steps);
        try
        {
            await scanning.WaitAsync(ct);
            try
            {
                plan = steps;
                folders = 0;
                scanClock.Restart();
                while (left.TryPeek(out var step))
                {
                    ct.ThrowIfCancellationRequested();
                    running = step;
                    comparing = false;
                    Tell(null);
                    Phase(step, "scanning");
                    try { Publish(await Task.Run(() => RunStep(step, ct), ct)); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception e)
                    {
                        Publish(new(step, "ready") { Items = [], At = DateTime.Now, Error = new("The scan stopped: " + e.Message, "Tarama durdu: " + e.Message) });
                    }
                    Record(step);
                    left.Dequeue();
                }
            }
            finally
            {
                Event?.Invoke("scanStatus", new ScanStatus(false, running, plan, null, folders, (int)scanClock.Elapsed.TotalSeconds, false));
                scanning.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // A scan stopped late must not blank the steps a newer one is already waiting for.
            List<ScanStep> mine;
            lock (gate) mine = [.. left.Where(s => queuedBy[s] == scan)];
            foreach (var s in mine) Phase(s, "idle");
        }
    }

    void Tell(string? path) => Event?.Invoke("scanStatus", new ScanStatus(true, running, plan, path, folders, (int)scanClock.Elapsed.TotalSeconds, comparing));

    /// <summary>Called for every folder a scan reads; the screen hears about it a few times a second.</summary>
    void Visiting(string path)
    {
        Interlocked.Increment(ref folders);
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref told);
        if (now - last >= 250 && Interlocked.CompareExchange(ref told, now, last) == last) Tell(path);
    }

    async Task<StepUpdate> RunStep(ScanStep step, CancellationToken ct)
    {
        var context = Context() with { Visiting = Visiting };
        switch (step)
        {
            case ScanStep.Caches: return Items(step, await caches.ScanAsync(context, ct));
            case ScanStep.DevTools: return Items(step, await devTools.ScanAsync(context with { OnFound = Arriving(step) }, ct));
            case ScanStep.LargeFiles:
                var small = new List<ScanItem>();
                var files = await largeFiles.ScanAsync(context with { SmallFile = small.Add }, ct);
                // The list shows at once; reading file contents for duplicates can take minutes on a hard disk.
                Publish(Items(step, files));
                comparing = true;
                var groups = await new DuplicateFinder().FindAsync([.. files, .. small], ct, Visiting);
                var named = groups.SelectMany(g => g.ItemIds).ToHashSet();
                var listed = files.Select(f => f.Id).ToHashSet();
                return Items(step, files) with { Duplicates = groups, Extras = [.. small.Where(i => named.Contains(i.Id) && !listed.Contains(i.Id))] };
            case ScanStep.Apps: return new(step, "ready") { Apps = await appScanner.ScanAsync(ct), At = DateTime.Now };
            case ScanStep.Leftovers: return Items(step, await leftovers.ScanAsync(context, ct));
            case ScanStep.CommandLineTools: return new(step, "ready") { Tools = await toolScanner.ScanAsync(paths, ct), At = DateTime.Now };
            case ScanStep.EverythingElse:
                var tiles = await new DiskMapBuilder().BuildAsync(Disk().Root, paths, CountedPaths(), ct, Visiting);
                return new(step, "ready") { Tiles = tiles, At = DateTime.Now };
            case ScanStep.Ai: return await RunAi(context, ct);
            default: throw new ArgumentOutOfRangeException(nameof(step));
        }
    }

    /// <summary>Puts each row on screen as soon as it is measured: a first read of a hard disk takes minutes.</summary>
    Action<ScanItem> Arriving(ScanStep step)
    {
        // Rows from the last scan stay until the new ones replace them.
        var rows = (StateOf(step)?.Items ?? []).ToDictionary(i => i.Id);
        return item =>
        {
            rows[item.Id] = item;
            Publish(new(step, "scanning") { Items = [.. rows.Values.OrderByDescending(i => i.SizeBytes)], At = DateTime.Now });
        };
    }

    static StepUpdate Items(ScanStep step, IReadOnlyList<ScanItem> items) => new(step, "ready") { Items = items, At = DateTime.Now };

    List<string> CountedPaths()
    {
        lock (gate)
            return [.. state.Values.Where(s => s.Step is not ScanStep.Ai && s.Items is not null).SelectMany(s => s.Items!).SelectMany(i => i.Paths),
                .. state.Values.Where(s => s.Apps is not null).SelectMany(s => s.Apps!).Select(a => a.InstallLocation).OfType<string>()];
    }

    async Task<StepUpdate> RunAi(ScanContext context, CancellationToken ct)
    {
        void Log(string line) => Event?.Invoke("aiLog", line);
        if (OpenCode.Executable is null)
            return Items(ScanStep.Ai, []) with { Error = new("opencode isn't installed on this PC.", "Bu bilgisayarda opencode yüklü değil.") };
        if (!Settings.AiConsent)
            return Items(ScanStep.Ai, []) with { Error = new("Allow the AI scan first.", "Önce yapay zekâ taramasına izin verin.") };
        // Leave out what the rules already offer.
        var known = new List<string>();
        foreach (var (step, scanner) in new (ScanStep, IItemScanner)[] { (ScanStep.Caches, caches), (ScanStep.DevTools, devTools) })
            known.AddRange((StateOf(step)?.Items ?? await scanner.ScanAsync(context, ct)).SelectMany(i => i.Paths));
        var model = Settings.AiModel;
        if (model is null)
        {
            model = (await OpenCode.ModelsAsync(ct)).FirstOrDefault(m => m.Free)?.Id;
            if (model is null) return Items(ScanStep.Ai, []) with { Error = new("opencode lists no free model right now. Pick one in the model menu.", "opencode şu anda ücretsiz model listelemiyor. Model menüsünden birini seçin.") };
        }
        var result = await ai.ScanAsync(context, known, model, Lang, Log, ct);
        return Items(ScanStep.Ai, result.Items) with { Error = result.Error, Asked = result.Asked };
    }

    bool OnSelectedDrive(string? path) => (string.IsNullOrEmpty(path) ? SystemRoot : path).StartsWith(SelectedRoot, StringComparison.OrdinalIgnoreCase);

    void Record(ScanStep step)
    {
        var u = StateOf(step);
        if (u is null || u.Error is not null) return;
        var record = u.Items is { } items ? new StepRecord(DateTime.Now, items.Count, items.Sum(i => i.SizeBytes), items.Where(i => i.Safety == SafetyLevel.Safe).Sum(i => i.SizeBytes),
                items.Where(i => OnSelectedDrive(i.Paths[0])).Sum(i => i.SizeBytes))
            : u.Apps is { } apps ? new(DateTime.Now, apps.Count, apps.Sum(a => a.SizeBytes), 0, apps.Where(a => OnSelectedDrive(a.InstallLocation)).Sum(a => a.SizeBytes))
            : u.Tools is { } tools ? new(DateTime.Now, tools.Count, tools.Sum(t => t.SizeBytes), 0) : null;
        if (record is not null) settings.Update(s => s with { LastScan = new(s.LastScan) { [step.ToString()] = record } });
    }

    // ---- Cleaning -------------------------------------------------------

    IReadOnlyList<ScanItem> Find(IEnumerable<string> ids)
    {
        lock (gate)
        {
            var all = state.Values.SelectMany(s => (s.Items ?? []).Concat(s.Extras ?? [])).Concat(planned.Values)
                .GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
            return [.. ids.Distinct().Select(id => all.GetValueOrDefault(id)).OfType<ScanItem>()];
        }
    }

    bool StillOffered(ScanItem item, string path)
    {
        var context = Context();
        if (context.IsExcluded(path)) return false;
        return item.Gate switch
        {
            DeletionGate.Cache => caches.StillOffers(path, context) || devTools.StillOffers(path, context),
            DeletionGate.ProjectArtifact => devTools.StillOffers(path, context),
            DeletionGate.UserFile or DeletionGate.AiModel => largeFiles.StillOffers(path, context),
            DeletionGate.AppLeftover => leftovers.StillOffers(path, context),
            DeletionGate.AiSuggestion => AiScanner.MayOffer(path, context),
            _ => false,
        };
    }

    static HashSet<string> RunningProcesses()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses()) using (p) names.Add(p.ProcessName);
        return names;
    }

    /// <summary>Ids of picks whose app is open, with that app's process name.</summary>
    public IReadOnlyDictionary<string, string> InUse(IEnumerable<string> ids)
    {
        var running = RunningProcesses();
        return Find(ids).Select(i => (i.Id, Owner: i.OwnerProcesses.FirstOrDefault(running.Contains)))
            .Where(x => x.Owner is not null).ToDictionary(x => x.Id, x => x.Owner!);
    }

    public async Task<CleanReport> CleanAsync(IReadOnlyList<string> ids, string source, bool permanent = false)
    {
        await cleaning.WaitAsync();
        try
        {
            var items = Find(ids);
            // One click and the schedule take Safe items only, whatever the caller asked for.
            if (source is "safe" or "scheduled") items = [.. items.Where(i => i.Safety == SafetyLevel.Safe && i.Gate is DeletionGate.Cache or DeletionGate.ProjectArtifact)];
            if (source is "scheduled") { var running = RunningProcesses(); items = [.. items.Where(i => !i.OwnerProcesses.Any(running.Contains))]; }
            // A schedule runs with nobody watching: it only ever moves to the Recycle Bin.
            if (source is "scheduled") permanent = false;
            var report = await Task.Run(() => cleaner.Clean(items, source, Lang, StillOffered, p => Event?.Invoke("cleanProgress", p), permanent: permanent));
            Remember(report);
            Forget(items);
            return report;
        }
        finally { cleaning.Release(); }
    }

    void Remember(CleanReport report)
    {
        if (report.Moved.Count == 0 && report.Failed.Count == 0) return;
        history.Update(h => h with { LifetimeBytes = h.LifetimeBytes + report.BytesMoved, Entries = [report, .. h.Entries.Take(199)] });
    }

    /// <summary>Rows whose paths are gone leave the lists; what stayed is measured again.</summary>
    void Forget(IReadOnlyList<ScanItem> cleaned)
    {
        var ids = cleaned.Select(i => i.Id).ToHashSet();
        List<StepUpdate> changed = [];
        lock (gate)
        {
            foreach (var id in ids) planned.Remove(id);
            foreach (var (step, u) in state.ToList())
            {
                if (u.Items is null || !u.Items.Concat(u.Extras ?? []).Any(i => ids.Contains(i.Id))) continue;
                var items = new List<ScanItem>();
                foreach (var i in u.Items)
                {
                    if (!ids.Contains(i.Id)) { items.Add(i); continue; }
                    var left = i.Paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
                    if (left.Count == 0) continue;
                    var size = left.Sum(p => FolderSizer.Measure(p).Bytes);
                    if (size >= 1_000_000) items.Add(i with { Paths = left, SizeBytes = size });
                }
                var extras = u.Extras?.Where(i => !ids.Contains(i.Id) || File.Exists(i.Paths[0])).ToList();
                var present = items.Concat(extras ?? []).Select(i => i.Id).ToHashSet();
                changed.Add(state[step] = u with
                {
                    Items = items,
                    Extras = extras,
                    Duplicates = u.Duplicates?.Select(d => d with { ItemIds = [.. d.ItemIds.Where(present.Contains)] }).Where(d => d.ItemIds.Count > 1).ToList(),
                });
            }
        }
        foreach (var u in changed) { Record(u.Step); Event?.Invoke("step", u); }
    }

    public void ClearHistory() => history.Update(h => h with { Entries = [] });

    // ---- Uninstalling ---------------------------------------------------

    public async Task<IReadOnlyList<AppPlan>> PlanUninstallAsync(IReadOnlyList<string> ids)
    {
        var apps = StateOf(ScanStep.Apps)?.Apps ?? await appScanner.ScanAsync(default);
        var running = RunningProcesses();
        return await Task.Run(() =>
        {
            var plans = new List<AppPlan>();
            foreach (var app in apps.Where(a => ids.Contains(a.Id)))
            {
                var found = leftovers.FindForApp(app, apps, Context(), default);
                lock (gate) foreach (var i in found) planned[i.Id] = i;
                var exe = app.IconPath is { } icon && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(icon) : null;
                plans.Add(new(app, exe is not null && running.Contains(exe), found));
            }
            return plans;
        });
    }

    /// <summary>Runs the app's own uninstaller; only when the app is really gone do the ticked leftovers move to the bin.</summary>
    public async Task<CleanReport> UninstallAsync(string appId, IReadOnlyList<string> leftoverIds)
    {
        await cleaning.WaitAsync();
        try
        {
            var app = StateOf(ScanStep.Apps)?.Apps?.FirstOrDefault(a => a.Id == appId) ?? throw new InvalidOperationException("Unknown app");
            var clock = Stopwatch.StartNew();
            Event?.Invoke("cleanProgress", new CleanProgress(0, 1, app.Name, 0));
            var result = await new AppUninstaller().RunAsync(app, default);
            CleanReport report;
            if (result.Outcome != UninstallOutcome.Removed)
                report = new CleanReport { Source = "uninstall", Seconds = clock.Elapsed.TotalSeconds, Failed = [new(app.Name, app.InstallLocation ?? "", app.SizeBytes, result.Message)] };
            else
            {
                if (StateOf(ScanStep.Apps) is { Apps: { } apps } u) Publish(u with { Apps = [.. apps.Where(a => a.Id != appId)] });
                var items = Find(leftoverIds);
                var cleaned = await Task.Run(() => cleaner.Clean(items, "uninstall", Lang, StillOffered, p => Event?.Invoke("cleanProgress", p)));
                Forget(items);
                report = cleaned with { Seconds = clock.Elapsed.TotalSeconds, Moved = [new(app.Name, app.InstallLocation ?? "", app.SizeBytes), .. cleaned.Moved] };
            }
            Remember(report);
            return report;
        }
        finally { cleaning.Release(); }
    }

    public async Task<IReadOnlyList<(string Name, bool Ok, string Output)>> RemoveToolsAsync(IReadOnlyList<string> ids)
    {
        var results = new List<(string, bool, string)>();
        foreach (var tool in (StateOf(ScanStep.CommandLineTools)?.Tools ?? []).Where(t => ids.Contains(t.Id)).ToList())
        {
            var (ok, output) = await toolScanner.RemoveAsync(tool, default);
            results.Add((tool.Name, ok, output));
        }
        await ScanAsync([ScanStep.CommandLineTools]);
        return results;
    }

    // ---- Schedule -------------------------------------------------------

    public DateTime? NextAutoClean()
    {
        var s = Settings;
        if (!s.AutoClean) return null;
        var last = s.LastAutoClean ?? DateTime.Now;
        return s.AutoCleanEvery switch { "daily" => last.AddDays(1), "weekly" => last.AddDays(7), _ => last.AddMonths(1) };
    }

    /// <summary>Called by the tray every few minutes. Returns a report when a clean was due and ran.</summary>
    public async Task<CleanReport?> RunScheduleIfDueAsync()
    {
        if (NextAutoClean() is not { } next || next > DateTime.Now || IsCleaning) return null;
        await ScanAsync([ScanStep.Caches, ScanStep.DevTools]);
        var ids = new[] { ScanStep.Caches, ScanStep.DevTools }.SelectMany(s => StateOf(s)?.Items ?? []).Select(i => i.Id).ToList();
        var report = await CleanAsync(ids, "scheduled");
        settings.Update(s => s with { LastAutoClean = DateTime.Now });
        return report;
    }
}
