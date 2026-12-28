using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;

// A click of an agent that is a real one for the page (isTrusted). The events are made here and given to this web view alone:
// no permission of the Mac is needed, the pointer of the user does not move, and nothing goes through the queue of the app.
// Only the left button, only in an incognito tab of an agent's own and only on a page of this Mac: a real click gives the page
// the rights of a click of the user. Everything else is made inside the page as before (app-mac/preview-page.js), also keys: what a page does not take
// of a real key, WebKit hands on to the app, where it would reach the terminal or a menu of Chilli.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int SeenTries = 50,
            SeenMs = 20,
            FocusQuietMs = 1000;

        bool pvRealDown, // the button of a real click is down
            pvDragging;
        string pvClickNote; // why the last click was not a real one, or what is not sure about it
        NSResponder pvHadKeyboard; // who has the keyboard while an agent works
        int pvEventNo;

        // While an agent works with the page, the keyboard stays where the user has it. A click of the user into the page
        // still gets it.
        bool PvKeepsKeyboard()
        {
            if (pv?.Window == null)
                return false;
            if (pvAgentUses == 0 && Environment.TickCount64 - pvInputAt > FocusQuietMs)
                return false;
            if (pvWantShow && (NSEvent.CurrentPressedMouseButtons & 1) != 0)
            {
                var at = pv.ConvertPointFromView(pv.Window.MouseLocationOutsideOfEventStream, null);
                if (pv.Bounds.Contains(at))
                    return false;
            }
            return true;
        }

        void PvRememberKeyboard()
        {
            var r = f.win.FirstResponder;
            if (r is NSView v && (pv == null || !v.IsDescendantOf(pv)))
                pvHadKeyboard = r;
        }

        // The view refused the keyboard; AppKit has given it to nobody by then.
        void PvGiveKeyboardBack()
        {
            f.BeginInvoke(
                new Action(() =>
                {
                    var had = pvHadKeyboard as NSView;
                    var to = had?.Window == f.win ? had : f.web;
                    if (f.win.FirstResponder != to)
                        f.win.MakeFirstResponder(to);
                })
            );
        }

        async Task<string> PvMouseEvent(CoreWebView2 c, string json, JsonElement a)
        {
            string type = Js(a, "type"),
                button = Js(a, "button");
            int mods = (int)Tn(a, "modifiers");
            PvRememberKeyboard();
            if (type == "mousePressed")
            {
                pvRealDown = false;
                // ctrl+click is the context menu of macOS
                bool here = PreviewUrl.RealClickMay(pvLab, pvWeb, pvAt, f.PvAllowHosts());
                if (here && !pvDragging && pvHeldButton == null && button == "left" && (mods & PreviewWords.Ctrl) == 0)
                {
                    long nav = pvNavSeq;
                    bool real;
                    using (var d = JsonDocument.Parse(await PvInPage(c, "realAt", json)))
                        real = Tb(d.RootElement, "real");
#if TESTDRIVE
                    await PvTestPause("slow-click");
#endif
                    // the page, the permission or a pick of the user may have changed while the page was asked
                    PvStillMay(c, nav);
                    if (real && pv.Window != null && PreviewUrl.RealClickMay(pvLab, pvWeb, pvAt, f.PvAllowHosts()))
                    {
                        pvClickNote = null;
                        pvRealDown = true;
                        PvSend(NSEventType.LeftMouseDown, a, mods);
                        return "{}";
                    }
                    pvClickNote =
                        "the click was made inside the page (isTrusted is false): a real one is made only on a button, a link, a text field or a box";
                }
                else if (!pvDragging && pvHeldButton == null && button == "left")
                    pvClickNote =
                        "the click was made inside the page (isTrusted is false)"
                        + (here ? "" : ": real clicks are only made on pages of this Mac");
            }
            else if (type == "mouseReleased" && pvRealDown)
            {
                pvRealDown = false;
                if (pcore != c || pv.Window == null)
                    return "{}";
                long nav = pvNavSeq;
                PvSend(NSEventType.LeftMouseUp, a, mods);
                await PvSeenByPage(c, nav);
                return "{}";
            }
            return await PvInPage(c, "Input.dispatchMouseEvent", json);
        }

        // x and y of the call count in the pixels of the page from its visible corner.
        void PvSend(NSEventType type, JsonElement a, int mods)
        {
            double z = pv.PageZoom,
                x = Tn(a, "x") * z,
                y = Tn(a, "y") * z;
            var at = pv.ConvertPointToView(new CGPoint(x, pv.IsFlipped ? y : pv.Bounds.Height - y), null);
            NSEventModifierMask held = 0;
            if ((mods & PreviewWords.Alt) != 0)
                held |= NSEventModifierMask.AlternateKeyMask;
            if ((mods & PreviewWords.Meta) != 0)
                held |= NSEventModifierMask.CommandKeyMask;
            if ((mods & PreviewWords.Shift) != 0)
                held |= NSEventModifierMask.ShiftKeyMask;
            var e = NSEvent.MouseEvent(
                type,
                at,
                held,
                NSProcessInfo.ProcessInfo.SystemUptime,
                pv.Window.WindowNumber,
                null,
                ++pvEventNo,
                (int)Tn(a, "clickCount"),
                type == NSEventType.LeftMouseDown ? 1 : 0
            );
            pvInputAt = Environment.TickCount64;
            if (type == NSEventType.LeftMouseDown)
                pv.MouseDown(e);
            else
                pv.MouseUp(e);
        }

        // WebKit takes the events one after the other and does not tell when; the answer waits until the page has the click.
        async Task PvSeenByPage(CoreWebView2 c, long nav)
        {
            try
            {
                for (int i = 0; i < SeenTries && pcore == c && pvNavSeq == nav && pvAsk == null; i++)
                {
                    using (var d = JsonDocument.Parse(await PvInPage(c, "realSeen", "{}")))
                        if (Tb(d.RootElement, "seen"))
                            return;
                    await Task.Delay(SeenMs);
                }
                if (pcore == c && pvNavSeq == nav && pvAsk == null)
                    pvClickNote = "the page did not report the click: check what it did (preview.text)";
            }
            catch (Exception e) when (e is InvalidOperationException || e is ActFailed) { } // the click led to another page
        }

#if TESTDRIVE
        // For the live test: a file of this name in the folder of the test holds a step back.
        static bool PvTestFile(string name)
        {
            return TestHidden
                && Environment.GetEnvironmentVariable("CHILLI_TEST_DRIVE") is string dir
                && File.Exists(Path.Combine(dir, name));
        }

        static async Task PvTestPause(string name)
        {
            if (PvTestFile(name))
                await Task.Delay(1500);
        }
#endif

        // For the answer of a call that clicked.
        partial void PvOnThisSystem(string call, JsonElement r, System.Collections.Generic.Dictionary<string, object> answer)
        {
            string note = pvClickNote;
            pvClickNote = null;
            if (note != null && pvLab && (call == "preview.click" || call == "preview.check" || call == "preview.mouse"))
                answer["note"] = note;
            if (call == "preview.emulate" && Ts(r, "locale") != null)
                answer["note"] =
                    "the language holds for the scripts of the page (navigator.language, Intl, toLocaleString). The server is still told the language of the Mac, and so are form fields like a date";
        }
    }
}
