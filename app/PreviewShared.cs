using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// What the previews of both systems share besides their list: who allowed agents what, which address may be opened, tabs of the
// last time, and the small helpers of the agent calls. The web view itself is in app/PreviewPane.cs on Windows and in
// app-mac/MacPreviewPane.cs on a Mac.
partial class MainForm
{
    const int MaxOwnerDirs = 50;

    readonly PreviewYes pvYes = new PreviewYes(); // only a click of the user in Chilli's page changes it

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

    // May pages of this PC load files from other sites, as in any browser? Yes, until the user blocks it.
    static string PvSitesPath => Path.Combine(Profile.RoamingDir, "preview-sites-blocked.json");
    bool? pvSites;
    bool PvSites => pvSites ??= !PreviewAlways.Read(PvSitesPath);

    void PvSitesSet(bool on)
    {
        if (!PreviewAlways.Write(PvSitesPath, !on))
        {
            PostToast("This could not be saved, so nothing was changed");
            return;
        }
        pvSites = on;
        foreach (var p in pvPanes.Values)
            p.PvSitesNow();
        PvStateAll();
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
                external = PvSites,
                url = "",
            },
            session,
            tab
        );
    }

    // Messages of the page about sign-ins, agents and special tabs. True when it was one.
    bool PvSystemOp(string op, int sid, JsonElement r)
    {
        bool on = r.TryGetProperty("on", out var v) && v.ValueKind == JsonValueKind.True;
        switch (op)
        {
            case "keep":
                PvKeepSet(on);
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
            case "sites":
                PvSitesSet(on);
                return true;
            case "agentTab":
                PvTabsAnswer(sid, r);
                return true;
            case "agentHold":
                PvHoldSet(sid, on, r.TryGetProperty("done", out var hd) && hd.ValueKind == JsonValueKind.True);
                return true;
            case "agentRisk":
                if (r.TryGetProperty("id", out var ri) && ri.TryGetInt32(out int risk))
                    PvRiskAnswer(sid, risk, r.TryGetProperty("what", out var rw) && rw.ValueKind == JsonValueKind.String ? rw.GetString() : "");
                return true;
            case "agentFill":
                PvFill(sid, r.TryGetProperty("item", out var fi) && fi.ValueKind == JsonValueKind.String ? fi.GetString() : "");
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
            case "gone":
                pvYes.Forget(sid);
                PvHoldForget(sid);
                pvOwnerDirs.Remove(sid);
                return false;
            default:
                return PvOwnOp(op, on);
        }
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

    static string PvShotsPath => Path.Combine(Profile.LocalDir, "preview-shots");

    static void PvCleanShots(bool all)
    {
        const int maxShots = 60,
            shotMinutes = 10;
        CleanShots(PvShotsPath, all ? 0 : maxShots, shotMinutes, "*"); // also PDFs, videos and downloads of agents
    }

    bool pvKeepBusy;

    // Closes these previews and remembers their addresses. Returns when their engine has let go of the sign-ins.
    async Task PvEndAll(List<PreviewPane> panes)
    {
        var starting = panes.Select(p => p.PvEndKeepingAddress()).ToArray();
        try
        {
            await Task.WhenAll(starting);
            await pvKeepClosing;
        }
        catch { } // a preview that could not start has nothing to save
    }

    void PvKeepDone(string done, string why)
    {
        pvKeepOn = null;
        pvKeepBusy = false;
        foreach (var p in pvPanes.Values)
            p.PvSignChanged();
        PvStateAll();
        PvPost(
            new
            {
                ev = "signins",
                done,
                ok = why.Length == 0,
                why,
            }
        );
        // The others open again when they are shown.
        PvPane(pvOnScreen)?.PvWakeUp();
    }

    sealed partial class PreviewPane
    {
        const int ShotMinutes = 10,
            MaxShotHeight = 10000,
            MaxTextBytes = 200 * 1024,
            SessionCookieDays = 30,
            KeepDelayMs = 700;

        // A signed-in preview needs a yes of its own (app/PreviewSignin.cs).
        public bool PvAgentAllowed =>
            pvWeb ? PvWebSafe && f.pvYes.Web(Session)
            : PvSignedIn ? pvSignOk
            : f.pvYes.Sees(Session);

        bool PvAgentMayAct =>
            pvWeb ? f.pvYes.Web(Session)
            : PvSignedIn ? pvSignOk && pvSignAct
            : f.pvYes.Acts(Session);

        // May an agent open a website (web) or a page of this PC here? The other kind gets a new web view, without the sign-ins of this one.
        public bool PvAgentMayOpen(bool web)
        {
            return web == pvWeb ? PvAgentAllowed
                : web ? f.pvYes.Web(Session)
                : f.pvYes.Sees(Session) && !PvKeeps;
        }

        // Do its sign-ins stay? Never in an incognito tab.
        bool PvKeeps => !pvSecret && PvKeepsHere;
        bool PvKeepsHere => pvWeb ? f.PvKeepWeb : f.PvKeep;

        PreviewUrlResult PvAgentCheck(string url)
        {
            return pvWeb ? PreviewUrl.Check(url, null, true) : PreviewUrl.AgentCheck(url, f.PvAllowHosts(), f.PvOwnerDirs(Session));
        }

        bool pvFreshFirst; // frames of the page may be older than the yes, so agents wait until it was loaded again

        void PvRefuse(string url, string why)
        {
            PvPost(
                new
                {
                    ev = "refused",
                    url,
                    why,
                }
            );
        }

        enum PvBy
        {
            User, // clicked a link
            UserYes, // typed the address, or agreed to it
            Link, // clicked a link that a page made for a new tab: it does not count as opened by the user
            Agent,
            Reopen, // Chilli itself, after a sleep or a change of the sign-ins; not counted as opened by the user
        }

        void PvNoteOwnerFile(PreviewUrlResult chk)
        {
            if (chk.Kind != "file")
                return;
            string d = Path.GetDirectoryName(chk.Path);
            if (string.IsNullOrEmpty(d))
                return;
            var known = f.PvOwnerDirs(Session);
            if (!known.Exists(x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase)))
            {
                known.Add(d);
                if (known.Count > MaxOwnerDirs)
                    known.RemoveAt(0);
            }
        }

        // Every address passes here before it is opened. Null when it is not, and the page was told why. web: may be turned off.
        PreviewUrlResult PvOpenChecked(string raw, PvBy by, ref bool web)
        {
            var chk = PreviewUrl.Check(raw, f.PvAllowHosts());
            web = web && !chk.Ok && (by == PvBy.UserYes || by == PvBy.Reopen || by == PvBy.Agent && f.pvYes.Web(Session));
            if (web)
                chk = PreviewUrl.Check(raw, null, true);
            if (!chk.Ok)
            {
                PvRefuse(TextClean.Clean(raw, 300), chk.Why);
                return null;
            }
            // The address of an agent never goes into a signed-in preview without a yes.
            if (by == PvBy.Agent && !PvAgentMayOpen(web))
            {
                PvState();
                return null;
            }
            if (f.pvKeepBusy)
            {
                PvRefuse(chk.Url, "the saved sign-ins are being changed, try again in a moment");
                return null;
            }
            if (by == PvBy.Agent || by == PvBy.Reopen || web)
                return chk;
            // Cookies are shared by all ports of a host. In a signed-in preview a link to a port that is new in this run asks first.
            if (f.pvOrigins.MustAsk(chk, pvWeb ? PvKeeps : PvSignedIn, by == PvBy.UserYes))
            {
                PvState();
                PvPost(
                    new
                    {
                        ev = "askPort",
                        url = chk.Url,
                        host = chk.Host,
                        port = chk.Port,
                    }
                );
                return null;
            }
            if (by != PvBy.Link)
            {
                PvNoteOwnerFile(chk);
                f.pvOrigins.Note(chk);
            }
            return chk;
        }

        // Chilli opens it again, not the user, so a signed-in preview only gets a page that the user had opened before.
        public void PvWakeUp()
        {
            string url = pvSleepUrl;
            if (url == null || pvCreating || pcore != null || f.pvKeepBusy)
                return;
            pvSleepUrl = null;
            pvFail = "";
            if (!PvSignedIn || f.pvOrigins.Has(PreviewUrl.Check(url, f.PvAllowHosts())))
                PvOpen(url, PvBy.Reopen, pvWeb);
            else
                PvOpen(url, PvBy.Link); // asks about the port first
        }

        // A tab of the last time: it sleeps until it is shown.
        public void PvLater(string url, bool web)
        {
            if (Awake || pvSleepUrl != null || !PreviewUrl.Check(url, web ? null : f.PvAllowHosts(), web).Ok)
                return;
            pvWeb = web;
            pvSleepUrl = url;
            PvState();
        }

        bool PvAgentMayRead()
        {
            return pcore == null || !pvFreshFirst && !pvLocalAnswer && PvAgentCheck(pcore.Source ?? "").Ok;
        }

        long pvNavSeq; // goes up at the start and end of every navigation, so a read can see that the page changed meanwhile

        // The user clicked a link to a website in a page of this PC: it opens here too. What a page does by itself does not, and what an
        // agent clicks only when it may use the whole browser. The other way round the user is asked, because a website must not lead into this PC.
        bool PvFollow(string url, bool userClicked)
        {
            bool agent = pvActing;
            if (pvWeb || agent && !f.pvYes.Web(Session) || !userClicked || !PreviewUrl.Check(url, null, true).Ok)
                return false;
            // an agent neither ends a signed-in page this way nor reaches a name of the allow list
            if (agent && (PvSignedIn || !PreviewUrl.IsWebsite(url, f.PvAllowHosts())))
                return false;
            // not from inside an event of the web view that ends now
            f.BeginInvoke(new Action(() => PvOpen(url, agent ? PvBy.Agent : PvBy.UserYes, true)));
            return true;
        }

        // A link that asks for a new window opens in a new tab when the user clicked it. False when it is not for a tab.
        bool PvNewTab(string url, bool userClicked)
        {
            if (!userClicked || pvActing || pvImported || !pvShown)
                return false;
            bool local = PreviewUrl.Check(url, f.PvAllowHosts()).Ok;
            // a website does not lead into this PC
            if (local ? pvWeb : !PreviewUrl.Check(url, null, true).Ok)
                return false;
            PvPost(
                new
                {
                    ev = "newTab",
                    url,
                    web = !local,
                }
            );
            return true;
        }

        bool pvKept, // the open page uses the folder
            pvImported,
            pvSignOk, // the user allowed agents to look at this signed-in preview
            pvSignAct; // and to click and type in it

        int pvSignGen; // goes up when the sign-ins change, so an old yes does not count

        System.Windows.Forms.Timer pvKeepT;

        // Also true before a kept preview is opened, so an agent cannot be the one who opens it.
        // Websites have the switch for the whole browser instead, and an incognito tab has no sign-ins of the user.
        public bool PvSignedIn => pvImported || (pvKept || PvKeeps) && !pvWeb;

        public void PvSignChanged()
        {
            pvSignOk = false;
            pvSignAct = false;
            pvSignGen++;
            pvNavSeq++; // a read that is running now is refused
            PvCdp();
        }

        void PvKeepSoon()
        {
            if (!pvKept || pcore == null)
                return;
            if (pvKeepT == null)
            {
                pvKeepT = new System.Windows.Forms.Timer { Interval = KeepDelayMs };
                pvKeepT.Tick += (s, e) =>
                {
                    pvKeepT.Stop();
                    if (pvKept && pcore != null)
                        _ = PvKeepSessions(pcore);
                };
            }
            pvKeepT.Stop();
            pvKeepT.Start();
        }

        // The switch of the session changed. The yes for a signed-in preview is another one: it stays, unless agents were turned off.
        public void PvAgentYesChanged(bool on)
        {
            if (!on)
            {
                PvAgentChanged(false, false, -1);
                return;
            }
            // a website that was opened before the yes is loaded again, so that its names are checked
            if (!PvAgentAllowed)
                pvWebChecked = false;
            bool again = pvWeb ? !pvWebChecked : !pvCdpOn && f.PvAllowHosts().Count > 0;
            if (PvAgentAllowed && pcore != null && again)
            {
                pvFreshFirst = true;
                PvReload();
            }
            PvCdp();
            PvState();
        }

        public void PvAgentChanged(bool on, bool act, int gen)
        {
            bool was = PvAgentAllowed;
            if (!was)
                pvWebChecked = false;
            pvSignOk = on && PvSignedIn && pcore != null && gen == pvSignGen;
            pvSignAct = pvSignOk && act;
            if (!was && PvAgentAllowed && pcore != null && f.PvAllowHosts().Count > 0)
            {
                pvFreshFirst = true;
                PvReload();
            }
            PvCdp();
            PvState();
        }

        // a quarter of a device, with the interface of Chilli from 0.7 to 1.7
        const double MinZoom = 0.17,
            MaxZoom = 1.7;

        // What a website or a signed-in preview does before the user allowed agents, or while the user has the page, stays hidden from them for good.
        bool PvAgentMayTag => !f.PvHeld(Session) && !pvLocalAnswer && (!PvSignedIn && !pvWeb || PvAgentAllowed);

        static string Now()
        {
            return DateTime.Now.ToString("HH:mm:ss.fff");
        }

        static string Js(JsonElement e, string k)
        {
            return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : "";
        }

        static int Ji(JsonElement e, string k)
        {
            return
                e.ValueKind == JsonValueKind.Object
                && e.TryGetProperty(k, out var v)
                && v.ValueKind == JsonValueKind.Number
                && v.TryGetInt32(out int i)
                ? i
                : 0;
        }

        static JsonElement Jo(JsonElement e, string k)
        {
            return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;
        }

        readonly List<Action<bool>> pvNavWaiters = new List<Action<bool>>();

        // 0 stands for the width it is shown with.
        static int PvShotWidth(int width)
        {
            return width > 0 ? Math.Clamp(width, 200, 3840) : 0;
        }

        static string PvSaveShot(byte[] png, int width, bool full, string type = "png")
        {
            PvCleanShots(false);
            int w = PvShotWidth(width);
            string file = Path.Combine(
                PrivateFolder(PvShotsPath),
                "preview-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + (w > 0 ? "-w" + w : "") + (full ? "-full" : "") + "." + type
            );
            File.WriteAllBytes(file, png);
            PvCleanLater();
            return file;
        }

        static void PvCleanLater()
        {
            var cleanUp = new System.Windows.Forms.Timer { Interval = ShotMinutes * 60 * 1000 + 2000 };
            cleanUp.Tick += (s, e) =>
            {
                cleanUp.Dispose();
                PvCleanShots(false);
            };
            cleanUp.Start();
        }

        // Pixels of the last picture of the visible page for one point of the page, 0 = not known. On a Mac it is always one
        double pvShotScale;

        // What an agent may want of a picture besides its width.
        static double[] PvAreaOf(JsonElement r)
        {
            if (!r.TryGetProperty("area", out var a))
                return null;
            var all = new List<double>();
            if (a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == 4)
                foreach (var x in a.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out double n) && n >= 0 && n <= MaxShotHeight)
                        all.Add(n);
            if (all.Count != 4 || all[2] < 1 || all[3] < 1)
                throw new ActFailed("area: left, top, width and height in pixels of the page");
            return all.ToArray();
        }

        static double[] PvInside(double[] a, double w, double h)
        {
            if (a[0] >= w || a[1] >= h)
                throw new ActFailed("this area is not on the visible part of the page (" + w + " x " + h + ")");
            return new[] { a[0], a[1], Math.Min(a[2], w - a[0]), Math.Min(a[3], h - a[1]) };
        }

        sealed class ShotHow
        {
            public string Type = "png"; // or jpeg, webp
            public int Element; // only this one
            public double[] Area; // or this part of what is seen: left, top, width, height
            public double Scale = 1;
            public bool Clear; // without the white behind the page
        }

        // The text of the page from its accessibility tree, so no script runs in the page.
        async Task<string> PvText(ICollection<int> refs)
        {
            if (pcore == null)
                throw new InvalidOperationException("no preview is open");
            var c = pcore;
            PvUseBegin();
            try
            {
                await c.CallDevToolsProtocolMethodAsync("Accessibility.enable", "{}");
                string j = await c.CallDevToolsProtocolMethodAsync("Accessibility.getFullAXTree", "{}");
                await c.CallDevToolsProtocolMethodAsync("Accessibility.disable", "{}");
                return PreviewAx.Outline(j, MaxTextBytes, refs);
            }
            finally
            {
                PvUseEnd();
            }
        }

        // Waits until the current navigation ends, at most ms.
        void PvTellWaiters(bool ok)
        {
            foreach (var a in pvNavWaiters.ToArray())
                a(ok);
            pvNavWaiters.Clear();
        }

        Task<bool> PvWaitNav(int ms)
        {
            var tcs = new TaskCompletionSource<bool>();
            pvNavWaiters.Add(ok => tcs.TrySetResult(ok));
            Task.Delay(ms).ContinueWith(_ => tcs.TrySetResult(false));
            return tcs.Task;
        }

        // Many sites use cookies that end with the browser. These get a date, so that the user stays signed in.
        static async Task PvKeepSessions(CoreWebView2 c)
        {
            try
            {
                var m = c.CookieManager;
                foreach (var k in await m.GetCookiesAsync(null))
                    if (k.IsSession)
                    {
                        k.Expires = DateTime.UtcNow.AddDays(SessionCookieDays);
                        m.AddOrUpdateCookie(k);
                    }
            }
            catch { }
        }
    }
}
