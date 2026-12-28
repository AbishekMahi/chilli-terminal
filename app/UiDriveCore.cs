using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

// What an agent may do inside other sessions, without window code (that is app/UiDrive.cs). See docs/UI-AGENT-API.txt.
//   type    {session, text?, keys?[], enter?}      switch agent.uiType
//   prompt  {session}                              switch agent.uiAnswer or agent.uiRead, because it shows the question
//   answer  {session, choice, promptHash}          switches agent.uiAnswer and agent.uiType
//   read    {session, lines?}                      switch agent.uiRead
//   wait    {session, until?, timeout?}            no switch of its own; it says busy, asking, idle or ended
//   new     {kind, cwd, name?, message?}           a message needs agent.uiType
// All of them need the control switch (agent.uiControl) too. The switches are read again for every call.
static class UiDrive
{
    public static readonly string[] Ops =
    {
        "type",
        "prompt",
        "answer",
        "read",
        "wait",
        "new",
        "watch",
        "watcher-info",
        "watcher-done",
        "tasks",
        "task-add",
        "task-set",
        UiSuggest.Launcher,
        UiSuggest.WatcherForm,
    };
    public static readonly string[] KeyNames = { "Enter", "Tab", "Up", "Down", "Left", "Right", "Esc", "Ctrl+C" };
    public const int MaxText = 4096,
        MaxKeys = 8,
        MaxReadLines = 200,
        DefReadLines = 60,
        MaxWaitS = 120,
        DefWaitS = 60,
        MaxMadeLive = 12,
        MaxMessage = 4096;
    public const int TypePerMinute = 10,
        TypePerHour = 60,
        AnswerPerHour = 20,
        ReadPerHour = 120,
        PromptPerMinute = 60,
        WaitPerMinute = 60,
        MaxWaits = 2,
        WaitPollMs = 250;

    public static bool Is(string op)
    {
        return Array.IndexOf(Ops, op) >= 0;
    }

    // Text from an agent with control or invisible characters is refused, never cleaned in silence. A carriage return is
    // refused too: Enter is a field of its own, once, at the end.
    public static string TextProblem(string s)
    {
        if (s == null)
            return "\"text\" must be text";
        if (Encoding.UTF8.GetByteCount(s) > MaxText)
            return "\"text\" is longer than " + MaxText + " bytes";
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\n' || c == '\t')
                continue;
            if (c < 0x20 || (c >= 0x7f && c <= 0x9f))
                return "\"text\" contains a control character (use \"keys\" for Enter, Esc, arrows, Ctrl+C)";
            if (TextClean.IsInvisible(c))
                return "\"text\" contains invisible or bidi characters";
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    i++;
                    continue;
                }
                return "\"text\" contains a broken character";
            }
            if (char.IsLowSurrogate(c))
                return "\"text\" contains a broken character";
        }
        return null;
    }

    // Returns null when the request is valid, else what is wrong. Only checked values go into a.
    public static string Validate(string op, JsonElement r, JsonObject a, List<int> ids, ref string extra)
    {
        string why = null;
        string Str(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        bool Has(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null;
        }
        bool NeedId(string k)
        {
            if (!r.TryGetProperty(k, out var v) || !UiAgentCore.ValidId(v, out int x))
            {
                why = why ?? ("\"" + k + "\" must be a session id (a positive number)");
                return false;
            }
            a[k] = x;
            ids.Add(x);
            return true;
        }
        bool Timeout(out double t)
        {
            t = DefWaitS;
            if (!Has("timeout"))
                return true;
            r.TryGetProperty("timeout", out var v);
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out t) && t >= 1 && t <= MaxWaitS)
                return true;
            why = why ?? "\"timeout\" must be 1 to " + MaxWaitS + " seconds";
            return false;
        }
        // The caller says which session it runs in. Nobody proves that, so it is only used to refuse more.
        if (Has("from"))
        {
            if (!UiAgentCore.ValidId(r.GetProperty("from"), out int from))
                return "\"from\" must be a session id";
            a["from"] = from;
        }
        if (UiSuggest.Is(op))
            return UiSuggest.Validate(op, r, a, ref extra);
        switch (op)
        {
            case "type":
            {
                NeedId("session");
                int bytes = 0,
                    nk = 0;
                bool enter = false;
                if (Has("text"))
                {
                    string t = Str("text");
                    string p = TextProblem(t);
                    if (p != null)
                    {
                        why = why ?? p;
                        break;
                    }
                    if (t.Length > 0)
                    {
                        a["text"] = t;
                        bytes = Encoding.UTF8.GetByteCount(t);
                    }
                }
                if (Has("keys"))
                {
                    if (!r.TryGetProperty("keys", out var kv) || kv.ValueKind != JsonValueKind.Array || kv.GetArrayLength() > MaxKeys)
                    {
                        why = why ?? "\"keys\" must be a list of at most " + MaxKeys + " key names";
                        break;
                    }
                    var arr = new JsonArray();
                    int i = 0,
                        n = kv.GetArrayLength();
                    foreach (var x in kv.EnumerateArray())
                    {
                        string k = x.ValueKind == JsonValueKind.String ? x.GetString() : null;
                        if (k == null || Array.IndexOf(KeyNames, k) < 0)
                        {
                            why = why ?? "\"keys\" may hold only: " + string.Join(", ", KeyNames);
                            break;
                        }
                        if (k == "Enter" && i != n - 1)
                        {
                            why = why ?? "Enter may only be the last key";
                            break;
                        }
                        arr.Add(k);
                        i++;
                    }
                    if (why != null)
                        break;
                    if (arr.Count > 0)
                        a["keys"] = arr;
                    nk = arr.Count;
                }
                if (r.TryGetProperty("enter", out var ev))
                {
                    if (ev.ValueKind != JsonValueKind.True && ev.ValueKind != JsonValueKind.False && ev.ValueKind != JsonValueKind.Null)
                    {
                        why = why ?? "\"enter\" must be true or false";
                        break;
                    }
                    enter = ev.ValueKind == JsonValueKind.True;
                }
                if (enter)
                {
                    if (a["keys"] is JsonArray ka && ka.Count > 0)
                    {
                        why = why ?? "use either \"enter\" or the Enter key, not both (one Enter at most)";
                        break;
                    }
                    a["enter"] = true;
                }
                if (bytes == 0 && nk == 0 && !enter)
                {
                    why = why ?? "type needs \"text\", \"keys\" or \"enter\"";
                    break;
                }
                extra =
                    " bytes="
                    + bytes
                    + " keys="
                    + nk
                    + " enter="
                    + (enter || (a["keys"] is JsonArray kk && kk.Count > 0 && kk[kk.Count - 1].GetValue<string>() == "Enter") ? 1 : 0);
                break;
            }
            case "prompt":
                NeedId("session");
                break;
            case "answer":
            {
                NeedId("session");
                string c = Str("choice");
                if (c != "yes" && c != "no")
                {
                    why = why ?? "\"choice\" must be yes or no";
                    break;
                }
                string hsh = Str("promptHash");
                if (hsh == null || hsh.Length < 8 || hsh.Length > 32 || !IsHex(hsh))
                {
                    why = why ?? "\"promptHash\" is required: the hash that op prompt returned";
                    break;
                }
                a["choice"] = c;
                a["promptHash"] = hsh;
                extra = " choice=" + c + " hash=" + hsh.Substring(0, 8);
                break;
            }
            case "read":
            {
                NeedId("session");
                int n = DefReadLines;
                if (Has("lines"))
                {
                    if (
                        !r.TryGetProperty("lines", out var lv)
                        || lv.ValueKind != JsonValueKind.Number
                        || !lv.TryGetInt32(out n)
                        || n < 1
                        || n > MaxReadLines
                    )
                    {
                        why = why ?? "\"lines\" must be 1 to " + MaxReadLines;
                        break;
                    }
                }
                a["lines"] = n;
                break;
            }
            case "wait":
            {
                NeedId("session");
                string u = Str("until") ?? "idle";
                if (u != "idle" && u != "asking" && u != "any")
                {
                    why = why ?? "\"until\" must be idle, asking or any";
                    break;
                }
                if (!Timeout(out double t))
                    break;
                a["until"] = u;
                a["timeout"] = t;
                break;
            }
            case "new":
            {
                string kind = Str("kind");
                if (kind != "claude" && kind != "shell")
                {
                    why = "\"kind\" must be claude or shell";
                    break;
                }
                a["kind"] = kind;
                string cwd = Str("cwd");
                if (cwd == null || cwd.Length > 1024 || !SafePath.IsLocalDrivePath(cwd))
                {
                    why = "\"cwd\" must be a folder on a local drive (C:\\...)";
                    break;
                }
                if (!UiAgentCore.FixedDrive(cwd))
                {
                    why = "\"cwd\" must be on a fixed local disk (not a network, removable or virtual drive)";
                    break;
                }
                if (!Directory.Exists(cwd))
                {
                    why = "\"cwd\" does not exist";
                    break;
                }
                string full = Path.GetFullPath(cwd);
                if (!UiAgentCore.NoLinkBelow(full, Path.GetPathRoot(full)))
                {
                    why = "\"cwd\" is reached through a link (junction / symbolic link): not allowed";
                    break;
                }
                a["cwd"] = full;
                extra = " cwd=" + UiAgentCore.Drive(full);
                if (Has("name"))
                {
                    string nm = Str("name");
                    if (nm == null)
                    {
                        why = "\"name\" must be text";
                        break;
                    }
                    nm = TextClean.Clean(nm, UiAgentCore.MaxName + 1).Trim();
                    if (nm.Length > UiAgentCore.MaxName)
                    {
                        why = "\"name\" is longer than " + UiAgentCore.MaxName + " characters";
                        break;
                    }
                    if (nm.Length > 0)
                    {
                        a["name"] = nm;
                        extra += " len=" + nm.Length;
                    }
                }
                if (Has("message"))
                {
                    if (kind != "claude")
                    {
                        why = "\"message\" is only for kind claude (it is typed once Claude runs)";
                        break;
                    }
                    string m = Str("message");
                    if (m == null || m.Length == 0 || Encoding.UTF8.GetByteCount(m) > MaxMessage)
                    {
                        why = "\"message\" must be 1 to " + MaxMessage + " bytes of text";
                        break;
                    }
                    string p = FirstMessage.Problem(m);
                    if (p != null)
                    {
                        why = "\"message\": " + p;
                        break;
                    }
                    a["message"] = m;
                    extra += " msg=" + Encoding.UTF8.GetByteCount(m);
                }
                break;
            }
            case "watch": // the events after a number, waiting up to timeout seconds for one
            {
                long cur = 0;
                if (Has("cursor"))
                {
                    if (
                        !r.TryGetProperty("cursor", out var cv)
                        || cv.ValueKind != JsonValueKind.Number
                        || !cv.TryGetInt64(out cur)
                        || cur < 0
                    )
                    {
                        why = "\"cursor\" must be a number from 0";
                        break;
                    }
                }
                if (!Timeout(out double t))
                    break;
                a["cursor"] = cur;
                a["timeout"] = t;
                break;
            }
            case "watcher-info":
            case "tasks":
                break;
            case "task-add":
            {
                string tt = Str("title"),
                    ck = Str("check");
                why =
                    WatcherHub.TextProblem(tt, WatcherHub.MaxTitle, true, "\"title\"")
                    ?? (Has("check") ? WatcherHub.TextProblem(ck, WatcherHub.MaxCheck, true, "\"check\"") : null);
                if (why != null)
                    break;
                a["title"] = tt;
                if (ck != null)
                    a["check"] = ck;
                extra = " len=" + tt.Length;
                break;
            }
            case "task-set":
            {
                if (
                    !r.TryGetProperty("task", out var tkv)
                    || tkv.ValueKind != JsonValueKind.Number
                    || !tkv.TryGetInt32(out int tk)
                    || tk <= 0
                )
                {
                    why = "\"task\" must be a task number";
                    break;
                }
                string st = Str("status"),
                    nt = Str("note");
                if (Has("status") && Array.IndexOf(WatcherHub.Statuses, st) < 0)
                {
                    why = "\"status\" must be todo, doing, done or blocked";
                    break;
                }
                if (Has("note"))
                {
                    why = WatcherHub.TextProblem(nt, WatcherHub.MaxNote, false, "\"note\"");
                    if (why != null)
                        break;
                }
                if (st == null && nt == null)
                {
                    why = "task-set needs \"status\" or \"note\"";
                    break;
                }
                a["task"] = tk;
                if (st != null)
                    a["status"] = st;
                if (nt != null)
                    a["note"] = nt;
                extra = " task=" + tk + (st != null ? " status=" + st : "") + (nt != null ? " len=" + nt.Length : "");
                break;
            }
            case "watcher-done":
            {
                string sm = Str("summary");
                if (sm == null || sm.Trim().Length == 0 || sm.Length > 65536)
                {
                    why = "\"summary\" must be 1 to 65536 characters of text";
                    break;
                }
                foreach (char c in sm)
                    if ((c < 0x20 && c != '\n' && c != '\r' && c != '\t') || (c >= 0x7f && c <= 0x9f) || TextClean.IsInvisible(c))
                    {
                        why = "\"summary\" contains control or invisible characters";
                        break;
                    }
                if (why == null)
                {
                    a["summary"] = sm;
                    extra = " len=" + sm.Length;
                }
                break;
            }
            default:
                why = "unknown op";
                break;
        }
        return why;
    }

    const int EnterTries = 6,
        FirstEnterMs = 300,
        NextEnterMs = 250;

    // Types in two calls to the page: first the text, then Enter with a fresh count of received frames, so that the page
    // checks everything again right before it (output not drawn yet, a question, the user typing). Only output that is not
    // drawn yet, such as the text itself, is worth another try; any other refusal is final.
    public static string TypeWithEnter(Func<string, JsonObject, string> page, Func<int, long> received, JsonObject a, Action<int> sleep)
    {
        string first = page("type", a);
        if (first == null)
            return null;
        JsonNode d;
        try
        {
            d = JsonNode.Parse(first);
        }
        catch
        {
            return first;
        }
        if (!(d?["ok"] is JsonValue ok && ok.TryGetValue(out bool okb) && okb))
            return first;
        bool need = d["data"]?["needEnter"] is JsonValue nv && nv.TryGetValue(out bool nb) && nb;
        if (!need)
            return first;
        int id = a["session"].GetValue<int>();
        string last = null;
        for (int i = 0; i < EnterTries; i++)
        {
            sleep(i == 0 ? FirstEnterMs : NextEnterMs);
            var e = new JsonObject { ["session"] = id, ["seq"] = received(id) };
            if (a.ContainsKey("allowMade"))
                e["allowMade"] = true;
            if (a.ContainsKey("owner"))
                e["owner"] = true;
            last = page("enter", e);
            if (last == null)
                return UiAgentCore.Fail("window_busy", "the text was typed but Enter was not sent: the window did not answer");
            string msg = "";
            bool good = false;
            try
            {
                var r = JsonNode.Parse(last);
                good = r?["ok"] is JsonValue o2 && o2.TryGetValue(out bool g2) && g2;
                msg = r?["message"]?.GetValue<string>() ?? "";
            }
            catch { }
            if (good)
            {
                var dd = d["data"] as JsonObject;
                if (dd != null)
                {
                    dd["enter"] = true;
                    dd.Remove("needEnter");
                }
                return d.ToJsonString();
            }
            if (!(msg.Contains("not drawn") || msg.Contains("cannot read")))
                return last;
        }
        return last;
    }

    // node.exe is Claude only when the script it runs is Claude's (...\claude-code\cli.js).
    public static bool IsClaudeNode(string commandLine)
    {
        if (string.IsNullOrEmpty(commandLine))
            return false;
        var m = Regex.Match(commandLine, "^(?:\"[^\"]*\"|\\S+)\\s+(?:--?[\\w=.-]+\\s+)*(?:\"([^\"]+)\"|(\\S+))");
        string f = m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Replace('/', '\\') : "";
        string leaf = f.Substring(f.LastIndexOf('\\') + 1);
        return f.IndexOf("\\claude-code\\", StringComparison.OrdinalIgnoreCase) >= 0
            || leaf.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static bool IsHex(string s)
    {
        foreach (char c in s)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                return false;
        return true;
    }

    const int MaxParents = 64;

    // Finds the session a process runs in by going up through its parents until one is the shell of a session. Returns 0
    // when it reaches none or the chain breaks: a parent is missing, there is a loop, or a "parent" started after its child
    // because its process id was used again. A process whose parent has ended (cmd /c start, a scheduled task) gives 0 too.
    // created: the start time of a process, 0 when unknown.
    public static int Trace(int pid, IList<UiProcTree.P> snap, IDictionary<int, int> shellToSession, Func<int, long> created = null)
    {
        if (pid <= 0 || snap == null || shellToSession == null)
            return 0;
        var byId = new Dictionary<int, UiProcTree.P>();
        foreach (var p in snap)
            byId[p.Id] = p;
        var seen = new HashSet<int>();
        int cur = pid;
        for (int step = 0; step < MaxParents; step++)
        {
            if (shellToSession.TryGetValue(cur, out int sid) && sid > 0)
                return sid;
            if (!seen.Add(cur) || !byId.TryGetValue(cur, out var e))
                return 0;
            int parent = e.Parent;
            if (parent <= 4 || parent == cur) // 4 is the Windows system process
                return 0;
            if (created != null)
            {
                long cc = created(cur),
                    pc = created(parent);
                if (cc <= 0 || pc <= 0 || pc > cc)
                    return 0;
            }
            cur = parent;
        }
        return 0;
    }
}

// Who typed into whom, so that sessions cannot approve each other in a circle: C may not answer for T when T typed into C,
// directly or through other sessions. An entry lives as long as the session; a click of the user does not end it, because
// it does not mean that the user read what was typed.
sealed class DriveGraph
{
    readonly object g = new object();
    readonly Dictionary<int, HashSet<int>> by = new Dictionary<int, HashSet<int>>();

    public void Add(int target, int driver)
    {
        if (target <= 0 || driver <= 0)
            return;
        bool added;
        lock (g)
        {
            if (!by.TryGetValue(target, out var s))
                by[target] = s = new HashSet<int>();
            added = s.Add(driver);
        }
        if (added)
            Changed();
    }

    public Action Changed = () => { };

    public string Save()
    {
        lock (g)
        {
            var o = new SortedDictionary<string, List<int>>();
            foreach (var kv in by)
            {
                var l = new List<int>(kv.Value);
                l.Sort();
                o[kv.Key.ToString(CultureInfo.InvariantCulture)] = l;
            }
            return JsonSerializer.Serialize(o);
        }
    }

    public void Load(string json)
    {
        if (string.IsNullOrEmpty(json))
            return;
        using (var d = JsonDocument.Parse(json))
            if (d.RootElement.ValueKind == JsonValueKind.Object)
                lock (g)
                    foreach (var p in d.RootElement.EnumerateObject())
                        if (int.TryParse(p.Name, out int t) && t > 0 && p.Value.ValueKind == JsonValueKind.Array)
                            foreach (var x in p.Value.EnumerateArray())
                                if (x.TryGetInt32(out int dv) && dv > 0)
                                {
                                    if (!by.TryGetValue(t, out var s))
                                        by[t] = s = new HashSet<int>();
                                    s.Add(dv);
                                }
    }

    // A session that closes hands its own drivers on to the sessions it drove: after 1 typed into 2 and 2 into 3, closing 2
    // still leaves 1 as a driver of 3.
    public void Forget(int id)
    {
        lock (g)
        {
            by.TryGetValue(id, out var mine);
            by.Remove(id);
            foreach (var kv in by)
                if (kv.Value.Remove(id) && mine != null)
                    foreach (int d in mine)
                        if (d != kv.Key && d != id)
                            kv.Value.Add(d);
        }
        Changed();
    }

    public bool Reaches(int from, int target)
    {
        lock (g)
        {
            var seen = new HashSet<int> { from };
            var q = new Queue<int>();
            q.Enqueue(from);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                if (!by.TryGetValue(cur, out var ds))
                    continue;
                foreach (int d in ds)
                {
                    if (d == target)
                        return true;
                    if (seen.Add(d))
                        q.Enqueue(d);
                }
            }
            return false;
        }
    }
}

// Which session created which (0 for a program outside Chilli). Only in memory: after a restart of the window nobody may
// type into such a session until the user opened it.
sealed class AgentCreators
{
    readonly object g = new object();
    readonly Dictionary<int, int> by = new Dictionary<int, int>();

    public void Set(int id, int creator)
    {
        if (id > 0)
            lock (g)
                by[id] = Math.Max(0, creator);
    }

    public bool TryGet(int id, out int creator)
    {
        lock (g)
            return by.TryGetValue(id, out creator);
    }

    public void Remove(int id)
    {
        lock (g)
            by.Remove(id);
    }

    public int Count
    {
        get
        {
            lock (g)
                return by.Count;
        }
    }

    public void Prune(ISet<int> live)
    {
        lock (g)
            foreach (var k in new List<int>(by.Keys))
                if (!live.Contains(k))
                    by.Remove(k);
    }
}

partial class UiAgentServer
{
    readonly RateLimiter typeMin = new RateLimiter(UiDrive.TypePerMinute, TimeSpan.FromMinutes(1)),
        typeHour = new RateLimiter(UiDrive.TypePerHour, TimeSpan.FromHours(1));
    readonly RateLimiter answerHour = new RateLimiter(UiDrive.AnswerPerHour, TimeSpan.FromHours(1)),
        readHour = new RateLimiter(UiDrive.ReadPerHour, TimeSpan.FromHours(1));
    readonly RateLimiter promptMin = new RateLimiter(UiDrive.PromptPerMinute, TimeSpan.FromMinutes(1)),
        waitMin = new RateLimiter(UiDrive.WaitPerMinute, TimeSpan.FromMinutes(1));
    readonly ConcurrentDictionary<int, byte> driving = new ConcurrentDictionary<int, byte>(); // sessions with a type or answer running

    readonly DriveGraph drivenBy = new DriveGraph();

    public DriveGraph Drivers => drivenBy; // the window keeps it on disk

    public void SessionClosed(int id)
    {
        drivenBy.Forget(id);
    }

    // For a queued first message, right before it is typed.
    public void NoteDriver(int target, int driver)
    {
        drivenBy.Add(target, driver);
    }

    // A first message counts as one type call.
    bool TakeType(DateTime now)
    {
        return typeMin.Take(now) && typeHour.Take(now);
    }

    int waits;

    [ThreadStatic]
    static Watcher curW; // the watcher of the request in hand, for its log line

    const int RecordTries = 5,
        RecordWaitMs = 500;

    static string No(string why)
    {
        return UiAgentCore.Fail("refused", "refused: " + why);
    }

    // Counts for the rule that pauses a watcher after too many refusals.
    string No(Watcher w, string why)
    {
        h.Hub.Refused(w, false);
        return No(why);
    }

    // Looks at the question again before a watcher's answer reaches the page. Then the user's decision or the policy decides.
    // Null to go on, else the refusal.
    //   autoNo  set when a watcher that works on its own must answer No, with the entry for the "Needs you" list
    //   callId  the call in Claude's record that this answer belongs to
    //   last    a check to run right before the key press
    string WatcherAnswerGate(
        Watcher w,
        int target,
        JsonObject a,
        ref string extra,
        out WatchNeed autoNo,
        out string callId,
        out Func<string> last
    )
    {
        autoNo = null;
        callId = null;
        last = null;
        string ins = h.Page("prompt", new JsonObject { ["session"] = target });
        if (ins == null)
            return Busy();
        JsonNode d;
        try
        {
            d = JsonNode.Parse(Pass(ins))?["data"];
        }
        catch
        {
            d = null;
        }
        if (d == null || d["kind"]?.GetValue<string>() != "tool")
            return No(w, "no Claude tool permission question is showing in that session");
        string hash = d["promptHash"]?.GetValue<string>() ?? "";
        if (hash != a["promptHash"].GetValue<string>())
            return No(w, "the prompt changed since op prompt: call prompt again");
        if (a["choice"].GetValue<string>() != "yes")
            return w.DryRun ? DryAnswer(target, "no") : null;
        bool hidden = !(d["redacted"] is JsonValue rdv && rdv.TryGetValue(out bool rdb) && !rdb); // not all of the question was seen
        // A question of Claude Code itself gets a yes only at a level that decides by itself, with the whole question on the
        // screen and the same call in Claude's own record. The policy then judges the text of the record.
        bool real = d["real"] is JsonValue rlv && !(rlv.TryGetValue(out bool rlb) && !rlb);
        string hideWhy = "hidden-text";
        WatchRecord.Verdict rec = null;
        if (real && !hidden)
        {
            if (w.Autonomy != "safe" && w.Autonomy != "trusted" && !w.Unattended)
            {
                hidden = true;
                hideWhy = "report-only";
            }
            else
            {
                rec = WatchRecord.Verify(d, OpenCalls(target));
                // Claude can draw its question a moment before it writes the call down: look again while nothing is there.
                for (int i = 0; i < RecordTries && rec.Reason == "no-record"; i++)
                {
                    h.Nap(RecordWaitMs);
                    rec = WatchRecord.Verify(d, OpenCalls(target));
                }
                if (rec.Reason != "no-record")
                    w.Checked(target);
                if (rec.Ok)
                    callId = rec.CallId;
                else
                {
                    hidden = true;
                    hideWhy = rec.Reason;
                }
            }
            // Another program in that tab could have drawn the question.
            if (!hidden && !Safely(h.ClaudeAlone, target))
            {
                hidden = true;
                hideWhy = "not-alone";
                callId = null;
            }
        }
        // The user's decision on a real question belongs to that one call, not only to how the question looks.
        string askKey = callId == null ? hash : hash + ":" + callId;
        bool? owner = w.Unattended ? null : h.Hub.TakeDecision(w.Id, target, askKey);
        if (owner == true && hidden)
        {
            h.Hub.Refused(w, true);
            return UiAgentCore.Fail(
                "policy",
                "policy: escalate: "
                    + hideWhy
                    + ": the whole question could not be confirmed: only the owner can answer it, in the session itself"
            );
        }
        if (owner == false)
        {
            h.Hub.Refused(w, true);
            return UiAgentCore.Fail("policy", "policy: the owner said no to this question: answer no");
        }
        var shown = new List<string>();
        if (d["command"] is JsonArray sa)
            foreach (var x in sa)
                shown.Add(x?.GetValue<string>() ?? "");
        string runDir = SessionDir(h.StartCwd(target), rec, w);
        var what = rec != null ? rec.Lines : shown;
        string toolName = d["tool"]?.GetValue<string>() ?? "",
            ask = d["question"]?.GetValue<string>() ?? "";
        bool runs = w.Autonomy == "safe" && WatchPolicy.Kind(toolName, ask) == "command" && WatchPolicy.RunsCode(toolName, what);
        bool known = runs && WatchPolicy.IsRun(toolName, what, runDir, w.Roots);
        // The user approved running this code as it was when the question was asked.
        if (owner == true && known)
            last = () =>
            {
                var (top, print) = Tree(runDir);
                return w.ApprovedAt(target + ":" + askKey, top, print)
                    ? null
                    : No("the code in that folder changed after the owner was asked: call prompt and answer again");
            };
        if (owner == true)
        {
            a["ownerOk"] = true;
            if (callId != null)
                a["realOk"] = true;
            extra += " owner=yes";
        }
        else
        {
            string shownText = hidden && shown.Count == 0 ? "(hidden)" : string.Join("\n", shown);
            bool own;
            lock (w.Workers)
                own = w.Workers.Contains(target);
            var res = hidden ? Ask(hideWhy) : WatchPolicy.Classify(toolName, ask, what, runDir, w.Roots, w.Unticked, w.Autonomy);
            if (res.Decision == WatchPolicy.D.Allow && rec != null && runDir == null)
                res = Ask("outside-folders");
            // An automatic yes only in a worker that this watcher started as Claude inside its folders. In any other tab the
            // start folder proves nothing.
            if (res.Decision == WatchPolicy.D.Allow && !own)
                res = Ask("not-own-worker");
            // The safe level runs project code by itself only while it is what the user started with or last approved.
            if (res.Decision == WatchPolicy.D.Allow && runs)
            {
                // Without a record nobody knows in which folder it would run.
                Func<bool> same = () =>
                {
                    var (top, print) = Tree(runDir);
                    return rec != null && w.CodeUnchanged(target, top, print);
                };
                if (!same())
                    res = Ask("code-changed");
                else
                    last = () => same() ? null : No("the code in that folder just changed: call prompt again");
            }
            else if (res.Decision == WatchPolicy.D.Allow && WatchPolicy.Kind(toolName, ask) == "edit")
            {
                string file = what.Count > 0 ? what[0] : null;
                last = () =>
                {
                    w.Edited(target, FullOf(file, runDir));
                    return null;
                };
            }
            extra += " policy=" + res + (real ? " real" : "");
            if (res.Decision == WatchPolicy.D.Allow && callId != null)
                a["realOk"] = true;
            if (w.Unattended && !own)
            {
                // A session that it did not start may be the user's own work: no key at all, only an entry in the list.
                h.Hub.Refused(w, true);
                if (!w.DryRun)
                    h.Hub.AddNeed(w, target, toolName, shownText, "not-own-worker");
                return UiAgentCore.Fail(
                    "policy",
                    "policy: not-own-worker: that question stays open, it is on the owner's \"Needs you\" list. Do not wait for it: go on with watch"
                );
            }
            if (res.Decision != WatchPolicy.D.Allow && w.Unattended)
            {
                // Nobody is there to ask: whatever is not allowed becomes a No.
                a["choice"] = "no";
                a.Remove("ownerOk");
                a.Remove("realOk");
                callId = null;
                last = null;
                extra += " auto=no";
                autoNo = new WatchNeed
                {
                    Session = target,
                    Tool = toolName,
                    Command = shownText,
                    Reason = res.Category,
                };
                // Only when the step, as far as the screen shows it, would have been allowed.
                autoNo.Again =
                    hidden
                    && hideWhy == "no-record"
                    && WatchPolicy.Classify(toolName, ask, shown, h.StartCwd(target), w.Roots, w.Unticked, w.Autonomy).Decision
                        == WatchPolicy.D.Allow;
                if (w.DryRun)
                {
                    h.Hub.Note(w, "DRY RUN would answer no s=" + target + " policy " + res);
                    autoNo = null;
                    return DryAnswer(target, "no");
                }
                return null;
            }
            if (res.Decision != WatchPolicy.D.Allow)
            {
                h.Hub.Refused(w, true);
                bool esc = res.Decision == WatchPolicy.D.Escalate;
                if (esc && h.Hub.FirstAsk(w.Id, target, askKey))
                {
                    if (known)
                    {
                        // Only the "code-changed" question says that the code itself is approved.
                        var (top, print) = Tree(runDir);
                        w.AskedAt(target + ":" + askKey, top, print, res.Category == "code-changed");
                    }
                    h.Escalate(
                        w,
                        target,
                        askKey,
                        TextClean.Clean(toolName, 60),
                        res.Category,
                        rec != null && rec.Ok && callId != null
                            ? string.Join("\n", rec.Lines) + "\n\nFolder: " + rec.Cwd
                            : string.Join("\n", shown)
                    );
                }
                h.Hub.Note(w, "answer s=" + target + " policy " + res);
                return UiAgentCore.Fail(
                    "policy",
                    "policy: "
                        + (esc ? "escalate" : "deny")
                        + ": "
                        + res.Category
                        + (
                            esc
                                ? ": the owner must decide (it is in the \"Needs you\" list); ask the owner in chat"
                                : ": never allowed (hard-deny list): answer no and report it to the owner"
                        )
                );
            }
        }
        if (w.DryRun)
        {
            h.Hub.Note(w, "DRY RUN would answer yes s=" + target);
            return DryAnswer(target, "yes");
        }
        return null;
    }

    static WatchPolicy.Result Ask(string category)
    {
        return new WatchPolicy.Result { Decision = WatchPolicy.D.Escalate, Category = category };
    }

    static string DryAnswer(int target, string choice)
    {
        return UiAgentCore.Ok(
            new
            {
                dryRun = true,
                op = "answer",
                session = target,
                choice,
            }
        );
    }

    List<WatchRecord.Call> OpenCalls(int session)
    {
        try
        {
            return h.Record(session);
        }
        catch
        {
            return null;
        }
    }

    // A check that fails counts as "no".
    static bool Safely(Func<int, bool> check, int session)
    {
        try
        {
            return check(session);
        }
        catch
        {
            return false;
        }
    }

    // The folder a command runs in. Claude's record says where the session is now. That folder and the start folder must both
    // be inside the watcher's folders; null makes the policy refuse.
    static string SessionDir(string start, WatchRecord.Verdict rec, Watcher w)
    {
        if (rec == null)
            return start;
        return
            !string.IsNullOrEmpty(start)
            && w.Roots.Exists(r => UiAgentCore.Inside(start, r))
            && w.Roots.Exists(r => UiAgentCore.Inside(rec.Cwd, r) && UiAgentCore.NoLinkBelow(rec.Cwd, r))
            ? rec.Cwd
            : null;
    }

    (string top, string print) Tree(string cwd)
    {
        try
        {
            return cwd == null ? (null, null) : h.Tree(cwd);
        }
        catch
        {
            return (null, null);
        }
    }

    static string FullOf(string file, string cwd)
    {
        try
        {
            return Path.GetFullPath(Path.Combine(cwd ?? "", (file ?? "").Trim()));
        }
        catch
        {
            return null;
        }
    }

    static string Off(string what)
    {
        return UiAgentCore.Fail("disabled", "disabled: switch on '" + what + "' in Settings > System");
    }

    // Checks the switches, the caller and the limits of one request. The page checks the screen again and writes in one step.
    string HandleDrive(string op, JsonObject a, int callerPid, long callerStart, ref string extra)
    {
        if (op == "type" && !h.TypeOn())
            return Off("Let an agent type into sessions");
        if (op == "answer" && !(h.TypeOn() && h.AnswerOn()))
            return Off(
                h.TypeOn()
                    ? "Let an agent answer permission questions"
                    : "Let an agent type into sessions' and 'Let an agent answer permission questions"
            );
        if (op == "prompt" && !(h.AnswerOn() || h.ReadOn()))
            return Off("Let an agent answer permission questions' or 'Let an agent read what is in sessions");
        if (op == "read" && !h.ReadOn())
            return Off("Let an agent read what is in sessions");
        if (op == "new" && a.ContainsKey("message") && !h.TypeOn())
            return Off("Let an agent type into sessions' (needed for a first message");
        int caller = 0;
        try
        {
            // The start time shows that this is still the process that connected.
            caller = callerPid > 0 && h.PidStart(callerPid) == callerStart ? h.CallerSession(callerPid) : 0;
        }
        catch { }
        int from = a["from"] is JsonValue fv && fv.TryGetValue(out int f0) ? f0 : 0;
        a.Remove("from");
        a.Remove("ownerOk");
        a.Remove("realOk"); // only WatcherAnswerGate may set these
        extra += " caller=" + (caller > 0 ? caller.ToString(CultureInfo.InvariantCulture) : "none");
        int target = a["session"] is JsonValue tv && tv.TryGetValue(out int t0) ? t0 : 0;
        var now = h.Now();
        // Only a program inside a Chilli session, and not one that an agent started and the user has not opened yet.
        if (caller <= 0)
            return No("manager ops work only from inside a Chilli session (a manager tab); this program could not be traced to one");
        if (h.IsMade(caller))
            return No("a session started by an agent that the owner has not opened yet cannot drive other sessions");
        // a normal session could send the work to a cloud model
        if (op == "new" && h.IsLocal(caller))
            return No("a session with a local model cannot start other sessions");
        if (UiSuggest.Is(op) && h.IsLocal(caller))
            return No("a session with a local model cannot suggest launchers or watchers");
        Watcher w = null;
        if (h.Hub != null)
        {
            w = h.Hub.ForCaller(caller);
            // Any session may look, type and start sessions when the user's switches allow it. Answering questions and the
            // watcher commands need a watcher, which has a scope, a policy and stop rules.
            if (w == null && (op == "answer" || OnlyWatcher(op)))
                return No("only a WATCHER tab may do that (the owner starts one: Settings > System > Start watcher, or the palette)");
            if (w == null && h.Hub.WasWatcher(caller))
                return No("this session was a watcher and its job is over; the owner can start it again or open a new session");
            if (w == null && h.Hub.Steered(caller))
                return No("a watcher steers this session, so it cannot read or drive other sessions; ask the owner");
            if (w == null && target > 0 && target != caller && h.Hub.ForCaller(target) != null && op == "type")
                return No("session " + target + " is a watcher: only the owner steers it");
        }
        if (w != null && UiSuggest.Is(op))
            return No(w, "a watcher cannot suggest launchers or watchers: it must not widen its own powers");
        if (w != null)
        {
            string done = WatcherRules(w, op, a, caller, target, now, ref extra);
            if (done != null)
                return done;
        }
        else if (OnlyWatcher(op))
            return No("no watcher (the owner starts one in Settings > System)");
        switch (op)
        {
            case "type":
            case "answer":
                return TypeOrAnswer(op, a, w, caller, from, target, now, ref extra);
            case "prompt":
                return Prompt(a, w, target, now, ref extra);
            case "read":
                return Read(a, now, ref extra);
            case "wait":
                return Wait(a, now);
            case "new":
                return New(a, w, caller, now);
            case UiSuggest.Launcher:
            case UiSuggest.WatcherForm:
                return Suggest(op, a, caller, now);
            default:
                return UiAgentCore.Fail("bad_request", "unknown op");
        }
    }

    // The rules for a watcher, and the requests that only a watcher may make. Null to go on with a normal request.
    string WatcherRules(Watcher w, string op, JsonObject a, int caller, int target, DateTime now, ref string extra)
    {
        curW = w;
        extra += " w=" + w.Id;
        bool act = op == "type" || op == "answer" || op == "new";
        string gate = h.Hub.Gate(w, op, act ? "act" : "look");
        if (gate != null)
            return No(w, gate);
        if (target > 0 && target != caller && h.Hub.ForCaller(target) != null)
            return No(w, "session " + target + " is a watcher itself; watchers do not steer each other");
        if (target > 0 && !w.InScope(target))
            return No(w, "session " + target + " is not in this watcher's scope");
        if (op == "new")
        {
            string nc = a["cwd"]?.GetValue<string>();
            if (w.Roots.Count == 0 || !w.Roots.Exists(x => UiAgentCore.Inside(nc, x)))
                return No(w, "a new session must start inside the watcher's folders");
            if (!w.NewHour.Take(now))
                return UiAgentCore.Fail("rate_limited", "a watcher may start at most 20 sessions an hour");
        }
        if (op == "type" && !w.TypesHour.Take(now))
            return UiAgentCore.Fail("rate_limited", "a watcher may type at most 120 times an hour");
        // A watcher types only into Claude sessions, never into a shell.
        if (op == "type")
        {
            if (w.Autonomy == "report")
                return No(w, "a report-only watcher cannot type into sessions");
            if (IsClaudeCommand(a["text"]?.GetValue<string>()))
                return No(w, ClaudeCommandText);
            if (
                a["keys"] is JsonArray wk
                && wk.Any(k =>
                {
                    string kn = k?.GetValue<string>();
                    return kn != "Enter" && kn != "Esc";
                })
            )
                return No(
                    w,
                    "a watcher may send only Enter and Esc (Ctrl+C can end Claude and leave a bare shell; the others edit or recall input)"
                );
            string stx = h.Page("status", new JsonObject { ["session"] = target });
            string kd = null;
            try
            {
                kd = JsonNode.Parse(Pass(stx ?? "{}"))?["data"]?["kind"]?.GetValue<string>();
            }
            catch { }
            if (kd != "claude")
                return No(w, "a watcher types only into Claude sessions (not shells)");
        }
        if (op == "new" && a["kind"]?.GetValue<string>() != "claude")
            return No(w, "a watcher starts only Claude sessions");
        // A first message is typed too, so the rules for typing apply.
        if (op == "new" && a["message"] is JsonValue nmv && nmv.TryGetValue(out string nmsg))
        {
            if (w.Autonomy == "report")
                return No(w, "a report-only watcher cannot type (a first message is typing)");
            if (IsClaudeCommand(nmsg))
                return No(w, ClaudeCommandText);
            if (!w.TypesHour.Take(now))
                return UiAgentCore.Fail("rate_limited", "a watcher may type at most 120 times an hour (a first message counts)");
            string lp = h.Hub.Typed(w, 0, nmsg);
            if (lp != null)
                return No(lp);
        }
        if (op == "tasks")
            return UiAgentCore.Ok(h.Hub.TaskList(w));
        if (op == "task-add")
        {
            string te = h.Hub.AddTask(w, a["title"].GetValue<string>(), a["check"]?.GetValue<string>(), out int tid);
            return te == null ? UiAgentCore.Ok(new { task = tid }) : No(te);
        }
        if (op == "task-set")
        {
            string te = h.Hub.SetTask(w, a["task"].GetValue<int>(), a["status"]?.GetValue<string>(), a["note"]?.GetValue<string>());
            return te == null ? UiAgentCore.Ok(h.Hub.TaskList(w)) : No(te);
        }
        if (op == "watcher-done" && w.Unattended && w.OpenTasks)
            return No("the task list still has open tasks: finish them or mark them blocked with the reason (chilli-cli ui tasks)");
        if (op == "answer" && !w.AnswersHour.Take(now))
            return UiAgentCore.Fail("rate_limited", "a watcher may answer at most 60 times an hour");
        if (op == "watcher-info")
            return UiAgentCore.Ok(
                new
                {
                    watcher = h.Hub.InfoOf(w, now),
                    cursor = h.Hub.Seq,
                    hardDeny = Array.FindAll(WatchPolicy.HardIds, x => !w.Unticked.Contains(x)),
                }
            );
        if (op == "watcher-done")
        {
            string path = null;
            try
            {
                path = h.SaveSummary(w, a["summary"].GetValue<string>());
            }
            catch { }
            w.Summary = a["summary"].GetValue<string>();
            w.SummaryPath = path;
            h.Hub.End(w, "done", "finished");
            h.Toast("Watcher finished: " + TextClean.Clean(w.Name, 60) + (path != null ? " (summary saved)" : ""));
            return UiAgentCore.Ok(new { done = true, path });
        }
        if (op == "watch")
        {
            if (Interlocked.Increment(ref waits) > UiDrive.MaxWaits)
            {
                Interlocked.Decrement(ref waits);
                return UiAgentCore.Fail("rate_limited", "at most " + UiDrive.MaxWaits + " waits at once");
            }
            try
            {
                return UiAgentCore.Ok(
                    h.Hub.Watch(w, a["cursor"].GetValue<long>(), (int)(a["timeout"].GetValue<double>() * 1000), () => h.Enabled())
                );
            }
            finally
            {
                Interlocked.Decrement(ref waits);
            }
        }
        if (w.DryRun && (op == "type" || op == "new"))
        {
            h.Hub.Note(w, "DRY RUN would " + op + (target > 0 ? " s=" + target : ""));
            if (op == "type")
            {
                string dt = a["text"]?.GetValue<string>();
                string lp = h.Hub.Typed(w, target, dt ?? "");
                if (lp != null)
                    return No(lp);
            }
            return UiAgentCore.Ok(
                new
                {
                    dryRun = true,
                    op,
                    session = target,
                }
            );
        }
        return null;
    }

    string TypeOrAnswer(string op, JsonObject a, Watcher w, int caller, int from, int target, DateTime now, ref string extra)
    {
        if (target == caller || target == from)
            return No("a session cannot type into or approve itself");
        if (op == "type" && h.IsLocal(caller) && !h.IsLocal(target))
            return No("a session with a local model cannot type into a session that may use a cloud model");
        if (op == "answer" && !h.GraphOk())
            return No("Chilli could not load or save who typed into whom, so it cannot rule out sessions approving each other");
        if (op == "type" && drivenBy.Reaches(caller, target))
            return No(
                "that session typed into this one, so this one does not type back (it could give itself orders that look like the owner's); it can read or wait for this session instead"
            );
        if (op == "answer" && drivenBy.Reaches(caller, target))
            return No("that session typed into this one; this session cannot approve its questions");
        bool made = h.IsMade(target);
        if (made)
        {
            if (!h.Creator(target, out int cr) || cr != caller)
                return No(
                    "that session was started by an agent and the owner has not opened it yet (only the session that started it may type into it)"
                );
            a["allowMade"] = true;
        }
        if (op == "type" && (!typeMin.Take(now) || !typeHour.Take(now)))
            return UiAgentCore.Fail(
                "rate_limited",
                "at most " + UiDrive.TypePerMinute + " type calls a minute and " + UiDrive.TypePerHour + " an hour"
            );
        // A watcher that works on its own has several workers, so only its own larger limit counts.
        if (op == "answer" && !(w != null && w.Unattended) && !answerHour.Take(now))
            return UiAgentCore.Fail("rate_limited", "at most " + UiDrive.AnswerPerHour + " answers an hour");
        if (!driving.TryAdd(target, 0))
            return No("another type or answer for that session is still running");
        bool newHand = false,
            handOk = false;
        WatchNeed autoNo = null;
        string callId = null;
        Func<string> last = null;
        try
        {
            if (w != null && op == "type" && !h.Hub.HasHand(w, target))
            {
                string rs = h.Hub.Reserve(w, target, h.StartCwd(target), out _);
                if (rs != null)
                    return No(w, rs);
                newHand = true;
            }
            if (w != null && op == "answer")
            {
                string pol = WatcherAnswerGate(w, target, a, ref extra, out autoNo, out callId, out last);
                if (pol != null)
                    return pol;
            }
            if (w != null && op == "type")
            {
                string lp = h.Hub.Typed(w, target, a["text"]?.GetValue<string>() ?? "");
                if (lp != null)
                    return No(lp);
            }
            a["seq"] = h.Received(target); // the page refuses until it has drawn every frame that the window received
            if (op == "type")
                drivenBy.Add(target, caller); // noted before the text goes out, whatever happens then
            // Every key press of a watcher is checked again at the last moment: it is still active, and Claude still runs
            // in that tab, which is a bare shell once Claude has ended.
            Func<string, JsonObject, string> press = (o, x) =>
            {
                // Runs git, which may take seconds, so it comes before the other checks.
                if (o == "answer" && last != null)
                {
                    string no = last();
                    if (no != null)
                        return no;
                }
                if (w != null)
                {
                    string still = h.Hub.StillOk(w);
                    if (still != null)
                        return No(still);
                    if (!Safely(h.ClaudeLive, target))
                        return No("Claude is not running in that session (it would be a bare shell)");
                    if (o == "answer" && callId != null)
                    {
                        if (!Safely(h.ClaudeAlone, target))
                            return No("another program runs in that session");
                        var open = OpenCalls(target);
                        if (open == null || !open.Exists(c => c.Id == callId))
                            return No("the question changed: call prompt again");
                    }
                }
                return h.Page(o, x);
            };
            string pr = op == "type" ? UiDrive.TypeWithEnter(press, h.Received, a, ms => Thread.Sleep(ms)) : press(op, a);
            if (pr == null)
                return Busy();
            string res = Pass(pr);
            handOk = res.StartsWith("{\"ok\":true");
            if (op == "answer" && res.StartsWith("{\"ok\":true"))
            {
                try
                {
                    var d = JsonNode.Parse(res)["data"];
                    int opt = d?["option"] is JsonValue ov && ov.TryGetValue(out int o0) ? o0 : 0,
                        ql = d?["qlen"] is JsonValue qv && qv.TryGetValue(out int q0) ? q0 : 0;
                    string tool = d?["tool"] is JsonValue tlv && tlv.TryGetValue(out string ts) ? TextClean.Clean(ts, 60) : "a tool";
                    extra += " opt=" + opt + " qlen=" + ql;
                    h.Toast(
                        (a["choice"].GetValue<string>() == "yes" ? "Claude approved: " : "Claude denied: ")
                            + tool
                            + " in session "
                            + target
                            + (caller > 0 ? " (asked by session " + caller + ")" : "")
                            + (w != null ? " [watcher " + TextClean.Clean(w.Name, 40) + "]" : "")
                    );
                    if (w != null)
                        h.Hub.Answered(w, target, a["promptHash"].GetValue<string>());
                }
                catch { }
            }
            if (autoNo != null)
            {
                if (!handOk)
                {
                    // No key was pressed, so there is nothing for the list yet.
                    h.Hub.Refused(w, false);
                    return res;
                }
                if (autoNo.Again && w.AskAgain(target, autoNo.Tool + "\n" + autoNo.Command))
                {
                    h.QueueMessage(target, WatcherHub.AgainText, caller);
                    h.Hub.Refused(w, false);
                    return UiAgentCore.Fail(
                        "policy",
                        "policy: answered NO for you, for now: Claude had not written that question into its record, so it could not be checked. The worker was told to ask the same once more: go on with watch"
                    );
                }
                h.Hub.AddNeed(w, target, autoNo.Tool, autoNo.Command, autoNo.Reason);
                h.QueueMessage(target, WatcherHub.NoTextFor(autoNo.Reason), caller);
                h.Hub.Refused(w, true);
                return UiAgentCore.Fail(
                    "policy",
                    "policy: answered NO for you: "
                        + autoNo.Reason
                        + ": it is on the owner's \"Needs you\" list and the worker was told to find another way or stop. Do not wait for the owner: go on with watch"
                );
            }
            return res;
        }
        finally
        {
            driving.TryRemove(target, out _);
            if (newHand && !handOk)
                h.Hub.Started(w, target, 0);
        }
    }

    string Prompt(JsonObject a, Watcher w, int target, DateTime now, ref string extra)
    {
        if (!promptMin.Take(now))
            return UiAgentCore.Fail("rate_limited", "at most " + UiDrive.PromptPerMinute + " prompt calls a minute");
        string pr = h.Page("prompt", a);
        if (pr == null)
            return Busy();
        string res = Pass(pr);
        try
        {
            var hs = JsonNode.Parse(res)["data"]?["promptHash"];
            if (hs is JsonValue hv && hv.TryGetValue(out string hstr))
                extra += " hash=" + TextClean.Clean(hstr, 8);
        }
        catch { }
        // Chilli cannot answer a login, folder trust or password question. Without an entry in the list the worker would wait unseen.
        if (w != null && w.Unattended && !w.DryRun)
            try
            {
                if (JsonNode.Parse(res)["data"]?["kind"]?.GetValue<string>() == "other")
                    h.Hub.AddNeed(w, target, "(not a tool question)", "", "only-the-owner-can-answer");
            }
            catch { }
        return res;
    }

    string Read(JsonObject a, DateTime now, ref string extra)
    {
        if (!readHour.Take(now))
            return UiAgentCore.Fail("rate_limited", "at most " + UiDrive.ReadPerHour + " reads an hour");
        string pr = h.Page("read", a);
        if (pr == null)
            return Busy();
        string res = Pass(pr);
        try
        {
            var b = JsonNode.Parse(res)["data"]?["bytes"];
            if (b is JsonValue bv && bv.TryGetValue(out int bn))
                extra += " bytes=" + bn;
        }
        catch { }
        return res;
    }

    string New(JsonObject a, Watcher w, int caller, DateTime now)
    {
        if (h.MadeLive() >= UiDrive.MaxMadeLive)
            return No("at most " + UiDrive.MaxMadeLive + " agent-started sessions can be open at once");
        if (!control.Take(now) || !create.Take(now))
            return UiAgentCore.Fail("rate_limited", "at most " + UiAgentCore.CreatePerHour + " new sessions an hour");
        string msg = a["message"] is JsonValue mv && mv.TryGetValue(out string ms) ? ms : null;
        a.Remove("message");
        if (msg != null && !TakeType(now))
            return UiAgentCore.Fail(
                "rate_limited",
                "a first message counts as a type call: at most "
                    + UiDrive.TypePerMinute
                    + " a minute and "
                    + UiDrive.TypePerHour
                    + " an hour"
            );
        int place = 0;
        if (w != null)
        {
            string rs = h.Hub.Reserve(w, 0, a["cwd"].GetValue<string>(), out place);
            if (rs != null)
                return No(w, rs);
        }
        a["deadline"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + UiAgentCore.PageMs - 300;
        string pr = null;
        int made = 0;
        try
        {
            pr = h.Page("new", a);
            if (pr == null)
                return Busy();
            string res = Pass(pr);
            try
            {
                var nn = JsonNode.Parse(res);
                if (nn?["data"]?["newSession"] is JsonValue nv && nv.TryGetValue(out int nid) && nid > 0)
                {
                    made = nid;
                    drivenBy.Add(nid, caller); // from the start, because the first message comes from its creator
                    h.AgentCreated(nid);
                    h.SetCreator(nid, caller);
                    if (w != null)
                    {
                        lock (w.Workers)
                            w.Workers.Add(nid);
                        h.Hub.Event(nid, "new", 0);
                    }
                    if (msg != null)
                        h.QueueMessage(nid, msg, caller);
                }
            }
            catch { }
            return res;
        }
        finally
        {
            if (place < 0)
                h.Hub.Started(w, place, made);
        }
    }

    static bool OnlyWatcher(string op)
    {
        return op == "watch" || op == "watcher-info" || op == "watcher-done" || op == "tasks" || op == "task-add" || op == "task-set";
    }

    // In Claude "!" runs a shell command, "/" one of its own commands, and "#" writes to its memory.
    static bool IsClaudeCommand(string text)
    {
        string t = (text ?? "").TrimStart();
        return t.StartsWith("!") || t.StartsWith("/") || t.StartsWith("#");
    }

    const string ClaudeCommandText = "text starting with ! / or # runs commands or changes settings in Claude: not allowed for a watcher";

    // Asks the page for the state of one session again and again, until it is the wanted one or the time is over. Only a few
    // at once, because the session host needs the other connections of the pipe.
    string Wait(JsonObject a, DateTime now)
    {
        if (!waitMin.Take(now))
            return UiAgentCore.Fail("rate_limited", "at most " + UiDrive.WaitPerMinute + " wait calls a minute");
        if (Interlocked.Increment(ref waits) > UiDrive.MaxWaits)
        {
            Interlocked.Decrement(ref waits);
            return UiAgentCore.Fail("rate_limited", "at most " + UiDrive.MaxWaits + " waits at once");
        }
        try
        {
            string until = a["until"].GetValue<string>();
            double tmo = a["timeout"].GetValue<double>();
            var q = new JsonObject { ["session"] = a["session"].GetValue<int>() };
            var end = DateTime.UtcNow.AddSeconds(tmo);
            string first = null;
            JsonNode last = null;
            while (true)
            {
                if (!h.Enabled())
                    return UiAgentCore.Fail("disabled", "disabled: the owner turned 'Let an agent control the window' off");
                string pr = h.Page("status", q);
                if (pr != null)
                {
                    string res = Pass(pr);
                    if (!res.StartsWith("{\"ok\":true"))
                        return res;
                    last = JsonNode.Parse(res)["data"];
                    string st = last?["state"] is JsonValue sv && sv.TryGetValue(out string s0) ? s0 : "unknown";
                    if (first == null)
                        first = st;
                    if (WaitDone(until, first, st))
                    {
                        last["timedOut"] = false;
                        return UiAgentCore.Ok(last);
                    }
                }
                if (DateTime.UtcNow >= end)
                {
                    var o = last as JsonObject ?? new JsonObject { ["state"] = "unknown" };
                    o["timedOut"] = true;
                    return UiAgentCore.Ok(o);
                }
                Thread.Sleep(UiDrive.WaitPollMs);
            }
        }
        finally
        {
            Interlocked.Decrement(ref waits);
        }
    }

    // "idle" also ends when someone must act first (asking, ended); "any" ends at the first change.
    public static bool WaitDone(string until, string first, string st)
    {
        if (st == "unknown")
            return false;
        if (until == "idle")
            return st == "idle" || st == "asking" || st == "ended";
        if (until == "asking")
            return st == "asking" || st == "ended";
        return st != first;
    }
}
