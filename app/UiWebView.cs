using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// The WebView2 that shows the page on Windows: starting it, what it may open, and answers for the media viewer.
// Mac: app-mac/UiMac.cs.
partial class MainForm
{
    const string PageHost = "app.term",
        PageUrl = "https://" + PageHost + "/";
    const int MediaBuffer = 65536,
        ShotDelayMs = 900;

    async Task InitAsync()
    {
        string flags =
            "--enable-low-end-device-mode --renderer-process-limit=1 --disable-features=msWebOOUI,msPdfOOUI,msSmartScreenProtection"
            + (CfgBool("engine.gpu", false) ? "" : " --disable-gpu");
        string extra = CfgStr("engine.extraFlags", "");
        if (extra.Length > 0)
            flags += " " + extra;
        remoteDebug = (flags + " " + Environment.GetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS")).Contains(
            "remote-debugging",
            StringComparison.OrdinalIgnoreCase
        );
        try
        {
            string data = Path.Combine(Profile.LocalDir, "wv2");
            var env = await CoreWebView2Environment.CreateAsync(null, data, new CoreWebView2EnvironmentOptions(TestFlags(flags)));
            await wv.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            ShowWebViewMissing(ex);
            return;
        }
        core = wv.CoreWebView2;
        if (TestHidden)
            Idle(true); // like a window nobody is using
        SetBrowserRules();
        core.WebMessageReceived += OnWebMessage;
        core.NavigationCompleted += async (s, e) => await PageLoaded();
        core.Navigate(PageUrl + "index.html");
    }

    void SetBrowserRules()
    {
        var settings = core.Settings;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false; // Ctrl+R, Ctrl+F and F5 are for the shell and Claude
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.AreDevToolsEnabled = CfgBool("engine.devtools", false);
        core.SetVirtualHostNameToFolderMapping(PageHost, webDir, CoreWebView2HostResourceAccessKind.DenyCors);
        core.PermissionRequested += (s, e) =>
            e.State =
                e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead
                    ? CoreWebView2PermissionState.Allow
                    : CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (s, e) => e.Cancel = true;
        core.NewWindowRequested += (s, e) =>
        {
            e.Handled = true;
            if (!OpenExternal(e.Uri))
                PostToast("Not opened: this is not an address your browser can be given");
        };
        core.NavigationStarting += (s, e) =>
        {
            if (e.Uri.StartsWith(PageUrl, StringComparison.OrdinalIgnoreCase))
            {
                uiAsk.MarkAllUnknown(); // a page that loads again has not reported yet which sessions ask something
                return;
            }
            e.Cancel = true;
            OpenExternal(e.Uri);
        };
        core.ProcessFailed += (s, e) =>
        {
            uiAsk.MarkAllUnknown();
            CrashLog.Note("page engine: " + e.ProcessFailedKind + ", " + e.Reason + ", exit code " + e.ExitCode);
            var kind = e.ProcessFailedKind;
            if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                OnUi(() =>
                {
                    if (PageGone())
                        core.Reload();
                    else
                        SayPageStuck();
                });
            else if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                OnUi(() => // the whole engine is gone: this window cannot draw a page again
                {
                    dirtyN = 0;
                    quitOk = true;
                    SayPageStuck();
                });
        };
        // the frame of the viewer shows the one file that was opened; a link in a PDF goes to the browser
        core.FrameNavigationStarting += (s, e) =>
        {
            if (IsMediaUrl(e.Uri) || e.Uri == "about:blank")
                return;
            e.Cancel = true;
            OpenExternal(e.Uri);
        };
        core.AddWebResourceRequestedFilter("https://" + MediaHostName + "/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (s, e) => ServeMedia(e);
    }

    async Task PageLoaded()
    {
        if (ready)
            return;
        ready = true;
#if !MAC
        WatchErrors();
#endif
        PostConfig();
        WatchConfig();
        _ = Task.Run(() =>
        {
            PvCleanShots(true); // left over if the last window crashed
            PvEmptyTrash();
        });
        PvAgentStart();
        await ConnectSessions();
    }

    void ServeMedia(CoreWebView2WebResourceRequestedEventArgs e)
    {
        var env = core.Environment;
        const string plain = "Content-Type: text/plain";
        if (!IsMediaUrl(e.Request.Uri) || e.Request.Method != "GET")
        {
            e.Response = env.CreateWebResourceResponse(null, 403, "Forbidden", plain);
            return;
        }
        FileStream file = null;
        try
        {
            string path = mediaPath;
            file = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                MediaBuffer,
                FileOptions.SequentialScan
            );
            long length = file.Length;
            var range = ByteRange.Parse(RangeHeader(e.Request), length);
            string head =
                "Content-Type: "
                + FileKind.Mime(Path.GetExtension(path))
                + "\r\nAccept-Ranges: bytes\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff";
            if (range.Unsatisfiable)
            {
                file.Dispose();
                e.Response = env.CreateWebResourceResponse(
                    null,
                    416,
                    "Range Not Satisfiable",
                    head + "\r\nContent-Range: bytes */" + length
                );
                return;
            }
            file.Seek(range.Start, SeekOrigin.Begin);
            head += "\r\nContent-Length: " + range.Length;
            if (range.Partial)
                head += "\r\nContent-Range: bytes " + range.Start + "-" + (range.Start + range.Length - 1) + "/" + length;
            var body = new SliceStream(file, range.Length); // closes the file
            e.Response = range.Partial
                ? env.CreateWebResourceResponse(body, 206, "Partial Content", head)
                : env.CreateWebResourceResponse(body, 200, "OK", head);
        }
        catch
        {
            file?.Dispose();
            e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", plain);
        }
    }

    static string RangeHeader(CoreWebView2WebResourceRequest request)
    {
        try
        {
            return request.Headers.Contains("Range") ? request.Headers.GetHeader("Range") : null;
        }
        catch
        {
            return null;
        }
    }

    // --shot <png>: a picture of the page, without showing or touching any window
    async void SavePicture(string file)
    {
        try
        {
            await Task.Delay(ShotDelayMs);
            using (var png = File.Create(file))
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png);
        }
        catch { }
    }
}
