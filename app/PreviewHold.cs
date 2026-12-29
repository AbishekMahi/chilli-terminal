using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

// Who has the page: the user can pause the agents of a session, and an agent can hand the page to the user for what only a
// person may do, such as a sign-in or a captcha. Meanwhile no agent of the session sees or uses the browser, because the
// user may type a password. Only the user gives it back. An agent that cannot wait closes the pages instead.
partial class MainForm
{
    const int MaxHoldText = 300;

    sealed class PvHold
    {
        public bool ByUser;
        public string Text = "";
        public bool Fill; // 1Password is there
    }

    readonly Dictionary<int, PvHold> pvHolds = new Dictionary<int, PvHold>();
    readonly Dictionary<int, bool> pvHoldSaid = new Dictionary<int, bool>(); // how the last one ended: did they do it?
    int pvHoldGen; // goes up with every pause, so that a call which began before one shows nothing after it

    const string HeldText =
        "The user has the page now, so agents wait. Go on when they are done: chilli-cli preview handover --wait";

    bool PvHeld(int session)
    {
        return pvHolds.ContainsKey(session);
    }

    object PvHoldNow(int session)
    {
        return pvHolds.TryGetValue(session, out var h) ? new { byUser = h.ByUser, text = h.Text, fill = h.Fill } : null;
    }

    void PvHoldPut(int session, PvHold h)
    {
        pvHoldGen++;
        pvHoldSaid.Remove(session);
        pvHolds[session] = h;
        foreach (var pane in pvPanes.Where(p => p.Key.Session == session).Select(p => p.Value).ToList())
            pane.PvCursorAway();
        PvHoldTell(session);
    }

    void PvHoldTell(int session)
    {
        PvPost(new { ev = "agentHold", hold = PvHoldNow(session) }, session);
    }

    // The buttons of the user. done: they did what the agent asked for.
    void PvHoldSet(int session, bool on, bool done)
    {
        if (session <= 0)
            return;
        if (on && !PvHeld(session))
            PvHoldPut(session, new PvHold { ByUser = true });
        else if (!on && PvHeld(session))
            PvHoldEnd(session, done);
    }

    async void PvHoldEnd(int session, bool done)
    {
        if (!pvHoldEnding.Add(session))
            return;
        try
        {
            // the sign-in can have opened another tab
            foreach (var pane in pvPanes.Where(p => p.Key.Session == session).Select(p => p.Value).ToList())
                if (pane.PvHasFilled)
                    await pane.PvUnfill();
        }
        catch (Exception)
        {
            PvFillTell(session, "The password could not be taken out of the page. Close the tab, then click Done.");
            return;
        }
        finally
        {
            pvHoldEnding.Remove(session);
        }
        if (!pvHolds.Remove(session))
            return;
        pvHoldSaid[session] = done;
        PvHoldTell(session);
    }

    void PvHoldForget(int session)
    {
        pvHolds.Remove(session);
        pvHoldSaid.Remove(session);
        pvSteps.Remove(session);
        PvRiskForget(session);
    }

    // Answers at once; chilli-cli asks again until the user is done, so that nobody else waits.
    async Task<string> PvHandover(JsonElement r, int id, bool lab)
    {
        bool B(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        }
        pvHolds.TryGetValue(id, out var h);
        if (B("end"))
        {
            if (h != null && h.ByUser)
                return Err("The user paused it, so only they let you go on.", "paused");
            if (h != null)
            {
                // what they typed so far goes with the pages
                string closed = await PvPane(id).PvCloseAll();
                if (!closed.StartsWith("{\"ok\":true"))
                    return closed;
                PvHoldForget(id);
                PvHoldTell(id);
            }
        }
        else if (h == null && !B("wait"))
        {
            if (lab)
                return Err(
                    "Hand over an ordinary tab: in your incognito tab scripts of yours can run, so the user must not type a password there.",
                    "refused"
                );
            string text = TextClean
                .Clean(r.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : "", MaxHoldText)
                .Trim();
            if (text.Length == 0)
                return Err("say what the user should do, for example: preview handover \"Please sign in\"");
            PvHoldPut(id, new PvHold { Text = text, Fill = OnePassword.Installed });
        }
        return JsonSerializer.Serialize(
            new
            {
                ok = true,
                done = !PvHeld(id) && pvHoldSaid.TryGetValue(id, out bool said) && said,
                waiting = PvHeld(id),
            }
        );
    }
}
