using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Hidden test windows, the default for every test profile (TestWindowRule.cs). The window starts off-screen and stays
// there, is never activated, has no taskbar button, tray icon or dialog, and opens no other program, so a test
// disturbs nobody. CHILLI_TEST_VISIBLE=1 = a normal window.
partial class MainForm
{
    static readonly bool TestHidden = TestWindowRule.Hidden(
        Profile.Name,
        Profile.RoamingDir,
        Environment.GetEnvironmentVariable("CHILLI_TEST_VISIBLE"),
        Environment.GetEnvironmentVariable("CHILLI_TEST_HIDDEN")
    );
    protected override bool ShowWithoutActivation => TestHidden || base.ShowWithoutActivation;
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            if (TestHidden)
                p.ExStyle = (p.ExStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW;
            return p;
        }
    }

    void PlaceTestWindow()
    {
        if (TestHidden)
        {
            WindowState = FormWindowState.Normal;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(TestWindowRule.FarX, 0);
        }
    }

    const int WS_EX_TOOLWINDOW = 0x80,
        WS_EX_NOACTIVATE = 0x08000000,
        WS_EX_APPWINDOW = 0x40000,
        WM_WINDOWPOSCHANGING = 0x46;
    const uint SWP_NOACTIVATE = 0x10;
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1),
        HWND_BOTTOM = new IntPtr(1);

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS
    {
        public IntPtr hwnd,
            after;
        public int x,
            y,
            cx,
            cy;
        public uint flags;
    }

    // Size changes pass; a place on a screen, "on top" and "activate" do not.
    static void KeepTestWindowOff(ref Message m)
    {
        if (!TestHidden || m.Msg != WM_WINDOWPOSCHANGING || m.LParam == IntPtr.Zero)
            return;
        var p = Marshal.PtrToStructure<WINDOWPOS>(m.LParam);
        p.x = TestWindowRule.KeepOff(p.x, p.cx, SystemInformation.VirtualScreen.Left);
        p.flags |= SWP_NOACTIVATE;
        if (p.after == HWND_TOPMOST)
            p.after = HWND_BOTTOM;
        Marshal.StructureToPtr(p, m.LParam, false);
    }

    // The window is off-screen, but it must keep drawing.
    static string TestFlags(string flags)
    {
        const string f = "--disable-backgrounding-occluded-windows";
        return TestHidden && !flags.Contains(f) ? flags + " " + f : flags;
    }

    // Everything that would show something outside this window goes through ShellOpen and AskDialog.
    static void ShellOpen(ProcessStartInfo p)
    {
        if (TestHidden)
            return;
        string f = ProgPath.ForShell(p.FileName);
        if (f == null)
            // a name is looked up in the folders of Windows and PATH only
            return;
        p.FileName = f;
        if (p.WorkingDirectory.Length == 0)
            p.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Process.Start(p);
    }

    void SayPageStuck()
    {
        if (!TestHidden)
            MessageBox.Show(this, PageStuck, "Chilli");
    }

    DialogResult AskDialog(CommonDialog d)
    {
        return TestHidden ? DialogResult.Cancel : d.ShowDialog(this);
    }

    DialogResult AskReplace(string text)
    {
        return TestHidden
            ? DialogResult.No
            : MessageBox.Show(this, text, "Chilli", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
    }
}
