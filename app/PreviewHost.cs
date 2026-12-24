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

// The preview of local web pages on Windows (the Mac has app-mac/MacPreview.cs). What may be opened is decided in
// app/PreviewUrl.cs, what agents may do in app/PreviewAgent.cs. Nothing here runs before the first preview is opened.
// The preview is a web view of its own, placed over a box that the page reserves (op "rect"). It never gets Chilli's own
// messages, folders, media server or host objects.
partial class MainForm
{
    const int MaxBlockedHosts = 20,
        MaxOwnerDirs = 50,
        MaxPendingRequests = 2000,
        MaxShots = 20,
        SlowRequestMs = 1000,
        ShotMinutes = 10,
        MaxShotHeight = 10000,
        MaxTextBytes = 200 * 1024,
        DnsCacheSeconds = 5;
    const string BlockedText = "Blocked by Chilli preview";

    WebView2 pv; // null while no preview is open
    CoreWebView2 pcore;
    CoreWebView2Environment pvSepEnv; // only when config.json has "preview.engine": "separate"
    bool pvCreating,
        pvShown,
        pvAway,
        pvMinHidden,
        pvPanel,
        pvAgentOn,
        pvAgentInit,
        pvAllowExternal,
        pvCdpOn,
        pvClosing;
    string pvEngine = "",
        pvFileRoot,
        pvAllowText,
        pvLastError = "",
        pvPendingUrl;
    List<string> pvAllow = new List<string>();
    int pvBlocked;
    readonly List<string> pvBlockedHosts = new List<string>();
    readonly Dictionary<string, string> pvTrusted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // host:port to the SHA-256 of its certificate
    readonly Ring<ConsoleEntry> pvCons = new Ring<ConsoleEntry>(1000);
    readonly Ring<NetEntry> pvNet = new Ring<NetEntry>(500);
    readonly Dictionary<string, NetEntry> pvPending = new Dictionary<string, NetEntry>();
    readonly Queue<string> pvPendingOrder = new Queue<string>();
    readonly Dictionary<string, double> pvStartTs = new Dictionary<string, double>();
    readonly Dictionary<string, KeyValuePair<bool, DateTime>> pvDns = new Dictionary<string, KeyValuePair<bool, DateTime>>(
        StringComparer.OrdinalIgnoreCase
    );
    long pvSentCons,
        pvSentNet;
    System.Windows.Forms.Timer pvPushTimer;
    Stopwatch pvLoadWatch = new Stopwatch();
    long pvLoadMs = -1;
    double pvZoom = 1;
    int pvCssW,
        pvCssH;
    HashSet<string> pvKeys = new HashSet<string>();
    FileSystemWatcher pvWatcher;
    System.Windows.Forms.Timer pvWatchDebounce;
    readonly List<Action<bool>> pvNavWaiters = new List<Action<bool>>();
    static readonly JsonSerializerOptions PvJson = new JsonSerializerOptions { IncludeFields = true };

    bool pvNavigated; // false while the open preview is still empty

    bool PvAgentSwitch
    {
        get
        {
            if (!pvAgentInit)
            {
                pvAgentOn = CfgBool("preview.allowAgent", false);
                pvAgentInit = true;
            }
            return pvAgentOn;
        }
    }

    // A signed-in preview needs a yes of its own (app/PreviewSignin.cs).
    bool PvAgentAllowed => PvAgentSwitch && (!PvSignedIn || pvSignOk);

    void PvPost(object o)
    {
        Post(JsonSerializer.Serialize(o, PvJson));
    }

    void PvNotice(string text)
    {
        PvPost(
            new
            {
                t = "preview",
                ev = "notice",
                text,
            }
        );
    }

    void PvRefuse(string url, string why)
    {
        PvPost(
            new
            {
                t = "preview",
                ev = "refused",
                url,
                why,
            }
        );
    }

    void PvState()
    {
        PvPost(
            new
            {
                t = "preview",
                ev = "state",
                open = pcore != null,
                creating = pvCreating,
                url = pcore?.Source ?? pvPendingUrl ?? "",
                title = pcore != null ? TextClean.Clean(pcore.DocumentTitle, 300) : "",
                back = pcore?.CanGoBack ?? false,
                fwd = pcore?.CanGoForward ?? false,
                loading = pvLoadWatch.IsRunning,
                loadMs = pvLoadMs,
                blocked = pvBlocked,
                blockedHosts = pvBlockedHosts.ToArray(),
                external = pvAllowExternal,
                agent = PvAgentAllowed,
                panel = pvPanel,
                engine = pvEngine,
                watch = pvWatcher != null,
                error = pvLastError,
                keep = PvKeep,
                imported = pvImported,
                signed = PvSignedIn,
                signGen = pvSignGen,
                agentPaused = PvAgentSwitch && !PvAgentAllowed,
                busy = pvKeepBusy,
                blank = pcore != null && !pvNavigated,
                note = "",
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

    List<string> PvAllowHosts()
    {
        if (!ReferenceEquals(pvAllowText, cfgText))
        {
            var raw = new List<object>();
            var e = Dig("preview.allowHosts");
            if (e.HasValue && e.Value.ValueKind == JsonValueKind.Array)
                foreach (var x in e.Value.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String)
                        raw.Add(x.GetString());
            pvAllow = PreviewUrl.CleanAllow(raw);
            pvAllowText = cfgText;
        }
        return pvAllow;
    }

    // ---- Messages from the page ----

    void OnPreview(JsonElement r)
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
        switch (S("op"))
        {
            case "open":
                // typed: the user wrote the address, or said yes to the question about its port
                PvOpen(
                    S("url"),
                    B("agent") ? PvBy.Agent
                        : B("typed") ? PvBy.UserYes
                        : PvBy.User
                );
                break;
            case "rect":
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
            case "close":
                PvClose();
                break;
            case "nav":
                if (pcore == null)
                    break;
                try
                {
                    switch (S("dir"))
                    {
                        case "back":
                            pcore.GoBack();
                            break;
                        case "forward":
                            pcore.GoForward();
                            break;
                        case "reload":
                            pcore.Reload();
                            break;
                        case "stop":
                            pcore.Stop();
                            break;
                    }
                }
                catch { }
                break;
            case "external":
                PvExternal(S("url"));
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
                    pvTrusted[key] = fp;
                    try
                    {
                        pcore?.Reload();
                    }
                    catch { }
                }
                break;
            }
            case "agent":
                // In a signed-in preview the yes counts only for the state that the question was about (gen).
                pvAgentOn = B("on");
                pvAgentInit = true;
                pvSignOk = pvAgentOn && PvSignedIn && pcore != null && (int)D("gen", -1) == pvSignGen;
                if (pvAgentOn)
                    PvStartPipe();
                PvCdp();
                PvAudit("switch", pvAgentOn ? "on (owner)" : "off (owner)");
                PvState();
                break;
            case "keys":
                pvKeys = new HashSet<string>(StringComparer.Ordinal);
                if (r.TryGetProperty("list", out var kl) && kl.ValueKind == JsonValueKind.Array)
                    foreach (var k in kl.EnumerateArray())
                        if (k.ValueKind == JsonValueKind.String && pvKeys.Count < 200)
                            pvKeys.Add(k.GetString());
                break;
            case "shot":
                PvUserShot();
                break;
            case "copyLog":
                try
                {
                    Clipboard.SetText(PvConsoleText(0, 1000));
                    Post("{\"t\":\"toast\",\"text\":\"Preview console log copied\"}");
                }
                catch { }
                break;
            case "watch":
                PvWatch(B("on") ? S("dir") : null);
                PvState();
                break;
            case "logs":
                PvPushLogs(true);
                break;
            case "keep":
                PvKeepSet(B("on"));
                break;
            case "forget":
                PvForget();
                break;
            case "status":
                PvState();
                break;
            case "importPick":
                PvImportPick();
                break;
            case "importCancel":
                pvImport = null;
                break;
            case "importReveal":
                PvImportReveal();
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

    // ---- Open, navigate, close ----

    enum PvBy
    {
        User, // clicked a link
        UserYes, // typed the address, or agreed to it
        Agent,
        Reopen, // Chilli itself, after the sign-ins changed; not counted as opened by the user
    }

    readonly PreviewOrigins pvOrigins = new PreviewOrigins();
    string pvGoing;

    async void PvOpen(string raw, PvBy by)
    {
        var chk = PreviewUrl.Check(raw, PvAllowHosts());
        if (!chk.Ok)
        {
            PvRefuse(TextClean.Clean(raw, 300), chk.Why);
            return;
        }
        // The address of an agent comes back through the page. It never goes into a signed-in preview without a yes.
        bool byAgent = by == PvBy.Agent || (by != PvBy.Reopen && pvAgentPending != null && chk.Url == pvAgentPending);
        if (byAgent)
            pvAgentPending = null;
        if (byAgent && !PvAgentAllowed)
        {
            PvState();
            return;
        }
        if (pvKeepBusy)
        {
            PvRefuse(chk.Url, "the saved sign-ins are being changed, try again in a moment");
            return;
        }
        if (!byAgent && by != PvBy.Reopen)
        {
            // Cookies are shared by all ports of a host. In a signed-in preview a link to a port that is new in this run asks first.
            if (pvOrigins.MustAsk(chk, PvSignedIn, by == PvBy.UserYes))
            {
                PvState();
                PvPost(
                    new
                    {
                        t = "preview",
                        ev = "askPort",
                        url = chk.Url,
                        host = chk.Host,
                        port = chk.Port,
                    }
                );
                return;
            }
            PvNoteOwnerFile(chk);
            pvOrigins.Note(chk);
        }
        // Looked up while the web view starts, so the window never waits for it.
        var local = chk.Kind == "http" && chk.Cls == "loopback" ? LocalhostIsLoopback() : Task.FromResult(true);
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
            PvNavigate(PreviewUrl.Check(go, PvAllowHosts()));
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
        PvState();
        PvStartPipe();
        bool keep = PvKeep;
        try
        {
            pvEngine = keep || CfgStr("preview.engine", "shared") == "separate" ? "separate" : "shared";
            CoreWebView2Environment env;
            if (pvEngine == "shared")
                env = core.Environment;
            else if (keep)
            {
                // "Stay signed in" has a folder of its own. A preview that is closing now must save its sign-ins first.
                await pvKeepClosing;
                env = await CoreWebView2Environment.CreateAsync(null, PvKeepDir, new CoreWebView2EnvironmentOptions(PvEngineFlags()));
            }
            else
            {
                // The remote debugging flag of a test profile is never passed on, because a port serves one browser only.
                pvSepEnv =
                    pvSepEnv
                    ?? await CoreWebView2Environment.CreateAsync(
                        null,
                        Path.Combine(Profile.LocalDir, "wv2-preview"),
                        new CoreWebView2EnvironmentOptions(PvEngineFlags())
                    );
                env = pvSepEnv;
            }
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = "preview"; // not the profile of Chilli's own page
            opts.IsInPrivateModeEnabled = !keep; // private: nothing stays on the disk
            if (pvClosing || keep != PvKeep)
                return false;
            var w = new WebView2 { Visible = false, DefaultBackgroundColor = Color.White };
            Controls.Add(w);
            w.BringToFront();
            pv = w;
            await w.EnsureCoreWebView2Async(env, opts);
            if (keep)
            {
                try
                {
                    var browser = Process.GetProcessById((int)w.CoreWebView2.BrowserProcessId);
                    _ = browser.Handle; // held open, because deleting the sign-ins waits for exactly this process
                    pvKeepProc?.Dispose();
                    pvKeepProc = browser;
                }
                catch { }
            }
            if (pvClosing || pv != w)
            {
                try
                {
                    Controls.Remove(w);
                    w.Dispose();
                }
                catch { }
                return false;
            }
            pvKept = keep;
            pvNavigated = false;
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
                    Controls.Remove(pv);
                    pv.Dispose();
                }
            }
            catch { }
            pv = null;
            pcore = null;
            pvKept = false;
            return false;
        }
        finally
        {
            pvCreating = false;
            PvState();
        }
    }

    string PvEngineFlags()
    {
        return "--enable-low-end-device-mode --renderer-process-limit=1 --disable-features=msWebOOUI,msPdfOOUI,msSmartScreenProtection"
            + (CfgBool("engine.gpu", false) ? "" : " --disable-gpu");
    }

    readonly List<string> pvOwnerDirs = new List<string>(); // folders from which the user opened a page in this run
    string pvAgentPending; // the address an agent asked for; the page sends it back as op "open"

    void PvNoteOwnerFile(PreviewUrlResult chk)
    {
        if (chk.Kind != "file")
            return;
        string d = Path.GetDirectoryName(chk.Path);
        if (string.IsNullOrEmpty(d))
            return;
        if (!pvOwnerDirs.Exists(x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase)))
        {
            pvOwnerDirs.Add(d);
            if (pvOwnerDirs.Count > MaxOwnerDirs)
                pvOwnerDirs.RemoveAt(0);
        }
    }

    bool PvAgentMayRead()
    {
        return pcore == null || PreviewUrl.AgentCheck(pcore.Source ?? "", PvAllowHosts(), pvOwnerDirs).Ok;
    }

    // Every console and network entry is marked, when it is made, with whether agents may read the page that made it.
    PreviewHistory pvHistory;
    PreviewHistory PvHist => pvHistory ??= new PreviewHistory(u => PreviewUrl.AgentCheck(u, PvAllowHosts(), pvOwnerDirs).Ok);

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
        return !mainDocument && pcore != null && PvAgentAllowed && PvAgentMayRead() && PreviewUrl.AgentSubBlocked(url, PvAllowHosts());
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
            pcore.Navigate(chk.Url);
        }
        catch (Exception ex)
        {
            pvLastError = ex.Message;
            PvState();
        }
    }

    void PvClose()
    {
        pvClosing = true;
        pvPendingUrl = null;
        PvWatch(null);
        var w = pv;
        pv = null;
        pcore = null;
        pvShown = false;
        pvCdpOn = false;
        if (w != null)
        {
            if (pvKept)
                pvKeepClosing = PvKeepRelease(w);
            else
                try
                {
                    Controls.Remove(w);
                    w.Dispose();
                }
                catch { }
        }
        pvKept = false;
        pvImported = false;
        pvImport = null;
        pvNavigated = false;
        PvSignChanged();
        pvSepEnv = null; // its browser process ends once nothing uses it
        pvCons.Clear();
        pvNet.Clear();
        pvPending.Clear();
        pvPendingOrder.Clear();
        pvStartTs.Clear();
        pvSentCons = pvCons.LastSeq;
        pvSentNet = pvNet.LastSeq;
        pvHistory?.Clear();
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
        PvState();
        Task.Delay(1500)
            .ContinueWith(_ =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Program.Trim();
            });
    }

    // ---- Place, visibility, pause ----

    Rectangle pvRect;
    bool pvWantShow;

    void PvRect(double x, double y, double w, double h, double dpr, double zoom, bool show, bool away, int cssW, int cssH)
    {
        if (dpr <= 0 || dpr > 8)
            dpr = 1;
        pvRect = new Rectangle(
            (int)Math.Round(x * dpr),
            (int)Math.Round(y * dpr),
            Math.Max(0, (int)Math.Round(w * dpr)),
            Math.Max(0, (int)Math.Round(h * dpr))
        );
        pvZoom = Math.Max(0.25, Math.Min(1, zoom));
        pvCssW = cssW;
        pvCssH = cssH;
        pvWantShow = show && pvRect.Width > 4 && pvRect.Height > 4;
        pvAway = away;
        PvApplyBounds();
    }

    void PvApplyBounds()
    {
        if (pv == null || pcore == null)
            return;
        try
        {
            var r = pvRect;
            r.Offset(wv.Left, wv.Top); // from the page to the window, which has a small edge
            if (pv.Bounds != r)
                pv.Bounds = r;
            if (Math.Abs(pv.ZoomFactor - pvZoom) > 0.001)
                pv.ZoomFactor = pvZoom;
            bool show = pvWantShow && !pvMinHidden;
            if (show && !pv.Visible)
            {
                pv.Visible = true;
                pv.BringToFront();
                try
                {
                    if (pcore.IsSuspended)
                        pcore.Resume();
                }
                catch { }
            }
            else if (!show && pv.Visible)
                pv.Visible = false;
            pvShown = show;
            PvMemoryLevel();
            if (!show && (pvAway || pvMinHidden))
                PvSuspendSoon();
        }
        catch { }
    }

    void PvMemoryLevel()
    {
        try
        {
            if (pcore != null)
                pcore.MemoryUsageTargetLevel =
                    pvShown && ActiveForm == this ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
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
                pvSuspendT.Stop();
                if (pcore != null && !pvShown && (pvAway || pvMinHidden) && !pvAgentBusy)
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

    // The window calls this when the window gets or loses the focus or is minimised.
    void PreviewIdle(bool idle)
    {
        if (pv == null)
            return;
        bool min = WindowState == FormWindowState.Minimized;
        if (min != pvMinHidden)
        {
            pvMinHidden = min;
            PvApplyBounds();
        }
        else
            PvMemoryLevel();
    }

    // ---- What the preview may do ----

    void PvWire(WebView2 w, CoreWebView2 c)
    {
        var st = c.Settings;
        st.IsWebMessageEnabled = false;
        st.AreHostObjectsAllowed = false;
        st.AreDevToolsEnabled = CfgBool("preview.devtools", false);
        st.IsPasswordAutosaveEnabled = false;
        st.IsGeneralAutofillEnabled = false;
        st.IsZoomControlEnabled = false; // Chilli sets the zoom for the device sizes
        st.IsSwipeNavigationEnabled = false;
        st.IsStatusBarEnabled = true;
        st.AreBrowserAcceleratorKeysEnabled = true;
        st.AreDefaultContextMenusEnabled = true;
        c.NavigationStarting += (s, e) =>
        {
            var chk = PreviewUrl.Check(e.Uri, PvAllowHosts());
            if (!chk.Ok && e.Uri != "about:blank")
            {
                e.Cancel = true;
                PvPost(
                    new
                    {
                        t = "preview",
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
            PvAgentNav(false); // here pcore.Source is still the page being left
            pvLoadWatch.Restart();
            pvLoadMs = -1;
            pvLastError = "";
            PvState();
        };
        c.FrameNavigationStarting += (s, e) =>
        {
            if (e.Uri == "about:blank" || e.Uri == "about:srcdoc")
                return;
            if (!PreviewUrl.Check(e.Uri, PvAllowHosts()).Ok || PvAgentSubBlocked(e.Uri, false))
            {
                e.Cancel = true;
                PvNoteBlocked(e.Uri);
            }
        };
        c.NewWindowRequested += (s, e) =>
        {
            // Never a second window: what is allowed opens here, the rest is offered to the browser of the system.
            e.Handled = true;
            var chk = PreviewUrl.Check(e.Uri, PvAllowHosts());
            if (chk.Ok)
                PvNavigate(chk);
            else
                PvPost(
                    new
                    {
                        t = "preview",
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
            e.State = CoreWebView2PermissionState.Deny;
            e.Handled = true;
            e.SavesInProfile = false;
        };
        c.DownloadStarting += (s, e) =>
        {
            e.Cancel = true;
            e.Handled = true;
            PvNotice("Download blocked: " + PreviewRedact.Url(e.DownloadOperation?.Uri ?? ""));
        };
        c.BasicAuthenticationRequested += (s, e) =>
        {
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
            var chk = PreviewUrl.Check(e.RequestUri, PvAllowHosts());
            string key = chk.Ok ? chk.Host + ":" + chk.Port : "";
            if (key.Length > 0 && fp.Length == 64 && pvTrusted.TryGetValue(key, out var t) && t == fp)
            {
                e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
                return;
            }
            e.Action = CoreWebView2ServerCertificateErrorAction.Default; // the normal error page
            if (chk.Ok && chk.Kind == "http")
                PvPost(
                    new
                    {
                        t = "preview",
                        ev = "certError",
                        key,
                        fp,
                        url = PreviewRedact.Url(e.RequestUri),
                        status = e.ErrorStatus.ToString(),
                    }
                );
        };
        c.ContextMenuRequested += (s, e) =>
        {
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
            if (CfgBool("preview.devtools", false))
                keep.Add("inspectElement");
            for (int i = e.MenuItems.Count - 1; i >= 0; i--)
                if (!keep.Contains(e.MenuItems[i].Name))
                    e.MenuItems.RemoveAt(i);
        };
        c.NavigationCompleted += (s, e) =>
        {
            pvLoadWatch.Stop();
            pvLoadMs = pvLoadWatch.ElapsedMilliseconds;
            pvNavSeq++;
            PvAgentNav(true);
            if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                pvLastError = "Could not load the page (" + e.WebErrorStatus + ")";
            foreach (var a in pvNavWaiters.ToArray())
                a(e.IsSuccess);
            pvNavWaiters.Clear();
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
        c.DocumentTitleChanged += (s, e) => PvState();
        c.ProcessFailed += (s, e) =>
        {
            pvLastError = "The preview page stopped (" + e.ProcessFailedKind + "). Press reload.";
            PvState();
        };
        w.KeyDown += (s, e) =>
        {
            // Chilli's own shortcuts work while the preview has the focus.
            string combo = PvCombo(e);
            if (combo != null && pvKeys.Contains(combo))
            {
                e.Handled = true;
                PvPost(
                    new
                    {
                        t = "preview",
                        ev = "key",
                        combo,
                    }
                );
            }
        };
        // These come only after PvCdpAsync has asked for them.
        void On(string name, Action<string> handle)
        {
            c.GetDevToolsProtocolEventReceiver(name).DevToolsProtocolEventReceived += (s, e) => handle(e.ParameterObjectAsJson);
        }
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

    static bool IsHttp(string u)
    {
        return u != null
            && (
                u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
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
        if (env != null && PvAgentSubBlocked(url, main))
        {
            PvBlockRequest(e, env, BlockedText + " (Claude can read this page)");
            return;
        }
        var v = PreviewUrl.Request(url, PvAllowHosts(), pvAllowExternal, pvFileRoot, out string host);
        if (v == PreviewUrl.Verdict.Allow || env == null)
            return;
        if (v == PreviewUrl.Verdict.Block)
        {
            PvBlockRequest(e, env, BlockedText);
            return;
        }
        // A name of the allow list may load only while it stands for a local address, whatever it stood for before.
        if (pvDns.TryGetValue(host, out var cached) && (DateTime.UtcNow - cached.Value).TotalSeconds < DnsCacheSeconds)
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
                ok = t.Wait(3000) && PreviewUrl.AddressesOk(t.Result);
            }
            catch
            {
                ok = false;
            }
            try
            {
                BeginInvoke(
                    new Action(() =>
                    {
                        pvDns[host] = new KeyValuePair<bool, DateTime>(ok, DateTime.UtcNow);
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

    // The page showed the address and the user clicked "Open in browser".
    void PvExternal(string url)
    {
        LaunchUrl(ExternalUrl.Safe(url));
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
        // Ctrl and a letter stays with the preview: copy, paste, undo, select all.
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

    // ---- Console and network log, through the web view itself: no debugging port is open ----

    void PvCdp()
    {
        _ = PvCdpAsync();
    }

    // Turns the log on while the panel is open or agents may read it, else off.
    async Task PvCdpAsync()
    {
        bool want = pcore != null && (pvPanel || PvAgentAllowed);
        if (want == pvCdpOn || pcore == null)
            return;
        pvCdpOn = want;
        var c = pcore;
        try
        {
            if (want)
            {
                // The frames come first, because Runtime.enable reports right away what runs in them.
                PvHist.Clear();
                await c.CallDevToolsProtocolMethodAsync("Page.enable", "{}");
                PvHist.FrameTree(await c.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}"));
                await c.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
                await c.CallDevToolsProtocolMethodAsync("Log.enable", "{}");
                // Zero sizes: the content of answers is not kept.
                await c.CallDevToolsProtocolMethodAsync(
                    "Network.enable",
                    "{\"maxTotalBufferSize\":0,\"maxResourceBufferSize\":0,\"maxPostDataSize\":0}"
                );
            }
            else
            {
                await c.CallDevToolsProtocolMethodAsync("Network.disable", "{}");
                await c.CallDevToolsProtocolMethodAsync("Log.disable", "{}");
                await c.CallDevToolsProtocolMethodAsync("Runtime.disable", "{}");
                await c.CallDevToolsProtocolMethodAsync("Page.disable", "{}");
                pvPending.Clear();
                pvPendingOrder.Clear();
                pvStartTs.Clear();
                pvHistory?.Clear();
            }
        }
        catch (Exception ex)
        {
            pvLastError = "Console capture: " + ex.Message;
            PvState();
        }
    }

    // What a signed-in preview does before the user allowed agents stays hidden from them for good.
    bool PvAgentMayTag => !PvSignedIn || PvAgentAllowed;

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

    void PvAddConsole(string level, string text, string url, int line, bool agentOk)
    {
        pvCons.Add(
            new ConsoleEntry
            {
                time = Now(),
                level = level,
                text = PreviewRedact.Text(text, PreviewRedact.MaxText),
                url = PreviewRedact.Url(url),
                line = line,
                agentOk = agentOk && PvAgentMayTag,
            },
            (x, s) => x.seq = s
        );
        PvPushSoon();
    }

    void PvOnConsole(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var r = d.RootElement;
                var sb = new StringBuilder();
                var args = Jo(r, "args");
                if (args.ValueKind == JsonValueKind.Array)
                    foreach (var a in args.EnumerateArray())
                    {
                        if (sb.Length > PreviewRedact.MaxText)
                            break;
                        if (sb.Length > 0)
                            sb.Append(' ');
                        var v = Jo(a, "value");
                        if (v.ValueKind == JsonValueKind.String)
                            sb.Append(v.GetString());
                        else if (v.ValueKind != JsonValueKind.Undefined)
                            sb.Append(v.GetRawText());
                        else
                        {
                            string desc = Js(a, "description");
                            sb.Append(desc.Length > 0 ? desc : Js(a, "type"));
                        }
                    }
                string type = Js(r, "type");
                string level =
                    type == "error" || type == "assert" ? "error"
                    : type == "warning" ? "warn"
                    : type == "debug" ? "debug"
                    : "info";
                var fr = Jo(Jo(r, "stackTrace"), "callFrames");
                string url = "";
                int line = 0;
                if (fr.ValueKind == JsonValueKind.Array && fr.GetArrayLength() > 0)
                {
                    url = Js(fr[0], "url");
                    line = Ji(fr[0], "lineNumber") + 1;
                }
                PvAddConsole(level, sb.ToString(), url, line, PvHist.ConsoleOk(json));
            }
        }
        catch { }
    }

    void PvOnException(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var x = Jo(d.RootElement, "exceptionDetails");
                string desc = Js(Jo(x, "exception"), "description");
                if (desc.Length == 0)
                    desc = Js(x, "text");
                PvAddConsole("error", "Uncaught " + desc, Js(x, "url"), Ji(x, "lineNumber") + 1, PvHist.ExceptionOk(json));
            }
        }
        catch { }
    }

    void PvOnLog(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var x = Jo(d.RootElement, "entry");
                string lv = Js(x, "level");
                PvAddConsole(
                    lv == "error" ? "error"
                        : lv == "warning" ? "warn"
                        : lv == "verbose" ? "debug"
                        : "info",
                    Js(x, "text"),
                    Js(x, "url"),
                    Ji(x, "lineNumber") + 1,
                    PvHist.LogOk(json)
                );
            }
        }
        catch { }
    }

    // Follows every request until it ends. Only failed, blocked and slow ones go into the log, without headers or content.
    void PvOnNet(string kind, string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var r = d.RootElement;
                string id = Js(r, "requestId");
                if (id.Length == 0)
                    return;
                double ts = Jo(r, "timestamp").ValueKind == JsonValueKind.Number ? Jo(r, "timestamp").GetDouble() : 0;
                if (kind == "req")
                {
                    var q = Jo(r, "request");
                    if (!pvPending.ContainsKey(id))
                    {
                        pvPendingOrder.Enqueue(id);
                        while (pvPendingOrder.Count > MaxPendingRequests)
                        {
                            var old = pvPendingOrder.Dequeue();
                            pvPending.Remove(old);
                            pvStartTs.Remove(old);
                        }
                    }
                    pvPending[id] = new NetEntry
                    {
                        method = Js(q, "method"),
                        url = PreviewRedact.Url(Js(q, "url")),
                        type = Js(r, "type"),
                    };
                    if (!pvStartTs.ContainsKey(id))
                        pvStartTs[id] = ts;
                    PvHist.Request(json);
                    if (!PvAgentMayTag)
                        PvHist.HideRequests(new[] { id });
                    return;
                }
                if (!pvPending.TryGetValue(id, out var ne))
                    return;
                if (kind == "resp")
                {
                    var rs = Jo(r, "response");
                    ne.status = Ji(rs, "status");
                    ne.mime = PreviewRedact.Cap(Js(rs, "mimeType"), 80);
                    if (Js(rs, "statusText") == BlockedText)
                        ne.blocked = true;
                    if (ne.type.Length == 0)
                        ne.type = Js(r, "type");
                    return;
                }
                pvStartTs.TryGetValue(id, out double t0);
                ne.ms = t0 > 0 && ts >= t0 ? (long)((ts - t0) * 1000) : 0;
                pvPending.Remove(id);
                pvStartTs.Remove(id);
                if (kind == "fail")
                {
                    ne.error = PreviewRedact.Cap(
                        Js(r, "errorText") + (Js(r, "blockedReason").Length > 0 ? " (" + Js(r, "blockedReason") + ")" : ""),
                        200
                    );
                    if (Jo(r, "canceled").ValueKind == JsonValueKind.True && ne.error.Length == 0)
                        ne.error = "canceled";
                }
                if (kind == "fail" || ne.status >= 400 || ne.blocked || ne.ms >= SlowRequestMs)
                {
                    ne.time = Now();
                    ne.agentOk = PvHist.RequestOk(id);
                    pvNet.Add(ne, (x, s) => x.seq = s);
                    PvPushSoon();
                }
            }
        }
        catch { }
    }

    // The open panel gets new entries at most four times a second.
    void PvPushSoon()
    {
        if (!pvPanel)
            return;
        if (pvPushTimer == null)
        {
            pvPushTimer = new System.Windows.Forms.Timer { Interval = 250 };
            pvPushTimer.Tick += (s, e) =>
            {
                pvPushTimer.Stop();
                PvPushLogs(false);
            };
        }
        if (!pvPushTimer.Enabled)
            pvPushTimer.Start();
    }

    void PvPushLogs(bool all)
    {
        var cons = pvCons.Since(all ? 0 : pvSentCons, all ? 1000 : 300, x => x.seq);
        var net = pvNet.Since(all ? 0 : pvSentNet, all ? 500 : 200, x => x.seq);
        pvSentCons = pvCons.LastSeq;
        pvSentNet = pvNet.LastSeq;
        PvPost(
            new
            {
                t = "preview",
                ev = "log",
                reset = all,
                console = cons,
                net,
            }
        );
    }

    string PvConsoleText(long since, int limit)
    {
        var sb = new StringBuilder();
        foreach (var x in pvCons.Since(since, limit, e => e.seq))
            sb.Append(x.time)
                .Append(' ')
                .Append(x.level.ToUpperInvariant())
                .Append(' ')
                .Append(x.text)
                .Append(x.url.Length > 0 ? "  (" + x.url + ":" + x.line + ")" : "")
                .Append("\r\n");
        return sb.ToString();
    }

    // ---- Reload when a file in the folder changes (off unless the user turns it on) ----

    void PvWatch(string dir)
    {
        try
        {
            if (pvWatcher != null)
            {
                pvWatcher.EnableRaisingEvents = false;
                pvWatcher.Dispose();
            }
        }
        catch { }
        pvWatcher = null;
        if (string.IsNullOrEmpty(dir) || !SafePath.IsLocalDrivePath(dir) || !Directory.Exists(dir) || pcore == null)
            return;
        try
        {
            if (pvWatchDebounce == null)
            {
                pvWatchDebounce = new System.Windows.Forms.Timer { Interval = 400 };
                pvWatchDebounce.Tick += (s, e) =>
                {
                    pvWatchDebounce.Stop();
                    try
                    {
                        pcore?.Reload();
                    }
                    catch { }
                };
            }
            var fw = new FileSystemWatcher(dir)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                InternalBufferSize = 16384,
            };
            FileSystemEventHandler h = (s, e) =>
            {
                string p = e.FullPath ?? "";
                if (
                    p.IndexOf("\\node_modules\\", StringComparison.OrdinalIgnoreCase) >= 0
                    || p.IndexOf("\\.git\\", StringComparison.OrdinalIgnoreCase) >= 0
                )
                    return;
                try
                {
                    BeginInvoke(
                        new Action(() =>
                        {
                            pvWatchDebounce.Stop();
                            pvWatchDebounce.Start();
                        })
                    );
                }
                catch { }
            };
            fw.Changed += h;
            fw.Created += h;
            fw.Deleted += h;
            fw.Renamed += (s, e) => h(s, e);
            fw.EnableRaisingEvents = true;
            pvWatcher = fw;
        }
        catch
        {
            pvWatcher = null;
        }
    }

    // ---- Pictures and text of the page ----

    static string PvShotsPath => Path.Combine(Profile.LocalDir, "preview-shots");

    static void PvCleanShots(bool all)
    {
        CleanShots(PvShotsPath, all ? 0 : MaxShots, ShotMinutes);
    }

    bool pvAgentBusy;

    // Saves the picture in a folder that only the user can open, and returns its path.
    async Task<string> PvShot(int width, bool full)
    {
        return PvSaveShot(await PvShotPng(width, full), width, full);
    }

    // 0 stands for the width it is shown with.
    static int PvShotWidth(int width)
    {
        return width > 0 ? Math.Clamp(width, 200, 3840) : 0;
    }

    static string PvSaveShot(byte[] png, int width, bool full)
    {
        PvCleanShots(false);
        int w = PvShotWidth(width);
        string file = Path.Combine(
            PrivateFolder(PvShotsPath),
            "preview-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + (w > 0 ? "-w" + w : "") + (full ? "-full" : "") + ".png"
        );
        File.WriteAllBytes(file, png);
        var cleanUp = new System.Windows.Forms.Timer { Interval = ShotMinutes * 60 * 1000 + 2000 };
        cleanUp.Tick += (s, e) =>
        {
            cleanUp.Dispose();
            PvCleanShots(false);
        };
        cleanUp.Start();
        return file;
    }

    static bool PvWake(CoreWebView2 c)
    {
        try
        {
            if (!c.IsSuspended)
                return false;
            c.Resume();
            return true;
        }
        catch
        {
            return false;
        }
    }

    // The page as a PNG, in memory only. width is in CSS pixels; full takes the whole length of the page.
    async Task<byte[]> PvShotPng(int width, bool full)
    {
        if (pcore == null)
            throw new InvalidOperationException("no preview is open");
        var c = pcore;
        bool resumed = PvWake(c);
        pvAgentBusy = true;
        try
        {
            int w = PvShotWidth(width);
            string mjson = await c.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}");
            int vw,
                vh,
                ch;
            using (var d = JsonDocument.Parse(mjson))
            {
                var lv = Jo(d.RootElement, "cssLayoutViewport");
                vw = Ji(lv, "clientWidth");
                vh = Ji(lv, "clientHeight");
                var cs = Jo(d.RootElement, "cssContentSize");
                ch = cs.ValueKind == JsonValueKind.Object && cs.TryGetProperty("height", out var hv) ? (int)hv.GetDouble() : vh;
            }
            if (w > 0)
                await c.CallDevToolsProtocolMethodAsync(
                    "Emulation.setDeviceMetricsOverride",
                    JsonSerializer.Serialize(
                        new
                        {
                            width = w,
                            height = Math.Max(300, vh > 0 ? vh : 900),
                            deviceScaleFactor = 1,
                            mobile = false,
                        }
                    )
                );
            try
            {
                string args;
                if (full)
                {
                    string m2 = await c.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}");
                    using (var d = JsonDocument.Parse(m2))
                    {
                        var cs = Jo(d.RootElement, "cssContentSize");
                        if (cs.ValueKind == JsonValueKind.Object && cs.TryGetProperty("height", out var hv))
                            ch = (int)hv.GetDouble();
                    }
                    int fw = w > 0 ? w : Math.Max(1, vw);
                    args = JsonSerializer.Serialize(
                        new
                        {
                            format = "png",
                            captureBeyondViewport = true,
                            clip = new
                            {
                                x = 0,
                                y = 0,
                                width = fw,
                                height = Math.Clamp(ch, 1, MaxShotHeight),
                                scale = 1,
                            },
                        }
                    );
                }
                else
                    args = "{\"format\":\"png\"}";
                string res = await c.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", args);
                string b64;
                using (var d = JsonDocument.Parse(res))
                    b64 = Js(d.RootElement, "data");
                if (b64.Length == 0)
                    throw new InvalidOperationException("no image");
                if (b64.Length > 20 * 1024 * 1024)
                    throw new InvalidOperationException("image too large (over 15 MB)");
                return Convert.FromBase64String(b64);
            }
            finally
            {
                if (w > 0)
                    try
                    {
                        await c.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");
                    }
                    catch { }
            }
        }
        finally
        {
            pvAgentBusy = false;
            if (resumed && !pvShown)
                PvSuspendSoon();
        }
    }

    async void PvUserShot()
    {
        bool signed = PvSignedIn;
        try
        {
            byte[] png = await PvShotPng(0, false);
            signed |= PvSignedIn;
            string f = signed ? null : PvSaveShot(png, 0, false); // a signed-in page is never written to the disk
            using (var ms = new MemoryStream(png))
            using (var img = Image.FromStream(ms))
                Clipboard.SetImage(img);
            PvNotice(
                signed
                    ? "Screenshot copied to the clipboard"
                    : "Screenshot copied to the clipboard (" + Path.GetFileName(f) + ", deleted after 10 minutes)"
            );
        }
        catch (Exception ex)
        {
            PvNotice("Screenshot failed: " + ex.Message);
        }
    }

    // The text of the page from its accessibility tree, so no script runs in the page.
    async Task<string> PvText()
    {
        if (pcore == null)
            throw new InvalidOperationException("no preview is open");
        var c = pcore;
        bool resumed = PvWake(c);
        try
        {
            await c.CallDevToolsProtocolMethodAsync("Accessibility.enable", "{}");
            string j = await c.CallDevToolsProtocolMethodAsync("Accessibility.getFullAXTree", "{}");
            await c.CallDevToolsProtocolMethodAsync("Accessibility.disable", "{}");
            return PreviewAx.Outline(j, MaxTextBytes);
        }
        finally
        {
            if (resumed && !pvShown)
                PvSuspendSoon();
        }
    }

    // Waits until the current navigation ends, at most ms.
    Task<bool> PvWaitNav(int ms)
    {
        var tcs = new TaskCompletionSource<bool>();
        pvNavWaiters.Add(ok => tcs.TrySetResult(ok));
        Task.Delay(ms).ContinueWith(_ => tcs.TrySetResult(false));
        return tcs.Task;
    }

    // The window calls this when the window closes. No picture stays behind.
    void PreviewShutdown()
    {
        PvWatch(null);
        PvCleanShots(true);
    }
}
