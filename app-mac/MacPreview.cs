using System;
using System.Text.Json;
using System.Windows.Forms;

// What only the Mac previews share. The list of the previews is in app/PreviewList.cs, one of them in MacPreviewPane.cs.
// Not on a Mac: agents reading the preview, "stay signed in", and importing sign-ins.
partial class MainForm
{
    static bool PvIsName(PreviewUrlResult r)
    {
        return r.Kind == "http" && r.Cls == "listed" && PreviewUrl.HostClass(r.Host) == "name";
    }

    // For Settings and for a session without a preview.
    void PvIdleState(int session, int tab = 0)
    {
        PvPost(
            new
            {
                ev = "state",
                open = false,
                url = "",
            },
            session,
            tab
        );
    }

    // Messages of the page for parts that the Mac does not have. True when it was one.
    bool PvSystemOp(string op, int sid, JsonElement r)
    {
        if (op != "agent" && op != "keep" && op != "importPick" && op != "forget")
            return false;
        PvPost(new { ev = "notice", text = "This part of the preview is not in the Mac version yet" }, sid);
        return true;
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

    // The window calls this when it closes: nothing watches the disk any more.
    void PreviewShutdown()
    {
        foreach (var p in pvPanes.Values)
            p.PvWatch(null);
    }
}
