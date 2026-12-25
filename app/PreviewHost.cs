using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// What only the Windows previews share: the switch for agents, the engine, the shortcuts, the pictures. The list of the
// previews is in app/PreviewList.cs, one of them in app/PreviewPane.cs, what agents may do in app/PreviewAgent.cs.
partial class MainForm
{
    const int MaxOwnerDirs = 50;
    CoreWebView2Environment pvSepEnv; // only when config.json has "preview.engine": "separate"
    readonly PreviewYes pvYes = new PreviewYes(); // only a click of the user in Chilli's page changes it

    // websites that agents use: does the name stand for the internet?
    readonly Dictionary<string, KeyValuePair<bool, DateTime>> pvPublic = new Dictionary<string, KeyValuePair<bool, DateTime>>(
        StringComparer.OrdinalIgnoreCase
    );
    readonly Dictionary<string, KeyValuePair<bool, DateTime>> pvDns = new Dictionary<string, KeyValuePair<bool, DateTime>>(
        StringComparer.OrdinalIgnoreCase
    );
    readonly PreviewOrigins pvOrigins = new PreviewOrigins();
    readonly Dictionary<int, List<string>> pvOwnerDirs = new Dictionary<int, List<string>>(); // by session: folders from which the user opened a page

    // Read once when the window starts: a program that changes config.json later does not open the door for itself.
    void PvAgentStart()
    {
        pvYes.Start = CfgBool("preview.allowAgent", false);
        pvYes.Always = PreviewAlways.Read(PvAlwaysPath);
        PvStartPipe();
    }

    static string PvAlwaysPath => Path.Combine(Profile.RoamingDir, "preview-agent.json");

    // The user clicked "Always allow", or took it back. session: where that was, its own choice ends with it.
    void PvAgentAlways(int session, bool on, JsonElement r)
    {
        if (!PreviewAlways.Write(PvAlwaysPath, on))
        {
            PostToast(
                on ? "This could not be saved, so nothing was allowed" : "Off now, but this could not be saved: check it after a restart"
            );
            if (on)
                return;
        }
        pvYes.Always = on;
        if (on && session > 0)
            pvYes.Forget(session);
        PvAudit("switch", (on ? "on" : "off") + ", the whole browser in every session (owner)");
        var all = new HashSet<int> { session, pvOnScreen };
        foreach (var x in pvPanes.Keys)
            all.Add(x.Session);
        foreach (int s in all)
            if (s > 0)
                PvAgentAllTabs(s);
        if (session <= 0)
            PvIdleState(0); // the start page and Settings show the switch without a session
        if (on)
            PvAgentSignedYes(session, r);
    }

    // The same yes for the signed-in page that the question named: that tab, in the state it had then (gen).
    void PvAgentSignedYes(int session, JsonElement r)
    {
        if (session <= 0 || !r.TryGetProperty("gen", out var g) || g.ValueKind != JsonValueKind.Number || !g.TryGetInt32(out int gen))
            return;
        if (!r.TryGetProperty("tab", out var t) || t.ValueKind != JsonValueKind.Number || !t.TryGetInt32(out int tab) || tab <= 0)
            return;
        var p = PvPane(session, tab);
        if (p == null || !p.PvSignedIn)
            return;
        p.PvAgentChanged(true, true, gen);
        if (p.PvAgentAllowed)
            PvAudit("switch", "on, the signed-in page of session " + session + " (owner)");
    }

    List<string> PvOwnerDirs(int session)
    {
        if (!pvOwnerDirs.TryGetValue(session, out var list))
            pvOwnerDirs[session] = list = new List<string>();
        return list;
    }

    void PvStateAll()
    {
        foreach (var p in pvPanes.Values)
            p.PvState();
        if (pvPanes.Count == 0)
            PvIdleState(0);
    }

    // For Settings and for a session without a preview.
    void PvIdleState(int session, int tab = 0)
    {
        PvPost(
            new
            {
                ev = "state",
                open = false,
                keep = PvKeep,
                signed = PvKeep,
                busy = pvKeepBusy,
                passwords = PvPasswords,
                agent = pvYes.Sees(session) && !PvKeep,
                agentWeb = pvYes.Web(session),
                agentAlways = pvYes.Always,
                agentPaused = pvYes.Sees(session) && PvKeep,
                url = "",
            },
            session,
            tab
        );
    }

    // Messages of the page that only this system knows. True when it was one.
    bool PvSystemOp(string op, int sid, JsonElement r)
    {
        bool on = r.TryGetProperty("on", out var v) && v.ValueKind == JsonValueKind.True;
        switch (op)
        {
            case "keep":
                PvKeepSet(on);
                return true;
            case "importPick":
                PvImportPick();
                return true;
            case "importCancel":
                pvImport = null;
                return true;
            case "importReveal":
                PvImportReveal();
                return true;
            case "forget":
                PvForget(sid);
                return true;
            case "agent":
                PvAgentSet(sid, on, r.TryGetProperty("act", out var a) && a.ValueKind == JsonValueKind.True, r);
                return true;
            case "agentAlways":
                PvAgentAlways(sid, on, r);
                return true;
            case "agentTab":
                PvTabsAnswer(sid, r);
                return true;
            case "secret": // a new incognito tab
                if (sid > 0 && r.TryGetProperty("tab", out var st) && st.TryGetInt32(out int secret) && secret > 0)
                    PvPaneOrNew(sid, secret).PvMakeSecret("", false);
                return true;
            case "later": // a tab that was open when the window closed
                if (
                    sid > 0
                    && r.TryGetProperty("tab", out var lt)
                    && lt.TryGetInt32(out int later)
                    && later > 0
                    && PvPane(sid, later) == null
                )
                    PvPaneOrNew(sid, later)
                        .PvLater(
                            r.TryGetProperty("url", out var lu) && lu.ValueKind == JsonValueKind.String ? lu.GetString() : "",
                            r.TryGetProperty("web", out var lw) && lw.ValueKind == JsonValueKind.True
                        );
                return true;
            case "passwords":
                PvPasswordsSet(on);
                return true;
            case "gone":
                pvYes.Forget(sid);
                pvOwnerDirs.Remove(sid);
                return false;
        }
        return false;
    }

    // No preview is awake any more.
    void PvAllAsleep()
    {
        pvSepEnv = null; // its browser process ends once nothing uses it
    }

    // The user clicked the switch in the preview of a session. It counts for that session only. In a signed-in preview the yes
    // ends with the preview and counts only for the state that the question was about (gen).
    void PvAgentSet(int session, bool on, bool act, JsonElement r)
    {
        if (session <= 0)
            return;
        int gen = r.TryGetProperty("gen", out var g) && g.ValueKind == JsonValueKind.Number && g.TryGetInt32(out int x) ? x : -1;
        bool web = on && act && r.TryGetProperty("web", out var w) && w.ValueKind == JsonValueKind.True;
        var p = PvPane(session);
        // the whole browser does not include a preview of this PC that is signed in: that one keeps its own switch
        if (web)
        {
            pvYes.Set(session, true, true, true);
            PvAudit("switch", "on, the whole browser session " + session + " (owner)");
            PvAgentAllTabs(session);
            PvAgentSignedYes(session, r);
            return;
        }
        if (!on || !(p?.PvSignedIn ?? PvKeep))
            pvYes.Set(session, on, on && act);
        PvAudit("switch", (on ? (act ? "on, may act" : "on") : "off") + " session " + session + " (owner)");
        if (p == null)
            PvIdleState(session);
        else
            p.PvAgentChanged(on, on && act, gen);
        PvAgentAllTabs(session, p);
    }

    // The other tabs of the session show and follow the switch too.
    void PvAgentAllTabs(int session, PreviewPane but = null)
    {
        if (PvPane(session) == null)
            PvIdleState(session, PvTab(session));
        foreach (var x in pvPanes)
            if (x.Key.Session == session && x.Value != but)
                x.Value.PvAgentYesChanged(pvYes.Sees(session));
    }

    string PvEngineFlags()
    {
        return "--enable-low-end-device-mode --renderer-process-limit=1 --disable-features=msWebOOUI,msPdfOOUI,msSmartScreenProtection"
            + (CfgBool("engine.gpu", false) ? "" : " --disable-gpu");
    }

    // The key combination in the words of the page's key map, or null when it stays with the preview.
    static string PvCombo(KeyEventArgs e)
    {
        var k = e.KeyCode;
        string name = null;
        if (k >= Keys.A && k <= Keys.Z)
            name = ((char)('a' + (k - Keys.A))).ToString();
        else if (k >= Keys.D0 && k <= Keys.D9)
            name = ((char)('0' + (k - Keys.D0))).ToString();
        else if (k >= Keys.F1 && k <= Keys.F24)
            name = "f" + (1 + (k - Keys.F1));
        else if (k == Keys.Tab)
            name = "tab";
        else if (k == Keys.Oemcomma)
            name = ",";
        else if (k == Keys.OemMinus)
            name = "-";
        else if (k == Keys.Oemplus)
            name = "=";
        else if (k == Keys.Oem5)
            name = "\\";
        else if (k == Keys.Left)
            name = "arrowleft";
        else if (k == Keys.Right)
            name = "arrowright";
        else if (k == Keys.Up)
            name = "arrowup";
        else if (k == Keys.Down)
            name = "arrowdown";
        if (name == null)
            return null;
        bool fkey = name.Length > 1 && name[0] == 'f' && char.IsDigit(name[1]);
        if (e.Control && !e.Alt && !e.Shift && PvBarKeys.Contains("ctrl+" + name))
            return "ctrl+" + name;
        // Ctrl and another letter stays with the preview: copy, paste, undo, select all.
        if (
            !(
                e.Alt
                || (e.Control && e.Shift)
                || (e.Control && (name == "tab" || name == "," || name == "\\"))
                || (fkey && !e.Control && !e.Alt)
            )
        )
            return null;
        if (name == "f5" || name == "f12")
            return null; // reload and the developer tools
        var m = new List<string>();
        if (e.Control)
            m.Add("ctrl");
        if (e.Alt)
            m.Add("alt");
        if (e.Shift)
            m.Add("shift");
        m.Add(name);
        return string.Join("+", m);
    }

    // Without "Stay signed in" two sessions never share cookies. The tabs of one do, like in every browser, but never a website with
    // a page of this PC; a tab with imported sign-ins and an incognito one stay alone.
    string PvPrivateProfile(PreviewPane x, out bool shared)
    {
        var with = pvPanes.Values.FirstOrDefault(p => p != x && p.SharesWith(x));
        shared = with != null;
        if (shared)
            return with.ProfileName;
        for (int i = 1; ; i++)
        {
            string name = i == 1 ? "preview" : "preview" + i;
            if (!pvPanes.Values.Any(p => p.ProfileName == name))
                return name;
        }
    }

    // The window calls this when the window gets or loses the focus or is minimised.
    void PreviewIdle(bool idle)
    {
        bool min = WindowState == FormWindowState.Minimized;
        bool changed = min != pvMinHidden;
        pvMinHidden = min;
        foreach (var p in pvPanes.Values)
            if (changed)
                p.PvApplyBounds();
            else
                p.PvMemoryLevel();
    }

    // The window calls this when the window closes. No picture stays behind.
    void PreviewShutdown()
    {
        foreach (var p in pvPanes.Values)
            p.PvWatch(null);
        PvCleanShots(true);
        PvCleanPicks();
    }

    static string PvShotsPath => Path.Combine(Profile.LocalDir, "preview-shots");

    static void PvCleanShots(bool all)
    {
        const int maxShots = 60,
            shotMinutes = 10;
        CleanShots(PvShotsPath, all ? 0 : maxShots, shotMinutes, "*"); // also PDFs, videos and downloads of agents
    }
}
