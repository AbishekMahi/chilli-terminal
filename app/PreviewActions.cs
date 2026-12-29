using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// What an agent may do in the page of a preview when the user allowed it: click, type, press a key, scroll, hover, drag, choose. It is real input
// through the web view, like that of a mouse; no script runs in the page. Elements are named by the numbers that preview.text
// gave out, which end with the page, or by their words. More of it is in app/PreviewMore.cs, the switch in
// app/PreviewAgent.cs, the rules in app/PreviewInput.cs and app/PreviewWords.cs.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int InputMs = 5000, // a page that asks the user something holds the click back
            SettleMs = 400;
        readonly HashSet<int> pvRefs = new HashSet<int>(); // the elements of the last text of the page
        long pvRefsNav = -1;

        bool pvActing; // a call that clicks or types runs now

        class ActFailed : Exception
        {
            public ActFailed(string why)
                : base(why) { }
        }

        void PvRefsFrom(IEnumerable<int> refs)
        {
            pvRefs.Clear();
            pvRefs.UnionWith(refs);
            pvRefsNav = pvNavSeq;
        }

        // The user can take the permission back and the page can change while a call waits, so this is asked before every input.
        void PvStillMay(CoreWebView2 c, long nav)
        {
            if (pcore != c || pvNavSeq != nav || PvAgentLeaving || !PvAgentMayRead())
                throw new ActFailed("the page changed, read it again (preview.text)");
            if (!PvAgentMayAct)
                throw new ActFailed("clicking and typing was turned off");
            // the sign-in that the user lets Chilli fill in is only typed while they still have the page
            if (pvByUser.Value is int gen ? !f.PvHeld(Session) || f.pvHoldGen != gen : f.PvHeld(Session))
                throw new ActFailed(HeldText);
            if (pvPicking)
                throw new ActFailed("the user is picking a part of the page, try again in a moment");
        }

        PreviewInput.Key PvKeyOf(string name, out int mods)
        {
            var key = PreviewWords.Key(name, out mods);
            if (key == null)
                throw new ActFailed("no such key. Examples: enter, a, F2, ctrl+k, shift+tab, " + PreviewInput.KeyNames);
            if (PreviewWords.IsClipboard(key, mods | pvHeldMods))
                throw new ActFailed("the clipboard belongs to the user: use type to put text into the page, text or eval to read it");
            return key;
        }

        // The list that has the focus gets the entry with this number among those that are not off, and the page is told once.
        const string ChooseScript =
            """
            globalThis.chilliChoose = n => {
              let e = document.activeElement;
              while (e && e.shadowRoot && e.shadowRoot.activeElement) e = e.shadowRoot.activeElement;
              if (!e || e.tagName !== "SELECT" || e.multiple) return "keys";
              const x = [...e.options].filter(o => !o.disabled && !(o.parentElement.tagName === "OPTGROUP" && o.parentElement.disabled))[n];
              if (!x) return "no";
              if (x.selected) return "ok";
              x.selected = true;
              const took = e.selectedOptions[0] === x;
              for (const t of ["input", "change"]) e.dispatchEvent(new Event(t, { bubbles: true, composed: true }));
              return took ? "ok" : "no";
            };
            """;

        async Task<bool> PvChoose(CoreWebView2 c, long nav, int id, string entry)
        {
            var all = PreviewInput.Choices(
                await PvCall(
                    c,
                    "DOM.describeNode",
                    new
                    {
                        backendNodeId = id,
                        depth = -1,
                        pierce = false,
                    }
                )
            );
            PvStillMay(c, nav);
            if (all == null)
                throw new ActFailed("this is not a plain dropdown: click it, read the page again and click the entry");
            int down = PreviewInput.Steps(all, entry);
            if (down < 0 || down > MaxSteps)
                throw new ActFailed("no such entry, or it is off. Read the page (preview.text) for the entries");
            await PvCall(c, "DOM.scrollIntoViewIfNeeded", new { backendNodeId = id });
            await PvPoint(c, id, "arrow", "Choosing");
            PvStillMay(c, nav);
            await PvCall(c, "DOM.focus", new { backendNodeId = id });
            // in one go: a page that answers each step by building the list again would lose the rest of the way
            string done = await PvRunOwn(c, "chilli-choose", ChooseScript, "chilliChoose(" + down + ")");
            PvStillMay(c, nav);
            if (done == "\"no\"" || done == "no")
                throw new ActFailed("the page did not take this entry, read it again (preview.text)");
            if (done == "\"ok\"" || done == "ok")
                return true;
            // a list in a frame, which that script does not reach
            if (!await PvKeyPress(c, nav, PreviewInput.Find("home")))
                return false;
            for (; down > 0 && pvNavSeq == nav; down--)
                if (!await PvKeyPress(c, nav, PreviewInput.Find("down")))
                    return false;
            return true;
        }

        // slowly: key by key, for a field that reacts to each one
        async Task<bool> PvTypeInto(CoreWebView2 c, long nav, int id, string raw, bool append, bool slowly)
        {
            string text = PreviewInput.Text(raw);
            if (text == null)
                throw new ActFailed("text is missing, has control characters or is longer than " + PreviewInput.MaxText);
            PvStillMay(c, nav);
            await PvCall(c, "DOM.scrollIntoViewIfNeeded", new { backendNodeId = id });
            await PvPoint(c, id, "text", "Typing");
            PvStillMay(c, nav);
            await PvCall(c, "DOM.focus", new { backendNodeId = id });
            if (!append)
            {
                PvStillMay(c, nav);
                if (!await PvKeyPress(c, nav, PreviewWords.Key("ctrl+a", out _), "selectAll"))
                    return false;
                if (text.Length == 0)
                    return await PvKeyPress(c, nav, PreviewInput.Find("delete"));
            }
            if (slowly)
            {
                if (text.Length > MaxSlow)
                    throw new ActFailed("slowly: at most " + MaxSlow + " characters");
                foreach (char x in text)
                {
                    var key = x == '\n' ? PreviewInput.Find("enter") : PreviewWords.Key(x.ToString(), out _);
                    PvStillMay(c, nav);
                    if (key == null ? !await PvInput(c, "Input.insertText", new { text = x.ToString() }) : !await PvKeyPress(c, nav, key))
                        return false;
                }
                return true;
            }
            PvStillMay(c, nav);
            return await PvInput(c, "Input.insertText", new { text });
        }

        // An element by its number (e12), its words (button=Save, text=Save) or a selector (#save).
        async Task<int> PvTargetOf(CoreWebView2 c, string text)
        {
            var by = PreviewInput.Ref(text) > 0 ? null : PreviewWords.Find(text);
            if (by == null)
                return PvRefOf(text);
            long nav = pvNavSeq;
            var all = by.Css != null
                ? await PvSelect(c, by.Css)
                : PreviewAx.Named(PreviewAx.Nodes(await PvAxTree(c)), by.Role, by.Name).ConvertAll(x => x.Id);
            int found = all.Count;
            // a menu for phones often lies hidden behind the same words: the only one that is seen is meant
            if (found > 1 && found <= MaxAlike)
            {
                var seen = new List<int>();
                foreach (int x in all)
                    if (await PvIsSeen(c, x))
                        seen.Add(x);
                if (seen.Count > 0)
                    all = seen;
            }
            if (pcore != c || pvNavSeq != nav || PvAgentLeaving || !PvAgentMayRead())
                throw new ActFailed("the page changed, read it again (preview.text)");
            if (found == 0)
                throw new ActFailed("there is no such element: " + PreviewRedact.Cap(text, 200));
            if (all.Count == 1)
                return all[0];
            var few = all.GetRange(0, Math.Min(all.Count, MaxListed));
            PvRefsFrom(few.Concat(pvRefsNav == nav ? pvRefs.ToArray() : new int[0]));
            throw new ActFailed(
                all.Count + " elements fit \"" + PreviewRedact.Cap(text, 200) + "\", from the top: " + string.Join(", ", few.Select(x => "e" + x)) + (all.Count > few.Count ? " and more" : "") + ". Use one of these"
            );
        }

        const int MaxAlike = 20,
            MaxListed = 8;

        static async Task<bool> PvIsSeen(CoreWebView2 c, int id)
        {
            try
            {
                return PreviewInput.Middle(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = id })) != null;
            }
            catch (Exception)
            {
                return false; // nothing of it is drawn
            }
        }

        static async Task<List<int>> PvSelect(CoreWebView2 c, string css)
        {
            try
            {
                int root;
                using (var d = JsonDocument.Parse(await c.CallDevToolsProtocolMethodAsync("DOM.getDocument", "{\"depth\":0}")))
                    root = Ji(Jo(d.RootElement, "root"), "nodeId");
                var all = new List<int>();
                using (var d = JsonDocument.Parse(await PvCall(c, "DOM.querySelectorAll", new { nodeId = root, selector = css })))
                {
                    var list = Jo(d.RootElement, "nodeIds");
                    foreach (var x in list.EnumerateArray())
                        if (all.Count <= MaxAlike)
                            using (var one = JsonDocument.Parse(await PvCall(c, "DOM.describeNode", new { nodeId = x.GetInt32() })))
                                all.Add(Ji(Jo(one.RootElement, "node"), "backendNodeId"));
                }
                return all;
            }
            catch (Exception e) when (e is not ActFailed)
            {
                throw new ActFailed("this selector does not work: " + PreviewRedact.Cap(css, 200));
            }
        }

        int PvRefOf(string text)
        {
            int id = PreviewInput.Ref(text);
            if (id == 0)
                throw new ActFailed(
                    "name an element by its number from preview.text (e12), by its words (button=Save, text=Save) or by a selector (#save)"
                );
            if (pvRefsNav != pvNavSeq || !pvRefs.Contains(id))
                throw new ActFailed("this number is not of the page as it is now, read it again (preview.text)");
            return id;
        }

        // What a system adds to the answer of a call: what of it only works in part there (app-mac/MacPreviewInput.cs).
        partial void PvOnThisSystem(string call, JsonElement r, Dictionary<string, object> answer);

        async Task<string> PvAct(string t, JsonElement r)
        {
            string S(string k)
            {
                return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            }
            bool B(string k)
            {
                return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
            }
            var c = pcore;
            if (c == null)
                return Err("no preview is open", "not_open");
            long nav = pvNavSeq;
            string before = c.Source;
            bool waits = false;
            var more = new Dictionary<string, object>();
            pvPopup = 0;
            pvActing = true;
            PvUseBegin();
            try
            {
                pvRiskCall.Value = new RiskCall { Text = r.GetRawText(), Names = S("ref") != null };
                await PvRiskBefore(c, nav, t, r);
                // A click on a file field must not open a window of the system.
                await c.CallDevToolsProtocolMethodAsync("Page.setInterceptFileChooserDialog", "{\"enabled\":true}");
                switch (t)
                {
                    case "preview.click":
                    {
                        int mods = PreviewWords.Mods(S("mods"));
                        if (mods < 0)
                            throw new ActFailed("mods: shift, ctrl, alt or meta");
                        int id = pvRiskCall.Value.Target > 0 ? pvRiskCall.Value.Target : await PvTargetOf(c, S("ref"));
                        await PvShowAction(c, id);
                        var at = await PvReach(c, nav, id, "arrow", PreviewSteps.Short(t, r));
                        PvStillMay(c, nav);
                        string button = S("button") == "right" || S("button") == "middle" ? S("button") : "left";
                        waits = !await PvMouse(c, nav, at, button, B("triple") ? 3 : B("double") ? 2 : 1, mods);
                        break;
                    }
                    case "preview.hover":
                    {
                        var at = await PvReach(c, nav, await PvTargetOf(c, S("ref")), "arrow", "Pointing");
                        PvStillMay(c, nav);
                        waits = !await PvMouseSend(c, "mouseMoved", at, "none", 0, 0);
                        break;
                    }
                    case "preview.select":
                        waits = !await PvChoose(c, nav, await PvTargetOf(c, S("ref")), S("text"));
                        break;
                    case "preview.drag":
                        waits = !await PvDrag(c, nav, r, S("ref"), S("to"));
                        break;
                    case "preview.type":
                    {
                        int id = await PvTargetOf(c, S("ref"));
                        await PvShowAction(c, id);
                        waits = !await PvTypeInto(c, nav, id, S("text"), B("append"), B("slowly"));
                        if (B("enter"))
                        {
                            PvStillMay(c, nav);
                            waits |= !await PvKeyPress(c, nav, PreviewInput.Find("enter"));
                        }
                        break;
                    }
                    case "preview.key":
                    {
                        var key = PvKeyOf(S("key"), out int mods);
                        PvStillMay(c, nav);
                        waits = !await PvKeyPress(c, nav, key, null, mods | pvHeldMods);
                        break;
                    }
                    case "preview.scroll" when S("ref") != null:
                    {
                        int id = await PvTargetOf(c, S("ref"));
                        PvStillMay(c, nav);
                        await PvCall(c, "DOM.scrollIntoViewIfNeeded", new { backendNodeId = id });
                        var at = PreviewInput.Middle(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = id }));
                        if (at == null)
                            throw new ActFailed("this element is not visible");
                        await PvCursorTo(at, "scroll", "Scrolling");
                        break;
                    }
                    case "preview.scroll":
                    {
                        double by = r.TryGetProperty("by", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
                        if (by == 0 || !double.IsFinite(by))
                            throw new ActFailed("by is missing: pixels, negative for up");
                        PvStillMay(c, nav);
                        var middle = await PvMiddleOfPage(c);
                        PvStillMay(c, nav);
                        PvCursorScroll(middle, by);
                        waits = !await PvInput(
                            c,
                            "Input.dispatchMouseEvent",
                            new
                            {
                                type = "mouseWheel",
                                x = middle[0],
                                y = middle[1],
                                deltaX = 0,
                                deltaY = Math.Clamp(by, -PreviewInput.MaxScroll, PreviewInput.MaxScroll),
                            }
                        );
                        break;
                    }
                    default:
                        waits = !await PvMore(c, nav, t, r, more);
                        break;
                }
                // Time for the page to react, and for a page that it opens.
                await Task.Delay(SettleMs);
                if (pvLoadWatch.IsRunning)
                    await PvWaitNav(PvNavigateMs);
            }
            catch (RiskStop e)
            {
                return e.Answer;
            }
            catch (ActFailed e)
            {
                return Err(e.Message);
            }
            catch (Exception)
            {
                // the page went away or the element cannot take it
                return Err("it did not work, read the page again (preview.text)");
            }
            finally
            {
                pvActing = false;
                if (Array.IndexOf(CanDownload, t) >= 0)
                    pvActedAt = Environment.TickCount64;
                if (pcore == c)
                    try
                    {
                        await Task.WhenAny(
                            c.CallDevToolsProtocolMethodAsync("Page.setInterceptFileChooserDialog", "{\"enabled\":false}"),
                            Task.Delay(SettleMs)
                        );
                    }
                    catch { } // the page is just ending
                PvUseEnd();
            }
            bool readable = PvAgentMayRead() && !PvAgentLeaving;
            string url = readable ? pcore?.Source ?? "" : "(hidden: not readable by Claude)";
            more["ok"] = true;
            more["url"] = url;
            more["navigated"] = pvNavSeq != nav || pcore?.Source != before;
            more["waiting"] = waits; // the page did not take the input yet: it may be asking the user something
            if (pvDialog != null && readable)
                more["dialog"] = pvDialog;
            if (pvChooser > 0)
                more["chooser"] = true;
            if (pvPopup > 0)
                more["newTab"] = pvPopup;
            more["error"] = PvAgentError();
            PvOnThisSystem(t, r, more);
            return JsonSerializer.Serialize(more);
        }

        static Task<string> PvCall(CoreWebView2 c, string method, object args)
        {
            return c.CallDevToolsProtocolMethodAsync(method, JsonSerializer.Serialize(args));
        }

        // False when the page did not answer in time, also because it asks something (a dialog).
        async Task<bool> PvInput(CoreWebView2 c, string method, object args)
        {
            var call = PvCall(c, method, args);
            if (await Task.WhenAny(call, Task.Delay(InputMs), pvDialogCame.Task) != call && !call.IsCompleted)
            {
                _ = call.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return false;
            }
            await call;
            return true;
        }

        // Also makes sure that nothing else lies over the element.
        // A page that has just changed can have another thing at the place for a moment, so a covered element is tried again.
        static async Task<double[]> PvPlaceOf(CoreWebView2 c, int id)
        {
            for (int left = CoveredTries; ; left--)
                try
                {
                    return await PvPlaceNow(c, id);
                }
                catch (Covered) when (left > 0)
                {
                    await Task.Delay(CoveredMs);
                }
        }

        const int CoveredTries = 5,
            CoveredMs = 120;

        sealed class Covered : ActFailed
        {
            public Covered()
                : base("something else lies over this element, look at a screenshot") { }
        }

        static async Task<double[]> PvPlaceNow(CoreWebView2 c, int id)
        {
            try
            {
                await PvCall(c, "DOM.scrollIntoViewIfNeeded", new { backendNodeId = id });
                var at = PreviewInput.Middle(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = id }));
                if (at != null)
                {
                    if (!await PvIsOnTop(c, id, at))
                        throw new Covered();
                    return at;
                }
            }
            catch (Exception e) when (e is not ActFailed)
            {
                throw new ActFailed("this element is gone, read the page again (preview.text)");
            }
            throw new ActFailed("this element is not visible");
        }

        static async Task<bool> PvIsOnTop(CoreWebView2 c, int id, double[] at)
        {
            double left,
                top;
            using (var d = JsonDocument.Parse(await c.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}")))
            {
                var view = Jo(d.RootElement, "cssLayoutViewport");
                left = Ji(view, "pageX");
                top = Ji(view, "pageY");
            }
            int hit;
            // this call counts from the start of the page, not of the visible part
            string found = await PvCall(c, "DOM.getNodeForLocation", new { x = (int)(at[0] + left), y = (int)(at[1] + top) });
            using (var d = JsonDocument.Parse(found))
                hit = Ji(d.RootElement, "backendNodeId");
            return PreviewInput.Holds(
                await PvCall(
                    c,
                    "DOM.describeNode",
                    new
                    {
                        backendNodeId = id,
                        depth = -1,
                        pierce = true,
                    }
                ),
                hit
            );
        }

        static async Task<double[]> PvMiddleOfPage(CoreWebView2 c)
        {
            using (var d = JsonDocument.Parse(await c.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}")))
            {
                var view = Jo(d.RootElement, "cssLayoutViewport");
                return new[] { Ji(view, "clientWidth") / 2.0, Ji(view, "clientHeight") / 2.0 };
            }
        }

        const int MaxSteps = 500, // entries of a dropdown
            DragMoves = 10,
            DragMoveMs = 20,
            MaxSlow = 500;

        async Task<bool> PvMouseSend(CoreWebView2 c, string type, double[] at, string button, int buttons, int clickCount, int mods = 0)
        {
            if (type == "mousePressed" && button != "right" && clickCount <= 1)
                await PvRiskAt(c, pvNavSeq, at, null);
            return await PvInput(
                c,
                "Input.dispatchMouseEvent",
                new
                {
                    type,
                    x = at[0],
                    y = at[1],
                    button,
                    buttons,
                    clickCount,
                    modifiers = mods,
                }
            );
        }

        long pvRightClick = -NoMenuMs; // a page can hold the click back until long after the call
        const int NoMenuMs = 15000;

        static int PvButtons(string button)
        {
            return button == "right" ? 2
                : button == "middle" ? 4
                : 1;
        }

        async Task<bool> PvMouse(CoreWebView2 c, long nav, double[] at, string button = "left", int times = 1, int mods = 0)
        {
            mods |= pvHeldMods;
            PvStillMay(c, nav);
            if (!await PvMouseSend(c, "mouseMoved", at, "none", 0, 0, mods))
                return false;
            if (button == "right")
                pvRightClick = Environment.TickCount64;
            for (int n = 1; n <= times; n++)
            {
                if (n > 1 && pvNavSeq != nav)
                    return true; // the first click opened another page
                PvStillMay(c, nav);
                if (n == 1)
                    PvCursorPress(times);
                if (!await PvMouseSend(c, "mousePressed", at, button, PvButtons(button), n, mods))
                    return false;
                PvStillMay(c, nav);
                if (!await PvMouseSend(c, "mouseReleased", at, button, 0, n, mods))
                    return false;
            }
            return true;
        }

        // From one element to another ("to"), or by a number of pixels ("dx", "dy"). What a page lets go of is kept away from
        // Windows, which would take the real mouse of the user for it.
        async Task<bool> PvDrag(CoreWebView2 c, long nav, JsonElement r, string start, string to)
        {
            int from = await PvTargetOf(c, start);
            double N(string k)
            {
                return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
            }
            int target = to == null ? 0 : await PvTargetOf(c, to);
            if (target > 0)
                await PvPlaceOf(c, target);
            var a = await PvPlaceOf(c, from);
            if (PvCursorShows)
            {
                await PvCursorTo(a, "grab", "Dragging");
                a = await PvPlaceOf(c, from);
            }
            var b =
                target > 0
                    ? PreviewInput.Middle(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = target }))
                    : new[] { a[0] + N("dx"), a[1] + N("dy") };
            var middle = await PvMiddleOfPage(c);
            if (b == null || !(b[0] >= 0 && b[1] >= 0 && b[0] <= middle[0] * 2 && b[1] <= middle[1] * 2))
                throw new ActFailed("both places must be visible at the same time: make the page larger (preview size) or scroll");
            return await PvDragLine(c, nav, a, b);
        }

        async Task<bool> PvDragLine(CoreWebView2 c, long nav, double[] a, double[] b)
        {
            string held = null;
            void Held(object s, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
            {
                using (var d = JsonDocument.Parse(e.ParameterObjectAsJson))
                    held = d.RootElement.TryGetProperty("data", out var v) ? v.GetRawText() : null;
            }
            var on = c.GetDevToolsProtocolEventReceiver("Input.dragIntercepted");
            on.DevToolsProtocolEventReceived += Held;
            bool down = false;
            try
            {
                await PvCall(c, "Input.setInterceptDrags", new { enabled = true });
                PvStillMay(c, nav);
                if (!await PvMouseSend(c, "mouseMoved", a, "none", 0, 0))
                    return false;
                PvStillMay(c, nav);
                PvCursorPress(1);
                _ = PvCursorTo(b, "grab", "Dragging", DragMoves * DragMoveMs);
                down = true;
                if (!await PvMouseSend(c, "mousePressed", a, "left", 1, 1))
                    return false;
                for (int i = 1; i <= DragMoves && held == null; i++)
                {
                    PvStillMay(c, nav);
                    var at = new[] { a[0] + (b[0] - a[0]) * i / DragMoves, a[1] + (b[1] - a[1]) * i / DragMoves };
                    if (!await PvMouseSend(c, "mouseMoved", at, "left", 1, 0))
                        return false;
                    await Task.Delay(DragMoveMs);
                }
                if (held != null)
                    using (var d = JsonDocument.Parse(held))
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
                                        x = b[0],
                                        y = b[1],
                                        data = d.RootElement,
                                    }
                                )
                            )
                                return false;
                        }
                return true;
            }
            finally
            {
                on.DevToolsProtocolEventReceived -= Held;
                bool may = pvNavSeq == nav && PvAgentMayAct && PvAgentMayRead() && !PvAgentLeaving && !pvPicking;
                try
                {
                    // a drag that was cut short is let go outside the page, where it moves nothing
                    if (down && pcore == c)
                        await PvMouseSend(c, "mouseReleased", may ? b : new double[] { -1, -1 }, "left", 0, 1);
                }
                catch { } // the page is just ending
                try
                {
                    if (pcore == c)
                        await PvCall(c, "Input.setInterceptDrags", new { enabled = false });
                }
                catch { } // the page is just ending
            }
        }

        async Task<bool> PvKeyPress(CoreWebView2 c, long nav, PreviewInput.Key k, string command = null, int mods = 0)
        {
            if (command != null)
                mods |= PreviewWords.Ctrl;
            foreach (string type in new[] { "keyDown", "keyUp" })
            {
                if (type == "keyDown")
                    PvStillMay(c, nav);
                else if (pvNavSeq != nav)
                    return true; // the key opened another page
                if (!await PvKeySend(c, type, k, command, mods))
                    return false;
            }
            return true;
        }

        async Task<bool> PvKeySend(CoreWebView2 c, string type, PreviewInput.Key k, string command, int mods)
        {
            // a button takes Enter when it goes down and Space when it comes up
            if (k.Name == "Enter" || k.Name == " ")
                await PvRiskAt(c, pvNavSeq, null, k.Name != "Enter" ? "space" : (mods & 6) != 0 ? "ctrl-enter" : (mods & 8) != 0 ? "shift-enter" : "enter");
            return await PvInput(
                c,
                "Input.dispatchKeyEvent",
                new
                {
                    type = type == "keyDown" && k.Text.Length == 0 ? "rawKeyDown" : type,
                    key = k.Name,
                    code = k.Code,
                    windowsVirtualKeyCode = k.Vk,
                    text = type == "keyDown" ? k.Text : "",
                    modifiers = mods,
                    commands = command != null && type == "keyDown" ? new[] { command } : new string[0],
                }
            );
        }
    }
}
