using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// More of what an agent may do in any tab that the user opened to it: fill a form, tick a box, put a file in, answer a dialog,
// use the mouse at a place, look a word up, check a page, save it as PDF, record it. As everywhere here no script runs in the
// page. What needs one, or shows cookies and the content of requests, is only for incognito tabs of the agent (app/PreviewLab.cs).
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int MaxFields = 50,
            MaxFiles = 20,
            MaxBoxes = 300,
            MaxTraceSteps = 200,
            VideoFps = 10,
            VideoMinutes = 5,
            ShowActionMs = 350,
            CardMs = 1500;

        int pvHeldMods; // keys that an agent holds down (preview.hold)
        string pvHeldButton;
        string pvDialogSays = "";
        object pvDialog; // the page asks something: alert, confirm, prompt
        TaskCompletionSource<bool> pvDialogCame = new TaskCompletionSource<bool>();
        int pvChooser, // the file field that a click of an agent opened
            pvPopup; // the tab that a click of an agent opened
        readonly Dictionary<string, string> pvMedia = new Dictionary<string, string>(StringComparer.Ordinal);

        void PvWireMore(Action<string, Action<string>> on)
        {
            on(
                "Page.javascriptDialogOpening",
                json =>
                {
                    using (var d = JsonDocument.Parse(json))
                    {
                        pvDialogSays = TextClean.Clean(Js(d.RootElement, "message"), 1000);
                        pvDialog = new
                        {
                            type = Js(d.RootElement, "type"),
                            message = pvDialogSays,
                            suggested = TextClean.Clean(Js(d.RootElement, "defaultPrompt"), 300),
                        };
                    }
                    pvDialogCame.TrySetResult(true);
                }
            );
            on("Page.javascriptDialogClosed", _ => PvNoDialog());
            on(
                "Page.fileChooserOpened",
                json =>
                {
                    using (var d = JsonDocument.Parse(json))
                        pvChooser = Ji(d.RootElement, "backendNodeId");
                }
            );
            on("Page.screencastFrame", PvVideoFrame);
        }

        void PvNoDialog()
        {
            pvDialog = null;
            if (pvDialogCame.Task.IsCompleted)
                pvDialogCame = new TaskCompletionSource<bool>();
        }

        // Another page: nothing of the one before holds.
        void PvMoreLeft()
        {
            pvChooser = 0;
            pvHeldMods = 0;
            pvHeldButton = null;
            PvNoDialog();
            pvConsPage = pvCons.LastSeq;
            pvNetPage = pvNet.LastSeq;
        }

        long pvConsPage, // what came before belongs to the page that was left
            pvNetPage;

        // part: an element that must be in the tree, also when it is only a frame around others
        static async Task<string> PvAxTree(CoreWebView2 c, int part = 0)
        {
            await c.CallDevToolsProtocolMethodAsync("Accessibility.enable", "{}");
            try
            {
                return await c.CallDevToolsProtocolMethodAsync("Accessibility.getFullAXTree", Os.Mac && part > 0 ? "{\"part\":" + part + "}" : "{}");
            }
            finally
            {
                await c.CallDevToolsProtocolMethodAsync("Accessibility.disable", "{}");
            }
        }

        // One element as the page shows it to everybody.
        static async Task<PreviewAx.Node> PvAxOf(CoreWebView2 c, int id)
        {
            var all = PreviewAx.Nodes(
                await PvCall(c, "Accessibility.getPartialAXTree", new { backendNodeId = id, fetchRelatives = false })
            );
            return all.Find(x => x.Id == id) ?? new PreviewAx.Node { Id = id };
        }

        static async Task<(string Name, List<string> Attributes)> PvElement(CoreWebView2 c, int id)
        {
            using (var d = JsonDocument.Parse(await PvCall(c, "DOM.describeNode", new { backendNodeId = id, depth = 0 })))
            {
                var n = Jo(d.RootElement, "node");
                var list = new List<string>();
                var a = Jo(n, "attributes");
                if (a.ValueKind == JsonValueKind.Array)
                    foreach (var x in a.EnumerateArray())
                        list.Add(x.GetString());
                return (Js(n, "nodeName"), list);
            }
        }

        static string PvAttribute(List<string> all, string name)
        {
            for (int i = 0; i + 1 < all.Count; i += 2)
                if (all[i] == name)
                    return all[i + 1];
            return "";
        }

        static string Ts(JsonElement r, string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        static bool Tb(JsonElement r, string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        }

        static double Tn(JsonElement r, string k, double none = 0)
        {
            return
                r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double n) && double.IsFinite(n)
                ? n
                : none;
        }

        static List<string> Tl(JsonElement r, string k, int max)
        {
            var all = new List<string>();
            if (r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array)
                foreach (var x in v.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String && all.Count < max)
                        all.Add(x.GetString());
            return all;
        }

        // ---- Called by PvAct, which looks after the permission, the file window and the answer ----

        async Task<bool> PvMore(CoreWebView2 c, long nav, string t, JsonElement r, Dictionary<string, object> more)
        {
            switch (t)
            {
                case "preview.fill":
                    return await PvFill(c, nav, r, more);
                case "preview.check":
                    return await PvTick(c, nav, await PvTargetOf(c, Ts(r, "ref")), !Tb(r, "off"));
                case "preview.upload":
                {
                    var files = PvFilesFor(Tl(r, "files", MaxFiles));
                    string to = Ts(r, "ref");
                    int id = to != null ? await PvTargetOf(c, to) : pvChooser;
                    if (id == 0)
                        throw new ActFailed("name the file field (e12), or click the button that opens it first");
                    PvStillMay(c, nav);
                    pvChooser = 0;
                    try
                    {
                        await PvCall(c, "DOM.setFileInputFiles", new { backendNodeId = id, files });
                    }
                    catch (Exception)
                    {
                        throw new ActFailed("this is no file field: click its button, then upload without a number");
                    }
                    return true;
                }
                case "preview.drop":
                    return await PvDropInto(c, nav, r);
                case "preview.mouse":
                    return await PvMouseAt(c, nav, r);
                case "preview.hold":
                {
                    var key = PvKeyOf(Ts(r, "key"), out int mods);
                    int mod = PreviewWords.Mod(Ts(r, "key"));
                    bool up = Tb(r, "up");
                    pvHeldMods = up ? pvHeldMods & ~mod : pvHeldMods | mod;
                    PvStillMay(c, nav);
                    return await PvKeySend(c, up ? "keyUp" : "keyDown", key, null, mods | pvHeldMods);
                }
                case "preview.highlight":
                    await PvMark(c, Tb(r, "off") ? 0 : await PvTargetOf(c, Ts(r, "ref")), Ts(r, "colour"));
                    return true;
                case "preview.emulate":
                    await PvEmulate(c, r);
                    return true;
                default:
                    throw new ActFailed("unknown call");
            }
        }

        async Task<bool> PvFill(CoreWebView2 c, long nav, JsonElement r, Dictionary<string, object> more)
        {
            if (
                !r.TryGetProperty("fields", out var fields)
                || fields.ValueKind != JsonValueKind.Array
                || fields.GetArrayLength() > MaxFields
            )
                throw new ActFailed("fields: a list of up to " + MaxFields + ", each with ref and text");
            int done = 0;
            foreach (var x in fields.EnumerateArray())
            {
                string to = Ts(x, "ref"),
                    text = Ts(x, "text") ?? "";
                try
                {
                    int id = await PvTargetOf(c, to);
                    var (name, a) = await PvElement(c, id);
                    string type = PvAttribute(a, "type").ToLowerInvariant();
                    await PvShowAction(c, id);
                    bool ok =
                        name == "SELECT" ? await PvChoose(c, nav, id, text)
                        : name == "INPUT" && (type == "checkbox" || type == "radio") ? await PvTick(c, nav, id, PvYesWord(text))
                        : await PvTypeInto(c, nav, id, text, false, false);
                    if (!ok)
                        return false;
                }
                catch (ActFailed e)
                {
                    throw new ActFailed("field " + (done + 1) + " (" + PreviewRedact.Cap(to, 100) + "): " + e.Message);
                }
                done++;
            }
            more["filled"] = done;
            return true;
        }

        static bool PvYesWord(string s)
        {
            switch (s.Trim().ToLowerInvariant())
            {
                case "on":
                case "yes":
                case "true":
                case "1":
                    return true;
                case "off":
                case "no":
                case "false":
                case "0":
                    return false;
                default:
                    throw new ActFailed("on or off");
            }
        }

        async Task<bool> PvTick(CoreWebView2 c, long nav, int id, bool on)
        {
            async Task<string> Now()
            {
                return (await PvAxOf(c, id)).Checked;
            }
            string want = on ? "true" : "false",
                now = await Now();
            if (now.Length == 0)
                throw new ActFailed("this is not a box that can be ticked");
            if (now == want)
                return true;
            bool took;
            try
            {
                took = await PvMouse(c, nav, await PvReach(c, nav, id, "arrow", on ? "Ticking" : "Unticking"));
            }
            catch (ActFailed)
            {
                // the real box is often hidden behind a drawn one: the keyboard reaches it
                PvStillMay(c, nav);
                await PvCall(c, "DOM.focus", new { backendNodeId = id });
                took = await PvKeyPress(c, nav, PreviewInput.Find("space"));
            }
            if (!took || pvNavSeq != nav)
                return took;
            await Task.Delay(100);
            if (await Now() != want)
                throw new ActFailed(on ? "it stays off" : "it stays on");
            return true;
        }

        // ---- Files ----

        // Only what belongs to the session: its folder, and the pictures that Chilli made for agents.
        List<string> PvFilesFor(List<string> files)
        {
            if (files.Count == 0)
                throw new ActFailed("name a file");
            var folders = new List<string> { f.uiSess.StartOf(Session), PvShotsPath };
            foreach (string x in files)
            {
                string why = PreviewWords.FileRefused(x, folders);
                if (why != null)
                    throw new ActFailed(PreviewRedact.Cap(x, 200) + ": " + why);
            }
            return files.ConvertAll(Path.GetFullPath);
        }

        async Task<bool> PvDropInto(CoreWebView2 c, long nav, JsonElement r)
        {
            var names = Tl(r, "files", MaxFiles);
            var files = names.Count > 0 ? PvFilesFor(names) : names;
            var items = new List<object>();
            if (r.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                foreach (var x in data.EnumerateObject())
                    if (x.Value.ValueKind == JsonValueKind.String && items.Count < MaxFiles)
                        items.Add(new { mimeType = x.Name, data = x.Value.GetString() });
            if (files.Count == 0 && items.Count == 0)
                throw new ActFailed("name a file, or data like text/plain=hello");
            var at = await PvReach(c, nav, await PvTargetOf(c, Ts(r, "ref")), "grab", "Adding");
            foreach (string type in new[] { "dragEnter", "dragOver", "drop" })
            {
                PvStillMay(c, nav);
                if (
                    !await PvInput(
                        c,
                        "Input.dispatchDragEvent",
                        new
                        {
                            type,
                            x = at[0],
                            y = at[1],
                            data = new
                            {
                                items,
                                files,
                                dragOperationsMask = 1,
                            },
                        }
                    )
                )
                    return false;
            }
            return true;
        }

        // ---- The mouse at a place of the page, in the pixels of a screenshot without a width ----

        async Task<bool> PvMouseAt(CoreWebView2 c, long nav, JsonElement r)
        {
            var half = await PvMiddleOfPage(c);
            double[] Place(string kx, string ky)
            {
                double x = Tn(r, kx, -1),
                    y = Tn(r, ky, -1);
                if (x < 0 || y < 0 || x > half[0] * 2 || y > half[1] * 2)
                    throw new ActFailed("this place is not on the visible part of the page (" + half[0] * 2 + " x " + half[1] * 2 + ")");
                return new[] { x, y };
            }
            string button = Ts(r, "button") == "right" || Ts(r, "button") == "middle" ? Ts(r, "button") : "left";
            int mods = PreviewWords.Mods(Ts(r, "mods"));
            if (mods < 0)
                throw new ActFailed("mods: shift, ctrl, alt or meta");
            mods |= pvHeldMods;
            PvStillMay(c, nav);
            switch (Ts(r, "do"))
            {
                case "move":
                {
                    pvMouseAt = Place("x", "y");
                    string held = pvHeldButton;
                    await PvCursorTo(pvMouseAt, held == null ? "arrow" : "grab", held == null ? "Moving" : "Dragging");
                    PvStillMay(c, nav);
                    return await PvMouseSend(c, "mouseMoved", pvMouseAt, held ?? "none", held == null ? 0 : PvButtons(held), 0, mods);
                }
                case "click":
                    pvMouseAt = Place("x", "y");
                    await PvCursorTo(pvMouseAt, "arrow", "Clicking");
                    return await PvMouse(c, nav, pvMouseAt, button, Tb(r, "double") ? 2 : 1, mods);
                case "down":
                    if (button == "right")
                        pvRightClick = Environment.TickCount64;
                    pvHeldButton = button;
                    PvCursorPress(1);
                    return await PvMouseSend(c, "mousePressed", pvMouseAt, button, PvButtons(button), 1, mods);
                case "up":
                    button = pvHeldButton ?? button;
                    pvHeldButton = null;
                    return await PvMouseSend(c, "mouseReleased", pvMouseAt, button, 0, 1, mods);
                case "drag":
                    double[] a = Place("x", "y"),
                        b = Place("x2", "y2");
                    await PvCursorTo(a, "grab", "Dragging");
                    return await PvDragLine(c, nav, a, b);
                case "wheel":
                    PvCursorScroll(pvMouseAt, Tn(r, "dy"));
                    return await PvInput(
                        c,
                        "Input.dispatchMouseEvent",
                        new
                        {
                            type = "mouseWheel",
                            x = pvMouseAt[0],
                            y = pvMouseAt[1],
                            deltaX = Math.Clamp(Tn(r, "dx"), -PreviewInput.MaxScroll, PreviewInput.MaxScroll),
                            deltaY = Math.Clamp(Tn(r, "dy"), -PreviewInput.MaxScroll, PreviewInput.MaxScroll),
                            modifiers = mods,
                        }
                    );
                default:
                    throw new ActFailed("do: move, click, down, up, wheel or drag");
            }
        }

        double[] pvMouseAt = { 0, 0 };

        // ---- A frame around an element ----

        async Task PvMark(CoreWebView2 c, int id, string colour)
        {
            if (id == 0)
            {
                await c.CallDevToolsProtocolMethodAsync("Overlay.disable", "{}");
                return;
            }
            var by = Color.OrangeRed;
            if (!string.IsNullOrEmpty(colour))
                try
                {
                    by = ColorTranslator.FromHtml(colour);
                }
                catch (Exception)
                {
                    throw new ActFailed("no such colour: red or #ff0000");
                }
            object Rgba(double a)
            {
                return new
                {
                    r = (int)by.R,
                    g = (int)by.G,
                    b = (int)by.B,
                    a,
                };
            }
            await c.CallDevToolsProtocolMethodAsync("DOM.enable", "{}");
            await c.CallDevToolsProtocolMethodAsync("Overlay.enable", "{}");
            await PvCall(
                c,
                "Overlay.highlightNode",
                new { highlightConfig = new { borderColor = Rgba(1), contentColor = Rgba(0.15) }, backendNodeId = id }
            );
        }

        // While a video that shows the actions runs, the element is framed for a moment before it is used.
        async Task PvShowAction(CoreWebView2 c, int id)
        {
            if (pvVideo == null || !pvVideoActions)
                return;
            try
            {
                await PvMark(c, id, null);
                await Task.Delay(ShowActionMs);
                await PvMark(c, 0, null);
            }
            catch (Exception) { } // only for the eye
        }

        // ---- Dark or light, print, less motion ----

        static readonly Dictionary<string, string[]> MediaWords = new Dictionary<string, string[]>
        {
            ["prefers-color-scheme"] = new[] { "dark", "light" },
            ["prefers-reduced-motion"] = new[] { "reduce", "no-preference" },
            ["prefers-contrast"] = new[] { "more", "less", "no-preference" },
            ["forced-colors"] = new[] { "active", "none" },
        };

        async Task PvEmulate(CoreWebView2 c, JsonElement r)
        {
            if (Tb(r, "reset"))
            {
                pvMedia.Clear();
                await PvCall(c, "Emulation.setEmulatedMedia", new { media = "", features = new object[0] });
                await PvCall(c, "Emulation.setTouchEmulationEnabled", new { enabled = false });
                if (pvLab)
                    await PvLabReset(c);
                return;
            }
            foreach (
                var (word, feature) in new[]
                {
                    ("colour", "prefers-color-scheme"),
                    ("motion", "prefers-reduced-motion"),
                    ("contrast", "prefers-contrast"),
                    ("forced", "forced-colors"),
                }
            )
            {
                string v = Ts(r, word);
                if (v == null)
                    continue;
                if (Array.IndexOf(MediaWords[feature], v) < 0)
                    throw new ActFailed(word + ": " + string.Join(", ", MediaWords[feature]));
                pvMedia[feature] = v;
            }
            string media = Ts(r, "media");
            if (media != null)
            {
                if (media != "print" && media != "screen")
                    throw new ActFailed("media: print or screen");
                pvMedia["media"] = media;
            }
            await PvCall(
                c,
                "Emulation.setEmulatedMedia",
                new
                {
                    media = pvMedia.TryGetValue("media", out string m) ? m : "",
                    features = pvMedia.Where(x => x.Key != "media").Select(x => new { name = x.Key, value = x.Value }).ToArray(),
                }
            );
            if (r.TryGetProperty("touch", out var touch))
                await PvCall(
                    c,
                    "Emulation.setTouchEmulationEnabled",
                    new { enabled = touch.ValueKind == JsonValueKind.True, maxTouchPoints = 5 }
                );
            await PvLabEmulate(c, r);
        }

        // ---- Looking things up ----

        async Task<(string Text, List<int> Refs)> PvPageText(CoreWebView2 c, int from, int depth, bool boxes)
        {
            string json = await PvAxTree(c, from);
            var refs = new List<int>();
            string text = PreviewAx.Outline(json, MaxTextBytes, refs, from, depth);
            if (!boxes)
                return (text, refs);
            var where = new Dictionary<int, string>();
            foreach (int id in refs.Take(MaxBoxes))
                try
                {
                    var q = PreviewInput.Bounds(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = id }));
                    if (q != null)
                        where[id] = "[box=" + string.Join(",", q.Select(x => Math.Round(x))) + "]";
                }
                catch (Exception) { } // it has no place
            return (PreviewAx.Outline(json, MaxTextBytes, null, from, depth, where), refs);
        }

        async Task<string> PvReadText(JsonElement r)
        {
            var c = pcore;
            if (c == null)
                return Err("no preview is open", "not_open");
            string src = c.Source;
            long nav = pvNavSeq;
            PvUseBegin();
            try
            {
                string from = Ts(r, "ref");
                int id = from == null ? 0 : await PvTargetOf(c, from);
                var (text, refs) = await PvPageText(c, id, (int)Math.Clamp(Tn(r, "depth"), 0, 100), Tb(r, "boxes"));
                if (!PvAgentMayRead() || PvAgentLeaving || pcore?.Source != src || pvNavSeq != nav)
                    return Err("the page changed, read it again", "refused");
                PvRefsFrom(from == null ? refs : refs.Concat(pvRefsNav == pvNavSeq ? pvRefs.ToArray() : new int[0]));
                if (id > 0 && text.Length == 0)
                    text = "(no text was found in this part; read the page without naming a part)";
                int found = 0;
                string find = Ts(r, "find");
                if (find != null)
                {
                    var match = PreviewWords.Matcher(find);
                    if (match == null)
                        return Err("find: words, or a pattern like /sign (in|up)/i");
                    text = PreviewWords.FindIn(text, match, 2, (int)Math.Clamp(Tn(r, "max", 20), 1, 200), out found);
                    if (found == 0)
                        return Err("not on this page: " + PreviewRedact.Cap(find, 200));
                }
                return JsonSerializer.Serialize(
                    new
                    {
                        ok = true,
                        url = src,
                        mayAct = PvAgentMayAct,
                        website = pvWeb,
                        chars = text.Length,
                        found,
                        text,
                    }
                );
            }
            catch (ActFailed e)
            {
                return Err(e.Message);
            }
            finally
            {
                PvUseEnd();
            }
        }

        // Checks one thing on the page. What does not hold is a failed call, so that a script stops there.
        async Task<string> PvVerify(JsonElement r)
        {
            var c = pcore;
            if (c == null)
                return Err("no preview is open", "not_open");
            string what = Ts(r, "what"),
                text = Ts(r, "text") ?? "",
                src = c.Source,
                no = null;
            long nav = pvNavSeq;
            PvUseBegin();
            try
            {
                bool Has(string s)
                {
                    return s.Contains(text, StringComparison.OrdinalIgnoreCase);
                }
                switch (what)
                {
                    case "url":
                        no = Has(src) ? null : "the address is " + src;
                        break;
                    case "title":
                        no = Has(c.DocumentTitle) ? null : "the title is " + TextClean.Clean(c.DocumentTitle, 300);
                        break;
                    case "text":
                        no = Has((await PvPageText(c, 0, 0, false)).Text) ? null : "these words are not on the page";
                        break;
                    case "visible":
                    {
                        int id = await PvTargetOf(c, Ts(r, "ref"));
                        no =
                            PreviewInput.Middle(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = id })) != null
                                ? null
                                : "it is not visible";
                        break;
                    }
                    case "value":
                    {
                        var x = await PvAxOf(c, await PvTargetOf(c, Ts(r, "ref")));
                        string now =
                            x.Checked == "true" ? "on"
                            : x.Checked == "false" ? "off"
                            : x.Value;
                        no = now == text ? null : "it is \"" + TextClean.Clean(now, 300) + "\"";
                        break;
                    }
                    case "list":
                    {
                        string part = (await PvPageText(c, await PvTargetOf(c, Ts(r, "ref")), 0, false)).Text;
                        foreach (string x in Tl(r, "items", 100))
                            if (!part.Contains(x, StringComparison.OrdinalIgnoreCase))
                                no = no ?? "missing in it: " + TextClean.Clean(x, 200);
                        break;
                    }
                    default:
                        return Err("what: text, visible, value, list, url or title");
                }
            }
            catch (ActFailed e)
            {
                return Err(e.Message);
            }
            finally
            {
                PvUseEnd();
            }
            if (!PvAgentMayRead() || PvAgentLeaving || pcore?.Source != src || pvNavSeq != nav)
                return Err("the page changed, try again", "refused");
            return no == null ? JsonSerializer.Serialize(new { ok = true, url = src }) : Err("does not hold: " + no);
        }

        async Task<string> PvLocate(JsonElement r)
        {
            var c = pcore;
            if (c == null)
                return Err("no preview is open", "not_open");
            long nav = pvNavSeq;
            try
            {
                int id = await PvTargetOf(c, Ts(r, "ref"));
                var x = await PvAxOf(c, id);
                var (_, attributes) = await PvElement(c, id);
                if (pcore != c || pvNavSeq != nav || !PvAgentMayRead() || PvAgentLeaving)
                    return Err("the page changed, read it again", "refused");
                return JsonSerializer.Serialize(new { ok = true, locators = PreviewWords.Locators(x.Role, x.Name, attributes) });
            }
            catch (ActFailed e)
            {
                return Err(e.Message);
            }
        }

        // ---- Waiting ----

        async Task<string> PvWaitFor(JsonElement r, int ms)
        {
            string url = Ts(r, "url"),
                request = Ts(r, "request");
            var glob = PreviewWords.Glob(url ?? request);
            long end = Environment.TickCount64 + ms,
                quiet = 0;
            while (true)
            {
                if (pcore == null)
                    return Err("no preview is open", "not_open");
                if (!PvAgentAllowed || !PvAgentMayRead() && !pvLoadWatch.IsRunning)
                    return Err("the page changed to one that Claude may not read", "refused");
                bool there = false;
                string src = PvAgentMayRead() && !PvAgentLeaving ? pcore.Source : "";
                if (url != null)
                    there =
                        src.Length > 0
                        && !pvLoadWatch.IsRunning
                        && (src.Contains(url, StringComparison.OrdinalIgnoreCase) || glob.IsMatch(src));
                else if (request != null)
                    there = pvAll
                        .Since(pvAllFrom, 0, x => x.seq, x => x.agentOk)
                        .Exists(x => x.url.Contains(request, StringComparison.OrdinalIgnoreCase) || glob.IsMatch(x.url));
                else if (Tb(r, "idle"))
                {
                    if (PvRequestsRun || pvLoadWatch.IsRunning)
                        quiet = 0;
                    else if (quiet == 0)
                        quiet = Environment.TickCount64;
                    there = quiet > 0 && Environment.TickCount64 - quiet >= 500;
                }
                if (there)
                    return JsonSerializer.Serialize(new { ok = true, url = src });
                if (Environment.TickCount64 >= end)
                    return Tb(r, "just")
                        ? JsonSerializer.Serialize(new { ok = true, url = src })
                        : Err("not after " + ms / 1000.0 + " s", "timeout");
                await Task.Delay(100);
            }
        }

        // ---- Dialogs ----

        async Task<string> PvAnswerDialog(JsonElement r)
        {
            if (pcore == null || pvDialog == null)
                return Err("the page asks nothing now");
            string text = PreviewInput.Text(Ts(r, "text") ?? "");
            if (text == null)
                return Err("text has control characters or is longer than " + PreviewInput.MaxText);
            // "Delete this?" is the question of the page itself
            if (PvAsksFirst && Tb(r, "accept") && PreviewRisk.Kind(pvDialogSays) is string kind)
            {
                string ask = f.PvRiskGate(
                    Session,
                    "dialog|" + pvDialogSays + "|" + pcore.Source,
                    kind,
                    "OK: " + PreviewRisk.Label(pvDialogSays),
                    PvRiskSite()
                );
                if (ask != null)
                    return ask;
            }
            await PvCall(pcore, "Page.handleJavaScriptDialog", new { accept = Tb(r, "accept"), promptText = text });
            await Task.Delay(SettleMs);
            return JsonSerializer.Serialize(new { ok = true, dialog = pvDialog });
        }

        // ---- PDF ----

        async Task<string> PvPdf(bool landscape)
        {
            var c = pcore;
            if (c == null)
                return Err("no preview is open", "not_open");
            string src = c.Source;
            long nav = pvNavSeq;
            int hold0 = f.pvHoldGen;
            string file = PvNewFile("page", "pdf");
            PvUseBegin();
            try
            {
                bool ok = await PvPrint(c, file, landscape);
                if (ok && f.pvHoldGen == hold0 && PvAgentAllowed && PvAgentMayRead() && !PvAgentLeaving && pcore?.Source == src && pvNavSeq == nav)
                    return PvFileAnswer(file);
            }
            finally
            {
                PvUseEnd();
            }
            PvDrop(file);
            return Err("the page could not be saved, or it changed meanwhile");
        }

        static string PvNewFile(string name, string type)
        {
            PvCleanShots(false);
            PvCleanLater();
            return Path.Combine(PrivateFolder(PvShotsPath), name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "." + type);
        }

        static string PvFileAnswer(string file)
        {
            return JsonSerializer.Serialize(
                new
                {
                    ok = true,
                    path = file,
                    bytes = new FileInfo(file).Length,
                    deleteAfterMinutes = ShotMinutes,
                }
            );
        }

        static void PvDrop(string file)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception) { } // it goes with the next cleaning
        }

        // ---- Video ----

        PreviewVideo pvVideo;
        string pvVideoFile,
            pvVideoDone; // ended by itself, for the next "stop"
        bool pvVideoActions;
        byte[] pvVideoNext;
        Size pvVideoSize;
        long pvVideoCard;
        System.Windows.Forms.Timer pvVideoT;

        async Task<string> PvVideoCall(JsonElement r)
        {
            string what = Ts(r, "do");
            switch (what)
            {
                case "start":
                    if (pcore == null)
                        return Err("no preview is open", "not_open");
                    if (pvVideo != null)
                        return Err("a video or a GIF is being made already");
                    pvVideoSize = Size.Empty;
                    pvVideoActions = Tb(r, "actions");
                    pvVideoDone = null;
                    pvVideoNext = null;
                    pvGif = Tb(r, "gif") ? new List<(byte[], long)>() : null;
                    // the first picture says how large the video is
                    int hold0 = f.pvHoldGen;
                    var first = await PvShotPng(0, false, new ShotHow { Type = "jpeg" });
                    if (f.PvHeld(Session) || f.pvHoldGen != hold0 || !PvAgentAllowed || !PvAgentMayRead() || PvAgentLeaving)
                        return Err("the page changed, try again", "refused");
                    var size = PvSizeOf(first);
                    double k = Math.Min(1, 1280.0 / Math.Max(size.Width, size.Height));
                    pvVideoSize = new Size((int)(size.Width * k) & ~1, (int)(size.Height * k) & ~1);
                    pvVideoFile = PvNewFile("video", "avi");
                    pvVideo = new PreviewVideo(pvVideoFile, pvVideoSize.Width, pvVideoSize.Height, VideoFps);
                    PvUseBegin(); // a page that nobody looks at draws nothing
                    pvVideoNext = PvFit(first);
                    pvVideoT = new System.Windows.Forms.Timer { Interval = 1000 / VideoFps };
                    pvVideoT.Tick += (s, e) => PvVideoTick();
                    pvVideoT.Start();
                    await PvCall(
                        pcore,
                        "Page.startScreencast",
                        new
                        {
                            format = "jpeg",
                            quality = 75,
                            maxWidth = 1280,
                            maxHeight = 1280,
                        }
                    );
                    return Ok(pvGif != null ? new { ok = true, seconds = GifSeconds } : new { ok = true, minutes = VideoMinutes });
                case "chapter":
                    if (pvVideo == null)
                        return Err("no video is being made");
                    pvVideoNext = PvCard(TextClean.Clean(Ts(r, "text") ?? "", 200));
                    pvVideoCard = Environment.TickCount64 + CardMs;
                    await Task.Delay(CardMs);
                    return JsonSerializer.Serialize(new { ok = true });
                case "actions":
                    pvVideoActions = !Tb(r, "off");
                    return JsonSerializer.Serialize(new { ok = true });
                case "stop":
                    string file = PvVideoEnd() ?? pvVideoDone;
                    pvVideoDone = null;
                    if (file != null && pvGif != null)
                        file = await PvGifOf(file);
                    return file == null ? Err("no video is being made") : PvFileAnswer(file);
                default:
                    return Err("do: start, stop, chapter or actions");
            }
        }

        void PvVideoFrame(string json)
        {
            bool held = f.PvHeld(Session); // the user may type a password
            try
            {
                using (var d = JsonDocument.Parse(json))
                {
                    if (pcore != null)
                        _ = PvCall(pcore, "Page.screencastFrameAck", new { sessionId = Ji(d.RootElement, "sessionId") });
                    // a page that agents may not read does not get into the video
                    if (held || pvVideo == null || Environment.TickCount64 < pvVideoCard || !PvAgentAllowed || !PvAgentMayRead() || PvAgentLeaving)
                        return;
                    pvVideoNext = PvFit(Convert.FromBase64String(Js(d.RootElement, "data")));
                }
            }
            catch (Exception) { } // one picture less
        }

        void PvVideoTick()
        {
            if (pvVideo == null)
                return;
            if (pcore == null || !PvAgentAllowed || pvVideo.Full || pvVideo.Seconds >= VideoMinutes * 60)
            {
                pvVideoDone = PvVideoEnd();
                return;
            }
            pvVideo.Add(pvVideoNext);
            long now = Environment.TickCount64;
            if (
                pvGif != null
                && pvVideoNext != null
                && (pvGif.Count == 0 || now - pvGif[pvGif.Count - 1].At >= GifEveryMs && now - pvGif[0].At < GifSeconds * 1000)
            )
                pvGif.Add((pvVideoNext, now));
            pvVideoNext = null;
        }

        const int GifEveryMs = 200,
            GifSeconds = 60,
            GifWidth = 800;
        List<(byte[] Jpeg, long At)> pvGif; // the pictures, while a GIF is made

        // The video is only the way to it, so its file goes.
        async Task<string> PvGifOf(string video)
        {
            var all = pvGif;
            pvGif = null;
            PvDrop(video);
            if (all.Count == 0)
                return null;
            double k = Math.Min(1, GifWidth / (double)Math.Max(pvVideoSize.Width, pvVideoSize.Height));
            int w = Math.Max(1, (int)(pvVideoSize.Width * k)),
                h = Math.Max(1, (int)(pvVideoSize.Height * k));
            string file = PvNewFile("recording", "gif");
            IEnumerable<(byte[], int)> Pictures()
            {
                for (int i = 0; i < all.Count; i++)
                    yield return (PvPixels(all[i].Jpeg, w, h), i + 1 < all.Count ? (int)(all[i + 1].At - all[i].At) / 10 : 200);
            }
            await Task.Run(() =>
            {
                using (var to = new FileStream(file, FileMode.CreateNew))
                    PreviewGif.Write(to, w, h, Pictures());
            });
            return file;
        }

        // The finished file, or null when none was being made.
        string PvVideoEnd()
        {
            if (pvVideo == null)
                return null;
            pvVideoT?.Dispose();
            pvVideoT = null;
            var v = pvVideo;
            pvVideo = null;
            if (pcore != null)
                _ = pcore.CallDevToolsProtocolMethodAsync("Page.stopScreencast", "{}").ContinueWith(x => x.Exception);
            PvUseEnd();
            try
            {
                v.Add(pvVideoNext);
                v.Dispose();
                return pvVideoFile;
            }
            catch (Exception)
            {
                PvDrop(pvVideoFile);
                return null;
            }
        }

        // ---- A record of what the agent did: every step with its picture, in one file for a browser ----

        sealed class TraceStep
        {
            public string At,
                Call,
                Said,
                Url,
                Picture;
            public bool Ok;
            public long Ms;
        }

        List<TraceStep> pvTrace;
        long pvTraceCons,
            pvTraceNet;

        string PvTraceCall(string what)
        {
            if (what == "start")
            {
                pvTrace = new List<TraceStep>();
                pvTraceCons = pvCons.LastSeq;
                pvTraceNet = pvAll.LastSeq;
                return JsonSerializer.Serialize(new { ok = true, steps = MaxTraceSteps });
            }
            if (what != "stop")
                return Err("do: start or stop");
            if (pvTrace == null)
                return Err("no trace is being made");
            var b = new StringBuilder(
                "<!doctype html><meta charset=utf-8><meta http-equiv=Content-Security-Policy content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'\"><title>Chilli trace</title><style>body{font:14px system-ui,sans-serif;max-width:1100px;margin:24px auto;padding:0 16px;color:#222;background:#fff}section{border-top:1px solid #ddd;padding:12px 0}img{max-width:100%;border:1px solid #ddd}.bad{color:#b00020}small{color:#666}pre{white-space:pre-wrap;overflow-wrap:anywhere}</style><h1>Chilli trace</h1>"
            );
            string H(string s)
            {
                return WebUtility.HtmlEncode(s ?? "");
            }
            foreach (var x in pvTrace)
                b.Append("<section><h3")
                    .Append(x.Ok ? "" : " class=bad")
                    .Append('>')
                    .Append(H(x.Call))
                    .Append("</h3><p><small>")
                    .Append(H(x.At + " · " + x.Ms + " ms · " + x.Url))
                    .Append("</small></p>")
                    .Append(x.Said.Length > 0 ? "<p class=bad>" + H(x.Said) + "</p>" : "")
                    .Append(x.Picture == null ? "" : "<img alt=\"\" src=\"data:image/jpeg;base64," + x.Picture + "\">")
                    .Append("</section>");
            b.Append("<section><h2>Console</h2><pre>");
            foreach (var x in pvCons.Since(pvTraceCons, 0, x => x.seq, x => x.agentOk))
                b.Append(H(x.time + " " + x.level + " " + x.text)).Append('\n');
            b.Append("</pre><h2>Requests</h2><pre>");
            foreach (var x in pvAll.Since(pvTraceNet, 0, x => x.seq, x => x.agentOk))
                b.Append(
                        H(
                            x.time
                                + " "
                                + (x.error.Length > 0 ? x.error : x.status.ToString())
                                + " "
                                + x.method
                                + " "
                                + x.url
                                + " "
                                + x.ms
                                + " ms"
                        )
                    )
                    .Append('\n');
            b.Append("</pre></section>");
            pvTrace = null;
            string file = PvNewFile("trace", "html");
            File.WriteAllText(file, b.ToString());
            return PvFileAnswer(file);
        }

        // What was typed is not written down, only how much.
        static string PvTraceWords(string t, JsonElement r)
        {
            var b = new StringBuilder(t.Replace("preview.", ""));
            foreach (var x in r.EnumerateObject())
                if (x.Name != "t" && x.Name != "session")
                    b.Append(' ')
                        .Append(x.Name)
                        .Append('=')
                        .Append(
                            x.Value.ValueKind == JsonValueKind.True ? "yes"
                            : x.Value.ValueKind == JsonValueKind.Number ? x.Value.GetRawText()
                            : x.Name == "ref" || x.Name == "to" || x.Name == "do" || x.Name == "key" || x.Name == "what" || x.Name == "size"
                                ? PreviewRedact.Cap(x.Value.ToString(), 200)
                            : x.Name == "url" ? PreviewRedact.Url(x.Value.ToString())
                            : "(" + x.Value.ToString().Length + " characters)"
                        );
            return b.ToString();
        }

        async Task PvTraceStep(string t, JsonElement r, string res, long ms)
        {
            var list = pvTrace;
            if (list == null || t == "preview.trace" || list.Count >= MaxTraceSteps)
                return;
            var x = new TraceStep
            {
                At = Now(),
                Call = PvTraceWords(t, r),
                Ms = ms,
                Said = "",
                Url = "",
            };
            using (var d = JsonDocument.Parse(res))
            {
                x.Ok = Tb(d.RootElement, "ok");
                x.Said = Ts(d.RootElement, "error") ?? "";
            }
            list.Add(x);
            if (pcore == null || pvDialog != null || !PvAgentMayRead() || PvAgentLeaving || f.PvHeld(Session))
                return;
            string src = pcore.Source;
            long nav = pvNavSeq;
            try
            {
                string picture = Convert.ToBase64String(
                    await PvWithoutCursor(() => PvShotPng(0, false, new ShotHow { Type = "jpeg" }))
                );
                if (PvAgentAllowed && !f.PvHeld(Session) && PvAgentMayRead() && !PvAgentLeaving && pcore?.Source == src && pvNavSeq == nav)
                {
                    x.Picture = picture;
                    x.Url = PreviewRedact.Url(src);
                }
            }
            catch (Exception) { } // the step stays without a picture
        }

        // ---- The window: fill it, close the preview, ask the user to pick a part of the page ----

        public async Task<string> PvCloseAll()
        {
            if (f.pvPanes.Any(x => x.Key.Session == Session && !x.Value.PvAgentAllowed))
                return Err("One of the tabs is signed in, so only the owner closes it. Close yours: chilli-cli preview tab close N", "refused");
            return await PvAskWindow("closeAll");
        }

        async Task<string> PvAskWindow(string what, object more = null)
        {
            var a = await f.PvAskPage(
                Session,
                ask => new
                {
                    ev = "agentTab",
                    id = ask,
                    what,
                    on = more,
                }
            );
            if (a == null)
                return Err("the window did not answer", "window_busy");
            string why = Js(a.Value, "why");
            return why.Length > 0 ? Err(why) : JsonSerializer.Serialize(new { ok = true });
        }
    }
}
