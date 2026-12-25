using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// What an agent may do in the page of a preview when the user allowed it: click, type, press a key, scroll. It is real input
// through the web view, like that of a mouse; no script runs in the page. Elements are named by the numbers that preview.text
// gave out, and those end with the page. The switch is in app/PreviewAgent.cs, the rules in app/PreviewInput.cs.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int InputMs = 5000, // a page that asks the user something holds the click back
            SettleMs = 400;
        readonly HashSet<int> pvRefs = new HashSet<int>(); // the elements of the last text of the page
        long pvRefsNav = -1;

        bool pvActing; // a call that clicks or types runs now

        sealed class ActFailed : Exception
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
            if (pvPicking)
                throw new ActFailed("the user is picking a part of the page, try again in a moment");
        }

        int PvRefOf(string text)
        {
            int id = PreviewInput.Ref(text);
            if (id == 0)
                throw new ActFailed("name an element by its number from preview.text, for example e12");
            if (pvRefsNav != pvNavSeq || !pvRefs.Contains(id))
                throw new ActFailed("this number is not of the page as it is now, read it again (preview.text)");
            return id;
        }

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
            pvActing = true;
            PvUseBegin();
            try
            {
                // A click on a file field must not open a window of the system.
                await c.CallDevToolsProtocolMethodAsync("Page.setInterceptFileChooserDialog", "{\"enabled\":true}");
                switch (t)
                {
                    case "preview.click":
                    {
                        var at = await PvPlaceOf(c, PvRefOf(S("ref")));
                        PvStillMay(c, nav);
                        waits = !await PvMouse(c, nav, at);
                        break;
                    }
                    case "preview.type":
                    {
                        string text = PreviewInput.Text(S("text"));
                        if (text == null)
                            throw new ActFailed("text is missing, has control characters or is longer than " + PreviewInput.MaxText);
                        int id = PvRefOf(S("ref"));
                        PvStillMay(c, nav);
                        await PvCall(c, "DOM.scrollIntoViewIfNeeded", new { backendNodeId = id });
                        await PvCall(c, "DOM.focus", new { backendNodeId = id });
                        if (!B("append"))
                        {
                            PvStillMay(c, nav);
                            waits |= !await PvKeyPress(
                                c,
                                nav,
                                new PreviewInput.Key
                                {
                                    Name = "a",
                                    Code = "KeyA",
                                    Vk = 65,
                                },
                                "selectAll"
                            );
                        }
                        PvStillMay(c, nav);
                        waits |= !await PvInput(c, "Input.insertText", new { text });
                        if (B("enter"))
                        {
                            PvStillMay(c, nav);
                            waits |= !await PvKeyPress(c, nav, PreviewInput.Find("enter"));
                        }
                        break;
                    }
                    case "preview.key":
                    {
                        var key = PreviewInput.Find(S("key"));
                        if (key == null)
                            throw new ActFailed("key must be one of: " + PreviewInput.KeyNames);
                        PvStillMay(c, nav);
                        waits = !await PvKeyPress(c, nav, key);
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
                }
                // Time for the page to react, and for a page that it opens.
                await Task.Delay(SettleMs);
                if (pvLoadWatch.IsRunning)
                    await PvWaitNav(PvNavigateMs);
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
                if (pcore == c)
                    try
                    {
                        await c.CallDevToolsProtocolMethodAsync("Page.setInterceptFileChooserDialog", "{\"enabled\":false}");
                    }
                    catch { } // the page is just ending
                PvUseEnd();
            }
            bool readable = PvAgentMayRead() && !PvAgentLeaving;
            string url = readable ? pcore?.Source ?? "" : "(hidden: not readable by Claude)";
            return JsonSerializer.Serialize(
                new
                {
                    ok = true,
                    url,
                    navigated = pvNavSeq != nav || pcore?.Source != before,
                    waiting = waits, // the page did not take the input yet: it may be asking the user something
                    error = PvAgentError(),
                }
            );
        }

        static Task<string> PvCall(CoreWebView2 c, string method, object args)
        {
            return c.CallDevToolsProtocolMethodAsync(method, JsonSerializer.Serialize(args));
        }

        // False when the page did not answer in time.
        static async Task<bool> PvInput(CoreWebView2 c, string method, object args)
        {
            var call = PvCall(c, method, args);
            if (await Task.WhenAny(call, Task.Delay(InputMs)) != call)
            {
                _ = call.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return false;
            }
            await call;
            return true;
        }

        // Also makes sure that nothing else lies over the element.
        static async Task<double[]> PvPlaceOf(CoreWebView2 c, int id)
        {
            try
            {
                await PvCall(c, "DOM.scrollIntoViewIfNeeded", new { backendNodeId = id });
                var at = PreviewInput.Middle(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = id }));
                if (at != null)
                {
                    if (!await PvIsOnTop(c, id, at))
                        throw new ActFailed("something else lies over this element, look at a screenshot");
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

        async Task<bool> PvMouse(CoreWebView2 c, long nav, double[] at)
        {
            foreach (var (type, buttons) in new[] { ("mouseMoved", 0), ("mousePressed", 1), ("mouseReleased", 0) })
            {
                PvStillMay(c, nav);
                if (
                    !await PvInput(
                        c,
                        "Input.dispatchMouseEvent",
                        new
                        {
                            type,
                            x = at[0],
                            y = at[1],
                            button = type == "mouseMoved" ? "none" : "left",
                            buttons,
                            clickCount = type == "mouseMoved" ? 0 : 1,
                        }
                    )
                )
                    return false;
            }
            return true;
        }

        async Task<bool> PvKeyPress(CoreWebView2 c, long nav, PreviewInput.Key k, string command = null)
        {
            const int control = 2;
            foreach (string type in new[] { "keyDown", "keyUp" })
            {
                if (type == "keyDown")
                    PvStillMay(c, nav);
                else if (pvNavSeq != nav)
                    return true; // the key opened another page
                if (
                    !await PvInput(
                        c,
                        "Input.dispatchKeyEvent",
                        new
                        {
                            type = type == "keyDown" && k.Text.Length == 0 ? "rawKeyDown" : type,
                            key = k.Name,
                            code = k.Code,
                            windowsVirtualKeyCode = k.Vk,
                            text = type == "keyDown" ? k.Text : "",
                            modifiers = command != null ? control : 0,
                            commands = command != null && type == "keyDown" ? new[] { command } : new string[0],
                        }
                    )
                )
                    return false;
            }
            return true;
        }
    }
}
