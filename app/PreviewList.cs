using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;

// The previews of web pages, on both systems. Every session has its own, with one or more tabs; this file keeps the list, takes the messages of
// the page and puts hidden ones to sleep. One preview is a PreviewPane: app/PreviewPane.cs on Windows, app-mac/MacPreviewPane.cs
// on a Mac. What may be opened is decided in app/PreviewUrl.cs. Nothing here runs before the first preview is opened.
partial class MainForm
{
    const int PvSleepLookMs = 60000;

    readonly Dictionary<(int Session, int Tab), PreviewPane> pvPanes = new Dictionary<(int Session, int Tab), PreviewPane>();
    readonly Dictionary<int, int> pvFront = new Dictionary<int, int>(); // by session: the tab in front. The page gives the numbers, from 1
    int pvOnScreen; // the session whose preview the viewer shows, 0 for none
    bool pvMinHidden;
    string pvAllowText;
    List<string> pvAllow = new List<string>();
    readonly Dictionary<string, string> pvTrusted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // host:port to the SHA-256 of its certificate
    HashSet<string> pvKeys = new HashSet<string>(StringComparer.Ordinal);

    // address, new tab, close the tab: like in every browser they are not for the page
    static readonly HashSet<string> PvBarKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "ctrl+l",
        "ctrl+t",
        "ctrl+w",
        "cmd+l",
        "cmd+t",
        "cmd+w",
    };
    System.Windows.Forms.Timer pvSleepT;
    static readonly JsonSerializerOptions PvJson = new JsonSerializerOptions { IncludeFields = true };

    void PvPost(object o, int session = 0, int tab = 0)
    {
        var node = JsonSerializer.SerializeToNode(o, PvJson).AsObject();
        node["t"] = "preview";
        if (session > 0)
            node["sid"] = session;
        if (tab > 0)
            node["tab"] = tab;
        Post(node.ToJsonString());
    }

    List<string> PvAllowHosts()
    {
        if (!ReferenceEquals(pvAllowText, cfgText))
        {
            var raw = new List<object>();
            var e = Dig("preview.allowHosts");
            if (e.HasValue && e.Value.ValueKind == JsonValueKind.Array)
                foreach (var x in e.Value.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String)
                        raw.Add(x.GetString());
            pvAllow = PreviewUrl.CleanAllow(raw);
            pvAllowText = cfgText;
        }
        return pvAllow;
    }

    int PvTab(int session)
    {
        return pvFront.TryGetValue(session, out int tab) ? tab : 1;
    }

    // Without a tab it is the one in front, also for agents.
    PreviewPane PvPane(int session, int tab = 0)
    {
        return pvPanes.TryGetValue((session, tab > 0 ? tab : PvTab(session)), out var p) ? p : null;
    }

    // The page beside the session the user is in, otherwise the one they looked at last. Never an incognito tab of an agent.
    PreviewPane PvForReading(int session)
    {
        var open = pvPanes.Values.Where(p => p.MayBeRead).ToList();
        return open.FirstOrDefault(p => p.Session == session && p.Tab == PvTab(session))
            ?? open.Where(p => p.Tab == PvTab(p.Session)).OrderByDescending(p => p.SleepItem().Hidden ? p.SleepItem().HiddenAt : long.MaxValue).FirstOrDefault();
    }

    const int PageAnswersMs = 5000; // some pages are so busy that they never do

    // null = no page is open, or it has no text. TimeoutException = the page does not answer
    async Task<ChatFile> PvReadOpenPage(int session)
    {
        var pane = PvForReading(session);
        if (pane == null)
            return null;
        string script = await System.IO.File.ReadAllTextAsync(System.IO.Path.Combine(webDir, "page-text.js"));
        var (url, json) = await pane.PvReadPage(script).WaitAsync(TimeSpan.FromMilliseconds(PageAnswersMs));
        var page = await Task.Run(() => PreviewRead.From(json));
        return page?.File(url);
    }

    PreviewPane PvPaneOrNew(int session, int tab = 0)
    {
        if (tab <= 0)
            tab = PvTab(session);
        var p = PvPane(session, tab);
        if (p == null)
            pvPanes[(session, tab)] = p = new PreviewPane(this, session, tab);
        return p;
    }

    // Is something running at an address that a terminal printed? Only this computer is asked.
    async void PvAlive(string url, int session)
    {
        var chk = PreviewUrl.Check(url, PvAllowHosts());
        bool ok = chk.Ok && (!PreviewProbe.May(chk) || await PreviewProbe.Answers(chk.Host, chk.Port));
        PvPost(
            new
            {
                ev = "alive",
                url,
                ok,
            },
            session
        );
    }

    // ---- Messages from the page ----

    void OnPreview(JsonElement r)
    {
        string S(string key)
        {
            return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        int N(string key)
        {
            return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n > 0 ? n : 0;
        }
        int sid = N("sid"),
            tab = N("tab");
        string op = S("op");
        if (PvSystemOp(op, sid, r))
            return;
        switch (op)
        {
            case "keys":
                pvKeys = new HashSet<string>(StringComparer.Ordinal);
                if (r.TryGetProperty("list", out var kl) && kl.ValueKind == JsonValueKind.Array)
                    foreach (var k in kl.EnumerateArray())
                        if (k.ValueKind == JsonValueKind.String && pvKeys.Count < 200)
                            pvKeys.Add(k.GetString());
                return;
            case "external":
                // The page showed the address and the user clicked "Open in your browser".
                LaunchUrl(ExternalUrl.Safe(S("url")));
                return;
            case "status":
                if (PvPane(sid, tab) != null)
                    PvPane(sid, tab).PvState();
                else
                    PvIdleState(sid, tab);
                return;
            case "alive":
                PvAlive(S("url"), sid);
                return;
        }
        if (sid == 0)
            return;
        switch (op)
        {
            case "close": // one tab, or all of the session
            case "gone": // the session was closed
                PvRemove(sid, op == "close" ? tab : 0);
                if (op == "close" && N("front") > 0)
                    pvFront[sid] = N("front"); // else an agent would go on in a tab that is not there
                return;
            case "rect":
                if (!(r.TryGetProperty("away", out var away) && away.ValueKind == JsonValueKind.True))
                {
                    pvOnScreen = sid;
                    if (tab > 0)
                        pvFront[sid] = tab;
                }
                else if (pvOnScreen == sid)
                    pvOnScreen = 0;
                PvPane(sid, tab)?.OnPage(op, r);
                return;
            case "open":
            case "panel":
            case "importGo":
                PvPaneOrNew(sid, tab).OnPage(op, r);
                return;
            default:
                PvPane(sid, tab)?.OnPage(op, r);
                return;
        }
    }

    // tab 0 = all of them
    void PvRemove(int session, int tab)
    {
        if (tab == 0)
        {
            pvFront.Remove(session);
            if (pvOnScreen == session)
                pvOnScreen = 0;
        }
        var gone = pvPanes.Where(x => x.Key.Session == session && (tab == 0 || x.Key.Tab == tab)).ToList();
        if (gone.Count == 0)
            return;
        foreach (var x in gone)
        {
            pvPanes.Remove(x.Key);
            x.Value.PvClose();
            x.Value.Dispose();
        }
        if (!pvPanes.Values.Any(x => x.Awake))
            PvAllAsleep();
        PvTrimLater();
    }

    void PvTrimLater()
    {
        Task.Delay(1500)
            .ContinueWith(_ =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Program.Trim();
            });
    }

    // ---- Hidden previews give their memory back ----

    void PvSleepSome()
    {
        var awake = pvPanes.Values.Where(p => p.Awake).ToList();
        foreach (int i in PreviewSleep.TooMany(awake.Select((p, i) => p.SleepItem(i)).ToList()))
            awake[i].PvSleep();
        if (pvSleepT == null)
        {
            pvSleepT = new System.Windows.Forms.Timer { Interval = PvSleepLookMs };
            pvSleepT.Tick += async (s, e) =>
            {
                pvSleepT.Stop();
                foreach (var p in pvPanes.Values.ToArray())
                    if (p.Awake && PreviewSleep.LongHidden(p.SleepItem(), Environment.TickCount64))
                        await p.PvSleepIfNothingLost();
                PvSleepSome();
            };
        }
        // runs only while a hidden preview holds memory
        if (pvPanes.Values.Any(p => p.Awake && p.SleepItem().Hidden))
            pvSleepT.Start();
        else
            pvSleepT.Stop();
    }
}
