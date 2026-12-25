using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;

// The previews of local web pages, on both systems. Every session has its own; this file keeps the list, takes the messages of
// the page and puts hidden ones to sleep. One preview is a PreviewPane: app/PreviewPane.cs on Windows, app-mac/MacPreviewPane.cs
// on a Mac. What may be opened is decided in app/PreviewUrl.cs. Nothing here runs before the first preview is opened.
partial class MainForm
{
    const int PvSleepLookMs = 60000;

    readonly Dictionary<int, PreviewPane> pvPanes = new Dictionary<int, PreviewPane>(); // by session
    int pvOnScreen; // the session whose preview the viewer shows, 0 for none
    bool pvMinHidden;
    string pvAllowText;
    List<string> pvAllow = new List<string>();
    readonly Dictionary<string, string> pvTrusted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // host:port to the SHA-256 of its certificate
    HashSet<string> pvKeys = new HashSet<string>(StringComparer.Ordinal);
    System.Windows.Forms.Timer pvSleepT;
    static readonly JsonSerializerOptions PvJson = new JsonSerializerOptions { IncludeFields = true };

    void PvPost(object o, int session = 0)
    {
        var node = JsonSerializer.SerializeToNode(o, PvJson).AsObject();
        node["t"] = "preview";
        if (session > 0)
            node["sid"] = session;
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

    PreviewPane PvPane(int session)
    {
        return pvPanes.TryGetValue(session, out var p) ? p : null;
    }

    PreviewPane PvPaneOrNew(int session)
    {
        var p = PvPane(session);
        if (p == null)
            pvPanes[session] = p = new PreviewPane(this, session);
        return p;
    }

    // ---- Messages from the page ----

    void OnPreview(JsonElement r)
    {
        string S(string key)
        {
            return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        int sid = r.TryGetProperty("sid", out var sv) && sv.ValueKind == JsonValueKind.Number && sv.TryGetInt32(out int n) && n > 0 ? n : 0;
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
                if (PvPane(sid) != null)
                    PvPane(sid).PvState();
                else
                    PvIdleState(sid);
                return;
        }
        if (sid == 0)
            return;
        switch (op)
        {
            case "close":
            case "gone": // the session was closed
                PvRemove(sid);
                return;
            case "rect":
                if (!(r.TryGetProperty("away", out var away) && away.ValueKind == JsonValueKind.True))
                    pvOnScreen = sid;
                else if (pvOnScreen == sid)
                    pvOnScreen = 0;
                PvPane(sid)?.OnPage(op, r);
                return;
            case "open":
            case "panel":
            case "importGo":
                PvPaneOrNew(sid).OnPage(op, r);
                return;
            default:
                PvPane(sid)?.OnPage(op, r);
                return;
        }
    }

    void PvRemove(int session)
    {
        var p = PvPane(session);
        if (p == null)
            return;
        pvPanes.Remove(session);
        if (pvOnScreen == session)
            pvOnScreen = 0;
        p.PvClose();
        p.Dispose();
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
        var awake = pvPanes.Values.Where(p => p.Awake).Select(p => p.SleepItem()).ToList();
        foreach (int id in PreviewSleep.TooMany(awake))
            PvPane(id)?.PvSleep();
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
