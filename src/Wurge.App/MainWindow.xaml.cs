using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Wurge.Core;
using Wurge.Core.Models;
using Wurge.Core.Util;

namespace Wurge.App;

/// <summary>Hosts the interface and answers its calls. The page can only ask for the methods listed in <see cref="Answer"/>.</summary>
public partial class MainWindow : Window
{
    const string Origin = "https://wurge.local/";
    readonly App app;
    Engine Engine => app.Engine;
    double normalHeight = 700, normalTop;

    public MainWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        Look();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var round = 2; DwmSetWindowAttribute(handle, 33, ref round, 4);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        };
        Loaded += async (_, _) => { try { await Start(); } catch (Exception x) { app.Log(x); NoWebView(x); } };
        Activated += (_, _) => Send("focus", new { active = true });
        Deactivated += (_, _) => Send("focus", new { active = false });
        IsVisibleChanged += (_, _) => { if (IsVisible) PushStatus(); };
        Closing += (_, e) => { if (Engine.Settings.KeepInTray) { e.Cancel = true; Hide(); } else { e.Cancel = true; app.Quit(); } };
        Engine.Event += OnEngine;
        SystemEvents.UserPreferenceChanged += OnPreference;
        Closed += (_, _) => { Engine.Event -= OnEngine; SystemEvents.UserPreferenceChanged -= OnPreference; };
    }

    bool Dark => Engine.Settings.Theme switch { "dark" => true, "light" => false, _ => Shell.SystemDark };

    void Look()
    {
        var c = Dark ? Color.FromRgb(0x17, 0x16, 0x15) : Color.FromRgb(0xF6, 0xF5, 0xF3);
        Root.Background = Background = new SolidColorBrush(c);
        Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
    }

    async Task Start()
    {
        var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(app.DataFolder, "webview"));
        await Web.EnsureCoreWebView2Async(environment);
        var web = Web.CoreWebView2;
        var s = web.Settings;
        s.IsNonClientRegionSupportEnabled = true;
        s.AreBrowserAcceleratorKeysEnabled = s.IsStatusBarEnabled = s.IsZoomControlEnabled = s.IsPinchZoomEnabled = false;
        s.IsGeneralAutofillEnabled = s.IsPasswordAutosaveEnabled = s.AreHostObjectsAllowed = s.AreDefaultScriptDialogsEnabled = false;
#if !DEBUG
        s.AreDevToolsEnabled = false;
#endif
        web.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
        web.WebResourceRequested += Serve;
        web.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin, StringComparison.Ordinal);
        web.NewWindowRequested += (_, e) => e.Handled = true;
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.ProcessFailed += (_, e) => { if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) web.Reload(); };
        web.WebMessageReceived += OnMessage;
        web.Navigate(Origin + "index.html");
    }

    void NoWebView(Exception x)
    {
        var tr = Engine.Lang == "tr";
        MessageBox.Show(this, (tr ? "Arayüz açılamadı. Microsoft Edge WebView2 Runtime yüklü olmalı (Windows 11'de hazır gelir).\n\n" : "The interface couldn't start. It needs the Microsoft Edge WebView2 Runtime (part of Windows 11).\n\n") + x.Message, "Wurge");
    }

    // ---- Files for the page ------------------------------------------------

    async void Serve(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var web = Web.CoreWebView2;
        using var deferral = e.GetDeferral();
        try
        {
            var uri = new Uri(e.Request.Uri);
            var name = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
            Stream? body; string type;
            if (name == "icon")
            {
                var path = Uri.UnescapeDataString(uri.Query["?path=".Length..]);
                var png = await Task.Run(() => Shell.Icon(path));
                body = png is null ? null : new MemoryStream(png); type = "image/png";
            }
            else
            {
                body = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui/" + name);
                type = Path.GetExtension(name) switch { ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8", ".png" => "image/png", ".ttf" => "font/ttf", _ => "text/plain" };
            }
            e.Response = body is null ? web.Environment.CreateWebResourceResponse(null, 404, "Not Found", "")
                : web.Environment.CreateWebResourceResponse(body, 200, "OK", $"Content-Type: {type}\r\nX-Content-Type-Options: nosniff");
        }
        catch (Exception x) { app.Log(x); }
    }

    // ---- Bridge ------------------------------------------------------------

    void OnEngine(string name, object? data) => Dispatcher.BeginInvoke(() => Send(name, data));

    void OnPreference(object? s, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(() => { Look(); Send("theme", new { dark = Shell.SystemDark }); });

    void Send(string name, object? data) => Post(new { @event = name, data });

    void Post(object message)
    {
        if (Web?.CoreWebView2 is { } web) web.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json.Options));
    }

    public async void PushStatus() { try { Send("status", await Status()); } catch (Exception x) { app.Log(x); } }

    async Task<object> Status()
    {
        var (disk, bin) = await Task.Run(() => (Engine.Disk(), Engine.BinBytes()));
        return new { disk, drives = Drives.Local(), systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)), binBytes = bin, history = Engine.History.Entries, lifetimeBytes = Engine.History.LifetimeBytes, nextClean = Engine.NextAutoClean() };
    }

    async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(Origin, StringComparison.Ordinal)) return;
        var id = 0;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            id = doc.RootElement.GetProperty("id").GetInt32();
            var result = await Answer(doc.RootElement.GetProperty("method").GetString()!, doc.RootElement.GetProperty("args").Clone());
            Post(new { id, result });
        }
        catch (Exception x) { app.Log(x); Post(new { id, error = x.Message }); }
    }

    static List<string> Strings(JsonElement a, string name) => [.. a.GetProperty(name).EnumerateArray().Select(x => x.GetString()!)];

    async Task<object?> Answer(string method, JsonElement a)
    {
        switch (method)
        {
            case "init":
                var steps = Enum.GetValues<ScanStep>().Select(Engine.StateOf).OfType<StepUpdate>().ToDictionary(s => s.Step.ToString());
                var status = JsonSerializer.SerializeToNode(await Status(), Json.Options)!.AsObject();
                status["settings"] = JsonSerializer.SerializeToNode(Engine.Settings, Json.Options);
                status["steps"] = JsonSerializer.SerializeToNode(steps, Json.Options);
                status["lang"] = Engine.Lang;
                status["systemDark"] = Shell.SystemDark;
                status["version"] = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
                status["openCode"] = Engine.OpenCode.Executable is not null;
                return status;
            case "setSettings":
                var before = Engine.Settings;
                var now = Engine.Patch(a);
                if (now.LaunchAtLogin != before.LaunchAtLogin) Shell.LaunchAtSignIn(now.LaunchAtLogin);
                Look();
                if (now.Drive != before.Drive) PushStatus();
                return new { settings = now, lang = Engine.Lang, nextClean = Engine.NextAutoClean() };
            case "scan":
                await Engine.ScanAsync([.. Strings(a, "steps").Select(Enum.Parse<ScanStep>)]);
                PushStatus();
                return null;
            case "stop": Engine.Stop(); return null;
            case "inUse": return Engine.InUse(Strings(a, "ids"));
            case "clean":
                var report = await Engine.CleanAsync(Strings(a, "ids"), a.GetProperty("source").GetString()!,
                    a.TryGetProperty("permanent", out var p) && p.ValueKind == JsonValueKind.True);
                return new { report, status = await Status() };
            case "uninstallPlan": return await Engine.PlanUninstallAsync(Strings(a, "ids"));
            case "uninstall":
                var removed = await Engine.UninstallAsync(a.GetProperty("id").GetString()!, Strings(a, "leftovers"));
                return new { report = removed, status = await Status() };
            case "removeTools":
                var results = await Engine.RemoveToolsAsync(Strings(a, "ids"));
                return new { results = results.Select(r => new { name = r.Name, ok = r.Ok, output = r.Output }), status = await Status() };
            case "clearHistory": Engine.ClearHistory(); return await Status();
            case "aiModels": return await Engine.OpenCode.ModelsAsync(default);
            case "reveal": Shell.Reveal(a.GetProperty("path").GetString()!); return null;
            case "copy": Clipboard.SetText(a.GetProperty("text").GetString()!); return null;
            case "openBin": Shell.OpenBin(); return null;
            case "openUrl": Shell.OpenLink(a.GetProperty("url").GetString()!); return null;
            case "pickFolder":
                var dialog = new OpenFolderDialog();
                return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
            case "window": Act(a.GetProperty("action").GetString()!); return null;
            default: throw new InvalidOperationException("Unknown call: " + method);
        }
    }

    // ---- Window ------------------------------------------------------------

    void Act(string action)
    {
        switch (action)
        {
            case "close": app.CloseWindow(); break;
            case "min": WindowState = WindowState.Minimized; break;
            // Like Purge, the window has one width: zoom only makes it as tall as the screen.
            case "max":
                var area = SystemParameters.WorkArea;
                if (Height >= area.Height - 1) { Height = normalHeight; Top = normalTop; }
                else { normalHeight = Height; normalTop = Top; Top = area.Top; Height = area.Height; }
                break;
            case "top" or "bottom":
                ReleaseCapture();
                SendMessageW(new WindowInteropHelper(this).Handle, 0xA1, action == "top" ? 12 : 15, 0);
                break;
        }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern nint SendMessageW(nint window, int message, nint w, nint l);
}
