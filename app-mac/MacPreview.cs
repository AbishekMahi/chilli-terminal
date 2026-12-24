using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using WebKit;

// The preview of local web pages on a Mac, with the messages of app/PreviewHost.cs and the address rules of app/PreviewUrl.cs.
// It is a web view of its own over a box that the page reserves, without any part of Chilli in it. Nothing is kept.
// Addresses are judged before opening, at every navigation, and by a block list of WebKit for everything that a page loads.
// Not on a Mac: agents reading the preview, "stay signed in", and importing sign-ins.
partial class MainForm
{
    PvView pv;
    PvNav pvNav;
    IDisposable pvTitle;
    bool pvCreating,
        pvPanel,
        pvAllowExternal,
        pvNavigated,
        pvWantShow,
        pvLoading;
    int pvGen;
    string pvPending,
        pvFileRoot,
        pvLastError = "",
        pvAllowText;
    List<string> pvAllow = new List<string>();
    long pvLoadMs = -1;
    double pvZoom = 1;
    CGRect pvRect;
    readonly HashSet<string> pvNames = new HashSet<string>(); // names of the allow list that lead to this Mac or a private network
    readonly Dictionary<string, string> pvTrusted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // host:port to the SHA-256 of its certificate
    readonly Ring<ConsoleEntry> pvCons = new Ring<ConsoleEntry>(1000);
    readonly Ring<NetEntry> pvNet = new Ring<NetEntry>(500);
    long pvSentCons,
        pvSentNet;
    Timer pvPush;
    readonly System.Diagnostics.Stopwatch pvWatchTime = new System.Diagnostics.Stopwatch();
    HashSet<string> pvKeys = new HashSet<string>(StringComparer.Ordinal);
    FileSystemWatcher pvWatcher;
    Timer pvDebounce;
    static readonly JsonSerializerOptions PvJson = new JsonSerializerOptions { IncludeFields = true };

    void PvPost(object o)
    {
        Post(JsonSerializer.Serialize(o, PvJson));
    }

    string PvUrl => pv?.Url?.AbsoluteString ?? "";

    void PvState()
    {
        PvPost(
            new
            {
                t = "preview",
                ev = "state",
                open = pv != null,
                creating = pvCreating,
                url = pvPending ?? PvUrl,
                title = pv != null ? TextClean.Clean(pv.Title ?? "", 300) : "",
                back = pv?.CanGoBack ?? false,
                fwd = pv?.CanGoForward ?? false,
                loading = pvLoading,
                loadMs = pvLoadMs,
                blocked = 0,
                blockedHosts = new string[0],
                external = pvAllowExternal,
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

    static bool PvIsName(PreviewUrlResult r)
    {
        return r.Kind == "http" && r.Cls == "listed" && PreviewUrl.HostClass(r.Host) == "name";
    }

    void OnPreview(JsonElement r)
    {
        string S(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        double D(string k)
        {
            return
                r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d)
                ? d
                : 0;
        }
        bool B(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        }
        switch (S("op"))
        {
            case "open":
                PvOpen(S("url"));
                break;
            case "rect":
                pvRect = new CGRect(D("x"), D("y"), Math.Max(0, D("w")), Math.Max(0, D("h")));
                pvZoom = Math.Max(0.25, Math.Min(1, D("zoom") > 0 ? D("zoom") : 1));
                pvWantShow = B("show") && pvRect.Width > 4 && pvRect.Height > 4;
                PvPlace();
                break;
            case "close":
                PvClose();
                break;
            case "nav":
                if (pv == null)
                    break;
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
            case "external":
            {
                string u = ExternalUrl.Safe(S("url"));
                if (u != null)
                    OpenWeb(u);
                break;
            }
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
                    pvTrusted[key] = fp;
                    if (pvNav.BadUrl != null)
                        PvOpen(pvNav.BadUrl);
                }
                break;
            }
            case "keys":
                pvKeys = new HashSet<string>(StringComparer.Ordinal);
                if (r.TryGetProperty("list", out var kl) && kl.ValueKind == JsonValueKind.Array)
                    foreach (var k in kl.EnumerateArray())
                        if (k.ValueKind == JsonValueKind.String && pvKeys.Count < 200)
                            pvKeys.Add(k.GetString());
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
                PostLater(new { t = "toast", text = "Preview console log copied" });
                break;
            }
            case "watch":
                PvWatch(B("on") ? S("dir") : null);
                PvState();
                break;
            case "logs":
                PvLogs(true);
                break;
            case "status":
                PvState();
                break;
            case "agent":
            case "keep":
            case "importPick":
                PvState();
                PvNote("This part of the preview is not in the Mac version yet");
                break;
        }
    }

    void PvNote(string text)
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

    // ---- Open and close ----

    async void PvOpen(string raw)
    {
        var c = PreviewUrl.Check(raw, PvAllowHosts());
        if (!c.Ok)
        {
            PvPost(
                new
                {
                    t = "preview",
                    ev = "refused",
                    url = TextClean.Clean(raw, 300),
                    why = c.Why,
                }
            );
            return;
        }
        int gen = ++pvGen;
        pvPending = c.Url;
        pvLastError = "";
        if (pv == null)
        {
            pvCreating = true;
            PvState();
        }
        try
        {
            // "localhost" and the names of the allow list must lead to this Mac or a private network.
            if (c.Kind == "http" && PreviewUrl.Ipv4(c.Host) == null && !c.Host.Contains(':'))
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
                            t = "preview",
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
                if (c.Kind == "file")
                {
                    if (!File.Exists(c.Path))
                    {
                        pvLastError = "This file is not there any more";
                        PvState();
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
            return;
        if (pv.Url == null)
        {
            if (pvNav.Last != null)
                PvOpen(pvNav.Last);
        }
        else
            pv.Reload();
    }

    void PvMake()
    {
        var c = new WKWebViewConfiguration
        {
            WebsiteDataStore = WKWebsiteDataStore.NonPersistentDataStore,
            ProcessPool = new WKProcessPool(),
        };
        pvNav = new PvNav(this);
        c.UserContentController.AddScriptMessageHandler(pvNav, "pvlog");
        c.UserContentController.AddUserScript(new WKUserScript(new NSString(PvNoPeer), WKUserScriptInjectionTime.AtDocumentStart, false));
        c.UserContentController.AddUserScript(new WKUserScript(new NSString(PvCapture), WKUserScriptInjectionTime.AtDocumentStart, false));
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
            pv.Inspectable = CfgBool("preview.devtools", false);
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
        win.ContentView.AddSubview(pv, NSWindowOrderingMode.Above, web);
        pvNavigated = false;
        PvPlace();
    }

    void PvClose()
    {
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
            bool had = win.FirstResponder is NSView v && v.IsDescendantOf(w);
            w.StopLoading();
            w.NavigationDelegate = null;
            w.UIDelegate = null;
            w.Configuration.UserContentController.RemoveScriptMessageHandler("pvlog");
            w.Configuration.UserContentController.RemoveAllUserScripts();
            w.RemoveFromSuperview();
            w.Dispose();
            if (had)
                win.MakeFirstResponder(web);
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
        pvLastError = "";
        PvState();
    }

    void PvPlace()
    {
        if (pv == null)
            return;
        var h = win.ContentView.Bounds.Height;
        double z = web.PageZoom;
        var f = new CGRect(
            Math.Round(pvRect.X * z),
            win.ContentView.IsFlipped ? Math.Round(pvRect.Y * z) : h - Math.Round((pvRect.Y + pvRect.Height) * z),
            Math.Round(pvRect.Width * z),
            Math.Round(pvRect.Height * z)
        );
        if (pv.Frame != f)
            pv.Frame = f;
        if (Math.Abs((double)pv.PageZoom - pvZoom) > 0.001)
            pv.PageZoom = (nfloat)pvZoom;
        if (pv.Hidden == pvWantShow)
        {
            pv.Hidden = !pvWantShow;
            if (!pvWantShow && win.FirstResponder is NSView v && v.IsDescendantOf(pv))
                win.MakeFirstResponder(web);
        }
    }

    // ---- What a page may load ----

    // The block list for WebKit. First everything is blocked, then the allowed addresses are let through. The port and the slash
    // are part of the pattern, so "http://localhost:80@elsewhere/" does not match.
    internal static string PvRuleText(IEnumerable<string> hosts, bool external, string fileRoot)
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
        if (external)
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
        var allow = PvAllowHosts();
        var hosts = allow.Where(h => !h.StartsWith("*") && PreviewUrl.HostClass(h) != "name").Concat(pvNames);
        string text = PvRuleText(hosts, pvAllowExternal, pvFileRoot);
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
                BeginInvoke(
                    new Action(() =>
                    {
                        if (pv != w || gen != pvRuleGen)
                            return;
                        var u = w.Configuration.UserContentController;
                        if (list == null)
                        {
                            w.Rules = null;
                            pvLastError = "The preview could not set its block list, so nothing was opened";
                            MacLog.Write("preview", new InvalidOperationException(err?.LocalizedDescription ?? "no rule list"));
                            PvClose();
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
        readonly MainForm f;
        internal string Rules;

        public PvView(MainForm x, CGRect r, WKWebViewConfiguration c)
            : base(r, c)
        {
            f = x;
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
                        f.PvReload();
                        return true;
                    }
                    string combo = (cmd ? "cmd+" : "") + (ctrl ? "ctrl+" : "") + (alt ? "alt+" : "") + (shift ? "shift+" : "") + k;
                    if (f.pvKeys.Contains(combo))
                    {
                        f.PvPost(
                            new
                            {
                                t = "preview",
                                ev = "key",
                                combo,
                            }
                        );
                        return true;
                    }
                }
            }
            return base.PerformKeyEquivalent(e);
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
        readonly MainForm f;
        internal string Last,
            BadKey,
            BadFp,
            BadUrl;

        public PvNav(MainForm x)
        {
            f = x;
        }

        bool Mine(WKWebView w)
        {
            return f.pv == w && f.pvNav == this;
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
                var v = PreviewUrl.Request(u, f.PvAllowHosts(), f.pvAllowExternal, f.pvFileRoot, out string h);
                decide(
                    u == "about:srcdoc" || v == PreviewUrl.Verdict.Allow || v == PreviewUrl.Verdict.Dns && f.pvNames.Contains(h)
                        ? WKNavigationActionPolicy.Allow
                        : WKNavigationActionPolicy.Cancel
                );
                return;
            }
            var c = PreviewUrl.Check(u, f.PvAllowHosts());
            if (a.ShouldPerformDownload)
            {
                decide(WKNavigationActionPolicy.Cancel);
                f.PvNote("Download blocked: " + PreviewRedact.Url(u));
                return;
            }
            if (!c.Ok && u != "about:blank")
            {
                decide(WKNavigationActionPolicy.Cancel);
                if (IsWeb(u) || u.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                    f.PvPost(
                        new
                        {
                            t = "preview",
                            ev = "blockedNav",
                            url = PreviewRedact.Cap(u, 600),
                            why = c.Why,
                            popup = a.TargetFrame == null,
                            redirect = false,
                            external = IsWeb(u),
                        }
                    );
                else
                    f.PvNote("Blocked a link that would start another program (" + PreviewRedact.Cap(u, 80) + ")");
                return;
            }
            // A page of another folder, or a name that was not looked up yet, is opened from the start with its own block list.
            bool again =
                c.Ok
                && (
                    PvIsName(c) && !f.pvNames.Contains(c.Host)
                    || c.Kind == "file" && Path.GetDirectoryName(c.Path) != f.pvFileRoot
                    || c.Kind == "http" && f.pvFileRoot != null
                );
            if (again || a.TargetFrame == null)
            {
                decide(WKNavigationActionPolicy.Cancel);
                if (c.Ok)
                    f.BeginInvoke(new Action(() => f.PvOpen(u)));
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
                    f.PvNote("Download blocked: " + PreviewRedact.Url(r.Response.Url?.AbsoluteString ?? ""));
                return;
            }
            if (r.IsForMainFrame && r.Response is NSHttpUrlResponse h && h.StatusCode >= 400)
                f.PvAddNet(
                    new NetEntry
                    {
                        method = "GET",
                        type = "Document",
                        url = PreviewRedact.Url(h.Url?.AbsoluteString ?? ""),
                        status = (int)h.StatusCode,
                    }
                );
        }

        [Export("webView:didStartProvisionalNavigation:")]
        public void Started(WKWebView w, WKNavigation n)
        {
            if (!Mine(w))
                return;
            f.pvLoading = true;
            f.pvLoadMs = -1;
            f.pvLastError = "";
            f.pvWatchTime.Restart();
            f.PvState();
        }

        [Export("webView:didCommitNavigation:")]
        public void Committed(WKWebView w, WKNavigation n)
        {
            if (Mine(w))
                f.PvState();
        }

        [Export("webView:didFinishNavigation:")]
        public void Finished(WKWebView w, WKNavigation n)
        {
            if (!Mine(w))
                return;
            f.pvLoading = false;
            f.pvLoadMs = f.pvWatchTime.ElapsedMilliseconds;
            f.PvState();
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
            f.pvLoading = false;
            // Stopped (NSURLErrorCancelled), or refused by the rules above (WebKit's codes for a blocked load).
            bool quiet = e.Code == -999 || e.Domain == "WebKitErrorDomain" && (e.Code == 102 || e.Code == 104);
            if (!quiet)
                f.pvLastError = "Could not load the page (" + TextClean.Clean(e.LocalizedDescription ?? "", 200).TrimEnd('.') + ")";
            f.PvState();
        }

        [Export("webViewWebContentProcessDidTerminate:")]
        public void Ended(WKWebView w)
        {
            if (!Mine(w))
                return;
            f.pvLoading = false;
            f.pvLastError = "The preview page stopped. Press reload.";
            f.PvState();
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
                    f.PvNote("Sign-in prompt blocked (the preview shows none)");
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
            var k = PreviewUrl.Check(url, f.PvAllowHosts());
            string key = k.Ok ? k.Host + ":" + k.Port : "";
            if (Mine(w) && key.Length > 0 && fp.Length == 64 && f.pvTrusted.TryGetValue(key, out string have) && have == fp)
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
                f.PvPost(
                    new
                    {
                        t = "preview",
                        ev = "certError",
                        key,
                        fp,
                        url,
                        status = "not trusted by this Mac",
                    }
                );
            }
        }

        // Never a second window: Policy opens the page here or refuses it.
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
            if (TestHidden || f.pv == null || f.pv.Hidden)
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
            a.BeginSheet(f.win, r => done(r == NSModalResponse.OK || (long)r == 1000));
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
        public void Pick(WKWebView w, WKOpenPanelParameters p, WKFrameInfo fr, Action<NSArray> done)
        {
            if (TestHidden)
            {
                done(null);
                return;
            }
            var o = new NSOpenPanel
            {
                AllowsMultipleSelection = p.AllowsMultipleSelection,
                CanChooseDirectories = p.AllowsDirectories,
                CanChooseFiles = true,
            };
            o.BeginSheet(f.win, r => done(r == 1 ? NSArray.FromNSObjects(o.Urls) : null));
        }

        // Console lines and slow or failed requests, as the page itself tells them. Only text for the list; nothing acts on it.
        [Export("userContentController:didReceiveScriptMessage:")]
        public void DidReceiveScriptMessage(WKUserContentController c, WKScriptMessage m)
        {
            if (f.pvNav != this)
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
                        return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : 0;
                    }
                    if (T("k") == "net")
                    {
                        f.PvAddNet(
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
                    f.pvCons.Add(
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
                    f.PvPushSoon();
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
        if (!pvPanel)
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
                t = "preview",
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

    void PvWatch(string dir)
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
                    BeginInvoke(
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
