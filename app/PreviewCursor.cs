using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// What the user sees while an agent uses the page: a cursor that glides, clicks, grabs, types and scrolls
// (web/preview-cursor.js), and the steps in the bar below the page. Any agent gets it, because all use the same calls.
// Only for the eye: nothing here may stop or change what the agent does, and nothing runs when nobody looks at the page.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int CursorMs = 1300; // the longest that a movement may hold an action back
        static string pvCursorScript;
        double[] pvCursorAt; // the next page starts where the last one ended
        bool pvCursorOn = true;
        string pvColour = "";
        int pvCursorHides;

        // From the page of Chilli: the switch in the settings.
        void PvCursorFrom(JsonElement r)
        {
            bool on = !(r.TryGetProperty("cursor", out var v) && v.ValueKind == JsonValueKind.False);
            f.pvAskFirst = !(r.TryGetProperty("ask", out var a) && a.ValueKind == JsonValueKind.False);
            pvColour = PreviewSteps.Colour(Ts(r, "accent"));
            if (pvCursorOn && !on)
                _ = PvCursor(new { @do = "off" }, true);
            pvCursorOn = on;
        }

        bool PvCursorShows => pvCursorOn && (pvShown || pvVideo != null) && pcore != null && pvNavigated && pvDialog == null && pvFail.Length == 0;

        async Task PvCursor(object what, bool always = false)
        {
            if (!always && !PvCursorShows || pcore == null)
                return;
            try
            {
                var c = pcore;
                pvCursorScript = pvCursorScript ?? await File.ReadAllTextAsync(Path.Combine(f.webDir, "preview-cursor.js"));
                if (pcore != c)
                    return;
                var run = PvRunOwn(c, "chilli-cursor", pvCursorScript, "chilliCursor(" + JsonSerializer.Serialize(what) + ")");
                _ = run.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);
                await Task.WhenAny(run, Task.Delay(CursorMs), pvDialogCame.Task);
            }
            catch (Exception) { } // only for the eye
        }

        async Task PvCursorTo(double[] at, string kind, string say, int ms = 0)
        {
            var from = pvCursorAt;
            pvCursorAt = at;
            await PvCursor(
                new
                {
                    @do = "to",
                    x = at[0],
                    y = at[1],
                    from,
                    kind,
                    say,
                    ms,
                    who = "Chilli",
                    colour = pvColour,
                }
            );
        }

        // The user has the page now: nothing of an agent stays on it.
        public void PvCursorAway()
        {
            _ = PvCursor(new { @do = "off" }, true);
        }

        void PvCursorPress(int times)
        {
            _ = PvCursor(new { @do = "press", times });
        }

        void PvCursorScroll(double[] middle, double by)
        {
            _ = PvCursor(
                new
                {
                    @do = "scroll",
                    x = middle[0],
                    y = middle[1],
                    from = pvCursorAt,
                    by,
                    say = "Scrolling",
                    who = "Chilli",
                    colour = pvColour,
                }
            );
        }

        // The place of an element, after the cursor went there. The page can move meanwhile, so the place is asked for again.
        async Task<double[]> PvReach(CoreWebView2 c, long nav, int id, string kind, string say)
        {
            var at = await PvPlaceOf(c, id);
            if (!PvCursorShows)
                return at;
            await PvCursorTo(at, kind, say);
            PvStillMay(c, nav);
            return await PvPlaceOf(c, id);
        }

        // The same for a field or a dropdown, which is reached with the keyboard and may lie under something.
        async Task PvPoint(CoreWebView2 c, int id, string kind, string say)
        {
            if (!PvCursorShows)
                return;
            try
            {
                var at = PreviewInput.Middle(await PvCall(c, "DOM.getContentQuads", new { backendNodeId = id }));
                if (at != null)
                {
                    await PvCursorTo(at, kind, say);
                    PvCursorPress(1);
                }
            }
            catch (Exception) { } // only for the eye
        }

        // A picture, a PDF or a trace for the agent shows the page without the cursor.
        async Task<T> PvWithoutCursor<T>(Func<Task<T>> make)
        {
            bool hide = pvCursorAt != null || PvCursorShows;
            if (hide && pvCursorHides++ == 0)
                await PvCursor(new { @do = "hide" }, true);
            try
            {
                return await make();
            }
            finally
            {
                if (hide && --pvCursorHides == 0)
                    _ = PvCursor(new { @do = "show" }, true);
            }
        }

        // A picture that a pause came into is not kept.
        async Task<T> PvUnheld<T>(int gen, Task<T> work)
        {
            T made = await work;
            if (f.pvHoldGen != gen)
                throw new ActFailed(HeldText);
            return made;
        }

        // One line in the bar below the page. Never the words that are typed.
        void PvStepStarts(string t, JsonElement r)
        {
            string say = PreviewSteps.Say(t, r);
            if (say.Length == 0)
                return;
            PvPost(new { ev = "agentStep", say });
            pvStepShort = PreviewSteps.Short(t, r);
            pvStepAt = Environment.TickCount64;
            PvCursorWorks();
        }

        string pvStepShort = "";
        long pvStepAt = -StepMs;
        const int StepMs = 45000; // as long as the frame stays (web/preview-cursor.js)

        void PvCursorWorks()
        {
            if (PvCursorShows)
                _ = PvCursor(
                    new
                    {
                        @do = "work",
                        from = pvCursorAt,
                        say = pvStepShort,
                        who = "Chilli",
                        colour = pvColour,
                    }
                );
        }

        // A new page came: the cursor is drawn there too, and not only at the next click.
        void PvCursorNewPage()
        {
            if (Environment.TickCount64 - pvStepAt < StepMs && !f.PvHeld(Session))
                PvCursorWorks();
        }
    }
}
