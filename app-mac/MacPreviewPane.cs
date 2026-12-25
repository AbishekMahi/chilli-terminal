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
// page reserves, without any part of Chilli in it. Nothing is kept. Addresses are judged before opening, at every navigation,
// and by a block list of WebKit for everything that a page loads. While it sleeps only its address is left.
partial class MainForm
{
    sealed class PreviewPane : IDisposable
    {
        readonly MainForm f;
        public readonly int Session,
            Tab;
        PvView pv; // null while no page is open, and while it sleeps
        PvNav pvNav;
        IDisposable pvTitle;
        bool pvCreating,
            pvPanel,
            pvAllowExternal,
            pvNavigated,
            pvWantShow,
            pvAway = true,
            pvMax, // the preview fills the window, so Esc belongs to Chilli
            pvWaiting, // nothing of the page has come yet
            pvWeb, // it shows a website: a preview of its own, and nothing of this Mac opens in it
            pvLoading;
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
        CGRect pvRect;
        readonly HashSet<string> pvNames = new HashSet<string>(); // names of the allow list that lead to this Mac or a private network
        readonly Ring<ConsoleEntry> pvCons = new Ring<ConsoleEntry>(1000);
        readonly Ring<NetEntry> pvNet = new Ring<NetEntry>(500);
        long pvSentCons,
            pvSentNet;
        Timer pvPush;
        readonly System.Diagnostics.Stopwatch pvWatchTime = new System.Diagnostics.Stopwatch();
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
        }

        PreviewUrlResult PvCheck(string url)
        {
            return PreviewUrl.Check(url, f.PvAllowHosts(), pvWeb);
        }

        bool PvSeen => !pvAway && !f.pvMinHidden;
        public bool Awake => pv != null || pvCreating;

        public PreviewSleep.Item SleepItem(int id = 0)
        {
            return new PreviewSleep.Item
            {
                Id = id,
                HiddenAt = pvHiddenAt,
                Hidden = !PvSeen,
                Busy = pvCreating || pvLoading,
            };
        }

        public void Dispose()
        {
            pvRetry.Dispose();
            pvPush?.Dispose();
            pvDebounce?.Dispose();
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
                    loading = pvLoading,
                    loadMs = pvLoadMs,
                    waiting = pvWaiting && pvNavigated,
                    fail = pvFail,
                    http = pvHttp,
                    cert = pvCert,
                    blocked = 0,
                    blockedHosts = new string[0],
                    external = pvAllowExternal,
                    web = pvWeb,
                    agent = false,
                    panel = pvPanel,
                    engine = "shared",
                    watch = pvWatcher != null,
                    error = pvLastError,
                    keep = false,
                    imported = false,
                    signed = false,
                    signGen = 0,
                    agentPaused = false,
                    busy = false,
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
                    PvOpen(S("url"), B("typed") && B("web"));
                    break;
                case "rect":
                    // a hidden page keeps its last size, so that nothing in it moves
                    if (B("show"))
                    {
                        pvRect = new CGRect(D("x"), D("y"), Math.Max(0, D("w")), Math.Max(0, D("h")));
                        pvZoom = Math.Max(0.25, Math.Min(1, D("zoom") > 0 ? D("zoom") : 1));
                    }
                    pvMax = B("max");
                    pvWantShow = B("show") && pvRect.Width > 4 && pvRect.Height > 4;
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
                    if (pvPanel)
                        PvLogs(true);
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
                    PvRules(PvReload);
                    break;
                case "trustCert":
                {
                    string key = S("key"),
                        fp = S("fp");
                    if (pv != null && key.Length > 0 && fp.Length == 64 && key == pvNav.BadKey && fp == pvNav.BadFp)
                    {
                        f.pvTrusted[key] = fp;
                        if (pvNav.BadUrl != null)
                            PvOpen(pvNav.BadUrl);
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
            }
        }

        void PvNote(string text)
        {
            PvPost(new { ev = "notice", text });
        }

        // ---- Open and close ----

        // web: the user opens a website. It gets a preview of its own, so that it never meets the pages of this Mac.
        async void PvOpen(string raw, bool web = false)
        {
            var c = PreviewUrl.Check(raw, f.PvAllowHosts());
            web = web && !c.Ok;
            if (web)
                c = PreviewUrl.Check(raw, null, true);
            if (!c.Ok)
            {
                PvPost(
                    new
                    {
                        ev = "refused",
                        url = TextClean.Clean(raw, 300),
                        why = c.Why,
                    }
                );
                return;
            }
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
                        PvPost(
                            new
                            {
                                ev = "refused",
                                url = c.Url,
                                why = local
                                    ? "this Mac leads localhost to another computer"
                                    : "this name does not lead to this Mac or a private network",
                            }
                        );
                        return;
                    }
                    if (!local)
                        pvNames.Add(c.Host);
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
                    pvNav.Last = c.Url;
                    if (c.Kind == "file")
                    {
                        if (!File.Exists(c.Path))
                        {
                            PvFailed(PreviewFail.Missing);
                            return;
                        }
                        // WebKit keeps the page inside its folder. In the top folder of the disk it gets only itself.
                        pv.LoadFileUrl(
                            NSUrl.CreateFileUrl(c.Path, false, null),
                            NSUrl.CreateFileUrl(pvFileRoot == "/" ? c.Path : pvFileRoot, pvFileRoot != "/", null)
                        );
                    }
                    else
                        pv.LoadRequest(new NSUrlRequest(new NSUrl(c.Url)));
                });
            }
            catch (Exception e)
            {
                pvPending = null;
                pvLastError = "Could not start the preview: " + e.Message;
                MacLog.Write("preview", e);
            }
            finally
            {
                if (gen == pvGen)
                    pvCreating = false;
                PvState();
            }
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
                    PvOpen(pvNav.Last, pvWeb);
            }
            else
                pv.Reload();
        }

        void PvMake()
        {
            var c = new WKWebViewConfiguration
            {
                // private; the tabs of one session share it, but never a website with a page of this Mac
                WebsiteDataStore =
                    f.pvPanes.Values.FirstOrDefault(p =>
                        p != this && p.pv != null && p.Session == Session && p.pvWeb == pvWeb
                    )?.pv.Configuration.WebsiteDataStore ?? WKWebsiteDataStore.NonPersistentDataStore,
                ProcessPool = new WKProcessPool(),
            };
            pvNav = new PvNav(this);
            c.UserContentController.AddScriptMessageHandler(pvNav, "pvlog");
            c.UserContentController.AddUserScript(
                new WKUserScript(new NSString(PvNoPeer), WKUserScriptInjectionTime.AtDocumentStart, false)
            );
            c.UserContentController.AddUserScript(
                new WKUserScript(new NSString(PvCapture), WKUserScriptInjectionTime.AtDocumentStart, false)
            );
            c.Preferences.JavaScriptCanOpenWindowsAutomatically = false;
            pv = new PvView(this, new CGRect(0, 0, 10, 10), c)
            {
                Hidden = true,
                AllowsMagnification = false,
                AllowsBackForwardNavigationGestures = false,
                AllowsLinkPreview = false,
                NavigationDelegate = pvNav,
                UIDelegate = pvNav,
            };
            if (OperatingSystem.IsMacOSVersionAtLeast(13, 3))
                pv.Inspectable = f.CfgBool("preview.devtools", false);
            pvTitle = pv.AddObserver(
                "title",
                NSKeyValueObservingOptions.New,
                _ =>
                {
                    if (pv != null && !pvLoading)
                        PvState();
                }
            );
            if (TestHidden)
                MacNative.KeepDrawing(pv.Handle);
            f.win.ContentView.AddSubview(pv, NSWindowOrderingMode.Above, f.web);
            pvNavigated = false;
            pvWaiting = true;
            PvPlace();
            f.PvSleepSome();
        }

        void PvFailed(string kind)
        {
            pvLoading = pvWaiting = false;
            pvFail = kind;
            PvState();
            if (PvSeen && PreviewFail.Retries(kind))
                pvRetry.Start();
        }

        void PvEnd()
        {
            PvPickDone();
            pvRetry.Stop();
            pvGen++;
            PvWatch(null);
            var w = pv;
            pv = null;
            pvPending = null;
            pvCreating = pvLoading = false;
            if (w != null)
            {
                pvTitle?.Dispose();
                pvTitle = null;
                bool had = f.win.FirstResponder is NSView v && v.IsDescendantOf(w);
                w.StopLoading();
                w.NavigationDelegate = null;
                w.UIDelegate = null;
                w.Configuration.UserContentController.RemoveScriptMessageHandler("pvlog");
                w.Configuration.UserContentController.RemoveAllUserScripts();
                w.RemoveFromSuperview();
                w.Dispose();
                if (had)
                    f.win.MakeFirstResponder(f.web);
            }
            pvNav = null;
            pvCons.Clear();
            pvNet.Clear();
            pvSentCons = pvCons.LastSeq;
            pvSentNet = pvNet.LastSeq;
            pvAllowExternal = pvNavigated = false;
            pvFileRoot = null;
            pvNames.Clear();
            pvLoadMs = -1;
            pvLastError = pvFail = "";
            pvHttp = 0;
            pvCert = null;
            pvWaiting = false;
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
            string url = pvPending ?? (PvUrl.Length > 0 ? PvUrl : pvNav?.Last) ?? pvSleepUrl;
            bool external = pvAllowExternal;
            PvEnd();
            pvSleepUrl = url;
            pvAllowExternal = external;
            PvState();
            f.PvTrimLater();
        }

        // Nothing of this preview is on the disk, so one that a page is signed in to stays awake.
        public Task PvSleepIfNothingLost()
        {
            var w = pv;
            if (w == null)
                return Task.CompletedTask;
            w.Configuration.WebsiteDataStore.HttpCookieStore.GetAllCookies(list =>
                f.BeginInvoke(
                    new Action(() =>
                    {
                        if (pv == w && (list == null || list.Length == 0) && PreviewSleep.LongHidden(SleepItem(), Environment.TickCount64))
                            PvSleep();
                    })
                )
            );
            return Task.CompletedTask;
        }

        void PvWakeUp()
        {
            string url = pvSleepUrl;
            if (url == null || pvCreating || pv != null)
                return;
            pvFail = "";
            PvOpen(url, pvWeb);
        }

        public void PvPlace()
        {
            if (PvSeen)
                pvHiddenAt = Environment.TickCount64;
            if (pv == null)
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
            if (pv.Hidden == pvWantShow)
            {
                pv.Hidden = !pvWantShow;
                if (!pvWantShow && f.win.FirstResponder is NSView v && v.IsDescendantOf(pv))
                    f.win.MakeFirstResponder(f.web);
            }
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
                    }
                )
                {
                    R("^https?://" + p, no);
                    R("^wss?://" + p, no);
                }
            }
            if (web)
                foreach (
                    var p in new[]
                    {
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
            else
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

        void PvRules(Action then)
        {
            if (pv == null)
                return;
            int gen = ++pvRuleGen;
            var w = pv;
            var allow = f.PvAllowHosts();
            var hosts = allow.Where(h => !h.StartsWith("*") && PreviewUrl.HostClass(h) != "name").Concat(pvNames);
            string text = PvRuleText(hosts, pvAllowExternal, pvFileRoot, pvWeb);
            if (text == w.Rules)
            {
                then();
                return;
            }
            // Always the same name, so nothing piles up on the disk.
            WKContentRuleListStore.DefaultStore.CompileContentRuleList(
                "chilli-preview",
                text,
                (list, err) =>
                    f.BeginInvoke(
                        new Action(() =>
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
                            then();
                        })
                    )
            );
        }

        // ---- The view ----

        sealed class PvView : WKWebView
        {
            readonly PreviewPane p;
            internal string Rules;

            public PvView(PreviewPane x, CGRect r, WKWebViewConfiguration c)
                : base(r, c)
            {
                p = x;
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
            readonly PreviewPane p;
            internal string Last,
                BadKey,
                BadFp,
                BadUrl;

            public PvNav(PreviewPane x)
            {
                p = x;
            }

            bool Mine(WKWebView w)
            {
                return p.pv == w && p.pvNav == this;
            }

            [Export("webView:decidePolicyForNavigationAction:decisionHandler:")]
            public void Policy(WKWebView w, WKNavigationAction a, Action<WKNavigationActionPolicy> decide)
            {
                string u = a.Request.Url?.AbsoluteString ?? "";
                if (!Mine(w))
                {
                    decide(WKNavigationActionPolicy.Cancel);
                    return;
                }
                if (a.TargetFrame != null && !a.TargetFrame.MainFrame)
                {
                    var v = PreviewUrl.Request(u, p.f.PvAllowHosts(), p.pvAllowExternal, p.pvFileRoot, out string h, p.pvWeb);
                    decide(
                        u == "about:srcdoc" || v == PreviewUrl.Verdict.Allow || v == PreviewUrl.Verdict.Dns && p.pvNames.Contains(h)
                            ? WKNavigationActionPolicy.Allow
                            : WKNavigationActionPolicy.Cancel
                    );
                    return;
                }
                var c = p.PvCheck(u);
                if (a.ShouldPerformDownload)
                {
                    decide(WKNavigationActionPolicy.Cancel);
                    p.PvNote("Download blocked: " + PreviewRedact.Url(u));
                    return;
                }
                if (!c.Ok && u != "about:blank")
                {
                    decide(WKNavigationActionPolicy.Cancel);
                    // WebKit does not say whether the user or a script clicked, so the bar asks ("Open here").
                    if (IsWeb(u) || u.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                        p.PvPost(
                            new
                            {
                                ev = "blockedNav",
                                url = PreviewRedact.Cap(u, 600),
                                why = c.Why,
                                popup = a.TargetFrame == null,
                                redirect = false,
                                external = IsWeb(u),
                            }
                        );
                    else
                        p.PvNote("Blocked a link that would start another program (" + PreviewRedact.Cap(u, 80) + ")");
                    return;
                }
                // A page of another folder, or a name that was not looked up yet, is opened from the start with its own block list.
                bool again =
                    c.Ok
                    && (
                        PvIsName(c) && !p.pvNames.Contains(c.Host)
                        || c.Kind == "file" && Path.GetDirectoryName(c.Path) != p.pvFileRoot
                        || c.Kind == "http" && p.pvFileRoot != null
                    );
                if (again || a.TargetFrame == null)
                {
                    decide(WKNavigationActionPolicy.Cancel);
                    if (c.Ok && a.TargetFrame == null && p.PvSeen)
                        p.PvPost(
                            new
                            {
                                ev = "newTab",
                                url = u,
                                web = p.pvWeb,
                            }
                        );
                    else if (c.Ok)
                        p.f.BeginInvoke(new Action(() => p.PvOpen(u, p.pvWeb)));
                    return;
                }
                Last = c.Ok ? u : Last;
                decide(WKNavigationActionPolicy.Allow);
            }

            static bool IsWeb(string u)
            {
                return u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            }

            [Export("webView:decidePolicyForNavigationResponse:decisionHandler:")]
            public void Response(WKWebView w, WKNavigationResponse r, Action<WKNavigationResponsePolicy> decide)
            {
                bool show = Mine(w) && r.CanShowMimeType;
                decide(show ? WKNavigationResponsePolicy.Allow : WKNavigationResponsePolicy.Cancel);
                if (!show)
                {
                    if (Mine(w))
                        p.PvNote("Download blocked: " + PreviewRedact.Url(r.Response.Url?.AbsoluteString ?? ""));
                    return;
                }
                if (r.IsForMainFrame && r.Response is NSHttpUrlResponse h && h.StatusCode >= 400)
                {
                    p.pvHttp = (int)h.StatusCode;
                    p.PvAddNet(
                        new NetEntry
                        {
                            method = "GET",
                            type = "Document",
                            url = PreviewRedact.Url(h.Url?.AbsoluteString ?? ""),
                            status = (int)h.StatusCode,
                        }
                    );
                }
            }

            [Export("webView:didStartProvisionalNavigation:")]
            public void Started(WKWebView w, WKNavigation n)
            {
                if (!Mine(w))
                    return;
                p.pvRetry.Stop();
                p.pvWaiting = p.pvWaiting || p.pvFail.Length > 0;
                p.pvLoading = true;
                p.pvLoadMs = -1;
                p.pvHttp = 0;
                p.pvCert = null;
                p.pvLastError = p.pvFail = "";
                p.pvWatchTime.Restart();
                p.PvState();
            }

            [Export("webView:didCommitNavigation:")]
            public void Committed(WKWebView w, WKNavigation n)
            {
                if (!Mine(w))
                    return;
                p.PvPickDone();
                p.pvWaiting = false;
                p.pvRetry.Worked();
                p.PvState();
            }

            [Export("webView:didFinishNavigation:")]
            public void Finished(WKWebView w, WKNavigation n)
            {
                if (!Mine(w))
                    return;
                p.pvLoading = false;
                p.pvLoadMs = p.pvWatchTime.ElapsedMilliseconds;
                p.PvState();
            }

            [Export("webView:didFailProvisionalNavigation:withError:")]
            public void Failed(WKWebView w, WKNavigation n, NSError e)
            {
                Fail(w, e);
            }

            [Export("webView:didFailNavigation:withError:")]
            public void Failed2(WKWebView w, WKNavigation n, NSError e)
            {
                Fail(w, e);
            }

            void Fail(WKWebView w, NSError e)
            {
                if (!Mine(w))
                    return;
                p.pvLoading = false;
                // Stopped (NSURLErrorCancelled), or refused by the rules above (WebKit's codes for a blocked load). The page that
                // was there is still there; without one, the card says so.
                bool quiet = e.Code == -999 || e.Domain == "WebKitErrorDomain" && (e.Code == 102 || e.Code == 104);
                if (quiet && !p.pvWaiting && p.pvCert == null)
                    p.PvState();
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
                    done(NSUrlSessionAuthChallengeDisposition.CancelAuthenticationChallenge, null);
                    if (Mine(w))
                        p.PvNote("Sign-in prompt blocked (the preview shows none)");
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

            // Never a second window: Policy opens the page in a tab, or refuses it.
            [Export("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:")]
            public WKWebView NewWindow(WKWebView w, WKWebViewConfiguration c, WKNavigationAction a, WKWindowFeatures x)
            {
                return null;
            }

            [Export("webView:requestMediaCapturePermissionForOrigin:initiatedByFrame:type:decisionHandler:")]
            public void Capture(WKWebView w, WKSecurityOrigin o, WKFrameInfo fr, WKMediaCaptureType t, Action<WKPermissionDecision> d)
            {
                d(WKPermissionDecision.Deny);
            }

            // Shows a question of the page, clearly marked as such.
            void Ask(WKFrameInfo fr, string text, bool two, Action<bool> done)
            {
                if (TestHidden || p.pv == null || p.pv.Hidden)
                {
                    done(false);
                    return;
                }
                var o = fr.SecurityOrigin;
                var a = new NSAlert
                {
                    MessageText = "The page " + TextClean.Clean(o.Host ?? "", 100) + (o.Port > 0 ? ":" + o.Port : "") + " says",
                    InformativeText = TextClean.Clean(text ?? "", 1000),
                };
                a.AddButton("OK");
                if (two)
                    a.AddButton("Cancel");
                a.BeginSheet(p.f.win, r => done(r == NSModalResponse.OK || (long)r == 1000));
            }

            [Export("webView:runJavaScriptAlertPanelWithMessage:initiatedByFrame:completionHandler:")]
            public void Alert(WKWebView w, string m, WKFrameInfo fr, Action done)
            {
                Ask(fr, m, false, _ => done());
            }

            [Export("webView:runJavaScriptConfirmPanelWithMessage:initiatedByFrame:completionHandler:")]
            public void Confirm(WKWebView w, string m, WKFrameInfo fr, Action<bool> done)
            {
                Ask(fr, m, true, done);
            }

            [Export("webView:runOpenPanelWithParameters:initiatedByFrame:completionHandler:")]
            public void Pick(WKWebView w, WKOpenPanelParameters q, WKFrameInfo fr, Action<NSArray> done)
            {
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
                if (p.pvNav != this)
                    return;
                string s = (m.Body as NSString)?.ToString();
                if (s == null || s.Length > 20000)
                    return;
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
                        if (T("k") == "net")
                        {
                            p.PvAddNet(
                                new NetEntry
                                {
                                    method = "",
                                    url = PreviewRedact.Url(T("url")),
                                    type = PreviewRedact.Cap(T("type"), 30),
                                    status = I("status"),
                                    ms = I("ms"),
                                }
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
                            },
                            (x, q) => x.seq = q
                        );
                        p.PvPushSoon();
                    }
                }
                catch { }
            }
        }

        void PvAddNet(NetEntry e)
        {
            e.time = DateTime.Now.ToString("HH:mm:ss.fff");
            pvNet.Add(e, (x, q) => x.seq = q);
            PvPushSoon();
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

        // Runs in every page: sends console lines, errors, and slow or failed requests to DidReceiveScriptMessage.
        const string PvCapture = """
(()=>{'use strict';
const h=window.webkit&&webkit.messageHandlers&&webkit.messageHandlers.pvlog;if(!h)return;const post=h.postMessage.bind(h),S=JSON.stringify;let n=0;setInterval(()=>{n=0},1000);
const send=o=>{if(n++<200)try{post(S(o))}catch(e){}};
const str=v=>{if(typeof v==='string')return v;if(v instanceof Error)return v.stack?v.name+': '+v.message+'\n'+v.stack:String(v);try{const s=S(v);return s===undefined?String(v):s}catch(e){return String(v)}};
const log=(lv,a,url,line)=>{let t='';for(const x of a){if(t.length>2000)break;t+=(t?' ':'')+str(x)}send({k:'log',lv,text:t.slice(0,2200),url:url||'',line:line||0})};
for(const[m,lv]of[['log','info'],['info','info'],['warn','warn'],['error','error'],['debug','debug']]){const o=console[m];console[m]=function(...a){log(lv,a);return o.apply(this,a)}}
addEventListener('error',e=>{const t=e.target;if(t&&t!==window&&(t.src||t.href))log('error',['Could not load '+(t.src||t.href)]);else log('error',['Uncaught '+(e.error?str(e.error):e.message)],e.filename,e.lineno)},true);
addEventListener('unhandledrejection',e=>log('error',['Uncaught (in promise) '+str(e.reason)]));
try{new PerformanceObserver(l=>{for(const e of l.getEntries()){const s=e.responseStatus||0;if(s>=400||e.duration>=1000)send({k:'net',url:e.name,type:e.initiatorType,status:s,ms:Math.round(e.duration)})}}).observe({type:'resource',buffered:true})}catch(e){}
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
                PvNote("Screenshot copied to the clipboard");
            }
            catch (Exception e)
            {
                PvNote("Screenshot failed: " + e.Message);
            }
        }

        // ---- "Pick": the same script as on Windows (app/PreviewPicker.cs), in a world of its own ----

        static string PvPicksPath => Path.Combine(Profile.LocalDir, "preview-picks");
        int pvPickGen; // goes up when a pick starts or ends, so that a late answer does not count
        bool pvPicking;
        byte[] pvPickPng;

        Task<string> PvRun(string body)
        {
            var done = new TaskCompletionSource<string>();
            pv.CallAsyncJavaScript(
                body,
                null,
                null,
                WKContentWorld.Create("chilli-pick"),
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
                PvNote("Open a page first, then pick a part of it");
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
                var p = PreviewPick.Read(await PvRun(script + "\nreturn await chilliPick.start();"));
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
                        signed = false,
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
                await PvRun(script);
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
