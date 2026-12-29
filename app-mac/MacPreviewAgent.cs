using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;
using Network;
using WebKit;

// What an agent may do in the preview of a Mac. The calls, the switches, the log and the refusals are those of Windows
// (app/PreviewAgent.cs, PreviewActions.cs, PreviewMore.cs, PreviewLab.cs). This file gives them the web view under the names
// that they use, and answers from WebKit: with app-mac/preview-page.js in a world of its own inside the page, or by itself.
// What WebKit cannot do ends with an error that says so.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const string NotOnMac = "not possible in the Mac version: ";
        const int AgentPanelMs = 3000,
            LayoutWaitMs = 250;
        const long MaxDropBytes = 20L << 20;

        // ---- The web view under its Windows name ----

        sealed class CoreWebView2
        {
            readonly PreviewPane p;
            public readonly WKWebView View;
            public readonly CookieJar CookieManager;

            public CoreWebView2(PreviewPane x, WKWebView v)
            {
                p = x;
                View = v;
                CookieManager = new CookieJar(v.Configuration.WebsiteDataStore.HttpCookieStore);
            }

            // the page that is there, not the one that is on its way
            public string Source => p.pvAt;
            public string DocumentTitle => View.Title ?? "";
            public bool CanGoBack => View.CanGoBack;
            public bool CanGoForward => View.CanGoForward;
            public bool IsSuspended => false;

            public void Resume() { }

            public void GoBack()
            {
                View.GoBack();
            }

            public void GoForward()
            {
                View.GoForward();
            }

            public void Reload()
            {
                p.PvReload();
            }

            public Task<string> CallDevToolsProtocolMethodAsync(string method, string args)
            {
                return p.PvEngine(this, method, args);
            }

            public CoreWebView2DevToolsProtocolEventReceiver GetDevToolsProtocolEventReceiver(string name)
            {
                return new CoreWebView2DevToolsProtocolEventReceiver();
            }
        }

        sealed class CoreWebView2DevToolsProtocolEventReceivedEventArgs : EventArgs
        {
            public string ParameterObjectAsJson = "{}";
        }

        // Windows tells here what a page lets go of. On a Mac the page script drags by itself, so nothing ever comes.
        sealed class CoreWebView2DevToolsProtocolEventReceiver
        {
            public event EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> DevToolsProtocolEventReceived
            {
                add { }
                remove { }
            }
        }

        enum CoreWebView2CookieSameSiteKind
        {
            None,
            Lax,
            Strict,
        }

        sealed class CoreWebView2Cookie
        {
            public string Name = "",
                Value = "",
                Domain = "",
                Path = "/";
            public bool IsHttpOnly,
                IsSecure;
            public CoreWebView2CookieSameSiteKind SameSite;
            public NSHttpCookie From; // as the store gave it
            DateTime? until;
            public bool IsSession => !until.HasValue;
            public DateTime Expires
            {
                get { return until ?? DateTime.MinValue; }
                set { until = value; }
            }

            public static CoreWebView2Cookie Read(NSHttpCookie k)
            {
                string same = k.SameSitePolicy?.ToString() ?? "";
                var c = new CoreWebView2Cookie
                {
                    Name = k.Name ?? "",
                    Value = k.Value ?? "",
                    Domain = k.Domain ?? "",
                    Path = k.Path ?? "/",
                    IsHttpOnly = k.IsHttpOnly,
                    IsSecure = k.IsSecure,
                    SameSite =
                        same.Equals("strict", StringComparison.OrdinalIgnoreCase) ? CoreWebView2CookieSameSiteKind.Strict
                        : same.Equals("lax", StringComparison.OrdinalIgnoreCase) ? CoreWebView2CookieSameSiteKind.Lax
                        : CoreWebView2CookieSameSiteKind.None,
                    From = k,
                };
                if (!k.IsSessionOnly && k.ExpiresDate != null)
                    c.until = (DateTime)k.ExpiresDate;
                return c;
            }

            public NSHttpCookie Write()
            {
                var o = From?.Properties == null ? new NSMutableDictionary() : new NSMutableDictionary(From.Properties);
                o[NSHttpCookie.KeyName] = new NSString(Name);
                o[NSHttpCookie.KeyValue] = new NSString(Value);
                o[NSHttpCookie.KeyDomain] = new NSString(Domain);
                o[NSHttpCookie.KeyPath] = new NSString(Path);
                if (IsSecure)
                    o[NSHttpCookie.KeySecure] = new NSString("TRUE");
                if (IsHttpOnly)
                    o[new NSString("HttpOnly")] = new NSString("TRUE");
                if (SameSite != CoreWebView2CookieSameSiteKind.None)
                    o[NSHttpCookie.KeySameSitePolicy] =
                        SameSite == CoreWebView2CookieSameSiteKind.Lax ? NSHttpCookie.KeySameSiteLax : NSHttpCookie.KeySameSiteStrict;
                if (until.HasValue)
                {
                    o.Remove(NSHttpCookie.KeyDiscard);
                    o.Remove(NSHttpCookie.KeyMaximumAge);
                    o[NSHttpCookie.KeyExpires] = (NSDate)DateTime.SpecifyKind(until.Value.ToUniversalTime(), DateTimeKind.Utc);
                }
                return NSHttpCookie.CookieFromProperties(o);
            }
        }

        sealed class CookieJar
        {
            readonly WKHttpCookieStore store;

            public CookieJar(WKHttpCookieStore s)
            {
                store = s;
            }

            public async Task<List<CoreWebView2Cookie>> GetCookiesAsync(string url)
            {
                return (await store.GetAllCookiesAsync() ?? new NSHttpCookie[0]).Select(CoreWebView2Cookie.Read).ToList();
            }

            public CoreWebView2Cookie CreateCookie(string name, string value, string domain, string path)
            {
                return new CoreWebView2Cookie
                {
                    Name = name,
                    Value = value,
                    Domain = domain,
                    Path = path,
                };
            }

            public void AddOrUpdateCookie(CoreWebView2Cookie k)
            {
                var x = k.Write();
                if (x == null)
                    throw new InvalidOperationException("this cookie is not a valid one");
                _ = store.SetCookieAsync(x);
            }

            public void DeleteCookie(CoreWebView2Cookie k)
            {
                if (k.From != null)
                    _ = store.DeleteCookieAsync(k.From);
            }

            public async void DeleteAllCookies()
            {
                foreach (var k in await store.GetAllCookiesAsync() ?? new NSHttpCookie[0])
                    _ = store.DeleteCookieAsync(k);
            }
        }

        // ---- What the shared files know of a web view ----

        CoreWebView2 pcore; // there exactly while pv is
        bool pvCdpOn; // the panel is open or agents may read, as on Windows
        const bool pvLocalAnswer = false; // WebKit does not say which address answered
        bool pvWebChecked; // its names were looked up, because agents may use it
        int pvCssW,
            pvCssH,
            pvAgentUses;
        const string pvEngine = "webkit";
        string pvAt = "about:blank"; // the address of the page that is there
        readonly Ring<NetEntry> pvAll = new Ring<NetEntry>(500);
        long pvAllFrom,
            pvNetAt = -QuietMs;
        const int QuietMs = 500;
        bool pvShown => pv != null && pvWantShow && PvSeen;

        // A request that just ended may be followed by the next one: WebKit does not tell about those that still run.
        bool PvRequestsRun => Environment.TickCount64 - pvNetAt < QuietMs;

        // Between two pages the old one stays the one that counts, and every answer of the page names its address.
        const bool PvAgentLeaving = false;

        static bool SafeSuspended()
        {
            return false;
        }

        void PvCdp()
        {
            pvCdpOn = pv != null && (pvPanel || PvAgentAllowed);
        }

        void PvNavigate(PreviewUrlResult chk)
        {
            if (chk != null && chk.Ok)
                PvOpen(chk.Url, PvBy.Reopen, pvWeb);
        }

        // A page that nobody looks at is drawn behind Chilli's own page until the call ends.
        void PvUseBegin()
        {
            PvRememberKeyboard();
            pvAgentUses++;
            PvPlace();
        }

        void PvUseEnd()
        {
            pvAgentUses--;
            PvPlace();
#if TESTDRIVE
            // for the live test: an agent must not take the keyboard
            if (TestHidden && Environment.GetEnvironmentVariable("CHILLI_TEST_DRIVE") is string drive)
                File.AppendAllText(
                    Path.Combine(drive, "keyboard.txt"),
                    f.win.FirstResponder is NSView v && pv != null && v.IsDescendantOf(pv) ? "page\n" : "kept\n"
                );
#endif
        }

        public (int W, int H, bool Shown) PvAgentSized(int w, int h)
        {
            if (!pvShown && w > 0 && h > 0)
            {
                pvRect = new CGRect(pvRect.X, pvRect.Y, w, h);
                pvZoom = 1;
                pvCssW = w;
                pvCssH = h;
                PvPlace();
            }
            return (pvCssW, pvCssH, pvShown);
        }

        // While agents use websites, everything they load goes through the filter (MacWebFilter.cs). It stays on for the store,
        // also for the other tabs that use it. False: this website may not be used by agents.
        bool PvGuard()
        {
            if (!pvWeb || !PvAgentAllowed)
                return true;
            f.pvFilter ??= new WebFilter(PreviewUrl.AddressesPublic);
            using (var at = NWEndpoint.Create("127.0.0.1", f.pvFilter.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            using (var way = NWProxyConfig.CreateSocksV5(at))
            {
                if (way == null)
                    return false;
                way.FailoverAllowed = false; // without the filter nothing loads
                return MacNative.UseProxy(pv.Configuration.WebsiteDataStore.Handle, way.Handle);
            }
        }

        // A name that leads into this Mac or its network is refused with words here, before the filter would.
        static async Task<bool> PvPublicName(string host)
        {
            try
            {
                return PreviewUrl.AddressesPublic(
                    await System.Net.Dns.GetHostAddressesAsync(host.Trim('[', ']')).WaitAsync(TimeSpan.FromSeconds(3))
                );
            }
            catch
            {
                return false;
            }
        }

        // ---- Events that the shared files listen to ----

        readonly Dictionary<string, Action<string>> pvOn = new Dictionary<string, Action<string>>();

        void PvTell(string name, object o)
        {
            if (pvOn.TryGetValue(name, out var handle))
                handle(JsonSerializer.Serialize(o));
        }

        // ---- The calls ----

        // Null when this system can do it. What only works in part says so in its answer (MacPreviewNet.cs).
        static string PvNotHere(string call)
        {
            return null;
        }

        static readonly Dictionary<string, string> CannotEmulate = new Dictionary<string, string>
        {
            ["Emulation.setTimezoneOverride"] =
                "another time zone (WebKit has no way for that, and Date would still count in the time zone of the Mac)",
        };

        async Task<string> PvEngine(CoreWebView2 c, string method, string json)
        {
            if (pcore != c)
                throw new InvalidOperationException("the page was closed");
            using (var d = JsonDocument.Parse(json))
            {
                var a = d.RootElement;
                switch (method)
                {
                    case "Accessibility.enable":
                    case "Accessibility.disable":
                    case "DOM.enable":
                    case "Overlay.enable":
                    case "Page.setInterceptFileChooserDialog": // Pick (MacPreviewPane.cs) does it always
                    case "Page.screencastFrameAck":
                    case "Runtime.terminateExecution": // WebKit cannot stop a script, it goes on without its answer
                        return "{}";
                    case "Page.handleJavaScriptDialog":
                        PvAskEnd(Tb(a, "accept"), Ts(a, "promptText"));
                        return "{}";
                    case "Page.startScreencast":
                        PvCast(c);
                        return "{}";
                    case "Page.stopScreencast":
                        pvCasting = false;
                        return "{}";
                    case "Input.setInterceptDrags": // a drag is made inside the page, never with real events
                        pvDragging = Tb(a, "enabled");
                        return "{}";
                    case "Input.dispatchMouseEvent":
                        return await PvMouseEvent(c, json, a);
                    case "Runtime.evaluate": // the script of another language (app/PreviewLab.cs)
                        if (!pvLab)
                            throw new ActFailed(LabOnly);
                        await PvEvaluate(c.View, Js(a, "expression"));
                        return "{}";
                    case "Network.setBlockedURLs":
                    case "Network.emulateNetworkConditions":
                    case "Network.getResponseBody":
                        return await PvNetCall(c, method, a);
                    case "DOM.setFileInputFiles":
                        await PvGiveFiles(c, Ji(a, "backendNodeId"), Tl(a, "files", MaxFiles));
                        return "{}";
                    case "Input.dispatchDragEvent":
                        return await PvInPage(c, method, PvWithContent(a));
                    case "Page.addScriptToEvaluateOnNewDocument":
                        return JsonSerializer.Serialize(new { identifier = PvAddScript(Js(a, "source")) });
                    case "Page.removeScriptToEvaluateOnNewDocument":
                        PvDropScript(Js(a, "identifier"));
                        return "{}";
                    case "Runtime.addBinding":
                        PvAddScript("window.__chilliStep=s=>webkit.messageHandlers.pvstep.postMessage(String(s))", "step");
                        await PvPageScript(
                            c.View,
                            "window.__chilliStep=s=>webkit.messageHandlers.pvstep.postMessage(String(s))",
                            WKContentWorld.Page
                        );
                        return "{}";
                    case "Runtime.removeBinding":
                        PvDropScript("step");
                        await PvPageScript(c.View, "delete window.__chilliStep", WKContentWorld.Page);
                        return "{}";
                    case "Network.setExtraHTTPHeaders":
                        pvHeaders = Jo(a, "headers").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.ToString());
                        return "{}";
                }
                if (method.StartsWith("Emulation.", StringComparison.Ordinal))
                {
                    await PvEmulated(c, method, a);
                    return "{}";
                }
                if (
                    method.StartsWith("DOM.", StringComparison.Ordinal)
                    || method.StartsWith("Accessibility.", StringComparison.Ordinal)
                    || method.StartsWith("Input.", StringComparison.Ordinal)
                    || method.StartsWith("Overlay.", StringComparison.Ordinal)
                    || method == "Page.getLayoutMetrics"
                )
                    return await PvInPage(c, method, json);
                throw new ActFailed(NotOnMac + method);
            }
        }

        static string pvPageCode;
        static readonly WKContentWorld AgentWorld = WKContentWorld.Create("chilli-agent");
        long pvInputAt = -AgentPanelMs;

        // Runs one function of preview-page.js. The answer counts only when it comes from a page that agents may read.
        async Task<string> PvInPage(CoreWebView2 c, string method, string json)
        {
            if (method.StartsWith("Input.", StringComparison.Ordinal))
                pvInputAt = Environment.TickCount64;
            const string call = "return Object.hasOwn(globalThis,'chilliPage')?globalThis.chilliPage(method,JSON.parse(args)):null";
            using (
                var args = NSDictionary<NSString, NSObject>.FromObjectsAndKeys(
                    new NSObject[] { new NSString(method), new NSString(json) },
                    new[] { new NSString("method"), new NSString("args") },
                    2
                )
            )
            {
                string s = PvText(await PvPageScript(c.View, call, AgentWorld, args));
                if (s == null)
                {
                    pvPageCode = pvPageCode ?? PvReadPageCode();
                    await PvPageScript(c.View, pvPageCode, AgentWorld);
                    s = PvText(await PvPageScript(c.View, call, AgentWorld, args));
                }
                if (s == null || pcore != c)
                    throw new InvalidOperationException("the page did not answer");
                using (var d = JsonDocument.Parse(s, new JsonDocumentOptions { MaxDepth = 512 }))
                {
                    if (!PvAgentCheck(Js(d.RootElement, "at")).Ok)
                        throw new ActFailed("the page changed, read it again (preview.text)");
                    return Jo(d.RootElement, "is").GetRawText();
                }
            }
        }

        static string PvReadPageCode()
        {
            using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("preview-page.js"))
            using (var r = new StreamReader(s))
                return r.ReadToEnd();
        }

        static string PvText(NSObject o)
        {
            return (o as NSString)?.ToString();
        }

        // Body of a function that may wait. An error of the script comes back as an exception with its words.
        static Task<NSObject> PvPageScript(WKWebView w, string body, WKContentWorld world, NSDictionary<NSString, NSObject> args = null)
        {
            var done = new TaskCompletionSource<NSObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            w.CallAsyncJavaScript(
                body,
                args,
                null,
                world,
                (v, e) =>
                {
                    if (e != null)
                        done.TrySetException(new InvalidOperationException(PvScriptError(e)));
                    else
                        done.TrySetResult(v);
                }
            );
            return done.Task;
        }

        static string PvScriptError(NSError e)
        {
            return e.UserInfo?[new NSString("WKJavaScriptExceptionMessage")]?.ToString() ?? e.LocalizedDescription;
        }

        // ---- Files for a page ----

        Action<NSArray> pvPanelAsked; // the page waits for files after a click of an agent
        List<string> pvPanelFiles; // chosen by an agent before the page asks

        // The page wants a file window. True when it is a matter of an agent, so the user sees none.
        bool PvAgentPanel(Action<NSArray> done, bool many)
        {
            if (pvPanelFiles != null)
            {
                var files = pvPanelFiles;
                pvPanelFiles = null;
                done(files.Count == 1 || many ? PvFileList(files) : null);
                return true;
            }
            if (!pvActing && Environment.TickCount64 - pvInputAt > AgentPanelMs)
                return false;
            PvPanelDrop();
            pvPanelAsked = done;
            PvTell("Page.fileChooserOpened", new { backendNodeId = int.MaxValue });
            return true;
        }

        static NSArray PvFileList(List<string> files)
        {
            return NSArray.FromNSObjects(files.Select(x => NSUrl.CreateFileUrl(x, false, null)).ToArray());
        }

        // WebKit needs an answer to every question, also when nobody gives files.
        void PvPanelDrop()
        {
            var done = pvPanelAsked;
            pvPanelAsked = null;
            done?.Invoke(null);
        }

        async Task PvGiveFiles(CoreWebView2 c, int id, List<string> files)
        {
            if (id == int.MaxValue)
            {
                var done = pvPanelAsked;
                pvPanelAsked = null;
                if (done == null)
                    throw new InvalidOperationException("the page does not wait for files any more");
                done(PvFileList(files));
                return;
            }
            pvPanelFiles = files;
            try
            {
                await PvInPage(c, "clickFile", JsonSerializer.Serialize(new { backendNodeId = id }));
                for (int i = 0; i < AgentPanelMs / 50 && pvPanelFiles != null; i++)
                    await Task.Delay(50);
                if (pvPanelFiles != null)
                    throw new InvalidOperationException("the page did not take the files");
            }
            finally
            {
                pvPanelFiles = null;
            }
        }

        static readonly Dictionary<string, string> FileTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".svg"] = "image/svg+xml",
            [".pdf"] = "application/pdf",
            [".txt"] = "text/plain",
            [".csv"] = "text/csv",
            [".html"] = "text/html",
            [".json"] = "application/json",
        };

        // The files that are dropped were checked by PvFilesFor. The page script gets their content, only when they arrive.
        static string PvWithContent(JsonElement a)
        {
            var data = Jo(a, "data");
            var names = Js(a, "type") == "dragEnter" ? Tl(data, "files", MaxFiles) : new List<string>();
            long all = 0;
            foreach (string x in names)
                all += new FileInfo(x).Length;
            if (all > MaxDropBytes)
                throw new ActFailed("files that are dropped: at most 20 MB together. Use upload for more");
            return JsonSerializer.Serialize(
                new
                {
                    type = Js(a, "type"),
                    x = Tn(a, "x"),
                    y = Tn(a, "y"),
                    data = new
                    {
                        items = Jo(data, "items"),
                        files = names.Select(x => new
                        {
                            name = Path.GetFileName(x),
                            type = FileTypes.TryGetValue(Path.GetExtension(x), out string t) ? t : "",
                            data = Convert.ToBase64String(File.ReadAllBytes(x)),
                        }),
                    },
                }
            );
        }

        // ---- A page that asks something: alert, confirm, prompt ----

        sealed class PageAsks
        {
            public string Kind,
                Text,
                Suggested,
                Who;
            public Action<bool, string> Done;
            public NSAlert Shown;
            public NSTextField Field;
        }

        PageAsks pvAsk;

        // The user sees the question when the page is on the screen, and an agent that may read it can answer it as well.
        void PvPageAsks(string kind, WKFrameInfo fr, string text, string suggested, Action<bool, string> done)
        {
            if (pvAsk != null || !pvShown && !PvAgentAllowed || TestHidden && !PvAgentAllowed)
            {
                done(false, null);
                return;
            }
            var o = fr.SecurityOrigin;
            pvAsk = new PageAsks
            {
                Kind = kind,
                Text = TextClean.Clean(text ?? "", 1000),
                Suggested = TextClean.Clean(suggested ?? "", 300),
                Who = "The page " + TextClean.Clean(o.Host ?? "", 100) + (o.Port > 0 ? ":" + o.Port : "") + " says",
                Done = done,
            };
            if (PvAgentAllowed)
                PvTell(
                    "Page.javascriptDialogOpening",
                    new
                    {
                        type = kind,
                        message = pvAsk.Text,
                        defaultPrompt = pvAsk.Suggested,
                    }
                );
            PvAskShow();
        }

        void PvAskShow()
        {
            var q = pvAsk;
            if (q == null || q.Shown != null || !pvShown || TestHidden)
                return;
            q.Shown = new NSAlert { MessageText = q.Who, InformativeText = q.Text };
            q.Shown.AddButton("OK");
            if (q.Kind != "alert")
                q.Shown.AddButton("Cancel");
            if (q.Kind == "prompt")
                q.Shown.AccessoryView = q.Field = new NSTextField(new CGRect(0, 0, 260, 24)) { StringValue = q.Suggested };
            q.Shown.BeginSheet(
                f.win,
                r =>
                {
                    if (pvAsk != q)
                        return; // an agent answered it, or the page is gone
                    q.Shown = null;
                    PvAskEnd(r == NSModalResponse.OK || (long)r == 1000, q.Field?.StringValue);
                }
            );
        }

        void PvAskEnd(bool ok, string text)
        {
            var q = pvAsk;
            if (q == null)
                return;
            pvAsk = null;
            if (q.Shown != null)
                f.win.EndSheet(q.Shown.Window);
            PvTell("Page.javascriptDialogClosed", new { });
            q.Done(ok, ok ? text ?? "" : null);
        }

        // ---- Pictures ----

        bool pvSizing; // the view has another size for a picture

        // One pixel of the picture is one of the page, so that a place in it can be clicked. width in the pixels of the page;
        // full takes the whole length.
        async Task<byte[]> PvShotPng(int width, bool full, ShotHow how = null)
        {
            how = how ?? new ShotHow();
            var c = pcore;
            if (c == null)
                throw new InvalidOperationException("no preview is open");
            if (how.Type == "webp")
                throw new ActFailed(
                    NotOnMac + "pictures of the type webp (ImageIO of macOS reads them but cannot write them). png and jpeg are"
                );
            var w = c.View;
            var clear = new NSString("drawsBackground");
            PvUseBegin();
            try
            {
                double k = (double)w.PageZoom,
                    pw = w.Bounds.Width / k,
                    ph = w.Bounds.Height / k;
                async Task Size(double x, double y)
                {
                    pvSizing = true;
                    pw = x;
                    ph = y;
                    w.Frame = new CGRect(w.Frame.X, w.Frame.Y, Math.Round(x * k), Math.Round(y * k));
                    await Task.Delay(LayoutWaitMs);
                }
                if (PvShotWidth(width) > 0)
                    await Size(PvShotWidth(width), Math.Max(300, ph));
                double[] part = how.Area == null ? null : PvInside(how.Area, pw, ph);
                if (how.Element > 0)
                {
                    part = await PvPartOf(c, how.Element);
                    if (part[2] > pw || part[3] > ph)
                    {
                        await Size(Math.Min(Math.Max(part[2], pw), MaxShotHeight), Math.Min(Math.Max(part[3], ph), MaxShotHeight));
                        part = await PvPartOf(c, how.Element);
                    }
                }
                else if (full)
                    using (var d = JsonDocument.Parse(await PvInPage(c, "Page.getLayoutMetrics", "{}")))
                        await Size(pw, Math.Clamp(Ji(Jo(d.RootElement, "cssContentSize"), "height"), 1, MaxShotHeight));
                if (how.Clear)
                    w.SetValueForKey(NSNumber.FromBoolean(false), clear);
                part = part ?? new[] { 0, 0, pw, ph };
                var img = await w.TakeSnapshotAsync(
                    new WKSnapshotConfiguration
                    {
                        Rect = new CGRect(part[0] * k, part[1] * k, part[2] * k, part[3] * k),
                        AfterScreenUpdates = true,
                    }
                );
                using (img)
                    return PvDrawn(
                        Math.Max(1, (int)Math.Round(part[2] * how.Scale)),
                        Math.Max(1, (int)Math.Round(part[3] * how.Scale)),
                        how.Type,
                        r => img.Draw(r)
                    );
            }
            finally
            {
                if (how.Clear && pcore == c)
                    w.SetValueForKey(NSNumber.FromBoolean(true), clear);
                pvSizing = false;
                PvUseEnd(); // gives the view its place back
            }
        }

        async Task<double[]> PvPartOf(CoreWebView2 c, int id)
        {
            string args = JsonSerializer.Serialize(new { backendNodeId = id });
            await PvInPage(c, "DOM.scrollIntoViewIfNeeded", args);
            return PreviewInput.Bounds(await PvInPage(c, "DOM.getContentQuads", args))
                ?? throw new ActFailed("this element is not visible");
        }

        static byte[] PvDrawn(int w, int h, string type, Action<CGRect> draw)
        {
            using (var rep = new NSBitmapImageRep(IntPtr.Zero, w, h, 8, 4, true, false, NSColorSpace.DeviceRGB, 0, 0))
            {
                NSGraphicsContext.GlobalSaveGraphicsState();
                try
                {
                    NSGraphicsContext.CurrentContext = NSGraphicsContext.FromBitmap(rep);
                    draw(new CGRect(0, 0, w, h));
                }
                finally
                {
                    NSGraphicsContext.GlobalRestoreGraphicsState();
                }
                using (
                    var d = rep.RepresentationUsingTypeProperties(
                        type == "jpeg" ? NSBitmapImageFileType.Jpeg : NSBitmapImageFileType.Png,
                        new NSDictionary()
                    )
                )
                    return d.ToArray();
            }
        }

        // Portrait is the whole page as one long sheet. Landscape is printed to the file, on sheets of the paper of the Mac.
        static async Task<bool> PvPrint(CoreWebView2 c, string file, bool landscape)
        {
            if (landscape)
                return await PvPrintSheets(c.View, file);
            var d = await c.View.CreatePdfAsync(new WKPdfConfiguration());
            if (d == null)
                return false;
            File.WriteAllBytes(file, d.ToArray());
            return true;
        }

        const int PrintMs = 30000;
        static readonly HashSet<PvPrinted> pvPrinting = new HashSet<PvPrinted>(); // AppKit does not hold them

        sealed class PvPrinted : NSObject
        {
            public readonly TaskCompletionSource<bool> Done = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            public string Late; // the file, when the call gave up

            [Export("printOperationDidRun:success:contextInfo:")]
            public void Ran(NSPrintOperation op, bool success, IntPtr context)
            {
                Done.TrySetResult(success);
                pvPrinting.Remove(this);
                if (Late != null)
                    PvDrop(Late); // nobody waits for this file any more
            }
        }

        // No panel and no window of its own: the pages go straight into the file.
        static async Task<bool> PvPrintSheets(WKWebView w, string file)
        {
            var window = w.Window;
            if (window == null)
                return false;
            using (var info = new NSPrintInfo())
            using (var to = NSUrl.CreateFileUrl(file, false, null))
            {
                info.Orientation = NSPrintingOrientation.Landscape;
                info.HorizontalPagination = NSPrintingPaginationMode.Fit;
                info.VerticalPagination = NSPrintingPaginationMode.Auto;
                info.JobDisposition = "NSPrintSaveJob";
                info.Dictionary.SetValueForKey(to, new NSString("NSJobSavingURL"));
                bool backgrounds = OperatingSystem.IsMacOSVersionAtLeast(13, 3);
                if (backgrounds)
                    w.Configuration.Preferences.ShouldPrintBackgrounds = true; // as on Windows
                var op = w.GetPrintOperation(info);
                op.ShowsPrintPanel = false;
                op.ShowsProgressPanel = false;
                op.View.Frame = w.Bounds; // without a size the pages are empty
                var ran = new PvPrinted();
                pvPrinting.Add(ran);
                int wait = PrintMs;
#if TESTDRIVE
                if (PvTestFile("slow-print"))
                    wait = 0;
#endif
                op.RunOperationModal(window, ran, new ObjCRuntime.Selector("printOperationDidRun:success:contextInfo:"), IntPtr.Zero);
                if (await Task.WhenAny(ran.Done.Task, Task.Delay(wait)) != ran.Done.Task)
                {
                    ran.Late = file;
                    return false;
                }
                return ran.Done.Task.Result && File.Exists(file);
            }
        }

        // ---- Video: WebKit sends no pictures by itself, so one is taken after the other ----

        const int CastMs = 100;
        bool pvCasting;

        async void PvCast(CoreWebView2 c)
        {
            if (pvCasting)
                return;
            pvCasting = true;
            while (pvCasting && pcore == c)
            {
                try
                {
                    int hold0 = f.pvHoldGen;
                    if (PvAgentAllowed && PvAgentMayRead() && !pvSizing && !f.PvHeld(Session))
                    {
                        var shot = await PvShotPng(0, false, new ShotHow { Type = "jpeg" });
                        if (f.pvHoldGen == hold0) // else the user had the page meanwhile
                            PvTell("Page.screencastFrame", new { sessionId = 0, data = Convert.ToBase64String(shot) });
                    }
                }
                catch (Exception) { } // one picture less
                await Task.Delay(CastMs);
            }
            pvCasting = false;
        }

        // Red, green and blue of every pixel, in another size. Not with AppKit, because this does not run on the thread of the window.
        static byte[] PvPixels(byte[] jpeg, int w, int h)
        {
            var dots = new byte[w * h * 4];
            using (var from = new CGDataProvider(jpeg))
            using (var img = CGImage.FromJPEG(from, null, false, CGColorRenderingIntent.Default))
            using (var rgb = CGColorSpace.CreateDeviceRGB())
            using (var to = new CGBitmapContext(dots, w, h, 8, w * 4, rgb, CGImageAlphaInfo.NoneSkipLast))
            {
                to.InterpolationQuality = CGInterpolationQuality.High;
                to.DrawImage(new CGRect(0, 0, w, h), img);
                to.Flush();
            }
            var all = new byte[w * h * 3];
            for (int i = 0; i < w * h; i++)
                (all[i * 3], all[i * 3 + 1], all[i * 3 + 2]) = (dots[i * 4], dots[i * 4 + 1], dots[i * 4 + 2]);
            return all;
        }

        static Size PvSizeOf(byte[] picture)
        {
            using (var rep = new NSBitmapImageRep(NSData.FromArray(picture)))
                return new Size((int)rep.PixelsWide, (int)rep.PixelsHigh);
        }

        byte[] PvFit(byte[] jpeg)
        {
            var size = PvSizeOf(jpeg);
            if (size == pvVideoSize)
                return jpeg;
            double k = Math.Min(pvVideoSize.Width / (double)size.Width, pvVideoSize.Height / (double)size.Height),
                w = size.Width * k,
                h = size.Height * k;
            using (var img = new NSImage(NSData.FromArray(jpeg)))
                return PvFrame(r => img.Draw(new CGRect((r.Width - w) / 2, (r.Height - h) / 2, w, h)));
        }

        byte[] PvCard(string title)
        {
            return PvFrame(r =>
            {
                using (
                    var text = new NSAttributedString(
                        title,
                        NSFont.BoldSystemFontOfSize((nfloat)Math.Max(14, r.Width / 28)),
                        NSColor.White,
                        paragraphStyle: new NSMutableParagraphStyle { Alignment = NSTextAlignment.Center }
                    )
                )
                {
                    double h = Math.Min(r.Height, text.Size.Height * Math.Ceiling(text.Size.Width / (r.Width * 0.9)));
                    text.DrawString(new CGRect(r.Width * 0.05, (r.Height - h) / 2, r.Width * 0.9, h));
                }
            });
        }

        // Every picture of a video has the same size.
        byte[] PvFrame(Action<CGRect> draw)
        {
            return PvDrawn(
                pvVideoSize.Width,
                pvVideoSize.Height,
                "jpeg",
                r =>
                {
                    NSColor.FromRgb((nfloat)24 / 255, (nfloat)24 / 255, (nfloat)27 / 255).Set();
                    NSBezierPath.FillRect(r);
                    draw(r);
                }
            );
        }
    }
}
