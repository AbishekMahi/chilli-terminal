using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;
using WebKit;

// What only incognito tabs of an agent have on a Mac (the rules are in app/PreviewLab.cs): scripts in the page itself, another
// device or place, sign-in questions of a server, downloads. And the windows that a page opens, for every kind of tab.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        // ---- Scripts ----

        // An expression first, so that a function or an object in braces is one; else statements. WebKit reads the whole script
        // before it runs any of it, so a second try never does something twice.
        static async Task<string> PvRun(CoreWebView2 c, string code, string node)
        {
            const string mark = "data-chilli";
            string tag = "";
            if (!string.IsNullOrEmpty(node))
            {
                tag = Guid.NewGuid().ToString("N");
                await PvCall(c, "tag", new { backendNodeId = int.Parse(node), value = tag });
            }
            using (
                var args = NSDictionary<NSString, NSObject>.FromObjectsAndKeys(
                    new NSObject[] { new NSString(tag) },
                    new[] { new NSString("chilliTag") },
                    1
                )
            )
                try
                {
                    return PvResult(
                        PvText(
                            await PvPageScript(
                                c.View,
                                "const chilliNode=chilliTag?document.querySelector('["
                                    + mark
                                    + "=\"'+chilliTag+'\"]'):undefined;if(chilliNode)chilliNode.removeAttribute('"
                                    + mark
                                    + "');try{let x=await("
                                    + code
                                    + "\n);if(typeof x==='function')x=await x(chilliNode);const type=typeof x;"
                                    + "if(x===undefined)return JSON.stringify({type});"
                                    + "if(type!=='object'&&type!=='function')return JSON.stringify({type,value:type==='bigint'||type==='symbol'||type==='number'&&!isFinite(x)?String(x):x});"
                                    + "let s;try{s=JSON.stringify(x)}catch(e){}return JSON.stringify({type,value:s===undefined?String(x):JSON.parse(s)})"
                                    + "}catch(e){return JSON.stringify({error:e instanceof Error?e.name+': '+e.message+(e.stack?'\\n'+e.stack:''):String(e)})}",
                                WKContentWorld.Page,
                                args
                            )
                        )
                    );
                }
                catch (InvalidOperationException e) when (PvNotRead(e)) { }
            try
            {
                return PvValue(await PvEvaluate(c.View, code));
            }
            catch (InvalidOperationException e) when (PvNotRead(e) && Regex.IsMatch(code, "\\b(await|return)\\b")) { }
            catch (InvalidOperationException e)
            {
                return Err(TextClean.Clean(e.Message, 2000));
            }
            try
            {
                return PvValue(await PvPageScript(c.View, code, WKContentWorld.Page));
            }
            catch (InvalidOperationException e)
            {
                return Err(TextClean.Clean(e.Message, 2000));
            }
        }

        static bool PvNotRead(Exception e)
        {
            return e.Message.StartsWith("SyntaxError", StringComparison.Ordinal);
        }

        const int NoSuchType = 5; // the script ran, but its result is nothing that can be handed out

        static Task<NSObject> PvEvaluate(WKWebView w, string code)
        {
            var done = new TaskCompletionSource<NSObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            w.EvaluateJavaScript(
                code,
                null,
                WKContentWorld.Page,
                (v, e) =>
                {
                    if (e == null || e.Domain == "WKErrorDomain" && e.Code == NoSuchType)
                        done.TrySetResult(v);
                    else
                        done.TrySetException(new InvalidOperationException(PvScriptError(e)));
                }
            );
            return done.Task;
        }

        // The object that WebKit made of a result, as JSON.
        static string PvValue(NSObject o)
        {
            if (o == null)
                return Ok(new { ok = true, type = "undefined" });
            if (o is NSString s)
                return PvResult(JsonSerializer.Serialize(new { type = "string", value = s.ToString() }));
            using (var list = NSArray.FromNSObjects(o))
            {
                if (!NSJsonSerialization.IsValidJSONObject(list))
                    return PvResult(JsonSerializer.Serialize(new { type = "object", value = o.ToString() }));
                using (var d = NSJsonSerialization.Serialize(list, 0, out _))
                using (var j = JsonDocument.Parse(d.ToArray()))
                {
                    var v = j.RootElement[0];
                    string type =
                        v.ValueKind == JsonValueKind.Number ? "number"
                        : v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False ? "boolean"
                        : "object";
                    return PvResult(JsonSerializer.Serialize(new { type, value = v }));
                }
            }
        }

        static string PvResult(string json)
        {
            if (json == null)
                return Err("the page did not answer");
            if (json.Length > MaxResult)
                return Err("the result is longer than " + MaxResult + " characters: return less");
            using (var d = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 }))
            {
                string why = Js(d.RootElement, "error");
                if (d.RootElement.TryGetProperty("error", out _))
                    return Err(TextClean.Clean(why, 2000));
                var v = Jo(d.RootElement, "value");
                return Ok(
                    new
                    {
                        ok = true,
                        type = Js(d.RootElement, "type"),
                        value = v.ValueKind == JsonValueKind.Undefined ? "" : (object)v.Clone(),
                    }
                );
            }
        }

        // Scripts that run in the page before its own. WebKit can only take all of them away, so the list is kept here.
        readonly List<KeyValuePair<string, string>> pvPageScripts = new List<KeyValuePair<string, string>>();
        int pvScriptNo;

        string PvAddScript(string source, string id = null)
        {
            id = id ?? "s" + ++pvScriptNo;
            pvPageScripts.RemoveAll(x => x.Key == id);
            pvPageScripts.Add(new KeyValuePair<string, string>(id, source));
            PvScripts();
            return id;
        }

        void PvDropScript(string id)
        {
            if (pvPageScripts.RemoveAll(x => x.Key == id) > 0)
                PvScripts();
        }

        void PvScripts()
        {
            if (pv == null)
                return;
            var u = pv.Configuration.UserContentController;
            u.RemoveAllUserScripts();
            var own = pvLab ? new[] { PvNoPeer, PvCapture, PvLabGuard, PvNetScriptNow() } : new[] { PvNoPeer, PvCapture };
            foreach (string x in own.Concat(pvPageScripts.Select(x => x.Value)))
                u.AddUserScript(new WKUserScript(new NSString(x), WKUserScriptInjectionTime.AtDocumentStart, false));
        }

        // ---- Another place, look or device ----

        Dictionary<string, string> pvHeaders; // for the pages that an agent opens

        async Task PvEmulated(CoreWebView2 c, string method, JsonElement a)
        {
            bool reset = !a.EnumerateObject().Any();
            switch (method)
            {
                case "Emulation.setEmulatedMedia":
                {
                    string look = null;
                    foreach (var x in Jo(a, "features").EnumerateArray())
                        if (Js(x, "name") == "prefers-color-scheme")
                            look = Js(x, "value");
                        else
                        {
                            pvMedia.Remove(Js(x, "name"));
                            throw new ActFailed(
                                NotOnMac
                                    + "less motion, more contrast and forced colours (WebKit takes them from the settings of the Mac, with no way to set them for one page)"
                            );
                        }
                    string media = Js(a, "media");
                    c.View.MediaType = media.Length > 0 ? media : null;
                    c.View.Appearance =
                        look == null
                            ? null
                            : NSAppearance.GetAppearance(look == "dark" ? NSAppearance.NameDarkAqua : NSAppearance.NameAqua);
                    return;
                }
                case "Emulation.setTouchEmulationEnabled":
                    if (!Tb(a, "enabled"))
                        PvDropScript("touch");
                    else if (!pvLab)
                        throw new ActFailed(
                            NotOnMac + "touch outside an incognito tab of your own (it takes a script in the page, which runs only there)"
                        );
                    else
                        await PvSetNow(
                            c,
                            "touch",
                            "Object.defineProperty(Navigator.prototype,'maxTouchPoints',{configurable:true,get:()=>5});if(!('ontouchstart' in window))window.ontouchstart=null"
                        );
                    return;
                case "Emulation.setGeolocationOverride":
                    // the real place of the Mac is never asked for: the page gets these numbers instead
                    await PvSetNow(
                        c,
                        "place",
                        pvPlaceScript =
                            "(()=>{const at=()=>({coords:{latitude:"
                            + Jo(a, "latitude").GetRawText()
                            + ",longitude:"
                            + Jo(a, "longitude").GetRawText()
                            + ",accuracy:10,altitude:null,altitudeAccuracy:null,heading:null,speed:null},timestamp:Date.now()});"
                            + "const g={getCurrentPosition(f){setTimeout(()=>f(at()))},watchPosition(f){setTimeout(()=>f(at()));return 1},clearWatch(){}};"
                            + "Object.defineProperty(Navigator.prototype,'geolocation',{configurable:true,get:()=>g})})()"
                    );
                    return;
                case "Emulation.clearGeolocationOverride":
                    PvDropScript("place");
                    return;
                case "Emulation.setUserAgentOverride":
                {
                    string agent = Js(a, "userAgent");
                    c.View.CustomUserAgent = agent.Length > 0 ? agent : null;
                    return;
                }
                default:
                    if (!reset && Js(a, "timezoneId").Length + Js(a, "locale").Length > 0)
                        throw new ActFailed(NotOnMac + (CannotEmulate.TryGetValue(method, out string what) ? what : method));
                    return;
            }
        }

        async Task PvSetNow(CoreWebView2 c, string id, string script)
        {
            PvAddScript(script, id);
            try
            {
                await PvPageScript(c.View, script, WKContentWorld.Page);
            }
            catch (InvalidOperationException) { } // it holds from the next page on
        }

        // ---- A server that asks for a name and a password ----

        NSUrlCredential PvAuthGiven()
        {
            if (!pvLab || pvAuthUser == null || pvAuthTries++ >= MaxAuthTries)
                return null;
            return new NSUrlCredential(pvAuthUser, pvAuthWord ?? "", NSUrlCredentialPersistence.None);
        }

        // ---- Downloads: into the folder of the pictures, never opened, deleted like them ----

        readonly List<PvFetch> pvFetches = new List<PvFetch>(); // WebKit does not hold them

        bool PvMayFetch => pvLab && PvAgentAllowed && pvDowns.Count < MaxDownloads;

        void PvFetchStarts(WKDownload d)
        {
            var x = new PvFetch(this, d);
            pvFetches.Add(x);
            d.Delegate = x;
        }

        sealed class PvFetch : NSObject, IWKDownloadDelegate
        {
            readonly PreviewPane p;
            readonly WKDownload d;
            LabFile file;

            public PvFetch(PreviewPane x, WKDownload y)
            {
                p = x;
                d = y;
            }

            [Export("download:decideDestinationUsingResponse:suggestedFilename:completionHandler:")]
            public void DecideDestination(WKDownload download, NSUrlResponse r, string suggested, Action<NSUrl> done)
            {
                if (!p.PvMayFetch || r.ExpectedContentLength > MaxDownloadBytes)
                {
                    done(null);
                    p.pvFetches.Remove(this);
                    return;
                }
                string name = TextClean.Clean(Path.GetFileName(suggested ?? ""), 200),
                    type = Regex.Match(Path.GetExtension(name), "^\\.([A-Za-z0-9]{1,10})$").Groups[1].Value;
                file = new LabFile
                {
                    name = name,
                    url = PreviewRedact.Url(r.Url?.AbsoluteString ?? ""),
                    path = PvNewFile("download-" + (p.pvDowns.Count + 1), type.Length > 0 ? type : "bin"),
                    state = "running",
                };
                p.pvDowns.Add(file);
                done(NSUrl.CreateFileUrl(file.path, false, null));
                Watch();
            }

            async void Watch()
            {
                while (file.state == "running")
                {
                    file.bytes = d.Progress.CompletedUnitCount;
                    if (file.bytes > MaxDownloadBytes || !p.PvAgentAllowed)
                    {
                        file.state = "failed";
                        await d.CancelAsync();
                        PvDrop(file.path);
                        return;
                    }
                    await Task.Delay(500);
                }
            }

            [Export("downloadDidFinish:")]
            public void DidFinish(WKDownload download)
            {
                End("done");
            }

            [Export("download:didFailWithError:resumeData:")]
            public void DidFail(WKDownload download, NSError error, NSData resumeData)
            {
                End("failed");
            }

            void End(string state)
            {
                p.pvFetches.Remove(this);
                if (file == null || file.state != "running")
                    return;
                file.state = state;
                var fi = new FileInfo(file.path);
                file.bytes = fi.Exists ? fi.Length : 0;
            }
        }

        // ---- Windows that a page opens ----

        // Null when the page gets no window of its own. Otherwise the view that WebKit loads it into: it stays connected with the
        // page that opened it, as sign-in windows need, and does nothing before it has its tab.
        WKWebView PvPopup(WKWebViewConfiguration c, string url, bool shaped)
        {
            if (!(pvSecret || pvWeb && shaped))
                return null;
            if (url.Length > 0 && url != "about:blank" && !(pvActing || pvLab ? PvAgentCheck(url) : PvCheck(url)).Ok)
                return null;
            // that of the opener would tell both what one of them does
            var u = c.UserContentController = new WKUserContentController();
            foreach (string x in new[] { PvNoPeer, PvCapture })
                u.AddUserScript(new WKUserScript(new NSString(x), WKUserScriptInjectionTime.AtDocumentStart, false));
            u.AddContentRuleList(pv.RuleList); // from its first moment on, also while it is still empty
            var nav = new PvNav(null);
            var w = new PvView(this, new CGRect(0, 0, 10, 10), c)
            {
                Hidden = true,
                NavigationDelegate = nav,
                UIDelegate = nav,
                Rules = pv.Rules,
                RuleList = pv.RuleList,
            };
            PvPopupOpen(w, nav, url, pvActing);
            return w;
        }

        async void PvPopupOpen(PvView w, PvNav nav, string url, bool byAgent)
        {
            bool taken = false;
            var c = pcore;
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
                if (a == null || Js(a.Value, "why").Length > 0 || pcore != c || c == null)
                    return;
                int n = Ji(a.Value, "front");
                var p = f.PvPaneOrNew(Session, n);
                if (p == this || p.Awake)
                    return;
                p.PvBecomeChildOf(this);
                // what is stopped, answered or offline here is so there too, before it loads anything
                p.pvRoutes.Clear();
                p.pvRoutes.AddRange(pvRoutes);
                p.pvOffline = pvOffline;
                p.PvTake(w, nav);
                p.pvNavigated = true;
                p.pvWaiting = false;
                p.pvGoing = url.Length > 0 ? url : "about:blank";
                taken = true;
                f.pvFront[Session] = n;
                if (byAgent)
                    pvPopup = n;
                p.PvRules(nav.Go);
                p.PvState();
            }
            catch (Exception e)
            {
                MacLog.Write("preview", e);
            }
            finally
            {
                if (!taken)
                {
                    nav.Drop();
                    w.NavigationDelegate = null;
                    w.UIDelegate = null;
                    w.StopLoading();
                    w.Dispose();
                }
            }
        }

        // A window without a connection to its page: a new tab, or this one when an agent clicked.
        void PvWindowAsked(string url)
        {
            if (!pvSecret && PvNewTab(url, true))
                return;
            var chk = pvActing || pvLab ? PvAgentCheck(url) : PvCheck(url);
            if (chk.Ok)
                f.BeginInvoke(new Action(() => PvNavigate(chk)));
            else if (!PvFollow(url, pvActing))
                PvBlockedNav(url, chk.Why, true);
        }
    }
}
