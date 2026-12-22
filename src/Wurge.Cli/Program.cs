using System.Globalization;
using System.Text;
using System.Text.Json;
using Wurge.Core;
using Wurge.Core.Models;
using Wurge.Core.Util;

const int Ok = 0, Failed = 1, Usage = 2;

try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { }

var engine = new Engine();
var stopped = false;
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopped = true; cancel.Cancel(); engine.Stop(); };

var command = args.Length > 0 ? args[0] : "";
var flags = new HashSet<string>(StringComparer.Ordinal);
string? model = null;
string[] allowed = command switch
{
    "scan" => ["--ai", "--json"],
    "ai" => ["--model", "--yes"],
    "clean" => ["--safe", "--yes"],
    _ => [],
};
for (var i = 1; i < args.Length; i++)
{
    if (!allowed.Contains(args[i])) return BadUsage();
    if (args[i] != "--model") flags.Add(args[i]);
    else if (i + 1 < args.Length && !args[i + 1].StartsWith('-')) model = args[++i];
    else return BadUsage();
}

try
{
    switch (command)
    {
        case "scan": return await Scan(flags.Contains("--ai"), flags.Contains("--json"));
        case "ai": return await Ai(model, flags.Contains("--yes"));
        case "clean" when flags.Contains("--safe"): return await Clean(flags.Contains("--yes"));
        case "models": return await Models();
        case "help" or "--help" or "-h" or "/?": Help(Console.Out); return Ok;
        default: return BadUsage();
    }
}
catch (OperationCanceledException) { Console.Error.WriteLine(T("Stopped.", "Durduruldu.")); return Failed; }
catch (Exception e) { Console.Error.WriteLine(T("Error: ", "Hata: ") + e.Message); return Failed; }

string T(string en, string tr) => engine.Lang == "tr" ? tr : en;

int BadUsage() { Help(Console.Error); return Usage; }

void Help(TextWriter o) => o.WriteLine(T(
    """
    wurge-cli: the command line of Wurge

      scan [--ai] [--json]        List caches, dev tools, large files and leftovers. Removes nothing.
      ai [--model id] [--yes]     Ask an AI model about folders the rules don't know. Removes nothing.
      clean --safe [--yes]        Move Safe caches and dev tool items to the Recycle Bin.
      models                      List the models opencode offers.
      help                        Show this text.

    --yes answers the question for you. Exit codes: 0 ok, 1 error, 2 wrong usage.
    """,
    """
    wurge-cli: Wurge'ün komut satırı

      scan [--ai] [--json]        Önbellekleri, geliştirici araçlarını, büyük dosyaları ve artıkları listeler. Hiçbir şey silmez.
      ai [--model id] [--yes]     Kuralların tanımadığı klasörleri bir yapay zekâ modeline sorar. Hiçbir şey silmez.
      clean --safe [--yes]        Güvenli önbellek ve geliştirici aracı öğelerini Geri Dönüşüm Kutusu'na taşır.
      models                      opencode'un sunduğu modelleri listeler.
      help                        Bu metni gösterir.

    --yes soruyu sizin yerinize onaylar. Çıkış kodları: 0 tamam, 1 hata, 2 yanlış kullanım.
    """));

string Size(long bytes)
{
    var culture = CultureInfo.GetCultureInfo(engine.Lang == "tr" ? "tr-TR" : "en-US");
    string[] units = ["B", "KB", "MB", "GB", "TB"];
    double value = bytes;
    var unit = 0;
    while (value >= 1000 && unit < units.Length - 1) { value /= 1000; unit++; }
    return value.ToString(unit < 2 ? "0" : "0.0", culture) + " " + units[unit];
}

bool Confirm(string question)
{
    Console.Error.Write(question + T(" [y/N] ", " [e/H] "));
    var answer = Console.ReadLine()?.Trim().ToLowerInvariant();
    return !stopped && (answer is "y" or "yes" || (engine.Lang == "tr" && answer is "e" or "evet"));
}

void Set(string name, object? value)
{
    using var patch = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object?> { [name] = value }));
    engine.Patch(patch.RootElement);
}

/// Says what leaves the computer, then gets a yes. "Once" means --yes: allowed for this run only.
(bool Allowed, bool Once, bool Refused) Consent(string? chosen, bool yes)
{
    var id = chosen ?? engine.Settings.AiModel;
    var to = id is null
        ? T("the provider of the first free model opencode lists", "opencode'un listelediği ilk ücretsiz modelin sağlayıcısına")
        : T($"{id.Split('/')[0]} (model {id})", $"{id.Split('/')[0]} sağlayıcısına (model {id})");
    Console.Error.WriteLine(T(
        $"The AI step sends folder paths (your user name removed), their sizes and how long they've been unused to {to}, through the opencode installed on this PC. File contents are not sent. opencode adds its own system note, which includes its folder paths and so your Windows user name.",
        $"Yapay zekâ adımı; klasör yollarını (kullanıcı adınız çıkarılmış olarak), boyutlarını ve ne kadar süredir kullanılmadıklarını bu bilgisayardaki opencode üzerinden {to} gönderir. Dosya içerikleri gönderilmez. opencode isteğe kendi sistem notunu ekler; o notta kendi klasör yolları, dolayısıyla Windows kullanıcı adınız geçer."));
    if (engine.Settings.AiConsent) return (true, false, false);
    if (yes) return (true, true, false);
    if (Console.IsInputRedirected)
    {
        Console.Error.WriteLine(T("Not sent: there is nobody to ask. Run it in a terminal to allow it.", "Gönderilmedi: onay sorulacak kimse yok. İzin vermek için bir terminalde çalıştırın."));
        return (false, false, true);
    }
    var ok = Confirm(T("Send?", "Gönderilsin mi?"));
    return (ok, false, false);
}

/// Runs the AI step with the chosen model and consent, and puts one-off settings back.
async Task RunAiStep(string? chosen, bool once)
{
    var before = engine.Settings.AiModel;
    try
    {
        Set("aiConsent", true);
        if (chosen is not null) Set("aiModel", chosen);
        await engine.ScanAsync([ScanStep.Ai]);
    }
    finally
    {
        if (chosen is not null) Set("aiModel", before);
        if (once) Set("aiConsent", false);
    }
}

void Watch(TextWriter log) => engine.Event += (name, data) =>
{
    if (name == "aiLog") log.WriteLine(data);
    else if (name == "step" && data is StepUpdate { Phase: "scanning", Items: null } u) Console.Error.WriteLine(StepName(u.Step) + "…");
};

string StepName(ScanStep step) => step switch
{
    ScanStep.Caches => T("App caches", "Uygulama önbellekleri"),
    ScanStep.DevTools => T("Dev tools", "Geliştirici araçları"),
    ScanStep.LargeFiles => T("Large files", "Büyük dosyalar"),
    ScanStep.Leftovers => T("Leftovers", "Artıklar"),
    ScanStep.Ai => T("AI suggestions", "Yapay zekâ önerileri"),
    _ => step.ToString(),
};

void Row(ScanItem item, bool paths)
{
    var safety = item.Safety == SafetyLevel.Safe ? T("Safe", "Güvenli") : T("Check first", "Kontrol et");
    Console.WriteLine($"  {Size(item.SizeBytes),10}  {safety,-11}  {item.Title.For(engine.Lang)}");
    if (paths) foreach (var path in item.Paths) Console.WriteLine($"              {path}");
}

/// Prints a finished step; false when it ended with an error.
bool Show(StepUpdate u)
{
    var items = u.Items ?? [];
    Console.WriteLine();
    Console.WriteLine($"{StepName(u.Step)}: {items.Count} {T("items", "öğe")}, {Size(items.Sum(i => i.SizeBytes))}");
    foreach (var item in items)
    {
        Row(item, u.Step is ScanStep.LargeFiles or ScanStep.Leftovers or ScanStep.Ai || item.Gate == DeletionGate.ProjectArtifact);
        if (u.Step == ScanStep.Ai && item.Explanation?.For(engine.Lang) is { Length: > 0 } why) Console.WriteLine($"              {why}");
    }
    if (u.Error is null) return true;
    Console.Error.WriteLine(u.Error.For(engine.Lang));
    return false;
}

async Task<int> Scan(bool ai, bool json)
{
    var consent = ai ? Consent(null, false) : default;
    if (stopped) return Failed;
    Watch(Console.Error);
    ScanStep[] steps = [ScanStep.Caches, ScanStep.DevTools, ScanStep.LargeFiles, ScanStep.Leftovers];
    await engine.ScanAsync(steps);
    if (consent.Allowed && !stopped)
    {
        await RunAiStep(null, consent.Once);
        steps = [.. steps, ScanStep.Ai];
    }
    var done = steps.Select(engine.StateOf).OfType<StepUpdate>().ToList();
    var good = !stopped && !consent.Refused && done.Count == steps.Length && done.All(u => u.Error is null);
    if (json) Console.WriteLine(JsonSerializer.Serialize(new { complete = !stopped, steps = done }, Json.Options));
    else foreach (var u in done) Show(u);
    if (stopped) Console.Error.WriteLine(T("Stopped. The list is not complete.", "Durduruldu. Liste eksik."));
    return good ? Ok : Failed;
}

async Task<int> Ai(string? chosen, bool yes)
{
    if (engine.OpenCode.Executable is null) return NoOpenCode();
    var consent = Consent(chosen, yes);
    if (!consent.Allowed) return consent.Refused || stopped ? Failed : Ok;
    Watch(Console.Out);
    await RunAiStep(chosen, consent.Once);
    if (stopped || engine.StateOf(ScanStep.Ai) is not { } result)
    {
        Console.Error.WriteLine(T("Stopped.", "Durduruldu."));
        return Failed;
    }
    var good = Show(result);
    if (result.Items is { Count: > 0 })
        Console.WriteLine(T("These are suggestions. Nothing was removed; check them in the Wurge app.", "Bunlar öneridir. Hiçbir şey silinmedi; Wurge uygulamasında gözden geçirin."));
    return good ? Ok : Failed;
}

async Task<int> Clean(bool yes)
{
    Watch(Console.Error);
    ScanStep[] steps = [ScanStep.Caches, ScanStep.DevTools];
    await engine.ScanAsync(steps);
    if (stopped) { Console.Error.WriteLine(T("Stopped. Nothing was removed.", "Durduruldu. Hiçbir şey silinmedi.")); return Failed; }

    var states = steps.Select(engine.StateOf).OfType<StepUpdate>().ToList();
    foreach (var u in states.Where(u => u.Error is not null)) Console.Error.WriteLine(u.Error!.For(engine.Lang));
    var items = states.SelectMany(u => u.Items ?? [])
        .Where(i => i.Safety == SafetyLevel.Safe && i.Gate is DeletionGate.Cache or DeletionGate.ProjectArtifact).ToList();
    var clean = states.All(u => u.Error is null) ? Ok : Failed;
    if (items.Count == 0) { Console.WriteLine(T("Nothing safe to clean.", "Temizlenecek güvenli bir şey yok.")); return clean; }

    Console.WriteLine();
    foreach (var item in items) Row(item, item.Gate == DeletionGate.ProjectArtifact);
    Console.WriteLine(T($"{items.Count} items, {Size(items.Sum(i => i.SizeBytes))}. They go to the Recycle Bin.",
                        $"{items.Count} öğe, {Size(items.Sum(i => i.SizeBytes))}. Geri Dönüşüm Kutusu'na taşınacak."));
    var ids = items.Select(i => i.Id).ToList();
    foreach (var (id, app) in engine.InUse(ids))
        Console.WriteLine(T($"  {app} is open, so some of \"{items.First(i => i.Id == id).Title.En}\" may stay.",
                            $"  {app} açık olduğu için \"{items.First(i => i.Id == id).Title.Tr}\" öğesinin bir kısmı kalabilir."));

    if (!yes)
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine(T("Nothing was removed: there is nobody to ask. Add --yes to clean without a question.",
                                      "Hiçbir şey silinmedi: onay sorulacak kimse yok. Sormadan temizlemek için --yes ekleyin."));
            return Failed;
        }
        if (!Confirm(T("Clean?", "Temizlensin mi?"))) { Console.Error.WriteLine(T("Nothing was removed.", "Hiçbir şey silinmedi.")); return stopped ? Failed : Ok; }
    }

    var report = await engine.CleanAsync(ids, "safe");
    Console.WriteLine(T($"Moved {Size(report.BytesMoved)} to the Recycle Bin.", $"{Size(report.BytesMoved)} Geri Dönüşüm Kutusu'na taşındı."));
    foreach (var f in report.Failed) Console.Error.WriteLine($"  {f.Title}: {f.Path}\n    {f.Reason.For(engine.Lang)}");
    return report.Failed.Count == 0 ? clean : Failed;
}

async Task<int> Models()
{
    if (engine.OpenCode.Executable is null) return NoOpenCode();
    var models = await engine.OpenCode.ModelsAsync(cancel.Token);
    foreach (var m in models) Console.WriteLine(m.Free ? $"{m.Id}  ({T("free", "ücretsiz")})" : m.Id);
    if (models.Count > 0) return Ok;
    Console.Error.WriteLine(T("opencode listed no model.", "opencode hiç model listelemedi."));
    return Failed;
}

int NoOpenCode()
{
    Console.Error.WriteLine(T("opencode isn't installed on this PC.", "Bu bilgisayarda opencode yüklü değil."));
    return Failed;
}
