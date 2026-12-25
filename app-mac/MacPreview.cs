using System;
using System.Windows.Forms;

// What only the Mac previews share. The list of the previews is in app/PreviewList.cs, one of them in MacPreviewPane.cs.
// Not on a Mac: saving passwords, and importing sign-ins from a file.
partial class MainForm
{
    static bool PvIsName(PreviewUrlResult r)
    {
        return r.Kind == "http" && r.Cls == "listed" && PreviewUrl.HostClass(r.Host) == "name";
    }

    void PvAllAsleep() { }

    // The window calls this when it gets or loses the focus or is minimised.
    void PreviewIdle(bool idle)
    {
        bool min = WindowState == FormWindowState.Minimized;
        if (min == pvMinHidden)
            return;
        pvMinHidden = min;
        foreach (var p in pvPanes.Values)
            p.PvPlace();
        PvSleepSome();
    }

    // The window calls this when it closes: nothing watches the disk any more, and the pictures go.
    void PreviewShutdown()
    {
        foreach (var p in pvPanes.Values)
            p.PvWatch(null);
        PvCleanShots(true);
    }
}
