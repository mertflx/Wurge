using System.Drawing;
using System.Reflection;
using Wurge.Core.Models;
using Forms = System.Windows.Forms;

namespace Wurge.App;

sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon icon;
    readonly App app;
    bool Tr => app.Engine.Lang == "tr";

    public Tray(App app)
    {
        this.app = app;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("wurge.ico")!;
        icon = new Forms.NotifyIcon { Icon = new Icon(stream, Forms.SystemInformation.SmallIconSize), Text = "Wurge", Visible = true, ContextMenuStrip = new() };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) app.ShowWindow(); };
        icon.BalloonTipClicked += (_, _) => app.ShowWindow();
        icon.ContextMenuStrip.Opening += (_, e) => { Fill(); e.Cancel = false; };
        Fill();
    }

    void Fill()
    {
        var menu = icon.ContextMenuStrip!.Items;
        menu.Clear();
        var disk = app.Engine.Disk();
        menu.Add(new Forms.ToolStripMenuItem((Tr ? "Boş alan: " : "Free: ") + Size(disk.Free)) { Enabled = false });
        if (app.Engine.NextAutoClean() is { } next)
            menu.Add(new Forms.ToolStripMenuItem((Tr ? "Sıradaki temizlik: " : "Next clean: ") + next.ToString("d MMMM", new System.Globalization.CultureInfo(Tr ? "tr" : "en"))) { Enabled = false });
        menu.Add(new Forms.ToolStripSeparator());
        menu.Add(Tr ? "Wurge'ü Aç" : "Open Wurge", null, (_, _) => app.ShowWindow());
        menu.Add(Tr ? "Geri Dönüşüm Kutusu'nu Aç" : "Open the Recycle Bin", null, (_, _) => Shell.OpenBin());
        menu.Add(new Forms.ToolStripSeparator());
        menu.Add(Tr ? "Wurge'den Çık" : "Quit Wurge", null, (_, _) => app.Quit());
    }

    public void Notify(CleanReport r) => icon.ShowBalloonTip(6000, "Wurge",
        Tr ? $"Otomatik temizlik {Size(r.BytesMoved)} Geri Dönüşüm Kutusu'na taşıdı." : $"Automatic clean moved {Size(r.BytesMoved)} to the Recycle Bin.", Forms.ToolTipIcon.None);

    string Size(long b)
    {
        var c = new System.Globalization.CultureInfo(Tr ? "tr" : "en");
        return b >= 1e9 ? (b / 1e9).ToString("0.#", c) + " GB" : (b / 1e6).ToString("0.#", c) + " MB";
    }

    public void Dispose() { icon.Visible = false; icon.Dispose(); }
}
