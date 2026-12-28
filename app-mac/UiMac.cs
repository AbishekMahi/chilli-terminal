using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Web.WebView2.Core;
using ObjCRuntime;
using UserNotifications;
using WebKit;

// The Mac side of the window: a normal macOS window (real traffic lights, full screen, menu bar) with the page in WKWebView.
// Everything the page asks for is handled by the shared code in ../app.
partial class MainForm
{
    const int FirstWidth = 1280,
        FirstHeight = 800,
        MinWidth = 400,
        MinHeight = 300,
        ShotDelayMs = 900,
        EditorWaitMs = 10000,
        MaxTitle = 60,
        MaxNote = 200,
        MaxDropped = 200;
    const double JustUsedSeconds = 3;
    const float JpegQuality = 0.78f;
    const string NotOpened = "Not opened: this is not an address your browser can be given";

    static readonly bool TestHidden = TestWindowRule.Hidden(
        Profile.Name,
        Profile.RoamingDir,
        Environment.GetEnvironmentVariable("CHILLI_TEST_VISIBLE"),
        Environment.GetEnvironmentVariable("CHILLI_TEST_HIDDEN")
    );
    internal static string ResourceDir
    {
        get { return NSBundle.MainBundle.ResourcePath; }
    }
    WKWebView web;
    NSEvent lastDown;
    NSObject downMonitor;
    string[] dropped = new string[0];
    const string MediaScheme = "chilli-media";

    // ---------------- window ----------------
    void MakeWindow()
    {
        GuardedContext.Install();
        var style =
            NSWindowStyle.Titled
            | NSWindowStyle.Closable
            | NSWindowStyle.Miniaturizable
            | NSWindowStyle.Resizable
            | NSWindowStyle.FullSizeContentView;
        win = new ChilliWindow(new CGRect(0, 0, FirstWidth, FirstHeight), style, NSBackingStore.Buffered, false)
        {
            TitlebarAppearsTransparent = true,
            TitleVisibility = NSWindowTitleVisibility.Hidden,
            ReleasedWhenClosed = false,
            MinSize = new CGSize(MinWidth, MinHeight),
            TabbingMode = NSWindowTabbingMode.Disallowed,
            CollectionBehavior = NSWindowCollectionBehavior.FullScreenPrimary,
            AnimationBehavior = NSWindowAnimationBehavior.DocumentWindow,
        };
        // an empty compact toolbar makes the title bar 38 points high, as high as the page's own bar: macOS then centres the lights itself
        FullScreenBar(false);
        win.ToolbarStyle = NSWindowToolbarStyle.UnifiedCompact;
        win.TitlebarSeparatorStyle = NSTitlebarSeparatorStyle.None;
        win.Delegate = this;
        win.Center();
        Text = "Chilli";
        BackColor = System.Drawing.Color.FromArgb(10, 10, 10);
        SetTitleBarDark(true, false);
        AddEditKeys();
        downMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(
            NSEventMask.LeftMouseDown,
            e =>
            {
                if (e.Window == win)
                    lastDown = e;
                return e;
            }
        );
    }

    // With a look that follows the system the window must not force light or dark: the page would see that instead of the
    // system's setting.
    void SetTitleBarDark(bool dark, bool system)
    {
        win.Appearance = system ? null : NSAppearance.GetAppearance(dark ? NSAppearance.NameDarkAqua : NSAppearance.NameAqua);
    }

    void DragWindow()
    {
        var e = lastDown;
        if (e != null && !TestHidden && NSEvent.CurrentPressedMouseButtons == 1)
            win.PerformWindowDrag(e);
    }

    void ToggleMax()
    { // what a double click on a title bar does is a setting of the Mac
        string a = NSUserDefaults.StandardUserDefaults.StringForKey("AppleActionOnDoubleClick") ?? "Maximize";
        if (a == "None")
            return;
        if (a == "Minimize")
            win.Miniaturize(null);
        else
            win.Zoom(null);
    }

    // in full screen macOS would draw that toolbar as a grey strip over the page's own bar, all the time. Without it the strip with
    // the lights only comes when the mouse is at the top of the screen, together with the menu bar
    protected override void FullScreenBar(bool on)
    {
        // on the way in: the size to come back to when the window is closed in full screen
        if (on && (win.StyleMask & NSWindowStyle.FullScreenWindow) == 0)
            beforeFullScreen = win.Frame;
        win.Toolbar = on ? null : new NSToolbar("chilli") { ShowsBaselineSeparator = false };
    }

    protected override void FullScreen(bool on)
    {
        if (web != null)
            Post("{\"t\":\"win\",\"full\":" + (on ? "true" : "false") + "}");
    }

    CGRect beforeFullScreen;

    void SaveWindow()
    {
        bool full = (win.StyleMask & NSWindowStyle.FullScreenWindow) != 0;
        if (TestHidden || full && beforeFullScreen.IsEmpty)
            return;
        var f = full ? beforeFullScreen : win.Frame;
        WindowPlace.Save((int)f.X, (int)f.Y, (int)f.Width, (int)f.Height, false);
    }

    void RestoreWindow()
    {
        if (WindowPlace.Load(out _) is not { } place)
            return;
        var f = new CGRect(place.X, place.Y, Math.Max(MinWidth, place.Width), Math.Max(MinHeight, place.Height));
        foreach (var screen in NSScreen.Screens)
            if (screen.VisibleFrame.IntersectsWith(f))
            {
                win.SetFrame(win.ConstrainFrameRect(f, screen), false);
                return;
            }
    }

    // a hidden test window: never seen, never in front, no Dock icon (MacProgram)
    void PlaceTestWindow()
    {
        if (!TestHidden)
            return;
        int w = FirstWidth,
            h = FirstHeight;
        var m = Regex.Match(Environment.GetEnvironmentVariable("CHILLI_TEST_SIZE") ?? "", @"^(\d{3,4})x(\d{3,4})$");
        if (m.Success)
        {
            w = int.Parse(m.Groups[1].Value);
            h = int.Parse(m.Groups[2].Value);
        }
        // macOS draws no frames for a window that is on no screen, so it is on the screen but cannot be seen or clicked: fully
        // transparent, behind every normal window, and the mouse goes through it
        var at = NSScreen.MainScreen?.Frame ?? new CGRect(0, 0, w, h);
        win.AlphaValue = 0;
        win.IgnoresMouseEvents = true;
        win.HasShadow = false;
        win.Level = NSWindowLevel.Normal - 1;
        win.CollectionBehavior = NSWindowCollectionBehavior.Transient | NSWindowCollectionBehavior.IgnoresCycle;
        win.SetFrame(new CGRect(at.X, at.Y, w, h), false);
    }

    internal void Open()
    {
        if (TestHidden)
            win.OrderFrontRegardless();
        else
        {
            NSApplication.SharedApplication.Activate();
            win.MakeKeyAndOrderFront(null);
        }
        RaiseLoad();
    }

    public override void WindowWillClose(NSNotification n)
    {
        base.WindowWillClose(n);
        if (downMonitor != null)
            NSEvent.RemoveMonitor(downMonitor);
        downMonitor = null;
        NSApplication.SharedApplication.Terminate(null);
    }

    void Idle(bool idle)
    {
        if (idle)
            GC.Collect(1, GCCollectionMode.Optimized, false);
        PreviewIdle(idle);
    }

    void Reveal()
    {
        if (TestHidden)
            return;
        if (win.IsMiniaturized)
            win.Deminiaturize(null);
        Activate();
    }

    void Flash()
    {
        if (!TestHidden && !NSApplication.SharedApplication.Active)
            NSApplication.SharedApplication.RequestUserAttention(NSRequestUserAttentionType.InformationalRequest);
    }

    // ---------------- notifications ----------------
    NoteDelegate notes;

    sealed class NoteDelegate : UNUserNotificationCenterDelegate
    {
        readonly MainForm f;

        public NoteDelegate(MainForm x)
        {
            f = x;
        }

        public override void DidReceiveNotificationResponse(UNUserNotificationCenter c, UNNotificationResponse r, Action done)
        {
            string id = r.Notification.Request.Identifier;
            f.BeginInvoke(
                new Action(() =>
                {
                    f.Reveal();
                    if (id.StartsWith("tab-") && int.TryParse(id.AsSpan(4), out int tab))
                        f.PostNow(new { t = "focusTab", id = tab });
                })
            );
            done();
        }

        public override void WillPresentNotification(
            UNUserNotificationCenter c,
            UNNotification n,
            Action<UNNotificationPresentationOptions> done
        )
        {
            done(
                UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List | UNNotificationPresentationOptions.Sound
            );
        }
    }

    bool saidNotesOff;

    // the delegate is there from the start, so a click on a pop-up from before the window was closed opens its session too
    UNUserNotificationCenter Notifications()
    {
        var c = UNUserNotificationCenter.Current;
        if (notes == null)
            c.Delegate = notes = new NoteDelegate(this);
        return c;
    }

    // macOS asks the user once, when the first notification is wanted. One per tab: a newer one replaces it.
    void Toast(string title, string text, int id)
    {
        if (TestHidden)
            return;
        try
        {
            var c = Notifications();
            var n = new UNMutableNotificationContent
            {
                Title = TextClean.Clip(TextClean.Clean(title, 240), MaxTitle),
                Body = TextClean.Clip(string.IsNullOrWhiteSpace(text) ? "Open Chilli to see it" : TextClean.Clean(text, 800), MaxNote),
                Sound = UNNotificationSound.Default, // the pop-up of Windows has one too
            };
            c.RequestAuthorization(
                UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound,
                (ok, e) =>
                {
                    if (ok)
                        c.AddNotificationRequest(UNNotificationRequest.FromIdentifier("tab-" + id, n, null), null);
                    else if (!saidNotesOff)
                    {
                        saidNotesOff = true;
                        PostLater(new { t = "toast", text = "Notifications are off for Chilli: System Settings > Notifications" });
                    }
                }
            );
        }
        catch (Exception e)
        {
            MacLog.Write("notification", e);
        }
    }

    // ---------------- page ----------------
    const string Bridge = """
(()=>{'use strict';
const host=window.webkit.messageHandlers.host,list=[];
Object.defineProperty(window,'CHILLI_OS',{value:'mac'});
const wv={postMessage:s=>host.postMessage(String(s)),postMessageWithAdditionalObjects:(s,o)=>host.postMessage('\u0001'+(o?o.length:0)+'\u0001'+s),
addEventListener:(t,f)=>{if(t==='message')list.push(f)},removeEventListener:(t,f)=>{const i=list.indexOf(f);if(i>=0)list.splice(i,1)}};
Object.defineProperty(window,'chrome',{value:Object.freeze({webview:Object.freeze(wv)})});
Object.defineProperty(window,'__chilliIn',{value:d=>{for(const f of list.slice())try{f({data:d})}catch(e){console.error(e)}}});
})()
""";

    Task InitAsync()
    {
        var setup = new WKWebViewConfiguration();
        setup.WebsiteDataStore = TestHidden ? WKWebsiteDataStore.NonPersistentDataStore : WKWebsiteDataStore.DefaultDataStore;
        var files = new PageFiles(webDir);
        setup.SetUrlSchemeHandler(files, "chilli");
        setup.SetUrlSchemeHandler(new MediaFiles(this), MediaScheme);
        setup.UserContentController.AddScriptMessageHandler(new PageMessages(this), "host");
        setup.UserContentController.AddUserScript(new WKUserScript(new NSString(Bridge), WKUserScriptInjectionTime.AtDocumentStart, true));
        setup.MediaTypesRequiringUserActionForPlayback = WKAudiovisualMediaTypes.None;
        setup.SuppressesIncrementalRendering = false;
        if (OperatingSystem.IsMacOSVersionAtLeast(14))
            setup.AllowsInlinePredictions = false; // no guessing of words in a terminal
        try
        {
            setup.Preferences.SetValueForKey(
                NSNumber.FromBoolean(CfgBool("engine.devtools", false)),
                new NSString("developerExtrasEnabled")
            );
        }
        catch { }
        web = new PageView(this, win.ContentView.Bounds, setup)
        {
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable,
            AllowsMagnification = false,
            AllowsBackForwardNavigationGestures = false,
            AllowsLinkPreview = false,
        };
        try
        {
            web.UnderPageBackgroundColor = win.BackgroundColor;
            web.SetValueForKey(NSNumber.FromBoolean(false), new NSString("drawsBackground"));
        }
        catch { }
        if (TestHidden)
            MacNative.KeepDrawing(web.Handle);
        var nav = new PageNav(this);
        if (CfgBool("engine.devtools", false) && OperatingSystem.IsMacOSVersionAtLeast(13, 3))
            web.Inspectable = true; // Safari > Develop lists the page; the page has no menu of its own for it
        if (!TestHidden)
            Notifications();
        web.NavigationDelegate = nav;
        web.UIDelegate = nav;
        win.ContentView.AddSubview(web);
        win.MakeFirstResponder(web);
        core = new CoreWebView2
        {
            Send = Emit,
            Picture = Picture,
            Script = async js => (await web.EvaluateJavaScriptAsync("JSON.stringify((" + js + "))"))?.ToString(),
        };
        web.LoadRequest(new NSUrlRequest(new NSUrl("chilli://app.term/index.html")));
#if TESTDRIVE
        DriveStart();
#endif
        return Task.CompletedTask;
    }

    static readonly JsonSerializerOptions Js = new JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    const int BigMessage = 4096;

    void Emit(string s)
    {
        if (!NSThread.IsMain)
        {
            OnUi(() => Emit(s));
            return;
        }
        if (s.Length < BigMessage)
        {
            using var code = new NSString("__chilliIn(" + JsonSerializer.Serialize(s, Js) + ")");
            web.EvaluateJavaScript(code, null);
            return;
        }
        // As data, not as code: the browser engine keeps the code it ran, with all the text in it. Both ways keep the order
        using var text = new NSString(s);
        using var name = new NSString("s");
        using var args = new NSDictionary<NSString, NSObject>(name, text);
        web.CallAsyncJavaScript("__chilliIn(s)", args, null, WKContentWorld.Page, null);
    }

    async void PageLoaded()
    {
        if (ready)
            return;
        ready = true;
        WatchErrors();
        PostConfig();
        WatchConfig();
        PvCleanShots(true); // left over if the last window crashed
        _ = PvEmptyTrash();
        PvAgentStart();
        if ((win.StyleMask & NSWindowStyle.FullScreenWindow) != 0)
            FullScreen(true);
        await ConnectSessions();
    }

    sealed class PageMessages : NSObject, IWKScriptMessageHandler
    {
        readonly MainForm f;

        public PageMessages(MainForm x)
        {
            f = x;
        }

        [Export("userContentController:didReceiveScriptMessage:")]
        public void DidReceiveScriptMessage(WKUserContentController c, WKScriptMessage m)
        {
            // only Chilli's own page, only its main frame: a PDF, a picture or a page in a frame can never talk to the program
            var o = m.FrameInfo?.SecurityOrigin;
            if (m.FrameInfo == null || !m.FrameInfo.MainFrame || o == null || o.Protocol != "chilli" || o.Host != "app.term")
                return;
            string s = (m.Body as NSString)?.ToString();
            if (string.IsNullOrEmpty(s))
                return;
            var e = new CoreWebView2WebMessageReceivedEventArgs { Source = "https://app.term/index.html", Text = s };
            if (s[0] == '\u0001')
            { // a drop: the page says how many files it saw, the paths are the ones macOS gave to the window
                int k = s.IndexOf('\u0001', 1);
                if (k < 0)
                    return;
                e.Text = s.Substring(k + 1);
                e.AdditionalObjects = f.dropped.Select(p => (object)new CoreWebView2File { Path = p }).ToList();
                f.dropped = new string[0];
            }
            f.OnWebMessage(f, e);
        }
    }

    // the page itself: only files inside the web folder of the app
    sealed class PageFiles : NSObject, IWKUrlSchemeHandler
    {
        readonly string root;

        public PageFiles(string dir)
        {
            root = Path.GetFullPath(dir).TrimEnd('/') + "/";
        }

        static string Mime(string e)
        {
            switch (e)
            {
                case ".js":
                    return "text/javascript; charset=utf-8";
                case ".css":
                    return "text/css; charset=utf-8";
                case ".html":
                    return "text/html; charset=utf-8";
                case ".svg":
                    return "image/svg+xml";
                case ".png":
                    return "image/png";
                case ".jpg":
                    return "image/jpeg";
                case ".webp":
                    return "image/webp";
                case ".woff2":
                    return "font/woff2";
                case ".ttf":
                    return "font/ttf";
                case ".json":
                    return "application/json";
                case ".wasm":
                    return "application/wasm";
                case ".txt":
                case ".md":
                    return "text/plain; charset=utf-8";
                case ".ico":
                    return "image/x-icon";
            }
            return "application/octet-stream";
        }

        [Export("webView:startURLSchemeTask:")]
        public void StartUrlSchemeTask(WKWebView w, IWKUrlSchemeTask t)
        {
            var u = t.Request.Url;
            string p = null;
            try
            {
                p = Path.GetFullPath(root + Uri.UnescapeDataString((u.Path ?? "").TrimStart('/')));
                if (u.Host != "app.term" || !p.StartsWith(root, StringComparison.Ordinal) || !File.Exists(p))
                    p = null;
            }
            catch
            {
                p = null;
            }
            if (p == null)
            {
                Answer(t, u, 404, new Dictionary<string, string> { ["Content-Type"] = "text/plain" }, new NSData());
                return;
            }
            using (var d = NSData.FromFile(p))
                Answer(
                    t,
                    u,
                    200,
                    new Dictionary<string, string>
                    {
                        ["Content-Type"] = Mime(Path.GetExtension(p).ToLowerInvariant()),
                        ["Content-Length"] = ((long)d.Length).ToString(),
                        ["Cache-Control"] = "no-cache",
                        ["X-Content-Type-Options"] = "nosniff",
                    },
                    d
                );
        }

        [Export("webView:stopURLSchemeTask:")]
        public void StopUrlSchemeTask(WKWebView w, IWKUrlSchemeTask t) { }
    }

    static void Answer(IWKUrlSchemeTask t, NSUrl u, int code, Dictionary<string, string> head, NSData body)
    {
        var h = new NSMutableDictionary<NSString, NSString>();
        foreach (var kv in head)
            h[new NSString(kv.Key)] = new NSString(kv.Value);
        t.DidReceiveResponse(new NSHttpUrlResponse(u, code, "HTTP/1.1", h));
        if (body != null && body.Length > 0)
            t.DidReceiveData(body);
        t.DidFinish();
    }

    // the one file the viewer shows (PDF, audio, video), in parts, so a long video is never in memory as a whole
    sealed class MediaFiles : NSObject, IWKUrlSchemeHandler
    {
        readonly MainForm f;
        readonly HashSet<NativeHandle> live = new HashSet<NativeHandle>();

        public MediaFiles(MainForm x)
        {
            f = x;
        }

        [Export("webView:startURLSchemeTask:")]
        public void StartUrlSchemeTask(WKWebView w, IWKUrlSchemeTask t)
        {
            var u = t.Request.Url;
            string p = f.mediaPath;
            if (!f.IsMediaUrl(u.AbsoluteString) || t.Request.HttpMethod != "GET" || p == null)
            {
                Answer(t, u, 403, new Dictionary<string, string> { ["Content-Type"] = "text/plain" }, null);
                return;
            }
            try
            {
                var fs = new FileStream(
                    p,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    65536,
                    FileOptions.SequentialScan
                );
                long len = fs.Length;
                string range = t.Request.Headers?["Range"]?.ToString();
                var r = ByteRange.Parse(range, len);
                var h = new NSMutableDictionary<NSString, NSString>();
                void H(string k, string v)
                {
                    h[new NSString(k)] = new NSString(v);
                }
                H("Content-Type", FileKind.Mime(Path.GetExtension(p)));
                H("Accept-Ranges", "bytes");
                H("Cache-Control", "no-store");
                H("X-Content-Type-Options", "nosniff");
                if (r.Unsatisfiable)
                {
                    fs.Dispose();
                    H("Content-Range", "bytes */" + len);
                    t.DidReceiveResponse(new NSHttpUrlResponse(u, 416, "HTTP/1.1", h));
                    t.DidFinish();
                    return;
                }
                fs.Seek(r.Start, SeekOrigin.Begin);
                H("Content-Length", r.Length.ToString());
                if (r.Partial)
                    H("Content-Range", "bytes " + r.Start + "-" + (r.Start + r.Length - 1) + "/" + len);
                t.DidReceiveResponse(new NSHttpUrlResponse(u, r.Partial ? 206 : 200, "HTTP/1.1", h));
                var key = t.Handle;
                live.Add(key);
                long left = r.Length;
                var buf = new byte[256 * 1024];
                void Next()
                { // one part per turn of the main loop: the window stays quick, and a stopped request ends here
                    if (!live.Contains(key))
                    {
                        fs.Dispose();
                        return;
                    }
                    try
                    {
                        int n = left > 0 ? fs.Read(buf, 0, (int)Math.Min(buf.Length, left)) : 0;
                        if (n > 0)
                        {
                            left -= n;
                            using (var d = NSData.FromArray(n == buf.Length ? buf : buf.AsSpan(0, n).ToArray()))
                                t.DidReceiveData(d);
                            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(Next);
                            return;
                        }
                        t.DidFinish();
                    }
                    catch (Exception e)
                    {
                        MacLog.Write("media", e);
                    }
                    live.Remove(key);
                    fs.Dispose();
                }
                Next();
            }
            catch
            {
                Answer(t, u, 404, new Dictionary<string, string> { ["Content-Type"] = "text/plain" }, null);
            }
        }

        [Export("webView:stopURLSchemeTask:")]
        public void StopUrlSchemeTask(WKWebView w, IWKUrlSchemeTask t)
        {
            live.Remove(t.Handle);
        }
    }

    sealed class PageNav : NSObject, IWKNavigationDelegate, IWKUIDelegate
    {
        readonly MainForm f;

        public PageNav(MainForm x)
        {
            f = x;
        }

        [Export("webView:decidePolicyForNavigationAction:decisionHandler:")]
        public void DecidePolicy(WKWebView w, WKNavigationAction a, Action<WKNavigationActionPolicy> decide)
        {
            string u = a.Request.Url?.AbsoluteString ?? "";
            bool main = a.TargetFrame == null || a.TargetFrame.MainFrame;
            bool ok = main
                ? a.TargetFrame != null && u.StartsWith("chilli://app.term/", StringComparison.Ordinal)
                : u == "about:blank" || f.IsMediaUrl(u);
            if (ok && main)
                f.uiAsk.MarkAllUnknown(); // a reload drops what the page reported about its sessions
            decide(ok ? WKNavigationActionPolicy.Allow : WKNavigationActionPolicy.Cancel);
            if (!ok && a.NavigationType == WKNavigationType.LinkActivated && !OpenExternal(u) && a.TargetFrame == null)
                f.PostToast(NotOpened);
        }

        [Export("webView:decidePolicyForNavigationResponse:decisionHandler:")]
        public void DecideResponse(WKWebView w, WKNavigationResponse r, Action<WKNavigationResponsePolicy> decide)
        {
            decide(r.CanShowMimeType ? WKNavigationResponsePolicy.Allow : WKNavigationResponsePolicy.Cancel);
        }

        [Export("webView:didFinishNavigation:")]
        public void DidFinish(WKWebView w, WKNavigation n)
        {
            f.PageLoaded();
        }

        [Export("webViewWebContentProcessDidTerminate:")]
        public void Terminated(WKWebView w)
        { // the page ended (memory, crash): load it again; the sessions are in the session host and come back by themselves
            CrashLog.Note("page engine: ended");
            if (f.PageGone())
                w.Reload();
            else if (!TestHidden)
                new NSAlert { MessageText = "Chilli", InformativeText = PageStuck }.BeginSheet(f.win);
        }

        [Export("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:")]
        public WKWebView NewWindow(WKWebView w, WKWebViewConfiguration c, WKNavigationAction a, WKWindowFeatures x)
        {
            if (!OpenExternal(a.Request.Url?.AbsoluteString))
                f.PostToast(NotOpened);
            return null;
        }

        [Export("webView:requestMediaCapturePermissionForOrigin:initiatedByFrame:type:decisionHandler:")]
        public void Capture(WKWebView w, WKSecurityOrigin o, WKFrameInfo fr, WKMediaCaptureType t, Action<WKPermissionDecision> d)
        {
            d(WKPermissionDecision.Deny);
        }
    }

    // ---------------- keys and drops ----------------
    sealed class PageView : WKWebView
    {
        readonly MainForm f;

        public PageView(MainForm x, CGRect r, WKWebViewConfiguration c)
            : base(r, c)
        {
            f = x;
        }

        // the real paths of dropped files, kept until the page says where they were dropped
        public override bool PerformDragOperation(INSDraggingInfo s)
        {
            var l = s.DraggingPasteboard.ReadObjectsForClasses(
                new[] { new Class(typeof(NSUrl)) },
                NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), new NSString("NSPasteboardURLReadingFileURLsOnlyKey"))
            );
            f.dropped =
                l == null
                    ? new string[0]
                    : l.OfType<NSUrl>().Select(u => u.FilePathUrl?.Path).Where(SafePath.IsLocalDrivePath).Take(MaxDropped).ToArray();
            return base.PerformDragOperation(s);
        }

        public override bool AcceptsFirstMouse(NSEvent e)
        {
            return true;
        }

        public override void WillOpenMenu(NSMenu menu, NSEvent e)
        {
            menu.RemoveAllItems();
        } // the page draws its own menus
    }

    sealed class ChilliWindow : NSWindow
    {
        public ChilliWindow(CGRect r, NSWindowStyle s, NSBackingStore b, bool d)
            : base(r, s, b, d) { }

        public override CGRect ConstrainFrameRect(CGRect r, NSScreen s)
        {
            return TestHidden ? r : base.ConstrainFrameRect(r, s);
        }

        public override bool CanBecomeKeyWindow
        {
            get { return !TestHidden; }
        }
        public override bool CanBecomeMainWindow
        {
            get { return !TestHidden; }
        }

        // Esc belongs to the terminal and to the page's panels: unused, it would end full screen
        [Export("cancelOperation:")]
        public void CancelOperation(NSObject sender) { }
    }

    // ---------------- other programs ----------------
    // macOS starts apps (which are folders), scripts and any file with the "may be started" mark when it is asked to open them:
    // such a file is only ever shown in Finder. Links are followed first.
    internal static bool Starts(string p)
    {
        try
        {
            string real = new FileInfo(p).ResolveLinkTarget(true)?.FullName ?? p;
            if (FileKind.IsRisky(Path.GetExtension(p)) || FileKind.IsRisky(Path.GetExtension(real)))
                return true;
            return Directory.Exists(real)
                ? NSWorkspace.SharedWorkspace.IsFilePackage(real) || Directory.Exists(Path.Combine(real, "Contents", "MacOS"))
                : !File.Exists(real) || ProgPath.Runs(real);
        }
        catch
        {
            return true;
        }
    }

    static void OpenFile(string p)
    {
        if (TestHidden)
            return;
        if (Starts(p))
            Point(p);
        else
            NSWorkspace.SharedWorkspace.OpenUrl(NSUrl.CreateFileUrl(p, Directory.Exists(p), null));
    }

    static void Point(string p)
    {
        NSWorkspace.SharedWorkspace.ActivateFileViewer(new[] { NSUrl.CreateFileUrl(p, Directory.Exists(p), null) });
    }

    static void ShowFile(string p)
    {
        if (TestHidden)
            return;
        if (Directory.Exists(p))
            OpenFile(p);
        else
            Point(p);
    }

    static void OpenWeb(string url)
    {
        if (!TestHidden)
            NSWorkspace.SharedWorkspace.OpenUrl(new NSUrl(url));
    }

    // the "editor" setting: empty = the Mac's own text editor; an app ("Visual Studio Code", /Applications/X.app) or a program (code, /opt/homebrew/bin/subl)
    void OpenInEditor(string file)
    {
        if (TestHidden)
            return;
        string ed = CfgStr("editor", "").Trim();
        if (ed == NotepadExe)
            ed = "";
        if (ed.StartsWith("~/"))
            ed = Path.Combine(MacShell.Home, ed.Substring(2));
        var a = new List<string>();
        string prog =
            Path.IsPathFullyQualified(ed) && !ed.EndsWith(".app") && ProgPath.Runs(ed) ? ed
            : AgentStart.IsBareName(ed) ? ProgPath.Find(ed)
            : null;
        if (prog != null)
            a.Add(file);
        else
        {
            prog = "/usr/bin/open";
            if (ed.Length == 0)
                a.Add("-t");
            else
            {
                a.Add("-a");
                a.Add(ed);
            }
            a.Add("--");
            a.Add(file);
        }
        var i = new ProcessStartInfo(prog)
        {
            UseShellExecute = false,
            WorkingDirectory = MacShell.Home,
            RedirectStandardError = true,
        };
        foreach (var x in a)
            i.ArgumentList.Add(x);
        var p = Process.Start(i);
        p.EnableRaisingEvents = true;
        if (prog == "/usr/bin/open")
            Task.Run(() =>
            {
                p.StandardError.ReadToEnd();
                if (p.WaitForExit(EditorWaitMs) && p.ExitCode != 0)
                    PostLater(
                        new
                        {
                            t = "toast",
                            text = "The editor \"" + TextClean.Clean(ed, 80) + "\" was not found on this Mac (setting \"editor\")",
                        }
                    );
            });
    }

    DialogResult AskDialog(CommonDialog d)
    {
        return TestHidden ? DialogResult.Cancel : d.ShowDialog(this);
    }

    DialogResult AskReplace(string text)
    {
        if (TestHidden)
            return DialogResult.No;
        using (
            var a = new NSAlert
            {
                MessageText = "Chilli",
                InformativeText = text,
                AlertStyle = NSAlertStyle.Warning,
            }
        )
        {
            a.AddButton("No");
            a.AddButton("Yes");
            a.AddButton("Cancel");
            var r = (long)a.RunModal();
            return r == 1000 ? DialogResult.No
                : r == 1001 ? DialogResult.Yes
                : DialogResult.Cancel;
        }
    }

    // in front, and mouse or keyboard were used in the last seconds
    bool OwnerIsHere()
    {
        if (TestHidden)
            return true;
        double idle = CGEventSource.GetSecondsSinceLastEventType(CGEventSourceStateID.HidSystem, (CGEventType)uint.MaxValue);
        return !remoteDebug
            && NSApplication.SharedApplication.Active
            && NSApplication.SharedApplication.KeyWindow == win
            && idle < JustUsedSeconds;
    }

    // ---------------- clipboard ----------------
    static string Q(string p)
    {
        return Os.ShellPath(p);
    }

    string ClipboardPayload()
    {
        try
        {
            var b = NSPasteboard.GeneralPasteboard;
            var l = b.ReadObjectsForClasses(
                new[] { new Class(typeof(NSUrl)) },
                NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), new NSString("NSPasteboardURLReadingFileURLsOnlyKey"))
            );
            if (l != null && l.Length > 0)
                return string.Join(" ", l.OfType<NSUrl>().Select(u => u.FilePathUrl?.Path).Where(SafePath.IsLocalDrivePath).Select(Q));
            string t = b.GetStringForType(NSPasteboardType.String.GetConstant());
            if (!string.IsNullOrEmpty(t))
                return t;
            using (var img = new NSImage(b))
            {
                if (img.Handle == NativeHandle.Zero || !img.IsValid)
                    return "";
                string file = PasteFiles.Next();
                using (var rep = new NSBitmapImageRep(img.AsTiff()))
                using (var d = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary()))
                    File.WriteAllBytes(file, d.ToArray());
                return Q(file) + " ";
            }
        }
        catch
        {
            return "";
        }
    }

    // ---------------- pictures (ImageIO: reads png, jpeg, gif, webp, heic; never the whole picture in memory) ----------------
    static string Small(ImageIO.CGImageSource src, int max, out int w, out int h)
    {
        w = h = 0;
        if (src == null || src.ImageCount < 1)
            return null;
        var p = src.GetProperties(0);
        w = p?.PixelWidth ?? 0;
        h = p?.PixelHeight ?? 0;
        using (
            var img = src.CreateThumbnail(
                0,
                new ImageIO.CGImageThumbnailOptions
                {
                    MaxPixelSize = Math.Min(max, Math.Max(w, h) > 0 ? Math.Max(w, h) : max),
                    CreateThumbnailFromImageAlways = true,
                    CreateThumbnailWithTransform = true,
                }
            )
        )
        {
            if (img == null)
                return null;
            using (var cs = CGColorSpace.CreateSrgb())
            using (var g = new CGBitmapContext(IntPtr.Zero, img.Width, img.Height, 8, 0, cs, CGImageAlphaInfo.NoneSkipLast))
            { // white behind transparent parts, as jpeg has none
                var r = new CGRect(0, 0, img.Width, img.Height);
                g.SetFillColor(1, 1, 1, 1);
                g.FillRect(r);
                g.DrawImage(r, img);
                // ImageIO, not NSBitmapImageRep: this runs on background threads, where AppKit refuses to work
                using (var flat = g.ToImage())
                using (var d = new NSMutableData())
                using (var to = ImageIO.CGImageDestination.Create(d, "public.jpeg", 1))
                {
                    to.AddImage(flat, new ImageIO.CGImageDestinationOptions { LossyCompressionQuality = JpegQuality });
                    return to.Close() ? "data:image/jpeg;base64," + Convert.ToBase64String(d.ToArray()) : null;
                }
            }
        }
    }

    static string ImgFromBase64(string b64, int max = ChatPicturePx)
    {
        try
        {
            using (var d = NSData.FromArray(Convert.FromBase64String(b64)))
            using (var s = ImageIO.CGImageSource.FromData(d))
                return Small(s, max, out _, out _);
        }
        catch
        {
            return null;
        }
    }

    // w, h = the size of the picture itself; null = not a picture
    static string SmallPicture(string path, int max, out int w, out int h)
    {
        using (var source = ImageIO.CGImageSource.FromUrl(NSUrl.CreateFileUrl(path, false, null)))
            return Small(source, max, out w, out h);
    }

    async Task<byte[]> Picture()
    {
        var img = await web.TakeSnapshotAsync(null);
        using (var rep = new NSBitmapImageRep(img.AsTiff()))
        using (var d = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary()))
            return d.ToArray();
    }

    async void SavePicture(string file)
    {
        try
        {
            await Task.Delay(ShotDelayMs);
            File.WriteAllBytes(file, await Picture());
        }
        catch (Exception e)
        {
            MacLog.Write("picture", e);
        }
    }

    // ---------------- memory ----------------
    List<KeyValuePair<int, string>> WebProcs()
    { // the page's own process (WebKit runs it for this window only); others of WebKit are shared by macOS and not counted
        var res = new List<KeyValuePair<int, string>>();
        try
        {
            int pid = 0;
            Invoke(
                new Action(() =>
                {
                    using (var k = new NSString("_webProcessIdentifier"))
                        pid = (web.ValueForKey(k) as NSNumber)?.Int32Value ?? 0;
                })
            );
            if (pid > 0)
                res.Add(new KeyValuePair<int, string>(pid, "Renderer"));
        }
        catch { }
        return res;
    }

    // ---------------- shells ----------------
    string ResolveShell()
    {
        return MacShell.Find(CfgStr("shell", "auto"));
    }

    // folders of programs that the shell's own start files may not add, behind everything the shell has
    static string AddPath(string shell, string program)
    {
        string t = AgentStart.TestPath,
            file = AgentStart.IsBareName(program) ? ProgPath.Find(program) : null,
            dir = file == null ? null : Path.GetDirectoryName(file);
        if (t != null)
            return MacShell.Fish(shell)
                ? "set -gx PATH (string split : -- " + Os.ShQuote(t) + "); "
                : "export PATH=" + Os.ShQuote(t) + "; ";
        if (dir == null)
            return "";
        string q = Os.ShQuote(dir);
        return MacShell.Fish(shell)
            ? "contains -- " + q + " $PATH; or set -gx PATH $PATH " + q + "; "
            : "case \":$PATH:\" in *:" + q + ":*) ;; *) export PATH=\"$PATH\":" + q + ";; esac; ";
    }

    Dictionary<string, string> SessionVars(int id)
    {
        var d = new Dictionary<string, string>();
        string style = PromptStyle.Chosen(CfgStr("prompt.style", null));
        if (style != PromptStyle.Off)
            d[PromptStyle.Variable] = style;
        if (id > 0)
        {
            d["CHILLI_SESSION_ID"] = SessionEnv.Id(id);
            d["CHILLI_TAB_ID"] = SessionEnv.Id(id);
            d["CHILLI_BIN"] = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "bin"));
            if (uiOn)
            {
                d[AgentHint.Var] = AgentHint.Text;
                string note = NoteFile();
                if (note.Length > 0 && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OPENCODE_CONFIG_CONTENT")))
                    d["OPENCODE_CONFIG_CONTENT"] = AgentHint.OpenCode(note);
            }
        }
        return d;
    }

    string BuildCommand(string kind, string custom, string extraArgs, out string sid, string launchExtras = "", int envId = 0)
    {
        sid = null;
        string shell = ResolveShell();
        if (!string.IsNullOrEmpty(custom))
            return MacShell.Command(
                shell,
                AddPath(shell, AgentStart.FirstWord(custom, out _)) + LocalVariables(envId, MacShell.Fish(shell)) + custom,
                SessionVars(envId)
            );
        if (kind != "claude")
        {
            string setup = (AgentStart.TestPath != null ? AddPath(shell, null) : "") + LocalVariables(envId, MacShell.Fish(shell));
            return MacShell.Command(shell, setup.Length > 0 ? setup : null, SessionVars(envId));
        }
        string claude = CfgStr("claude.command", "claude");
        string first = AgentStart.FirstWord(claude, out _);
        claude += ClaudeOptions(envId);
        if (!string.IsNullOrEmpty(extraArgs))
        { // the allow-list first, then every quoted text again for this shell
            string x = MacShell.FromPs(ClaudeArgs.Rebuild(extraArgs));
            if (x == null)
                PostToast("Claude options refused (not on the allow-list); the session started without them");
            else if (x.Length > 0)
                claude += " " + x;
        }
        if (!string.IsNullOrEmpty(launchExtras))
        {
            string x = MacShell.FromPs(launchExtras);
            if (x != null)
                claude += x;
        }
        claude = WithSessionId(claude, out sid);
        if (claude.IndexOf("--settings", StringComparison.Ordinal) < 0)
        {
            string sf = EnsureClaudeSettings(envId);
            if (sf != null)
                claude += " --settings " + Os.ShQuote(sf);
        }
        if (uiOn)
            claude += AgentHint.Args(claude, Os.ShQuote);
        return MacShell.Command(shell, AddPath(shell, first) + LocalVariables(envId, MacShell.Fish(shell)) + claude, SessionVars(envId));
    }

    string AgentCommand(JsonElement r, int id)
    {
        if (LocalFor(id) != null)
            return LocalAgentCommand(id);
        string text,
            typed = Str(r, "typed");
        var a = AgentStart.ById(Str(r, "agent"));
        if (CodexResumeOf(r, id) is string resume)
            text = resume;
        else if (a != null && a.Id != "claude")
            text = a.Exe;
        else if (typed.Trim().Length > 0)
            text = typed.Trim();
        else
            return null;
        string shell = ResolveShell();
        return MacShell.Command(
            shell,
            AddPath(shell, AgentStart.FirstWord(text, out _)) + LocalVariables(id, MacShell.Fish(shell)) + text,
            SessionVars(id)
        );
    }

    internal static void Menu(string action)
    {
        Current?.OnMenu(action);
    }

    // Without these items Cmd+X and Cmd+Z do nothing in a text field: macOS sends them through the menu bar.
    static void AddEditKeys()
    {
        var edit = NSApplication.SharedApplication.MainMenu?.ItemWithTitle("Edit")?.Submenu;
        if (edit == null)
            return;
        edit.InsertItem(MacMenu.Item("Undo", "undo", "z"), 0);
        edit.InsertItem(MacMenu.Item("Redo", "redo", "Z", NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask), 1);
        edit.InsertItem(NSMenuItem.SeparatorItem, 2);
        edit.InsertItem(MacMenu.Item("Cut", "cut", "x"), 3);
    }

    // Copy and Paste are the terminal's only while it has the keyboard. In a text field, in selected text of the page, in
    // the preview and in a panel of macOS they, and Cut, Undo and Redo, are the usual ones of that place.
    async void OnMenu(string action)
    {
        // the menu bar and the Dock menu work while the window is in the Dock; what they open has to be seen
        if (win.IsMiniaturized)
            Reveal();
        if (action is not ("copy" or "paste" or "cut" or "undo" or "redo"))
        {
            PostAction(action);
            return;
        }
        var at = (NSApplication.SharedApplication.KeyWindow ?? win).FirstResponder;
        if (action is "copy" or "paste" && web != null && at is NSView v && v.IsDescendantOf(web))
        {
            var mine = await web.EvaluateJavaScriptAsync("Os.nativeEdit('" + action + "',document)");
            if (mine?.ToString() != "1")
            {
                PostAction(action);
                return;
            }
        }
        at?.TryToPerformwith(new Selector(action + ":"), null);
    }

    internal static MainForm Current;

    internal bool Quitting()
    {
        return AskClose(CloseReason.UserClosing);
    }

    internal void Take(Req r)
    {
        TakeOrKeep(r);
    }
}
