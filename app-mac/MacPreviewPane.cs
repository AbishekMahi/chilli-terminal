using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using WebKit;

// The preview of one session on a Mac, with the messages of app/PreviewPane.cs. It is a web view of its own over a box that the
// page reserves, without any part of Chilli in it. Addresses are judged before opening, at every navigation, and by a block list
// of WebKit for everything that a page loads. While it sleeps only its address is left. What agents may do is in
// MacPreviewAgent.cs and MacPreviewLab.cs, staying signed in in MacPreviewSignin.cs.
partial class MainForm
{
    sealed partial class PreviewPane : IDisposable
    {
        readonly MainForm f;
        public readonly int Session,
            Tab;
        PvView pv; // null while no page is open, and while it sleeps
        PvNav pvNav;
        IDisposable pvTitle,
            pvUrlSeen;
        bool pvCreating,
            pvPanel,
            pvNavigated,
            pvWantShow,
            pvAway = true,
            pvMax, // the preview fills the window, so Esc belongs to Chilli
            pvWaiting, // nothing of the page has come yet
            pvWeb; // it shows a website: a preview of its own, and nothing of this Mac opens in it
        int pvGen,
            pvHttp; // the answer of the server when it was an error
        string pvPending,
            pvSleepUrl, // the address of a preview that sleeps
            pvFileRoot,
            pvFail = "", // why there is no page to show (PreviewFail)
            pvLastError = "";
        object pvCert; // the certificate that was not trusted
        long pvLoadMs = -1,
            pvHiddenAt = Environment.TickCount64;
        double pvZoom = 1;
        CGRect pvRect = new CGRect(0, 0, HiddenWidth, HiddenHeight);
        const int HiddenWidth = 1280,
            HiddenHeight = 800; // the size of a page that an agent opened and nobody has looked at yet
        string pvGoing; // the address that the page is about to open, for a tab that waits for it
        WKNavigation pvNavNow; // the newest one, so that the end of one before it does not count
        readonly HashSet<string> pvNames = new HashSet<string>(); // names of the allow list that lead to this Mac or a private network
        readonly Ring<ConsoleEntry> pvCons = new Ring<ConsoleEntry>(1000);
        readonly Ring<NetEntry> pvNet = new Ring<NetEntry>(500);
        long pvSentCons,
            pvSentNet;
        Timer pvPush;
        readonly System.Diagnostics.Stopwatch pvLoadWatch = new System.Diagnostics.Stopwatch();
        FileSystemWatcher pvWatcher;
        Timer pvDebounce;
        readonly PreviewRetry pvRetry;

        public PreviewPane(MainForm form, int session, int tab)
        {
            f = form;
            Session = session;
            Tab = tab;
            pvRetry = new PreviewRetry(
                () =>
                    pv != null && PvSeen && PreviewFail.Retries(pvFail) && pvNav.Last != null
                        ? PreviewUrl.Check(pvNav.Last, f.PvAllowHosts())
                        : null,
                PvReload
            );
            PvWireMore((name, handle) => pvOn[name] = handle);
        }

        PreviewUrlResult PvCheck(string url)
        {
            return PreviewUrl.Check(url, f.PvAllowHosts(), pvWeb);
        }

        bool PvSeen => !pvAway && !f.pvMinHidden;
        public bool Awake => pv != null || pvCreating;
        public bool ShowsWebsite => pvWeb;

        public PreviewSleep.Item SleepItem(int id = 0)
        {
            return new PreviewSleep.Item
            {
                Id = id,
                HiddenAt = pvHiddenAt,
                Hidden = !PvSeen,
                Busy = pvAgentUses > 0 || pvCreating || pvLoadWatch.IsRunning,
                LosesSignin = pvImported,
                Stays = pvSecret,
            };
        }

        public void Dispose()
        {
            pvRetry.Dispose();
            pvPush?.Dispose();
            pvDebounce?.Dispose();
            pvKeepT?.Dispose();
        }

        void PvPost(object o)
        {
            f.PvPost(o, Session, Tab);
        }

        string PvUrl => pv?.Url?.AbsoluteString ?? "";

        public void PvState()
        {
            string at = PvUrl;
            // a page that did not open has no address of its own
            if (pvFail.Length > 0 || pvWaiting || at.Length == 0)
                at = pvNav?.Last ?? at;
            PvPost(
                new
                {
                    ev = "state",
                    open = pv != null,
                    creating = pvCreating,
                    asleep = pv == null && !pvCreating && pvSleepUrl != null,
                    url = pvPending ?? (at.Length > 0 ? at : pvSleepUrl ?? ""),
                    title = pv != null ? TextClean.Clean(pv.Title ?? "", 300) : "",
                    back = pv?.CanGoBack ?? false,
                    fwd = pv?.CanGoForward ?? false,
                    loading = pvLoadWatch.IsRunning,
                    loadMs = pvLoadMs,
                    waiting = pvWaiting && pvNavigated,
                    fail = pvFail,
                    http = pvHttp,
                    cert = pvCert,
                    blocked = pvBlocked,
                    blockedHosts = pvBlockedHosts.ToArray(),
                    blockedSome = true, // only what the page itself notices is counted
                    external = f.PvSites,
                    web = pvWeb,
                    agent = PvAgentAllowed,
                    act = PvAgentMayAct,
                    agentWeb = f.pvYes.Web(Session),
                    agentAlways = f.pvYes.Always,
                    agentHold = f.PvHoldNow(Session),
                    agentRisk = f.PvRiskNow(Session),
                    panel = pvPanel,
                    engine = "shared",
                    watch = pvWatcher != null,
                    error = pvLastError,
                    keep = PvKeepsHere,
                    keepWeb = f.PvKeepWeb,
                    imported = pvImported,
                    signed = PvSignedIn,
                    secret = pvSecret,
                    lab = pvLab,
                    passwords = false,
                    signGen = pvSignGen,
                    agentPaused = f.pvYes.Sees(Session) && !PvAgentAllowed,
                    busy = f.pvKeepBusy,
                    blank = pv != null && !pvNavigated,
                    suspended = false,
                }
            );
        }

        public void OnPage(string op, JsonElement r)
        {
            string S(string k)
            {
                return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            }
            double D(string k)
            {
                return
                    r.TryGetProperty(k, out var v)
                    && v.ValueKind == JsonValueKind.Number
                    && v.TryGetDouble(out double d)
                    && double.IsFinite(d)
                    ? d
                    : 0;
            }
            bool B(string k)
            {
                return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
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
                case "rect":
                    // a hidden page keeps its last size, so that nothing in it moves
                    if (B("show"))
                    {
                        pvRect = new CGRect(D("x"), D("y"), Math.Max(0, D("w")), Math.Max(0, D("h")));
                        pvZoom = Math.Max(MinZoom, Math.Min(MaxZoom, D("zoom") > 0 ? D("zoom") : 1));
                        pvCssW = (int)D("cw");
                        pvCssH = (int)D("ch");
                    }
                    pvMax = B("max");
                    PvCursorFrom(r);
                    pvWantShow = B("show") && pvRect.Width > 4 && pvRect.Height > 4;
                    if (B("away") && !pvAway)
                        pvLastSeen = pv == null ? "" : PvUrl;
                    pvAway = B("away");
                    if (pvAway)
                        pvMax = false;
                    PvPlace();
                    f.PvSleepSome();
                    break;
                case "wake":
                    PvWakeUp();
                    break;
                case "nav":
                    if (pv == null)
                    {
                        // its page ended, or it sleeps
                        if (S("dir") == "reload")
                            PvWakeUp();
                        break;
                    }
                    switch (S("dir"))
                    {
                        case "back":
                            pv.GoBack();
                            break;
                        case "forward":
                            pv.GoForward();
                            break;
                        case "reload":
                            PvReload();
                            break;
                        case "stop":
                            pv.StopLoading();
                            break;
                    }
                    break;
                case "panel":
                    pvPanel = B("on");
                    PvCdp();
                    if (pvPanel)
                        PvLogs(true);
                    break;
                case "clear":
                    pvCons.Clear();
                    pvNet.Clear();
                    pvSentCons = pvCons.LastSeq;
                    pvSentNet = pvNet.LastSeq;
                    break;
                case "trustCert":
                {
                    string key = S("key"),
                        fp = S("fp");
                    if (pv != null && key.Length > 0 && fp.Length == 64 && key == pvNav.BadKey && fp == pvNav.BadFp)
                    {
                        f.pvTrusted[key] = fp;
                        if (pvNav.BadUrl != null)
                            PvOpen(pvNav.BadUrl, PvBy.Reopen);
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
                    PvStill((int)D("n"));
                    break;
                case "pickSave":
                    PvPickSave();
                    break;
                case "shot":
                    PvShot();
                    break;
                case "copyLog":
                {
                    var sb = new StringBuilder();
                    foreach (var x in pvCons.Since(0, 1000, e => e.seq))
                        sb.Append(x.time)
                            .Append(' ')
                            .Append(x.level.ToUpperInvariant())
                            .Append(' ')
                            .Append(x.text)
                            .Append(x.url.Length > 0 ? "  (" + x.url + ":" + x.line + ")" : "")
                            .Append('\n');
                    Clipboard.SetText(sb.Length > 0 ? sb.ToString() : "(empty)");
                    f.PostLater(new { t = "toast", text = "Preview console log copied" });
                    break;
                }
                case "watch":
                    PvWatch(B("on") ? S("dir") : null);
                    PvState();
                    break;
                case "logs":
                    PvLogs(true);
                    break;
                case "importGo":
                    PvImportGo(S("id"), PvImportHosts(r));
                    break;
            }
        }

        void PvNotice(string text)
        {
            PvPost(new { ev = "notice", text });
        }

        // ---- Open and close ----

        // web: the user opens a website. It gets a preview of its own, so that it never meets the pages of this Mac.
        async void PvOpen(string raw, PvBy by, bool web = false)
        {
            var c = PvOpenChecked(raw, by, ref web);
            if (c == null)
                return;
            if (web != pvWeb)
            {
                PvEnd();
                pvWeb = web;
            }
            int gen = ++pvGen;
            pvPending = c.Url;
            pvSleepUrl = null;
            pvLastError = pvFail = "";
            if (pv == null)
            {
                pvCreating = true;
                PvState();
            }
            try
            {
                // "localhost" and the names of the allow list must lead to this Mac or a private network.
                if (!web && c.Kind == "http" && PreviewUrl.Ipv4(c.Host) == null && !c.Host.Contains(':'))
                {
                    bool local = c.Cls == "loopback",
                        ok;
                    try
                    {
                        var a = await System.Net.Dns.GetHostAddressesAsync(c.Host).WaitAsync(TimeSpan.FromSeconds(3));
                        ok = PreviewUrl.AddressesOk(a) && (!local || a.All(System.Net.IPAddress.IsLoopback));
                    }
                    catch
                    {
                        ok = local; // the name service often does not know *.localhost, but WebKit does
                    }
                    if (gen != pvGen)
                        return;
                    if (!ok)
                    {
                        pvPending = null;
                        pvNames.Remove(c.Host);
                        PvRefuse(
                            c.Url,
                            local
                                ? "this Mac leads localhost to another computer"
                                : "this name does not lead to this Mac or a private network"
                        );
                        PvNavDone(false);
                        return;
                    }
                    if (!local)
                        pvNames.Add(c.Host);
                }
                if (PvKeeps)
                {
                    await f.pvKeepClosing; // a preview that is closing now saves its sign-ins first
                    if (gen != pvGen)
                        return;
                }
                if (by == PvBy.Agent && !PvAgentAllowed)
                {
                    pvPending = null;
                    PvNavDone(false);
                    return;
                }
                pvFileRoot = c.Kind == "file" ? Path.GetDirectoryName(c.Path) : null;
                if (pv == null)
                    PvMake();
                PvRules(() =>
                {
                    if (gen != pvGen || pv == null)
                        return;
                    pvPending = null;
                    pvNavigated = true;
                    pvNav.Last = pvGoing = c.Url;
                    if (c.Kind == "file")
                    {
                        if (!File.Exists(c.Path))
                        {
                            PvFailed(PreviewFail.Missing);
                            return;
                        }
                        // WebKit keeps the page inside its folder. In the top folder of the disk it gets only itself.
                        pvNavNow = pv.LoadFileUrl(
                            NSUrl.CreateFileUrl(c.Path, false, null),
                            NSUrl.CreateFileUrl(pvFileRoot == "/" ? c.Path : pvFileRoot, pvFileRoot != "/", null)
                        );
                    }
                    else
                    {
                        var ask = new NSMutableUrlRequest(new NSUrl(c.Url));
                        if (pvLab && pvHeaders != null)
                            foreach (var x in pvHeaders)
                                ask[x.Key] = x.Value;
                        pvNavNow = pv.LoadRequest(ask);
                    }
                });
            }
            catch (Exception e)
            {
                pvPending = null;
                pvLastError = "Could not start the preview: " + e.Message;
                MacLog.Write("preview", e);
                PvNavDone(false);
            }
            finally
            {
                if (gen == pvGen)
                    pvCreating = false;
                PvState();
            }
        }

        // Whoever waits for the page may go on. Not while the next address is on its way already.
        void PvNavDone(bool ok)
        {
            pvNavSeq++;
            if (pvPending != null)
                return;
            foreach (var a in pvNavWaiters.ToArray())
                a(ok);
            pvNavWaiters.Clear();
        }

        void PvReload()
        {
            if (pv == null)
            {
                PvWakeUp();
                return;
            }
            // a page that did not open has no address of its own
            if (pv.Url == null || pvFail.Length > 0)
            {
                if (pvNav.Last != null)
                    PvOpen(pvNav.Last, PvBy.Reopen, pvWeb);
            }
            else
            {
                var w = pv;
                PvRules(() => pvNavNow = w.Reload()); // the list is another one after agents were allowed
            }
        }

        void PvMake()
        {
            var c = new WKWebViewConfiguration { WebsiteDataStore = PvStore(), ProcessPool = new WKProcessPool() };
            c.Preferences.JavaScriptCanOpenWindowsAutomatically = false;
            var nav = new PvNav(this);
            PvTake(
                new PvView(this, new CGRect(0, 0, 10, 10), c)
                {
                    Hidden = true,
                    NavigationDelegate = nav,
                    UIDelegate = nav,
                },
                nav
            );
        }

        // Private: the tabs of one session share it, but never a website with a page of this Mac, and an incognito tab only with
        // those of its own name. With "Stay signed in" the two kept ones (MacPreviewSignin.cs).
        WKWebsiteDataStore PvStore()
        {
            if (PvKeeps)
                return f.PvKeptStore(pvWeb);
            if (pvImported) // imported sign-ins are for this tab alone
                return WKWebsiteDataStore.NonPersistentDataStore;
            return f.pvPanes.Values.FirstOrDefault(p =>
                    p != this
                    && p.pv != null
                    && !p.pvKept
                    && !p.pvImported
                    && p.Session == Session
                    && p.pvWeb == pvWeb
                    && p.pvSecret == pvSecret
                    && (!pvSecret || pvContext.Length > 0 && pvContext == p.pvContext && pvLab == p.pvLab)
                )?.pv.Configuration.WebsiteDataStore
                ?? WKWebsiteDataStore.NonPersistentDataStore;
        }

        // This tab gets the view: one of its own, or the one of a window that a page opened (MacPreviewLab.cs).
        void PvTake(PvView w, PvNav nav)
        {
            pv = w;
            w.P = this;
            pvNav = nav;
            nav.P = this;
            pvAt = "about:blank";
            pcore = new CoreWebView2(this, w);
            var u = w.Configuration.UserContentController;
            u.AddScriptMessageHandler(nav, "pvlog");
            if (pvLab)
                u.AddScriptMessageHandler(nav, "pvstep");
            PvScripts();
            w.AllowsMagnification = false;
            w.AllowsBackForwardNavigationGestures = false;
            w.AllowsLinkPreview = false;
            if (OperatingSystem.IsMacOSVersionAtLeast(13, 3))
                w.Inspectable = f.CfgBool("preview.devtools", false);
            pvTitle = w.AddObserver(
                "title",
                NSKeyValueObservingOptions.New,
                _ =>
                {
                    if (pv != null && !pvLoadWatch.IsRunning)
                        PvState();
                }
            );
            // a page that changes its address by itself; while one loads, the new address is not yet that of the page
            pvUrlSeen = w.AddObserver(
                "URL",
                NSKeyValueObservingOptions.New,
                _ =>
                {
                    if (pv != w || w.IsLoading || w.Url == null)
                        return;
                    pvAt = w.Url.AbsoluteString;
                    PvState();
                }
            );
            if (TestHidden)
                MacNative.KeepDrawing(w.Handle);
            f.win.ContentView.AddSubview(w, NSWindowOrderingMode.Above, f.web);
            pvNavigated = false;
            pvWaiting = true;
            pvKept = PvKeeps;
            if (pvKept)
                PvKeepWatch(true);
            PvCdp();
            PvPlace();
            f.PvSleepSome();
        }

        void PvFailed(string kind)
        {
            pvLoadWatch.Stop();
            pvWaiting = false;
            pvFail = kind;
            PvNavDone(false);
            PvState();
            if (PvSeen && PreviewFail.Retries(kind))
                pvRetry.Start();
        }

        void PvEnd()
        {
            PvPickDone();
            PvAskEnd(false, null);
            PvPanelDrop();
            pvRetry.Stop();
            pvGen++;
            PvWatch(null);
            var w = pv;
            var c = pcore;
            pv = null;
            pcore = null;
            pvPending = pvGoing = null;
            pvNavNow = null;
            pvCreating = false;
            pvLoadWatch.Reset();
            pvWebChecked = pvFreshFirst = false;
            if (w != null)
            {
                pvTitle?.Dispose();
                pvUrlSeen?.Dispose();
                pvTitle = pvUrlSeen = null;
                if (pvKept)
                {
                    PvKeepWatch(false);
                    f.pvKeepClosing = Task.WhenAll(f.pvKeepClosing, PvKeepSessions(c));
                }
                bool had = f.win.FirstResponder is NSView v && v.IsDescendantOf(w);
                w.StopLoading();
                w.NavigationDelegate = null;
                w.UIDelegate = null;
                var u = w.Configuration.UserContentController;
                u.RemoveScriptMessageHandler("pvlog");
                u.RemoveScriptMessageHandler("pvstep");
                u.RemoveAllUserScripts();
                w.RemoveFromSuperview();
                w.Dispose();
                if (had)
                    f.win.MakeFirstResponder(f.web);
            }
            pvNav = null;
            pvKept = false;
            pvImported = false;
            PvSignChanged();
            pvCons.Clear();
            pvNet.Clear();
            pvAll.Clear();
            PvMoreEnded();
            pvPageScripts.Clear();
            pvHeaders = null;
            PvNetEnded();
            pvBlocked = 0;
            pvBlockedHosts.Clear();
            pvRealDown = pvDragging = false;
            pvSentCons = pvCons.LastSeq;
            pvSentNet = pvNet.LastSeq;
            pvNavigated = false;
            pvFileRoot = null;
            pvNames.Clear();
            pvLoadMs = -1;
            pvLastError = pvFail = "";
            pvHttp = 0;
            pvCert = null;
            pvWaiting = false;
            PvNavDone(false);
        }

        public void PvClose()
        {
            PvEnd();
            pvWeb = false;
            pvSleepUrl = null;
            pvPanel = false;
            PvState();
        }

        // ---- Sleep: the web view goes, the address stays ----

        public void PvSleep()
        {
            string url = PvReopenUrl();
            PvEnd();
            pvSleepUrl = url;
            PvState();
            f.PvTrimLater();
        }

        string PvReopenUrl()
        {
            string u = pvPending ?? (PvUrl.Length > 0 ? PvUrl : pvNav?.Last) ?? pvSleepUrl;
            return u == "about:blank" ? null : u;
        }

        // Ends the page, also one that is just starting. The address stays.
        public Task PvEndKeepingAddress()
        {
            string url = PvReopenUrl();
            PvEnd();
            pvSleepUrl = url;
            return Task.CompletedTask;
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

        bool pvBehind;

        public void PvPlace()
        {
            if (PvSeen)
                pvHiddenAt = Environment.TickCount64;
            if (pv == null || pvSizing)
                return;
            if (PvSeen && PreviewFail.Retries(pvFail))
                pvRetry.Start();
            var h = f.win.ContentView.Bounds.Height;
            double z = f.web.PageZoom;
            var place = new CGRect(
                Math.Round(pvRect.X * z),
                f.win.ContentView.IsFlipped ? Math.Round(pvRect.Y * z) : h - Math.Round((pvRect.Y + pvRect.Height) * z),
                Math.Round(pvRect.Width * z),
                Math.Round(pvRect.Height * z)
            );
            if (pv.Frame != place)
                pv.Frame = place;
            if (Math.Abs((double)pv.PageZoom - pvZoom) > 0.001)
                pv.PageZoom = (nfloat)pvZoom;
            // a page that only an agent works with lies behind Chilli's own page
            bool behind = !pvWantShow && pvAgentUses > 0;
            if (behind != pvBehind)
            {
                pvBehind = behind;
                f.win.ContentView.AddSubview(pv, behind ? NSWindowOrderingMode.Below : NSWindowOrderingMode.Above, f.web);
            }
            bool hide = !pvWantShow && !behind;
            if (pv.Hidden != hide)
                pv.Hidden = hide;
            if (!pvWantShow && f.win.FirstResponder is NSView v && v.IsDescendantOf(pv))
                f.win.MakeFirstResponder(f.web);
            PvAskShow();
        }

        // ---- What a page may load ----

        // The block list for WebKit. First everything is blocked, then the allowed addresses are let through. The port and the slash
        // are part of the pattern, so "http://localhost:80@elsewhere/" does not match.
        internal static string PvRuleText(IEnumerable<string> hosts, bool external, string fileRoot, bool web = false)
        {
            const string port = "(:[0-9]+)?/";
            var rules = new List<object>();
            void R(string rx, string type)
            {
                rules.Add(
                    new Dictionary<string, object>
                    {
                        ["trigger"] = new Dictionary<string, object> { ["url-filter"] = rx },
                        ["action"] = new Dictionary<string, object> { ["type"] = type },
                    }
                );
            }
            const string ok = "ignore-previous-rules",
                no = "block";
            R(".*", no);
            if (external || web)
            {
                // Only public addresses. Other computers of the network stay blocked.
                R("^https?://", ok);
                R("^wss?://", ok);
                foreach (
                    var p in new[]
                    {
                        "0\\.",
                        "10\\.",
                        "192\\.168\\.",
                        "169\\.254\\.",
                        "172\\.1[6-9]\\.",
                        "172\\.2[0-9]\\.",
                        "172\\.3[01]\\.",
                        "100\\.6[4-9]\\.",
                        "100\\.[7-9][0-9]\\.",
                        "100\\.1[01][0-9]\\.",
                        "100\\.12[0-7]\\.",
                        "\\[",
                        "[^/]*@",
                        "[^/]*\\.local" + port,
                        "127\\.",
                        "[^/:]*\\." + port, // "localhost." is localhost too
                        "[^./:]+" + port,
                        "[^/]*\\.localhost" + port,
                        "[^/]*\\.lan" + port,
                        "[^/]*\\.home" + port,
                        "[^/]*\\.internal" + port,
                        "[^/]*\\.intranet" + port,
                        "[^/]*\\.corp" + port,
                        "[^/]*\\.home\\.arpa" + port,
                        "[^/]*\\.test" + port,
                    }
                )
                {
                    R("^https?://" + p, no);
                    R("^wss?://" + p, no);
                }
            }
            if (!web)
                foreach (
                    var h in new[] { "localhost", "[a-z0-9.-]+\\.localhost", "127\\.[0-9]+\\.[0-9]+\\.[0-9]+", "\\[::1\\]" }.Concat(
                        hosts.Select(h => h.Contains(':') ? "\\[" + h + "\\]" : h.Replace(".", "\\."))
                    )
                )
                {
                    R("^https?://" + h + port, ok);
                    R("^wss?://" + h + port, ok);
                }
            R("^data:", ok);
            R("^blob:", ok);
            R("^about:blank", ok);
            if (fileRoot != null && fileRoot != "/")
                R(
                    "^file://"
                        + Regex.Replace(
                            NSUrl.CreateFileUrl(fileRoot, true, null).AbsoluteString.Substring(7),
                            @"[^A-Za-z0-9/_%-]",
                            m => "\\" + m.Value
                        ),
                    ok
                );
            return JsonSerializer.Serialize(
                rules,
                new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }
            );
        }

        int pvRuleGen;

        // The block lists of WebKit do not see these connections, so a page does not get them.
        const string PvNoPeer =
            "for(const k of['RTCPeerConnection','webkitRTCPeerConnection','WebTransport'])try{delete window[k];if(window[k])Object.defineProperty(window,k,{value:undefined})}catch(e){}";

        // The list for a page. One that agents may read loads nothing from the allow list: it could show them what is there.
        string PvRulesFor(string url)
        {
            var hosts =
                PvAgentAllowed && url != null && PvAgentCheck(url).Ok
                    ? new string[0]
                    : f.PvAllowHosts().Where(h => !h.StartsWith("*") && PreviewUrl.HostClass(h) != "name").Concat(pvNames);
            return PvWithStops(PvRuleText(hosts, f.PvSites, pvFileRoot, pvWeb));
        }

        public void PvSitesNow() => PvRules(() => { });

        void PvRules(Action then)
        {
            if (pv == null)
                return;
            int gen = ++pvRuleGen;
            var w = pv;
            string text = PvRulesFor(pvPending ?? pvGoing ?? PvUrl);
            if (text == w.Rules)
            {
                then();
                return;
            }
            PvCompile(
                w,
                text,
                (list, err) =>
                {
                    if (pv != w || gen != pvRuleGen)
                        return;
                    var u = w.Configuration.UserContentController;
                    if (list == null)
                    {
                        w.Rules = null;
                        MacLog.Write("preview", new InvalidOperationException(err?.LocalizedDescription ?? "no rule list"));
                        PvClose();
                        pvLastError = "The preview could not set its block list, so nothing was opened";
                        PvState();
                        return;
                    }
                    u.RemoveAllContentRuleLists();
                    u.AddContentRuleList(list);
                    w.Rules = text;
                    w.RuleList = list;
                    then();
                }
            );
        }

        const int CompileMs = 10000;
        static Task pvCompiling = Task.CompletedTask; // lists are made one after the other
        static readonly HashSet<string> pvListNames = new HashSet<string>(StringComparer.Ordinal); // those in the store
        static WKContentRuleListStore pvListStore;

        // A store of this profile's own. What a run before left in it goes.
        static WKContentRuleListStore PvListStore()
        {
            if (pvListStore != null)
                return pvListStore;
            string dir = Path.Combine(Profile.LocalDir, "preview-rules");
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            using (var url = NSUrl.CreateFileUrl(dir, true, null))
                return pvListStore = WKContentRuleListStore.FromUrl(url);
        }

        async void PvCompile(PvView w, string text, Action<WKContentRuleList, NSError> done)
        {
            var before = pvCompiling;
            var mine = new TaskCompletionSource<bool>();
            pvCompiling = mine.Task;
            await Task.WhenAny(before, Task.Delay(CompileMs));
            string name = PreviewWords.RuleName(text);
            pvListNames.Add(name);
            PvListStore()
                .CompileContentRuleList(
                    name,
                    text,
                    (list, err) =>
                        f.BeginInvoke(
                            new Action(() =>
                            {
                                try
                                {
                                    done(list, err);
                                }
                                finally
                                {
                                    PvDropLists();
                                    mine.TrySetResult(true);
                                }
                            })
                        )
                );
        }

        // Lists that no page has any more. A page keeps the one it was given, also without the file.
        void PvDropLists()
        {
            var used = f
                .pvPanes.Values.Where(p => p.pv?.Rules != null)
                .Select(p => PreviewWords.RuleName(p.pv.Rules))
                .ToHashSet(StringComparer.Ordinal);
            foreach (string name in pvListNames.Where(x => !used.Contains(x)).ToList())
            {
                pvListNames.Remove(name);
                PvListStore().RemoveContentRuleList(name, _ => { });
            }
        }

        // ---- The view ----

        sealed class PvView : WKWebView
        {
            PreviewPane p;
            internal string Rules;
            internal WKContentRuleList RuleList;

            public PvView(PreviewPane x, CGRect r, WKWebViewConfiguration c)
                : base(r, c)
            {
                p = x;
            }

            internal PreviewPane P
            {
                set { p = value; }
            }

            public override bool BecomeFirstResponder()
            {
                if (p.PvKeepsKeyboard())
                {
                    p.PvGiveKeyboardBack();
                    return false;
                }
                return base.BecomeFirstResponder();
            }

            // Chilli's own shortcuts work while the preview has the keyboard. Copy, paste, select all and undo stay with the page.
            public override bool PerformKeyEquivalent(NSEvent e)
            {
                if (Window?.FirstResponder is NSView v && v.IsDescendantOf(this))
                {
                    var m = e.ModifierFlags;
                    bool cmd = m.HasFlag(NSEventModifierMask.CommandKeyMask),
                        ctrl = m.HasFlag(NSEventModifierMask.ControlKeyMask),
                        alt = m.HasFlag(NSEventModifierMask.AlternateKeyMask),
                        shift = m.HasFlag(NSEventModifierMask.ShiftKeyMask);
                    string k = (e.CharactersIgnoringModifiers ?? "").ToLowerInvariant();
                    switch (e.KeyCode)
                    {
                        case 48:
                            k = "tab";
                            break;
                        case 123:
                            k = "arrowleft";
                            break;
                        case 124:
                            k = "arrowright";
                            break;
                        case 125:
                            k = "arrowdown";
                            break;
                        case 126:
                            k = "arrowup";
                            break;
                        case 36:
                            k = "enter";
                            break;
                    }
                    if (k.Length > 0 && (cmd || ctrl) && !(cmd && !ctrl && !alt && (!shift && "cvxa".Contains(k) || k == "z")))
                    {
                        if (cmd && !ctrl && !alt && !shift && k == "r")
                        {
                            p.PvReload();
                            return true;
                        }
                        string combo = (cmd ? "cmd+" : "") + (ctrl ? "ctrl+" : "") + (alt ? "alt+" : "") + (shift ? "shift+" : "") + k;
                        if (p.f.pvKeys.Contains(combo) || PvBarKeys.Contains(combo))
                        {
                            p.PvPost(new { ev = "key", combo });
                            return true;
                        }
                    }
                }
                return base.PerformKeyEquivalent(e);
            }

            // While the preview fills the window, Esc brings the pane back.
            public override void KeyDown(NSEvent e)
            {
                const ushort escape = 53;
                if (p.pvMax && e.KeyCode == escape)
                    p.PvPost(new { ev = "key", combo = "escape" });
                else
                    base.KeyDown(e);
            }

            // Only copy, paste and navigation: no downloads and no new windows.
            public override void WillOpenMenu(NSMenu menu, NSEvent e)
            {
                var keep = new[]
                {
                    "WKMenuItemIdentifierCopy",
                    "WKMenuItemIdentifierPaste",
                    "WKMenuItemIdentifierGoBack",
                    "WKMenuItemIdentifierGoForward",
                    "WKMenuItemIdentifierReload",
                    "WKMenuItemIdentifierCopyLink",
                    "WKMenuItemIdentifierCopyImage",
                    "WKMenuItemIdentifierInspectElement",
                };
                foreach (var i in menu.Items)
                    if (!keep.Contains(i.Identifier ?? ""))
                        menu.RemoveItem(i);
            }
        }

        sealed class PvNav : NSObject, IWKNavigationDelegate, IWKUIDelegate, IWKScriptMessageHandler
        {
            PreviewPane p; // null while a new window waits for its tab
            bool dropped;
            readonly List<Action> waiting = new List<Action>();
            internal string Last,
                BadKey,
                BadFp,
                BadUrl;

            public PvNav(PreviewPane x)
            {
                p = x;
            }

            internal PreviewPane P
            {
                set { p = value; }
            }

            bool Mine(WKWebView w)
            {
                return p != null && p.pv == w && p.pvNav == this;
            }

            // The new window has its tab and its block list: what it wanted to open is judged now.
            internal void Go()
            {
                foreach (var x in waiting.ToArray())
                    x();
                waiting.Clear();
            }

            // It gets no tab. WebKit needs an answer all the same.
            internal void Drop()
            {
                dropped = true;
                Go();
            }

            [Export("webView:decidePolicyForNavigationAction:decisionHandler:")]
            public void Policy(WKWebView w, WKNavigationAction a, Action<WKNavigationActionPolicy> decide)
            {
                if (p == null && !dropped)
                {
                    waiting.Add(() => Policy(w, a, decide));
                    return;
                }
                string u = a.Request.Url?.AbsoluteString ?? "";
                if (!Mine(w))
                {
                    decide(WKNavigationActionPolicy.Cancel);
                    return;
                }
                if (a.TargetFrame != null && !a.TargetFrame.MainFrame)
                {
                    var v = PreviewUrl.Request(u, p.f.PvAllowHosts(), p.f.PvSites, p.pvFileRoot, out string h, p.pvWeb);
                    bool ok =
                        u == "about:srcdoc"
                        || u == "about:blank"
                        || (v == PreviewUrl.Verdict.Allow || v == PreviewUrl.Verdict.Dns && p.pvNames.Contains(h))
                            && !(p.PvAgentAllowed && p.PvAgentMayRead() && PreviewUrl.AgentSubBlocked(u, p.f.PvAllowHosts()));
                    if (!ok)
                        decide(WKNavigationActionPolicy.Cancel);
                    else
                        Named(w, u, decide, null);
                    return;
                }
                // what an agent clicks leads only where the agent may go itself
                var c = p.pvActing || p.pvLab ? p.PvAgentCheck(u) : p.PvCheck(u);
                bool popup = a.TargetFrame == null;
                if (a.ShouldPerformDownload)
                {
                    bool take = c.Ok && p.PvMayFetch;
                    decide(take ? WKNavigationActionPolicy.Download : WKNavigationActionPolicy.Cancel);
                    if (!take)
                        p.PvNotice("Download blocked: " + PreviewRedact.Url(u));
                    return;
                }
                if (!c.Ok && u != "about:blank")
                {
                    decide(WKNavigationActionPolicy.Cancel);
                    if (!p.PvFollow(u, p.pvActing))
                    {
                        p.PvBlockedNav(u, c.Why, popup);
                        p.PvNavDone(false);
                    }
                    return;
                }
                if (popup)
                {
                    decide(WKNavigationActionPolicy.Allow); // NewWindow says what becomes of it
                    return;
                }
                // A page of another folder, one with another block list, or a name that was not looked up yet, is opened from the start.
                bool again =
                    c.Ok
                    && (
                        PvIsName(c) && !p.pvNames.Contains(c.Host)
                        || c.Kind == "file" && Path.GetDirectoryName(c.Path) != p.pvFileRoot
                        || c.Kind == "http" && p.pvFileRoot != null
                        || p.PvRulesFor(u) != ((PvView)w).Rules
                    );
                if (again)
                {
                    decide(WKNavigationActionPolicy.Cancel);
                    p.f.BeginInvoke(new Action(() => p.PvOpen(u, PvBy.Reopen, p.pvWeb)));
                    return;
                }
                Last = c.Ok ? u : Last;
                if (!p.PvGuard())
                {
                    decide(WKNavigationActionPolicy.Cancel);
                    p.PvBlockedNav(u, "it could not be loaded safely while agents may use it", false);
                    p.PvNavDone(false);
                    return;
                }
                p.pvWebChecked = p.pvWeb && p.PvAgentAllowed;
                Named(
                    w,
                    u,
                    decide,
                    () =>
                    {
                        p.PvBlockedNav(u, "this name leads into this Mac or its network", false);
                        p.PvNavDone(false);
                    }
                );
            }

            // While agents use websites, the name of a page or frame is looked up first.
            async void Named(WKWebView w, string u, Action<WKNavigationActionPolicy> decide, Action refused)
            {
                bool ok = true;
                if (p.pvWeb && p.PvAgentAllowed && IsWeb(u))
                    ok = await PvPublicName(new Uri(u).Host);
                bool mine = Mine(w);
                decide(ok && mine ? WKNavigationActionPolicy.Allow : WKNavigationActionPolicy.Cancel);
                if (!ok && mine)
                    refused?.Invoke();
            }

            // Only incognito tabs of an agent get here: nobody else may download.
            [Export("webView:navigationAction:didBecomeDownload:")]
            public void Fetch(WKWebView w, WKNavigationAction a, WKDownload d)
            {
                p.PvFetchStarts(d);
            }

            [Export("webView:navigationResponse:didBecomeDownload:")]
            public void Fetch2(WKWebView w, WKNavigationResponse r, WKDownload d)
            {
                p.PvFetchStarts(d);
            }

            [Export("webViewDidClose:")]
            public void CloseAsked(WKWebView w)
            {
                if (Mine(w) && p.pvOpened)
                    p.PvPost(new { ev = "closeMe" });
            }

            static bool IsWeb(string u)
            {
                return u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            }

            [Export("webView:decidePolicyForNavigationResponse:decisionHandler:")]
            public void Response(WKWebView w, WKNavigationResponse r, Action<WKNavigationResponsePolicy> decide)
            {
                bool mine = Mine(w);
                var h = r.Response as NSHttpUrlResponse;
                bool file =
                    !r.CanShowMimeType
                    || mine
                        && (p.pvLab || p.PvMayFetch)
                        && (h?.AllHeaderFields[new NSString("Content-Disposition")]?.ToString() ?? "").StartsWith(
                            "attachment",
                            StringComparison.OrdinalIgnoreCase
                        );
                if (!mine || file)
                {
                    bool take = mine && p.PvMayFetch;
                    decide(take ? WKNavigationResponsePolicy.Download : WKNavigationResponsePolicy.Cancel);
                    if (mine && !take)
                        p.PvNotice("Download blocked: " + PreviewRedact.Url(r.Response.Url?.AbsoluteString ?? ""));
                    return;
                }
                decide(WKNavigationResponsePolicy.Allow);
                if (!r.IsForMainFrame || h == null)
                    return;
                bool bad = h.StatusCode >= 400;
                string headers = "";
                if (p.pvLab)
                    headers = JsonSerializer.Serialize(
                        h.AllHeaderFields.Keys.ToDictionary(k => k.ToString(), k => h.AllHeaderFields[k].ToString())
                    );
                if (bad)
                    p.pvHttp = (int)h.StatusCode;
                string url = h.Url?.AbsoluteString ?? "";
                var page = new NetEntry
                {
                    method = "",
                    type = "Document",
                    url = p.pvLab ? url : PreviewRedact.Url(url),
                    status = (int)h.StatusCode,
                    answered = headers.Length <= MaxHeadersKept ? headers : "",
                    agentOk = p.PvAgentMayTag && p.PvAgentCheck(url).Ok,
                };
                p.PvKeep(page, p.PvAddNet(page, bad), 0);
            }

            [Export("webView:didStartProvisionalNavigation:")]
            public void Started(WKWebView w, WKNavigation n)
            {
                if (!Mine(w))
                    return;
                p.PvAskEnd(false, null);
                p.PvPanelDrop();
                p.pvNavNow = n;
                p.pvNavSeq++;
                p.PvMoreLeft();
                p.pvBlocked = 0;
                p.pvBlockedHosts.Clear();
                p.pvAllFrom = p.pvAll.LastSeq;
                p.pvRetry.Stop();
                p.pvWaiting = p.pvWaiting || p.pvFail.Length > 0;
                p.pvLoadMs = -1;
                p.pvHttp = 0;
                p.pvCert = null;
                p.pvLastError = p.pvFail = "";
                p.pvLoadWatch.Restart();
                p.PvState();
            }

            [Export("webView:didCommitNavigation:")]
            public void Committed(WKWebView w, WKNavigation n)
            {
                if (!Mine(w))
                    return;
                p.pvNavSeq++;
                p.pvAt = w.Url?.AbsoluteString ?? "about:blank";
                p.pvGoing = null;
                p.pvFreshFirst = false;
                p.pvRefs.Clear();
                p.PvPickDone();
                p.pvWaiting = false;
                p.pvRetry.Worked();
                p.PvState();
            }

            [Export("webView:didFinishNavigation:")]
            public void Finished(WKWebView w, WKNavigation n)
            {
                if (!Mine(w) || Old(n))
                    return;
                p.pvLoadWatch.Stop();
                p.pvLoadMs = p.pvLoadWatch.ElapsedMilliseconds;
                p.pvAt = w.Url?.AbsoluteString ?? p.pvAt;
                p.PvNavDone(true);
                p.PvState();
                p.PvKeepSoon();
            }

            // A newer one has taken its place already.
            bool Old(WKNavigation n)
            {
                return n != null && p.pvNavNow != null && n.Handle != p.pvNavNow.Handle;
            }

            [Export("webView:didFailProvisionalNavigation:withError:")]
            public void Failed(WKWebView w, WKNavigation n, NSError e)
            {
                Fail(w, n, e);
            }

            [Export("webView:didFailNavigation:withError:")]
            public void Failed2(WKWebView w, WKNavigation n, NSError e)
            {
                Fail(w, n, e);
            }

            void Fail(WKWebView w, WKNavigation n, NSError e)
            {
                if (!Mine(w) || Old(n))
                    return;
                p.pvLoadWatch.Stop();
                // Stopped (NSURLErrorCancelled), or refused by the rules above (WebKit's codes for a blocked load). The page that
                // was there is still there; without one, the card says so.
                bool quiet = e.Code == -999 || e.Domain == "WebKitErrorDomain" && (e.Code == 102 || e.Code == 104);
                if (quiet && !p.pvWaiting && p.pvCert == null)
                {
                    p.PvNavDone(false);
                    p.PvState();
                }
                else
                    p.PvFailed(
                        p.pvCert != null ? PreviewFail.Certificate
                        : quiet ? PreviewFail.Stopped
                        : PreviewFail.FromMac((long)e.Code, Last != null && Last.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                    );
            }

            [Export("webViewWebContentProcessDidTerminate:")]
            public void Ended(WKWebView w)
            {
                if (!Mine(w))
                    return;
                p.PvPickDone();
                p.PvAskEnd(false, null);
                p.PvPanelDrop();
                p.PvFailed(PreviewFail.Crashed);
            }

            [Export("webView:didReceiveAuthenticationChallenge:completionHandler:")]
            public void Challenge(
                WKWebView w,
                NSUrlAuthenticationChallenge c,
                Action<NSUrlSessionAuthChallengeDisposition, NSUrlCredential> done
            )
            {
                var s = c.ProtectionSpace;
                if (s.AuthenticationMethod != "NSURLAuthenticationMethodServerTrust")
                {
                    bool word =
                        s.AuthenticationMethod == "NSURLAuthenticationMethodHTTPBasic"
                        || s.AuthenticationMethod == "NSURLAuthenticationMethodHTTPDigest";
                    var given = Mine(w) && word ? p.PvAuthGiven() : null;
                    if (given != null)
                    {
                        done(NSUrlSessionAuthChallengeDisposition.UseCredential, given);
                        return;
                    }
                    done(NSUrlSessionAuthChallengeDisposition.CancelAuthenticationChallenge, null);
                    if (Mine(w))
                        p.PvNotice("Sign-in prompt blocked (the preview shows none)");
                    return;
                }
                var t = s.ServerSecTrust;
                bool good = false;
                string fp = "";
                NSError err = null;
                try
                {
                    good = t.Evaluate(out err);
                    fp = Convert.ToHexString(SHA256.HashData(t.GetCertificateChain()[0].DerData.ToArray())).ToLowerInvariant();
                }
                catch { }
                if (good)
                {
                    done(NSUrlSessionAuthChallengeDisposition.PerformDefaultHandling, null);
                    return;
                }
                string url = "https://" + (s.Host.Contains(':') ? "[" + s.Host + "]" : s.Host) + ":" + s.Port + "/";
                var k = PreviewUrl.Check(url, p.f.PvAllowHosts());
                string key = k.Ok ? k.Host + ":" + k.Port : "";
                if (Mine(w) && key.Length > 0 && fp.Length == 64 && p.f.pvTrusted.TryGetValue(key, out string have) && have == fp)
                {
                    done(NSUrlSessionAuthChallengeDisposition.UseCredential, NSUrlCredential.FromTrust(t));
                    return;
                }
                done(NSUrlSessionAuthChallengeDisposition.CancelAuthenticationChallenge, null);
                if (Mine(w) && key.Length > 0 && fp.Length == 64)
                {
                    BadKey = key;
                    BadFp = fp;
                    BadUrl = Last != null && Last.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? Last : url;
                    p.pvCert = new
                    {
                        key,
                        fp,
                        status = "not trusted by this Mac",
                    };
                }
            }

            // Never a second window: the page opens in a tab, or here.
            [Export("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:")]
            public WKWebView NewWindow(WKWebView w, WKWebViewConfiguration c, WKNavigationAction a, WKWindowFeatures x)
            {
                if (!Mine(w))
                    return null;
                string u = a.Request.Url?.AbsoluteString ?? "";
                var v = p.PvPopup(c, u, x.Width != null || x.Height != null || x.X != null || x.Y != null);
                if (v == null && u.Length > 0 && u != "about:blank")
                    p.PvWindowAsked(u);
                return v;
            }

            [Export("webView:requestMediaCapturePermissionForOrigin:initiatedByFrame:type:decisionHandler:")]
            public void Capture(WKWebView w, WKSecurityOrigin o, WKFrameInfo fr, WKMediaCaptureType t, Action<WKPermissionDecision> d)
            {
                d(WKPermissionDecision.Deny);
            }

            [Export("webView:runJavaScriptAlertPanelWithMessage:initiatedByFrame:completionHandler:")]
            public void Alert(WKWebView w, string m, WKFrameInfo fr, Action done)
            {
                Ask(w, "alert", fr, m, null, (_, _) => done());
            }

            [Export("webView:runJavaScriptConfirmPanelWithMessage:initiatedByFrame:completionHandler:")]
            public void Confirm(WKWebView w, string m, WKFrameInfo fr, Action<bool> done)
            {
                Ask(w, "confirm", fr, m, null, (ok, _) => done(ok));
            }

            [Export("webView:runJavaScriptTextInputPanelWithPrompt:defaultText:initiatedByFrame:completionHandler:")]
            public void Prompt(WKWebView w, string m, string suggested, WKFrameInfo fr, Action<NSString> done)
            {
                Ask(w, "prompt", fr, m, suggested, (ok, text) => done(ok ? new NSString(text) : null));
            }

            void Ask(WKWebView w, string kind, WKFrameInfo fr, string m, string suggested, Action<bool, string> done)
            {
                if (Mine(w))
                    p.PvPageAsks(kind, fr, m, suggested, done);
                else
                    done(false, null);
            }

            [Export("webView:runOpenPanelWithParameters:initiatedByFrame:completionHandler:")]
            public void Pick(WKWebView w, WKOpenPanelParameters q, WKFrameInfo fr, Action<NSArray> done)
            {
                if (!Mine(w))
                {
                    done(null);
                    return;
                }
                if (p.PvAgentPanel(done, q.AllowsMultipleSelection))
                    return;
                if (TestHidden)
                {
                    done(null);
                    return;
                }
                var o = new NSOpenPanel
                {
                    AllowsMultipleSelection = q.AllowsMultipleSelection,
                    CanChooseDirectories = q.AllowsDirectories,
                    CanChooseFiles = true,
                };
                o.BeginSheet(p.f.win, r => done(r == 1 ? NSArray.FromNSObjects(o.Urls) : null));
            }

            // Console lines and slow or failed requests, as the page itself tells them. Only text for the list; nothing acts on it.
            [Export("userContentController:didReceiveScriptMessage:")]
            public void DidReceiveScriptMessage(WKUserContentController c, WKScriptMessage m)
            {
                if (p == null || p.pvNav != this)
                    return;
                string s = (m.Body as NSString)?.ToString();
                // the content of a request is longer than a line of the console, and only incognito tabs of agents tell it
                if (s == null || s.Length > (p.pvLab ? MaxToldRequest : MaxTold) || !p.pvGate.Let(s.Length, Environment.TickCount64))
                    return;
                if (m.Name == "pvstep")
                {
                    p.PvOnBinding(JsonSerializer.Serialize(new { name = RecordName, payload = s }));
                    return;
                }
                // what a frame that agents may not read says stays hidden from them for good
                bool agentOk = p.PvAgentMayTag && p.PvAgentMayRead() && p.PvAgentCheck(m.FrameInfo?.Request?.Url?.AbsoluteString ?? "").Ok;
                try
                {
                    using (var d = JsonDocument.Parse(s))
                    {
                        var r = d.RootElement;
                        string T(string k)
                        {
                            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
                        }
                        int I(string k)
                        {
                            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)
                                ? i
                                : 0;
                        }
                        if (T("k") == "req")
                        {
                            if (p.pvLab)
                                p.PvNetTold(r, agentOk);
                            return;
                        }
                        if (s.Length > MaxTold)
                            return;
                        if (T("k") == "blocked")
                        {
                            p.PvNoteBlocked(T("url"), T("type"), agentOk);
                            return;
                        }
                        if (T("k") == "net")
                        {
                            p.PvAddNet(
                                new NetEntry
                                {
                                    method = "",
                                    url = p.pvLab ? PreviewRedact.Cap(T("url"), 4000) : PreviewRedact.Url(T("url")),
                                    type = PreviewRedact.Cap(T("type"), 30),
                                    status = I("status"),
                                    ms = I("ms"),
                                    agentOk = agentOk,
                                },
                                I("status") >= 400 || I("ms") >= SlowRequestMs
                            );
                            return;
                        }
                        string lv = T("lv");
                        if (lv != "error" && lv != "warn" && lv != "debug")
                            lv = "info";
                        p.pvCons.Add(
                            new ConsoleEntry
                            {
                                time = DateTime.Now.ToString("HH:mm:ss.fff"),
                                level = lv,
                                text = PreviewRedact.Text(T("text"), PreviewRedact.MaxText),
                                url = PreviewRedact.Url(T("url")),
                                line = I("line"),
                                agentOk = agentOk,
                            },
                            (x, q) => x.seq = q
                        );
                        p.PvPushSoon();
                    }
                }
                catch { }
            }
        }

        const int SlowRequestMs = 1000,
            MaxTold = 20000,
            MaxToldRequest = 1000 * 1000,
            MaxBlockedHosts = 20,
            StateSoonMs = 250;

        // WebKit blocks without telling. The page notices a picture, script or style that did not come; whether it was the block
        // list is judged here by the same rules. So the number is what is certain, and there can be more.
        int pvBlocked;
        readonly List<string> pvBlockedHosts = new List<string>();
        bool pvStateDue;

        void PvNoteBlocked(string url, string type, bool agentOk)
        {
            var v = PreviewUrl.Request(url, f.PvAllowHosts(), f.PvSites, pvFileRoot, out string host, pvWeb);
            if (v == PreviewUrl.Verdict.Allow || v == PreviewUrl.Verdict.Dns && pvNames.Contains(host))
                return;
            pvBlocked++;
            string h = Uri.TryCreate(url, UriKind.Absolute, out var u)
                ? u.Scheme == "file"
                    ? "file"
                    : u.Host
                : PreviewRedact.Cap(url, 60);
            if (!pvBlockedHosts.Contains(h) && pvBlockedHosts.Count < MaxBlockedHosts)
                pvBlockedHosts.Add(TextClean.Clean(h, 200));
            PvAddNet(
                new NetEntry
                {
                    method = "",
                    type = PreviewRedact.Cap(type, 30),
                    url = pvLab ? PreviewRedact.Cap(url, 4000) : PreviewRedact.Url(url),
                    blocked = true,
                    agentOk = agentOk,
                },
                true
            );
            PvStateSoon();
        }

        // One message for many blocked files.
        async void PvStateSoon()
        {
            if (pvStateDue)
                return;
            pvStateDue = true;
            await Task.Delay(StateSoonMs);
            pvStateDue = false;
            PvState();
        }

        // Agents can ask for all of them, the panel shows only those that were slow or went wrong.
        // Gives back the entry of the list of all requests.
        NetEntry PvAddNet(NetEntry e, bool notable)
        {
            e.time = DateTime.Now.ToString("HH:mm:ss.fff");
            pvNetAt = Environment.TickCount64;
            var all = e.Copy();
            pvAll.Add(all, (x, q) => x.seq = q);
            if (notable)
            {
                pvNet.Add(e, (x, q) => x.seq = q);
                PvPushSoon();
            }
            return all;
        }

        void PvBlockedNav(string url, string why, bool popup)
        {
            bool web =
                url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            // WebKit does not say whether the user or a script clicked, so the bar asks ("Open here").
            if (web || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                PvPost(
                    new
                    {
                        ev = "blockedNav",
                        url = PreviewRedact.Cap(url, 600),
                        why,
                        popup,
                        redirect = false,
                        external = web,
                    }
                );
            else
                PvNotice("Blocked a link that would start another program (" + PreviewRedact.Cap(url, 80) + ")");
        }

        // The open list gets new lines at most four times a second.
        void PvPushSoon()
        {
            if (!pvPanel || pvAway)
                return;
            if (pvPush == null)
            {
                pvPush = new Timer { Interval = 250 };
                pvPush.Tick += (s, e) =>
                {
                    pvPush.Stop();
                    PvLogs(false);
                };
            }
            if (!pvPush.Enabled)
                pvPush.Start();
        }

        void PvLogs(bool all)
        {
            var cons = pvCons.Since(all ? 0 : pvSentCons, all ? 1000 : 300, x => x.seq);
            var net = pvNet.Since(all ? 0 : pvSentNet, all ? 500 : 200, x => x.seq);
            pvSentCons = pvCons.LastSeq;
            pvSentNet = pvNet.LastSeq;
            PvPost(
                new
                {
                    ev = "log",
                    reset = all,
                    console = cons,
                    net,
                }
            );
        }

        // Runs in every page: sends console lines, errors and requests to DidReceiveScriptMessage.
        const string PvCapture = """
(()=>{'use strict';
const h=window.webkit&&webkit.messageHandlers&&webkit.messageHandlers.pvlog;if(!h)return;const post=h.postMessage.bind(h),S=JSON.stringify;let n=0;setInterval(()=>{n=0},1000);
const send=o=>{if(n++<200)try{post(S(o))}catch(e){}};
const str=v=>{if(typeof v==='string')return v;if(v instanceof Error)return v.stack?v.name+': '+v.message+'\n'+v.stack:String(v);try{const s=S(v);return s===undefined?String(v):s}catch(e){return String(v)}};
const log=(lv,a,url,line)=>{let t='';for(const x of a){if(t.length>2000)break;t+=(t?' ':'')+str(x)}send({k:'log',lv,text:t.slice(0,2200),url:url||'',line:line||0})};
for(const[m,lv]of[['log','info'],['info','info'],['warn','warn'],['error','error'],['debug','debug']]){const o=console[m];console[m]=function(...a){log(lv,a);return o.apply(this,a)}}
addEventListener('error',e=>{const t=e.target;if(t&&t!==window&&(t.src||t.href)){const u=String(t.currentSrc||t.src||t.href);log('error',['Could not load '+u]);send({k:'blocked',url:u.slice(0,4000),type:t.tagName.toLowerCase()})}else log('error',['Uncaught '+(e.error?str(e.error):e.message)],e.filename,e.lineno)},true);
addEventListener('unhandledrejection',e=>log('error',['Uncaught (in promise) '+str(e.reason)]));
try{new PerformanceObserver(l=>{for(const e of l.getEntries()){if(window.__chilliNet&&(e.initiatorType==='fetch'||e.initiatorType==='xmlhttprequest'))continue;const s=e.responseStatus||0;send({k:'net',url:e.name,type:e.initiatorType,status:s,ms:Math.round(e.duration)})}}).observe({type:'resource',buffered:true})}catch(e){}
})()
""";

        // ---- Picture, and reload when files change ----

        // Chilli shows it in place of the page while a menu or dialog lies over it. It is never written anywhere.
        async void PvStill(int n)
        {
            string picture = "";
            try
            {
                var img = await pv.TakeSnapshotAsync(null);
                using (var rep = new NSBitmapImageRep(img.AsTiff()))
                using (var d = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Jpeg, new NSDictionary()))
                    picture = "data:image/jpeg;base64," + Convert.ToBase64String(d.ToArray());
            }
            catch { } // without a picture the place stays empty until the menu closes
            PvPost(
                new
                {
                    ev = "still",
                    n,
                    picture,
                }
            );
        }

        async void PvShot()
        {
            try
            {
                if (pv == null)
                    throw new InvalidOperationException("no preview is open");
                var img = await pv.TakeSnapshotAsync(null);
                byte[] png;
                using (var rep = new NSBitmapImageRep(img.AsTiff()))
                using (var d = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary()))
                    png = d.ToArray();
                if (!TestHidden)
                {
                    var b = NSPasteboard.GeneralPasteboard;
                    b.ClearContents();
                    b.SetDataForType(NSData.FromArray(png), "public.png");
                }
                PvNotice("Screenshot copied to the clipboard");
            }
            catch (Exception e)
            {
                PvNotice("Screenshot failed: " + e.Message);
            }
        }

        // ---- "Pick": the same script as on Windows (app/PreviewPicker.cs), in a world of its own ----

        static string PvPicksPath => Path.Combine(Profile.LocalDir, "preview-picks");
        int pvPickGen; // goes up when a pick starts or ends, so that a late answer does not count
        bool pvPicking;
        byte[] pvPickPng;

        // A script of Chilli and a call to what it made, in a world that the page cannot see.
        Task<string> PvRunOwn(CoreWebView2 c, string world, string script, string call)
        {
            return PvInWorld(world, script + "\nreturn " + call);
        }

        string pvLastSeen = ""; // the address the user saw when the page went out of sight

        // Only what the user really looked at: an agent can open or change a page that is out of sight
        public bool MayBeRead => pv != null && pvNavigated && !pvSecret && !pvWaiting && pvFail.Length == 0 && (!pvAway || pvLastSeen == PvUrl);

        // For the chat, after a click of the user (app/PreviewRead.cs). A page that changed meanwhile is not the one they saw.
        public async Task<(string Url, string Json)> PvReadPage(string script)
        {
            var w = pv;
            string url = PvUrl,
                json = await PvInWorld("chilli-read", "return " + script.Substring(script.IndexOf("(() =>", StringComparison.Ordinal)));
            return pv == w && PvUrl == url ? (url, json) : (url, null);
        }

        Task<string> PvPickAsk(string body)
        {
            return PvInWorld("chilli-pick", body);
        }

        // Kept, because WebKit forgets a world and what was made in it when nobody holds it.
        static readonly Dictionary<string, WKContentWorld> pvWorlds = new Dictionary<string, WKContentWorld>();

        static WKContentWorld PvWorld(string name)
        {
            if (!pvWorlds.TryGetValue(name, out var w))
                pvWorlds[name] = w = WKContentWorld.Create(name);
            return w;
        }

        // Body of a function, in a script world that the page cannot see or change
        Task<string> PvInWorld(string world, string body)
        {
            var done = new TaskCompletionSource<string>();
            pv.CallAsyncJavaScript(
                body,
                null,
                null,
                PvWorld(world),
                (v, e) =>
                {
                    if (e != null)
                        done.TrySetException(new InvalidOperationException(e.LocalizedDescription));
                    else
                        done.TrySetResult((v as NSString)?.ToString() ?? "");
                }
            );
            return done.Task;
        }

        async void PvPick()
        {
            var w = pv;
            if (w == null || !pvNavigated || pvWaiting || pvFail.Length > 0)
            {
                PvPickDone();
                PvNotice("Open a page first, then pick a part of it");
                return;
            }
            int gen = ++pvPickGen;
            pvPicking = true;
            pvPickPng = null;
            try
            {
                string script = await File.ReadAllTextAsync(Path.Combine(f.webDir, "preview-pick.js"));
                if (gen != pvPickGen || pv != w)
                    return;
                f.win.MakeFirstResponder(w); // Esc and the arrow keys go to the page
                var p = PreviewPick.Read(await PvPickAsk(script + "\nreturn await chilliPick.start();"));
                if (gen != pvPickGen || pv != w)
                    return;
                if (p == null)
                {
                    PvPickDone();
                    return;
                }
                byte[] png = null;
                try
                {
                    var a = p.Area(w.Bounds.Width, w.Bounds.Height);
                    if (a != null)
                    {
                        var (x, y, aw, ah) = a.Value;
                        var img = await w.TakeSnapshotAsync(new WKSnapshotConfiguration { Rect = new CGRect(x, y, aw, ah) });
                        using (var rep = new NSBitmapImageRep(img.AsTiff()))
                        using (var d = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary()))
                            png = d.ToArray();
                    }
                }
                catch { } // the words are enough
                if (gen != pvPickGen || pv != w)
                    return;
                pvPickPng = png;
                pvPicking = false;
                pvPickGen++;
                PvPost(
                    new
                    {
                        ev = "picked",
                        pick = p,
                        url = PreviewRedact.Url(PvUrl),
                        title = TextClean.Clean(w.Title ?? "", 200),
                        web = pvWeb,
                        signed = PvSignedIn,
                        picture = png == null ? "" : "data:image/png;base64," + Convert.ToBase64String(png),
                    }
                );
                _ = PvPickRun("chilliPick.hold();"); // the part stays marked while the question is written
                f.win.MakeFirstResponder(f.web); // the question is typed in Chilli, where the page cannot read it
            }
            catch
            {
                // the page went away while the user was picking
                if (gen == pvPickGen)
                    PvPickDone();
            }
        }

        void PvPickStop()
        {
            PvPickDone();
            _ = PvPickRun("globalThis.chilliPick && chilliPick.stop && chilliPick.stop();");
        }

        async Task PvPickRun(string script)
        {
            if (pv == null)
                return;
            try
            {
                await PvPickAsk(script);
            }
            catch { } // the page is gone, and the outline with it
        }

        // Picking is over without a result.
        void PvPickDone()
        {
            pvPickGen++;
            pvPickPng = null;
            if (!pvPicking)
                return;
            pvPicking = false;
            PvPost(new { ev = "pickEnd" });
        }

        void PvPickSave()
        {
            string path = "";
            try
            {
                CleanShots(PvPicksPath, PreviewPick.KeepPictures - 1, PreviewPick.KeepMinutes);
                if (pvPickPng != null)
                {
                    path = Path.Combine(PrivateFolder(PvPicksPath), "pick-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
                    File.WriteAllBytes(path, pvPickPng);
                }
            }
            catch
            {
                path = ""; // the question goes without the picture
            }
            PvPost(new { ev = "pickSaved", path });
        }

        public void PvWatch(string dir)
        {
            try
            {
                pvWatcher?.Dispose();
            }
            catch { }
            pvWatcher = null;
            if (string.IsNullOrEmpty(dir) || pv == null || !SafePath.IsLocalDrivePath(dir) || !Directory.Exists(dir))
                return;
            try
            {
                if (pvDebounce == null)
                {
                    pvDebounce = new Timer { Interval = 400 };
                    pvDebounce.Tick += (s, e) =>
                    {
                        pvDebounce.Stop();
                        PvReload();
                    };
                }
                var fw = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                };
                FileSystemEventHandler h = (s, e) =>
                {
                    string p = e.FullPath ?? "";
                    if (p.Contains("/node_modules/") || p.Contains("/.git/") || p.EndsWith("/.DS_Store"))
                        return;
                    try
                    {
                        f.BeginInvoke(
                            new Action(() =>
                            {
                                pvDebounce.Stop();
                                pvDebounce.Start();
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
    }
}
