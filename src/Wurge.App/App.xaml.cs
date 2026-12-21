using System.IO;
using System.Windows;
using System.Windows.Threading;
using Wurge.Core;

namespace Wurge.App;

public partial class App : Application
{
    Mutex? only;
    EventWaitHandle? show;
    Tray? tray;
    MainWindow? window;
    bool quitting;

    public Engine Engine { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // --tray: start hidden (sign-in). --data <folder>: keep settings and history somewhere else.
        var data = e.Args.SkipWhile(a => a != "--data").Skip(1).FirstOrDefault();
        var name = "Wurge-main";
        if (data is not null) name = "Wurge-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(data).ToLowerInvariant())))[..16];
        only = new Mutex(true, name, out var first);
        show = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-show");
        if (!first) { show.Set(); Shutdown(); return; }
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, -1, false);

        DispatcherUnhandledException += (_, x) => { Log(x.Exception); x.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, x) => { Log(x.Exception); x.SetObserved(); };

        DataFolder = data is null ? Engine.DefaultDataFolder : Path.GetFullPath(data);
        Engine = new Engine(DataFolder);
        tray = new Tray(this);
        if (!e.Args.Contains("--tray") || !Engine.Settings.KeepInTray) ShowWindow();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        timer.Tick += async (_, _) => await RunSchedule();
        timer.Start();
    }

    public string DataFolder { get; private set; } = "";

    async Task RunSchedule()
    {
        try
        {
            if (await Engine.RunScheduleIfDueAsync() is not { } report) return;
            window?.PushStatus();
            if (report.BytesMoved > 0) tray?.Notify(report);
        }
        catch (Exception x) { Log(x); }
    }

    public void ShowWindow()
    {
        if (quitting) return;
        if (window is null)
        {
            window = new MainWindow(this);
            window.Closed += (_, _) => window = null;
        }
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>The red button: stay in the tray or leave, as set in Settings.</summary>
    public void CloseWindow()
    {
        if (Engine.Settings.KeepInTray) window?.Hide(); else Quit();
    }

    /// <summary>A clean or an uninstall that is under way finishes first.</summary>
    public async void Quit()
    {
        if (quitting) return;
        quitting = true;
        Engine.Stop();
        window?.Hide();
        while (Engine.IsCleaning) await Task.Delay(200);
        tray?.Dispose();
        Shutdown();
    }

    public void Log(Exception x)
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            var file = Path.Combine(DataFolder, "errors.log");
            if (File.Exists(file) && new FileInfo(file).Length > 500_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:s} {x}\n\n");
        }
        catch { }
    }
}
