using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// "Fill from 1Password", while an agent has handed the page to the user. The user clicks it, 1Password asks them, and the
// sign-in goes into the page. No agent sees the page until the user clicks Done, and none is ever told a password.
partial class MainForm
{
    bool pvFillBusy;
    readonly HashSet<int> pvHoldEnding = new HashSet<int>(); // the user clicked Done, and a password is being taken out

    void PvFillTell(int session, string say, List<OnePassword.Entry> pick = null)
    {
        PvPost(
            new
            {
                ev = "agentFill",
                say,
                pick = pick?.Select(x => new { id = x.Id, name = x.User.Length > 0 ? x.User : x.Title }).ToArray(),
            },
            session
        );
    }

    // item: "" = look what fits, otherwise the entry that the user chose
    async void PvFill(int session, string item)
    {
        int gen = pvHoldGen;
        var pane = PvPane(session);
        if (pvFillBusy || pane == null || !pvHolds.TryGetValue(session, out var h) || h.ByUser || pvHoldEnding.Contains(session))
            return;
        pvFillBusy = true;
        try
        {
            string host = pane.PvFillHost(out long nav);
            if (host == null)
            {
                PvFillTell(session, "A sign-in is only filled into a website with a safe address (https).");
                return;
            }
            PvFillTell(session, "Asking 1Password…");
            var all = await Task.Run(() => OnePassword.For(host));
            if (all == null)
            {
                PvFillTell(session, "1Password did not answer. Unlock it, and turn on \"Integrate with 1Password CLI\" in its Settings > Developer.");
                return;
            }
            if (all.Count == 0)
            {
                PvFillTell(session, "1Password has no sign-in for " + host + ".");
                return;
            }
            var one = item.Length > 0 ? all.Find(x => x.Id == item) : all.Count == 1 ? all[0] : null;
            if (one == null)
            {
                PvFillTell(session, "Which sign-in for " + host + "?", all);
                return;
            }
            var got = await Task.Run(() => OnePassword.Get(one.Id));
            // the user can have clicked Done or opened another page while 1Password asked them
            if (pvHoldGen != gen || !PvHeld(session) || pvHoldEnding.Contains(session) || PvPane(session) != pane)
                return;
            PvFillTell(
                session,
                got == null
                    ? "1Password did not give this sign-in."
                    : await pane.PvFillIn(nav, host, got.Value.User, got.Value.Password)
            );
        }
        catch (Exception)
        {
            PvFillTell(session, "It could not be filled in. Type it yourself, please.");
        }
        finally
        {
            pvFillBusy = false;
        }
    }

    sealed partial class PreviewPane
    {
        static readonly AsyncLocal<int?> pvByUser = new AsyncLocal<int?>(); // a click of the user started this work, in this pause (pvHoldGen)

        const string PasswordField = "input[type=password]",
            UserField =
                "input[autocomplete~=username], input[type=email], input[autocomplete~=email], input[name*=user i], input[name*=login i], input[name*=email i], input[id*=user i], input[id*=login i], input[id*=email i]";

        // The website of the page now, or null when a password must not go there.
        public string PvFillHost(out long nav)
        {
            nav = pvNavSeq;
            return pcore != null
                && !pvLab
                && Uri.TryCreate(pcore.Source, UriKind.Absolute, out var u)
                && (
                    u.Scheme == "https"
#if TESTDRIVE
                    || Environment.GetEnvironmentVariable("CHILLI_TEST_RISK") == "1"
#endif
                )
                ? u.IdnHost
                : null;
        }

        public async Task<string> PvFillIn(long nav, string host, string user, string password)
        {
            var c = pcore;
            if (c == null || pvNavSeq != nav || PvFillHost(out _) != host)
                return "The page changed, so nothing was filled in. Click again.";
            pvByUser.Value = f.pvHoldGen;
            int filled = 0;
            pvFilling = true;
            PvUseBegin(); // the keyboard stays where the user has it
            try
            {
                foreach (var (css, text) in new[] { (UserField, user), (PasswordField, password) })
                {
                    if (text.Length == 0)
                        continue;
                    int id = 0;
                    foreach (int x in await PvSelect(c, css))
                        if (id == 0 && await PvIsSeen(c, x))
                            id = x;
                    if (id == 0)
                        continue;
                    if (css == PasswordField)
                    {
                        await PvRunOwn(c, "chilli-fill", LeaveNothing, "\"\"");
                        pvFilled.Add((id, nav));
                    }
                    if (await PvTypeInto(c, nav, id, text, false, false))
                        filled++;
                }
            }
            finally
            {
                pvFilling = false;
                PvUseEnd();
            }
            return filled > 0
                ? "Filled in. Sign in on the page, then click Done."
                : "No field for a sign-in was found on this page. Open the sign-in page and click again.";
        }

        // Going back can bring an old page as it was left, with the password in it
        const string LeaveNothing =
            "(() => { const all = [...document.querySelectorAll('input[type=password]')];"
            + " addEventListener('pagehide', () => { for (const x of all) x.value = ''; });"
            + " addEventListener('pageshow', e => { if (e.persisted) location.reload(); }); })();";

        readonly List<(int Id, long Nav)> pvFilled = new List<(int Id, long Nav)>(); // the fields that got a password
        bool pvFilling;

        public bool PvHasFilled => (pvFilled.Count > 0 || pvFilling) && pcore != null;

        // Before the agent sees the page again: "Show password" would tell it a password that is still in a field. Emptying the
        // field can fail without a sign, so a page that has it is loaded again.
        public async Task PvUnfill()
        {
            for (int i = 0; i < 100 && pvFilling; i++)
                await Task.Delay(50);
            var c = pcore;
            if (c == null)
                return;
            bool there = false;
            foreach (var (id, nav) in pvFilled)
                there |= pvNavSeq == nav || await PvIsThere(c, id);
            if (there)
                await PvStartAgain(c);
            pvFilled.Clear();
        }

        async Task<bool> PvIsThere(CoreWebView2 c, int id)
        {
            try
            {
                await PvCall(c, "DOM.describeNode", new { backendNodeId = id }).WaitAsync(TimeSpan.FromSeconds(4));
                return true;
            }
            catch (TimeoutException)
            {
                return true;
            }
            catch (Exception)
            {
                return false; // another page, and the field went with the old one
            }
        }

        // Until the new page is there: it counts once when it starts and once when it has come.
        async Task PvStartAgain(CoreWebView2 c)
        {
            long nav = pvNavSeq;
            c.Reload();
            for (int i = 0; i < 200 && pcore == c && pvNavSeq < nav + 2; i++)
                await Task.Delay(50);
            if (pcore == c && pvNavSeq < nav + 2)
                throw new TimeoutException();
        }
    }
}
