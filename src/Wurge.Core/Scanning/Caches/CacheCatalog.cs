using Wurge.Core.Models;

namespace Wurge.Core.Scanning.Caches;

/// <summary>Every fixed cache location Wurge knows about.</summary>
public static class CacheCatalog
{
    /// <summary>Folders Chromium rebuilds, relative to a profile. Never cookies, history or site storage.</summary>
    internal static readonly string[] ChromiumProfileCaches =
    [
        "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache",
        "Service Worker/CacheStorage", "Service Worker/ScriptCache",
    ];

    /// <summary>Shader caches Chromium keeps beside the profiles.</summary>
    internal static readonly string[] ChromiumSharedCaches = ["GrShaderCache", "ShaderCache", "GraphiteDawnCache"];

    static readonly string[] WebCaches = ["Cache", "Code Cache", "GPUCache"];

    static IEnumerable<string> Under(string prefix, IEnumerable<string> subs) => subs.Select(s => prefix + "/" + s);

    static string[] Chromium(params string[] userData) =>
    [
        .. userData.SelectMany(u => Under(u + "/Default", ChromiumProfileCaches)
            .Concat(Under(u + "/Profile *", ChromiumProfileCaches))
            .Concat(Under(u + "/Guest Profile", ChromiumProfileCaches))
            .Concat(Under(u, ChromiumSharedCaches))),
    ];

    static CacheRule Browser(string key, string name, string? brand, string[] processes, string[] patterns) => new()
    {
        Key = key,
        Title = new($"{name} Cache", $"{name} Önbelleği"),
        Explanation = new($"Web pages, scripts and graphics {name} has saved to load sites faster. Safe to clean; your history, passwords and sign-ins stay.",
            $"{name} sitelerin daha hızlı açılması için sayfaları, betikleri ve görselleri saklar. Temizlemek güvenlidir; geçmişiniz, parolalarınız ve oturumlarınız kalır."),
        Brand = brand,
        Glyph = "globe",
        Patterns = patterns,
        OwnerProcesses = processes,
    };

    static CacheRule Rule(string key, (string En, string Tr) title, (string En, string Tr) why, params string[] patterns) =>
        new() { Key = key, Title = title, Explanation = why, Patterns = patterns };

    static CacheRule Tool(string key, (string En, string Tr) title, (string En, string Tr) why, params string[] patterns) =>
        new() { Key = key, Title = title, Explanation = why, Patterns = patterns, Tab = CacheTab.DevTools, Glyph = "hammer" };

    static (string, string) Downloads(string tool) =>
        ($"Packages {tool} has downloaded. Safe to clean; they download again when a project needs them.",
         $"{tool} tarafından indirilen paketler. Temizlemek güvenlidir; bir proje ihtiyaç duyduğunda yeniden indirilir.");

    public static IReadOnlyList<CacheRule> Rules { get; } = Build();

    static List<CacheRule> Build() =>
    [
        // Browsers
        Browser("chrome", "Google Chrome", "googlechrome", ["chrome"], Chromium(
            "L:Google/Chrome/User Data", "L:Google/Chrome Beta/User Data", "L:Google/Chrome Dev/User Data", "L:Google/Chrome SxS/User Data")),
        Browser("edge", "Microsoft Edge", null, ["msedge"], Chromium(
            "L:Microsoft/Edge/User Data", "L:Microsoft/Edge Beta/User Data", "L:Microsoft/Edge Dev/User Data", "L:Microsoft/Edge SxS/User Data")),
        Browser("brave", "Brave", "brave", ["brave"], Chromium(
            "L:BraveSoftware/Brave-Browser/User Data", "L:BraveSoftware/Brave-Browser-Beta/User Data", "L:BraveSoftware/Brave-Browser-Nightly/User Data")),
        Browser("opera", "Opera", "opera", ["opera"],
        [
            .. Under("L:Opera Software/Opera*", ChromiumProfileCaches.Concat(ChromiumSharedCaches)),
            .. Under("L:Opera Software/Opera*/Default", ChromiumProfileCaches),
            .. Under("R:Opera Software/Opera*", ChromiumProfileCaches.Concat(ChromiumSharedCaches)),
            .. Under("R:Opera Software/Opera*/Default", ChromiumProfileCaches),
        ]),
        Browser("vivaldi", "Vivaldi", null, ["vivaldi"], Chromium("L:Vivaldi/User Data")),
        Browser("arc", "Arc", "arc", ["Arc"], Chromium("L:Packages/TheBrowserCompany.Arc_*/LocalCache/Local/Arc/User Data")),
        Browser("firefox", "Firefox", "firefox", ["firefox"],
            ["L:Mozilla/Firefox/Profiles/*/cache2", "L:Mozilla/Firefox/Profiles/*/startupCache", "L:Mozilla/Firefox/Profiles/*/shader-cache"]),
        Browser("zen", "Zen Browser", "zenbrowser", ["zen"], ["L:zen/Profiles/*/cache2", "L:zen/Profiles/*/startupCache"]),

        // Apps with fixed locations (other Electron apps are recognised by shape)
        Rule("teams-new", ("Microsoft Teams Cache", "Microsoft Teams Önbelleği"),
            ("Web content Teams has cached. Safe to clean; Teams rebuilds it on next launch.",
             "Teams'in önbelleğe aldığı web içeriği. Temizlemek güvenlidir; Teams sonraki açılışta yeniden oluşturur."),
            [.. Under("L:Packages/MSTeams_*/LocalCache/Microsoft/MSTeams/EBWebView/*", WebCaches)])
            with { Glyph = "globe", OwnerProcesses = ["ms-teams"] },
        Rule("spotify", ("Spotify Cache", "Spotify Önbelleği"),
            ("Streamed and downloaded music Spotify keeps on this PC. Songs you downloaded for offline listening have to be downloaded again.",
             "Spotify'ın bu bilgisayarda tuttuğu dinlenen ve indirilen müzikler. Çevrimdışı dinlemek için indirdiğiniz şarkıları yeniden indirmeniz gerekir."),
            "L:Spotify/Storage", "L:Spotify/Browser/Cache", "L:Spotify/Browser/Code Cache", "L:Spotify/Browser/GPUCache",
            "L:Packages/SpotifyAB.SpotifyMusic_*/LocalCache/Spotify/Storage")
            with { Safety = SafetyLevel.Medium, Brand = "spotify", Glyph = "music", OwnerProcesses = ["Spotify"] },

        // Graphics and media
        Rule("gpu-shaders", ("Graphics Shader Cache", "Ekran Kartı Gölgelendirici Önbelleği"),
            ("Compiled shaders saved by your graphics driver. Safe to clean; games may stutter briefly the first time they rebuild them.",
             "Ekran kartı sürücünüzün derleyip sakladığı gölgelendiriciler. Temizlemek güvenlidir; oyunlar bunları yeniden oluştururken ilk seferde kısa süre takılabilir."),
            "L:NVIDIA/DXCache", "L:NVIDIA/GLCache", "LL:NVIDIA/PerDriverVersion/DXCache", "LL:NVIDIA/PerDriverVersion/GLCache",
            "L:AMD/DxCache", "L:AMD/DxcCache", "L:AMD/GLCache", "L:AMD/VkCache", "LL:AMD/DxCache", "LL:AMD/DxcCache",
            "L:D3DSCache", "L:Intel/ShaderCache", "LL:Intel/ShaderCache") with { Glyph = "chip" },
        Rule("adobe-media-cache", ("Adobe Media Cache", "Adobe Medya Önbelleği"),
            ("Rendered previews and conformed audio from Premiere Pro and After Effects. The apps rebuild them on next launch, which can take minutes on large projects.",
             "Premiere Pro ve After Effects'in işlenmiş önizlemeleri ve uyarlanmış sesleri. Sonraki açılışta yeniden oluşur; büyük projelerde dakikalar sürebilir."),
            "R:Adobe/Common/Media Cache", "R:Adobe/Common/Media Cache Files", "R:Adobe/Common/Peak Files")
            with { Brand = "adobe", Glyph = "film", OwnerProcesses = ["Adobe Premiere Pro", "AfterFX", "Adobe Media Encoder"] },
        Rule("adobe-camera-raw", ("Adobe Camera Raw Cache", "Adobe Camera Raw Önbelleği"),
            ("Photoshop, Lightroom and Bridge cache raw previews here. Safe to clean; rebuilds automatically when you open images.",
             "Photoshop, Lightroom ve Bridge ham önizlemeleri burada önbelleğe alır. Temizlemek güvenlidir; görselleri açtığınızda yeniden oluşur."),
            "L:Adobe/CameraRaw/Cache") with { Brand = "adobe", Glyph = "image", OwnerProcesses = ["Photoshop", "Lightroom", "Bridge"] },

        // Windows leftovers
        Rule("temp", ("Temporary Files", "Geçici Dosyalar"),
            ("Files programs left in your temporary folder and haven't touched for more than a week.",
             "Programların geçici klasörünüzde bıraktığı ve bir haftadan uzun süredir dokunmadığı dosyalar."),
            "T:*") with { Match = MatchKind.Any, MinAge = TimeSpan.FromDays(7) },
        Rule("crash-dumps", ("Crash Dumps", "Çökme Dökümleri"),
            ("Memory snapshots written when a program crashed. Only useful for diagnosing that crash.",
             "Bir program çöktüğünde yazılan bellek dökümleri. Yalnızca o çökmeyi incelemek için işe yarar."),
            "L:CrashDumps") with { ContentsOnly = true, Glyph = "log" },
        Rule("error-reports", ("Windows Error Reports", "Windows Hata Raporları"),
            ("Saved and queued problem reports from apps that stopped working.",
             "Çalışmayı durduran uygulamaların kaydedilmiş ve sırada bekleyen sorun raporları."),
            "L:Microsoft/Windows/WER/ReportArchive", "L:Microsoft/Windows/WER/ReportQueue") with { ContentsOnly = true, Glyph = "log" },
        Rule("thumbnails", ("Thumbnail Cache", "Küçük Resim Önbelleği"),
            ("Small previews and icons File Explorer has saved. Safe to clean; they are drawn again as you browse.",
             "Dosya Gezgini'nin sakladığı küçük önizlemeler ve simgeler. Temizlemek güvenlidir; klasörlerde gezindikçe yeniden oluşur."),
            "L:Microsoft/Windows/Explorer/thumbcache_*.db", "L:Microsoft/Windows/Explorer/iconcache_*.db")
            with { Match = MatchKind.File, Glyph = "image" },
        Rule("inet-cache", ("Windows Internet Cache", "Windows İnternet Önbelleği"),
            ("Web files Windows and older apps have cached. Safe to clean; downloaded again when needed.",
             "Windows'un ve eski uygulamaların önbelleğe aldığı web dosyaları. Temizlemek güvenlidir; gerektiğinde yeniden indirilir."),
            "L:Microsoft/Windows/INetCache/IE") with { ContentsOnly = true, Glyph = "globe" },
        Rule("store-app-temp", ("Store App Temporary Files", "Mağaza Uygulamalarının Geçici Dosyaları"),
            ("Temporary and web cache files of Microsoft Store apps. Their settings and data are left alone.",
             "Microsoft Store uygulamalarının geçici ve web önbelleği dosyaları. Ayarlarına ve verilerine dokunulmaz."),
            "L:Packages/*/AC/INetCache", "L:Packages/*/AC/Temp", "L:Packages/*/TempState") with { ContentsOnly = true, Glyph = "box" },
        Rule("app-updaters", ("App Update Leftovers", "Güncelleme Artıkları"),
            ("Installers that apps downloaded to update themselves. They are downloaded again at the next update.",
             "Uygulamaların kendilerini güncellemek için indirdiği kurulum dosyaları. Sonraki güncellemede yeniden indirilir."),
            "L:*-updater/pending") with { Glyph = "archive" },
        Rule("app-installers", ("Old Update Installers", "Eski Güncelleme Kurulum Dosyaları"),
            ("Installer copies kept by app updaters. The next update downloads in full instead.",
             "Uygulama güncelleyicilerinin sakladığı kurulum kopyaları. Sonraki güncelleme bunun yerine tamamen indirilir."),
            "L:*-updater/installer.exe") with { Match = MatchKind.File, Glyph = "archive" },
        Rule("squirrel-temp", ("Installer Temporary Files", "Kurulum Geçici Dosyaları"),
            ("Files left behind while apps installed or updated themselves.",
             "Uygulamalar kurulurken veya güncellenirken geride kalan dosyalar."),
            "L:SquirrelTemp") with { ContentsOnly = true, Glyph = "archive" },

        // Game launchers: web caches and logs only, never the folders that hold the sign-in
        Rule("steam-web", ("Steam Web Cache", "Steam Web Önbelleği"),
            ("Store and community pages Steam has cached. Your games and sign-in are left alone.",
             "Steam'in önbelleğe aldığı mağaza ve topluluk sayfaları. Oyunlarınıza ve oturumunuza dokunulmaz."),
            [.. Under("L:Steam/htmlcache", WebCaches), .. Under("L:Steam/htmlcache/Default", WebCaches)])
            with { Glyph = "globe", OwnerProcesses = ["steam", "steamwebhelper"] },
        Rule("epic-web", ("Epic Games Launcher Cache", "Epic Games Launcher Önbelleği"),
            ("The launcher's web cache and logs. Your games and sign-in are left alone.",
             "Başlatıcının web önbelleği ve günlükleri. Oyunlarınıza ve oturumunuza dokunulmaz."),
            [.. Under("L:EpicGamesLauncher/Saved/webcache*", WebCaches), "L:EpicGamesLauncher/Saved/Logs"])
            with { Glyph = "globe", OwnerProcesses = ["EpicGamesLauncher"] },
        Rule("ea-logs", ("EA App Logs", "EA App Günlükleri"),
            ("Log files written by the EA app.", "EA uygulamasının yazdığı günlük dosyaları."),
            "L:Electronic Arts/EA Desktop/Logs", "L:EADesktop/Logs") with { Glyph = "log", OwnerProcesses = ["EADesktop"] },
        Rule("ubisoft-logs", ("Ubisoft Connect Logs", "Ubisoft Connect Günlükleri"),
            ("Log files written by Ubisoft Connect.", "Ubisoft Connect'in yazdığı günlük dosyaları."),
            "L:Ubisoft Game Launcher/logs") with { Glyph = "log", OwnerProcesses = ["upc"] },
        Rule("riot-logs", ("Riot Client Logs", "Riot Client Günlükleri"),
            ("Log files written by the Riot Client.", "Riot Client'ın yazdığı günlük dosyaları."),
            "L:Riot Games/Riot Client/Logs") with { Glyph = "log", OwnerProcesses = ["RiotClientServices"] },
        Rule("battlenet", ("Battle.net Cache", "Battle.net Önbelleği"),
            ("The launcher's web cache and logs. Your games and sign-in are left alone.",
             "Başlatıcının web önbelleği ve günlükleri. Oyunlarınıza ve oturumunuza dokunulmaz."),
            [.. Under("L:Battle.net/BrowserCache", WebCaches), .. Under("L:Battle.net/BrowserCache/*", WebCaches),
             "L:Battle.net/Cache", "L:Battle.net/Logs"])
            with { Glyph = "globe", OwnerProcesses = ["Battle.net"] },

        // ── Developer tools ──
        Tool("npm-cache", ("npm Cache", "npm Önbelleği"), Downloads("npm"), "NPM:_cacache") with { Brand = "nodedotjs" },
        Tool("npm-npx", ("npx Packages", "npx Paketleri"),
            ("Tools run with npx. They are downloaded again the next time you run them, and a running one can stop working.",
             "npx ile çalıştırılan araçlar. Bir sonraki çalıştırmada yeniden indirilir; o an çalışan bir araç durabilir."),
            "NPM:_npx") with { Brand = "nodedotjs", Safety = SafetyLevel.Medium },
        Tool("npm-logs", ("npm Logs", "npm Günlükleri"), ("Log files written by npm.", "npm'in yazdığı günlük dosyaları."),
            "NPM:_logs") with { Brand = "nodedotjs", Glyph = "log" },
        Tool("pnpm-store", ("pnpm Store", "pnpm Deposu"),
            ("The shared package store your pnpm projects link to. Projects may need 'pnpm install' again afterwards.",
             "pnpm projelerinizin bağlandığı ortak paket deposu. Sonrasında projelerde yeniden 'pnpm install' gerekebilir."),
            "PNPMSTORE:v*") with { Brand = "pnpm", Safety = SafetyLevel.Medium },
        Tool("pnpm-cache", ("pnpm Cache", "pnpm Önbelleği"),
            ("Package lists pnpm has cached. Downloaded again when needed.", "pnpm'in önbelleğe aldığı paket listeleri. Gerektiğinde yeniden indirilir."),
            "L:pnpm-cache") with { Brand = "pnpm" },
        Tool("yarn-cache", ("Yarn Cache", "Yarn Önbelleği"), Downloads("Yarn"), "YARN:v*", "H:.yarn/berry/cache") with { Brand = "yarn" },
        Tool("bun-cache", ("Bun Install Cache", "Bun Kurulum Önbelleği"), Downloads("Bun"), "BUN:install/cache") with { Brand = "bun" },
        Tool("deno-cache", ("Deno Cache", "Deno Önbelleği"), Downloads("Deno"),
            "L:deno/deps", "L:deno/remote", "L:deno/npm", "L:deno/gen", "L:deno/registries") with { Brand = "deno" },
        Tool("pip-cache", ("pip Cache", "pip Önbelleği"), Downloads("pip"), "PIP:http", "PIP:http-v2", "PIP:wheels") with { Brand = "python" },
        Tool("uv-cache", ("uv Cache", "uv Önbelleği"),
            ("Python packages uv has downloaded and built. Some environments link into it and may need 'uv sync' again.",
             "uv'nin indirip derlediği Python paketleri. Bazı ortamlar buraya bağlıdır ve yeniden 'uv sync' gerekebilir."),
            "UV:*-v*") with { Brand = "uv", Safety = SafetyLevel.Medium },
        Tool("conda-pkgs", ("Conda Package Cache", "Conda Paket Önbelleği"),
            ("Packages conda has downloaded and unpacked. Environments can share files with this folder.",
             "Conda'nın indirip açtığı paketler. Ortamlar bu klasördeki dosyaları paylaşabilir."),
            "H:anaconda3/pkgs", "H:miniconda3/pkgs", "H:miniforge3/pkgs", "H:.conda/pkgs", "L:conda/conda/pkgs")
            with { Brand = "python", Safety = SafetyLevel.Medium },
        Tool("poetry-cache", ("Poetry Cache", "Poetry Önbelleği"), Downloads("Poetry"),
            "L:pypoetry/Cache/cache", "L:pypoetry/Cache/artifacts") with { Brand = "python" },
        Tool("nuget-packages", ("NuGet Packages", "NuGet Paketleri"),
            ("Packages your .NET projects use. The next restore downloads them again; packages from private or removed feeds may not come back.",
             ".NET projelerinizin kullandığı paketler. Sonraki geri yüklemede yeniden indirilir; özel veya kaldırılmış kaynaklardaki paketler geri gelmeyebilir."),
            "NUGET:") with { Safety = SafetyLevel.Medium },
        Tool("nuget-cache", ("NuGet Download Cache", "NuGet İndirme Önbelleği"), Downloads("NuGet"), "L:NuGet/v3-cache", "L:NuGet/http-cache", "L:NuGet/plugins-cache"),
        Tool("gradle-caches", ("Gradle Caches", "Gradle Önbellekleri"),
            ("Downloaded libraries, Gradle versions and build results. The next build downloads them again, which can take a long time.",
             "İndirilen kitaplıklar, Gradle sürümleri ve derleme sonuçları. Sonraki derleme bunları yeniden indirir; uzun sürebilir."),
            "GRADLE:caches", "GRADLE:wrapper/dists") with { Brand = "gradle", Safety = SafetyLevel.Medium },
        Tool("maven-repo", ("Maven Repository", "Maven Deposu"),
            ("Libraries Maven has downloaded. Anything you installed locally with 'mvn install' is here too and won't download again.",
             "Maven'in indirdiği kitaplıklar. 'mvn install' ile yerel kurduklarınız da buradadır ve yeniden indirilmez."),
            "H:.m2/repository") with { Safety = SafetyLevel.Medium },
        Tool("cargo-registry", ("Cargo Registry Cache", "Cargo Kayıt Önbelleği"), Downloads("Cargo"), "CARGO:registry/cache", "CARGO:registry/src") with { Brand = "rust" },
        Tool("go-build", ("Go Build Cache", "Go Derleme Önbelleği"),
            ("Compiled Go code. Safe to clean; the next build is slower.", "Derlenmiş Go kodu. Temizlemek güvenlidir; sonraki derleme daha yavaş olur."),
            "GOCACHE:") with { Brand = "go" },
        Tool("go-mod", ("Go Module Cache", "Go Modül Önbelleği"),
            ("Downloaded Go modules. The next build downloads them again and needs a connection.",
             "İndirilen Go modülleri. Sonraki derleme yeniden indirir ve internet gerektirir."),
            "GOMOD:") with { Brand = "go", Safety = SafetyLevel.Medium },
        Tool("composer-cache", ("Composer Cache", "Composer Önbelleği"), Downloads("Composer"),
            "L:Composer/files", "L:Composer/repo", "L:Composer/vcs") with { Brand = "composer" },
        Tool("pub-cache", ("Dart and Flutter Packages", "Dart ve Flutter Paketleri"),
            ("Packages your Dart and Flutter projects use. Run 'pub get' again afterwards.",
             "Dart ve Flutter projelerinizin kullandığı paketler. Sonrasında yeniden 'pub get' çalıştırın."),
            "L:Pub/Cache/hosted", "L:Pub/Cache/git") with { Brand = "flutter", Safety = SafetyLevel.Medium },
        Tool("kotlin", ("Kotlin Daemon Files", "Kotlin Arka Plan Dosyaları"),
            ("Logs and working files of the Kotlin compiler service.", "Kotlin derleyici hizmetinin günlükleri ve çalışma dosyaları."),
            "L:kotlin/daemon") with { Brand = "kotlin" },
        Tool("node-gyp", ("node-gyp Cache", "node-gyp Önbelleği"),
            ("Node headers used to build native add-ons. Downloaded again when needed.", "Yerel eklentileri derlemek için kullanılan Node başlık dosyaları. Gerektiğinde yeniden indirilir."),
            "L:node-gyp/Cache") with { Brand = "nodedotjs" },
        Tool("electron-cache", ("Electron Download Cache", "Electron İndirme Önbelleği"), Downloads("Electron"),
            "L:electron/Cache", "L:electron-builder/Cache") with { Brand = "electron" },
        Tool("playwright", ("Playwright Browsers", "Playwright Tarayıcıları"),
            ("Test browsers Playwright downloaded. Run 'playwright install' to get them back.",
             "Playwright'ın indirdiği test tarayıcıları. Geri almak için 'playwright install' çalıştırın."),
            "PW:chromium-*", "PW:chromium_headless_shell-*", "PW:firefox-*", "PW:webkit-*", "PW:ffmpeg-*", "PW:winldd-*")
            with { Brand = "playwright", Safety = SafetyLevel.Medium },
        Tool("puppeteer", ("Puppeteer Browsers", "Puppeteer Tarayıcıları"),
            ("Test browsers Puppeteer downloaded. Reinstall the package or run 'puppeteer browsers install' to get them back.",
             "Puppeteer'ın indirdiği test tarayıcıları. Geri almak için paketi yeniden kurun veya 'puppeteer browsers install' çalıştırın."),
            "H:.cache/puppeteer") with { Safety = SafetyLevel.Medium },
        Tool("cypress", ("Cypress App Cache", "Cypress Uygulama Önbelleği"),
            ("Cypress test app downloads. Run 'cypress install' to get them back.", "Cypress test uygulaması indirmeleri. Geri almak için 'cypress install' çalıştırın."),
            "L:Cypress/Cache") with { Safety = SafetyLevel.Medium },
        Tool("prisma", ("Prisma Engines", "Prisma Motorları"), Downloads("Prisma"), "H:.cache/prisma"),
        Tool("turbo-cache", ("Turborepo Cache", "Turborepo Önbelleği"),
            ("Saved task results. The next run does the work again.", "Kaydedilmiş görev sonuçları. Sonraki çalıştırma işi yeniden yapar."),
            "L:turbo/cache") with { Brand = "turbo" },
        Tool("vs-component-cache", ("Visual Studio Component Cache", "Visual Studio Bileşen Önbelleği"),
            ("Visual Studio rebuilds this at the next start.", "Visual Studio bunu sonraki açılışta yeniden oluşturur."),
            "L:Microsoft/VisualStudio/*/ComponentModelCache") with { OwnerProcesses = ["devenv"] },
        VsCode("vscode-cache", "VS Code", "Code", null, "Code"),
        VsCode("vscode-insiders-cache", "VS Code Insiders", "Code - Insiders", null, "Code - Insiders"),
        VsCode("cursor-cache", "Cursor", "Cursor", "cursor", "Cursor"),
        Tool("jetbrains-caches", ("JetBrains IDE Caches", "JetBrains IDE Önbellekleri"),
            ("Indexes and caches of JetBrains IDEs and Android Studio. Projects are indexed again, and local file history is lost.",
             "JetBrains IDE'lerinin ve Android Studio'nun dizinleri ve önbellekleri. Projeler yeniden dizinlenir, yerel dosya geçmişi silinir."),
            "L:JetBrains/*/caches", "L:Google/AndroidStudio*/caches") with { Brand = "jetbrains", Safety = SafetyLevel.Medium },
        Tool("android-cache", ("Android Build Cache", "Android Derleme Önbelleği"),
            ("Build caches in .android that the next build recreates. Emulators and your signing keys are left alone.",
             ".android içindeki derleme önbellekleri; sonraki derleme yeniden oluşturur. Emülatörler ve imza anahtarlarınız kalır."),
            "H:.android/cache", "H:.android/build-cache") with { Brand = "android" },
        Tool("android-system-images", ("Android System Images", "Android Sistem Görüntüleri"),
            ("Emulator operating system images. Emulators stop starting until you download the image again.",
             "Emülatör işletim sistemi görüntüleri. Görüntüyü yeniden indirene kadar emülatörler açılmaz."),
            "L:Android/Sdk/system-images/*") with { Brand = "android", Safety = SafetyLevel.Medium },
        Tool("android-avds", ("Android Virtual Devices", "Android Sanal Cihazları"),
            ("Your emulators, including the apps and data inside them. They can't be restored by downloading again.",
             "İçlerindeki uygulama ve verilerle birlikte emülatörleriniz. Yeniden indirerek geri getirilemez."),
            "H:.android/avd/*.avd") with { Brand = "android", Safety = SafetyLevel.Medium, OwnerProcesses = ["qemu-system-x86_64", "emulator"] },
        Tool("pre-commit", ("pre-commit Cache", "pre-commit Önbelleği"),
            ("Hook environments pre-commit builds. They are set up again at the next commit.", "pre-commit'in kurduğu kanca ortamları. Sonraki commit'te yeniden kurulur."),
            "H:.cache/pre-commit") with { Brand = "python" },
        Tool("opencode-cache", ("opencode Cache", "opencode Önbelleği"),
            ("Files opencode downloads again when it needs them. Your sessions and sign-ins are left alone.",
             "opencode'un gerektiğinde yeniden indirdiği dosyalar. Oturumlarınıza ve girişlerinize dokunulmaz."),
            "H:.cache/opencode") with { OwnerProcesses = ["opencode"] },
        Tool("claude-cli-cache", ("Claude Code Logs", "Claude Code Günlükleri"),
            ("Cached logs of the Claude command-line tool. Your conversations and settings are left alone.",
             "Claude komut satırı aracının önbelleğe alınmış günlükleri. Konuşmalarınıza ve ayarlarınıza dokunulmaz."),
            "L:claude-cli-nodejs/Cache") with { Brand = "anthropic", Glyph = "log" },
    ];

    static CacheRule VsCode(string key, string name, string folder, string? brand, string process) =>
        Tool(key, ($"{name} Compiled Data and Logs", $"{name} Derlenmiş Verileri ve Günlükleri"),
            ("Compiled editor data, downloaded extension installers and logs. Safe to clean; your extensions and settings stay.",
             "Derlenmiş düzenleyici verileri, indirilen uzantı kurulum dosyaları ve günlükler. Temizlemek güvenlidir; uzantılarınız ve ayarlarınız kalır."),
            $"R:{folder}/CachedData", $"R:{folder}/CachedExtensionVSIXs", $"R:{folder}/logs") with { Brand = brand, OwnerProcesses = [process] };
}
