using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// The frameless window on Windows: the page draws the title bar, this file does borders, size and place, and dragging.
// Mac: app-mac/UiMac.cs.
partial class MainForm
{
    const int EdgePx = 5, // free strip around the page, so the mouse reaches the window
        GripPx = 6; // width of the zone where the mouse resizes

    const int WM_NCCALCSIZE = 0x83,
        WM_NCHITTEST = 0x84,
        WM_NCLBUTTONDOWN = 0xA1,
        SM_CXSIZEFRAME = 32,
        SM_CXPADDEDBORDER = 92,
        DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    const int HTCLIENT = 1,
        HTCAPTION = 2,
        HTLEFT = 10,
        HTRIGHT = 11,
        HTTOP = 12,
        HTTOPLEFT = 13,
        HTTOPRIGHT = 14,
        HTBOTTOM = 15,
        HTBOTTOMLEFT = 16,
        HTBOTTOMRIGHT = 17;

    [DllImport("dwmapi")]
    static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    [DllImport("user32")]
    static extern bool ReleaseCapture();

    [DllImport("user32")]
    static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    [DllImport("user32")]
    static extern int GetSystemMetrics(int i);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int L,
            T,
            R,
            B;
    }

    protected override void WndProc(ref Message m)
    {
        KeepTestWindowOff(ref m);
        if (WindowIconMessage(ref m))
            return;
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            // the page gets the whole window; when maximized Windows places the borders outside the screen, so they are cut off
            if (WindowState == FormWindowState.Maximized)
                CutBorders(m.LParam);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == WM_NCHITTEST && m.Result == (IntPtr)HTCLIENT && WindowState == FormWindowState.Normal)
        {
            long at = (long)m.LParam;
            m.Result = (IntPtr)EdgeAt(PointToClient(new Point((short)(at & 0xFFFF), (short)((at >> 16) & 0xFFFF))));
        }
    }

    static void CutBorders(IntPtr sizes) // NCCALCSIZE_PARAMS starts with the new rectangle of the window
    {
        var r = Marshal.PtrToStructure<RECT>(sizes);
        int border = GetSystemMetrics(SM_CXSIZEFRAME) + GetSystemMetrics(SM_CXPADDEDBORDER);
        r.L += border;
        r.T += border;
        r.R -= border;
        r.B -= border;
        Marshal.StructureToPtr(r, sizes, false);
    }

    int EdgeAt(Point p)
    {
        bool left = p.X < GripPx,
            right = p.X >= ClientSize.Width - GripPx;
        if (p.Y < GripPx)
            return left ? HTTOPLEFT
                : right ? HTTOPRIGHT
                : HTTOP;
        if (p.Y >= ClientSize.Height - GripPx)
            return left ? HTBOTTOMLEFT
                : right ? HTBOTTOMRIGHT
                : HTBOTTOM;
        return left ? HTLEFT
            : right ? HTRIGHT
            : HTCLIENT;
    }

    protected override void OnResize(EventArgs e)
    {
        Padding = WindowState == FormWindowState.Maximized ? Padding.Empty : new Padding(EdgePx);
        base.OnResize(e);
    }

    // system: the look follows the system; the border only needs to match what is shown
    void SetTitleBarDark(bool dark, bool system)
    {
        void Set()
        {
            int on = dark ? 1 : 0;
            DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        }
        try
        {
            if (IsHandleCreated)
                Set();
            else
                HandleCreated += (s, e) => Set();
        }
        catch { } // only the colour of the border
    }

    void SaveWindow()
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        WindowPlace.Save(b.X, b.Y, b.Width, b.Height, WindowState == FormWindowState.Maximized);
    }

    void RestoreWindow()
    {
        if (WindowPlace.Load(out bool max) is not { } place)
            return;
        foreach (var screen in Screen.AllScreens)
            if (screen.WorkingArea.IntersectsWith(place))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = place;
                if (max)
                    WindowState = FormWindowState.Maximized;
                return;
            }
    }

    // in the background or minimized: the browser engine shrinks its caches and unused pages go back to Windows
    void Idle(bool idle)
    {
        SetEngineMemory(idle ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal);
        if (idle)
            Program.Trim();
        PreviewIdle(idle);
    }

#if !MAC
    bool toldAway;

    // The browser engine of Windows does not learn by itself that its window was minimized; on the Mac it does
    void TellAway()
    {
        bool away = WindowState == FormWindowState.Minimized;
        if (away == toldAway || core == null)
            return;
        toldAway = away;
        PostNow(new { t = "windowAway", away });
    }
#endif

    void SetEngineMemory(CoreWebView2MemoryUsageTargetLevel level)
    {
        try
        {
            if (core != null)
                core.MemoryUsageTargetLevel = level;
        }
        catch { } // older engines do not know it
    }

    void DragWindow()
    {
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }

    void ToggleMax()
    {
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }
}
