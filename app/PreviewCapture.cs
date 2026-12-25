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

// What a preview records of its page on Windows: console and failed requests, pictures, the text of the page, and the reload
// when a file changes. No script runs in the page.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        readonly Ring<ConsoleEntry> pvCons = new Ring<ConsoleEntry>(1000);
        readonly Ring<NetEntry> pvNet = new Ring<NetEntry>(500),
            pvAll = new Ring<NetEntry>(500); // also those that went well, for agents
        long pvAllFrom; // where the requests of the page that is open begin
        readonly Dictionary<string, NetEntry> pvPending = new Dictionary<string, NetEntry>();
        readonly Queue<string> pvPendingOrder = new Queue<string>();
        readonly Dictionary<string, double> pvStartTs = new Dictionary<string, double>();
        long pvSentCons,
            pvSentNet;
        System.Windows.Forms.Timer pvPushTimer;
        FileSystemWatcher pvWatcher;
        System.Windows.Forms.Timer pvWatchDebounce;
        readonly List<Action<bool>> pvNavWaiters = new List<Action<bool>>();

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
                    // Zero sizes: the content of answers is not kept. An incognito tab of an agent keeps some for it.
                    await c.CallDevToolsProtocolMethodAsync(
                        "Network.enable",
                        pvLab
                            ? "{\"maxTotalBufferSize\":20000000,\"maxResourceBufferSize\":5000000,\"maxPostDataSize\":65536}"
                            : "{\"maxTotalBufferSize\":0,\"maxResourceBufferSize\":0,\"maxPostDataSize\":0}"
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

        // What a website or a signed-in preview does before the user allowed agents stays hidden from them for good.
        bool PvAgentMayTag => !pvLocalAnswer && (!PvSignedIn && !pvWeb || PvAgentAllowed);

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
        // A part of the website came from this PC or its network after all. Agents then see nothing of this web view until it ends: a
        // navigation that never arrives would leave the page as it is.
        bool pvLocalAnswer;
        bool pvWebChecked; // the website was loaded while agents were allowed, so its names were looked up

        // A name can point somewhere else between the look-up and the request, so the address that answered is checked too.
        // A proxy on this PC looks the same: agents then cannot use websites, the user can.
        void PvWhoAnswered(JsonElement response)
        {
            if (!pvWeb || Js(response, "statusText") == BlockedText || !IsHttp(Js(response, "url")))
                return;
            string ip = Js(response, "remoteIPAddress").Trim('[', ']');
            if (pvLocalAnswer || !IPAddress.TryParse(ip, out var a) || PreviewUrl.AddressesPublic(new[] { a }))
                return;
            pvLocalAnswer = true;
            PvHist.HideRequests(pvPending.Keys);
            pvCons.Clear();
            pvNet.Clear();
            pvAll.Clear();
            pvSentCons = pvCons.LastSeq;
            pvSentNet = pvNet.LastSeq;
        }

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
                            url = pvLab ? PreviewRedact.Cap(Js(q, "url"), 4000) : PreviewRedact.Url(Js(q, "url")),
                            type = Js(r, "type"),
                            id = id,
                            asked = pvLab ? PvKeptHeaders(q) : "",
                            posted = pvLab ? PreviewRedact.Cap(Js(q, "postData"), MaxHeadersKept) : "",
                        };
                        if (!pvStartTs.ContainsKey(id))
                            pvStartTs[id] = ts;
                        PvHist.Request(json);
                        if (!PvAgentMayTag)
                            PvHist.HideRequests(new[] { id });
                        return;
                    }
                    if (kind == "resp")
                        PvWhoAnswered(Jo(r, "response"));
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
                        if (pvLab)
                            ne.answered = PvKeptHeaders(rs);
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
                    ne.time = Now();
                    ne.agentOk = PvHist.RequestOk(id);
                    // a copy, because each list counts for itself
                    pvAll.Add(ne.Copy(), (x, s) => x.seq = s);
                    if (kind == "fail" || ne.status >= 400 || ne.blocked || ne.ms >= SlowRequestMs)
                    {
                        pvNet.Add(ne, (x, s) => x.seq = s);
                        PvPushSoon();
                    }
                }
            }
            catch { }
        }

        static string PvKeptHeaders(JsonElement e)
        {
            var h = Jo(e, "headers");
            string s = h.ValueKind == JsonValueKind.Object ? h.GetRawText() : "";
            return s.Length <= MaxHeadersKept ? s : "";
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
            if (pvAway)
                return; // the page asks for everything when it shows this preview again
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

        public void PvWatch(string dir)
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
                        PvReload();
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
                        f.BeginInvoke(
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

        // What an agent may want of a picture besides its width.
        sealed class ShotHow
        {
            public string Type = "png"; // or jpeg, webp
            public int Element; // only this one
            public double Scale = 1;
            public bool Clear; // without the white behind the page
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
        async Task<byte[]> PvShotPng(int width, bool full, ShotHow how = null)
        {
            how = how ?? new ShotHow();
            if (pcore == null)
                throw new InvalidOperationException("no preview is open");
            var c = pcore;
            PvUseBegin();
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
                if (how.Clear)
                    await PvCall(
                        c,
                        "Emulation.setDefaultBackgroundColorOverride",
                        new
                        {
                            color = new
                            {
                                r = 0,
                                g = 0,
                                b = 0,
                                a = 0,
                            },
                        }
                    );
                try
                {
                    string args;
                    if (how.Element > 0)
                        args = JsonSerializer.Serialize(
                            new
                            {
                                format = how.Type,
                                captureBeyondViewport = true,
                                clip = await PvClipOf(c, how),
                            }
                        );
                    else if (full)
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
                                format = how.Type,
                                captureBeyondViewport = true,
                                clip = new
                                {
                                    x = 0,
                                    y = 0,
                                    width = fw,
                                    height = Math.Clamp(ch, 1, MaxShotHeight),
                                    scale = how.Scale,
                                },
                            }
                        );
                    }
                    else
                        args = JsonSerializer.Serialize(new { format = how.Type });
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
                    if (how.Clear)
                        try
                        {
                            await c.CallDevToolsProtocolMethodAsync("Emulation.setDefaultBackgroundColorOverride", "{}");
                        }
                        catch { }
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
                PvUseEnd();
            }
        }

        static async Task<object> PvClipOf(CoreWebView2 c, ShotHow how)
        {
            await PvCall(c, "DOM.scrollIntoViewIfNeeded", new { backendNodeId = how.Element });
            var b = PreviewInput.Bounds(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = how.Element }));
            if (b == null)
                throw new ActFailed("this element is not visible");
            using (var d = JsonDocument.Parse(await c.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}")))
            {
                var view = Jo(d.RootElement, "cssLayoutViewport"); // the picture counts from the start of the page
                return new
                {
                    x = b[0] + Ji(view, "pageX"),
                    y = b[1] + Ji(view, "pageY"),
                    width = Math.Min(b[2], MaxShotHeight),
                    height = Math.Min(b[3], MaxShotHeight),
                    scale = how.Scale,
                };
            }
        }

        // Chilli shows it in place of the page while a menu or dialog lies over it. It is never written anywhere.
        async void PvStill(int n)
        {
            string picture = "";
            try
            {
                string r = await pcore.CallDevToolsProtocolMethodAsync(
                    "Page.captureScreenshot",
                    "{\"format\":\"jpeg\",\"quality\":85,\"optimizeForSpeed\":true}"
                );
                using (var d = JsonDocument.Parse(r))
                    picture = "data:image/jpeg;base64," + Js(d.RootElement, "data");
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

        // A stopped page, or one that asked for a password, is mostly followed by the next one at once.
        async void PvTellSoon(ulong nav, bool ok)
        {
            await Task.Delay(NextNavMs);
            if (pvNavId == nav && !pvLoadWatch.IsRunning)
                PvTellWaiters(ok);
        }

        const int NextNavMs = 700;

        Task<bool> PvWaitNav(int ms)
        {
            var tcs = new TaskCompletionSource<bool>();
            pvNavWaiters.Add(ok => tcs.TrySetResult(ok));
            Task.Delay(ms).ContinueWith(_ => tcs.TrySetResult(false));
            return tcs.Task;
        }
    }
}
