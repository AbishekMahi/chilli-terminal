using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// The preview of one session on Windows: opening, showing, sleeping, and what its page may do. It is a web view of its own,
// placed over a box that Chilli's page reserves (op "rect"). It never gets Chilli's own messages, folders, media server or
// host objects. While it sleeps only its address is left. What it records of the page is in app/PreviewCapture.cs.
partial class MainForm
{
    sealed partial class PreviewPane : IDisposable
    {
        const int MaxBlockedHosts = 20,
            MaxPendingRequests = 2000,
            SlowRequestMs = 1000,
            ShotMinutes = 10,
            MaxShotHeight = 10000,
            MaxTextBytes = 200 * 1024,
            DnsCacheSeconds = 5,
            HiddenWidth = 1280,
            HiddenHeight = 800; // the size of a page that an agent opened and nobody has looked at yet
        const string BlockedText = "Blocked by Chilli preview",
            Empty = "about:blank";

        readonly MainForm f;
        public readonly int Session,
            Tab;
        WebView2 pv; // null while no page is open, and while it sleeps
        CoreWebView2 pcore;
        bool pvCreating,
            pvShown,
            pvAway = true,
            pvPanel,
            pvMax, // the preview fills the window, so Esc belongs to Chilli
            pvAllowExternal,
            pvCdpOn,
            pvClosing,
            pvNavigated, // false while the open preview is still empty
            pvWaiting, // nothing of the page has come yet
            pvWeb; // it shows a website: always private, nothing of this PC opens in it, and agents cannot see it
        string pvEngine = "",
            pvFileRoot,
            pvLastError = "",
            pvPendingUrl,
            pvSleepUrl, // the address of a preview that sleeps
            pvFail = ""; // why there is no page to show (PreviewFail)
        int pvHttp; // the answer of the server when it was an error
        ulong pvNavId,
            pvRefusedNav;
        object pvBadCert;
        int pvBlocked;
        long pvHiddenAt = Environment.TickCount64;
        readonly List<string> pvBlockedHosts = new List<string>();
        readonly Stopwatch pvLoadWatch = new Stopwatch();
        long pvLoadMs = -1;
        double pvZoom = 1;
        int pvCssW,
            pvCssH,
            pvAgentUses; // calls of agents that need the page awake right now
        readonly PreviewRetry pvRetry;

        public PreviewPane(MainForm form, int session, int tab)
        {
            f = form;
            Session = session;
            Tab = tab;
            pvRetry = new PreviewRetry(
                () =>
                    pcore != null && PreviewFail.Retries(pvFail) && !pvAway && !f.pvMinHidden
                        ? PreviewUrl.Check(pcore.Source, f.PvAllowHosts())
                        : null,
                PvReload
            );
        }

        PreviewUrlResult PvCheck(string url)
        {
            return PreviewUrl.Check(url, f.PvAllowHosts(), pvWeb);
        }

        public bool ShowsWebsite => pvWeb;
        public string ProfileName { get; private set; }

        // Its private profile is one that a tab of the same session may use too.
        public bool SharesWith(PreviewPane x)
        {
            // pcore is set once its profile is clean
            return pcore != null
                && ProfileName != null
                && Session == x.Session
                && pvWeb == x.pvWeb
                && pvSecret == x.pvSecret
                && (!pvSecret || pvContext.Length > 0 && pvContext == x.pvContext && pvLab == x.pvLab)
                && !pvKeptProfile
                && !pvImported
                && !x.pvImported;
        }

        bool pvKeptProfile;
        public bool Awake => pcore != null || pvCreating;

        public PreviewSleep.Item SleepItem(int id = 0)
        {
            return new PreviewSleep.Item
            {
                Id = id,
                HiddenAt = pvHiddenAt,
                Hidden = pvAway || f.pvMinHidden,
                Busy = pvAgentUses > 0 || pvCreating || pvLoadWatch.IsRunning,
                LosesSignin = pvImported,
                Stays = pvSecret,
            };
        }

        public void Dispose()
        {
            pvRetry.Dispose();
            pvPushTimer?.Dispose();
            pvStateT?.Dispose();
            pvSuspendT?.Dispose();
            pvWatchDebounce?.Dispose();
            pvKeepT?.Dispose();
        }

        // A signed-in preview needs a yes of its own (app/PreviewSignin.cs).
        public bool PvAgentAllowed =>
            pvWeb ? f.pvYes.Web(Session)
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

        void PvPost(object o)
        {
            f.PvPost(o, Session, Tab);
        }

        void PvNotice(string text)
        {
            PvPost(new { ev = "notice", text });
        }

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

        // The engine draws the picture of the site as a PNG, so nothing of the page itself gets into Chilli's own page.
        async void PvIcon(CoreWebView2 c)
        {
            try
            {
                string url = c.Source;
                // a page that changes its picture all the time gets one in a second
                if (string.IsNullOrEmpty(c.FaviconUri) || url == pvIconOf && Environment.TickCount64 - pvIconAt < 1000)
                    return;
                pvIconOf = url;
                pvIconAt = Environment.TickCount64;
                using (var s = await c.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
                using (var ms = new MemoryStream())
                {
                    if (s == null)
                        return;
                    await s.CopyToAsync(ms);
                    if (ms.Length == 0 || ms.Length > MaxIconBytes || c.Source != url)
                        return;
                    PvPost(
                        new
                        {
                            ev = "icon",
                            url,
                            picture = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray()),
                        }
                    );
                }
            }
            catch { } // without it the tab has a globe
        }

        const int MaxIconBytes = 64 * 1024;
        string pvIconOf;
        long pvIconAt;

        public void PvState()
        {
            PvPost(
                new
                {
                    ev = "state",
                    open = pcore != null,
                    creating = pvCreating,
                    asleep = pcore == null && !pvCreating && pvSleepUrl != null,
                    url = pvPendingUrl ?? pcore?.Source ?? pvSleepUrl ?? "",
                    title = pcore != null ? TextClean.Clean(pcore.DocumentTitle, 300) : "",
                    back = pcore?.CanGoBack ?? false,
                    fwd = pcore?.CanGoForward ?? false,
                    loading = pvLoadWatch.IsRunning,
                    loadMs = pvLoadMs,
                    waiting = pvWaiting,
                    fail = pvFail,
                    http = pvHttp,
                    cert = pvFail == PreviewFail.Certificate ? pvBadCert : null,
                    blocked = pvBlocked,
                    blockedHosts = pvBlockedHosts.ToArray(),
                    external = pvAllowExternal,
                    web = pvWeb,
                    agent = PvAgentAllowed,
                    act = PvAgentMayAct,
                    agentWeb = f.pvYes.Web(Session),
                    agentAlways = f.pvYes.Always,
                    panel = pvPanel,
                    engine = pvEngine,
                    watch = pvWatcher != null,
                    error = pvLastError,
                    keep = PvKeepsHere,
                    keepWeb = f.PvKeepWeb,
                    imported = pvImported,
                    signed = PvSignedIn,
                    secret = pvSecret,
                    lab = pvLab,
                    passwords = f.PvPasswords,
                    signGen = pvSignGen,
                    agentPaused = f.pvYes.Sees(Session) && !PvAgentAllowed,
                    busy = f.pvKeepBusy,
                    blank = pcore != null && !pvNavigated,
                    suspended = pcore != null && SafeSuspended(),
                }
            );
        }

        bool SafeSuspended()
        {
            try
            {
                return pcore.IsSuspended;
            }
            catch
            {
                return false;
            }
        }

        // ---- Messages from the page about this preview ----

        public void OnPage(string op, JsonElement r)
        {
            string S(string key)
            {
                return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            }
            double D(string key, double def)
            {
                return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : def;
            }
            bool B(string key)
            {
                return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
            }
            switch (op)
            {
                case "open":
                    if (pvLab)
                    {
                        PvNotice("This incognito tab belongs to an agent. Open the page in a new tab.");
                        break;
                    }
                    pvOpened = false; // from here on it is a tab of the user, and a page cannot close it
                    // typed: the user wrote the address, or said yes to the question about its port
                    PvOpen(
                        S("url"),
                        B("typed") ? PvBy.UserYes
                            : B("link") ? PvBy.Link
                            : PvBy.User,
                        B("web")
                    );
                    break;
                case "wake":
                    PvWakeUp();
                    break;
                case "rect":
                    pvMax = B("max");
                    PvRect(
                        D("x", 0),
                        D("y", 0),
                        D("w", 0),
                        D("h", 0),
                        D("dpr", 1),
                        D("zoom", 1),
                        B("show"),
                        B("away"),
                        (int)D("cw", 0),
                        (int)D("ch", 0)
                    );
                    break;
                case "nav":
                    PvNav(S("dir"));
                    break;
                case "panel":
                    pvPanel = B("on");
                    PvCdp();
                    if (pvPanel)
                        PvPushLogs(true);
                    break;
                case "clear":
                    pvCons.Clear();
                    pvNet.Clear();
                    pvSentCons = pvCons.LastSeq;
                    pvSentNet = pvNet.LastSeq;
                    break;
                case "allowExternal":
                    pvAllowExternal = B("on");
                    PvState();
                    break;
                case "trustCert":
                {
                    // The page asked the user first. It holds until Chilli ends.
                    string key = S("key"),
                        fp = S("fp");
                    if (key.Length > 0 && fp.Length == 64)
                    {
                        f.pvTrusted[key] = fp;
                        PvReload();
                    }
                    break;
                }
                case "pick":
                    if (B("on"))
                        PvPick();
                    else
                        PvPickStop();
                    break;
                case "still":
                    PvStill((int)D("n", 0));
                    break;
                case "pickSave":
                    PvPickSave();
                    break;
                case "shot":
                    PvUserShot();
                    break;
                case "copyLog":
                    try
                    {
                        Clipboard.SetText(PvConsoleText(0, 1000));
                        f.PostToast("Preview console log copied");
                    }
                    catch { } // another program holds the clipboard
                    break;
                case "watch":
                    PvWatch(B("on") ? S("dir") : null);
                    PvState();
                    break;
                case "logs":
                    PvPushLogs(true);
                    break;
                case "importGo":
                {
                    var hosts = new List<string>();
                    if (r.TryGetProperty("hosts", out var hl) && hl.ValueKind == JsonValueKind.Array)
                        foreach (var h in hl.EnumerateArray())
                            if (h.ValueKind == JsonValueKind.String && hosts.Count < 200)
                                hosts.Add(h.GetString());
                    PvImportGo(S("id"), hosts);
                    break;
                }
            }
        }

        void PvNav(string dir)
        {
            if (pcore == null)
            {
                // the engine of this page ended, or it sleeps
                if (dir == "reload")
                    PvWakeUp();
                return;
            }
            try
            {
                switch (dir)
                {
                    case "back":
                        pcore.GoBack();
                        break;
                    case "forward":
                        pcore.GoForward();
                        break;
                    case "reload":
                        PvReload();
                        break;
                    case "stop":
                        pcore.Stop();
                        break;
                }
            }
            catch { } // the page is just ending
        }

        void PvReload()
        {
            try
            {
                if (pcore == null)
                    return;
                if (pcore.IsSuspended)
                    pcore.Resume();
                pcore.Reload();
            }
            catch { } // the page is just ending
        }

        // ---- Open, navigate, close ----

        enum PvBy
        {
            User, // clicked a link
            UserYes, // typed the address, or agreed to it
            Link, // clicked a link that a page made for a new tab: it does not count as opened by the user
            Agent,
            Reopen, // Chilli itself, after a sleep or a change of the sign-ins; not counted as opened by the user
        }

        string pvGoing;

        // web: the user opens a website. It gets a preview of its own, so that it never meets the pages of this PC.
        async void PvOpen(string raw, PvBy by, bool web = false)
        {
            var chk = PreviewUrl.Check(raw, f.PvAllowHosts());
            web = web && !chk.Ok && (by == PvBy.UserYes || by == PvBy.Reopen || by == PvBy.Agent && f.pvYes.Web(Session));
            if (web)
                chk = PreviewUrl.Check(raw, null, true);
            if (!chk.Ok)
            {
                PvRefuse(TextClean.Clean(raw, 300), chk.Why);
                return;
            }
            // The address of an agent never goes into a signed-in preview without a yes.
            bool byAgent = by == PvBy.Agent;
            if (byAgent && !PvAgentMayOpen(web))
            {
                PvState();
                return;
            }
            if (f.pvKeepBusy)
            {
                PvRefuse(chk.Url, "the saved sign-ins are being changed, try again in a moment");
                return;
            }
            if (!byAgent && by != PvBy.Reopen && !web)
            {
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
                    return;
                }
                if (by != PvBy.Link)
                {
                    PvNoteOwnerFile(chk);
                    f.pvOrigins.Note(chk);
                }
            }
            if (web != pvWeb)
            {
                PvEnd();
                pvWeb = web;
                if (pvCreating)
                    await pvCreateTask;
                if (pvWeb != web)
                    return; // another address was opened meanwhile
            }
            // Looked up while the web view starts, so the window never waits for it.
            var local = chk.Kind == "http" && chk.Cls == "loopback" ? LocalhostIsLoopback() : Task.FromResult(true);
            pvSleepUrl = null;
            pvPendingUrl = chk.Url;
            if (!await PvCreate())
                return;
            if (byAgent && !PvAgentAllowed)
            {
                if (pvPendingUrl == chk.Url)
                    pvPendingUrl = null;
                return;
            }
            if (!await local)
            {
                if (pvPendingUrl == chk.Url)
                    pvPendingUrl = null;
                if (!pvNavigated)
                    PvClose();
                PvRefuse(chk.Url, "this PC resolves localhost to a non-loopback address");
                return;
            }
            string go = pvPendingUrl;
            pvPendingUrl = null; // after two quick opens only the last address counts
            if (go != null)
                PvNavigate(PvCheck(go));
        }

        Task<bool> pvCreateTask;

        // Makes the empty web view. A second caller waits for the same one. False when it did not start or was closed meanwhile.
        Task<bool> PvCreate()
        {
            if (pvCreating)
                return pvCreateTask;
            if (pcore != null)
                return Task.FromResult(true);
            pvCreating = true;
            return pvCreateTask = PvCreateCore();
        }

        async Task<bool> PvCreateCore()
        {
            await Task.Yield(); // so that pvCreateTask is set before anything here can end
            pvClosing = false;
            pvLastError = "";
            pvFail = "";
            PvState();
            f.PvStartPipe();
            bool keep = PvKeeps;
            try
            {
                pvEngine = keep || f.CfgStr("preview.engine", "shared") == "separate" ? "separate" : "shared";
                CoreWebView2Environment env;
                if (pvEngine == "shared")
                    env = f.core.Environment;
                else if (keep)
                {
                    // "Stay signed in" has a folder of its own. A preview that is closing now must save its sign-ins first.
                    await f.pvKeepClosing;
                    env = await CoreWebView2Environment.CreateAsync(null, PvKeepDir, new CoreWebView2EnvironmentOptions(f.PvEngineFlags()));
                }
                else
                {
                    // The remote debugging flag of a test profile is never passed on, because a port serves one browser only.
                    f.pvSepEnv =
                        f.pvSepEnv
                        ?? await CoreWebView2Environment.CreateAsync(
                            null,
                            Path.Combine(global::Profile.LocalDir, "wv2-preview"),
                            new CoreWebView2EnvironmentOptions(f.PvEngineFlags())
                        );
                    env = f.pvSepEnv;
                }
                // Kept sign-ins are one set for all sessions: one for websites, one for pages of this PC, which never meet. A private
                // preview has a profile that no other open one uses.
                bool shared = false;
                ProfileName =
                    !keep ? f.PvPrivateProfile(this, out shared)
                    : pvWeb ? "web"
                    : "preview";
                pvKeptProfile = keep;
                var opts = env.CreateCoreWebView2ControllerOptions();
                opts.ProfileName = ProfileName; // not the profile of Chilli's own page
                opts.IsInPrivateModeEnabled = !keep; // private: nothing stays on the disk
                if (pvClosing || keep != PvKeeps)
                    return false;
                var w = new WebView2 { Visible = false, DefaultBackgroundColor = Color.White };
                f.Controls.Add(w);
                w.SendToBack();
                pv = w;
                await w.EnsureCoreWebView2Async(env, opts);
                if (keep)
                {
                    try
                    {
                        var browser = Process.GetProcessById((int)w.CoreWebView2.BrowserProcessId);
                        _ = browser.Handle; // held open, because deleting the sign-ins waits for exactly this process
                        f.pvKeepProc?.Dispose();
                        f.pvKeepProc = browser;
                    }
                    catch { }
                }
                else if (!shared)
                    // the profile may still hold what the last preview of this name left when it closed
                    await w.CoreWebView2.Profile.ClearBrowsingDataAsync();
                if (pvClosing || pv != w)
                {
                    try
                    {
                        f.Controls.Remove(w);
                        w.Dispose();
                    }
                    catch { }
                    return false;
                }
                pvKept = keep;
                pvNavigated = false;
                pvFirst = true;
                pcore = w.CoreWebView2;
                PvWire(w, pcore);
                pvZoom = 1;
                w.ZoomFactor = 1;
                PvApplyBounds();
                await PvCdpAsync(); // before the first page, so that its requests are seen
                return !pvClosing && pv == w && pcore != null;
            }
            catch (Exception ex)
            {
                pvLastError = "Could not start the preview: " + ex.Message;
                try
                {
                    if (pv != null)
                    {
                        f.Controls.Remove(pv);
                        pv.Dispose();
                    }
                }
                catch { }
                pv = null;
                pcore = null;
                pvPendingUrl = null;
                pvKept = false;
                ProfileName = null;
                return false;
            }
            finally
            {
                pvCreating = false;
                PvState();
                f.PvSleepSome();
            }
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

        // ---- Sleep: the web view goes, the address stays ----

        public void PvSleep()
        {
            string url = PvReopenUrl();
            var c = pcore;
            if (c == null)
                return;
            bool external = pvAllowExternal;
            PvEnd();
            pvSleepUrl = url;
            pvAllowExternal = external;
            PvState();
            f.PvTrimLater();
        }

        // A private preview forgets its sign-ins when it sleeps, so one that has any stays awake.
        public async Task PvSleepIfNothingLost()
        {
            var c = pcore;
            if (c == null)
                return;
            try
            {
                // an incognito tab that an agent left behind starts fresh next time
                if (!pvKept && !pvLab && (await c.CookieManager.GetCookiesAsync(null)).Count > 0)
                    return;
            }
            catch
            {
                return;
            }
            if (pcore == c && PreviewSleep.LongHidden(SleepItem(), Environment.TickCount64))
                PvSleep();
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

        string PvReopenUrl()
        {
            string u = pcore != null && pvNavigated ? pcore.Source : pvSleepUrl;
            return u == Empty ? null : u;
        }

        bool PvAgentMayRead()
        {
            return pcore == null || !pvFreshFirst && !pvLocalAnswer && PvAgentCheck(pcore.Source ?? "").Ok;
        }

        // Every console and network entry is marked, when it is made, with whether agents may read the page that made it.
        PreviewHistory pvHistory;
        PreviewHistory PvHist => pvHistory ??= new PreviewHistory(u => PvAgentCheck(u).Ok);

        // Called when a navigation starts and ends. When a page that agents may not read is left, its open requests stay hidden
        // for good, and agents read nothing until the navigation ends.
        void PvAgentNav(bool done)
        {
            if (done)
            {
                PvHist.EndLeaving();
                return;
            }
            // Nothing ran on the empty start page.
            string src = pcore?.Source;
            if (pcore != null && src != "about:blank" && !PvAgentMayRead())
            {
                PvHist.StartLeaving();
                PvHist.HideRequests(pvPending.Keys);
            }
        }

        bool PvAgentLeaving => pvHistory != null && pvHistory.Leaving;

        string pvMainTarget; // the address the main page goes to
        long pvNavSeq; // goes up at the start and end of every navigation, so a read can see that the page changed meanwhile

        // While agents may read the page, nothing inside it may load from the local network or from the hosts of the allow list.
        // The main page itself is judged when its navigation starts.
        bool PvAgentSubBlocked(string url, bool mainDocument)
        {
            return !mainDocument
                && pcore != null
                && PvAgentAllowed
                && PvAgentMayRead()
                && PreviewUrl.AgentSubBlocked(url, f.PvAllowHosts());
        }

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

        void PvNavigate(PreviewUrlResult chk)
        {
            if (pcore == null || chk == null || !chk.Ok)
                return;
            pvFileRoot = chk.Kind == "file" ? Path.GetDirectoryName(chk.Path) : null;
            pvNavigated = true;
            pvGoing = chk.Url;
            try
            {
                if (pcore.IsSuspended)
                    pcore.Resume();
                pcore.Navigate(chk.Url);
            }
            catch (Exception ex)
            {
                pvLastError = ex.Message;
                PvState();
            }
        }

        // Ends the page and its web view. The address may stay for later (PvSleep).
        void PvEnd()
        {
            PvPickDone();
            pvClosing = true;
            pvLocalAnswer = false;
            pvWebChecked = false;
            pvPendingUrl = null;
            PvWatch(null);
            pvRetry.Stop();
            var w = pv;
            pv = null;
            pcore = null;
            pvShown = false;
            pvCdpOn = false;
            if (w != null)
            {
                if (pvKept)
                    f.pvKeepClosing = Task.WhenAll(f.pvKeepClosing, PvKeepRelease(w));
                else
                    try
                    {
                        f.Controls.Remove(w);
                        w.Dispose();
                    }
                    catch { }
            }
            ProfileName = null;
            pvKept = false;
            pvImported = false;
            pvNavigated = false;
            pvWaiting = false;
            pvFail = "";
            pvHttp = 0;
            PvSignChanged();
            pvCons.Clear();
            pvNet.Clear();
            pvPending.Clear();
            pvPendingOrder.Clear();
            pvStartTs.Clear();
            pvSentCons = pvCons.LastSeq;
            pvSentNet = pvNet.LastSeq;
            pvHistory?.Clear();
            pvAll.Clear();
            PvMoreEnded();
            pvBlocked = 0;
            pvBlockedHosts.Clear();
            pvAllowExternal = false;
            pvFileRoot = null;
            pvLoadMs = -1;
            pvLoadWatch.Reset();
            pvLastError = "";
            foreach (var a in pvNavWaiters.ToArray())
                a(false);
            pvNavWaiters.Clear();
        }

        public void PvClose()
        {
            PvEnd();
            pvWeb = false;
            pvSleepUrl = null;
            pvPanel = false;
            PvState();
        }

        // ---- Place, visibility, pause ----

        Rectangle pvRect = new Rectangle(0, 0, HiddenWidth, HiddenHeight);
        bool pvWantShow;

        void PvRect(double x, double y, double w, double h, double dpr, double zoom, bool show, bool away, int cssW, int cssH)
        {
            if (dpr <= 0 || dpr > 8)
                dpr = 1;
            pvWantShow = show && w * dpr > 4 && h * dpr > 4;
            if (pvWantShow)
            {
                // a hidden page keeps its last size, so that nothing in it moves
                pvRect = new Rectangle(
                    (int)Math.Round(x * dpr),
                    (int)Math.Round(y * dpr),
                    (int)Math.Round(w * dpr),
                    (int)Math.Round(h * dpr)
                );
                pvZoom = Math.Max(0.25, Math.Min(1, zoom));
                pvCssW = cssW;
                pvCssH = cssH;
            }
            pvAway = away;
            if (away)
                pvMax = false;
            PvApplyBounds();
            f.PvSleepSome();
        }

        // An agent gave the page a size. On the screen the page of Chilli lays it out; a hidden one gets it here.
        public (int W, int H, bool Shown) PvAgentSized(int w, int h)
        {
            if (!pvShown && w > 0 && h > 0)
            {
                double dpr = f.DeviceDpi / 96.0;
                pvRect = new Rectangle(pvRect.X, pvRect.Y, (int)Math.Round(w * dpr), (int)Math.Round(h * dpr));
                pvZoom = 1;
                pvCssW = w;
                pvCssH = h;
                PvApplyBounds();
            }
            return (pvCssW, pvCssH, pvShown);
        }

        public void PvApplyBounds()
        {
            if (pv == null || pcore == null)
                return;
            try
            {
                var r = pvRect;
                r.Offset(f.wv.Left, f.wv.Top); // from the page to the window, which has a small edge
                if (pv.Bounds != r)
                    pv.Bounds = r;
                if (Math.Abs(pv.ZoomFactor - pvZoom) > 0.001)
                    pv.ZoomFactor = pvZoom;
                bool show = pvWantShow && !f.pvMinHidden,
                    seen = !pvAway && !f.pvMinHidden;
                if (show && !pvShown)
                {
                    pv.Visible = true;
                    pv.BringToFront();
                    try
                    {
                        if (pcore.IsSuspended)
                            pcore.Resume();
                    }
                    catch { } // it resumes by itself when it is visible
                }
                else if (!show && pvShown)
                {
                    pv.Visible = pvAgentUses > 0;
                    pv.SendToBack();
                }
                if (!show && pvAgentUses > 0 && !pv.Visible)
                {
                    pv.SendToBack(); // made for an agent just now
                    pv.Visible = true;
                }
                pvShown = show;
                if (seen)
                {
                    pvHiddenAt = Environment.TickCount64;
                    if (PreviewFail.Retries(pvFail))
                        pvRetry.Start();
                }
                PvMemoryLevel();
                if (!show && !seen)
                    PvSuspendSoon();
            }
            catch { } // the web view is just ending
        }

        // An agent works with a page that nobody looks at: it is drawn behind Chilli's own page until the call ends.
        void PvUseBegin()
        {
            pvAgentUses++;
            if (pv == null || pcore == null)
                return;
            PvWake(pcore);
            if (!pvShown)
            {
                pv.SendToBack();
                pv.Visible = true;
            }
        }

        void PvUseEnd()
        {
            pvAgentUses--;
            if (pvAgentUses > 0 || pv == null || pvShown)
                return;
            pv.Visible = false;
            PvSuspendSoon();
        }

        public void PvMemoryLevel()
        {
            try
            {
                if (pcore != null)
                    pcore.MemoryUsageTargetLevel =
                        pvShown && ActiveForm == f ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
            }
            catch { }
        }

        // Stops the page's timers and drawing once it has been hidden for a second. Not when only a menu covers it, and not when
        // the window loses the focus, because live reload should go on next to an editor.
        System.Windows.Forms.Timer pvSuspendT;

        void PvSuspendSoon()
        {
            if (pvSuspendT == null)
            {
                pvSuspendT = new System.Windows.Forms.Timer { Interval = 1000 };
                pvSuspendT.Tick += async (s, e) =>
                {
                    if (pcore != null && pvLoadWatch.IsRunning)
                        return; // it asks again until the page is loaded
                    pvSuspendT.Stop();
                    if (pcore != null && !pvShown && (pvAway || f.pvMinHidden) && pvAgentUses == 0)
                    {
                        try
                        {
                            await pcore.TrySuspendAsync();
                        }
                        catch { }
                        PvState();
                    }
                };
            }
            pvSuspendT.Stop();
            pvSuspendT.Start();
        }

        // ---- What the preview may do ----

        void PvWire(WebView2 w, CoreWebView2 c)
        {
            var st = c.Settings;
            st.IsBuiltInErrorPageEnabled = false; // Chilli's page says what went wrong (web/preview.js)
            st.IsWebMessageEnabled = false;
            st.AreHostObjectsAllowed = false;
            st.AreDevToolsEnabled = f.CfgBool("preview.devtools", false);
            st.IsPasswordAutosaveEnabled = pvKept && f.PvPasswords;
            st.IsGeneralAutofillEnabled = false;
            st.IsZoomControlEnabled = false; // Chilli sets the zoom for the device sizes
            st.IsSwipeNavigationEnabled = false;
            st.IsStatusBarEnabled = true;
            st.AreBrowserAcceleratorKeysEnabled = true;
            st.AreDefaultContextMenusEnabled = true;
            c.NavigationStarting += (s, e) =>
            {
                // What an agent clicks leads only where the agent may go itself.
                var chk = (pvActing || pvLab) && e.Uri != "about:blank" ? PvAgentCheck(e.Uri) : PvCheck(e.Uri);
                if (!chk.Ok && e.Uri != "about:blank")
                {
                    e.Cancel = true;
                    pvRefusedNav = e.NavigationId;
                    if (PvFollow(e.Uri, e.IsUserInitiated && !e.IsRedirected))
                        return;
                    PvPost(
                        new
                        {
                            ev = "blockedNav",
                            url = PreviewRedact.Cap(e.Uri, 600),
                            why = chk.Why,
                            redirect = e.IsRedirected,
                            external = IsHttp(e.Uri),
                        }
                    );
                    return;
                }
                pvFileRoot = chk.Ok && chk.Kind == "file" ? Path.GetDirectoryName(chk.Path) : (chk.Ok ? null : pvFileRoot);
                pvMainTarget = e.Uri;
                pvGoing = null;
                pvNavSeq++;
                PvMoreLeft();
                pvAllFrom = pvAll.LastSeq;
                pvNavId = e.NavigationId;
                pvWaiting = pvWaiting || pvFail.Length > 0 || pvFirst;
                pvFail = "";
                pvHttp = 0;
                pvRetry.Stop();
                pvWebChecked = pvWeb && PvAgentAllowed;
                PvAgentNav(false); // here pcore.Source is still the page being left
                pvLoadWatch.Restart();
                pvLoadMs = -1;
                pvLastError = "";
                PvState();
            };
            c.ContentLoading += (s, e) =>
            {
                if (e.NavigationId != pvNavId || e.IsErrorPage)
                    return;
                pvWaiting = false;
                pvFirst = false;
                pvFreshFirst = false;
                pvRefs.Clear();
                PvPickDone();
                PvState();
            };
            c.FrameNavigationStarting += (s, e) =>
            {
                if (e.Uri == "about:blank" || e.Uri == "about:srcdoc")
                    return;
                if (!PvCheck(e.Uri).Ok || PvAgentSubBlocked(e.Uri, false))
                {
                    e.Cancel = true;
                    PvNoteBlocked(e.Uri);
                }
            };
            c.NewWindowRequested += (s, e) =>
            {
                // Never a second window: what is allowed opens in a tab or here, the rest is offered to the browser of the system.
                e.Handled = true;
                if (PvPopup(e) || !pvSecret && PvNewTab(e.Uri, e.IsUserInitiated))
                    return;
                var chk = PvCheck(e.Uri);
                if (chk.Ok)
                    PvNavigate(chk);
                else if (!PvFollow(e.Uri, e.IsUserInitiated))
                    PvPost(
                        new
                        {
                            ev = "blockedNav",
                            url = PreviewRedact.Cap(e.Uri, 600),
                            why = chk.Why,
                            popup = true,
                            external = IsHttp(e.Uri),
                        }
                    );
            };
            c.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            c.WebResourceRequested += PvOnRequest;
            c.PermissionRequested += (s, e) =>
            {
                e.State = pvLab && PvPermitted(e.PermissionKind) ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                e.Handled = true;
                e.SavesInProfile = false;
            };
            c.WindowCloseRequested += (s, e) =>
            {
                if (pvOpened)
                    PvPost(new { ev = "closeMe" });
            };
            c.DownloadStarting += (s, e) =>
            {
                if (PvDownload(e))
                    return;
                e.Cancel = true;
                e.Handled = true;
                PvNotice("Download blocked: " + PreviewRedact.Url(e.DownloadOperation?.Uri ?? ""));
            };
            c.BasicAuthenticationRequested += (s, e) =>
            {
                if (PvAuthGiven(e))
                    return;
                e.Cancel = true;
                PvNotice("Sign-in prompt blocked (HTTP basic auth is not shown in the preview)");
            };
            c.LaunchingExternalUriScheme += (s, e) =>
            {
                e.Cancel = true;
                PvNotice("Blocked a link that would start another program (" + PreviewRedact.Cap(e.Uri, 80) + ")");
            };
            c.ServerCertificateErrorDetected += (s, e) =>
            {
                string fp = "";
                try
                {
                    var pem = Encoding.ASCII.GetBytes(e.ServerCertificate.ToPemEncoding() ?? "");
                    fp = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pem)).ToLowerInvariant();
                }
                catch { }
                var chk = PreviewUrl.Check(e.RequestUri, f.PvAllowHosts());
                string key = chk.Ok ? chk.Host + ":" + chk.Port : "";
                if (key.Length > 0 && fp.Length == 64 && f.pvTrusted.TryGetValue(key, out var t) && t == fp)
                {
                    e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
                    return;
                }
                e.Action = CoreWebView2ServerCertificateErrorAction.Default; // it does not open
                if (chk.Ok && chk.Kind == "http")
                    pvBadCert = new { key, fp }; // the message offers to trust it
            };
            c.ContextMenuRequested += (s, e) =>
            {
                if (pvActing || Environment.TickCount64 - pvRightClick < NoMenuMs)
                {
                    pvRightClick = -NoMenuMs; // only this one
                    e.Handled = true; // the right click of an agent is for the page, no menu opens in front of the user
                    return;
                }
                // Only copy, paste and navigation: no "save as", "print" or "open link in new window".
                var keep = new HashSet<string>
                {
                    "back",
                    "forward",
                    "reload",
                    "copy",
                    "cut",
                    "paste",
                    "pasteAndMatchStyle",
                    "selectAll",
                    "copyLinkLocation",
                    "copyImage",
                    "copyImageLocation",
                    "undo",
                    "redo",
                    "other",
                };
                if (f.CfgBool("preview.devtools", false))
                    keep.Add("inspectElement");
                for (int i = e.MenuItems.Count - 1; i >= 0; i--)
                    if (!keep.Contains(e.MenuItems[i].Name))
                        e.MenuItems.RemoveAt(i);
            };
            c.NavigationCompleted += (s, e) =>
            {
                if (e.NavigationId != pvNavId && e.NavigationId != pvRefusedNav)
                    return; // the end of a page that another one already replaces
                pvLoadWatch.Stop();
                pvLoadMs = pvLoadWatch.ElapsedMilliseconds;
                pvNavSeq++;
                PvAgentNav(true);
                PvLoaded(e);
                bool again =
                    e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled && e.NavigationId != pvRefusedNav
                    || e.HttpStatusCode == 401 && pvLab && pvAuthUser != null;
                if (again)
                    PvTellSoon(e.NavigationId, e.HttpStatusCode >= 400);
                else
                    PvTellWaiters(e.IsSuccess || e.HttpStatusCode >= 400);
                PvState();
                PvKeepSoon();
            };
            // A site that sets a cookie may just have signed the user in. Only that it did is looked at, not the cookie.
            if (pvKept)
                c.WebResourceResponseReceived += (s, e) =>
                {
                    try
                    {
                        if (e.Response.Headers.Contains("Set-Cookie"))
                            PvKeepSoon();
                    }
                    catch { }
                };
            c.HistoryChanged += (s, e) => PvState();
            c.FaviconChanged += (s, e) => PvIcon(c);
            c.DocumentTitleChanged += (s, e) => PvState();
            c.ProcessFailed += (s, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    PvNotice("The page does not react. Reload it if it stays like this.");
                else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                {
                    pvLoadWatch.Reset();
                    pvWaiting = false;
                    pvFail = PreviewFail.Crashed;
                    PvState();
                }
                else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    f.BeginInvoke(new Action(PvEngineEnded)); // not from inside its own event
            };
            w.KeyDown += (s, e) =>
            {
                // Chilli's own shortcuts work while the preview has the focus.
                string combo = pvMax && e.KeyData == Keys.Escape ? "escape" : PvCombo(e);
                if (combo == "escape" || combo != null && (f.pvKeys.Contains(combo) || PvBarKeys.Contains(combo)))
                {
                    e.Handled = true;
                    PvPost(new { ev = "key", combo });
                }
            };
            // These come only after PvCdpAsync has asked for them.
            void On(string name, Action<string> handle)
            {
                c.GetDevToolsProtocolEventReceiver(name).DevToolsProtocolEventReceived += (s, e) => handle(e.ParameterObjectAsJson);
            }
            PvWireMore(On);
            if (pvLab)
                On("Runtime.bindingCalled", PvOnBinding);
            On("Page.frameNavigated", PvHist.FrameNavigated);
            On("Page.frameDetached", PvHist.FrameDetached);
            On("Page.navigatedWithinDocument", PvHist.SameDocument);
            On("Runtime.executionContextCreated", PvHist.ContextCreated);
            On("Runtime.executionContextDestroyed", PvHist.ContextDestroyed);
            On("Runtime.executionContextsCleared", _ => PvHist.ContextsCleared());
            On("Runtime.consoleAPICalled", PvOnConsole);
            On("Runtime.exceptionThrown", PvOnException);
            On("Log.entryAdded", PvOnLog);
            On("Network.requestWillBeSent", json => PvOnNet("req", json));
            On("Network.responseReceived", json => PvOnNet("resp", json));
            On("Network.loadingFinished", json => PvOnNet("done", json));
            On("Network.loadingFailed", json => PvOnNet("fail", json));
        }

        bool pvFirst = true; // no page was shown in this web view yet

        void PvLoaded(CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.NavigationId != pvNavId)
                return; // another page is on its way
            bool answered = e.HttpStatusCode >= 400;
            bool refused = e.NavigationId == pvRefusedNav; // it led to an address that the preview does not open
            pvHttp = answered ? e.HttpStatusCode : 0;
            // A page that the server sent with an error number is shown like any other page.
            if (e.IsSuccess || answered)
            {
                pvRetry.Worked();
                pvWaiting = false;
                pvFirst = false;
                return;
            }
            string kind = refused
                ? PreviewFail.Stopped
                : PreviewFail.FromWindows(e.WebErrorStatus.ToString(), pvMainTarget != null && pvMainTarget.StartsWith("file:"));
            if (kind == PreviewFail.Stopped && !pvWaiting)
                return; // the page that was there is still there
            pvWaiting = false;
            pvFail = kind;
            if (!pvAway && !f.pvMinHidden && PreviewFail.Retries(kind))
                pvRetry.Start();
            if (kind == PreviewFail.Down)
                PvReallyDown(pvNavSeq);
        }

        // "Down" is also what a server gets that takes the call and answers with something that is no page.
        async void PvReallyDown(long nav)
        {
            var chk = PreviewUrl.Check(pcore?.Source, f.PvAllowHosts());
            if (!PreviewProbe.May(chk) || !await PreviewProbe.Answers(chk.Host, chk.Port) || pvNavSeq != nav || pvFail != PreviewFail.Down)
                return;
            pvFail = PreviewFail.Broken;
            PvState();
        }

        // The whole engine ended. The address stays, and the user opens it again.
        void PvEngineEnded()
        {
            if (pcore == null)
                return;
            string url = PvLastUrl();
            PvEnd();
            pvSleepUrl = url;
            pvFail = PreviewFail.Crashed;
            PvState();
        }

        string PvLastUrl()
        {
            try
            {
                return PvReopenUrl();
            }
            catch
            {
                return pvMainTarget; // an engine that ended does not answer any more
            }
        }

        static bool IsHttp(string u)
        {
            return u != null
                && (
                    u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                );
        }

        void PvBlockRequest(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment env, string reason)
        {
            e.Response = env.CreateWebResourceResponse(null, 403, reason, "Content-Type: text/plain\r\nCache-Control: no-store");
            PvNoteBlocked(e.Request.Uri);
        }

        // Judges everything that a page loads.
        void PvOnRequest(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            string url = e.Request.Uri;
            var env = pcore?.Environment;
            bool main = e.ResourceContext == CoreWebView2WebResourceContext.Document && url == pvMainTarget;
            if (pvLab && env != null && PvLabRequest(e, env))
                return;
            if (env != null && PvAgentSubBlocked(url, main))
            {
                PvBlockRequest(e, env, BlockedText + " (Claude can read this page)");
                return;
            }
            var v = PreviewUrl.Request(url, f.PvAllowHosts(), pvAllowExternal, pvFileRoot, out string host, pvWeb);
            if (v == PreviewUrl.Verdict.Allow && env != null && pvWeb && PvAgentAllowed && IsHttp(url))
            {
                PvMustResolve(e, new Uri(url).IdnHost, f.pvPublic, PreviewUrl.AddressesPublic);
                return;
            }
            if (v == PreviewUrl.Verdict.Allow || env == null)
                return;
            if (v == PreviewUrl.Verdict.Block)
            {
                PvBlockRequest(e, env, BlockedText);
                return;
            }
            // A name of the allow list may load only while it stands for a local address, whatever it stood for before.
            PvMustResolve(e, host, f.pvDns, PreviewUrl.AddressesOk);
        }

        const int MaxNames = 2000; // in a cache of names

        // Holds a request back until its name is looked up, and blocks it unless its addresses are fine.
        void PvMustResolve(
            CoreWebView2WebResourceRequestedEventArgs e,
            string host,
            Dictionary<string, KeyValuePair<bool, DateTime>> cache,
            Func<IPAddress[], bool> fine
        )
        {
            var env = pcore.Environment;
            if (cache.TryGetValue(host, out var cached) && (DateTime.UtcNow - cached.Value).TotalSeconds < DnsCacheSeconds)
            {
                if (!cached.Key)
                    PvBlockRequest(e, env, BlockedText);
                return;
            }
            var def = e.GetDeferral();
            Task.Run(() =>
            {
                bool ok;
                try
                {
                    var t = Dns.GetHostAddressesAsync(host);
                    ok = t.Wait(3000) && fine(t.Result);
                }
                catch
                {
                    ok = false;
                }
                try
                {
                    f.BeginInvoke(
                        new Action(() =>
                        {
                            if (cache.Count >= MaxNames)
                                cache.Clear();
                            cache[host] = new KeyValuePair<bool, DateTime>(ok, DateTime.UtcNow);
                            try
                            {
                                if (!ok && pcore != null)
                                    PvBlockRequest(e, pcore.Environment, BlockedText);
                            }
                            catch { }
                            try
                            {
                                def.Complete();
                            }
                            catch { }
                        })
                    );
                }
                catch
                {
                    try
                    {
                        def.Complete();
                    }
                    catch { }
                }
            });
        }

        void PvNoteBlocked(string url)
        {
            pvBlocked++;
            string h;
            try
            {
                var u = new Uri(url);
                h = u.Scheme == "file" ? "file" : u.Host;
            }
            catch
            {
                h = PreviewRedact.Cap(url, 60);
            }
            if (!pvBlockedHosts.Contains(h))
            {
                pvBlockedHosts.Add(h);
                if (pvBlockedHosts.Count > MaxBlockedHosts)
                    pvBlockedHosts.RemoveAt(0);
            }
            PvStateSoon();
        }

        System.Windows.Forms.Timer pvStateT;

        // One message for many blocked requests.
        void PvStateSoon()
        {
            if (pvStateT == null)
            {
                pvStateT = new System.Windows.Forms.Timer { Interval = 250 };
                pvStateT.Tick += (s, e) =>
                {
                    pvStateT.Stop();
                    PvState();
                };
            }
            if (!pvStateT.Enabled)
                pvStateT.Start();
        }

        // The web view goes to this PC for "localhost" by itself. This finds a hosts file that says something else.
        static Task<bool> LocalhostIsLoopback()
        {
            return Task.Run(() =>
            {
                try
                {
                    var t = Dns.GetHostAddressesAsync("localhost");
                    return t.Wait(1500) && PreviewUrl.AddressesOk(t.Result) && Array.TrueForAll(t.Result, a => IPAddress.IsLoopback(a));
                }
                catch
                {
                    return true;
                }
            });
        }
    }
}
