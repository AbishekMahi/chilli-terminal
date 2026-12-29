using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// Before an agent buys, deletes, sends or gives access on a website, the user is asked. It goes by the words on the button, so
// it helps against mistakes of an agent; it is no lock against a page that hides what a button does. Pages of this computer and
// the incognito tabs of agents, where nobody is signed in, are not asked about.
partial class MainForm
{
    const int RiskYesMs = 120000, // a yes counts for the next try of the same thing
        RiskNoMs = 60000,
        MaxRiskSites = 200;

    sealed class PvRiskAsk
    {
        public int Id;
        public string Call,
            Same,
            Text,
            Site;
        public bool Yes;
        public long At;
    }

    readonly Dictionary<int, PvRiskAsk> pvRisks = new Dictionary<int, PvRiskAsk>(); // the last question of a session
    readonly HashSet<string> pvRiskSites = new HashSet<string>(); // session and website where the user allowed all, until Chilli ends
    readonly Dictionary<string, long> pvRiskNos = new Dictionary<string, long>(); // what the user said no to, and when
    int pvRiskId;
    bool pvAskFirst = true; // Settings > Preview, from the page of Chilli

    object PvRiskNow(int session)
    {
        return pvRisks.TryGetValue(session, out var q) && !q.Yes
            ? new
            {
                id = q.Id,
                text = q.Text,
                site = q.Site,
            }
            : null;
    }

    void PvRiskTell(int session)
    {
        PvPost(new { ev = "agentRisk", risk = PvRiskNow(session) }, session);
    }

    // The buttons of the user. An answer to an older question does not count.
    void PvRiskAnswer(int session, int id, string what)
    {
        if (!pvRisks.TryGetValue(session, out var q) || q.Id != id || q.Yes)
            return;
        q.At = Environment.TickCount64;
        q.Yes = what == "yes" || what == "site";
        if (!q.Yes)
        {
            pvRisks.Remove(session);
            if (pvRiskNos.Count >= MaxRiskSites)
                pvRiskNos.Clear();
            pvRiskNos[q.Same] = q.At;
        }
        if (what == "site" && pvRiskSites.Count < MaxRiskSites)
            pvRiskSites.Add(session + "|" + q.Site);
        PvRiskTell(session);
    }

    void PvRiskForget(int session)
    {
        pvRisks.Remove(session);
        pvRiskSites.RemoveWhere(x => x.StartsWith(session + "|", StringComparison.Ordinal));
    }

    // Null = go on. Otherwise the answer for the agent; chilli-cli asks again until the user has decided.
    // call: everything of the call and where it goes, so that a yes counts for exactly this one
    string PvRiskGate(int session, string call, string kind, string label, string site)
    {
        if (pvRiskSites.Contains(session + "|" + site))
            return null;
        string same = session + "|" + kind + "|" + label + "|" + site;
        long now = Environment.TickCount64;
        if (pvRiskNos.TryGetValue(same, out long no) && now - no < RiskNoMs)
            return Err("The user said no to this. Do not try it another way; go on without it, or ask them and try again in a minute.", "denied");
        if (!pvRisks.TryGetValue(session, out var q) || q.Call != call || q.Same != same || q.Yes && now - q.At > RiskYesMs)
        {
            pvRisks[session] = new PvRiskAsk
            {
                Id = ++pvRiskId,
                Call = call,
                Same = same,
                Text = PreviewRisk.Says(kind, label, site),
                Site = site,
            };
            PvRiskTell(session);
        }
        else if (q.Yes)
        {
            pvRisks.Remove(session);
            return null;
        }
        return Err(
            "The user is asked first, because this can cost money, delete, send or give access. Run the same command again to wait for the answer.",
            "confirm"
        );
    }

    sealed partial class PreviewPane
    {
        static string pvRiskScript;

        sealed class RiskStop : Exception
        {
            public string Answer;
        }

        // One call of an agent. Passed: what the user said yes to. Target, Name: the element of a click, looked up once, so
        // that the one that was judged is the one that is clicked.
        sealed class RiskCall
        {
            public string Text,
                Passed,
                Name = "";
            public int Target;
            public bool Names; // the call says which element; keys and places go wherever the page is now
        }

        readonly AsyncLocal<RiskCall> pvRiskCall = new AsyncLocal<RiskCall>();

        // Only websites: the user tests their own pages here, and clicks there have to be quick.
        bool PvAsksFirst =>
            f.pvAskFirst
            && !pvLab
            && (
                pvWeb
#if TESTDRIVE
                || Environment.GetEnvironmentVariable("CHILLI_TEST_RISK") == "1"
#endif
            );

        string PvRiskSite()
        {
            return Uri.TryCreate(pcore?.Source, UriKind.Absolute, out var u) && u.IdnHost.Length > 0 ? u.IdnHost : "this page";
        }

        // Asked before anything happens, so that a text is not typed twice. What it misses is asked at the press itself.
        async Task PvRiskBefore(CoreWebView2 c, long nav, string t, JsonElement r)
        {
            if (!PvAsksFirst)
                return;
            if (t == "preview.click" && Ts(r, "button") != "right")
            {
                int id = await PvTargetOf(c, Ts(r, "ref"));
                pvRiskCall.Value.Target = id;
                pvRiskCall.Value.Name = (await PvAxOf(c, id)).Name ?? "";
                await PvRiskAt(c, nav, await PvPlaceOf(c, id), null);
            }
            else if (t == "preview.type" && Tb(r, "enter"))
                await PvRiskAt(c, nav, await PvPlaceOf(c, await PvTargetOf(c, Ts(r, "ref"))), "enter");
        }

        // Every left press and every Enter and Space of an agent comes through here. at = null: where the keyboard is
        async Task PvRiskAt(CoreWebView2 c, long nav, double[] at, string key)
        {
            var call = pvRiskCall.Value;
            if (call == null || !PvAsksFirst)
                return;
            string name = call.Name,
                json = null;
            try
            {
                pvRiskScript = pvRiskScript ?? await File.ReadAllTextAsync(Path.Combine(f.webDir, "preview-risk.js"));
                json = await PvRunOwn(
                        c,
                        "chilli-risk",
                        pvRiskScript,
                        "chilliRisk(" + JsonSerializer.Serialize(at) + "," + JsonSerializer.Serialize(key) + ")"
                    )
                    .WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (Exception) { } // then the user is asked, unless the element has a name
            PvStillMay(c, nav);
            var x = PreviewRisk.Read(json);
            string kind =
                PreviewRisk.Kind(x.Label, x.Link, x.Tick)
                ?? PreviewRisk.Kind(name, x.Link, x.Tick)
                ?? (
                    x.Sends ? "send"
                    : x.Card || x.Pays ? "pay"
                    : name.Length > 0 ? null
                    : x.Frame ? "frame"
                    : !x.Good ? "unknown"
                    : null
                );
            if (kind == null || kind == call.Passed)
                return;
            string label = x.Label.Length > 0 ? x.Label : PreviewRisk.Label(name),
                answer = f.PvRiskGate(Session, call.Text + "|" + c.Source + (call.Names ? "" : "|" + nav + "|" + x.Id), kind, label, PvRiskSite());
            if (answer != null)
                throw new RiskStop { Answer = answer };
            call.Passed = kind;
        }
    }
}
