using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// Incognito tabs. Each one starts empty, with a profile of its own in memory only: nothing of the other tabs is in it, and
// nothing of it stays. One that an agent opened itself ("lab") is its place for tests: only there it may run scripts, read and
// set cookies and storage, see requests with their content, answer them itself, and download. The sign-ins of the user are in
// other profiles, so none of this reaches them. No call hands out the debugging protocol itself, which could reach other tabs.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int MaxResult = 1000 * 1000,
            MaxScripts = 50,
            MaxRoutes = 50,
            MaxHeadersKept = 64 * 1024,
            MaxDownloads = 50,
            EvalMs = 25000,
            MaxAuthTries = 3,
            MaxRecorded = 500;
        const long MaxDownloadBytes = 200L << 20;
        const string LabOnly =
            "This works only in an incognito tab that you opened yourself: chilli-cli preview tab new URL --incognito. The sign-ins of the user are never there.";

        bool pvSecret, // incognito
            pvLab, // opened by an agent
            pvOpened; // opened by a page: it may close itself
        string pvContext = ""; // incognito tabs with the same name share their cookies

        public bool Secret => pvSecret;
        public bool Lab => pvLab;

        // Only for a tab that never showed anything, so nothing of the user can be in it.
        public void PvMakeSecret(string context, bool lab)
        {
            if (Awake || pvSleepUrl != null || pvSecret && lab == pvLab)
                return;
            pvSecret = true;
            pvLab = lab;
            pvContext = context ?? "";
            PvState();
        }

        // The tab of a window that a page opened belongs to the profile of that page.
        void PvBecomeChildOf(PreviewPane x)
        {
            if (x.pvSecret && x.pvContext.Length == 0)
                x.pvContext = "~" + Guid.NewGuid().ToString("N");
            pvSecret = x.pvSecret;
            pvLab = x.pvLab;
            pvContext = x.pvContext;
            pvWeb = x.pvWeb;
            pvOpened = true;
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

        // ---- The calls ----

        async Task<string> PvLabCall(string t, JsonElement r)
        {
            if (!pvLab)
                return Err(LabOnly, "refused");
            var c = pcore;
            if (c == null)
                return Err("no preview is open", "not_open");
            if (pvDialog != null && t == "preview.eval")
                return Err("the page asks something first: preview dialog accept|dismiss");
            long nav = pvNavSeq;
            pvActing = true; // what the script opens is judged like a click of an agent
            PvUseBegin();
            try
            {
                switch (t)
                {
                    case "preview.eval":
                        return await PvEval(c, r);
                    case "preview.cookies":
                        return await PvCookies(c, r);
                    case "preview.storage":
                        return await PvStorage(c, r);
                    case "preview.saved":
                        return Ts(r, "do") == "load" ? await PvStateLoad(c, r) : await PvStateSave(c);
                    case "preview.route":
                        return await PvRouteSet(c, r);
                    case "preview.request":
                        return await PvRequestOf(c, r);
                    case "preview.online":
                        return await PvOnline(c, Ts(r, "how"));
                    case "preview.permission":
                        return PvPermit(r);
                    case "preview.auth":
                        pvAuthUser = Ts(r, "user");
                        pvAuthWord = Ts(r, "password") ?? "";
                        pvAuthTries = 0;
                        return Ok();
                    case "preview.headers":
                        return await PvHeaders(c, r);
                    case "preview.downloads":
                        return Ok(new { ok = true, downloads = pvDowns });
                    case "preview.record":
                        return await PvRecord(c, Ts(r, "do"));
                    default:
                        return Err("unknown call");
                }
            }
            catch (ActFailed e)
            {
                return Err(e.Message);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return Err("it did not work: " + TextClean.Clean(e.Message, 300));
            }
            finally
            {
                if (pcore == c && pvNavSeq != nav && pvLoadWatch.IsRunning)
                    await PvWaitNav(PvNavigateMs);
                pvActing = false;
                PvUseEnd();
            }
        }

        static string Ok(object o = null)
        {
            return JsonSerializer.Serialize(o ?? new { ok = true }, PvJson);
        }

        // ---- Scripts ----

        readonly List<string> pvScripts = new List<string>(); // run at the start of every page

        async Task<string> PvEval(CoreWebView2 c, JsonElement r)
        {
            string code = Ts(r, "code") ?? "";
            if (Tb(r, "clear"))
            {
                foreach (string id in pvScripts)
                    await PvCall(c, "Page.removeScriptToEvaluateOnNewDocument", new { identifier = id });
                pvScripts.Clear();
                return Ok();
            }
            if (code.Length == 0)
                return Err("code is missing");
            if (Tb(r, "start"))
            {
                if (pvScripts.Count >= MaxScripts)
                    return Err("there are " + MaxScripts + " scripts already");
                using (var d = JsonDocument.Parse(await PvCall(c, "Page.addScriptToEvaluateOnNewDocument", new { source = code })))
                    pvScripts.Add(Js(d.RootElement, "identifier"));
                return Ok();
            }
            string on = Ts(r, "ref"),
                node = null;
            if (on != null)
                using (var d = JsonDocument.Parse(await PvCall(c, "DOM.resolveNode", new { backendNodeId = await PvTargetOf(c, on) })))
                    node = Js(Jo(d.RootElement, "object"), "objectId");
            var run = PvRun(c, code, node);
            if (await Task.WhenAny(run, Task.Delay(EvalMs), pvDialogCame.Task) != run && !run.IsCompleted)
            {
                _ = run.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                if (pvDialog != null)
                    return Ok(
                        new
                        {
                            ok = true,
                            type = "undefined",
                            dialog = pvDialog,
                        }
                    );
                await c.CallDevToolsProtocolMethodAsync("Runtime.terminateExecution", "{}");
                return Err("the script did not end within " + EvalMs / 1000 + " s", "timeout");
            }
            return await run;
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

        // A fixed function of Chilli with values of the call: they go in as JSON, never as code.
        static async Task<string> PvPageDo(CoreWebView2 c, string function, params object[] values)
        {
            return await PvRun(c, "()=>(" + function + ")(..." + JsonSerializer.Serialize(values) + ")", null);
        }

        // ---- Cookies and storage ----

        static object PvCookieOut(CoreWebView2Cookie k)
        {
            return new
            {
                name = k.Name,
                value = k.Value,
                domain = k.Domain,
                path = k.Path,
                expires = k.IsSession ? -1 : new DateTimeOffset(k.Expires.ToUniversalTime()).ToUnixTimeSeconds(),
                httpOnly = k.IsHttpOnly,
                secure = k.IsSecure,
                sameSite = k.SameSite.ToString(),
            };
        }

        static void PvCookieIn(CoreWebView2 c, JsonElement x)
        {
            string domain = Ts(x, "domain") ?? "",
                same = (Ts(x, "sameSite") ?? "").ToLowerInvariant();
            if (domain.Length == 0 && Uri.TryCreate(c.Source, UriKind.Absolute, out var u))
                domain = u.Host;
            var k = c.CookieManager.CreateCookie(Ts(x, "name") ?? "", Ts(x, "value") ?? "", domain, Ts(x, "path") ?? "/");
            k.IsHttpOnly = Tb(x, "httpOnly");
            k.IsSecure = Tb(x, "secure");
            k.SameSite =
                same == "strict" ? CoreWebView2CookieSameSiteKind.Strict
                : same == "none" ? CoreWebView2CookieSameSiteKind.None
                : CoreWebView2CookieSameSiteKind.Lax;
            double until = Tn(x, "expires", -1);
            if (until > 0 && until < 253402300799)
                k.Expires = DateTimeOffset.FromUnixTimeSeconds((long)until).UtcDateTime;
            c.CookieManager.AddOrUpdateCookie(k);
        }

        async Task<string> PvCookies(CoreWebView2 c, JsonElement r)
        {
            string name = Ts(r, "name"),
                domain = Ts(r, "domain"),
                path = Ts(r, "path");
            var m = c.CookieManager;
            switch (Ts(r, "do"))
            {
                case "clear":
                    m.DeleteAllCookies();
                    return Ok();
                case "set":
                    if (string.IsNullOrEmpty(name))
                        return Err("name is missing");
                    PvCookieIn(c, r);
                    return Ok();
            }
            var all = (await m.GetCookiesAsync(null))
                .Where(k =>
                    (name == null || k.Name == name)
                    && (domain == null || k.Domain.TrimStart('.').Equals(domain.TrimStart('.'), StringComparison.OrdinalIgnoreCase))
                    && (path == null || k.Path == path)
                )
                .ToList();
            if (Ts(r, "do") == "delete")
            {
                if (name == null)
                    return Err("name is missing");
                foreach (var k in all)
                    m.DeleteCookie(k);
                return Ok(new { ok = true, deleted = all.Count });
            }
            return Ok(new { ok = true, cookies = all.Select(PvCookieOut) });
        }

        static Task<string> PvStorage(CoreWebView2 c, JsonElement r)
        {
            return PvPageDo(
                c,
                "(kind,what,key,value)=>{const s=kind==='session'?sessionStorage:localStorage;"
                    + "if(what==='set')s.setItem(key,value);else if(what==='delete')s.removeItem(key);else if(what==='clear')s.clear();"
                    + "else if(what==='get')return s.getItem(key);else return Object.fromEntries(Object.entries(s));return null}",
                Ts(r, "kind") ?? "local",
                Ts(r, "do") ?? "list",
                Ts(r, "key") ?? "",
                Ts(r, "value") ?? ""
            );
        }

        // The same form as the "storage state" of Playwright, so a file works in both.
        async Task<string> PvStateSave(CoreWebView2 c)
        {
            var cookies = (await c.CookieManager.GetCookiesAsync(null)).Select(PvCookieOut).ToList();
            string res = await PvRun(
                c,
                "({origin:location.origin,localStorage:Object.entries(localStorage).map(([name,value])=>({name,value}))})",
                null
            );
            var origins = new List<object>();
            using (var d = JsonDocument.Parse(res))
                if (Tb(d.RootElement, "ok"))
                    origins.Add(Jo(d.RootElement, "value").Clone());
            return Ok(new { ok = true, state = new { cookies, origins } });
        }

        async Task<string> PvStateLoad(CoreWebView2 c, JsonElement r)
        {
            var state = Jo(r, "state");
            if (state.ValueKind != JsonValueKind.Object)
                return Err("state: what \"state save\" gave");
            int n = 0;
            if (state.TryGetProperty("cookies", out var cookies) && cookies.ValueKind == JsonValueKind.Array)
                foreach (var x in cookies.EnumerateArray())
                {
                    PvCookieIn(c, x);
                    n++;
                }
            if (state.TryGetProperty("origins", out var origins) && origins.ValueKind == JsonValueKind.Array)
            {
                // each site gets its part when its page starts, and the one that is open right away
                string put =
                    "(all=>{for(const o of all)if(o&&o.origin===location.origin)for(const x of o.localStorage||[])if(localStorage.getItem(x.name)===null)localStorage.setItem(x.name,x.value)})("
                    + origins.GetRawText()
                    + ")";
                if (pvScripts.Count >= MaxScripts)
                    return Err("there are " + MaxScripts + " scripts already");
                using (var d = JsonDocument.Parse(await PvCall(c, "Page.addScriptToEvaluateOnNewDocument", new { source = put })))
                    pvScripts.Add(Js(d.RootElement, "identifier"));
                await PvRun(c, put, null);
            }
            return Ok(new { ok = true, cookies = n });
        }

        // ---- Requests: see them whole, answer or stop them ----

        sealed class LabRoute
        {
            public string Pattern;
            public Regex Glob;
            public bool Stop;
            public int Status;
            public byte[] Body;
            public string Headers = "";
            public List<KeyValuePair<string, string>> Set = new List<KeyValuePair<string, string>>();
            public List<string> Without = new List<string>();
        }

        readonly List<LabRoute> pvRoutes = new List<LabRoute>();

        static List<KeyValuePair<string, string>> PvPairs(JsonElement r, string k)
        {
            var all = new List<KeyValuePair<string, string>>();
            var o = Jo(r, k);
            if (o.ValueKind == JsonValueKind.Object)
                foreach (var x in o.EnumerateObject())
                {
                    string v = x.Value.ToString();
                    if (x.Name.Length == 0 || (x.Name + v).IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0 || x.Name.Contains(':'))
                        throw new ActFailed("a header has a name and a value in one line");
                    if (all.Count < 50)
                        all.Add(new KeyValuePair<string, string>(x.Name, v));
                }
            return all;
        }

        async Task<string> PvRouteSet(CoreWebView2 c, JsonElement r)
        {
            string what = Ts(r, "do"),
                pattern = Ts(r, "pattern");
            if (what == "list")
                return Ok(
                    new
                    {
                        ok = true,
                        routes = pvRoutes.Select(x => new
                        {
                            pattern = x.Pattern,
                            stop = x.Stop,
                            status = x.Status,
                        }),
                    }
                );
            if (what == "remove")
                pvRoutes.RemoveAll(x => pattern == null || x.Pattern == pattern);
            else
            {
                var glob = PreviewWords.Glob(pattern);
                if (glob == null)
                    return Err("pattern: an address with * and **, for example **/api/*");
                if (pvRoutes.Count >= MaxRoutes)
                    return Err("there are " + MaxRoutes + " routes already");
                int status = (int)Tn(r, "status");
                string body = Ts(r, "body");
                if (status != 0 && (status < 200 || status > 599))
                    return Err("status: 200 to 599");
                var x = new LabRoute
                {
                    Pattern = pattern,
                    Glob = glob,
                    Stop = Tb(r, "stop"),
                    Status =
                        status > 0 ? status
                        : body != null ? 200
                        : 0,
                    Body = Encoding.UTF8.GetBytes(body ?? ""),
                    Set = PvPairs(r, "headers"),
                    Without = Tl(r, "without", 50),
                };
                var h = new StringBuilder("Access-Control-Allow-Origin: *");
                string type =
                    Ts(r, "type") ?? (body != null && body.TrimStart().StartsWith('{') ? "application/json" : "text/plain; charset=utf-8");
                if (type.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                    return Err("type: one line");
                h.Append("\r\nContent-Type: ").Append(type);
                foreach (var kv in x.Set)
                    h.Append("\r\n").Append(kv.Key).Append(": ").Append(kv.Value);
                x.Headers = h.ToString();
                pvRoutes.Add(x);
            }
            await PvCall(
                c,
                "Network.setBlockedURLs",
                new { urls = pvRoutes.Where(x => x.Stop).Select(x => x.Pattern.Replace("**", "*")).ToArray() }
            );
            return Ok(new { ok = true, routes = pvRoutes.Count });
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

        async Task<string> PvHeaders(CoreWebView2 c, JsonElement r)
        {
            await PvCall(c, "Network.setExtraHTTPHeaders", new { headers = PvPairs(r, "headers").ToDictionary(x => x.Key, x => x.Value) });
            return Ok();
        }

        async Task<string> PvRequestOf(CoreWebView2 c, JsonElement r)
        {
            long n = (long)Tn(r, "n");
            var x = pvAll.Since(n - 1, 0, k => k.seq, k => k.seq == n && k.agentOk).FirstOrDefault();
            if (x == null)
                return Err("no such request (the numbers are in: preview network --all)");
            string part = Ts(r, "part"),
                body = null;
            bool coded = false;
            if (part == null || part == "response-body")
                try
                {
                    using (var d = JsonDocument.Parse(await PvCall(c, "Network.getResponseBody", new { requestId = x.id })))
                    {
                        body = Js(d.RootElement, "body");
                        coded = Tb(d.RootElement, "base64Encoded");
                        // words without a type come coded too
                        string words = coded ? PreviewWords.TextIn(body) : null;
                        coded = coded && words == null;
                        body = PreviewRedact.Cap(words ?? body, MaxResult);
                    }
                }
                catch (Exception) { } // there was none, or it is gone
            object Headers(string json)
            {
                if (json.Length == 0)
                    return new { };
                using (var d = JsonDocument.Parse(json))
                    return d.RootElement.Clone();
            }
            var all = new Dictionary<string, object> { ["ok"] = true, ["n"] = n };
            void Put(string k, object v)
            {
                if (part == null || part == k)
                    all[k] = v;
            }
            Put("url", x.url);
            Put("method", x.method);
            Put("status", x.status);
            Put("error", x.error);
            Put("request-headers", Headers(x.asked));
            Put("request-body", x.posted);
            Put("response-headers", Headers(x.answered));
            Put("response-body", body ?? "");
            if (coded)
                all["base64"] = true;
            return Ok(all);
        }

        async Task<string> PvOnline(CoreWebView2 c, string how)
        {
            if (how != "on" && how != "off" && how != "slow")
                return Err("on, off or slow");
            const int slowBytes = 50 * 1024,
                slowWait = 400;
            await PvCall(
                c,
                "Network.emulateNetworkConditions",
                new
                {
                    offline = how == "off",
                    latency = how == "slow" ? slowWait : 0,
                    downloadThroughput = how == "slow" ? slowBytes : -1,
                    uploadThroughput = how == "slow" ? slowBytes : -1,
                }
            );
            return Ok();
        }

        // ---- What a page may ask for ----

        readonly HashSet<string> pvPermits = new HashSet<string>(StringComparer.Ordinal);

        // Not the camera, the microphone or the clipboard: those are the user's own, also in a tab of an agent.
        string PvPermit(JsonElement r)
        {
            string name = (Ts(r, "name") ?? "").ToLowerInvariant();
            if (name != "geolocation" && name != "notifications")
                return Err(
                    "geolocation or notifications. The camera, the microphone and the clipboard belong to the user and are never given to a page here"
                );
            if (Tb(r, "off"))
                pvPermits.Remove(name);
            else
                pvPermits.Add(name);
            return Ok();
        }

        bool PvPermitted(CoreWebView2PermissionKind kind)
        {
            return kind == CoreWebView2PermissionKind.Geolocation && pvPermits.Contains("geolocation") && pvPlaced
                || kind == CoreWebView2PermissionKind.Notifications && pvPermits.Contains("notifications");
        }

        string pvAuthUser,
            pvAuthWord;
        int pvAuthTries;

        bool PvAuthGiven(CoreWebView2BasicAuthenticationRequestedEventArgs e)
        {
            if (!pvLab || pvAuthUser == null || pvAuthTries++ >= MaxAuthTries)
                return false;
            e.Response.UserName = pvAuthUser;
            e.Response.Password = pvAuthWord;
            return true;
        }

        // ---- Downloads: into the folder of the pictures, never opened, deleted like them ----

        sealed class LabFile
        {
            public string name = "",
                url = "",
                path = "",
                state = "";
            public long bytes;
        }

        readonly List<LabFile> pvDowns = new List<LabFile>();

        bool PvDownload(CoreWebView2DownloadStartingEventArgs e)
        {
            var o = e.DownloadOperation;
            if (
                !pvLab
                || !PvAgentAllowed
                || o == null
                || pvDowns.Count >= MaxDownloads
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

        // ---- Another place, language or device ----

        bool pvPlaced; // a made-up place is set, so the real one is never given away

        sealed class Device
        {
            public string Agent,
                Platform,
                Model;
            public int W,
                H;
        }

        static readonly Dictionary<string, Device> Devices = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase)
        {
            ["iphone"] = new Device
            {
                Agent =
                    "Mozilla/5.0 (iPhone; CPU iPhone OS 18_5 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.5 Mobile/15E148 Safari/604.1",
                Platform = "iOS",
                Model = "iPhone",
                W = 393,
                H = 852,
            },
            ["ipad"] = new Device
            {
                Agent =
                    "Mozilla/5.0 (iPad; CPU OS 18_5 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.5 Mobile/15E148 Safari/604.1",
                Platform = "iOS",
                Model = "iPad",
                W = 820,
                H = 1180,
            },
            ["android"] = new Device
            {
                Agent = "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36",
                Platform = "Android",
                Model = "Pixel 9",
                W = 412,
                H = 915,
            },
        };

        async Task PvLabEmulate(CoreWebView2 c, JsonElement r)
        {
            string place = Ts(r, "place"),
                language = Ts(r, "locale"),
                zone = Ts(r, "timezone"),
                agent = Ts(r, "agent"),
                device = Ts(r, "device");
            if (place == null && language == null && zone == null && agent == null && device == null)
                return;
            if (!pvLab)
                throw new ActFailed(LabOnly);
            if (place != null)
            {
                var p = place.Split(',');
                if (
                    p.Length != 2
                    || !double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
                    || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)
                    || !(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180)
                )
                    throw new ActFailed("place: latitude,longitude, for example 13.08,80.27");
                await PvCall(
                    c,
                    "Emulation.setGeolocationOverride",
                    new
                    {
                        latitude = lat,
                        longitude = lon,
                        accuracy = 10,
                    }
                );
                pvPlaced = true;
                pvPermits.Add("geolocation");
            }
            if (language != null)
                await PvLanguage(c, language);
            if (zone != null)
                await PvCall(c, "Emulation.setTimezoneOverride", new { timezoneId = zone });
            if (device != null)
            {
                if (!Devices.TryGetValue(device, out var x))
                    throw new ActFailed("device: " + string.Join(", ", Devices.Keys));
                await PvAgentSize("custom", x.W, x.H);
                await PvCall(c, "Emulation.setTouchEmulationEnabled", new { enabled = true, maxTouchPoints = 5 });
                await PvCall(
                    c,
                    "Emulation.setUserAgentOverride",
                    new
                    {
                        userAgent = x.Agent,
                        platform = x.Model,
                        acceptLanguage = language ?? "",
                        userAgentMetadata = new
                        {
                            platform = x.Platform,
                            platformVersion = "",
                            architecture = "",
                            model = x.Model,
                            mobile = true,
                        },
                    }
                );
            }
            else if (agent != null)
                await PvCall(c, "Emulation.setUserAgentOverride", new { userAgent = agent, acceptLanguage = language ?? "" });
        }

        string pvLanguageScript;

        // The engine changes only what it tells websites (checked with version 159), so the dates and numbers of the page
        // are switched in the page. Only for a lab tab.
        async Task PvLanguage(CoreWebView2 c, string language)
        {
            if (pvLanguageScript != null)
                await PvCall(c, "Page.removeScriptToEvaluateOnNewDocument", new { identifier = pvLanguageScript });
            pvLanguageScript = null;
            if (language == null)
                return;
            if (!Regex.IsMatch(language, "^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8}){0,3}$"))
                throw new ActFailed("locale: a language like de-DE");
            string code = LanguageScript + "(\"" + language + "\")";
            using (var d = JsonDocument.Parse(await PvCall(c, "Page.addScriptToEvaluateOnNewDocument", new { source = code })))
                pvLanguageScript = Js(d.RootElement, "identifier");
            await PvCall(c, "Runtime.evaluate", new { expression = code });
        }

        const string LanguageScript =
            @"(l=>{const or=a=>[a[0]===undefined?l:a[0],...a.slice(1)];
for(const k of ['DateTimeFormat','NumberFormat','Collator','PluralRules','RelativeTimeFormat','ListFormat','Segmenter']){const C=Intl[k];
if(C)Intl[k]=new Proxy(C,{construct:(t,a,n)=>Reflect.construct(t,or(a),n),apply:(t,s,a)=>new t(...or(a))})}
for(const [T,ms] of [[Number,['toLocaleString']],[BigInt,['toLocaleString']],[Date,['toLocaleString','toLocaleDateString','toLocaleTimeString']]])
for(const m of ms){const f=T.prototype[m];T.prototype[m]=function(...a){return f.apply(this,or(a))}}
for(const [k,v] of [['language',l],['languages',Object.freeze([l])]])Object.defineProperty(Navigator.prototype,k,{get:()=>v,configurable:true})})";

        async Task PvLabReset(CoreWebView2 c)
        {
            pvPlaced = false;
            pvPermits.Clear();
            await c.CallDevToolsProtocolMethodAsync("Emulation.clearGeolocationOverride", "{}");
            await PvLanguage(c, null);
            await c.CallDevToolsProtocolMethodAsync("Emulation.setTimezoneOverride", "{\"timezoneId\":\"\"}");
            await c.CallDevToolsProtocolMethodAsync("Emulation.setUserAgentOverride", "{\"userAgent\":\"\"}");
        }

        // ---- Writes down what somebody does in the page, as calls that do the same again ----

        List<string> pvRecorded;
        const string RecordName = "__chilliStep";
        const string RecordScript =
            @"(()=>{if(window.__chilliRec)return;Object.defineProperty(window,'__chilliRec',{value:1});
const say=o=>window.__chilliStep&&window.__chilliStep(JSON.stringify(o));
const roles={A:'link',BUTTON:'button',SELECT:'combobox',TEXTAREA:'textbox'};
const kinds={checkbox:'checkbox',radio:'radio',submit:'button',button:'button',range:'slider',search:'searchbox'};
const words=e=>(e.getAttribute('aria-label')||(e.labels&&e.labels[0]&&e.labels[0].innerText)||(/^(A|BUTTON)$/.test(e.tagName)?e.innerText:'')||e.getAttribute('placeholder')||e.title||'').trim().replace(/\s+/g,' ').slice(0,120);
const name=e=>{const id=e.getAttribute('data-testid');if(id)return 'testid='+id;
const role=e.getAttribute('role')||(e.tagName==='INPUT'?kinds[e.type]||'textbox':roles[e.tagName]),w=words(e);
if(role&&w)return role+'='+w;if(e.id)return '#'+CSS.escape(e.id);const t=(e.innerText||'').trim().split('\n')[0].slice(0,80);
return t?'text='+t:e.tagName.toLowerCase()};
addEventListener('click',e=>{const x=e.target.closest&&(e.target.closest('a,button,input,select,textarea,[role],[data-testid]')||e.target);
if(!e.isTrusted||!x||/^(SELECT|TEXTAREA|OPTION)$/.test(x.tagName)||x.tagName==='INPUT'&&!/^(checkbox|radio|submit|button|image)$/.test(x.type))return;
if(/^(checkbox|radio)$/.test(x.type))setTimeout(()=>say({do:x.checked?'check':'uncheck',on:name(x)}));else say({do:'click',on:name(x)})},true);
addEventListener('change',e=>{const x=e.target;if(!e.isTrusted||!/^(INPUT|TEXTAREA|SELECT)$/.test(x.tagName)||/^(checkbox|radio|file)$/.test(x.type))return;
if(x.tagName==='SELECT')say({do:'select',on:name(x),text:x.selectedOptions[0]?x.selectedOptions[0].label:''});
else say({do:'type',on:name(x),text:x.type==='password'?'PASSWORD':x.value})},true);
addEventListener('keydown',e=>{if(e.isTrusted&&/^(Enter|Escape)$/.test(e.key))setTimeout(()=>say({do:'key',on:e.key.toLowerCase()}))},true)})()";

        async Task<string> PvRecord(CoreWebView2 c, string what)
        {
            if (what == "start")
            {
                if (pvRecorded == null)
                {
                    await PvCall(c, "Runtime.addBinding", new { name = RecordName });
                    if (pvScripts.Count >= MaxScripts)
                        return Err("there are " + MaxScripts + " scripts already");
                    using (
                        var d = JsonDocument.Parse(await PvCall(c, "Page.addScriptToEvaluateOnNewDocument", new { source = RecordScript }))
                    )
                        pvScripts.Add(Js(d.RootElement, "identifier"));
                    await PvRun(c, RecordScript, null);
                }
                pvRecorded = new List<string> { "open " + PvQuote(c.Source) };
                return Ok();
            }
            if (what != "stop")
                return Err("do: start or stop");
            if (pvRecorded == null)
                return Err("nothing is being recorded");
            string steps = string.Join("\n", pvRecorded);
            pvRecorded = null;
            await PvCall(c, "Runtime.removeBinding", new { name = RecordName });
            return Ok(new { ok = true, steps });
        }

        static string PvQuote(string s)
        {
            return "\"" + TextClean.Clean(s, 1000).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        // It comes from the page, so it is only words: they are cleaned and put in quotes.
        void PvOnBinding(string json)
        {
            try
            {
                using (var d = JsonDocument.Parse(json))
                {
                    if (pvRecorded == null || pvRecorded.Count >= MaxRecorded || Js(d.RootElement, "name") != RecordName)
                        return;
                    using (var x = JsonDocument.Parse(Js(d.RootElement, "payload")))
                    {
                        string what = Js(x.RootElement, "do");
                        if (Array.IndexOf(new[] { "click", "check", "uncheck", "select", "type", "key" }, what) < 0)
                            return;
                        string line = what + " " + PvQuote(Js(x.RootElement, "on"));
                        if (what == "type" || what == "select")
                            line += " " + PvQuote(Js(x.RootElement, "text"));
                        pvRecorded.Add(line);
                    }
                }
            }
            catch (JsonException) { }
        }

        // The page of this tab ends: nothing that was set for it goes on.
        void PvMoreEnded()
        {
            string half = PvVideoEnd();
            if (half != null)
                pvVideoDone = half;
            PvMoreLeft();
            pvMedia.Clear();
            pvScripts.Clear();
            pvRoutes.Clear();
            pvPermits.Clear();
            pvPlaced = false;
            pvAuthUser = pvAuthWord = null;
            pvRecorded = null;
            pvTrace = null;
        }
    }
}
