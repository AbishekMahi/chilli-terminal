using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Windows notifications (they need an icon in the tray), the flashing taskbar button, and bringing the window to the front.
// Mac: app-mac/UiMac.cs.
partial class MainForm
{
    const int BalloonMs = 7000,
        MaxTitle = 60,
        MaxNote = 200,
        FlashTimes = 3;
    const uint FLASHW_TRAY = 2,
        FLASHW_TIMERNOFG = 12; // until the window comes to the front

    [DllImport("user32")]
    static extern bool SetForegroundWindow(IntPtr h);

    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32")]
    static extern bool FlashWindowEx(ref FLASHWINFO f);

    NotifyIcon tray;
    int trayTab = -1; // the tab the last notification was about

    // drawn for the small size; the icon of the program, made smaller, is the second choice
    Icon TrayIcon()
    {
        try
        {
            string file = Path.Combine(webDir, "assets", "chilli-tray.ico");
            return File.Exists(file) ? new Icon(file, SystemInformation.SmallIconSize) : null;
        }
        catch
        {
            return null;
        }
    }

    NotifyIcon MakeTray()
    {
        var icon = new NotifyIcon
        {
            Icon = TrayIcon() ?? Icon ?? SystemIcons.Application,
            Text = "Chilli",
            Visible = true,
        };
        icon.BalloonTipClicked += (s, e) =>
        {
            Reveal();
            PostNow(new { t = "focusTab", id = trayTab });
        };
        icon.Click += (s, e) => Reveal();
        return icon;
    }

    void RemoveTray()
    {
        try
        {
            if (tray == null)
                return;
            tray.Visible = false; // else Windows shows it until the mouse passes over it
            tray.Dispose();
        }
        catch { }
    }

    void Toast(string title, string text, int id)
    {
        if (TestHidden)
            return;
        try
        {
            tray ??= MakeTray();
            trayTab = id;
            text = TextClean.Clean(text, 800);
            tray.BalloonTipTitle = TextClean.Clip(TextClean.Clean(title, 240), MaxTitle);
            tray.BalloonTipText = TextClean.Clip(string.IsNullOrWhiteSpace(text) ? "Open Chilli to see it" : text, MaxNote);
            tray.ShowBalloonTip(BalloonMs);
        }
        catch { }
    }

    void Reveal()
    {
        if (TestHidden)
            return;
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Show();
        Activate();
        SetForegroundWindow(Handle);
        TopMost = true; // Windows may refuse the call above; this brings the window up without the focus
        TopMost = false;
    }

    void Flash()
    {
        if (ActiveForm != null || TestHidden)
            return;
        var f = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = Handle,
            dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG,
            uCount = FlashTimes,
        };
        FlashWindowEx(ref f);
    }
}
