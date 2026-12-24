using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The window and taskbar icon in the right size. Windows Forms sets one icon that Windows then stretches, so here the
// icon file with all sizes (web/assets/app.ico, also inside Chilli.exe) is loaded in the small and the big size for
// the DPI of the window. Windows Forms sends its own icon again and again; WndProc replaces it with these.
partial class MainForm
{
    [DllImport("user32", EntryPoint = "LoadImageW")]
    static extern IntPtr LoadImageRes(IntPtr inst, IntPtr name, uint type, int cx, int cy, uint flags);

    [DllImport("user32", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode)]
    static extern IntPtr LoadImageFile(IntPtr inst, string name, uint type, int cx, int cy, uint flags);

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string name);

    [DllImport("user32")]
    static extern bool DestroyIcon(IntPtr h);

    [DllImport("user32")]
    static extern uint GetDpiForWindow(IntPtr h);

    [DllImport("user32")]
    static extern int GetSystemMetricsForDpi(int index, uint dpi);

    const int WM_SETICON = 0x80,
        WM_DPICHANGED = 0x2E0,
        ICON_BIG = 1,
        SM_CXICON = 11,
        SM_CXSMICON = 49,
        AppIconId = 32512, // the icon of the program file
        DefaultDpi = 96;
    const uint IMAGE_ICON = 1,
        LR_LOADFROMFILE = 0x10;
    IntPtr iconSmall,
        iconBig;
    uint iconDpi;

    IntPtr LoadAppIcon(int size)
    {
        IntPtr h = IntPtr.Zero;
        try
        {
            h = LoadImageRes(GetModuleHandle(null), (IntPtr)AppIconId, IMAGE_ICON, size, size, 0);
        }
        catch { }
        if (h == IntPtr.Zero)
            try
            {
                string p = Path.Combine(webDir, "assets", "app.ico");
                if (File.Exists(p))
                    h = LoadImageFile(IntPtr.Zero, p, IMAGE_ICON, size, size, LR_LOADFROMFILE);
            }
            catch { }
        return h;
    }

    void LoadWindowIcons()
    {
        try
        {
            uint dpi = 0;
            try
            {
                dpi = GetDpiForWindow(Handle);
            }
            catch { }
            if (dpi == 0)
                dpi = DefaultDpi;
            if (dpi == iconDpi && iconSmall != IntPtr.Zero)
                return;
            int cs,
                cb;
            try
            {
                cs = GetSystemMetricsForDpi(SM_CXSMICON, dpi);
                cb = GetSystemMetricsForDpi(SM_CXICON, dpi);
            }
            catch
            {
                // before Windows 10 1607
                cs = GetSystemMetrics(SM_CXSMICON);
                cb = GetSystemMetrics(SM_CXICON);
            }
            IntPtr s = LoadAppIcon(cs),
                b = LoadAppIcon(cb);
            if (s == IntPtr.Zero || b == IntPtr.Zero)
            {
                // keep the icon of Windows Forms rather than only one of the two
                if (s != IntPtr.Zero)
                    DestroyIcon(s);
                if (b != IntPtr.Zero)
                    DestroyIcon(b);
                return;
            }
            IntPtr os = iconSmall,
                ob = iconBig;
            iconSmall = s;
            iconBig = b;
            iconDpi = dpi;
            SendMessage(Handle, WM_SETICON, IntPtr.Zero, s);
            SendMessage(Handle, WM_SETICON, (IntPtr)ICON_BIG, b);
            if (os != IntPtr.Zero)
                DestroyIcon(os);
            if (ob != IntPtr.Zero)
                DestroyIcon(ob);
        }
        catch { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        iconDpi = 0;
        // a new handle starts with the icons of Windows Forms again
        LoadWindowIcons();
    }

    // Called first in WndProc. True = the message is done.
    bool WindowIconMessage(ref Message m)
    {
        if (m.Msg == WM_SETICON && iconSmall != IntPtr.Zero)
            m.LParam = m.WParam == (IntPtr)ICON_BIG ? iconBig : iconSmall;
        else if (m.Msg == WM_DPICHANGED)
        {
            base.WndProc(ref m);
            LoadWindowIcons();
            return true;
        }
        return false;
    }
}
