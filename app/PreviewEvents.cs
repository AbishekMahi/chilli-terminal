using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// The parts of the agent calls that need the web view of Windows itself: windows that a page opens, requests, permissions,
// sign-in questions, downloads, scripts, PDF and the pictures of a video. The Mac has its own in app-mac/MacPreviewLab.cs.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        // What this system cannot do; Windows has every call.
        static string PvNotHere(string call)
        {
            return null;
        }

        // A page opens a window of its own and stays connected with it, as sign-in windows need.
        bool PvPopup(CoreWebView2NewWindowRequestedEventArgs e)
        {
            var shape = e.WindowFeatures;
            if (!(e.IsUserInitiated || pvActing) || !(pvSecret || pvWeb && (shape.HasSize || shape.HasPosition)))
                return false;
            if (e.Uri != Empty && e.Uri.Length > 0 && !(pvActing || pvLab ? PvAgentCheck(e.Uri) : PvCheck(e.Uri)).Ok)
                return false;
            PvPopupOpen(e, e.GetDeferral(), pvActing);
            return true;
        }

        // A stopped page, or one that asked for a password, is mostly followed by the next one at once.
        async void PvTellSoon(ulong nav, bool ok)
        {
            await Task.Delay(NextNavMs);
            if (pvNavId == nav && !pvLoadWatch.IsRunning)
                PvTellWaiters(ok);
        }

        const int NextNavMs = 700;

        async void PvPopupOpen(CoreWebView2NewWindowRequestedEventArgs e, CoreWebView2Deferral wait, bool byAgent)
        {
            try
            {
                var a = await f.PvAskPage(
                    Session,
                    ask => new
                    {
                        ev = "agentTab",
                        id = ask,
                        what = "new",
                        secret = pvSecret,
                        lab = pvLab,
                        child = true,
                        from = Tab,
                    }
                );
                if (a == null || Js(a.Value, "why").Length > 0 || pcore == null)
                    return;
                int n = Ji(a.Value, "front");
                var p = f.PvPaneOrNew(Session, n);
                if (p == this || p.Awake)
                    return;
                p.PvBecomeChildOf(this);
                if (!await p.PvCreate() || p.pcore == null || pcore == null)
                    return;
                p.pvNavigated = true;
                e.NewWindow = p.pcore;
                f.pvFront[Session] = n;
                if (byAgent)
                    pvPopup = n;
                p.PvState();
            }
            catch (Exception) { } // the page gets no window
            finally
            {
                wait.Complete();
            }
        }

        static async Task<string> PvRun(CoreWebView2 c, string code, string node)
        {
            Task<string> Evaluate(string expression, bool repl)
            {
                return PvCall(
                    c,
                    "Runtime.evaluate",
                    new
                    {
                        expression,
                        replMode = repl,
                        awaitPromise = true,
                        userGesture = true,
                    }
                );
            }
            // an expression first, so that a function or an object in braces is one; else as statements
            string res = await Evaluate("(" + code + "\n)", false);
            if (PvThrown(res) is string bad && bad.StartsWith("SyntaxError", StringComparison.Ordinal))
                res = await Evaluate(code, true);
            string type,
                id;
            for (int round = 0; ; round++)
            {
                if (PvThrown(res) is string why)
                    return Err(TextClean.Clean(why, 2000));
                using (var d = JsonDocument.Parse(res))
                {
                    var x = Jo(d.RootElement, "result");
                    type = Js(x, "type");
                    id = Js(x, "objectId");
                    if (id.Length == 0)
                    {
                        var v = Jo(x, "value");
                        if (v.ValueKind != JsonValueKind.Undefined && v.GetRawText().Length > MaxResult)
                            return Err("the result is longer than " + MaxResult + " characters: return less");
                        return Ok(
                            new
                            {
                                ok = true,
                                type,
                                value = v.ValueKind == JsonValueKind.Undefined ? Js(x, "unserializableValue") : (object)v.Clone(),
                            }
                        );
                    }
                }
                bool call = type == "function" && round == 0;
                res = await PvCall(
                    c,
                    "Runtime.callFunctionOn",
                    new
                    {
                        objectId = id,
                        functionDeclaration = call
                            ? "function(x){return this(x)}"
                            : "function(){try{const s=JSON.stringify(this);return s===undefined?String(this):s}catch(e){return String(this)}}",
                        arguments = call && node != null ? new object[] { new { objectId = node } } : new object[0],
                        awaitPromise = true,
                        userGesture = true,
                        returnByValue = !call,
                    }
                );
                if (!call)
                    return PvJsonResult(res, type);
            }
        }

        // The object was turned into JSON in the page; what is no JSON stays text.
        static string PvJsonResult(string res, string type)
        {
            if (PvThrown(res) is string why)
                return Err(TextClean.Clean(why, 2000));
            using (var d = JsonDocument.Parse(res))
            {
                string s = Js(Jo(d.RootElement, "result"), "value");
                if (s.Length > MaxResult)
                    return Err("the result is longer than " + MaxResult + " characters: return less");
                object value = s;
                try
                {
                    using (var v = JsonDocument.Parse(s))
                        value = v.RootElement.Clone();
                }
                catch (JsonException) { }
                return Ok(
                    new
                    {
                        ok = true,
                        type,
                        value,
                    }
                );
            }
        }

        static string PvThrown(string res)
        {
            using (var d = JsonDocument.Parse(res))
            {
                var x = Jo(d.RootElement, "exceptionDetails");
                if (x.ValueKind != JsonValueKind.Object)
                    return null;
                var e = Jo(x, "exception");
                string s = Js(e, "description");
                return s.Length > 0 ? s : Js(x, "text") + " " + Jo(e, "value");
            }
        }

        // True when the request got its answer here. Otherwise it goes on to the rules for every page.
        bool PvLabRequest(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment env)
        {
            // the newest rule wins
            for (int i = pvRoutes.Count - 1; i >= 0; i--)
            {
                var x = pvRoutes[i];
                bool fits;
                try
                {
                    fits = !x.Stop && x.Glob.IsMatch(e.Request.Uri);
                }
                catch (RegexMatchTimeoutException)
                {
                    fits = false;
                }
                if (!fits)
                    continue;
                if (x.Status > 0)
                {
                    e.Response = env.CreateWebResourceResponse(new MemoryStream(x.Body), x.Status, "Answered by Chilli", x.Headers);
                    return true;
                }
                foreach (string h in x.Without)
                    if (e.Request.Headers.Contains(h))
                        e.Request.Headers.RemoveHeader(h);
                foreach (var kv in x.Set)
                    e.Request.Headers.SetHeader(kv.Key, kv.Value);
                return false;
            }
            return false;
        }

        bool PvPermitted(CoreWebView2PermissionKind kind)
        {
            return kind == CoreWebView2PermissionKind.Geolocation && pvPermits.Contains("geolocation") && pvPlaced
                || kind == CoreWebView2PermissionKind.Notifications && pvPermits.Contains("notifications");
        }

        bool PvAuthGiven(CoreWebView2BasicAuthenticationRequestedEventArgs e)
        {
            if (!pvLab || pvAuthUser == null || pvAuthTries++ >= MaxAuthTries)
                return false;
            e.Response.UserName = pvAuthUser;
            e.Response.Password = pvAuthWord;
            return true;
        }

        bool PvDownload(CoreWebView2DownloadStartingEventArgs e)
        {
            var o = e.DownloadOperation;
            if (
                !PvMayFetch
                || o == null
                || (o.TotalBytesToReceive ?? 0) > (ulong)MaxDownloadBytes
            )
                return false;
            string name = TextClean.Clean(Path.GetFileName(e.ResultFilePath), 200),
                type = Regex.Match(Path.GetExtension(name), "^\\.([A-Za-z0-9]{1,10})$").Groups[1].Value;
            var x = new LabFile
            {
                name = name,
                url = PreviewRedact.Url(o.Uri),
                path = PvNewFile("download-" + (pvDowns.Count + 1), type.Length > 0 ? type : "bin"),
                state = "running",
            };
            e.ResultFilePath = x.path;
            e.Handled = true; // no window of the browser for it
            pvDowns.Add(x);
            PvFetchTold(name);
            o.BytesReceivedChanged += (s, a) =>
            {
                x.bytes = o.BytesReceived;
                if (x.bytes > MaxDownloadBytes)
                    o.Cancel();
            };
            o.StateChanged += (s, a) =>
            {
                x.bytes = o.BytesReceived;
                x.state =
                    o.State == CoreWebView2DownloadState.Completed ? "done"
                    : o.State == CoreWebView2DownloadState.Interrupted ? "failed"
                    : "running";
            };
            return true;
        }

        // Every picture of a video has the same size.
        byte[] PvFit(byte[] jpeg)
        {
            using (var ms = new MemoryStream(jpeg))
            using (var img = Image.FromStream(ms))
            {
                if (img.Size == pvVideoSize)
                    return jpeg;
                double k = Math.Min(pvVideoSize.Width / (double)img.Width, pvVideoSize.Height / (double)img.Height);
                int w = (int)(img.Width * k),
                    h = (int)(img.Height * k);
                return PvDraw(g => g.DrawImage(img, (pvVideoSize.Width - w) / 2, (pvVideoSize.Height - h) / 2, w, h));
            }
        }

        byte[] PvCard(string title)
        {
            return PvDraw(g =>
            {
                using (var font = new Font("Segoe UI", Math.Max(14, pvVideoSize.Width / 28f), FontStyle.Bold))
                using (var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(title, font, Brushes.White, new RectangleF(0, 0, pvVideoSize.Width, pvVideoSize.Height), middle);
            });
        }

        byte[] PvDraw(Action<Graphics> draw)
        {
            using (var b = new Bitmap(pvVideoSize.Width, pvVideoSize.Height, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(b))
            using (var ms = new MemoryStream())
            {
                g.Clear(Color.FromArgb(24, 24, 27));
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                draw(g);
                b.Save(ms, ImageFormat.Jpeg);
                return ms.ToArray();
            }
        }

        static async Task<bool> PvPrint(CoreWebView2 c, string file, bool landscape)
        {
            var how = c.Environment.CreatePrintSettings();
            how.Orientation = landscape ? CoreWebView2PrintOrientation.Landscape : CoreWebView2PrintOrientation.Portrait;
            how.ShouldPrintBackgrounds = true;
            return await c.PrintToPdfAsync(file, how);
        }

        // Red, green and blue of every pixel, in another size.
        static byte[] PvPixels(byte[] jpeg, int w, int h)
        {
            using (var ms = new MemoryStream(jpeg))
            using (var img = Image.FromStream(ms))
            using (var b = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(img, 0, 0, w, h);
                }
                var all = new byte[w * h * 3];
                var line = new byte[w * 3];
                var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    for (int y = 0; y < h; y++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(d.Scan0 + y * d.Stride, line, 0, line.Length);
                        for (int x = 0; x < line.Length; x += 3) // Windows has blue first
                            (all[y * w * 3 + x], all[y * w * 3 + x + 1], all[y * w * 3 + x + 2]) = (line[x + 2], line[x + 1], line[x]);
                    }
                }
                finally
                {
                    b.UnlockBits(d);
                }
                return all;
            }
        }

        static Size PvSizeOf(byte[] picture)
        {
            using (var ms = new MemoryStream(picture))
            using (var img = Image.FromStream(ms))
                return img.Size;
        }
    }
}
