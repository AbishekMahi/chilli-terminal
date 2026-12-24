using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

// Watchers without window code. A watcher is one Claude tab that the user started with a brief. Only the processes of that
// tab may steer other sessions, and only those in its scope and the workers it started. See docs/UI-AGENT-API.txt.
// Watcher is one watcher with its limits; WatcherHub is the list of all and the event log. The rules are in WatchPolicy.

// Times come from the clock of the hub, so tests can set them. When a limit is reached the watcher is paused or ended, and
// nothing that the watcher sends can resume it.
sealed partial class Watcher
{
    public int Id,
        Root; // the session id of the watcher's own tab
    public string Name = "",
        Autonomy = "report",
        Brief = "",
        State = "starting",
        Reason = "",
        Summary = null,
        SummaryPath = null;
    public bool DryRun;
    public int QuietFrom = -1,
        QuietTo = -1; // minutes of the day, -1 for none
    public DateTime Started,
        Ends;
    public int MaxOps = 400,
        Ops;
    public string ScopeMode = "all";
    public HashSet<int> Scope = new HashSet<int>(),
        Workers = new HashSet<int>();
    public List<string> Roots = new List<string>();
    public HashSet<string> Unticked = new HashSet<string>();
    public readonly Queue<DateTime> Refusals = new Queue<DateTime>(),
        PolicyRefusals = new Queue<DateTime>();
    public readonly Dictionary<string, int> SameType = new Dictionary<string, int>(); // session|text hash, how often
    public readonly Dictionary<string, int> SameAnswer = new Dictionary<string, int>(); // session|question hash, how often
    public readonly RateLimiter AnswersHour = new RateLimiter(60, TimeSpan.FromHours(1)),
        TypesHour = new RateLimiter(120, TimeSpan.FromHours(1)),
        NewHour = new RateLimiter(20, TimeSpan.FromHours(1));
    public readonly List<string> Log = new List<string>(); // for the panel: time, operation, session and result, never text
    public bool Active => State == "active";

    public bool InScope(int id)
    {
        if (id <= 0 || id == Root)
            return false;
        if (Workers.Contains(id))
            return true;
        return ScopeMode == "all" || Scope.Contains(id);
    }

    // The safe level does not run code that changed under this watcher without the user. editedIn and editedFiles: where it
    // said yes to an edit. trees: the state of each work folder at the start, or when the user last approved running it.
    // Never saved: after a restart nothing is known, so the user is asked.
    readonly HashSet<int> editedIn = new HashSet<int>();
    readonly List<string> editedFiles = new List<string>();
    readonly Dictionary<string, string> trees = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public void Edited(int session, string file)
    {
        lock (trees)
        {
            editedIn.Add(session);
            if (file != null)
                editedFiles.Add(file);
        }
    }

    public void TreeSeen(string top, string print, bool atStart)
    {
        if (top != null && print != null)
            lock (trees)
            {
                if (atStart && (editedIn.Count > 0 || trees.ContainsKey(top)))
                    return;
                trees[top] = print;
            }
    }

    const int MaxAskTrees = 200;

    // The user approves the code as it was when the question was asked, not what another session made of it meanwhile.
    readonly Dictionary<string, (string top, string print, bool remember)> askTrees = new Dictionary<string, (string, string, bool)>();

    public void AskedAt(string key, string top, string print, bool remember = true)
    {
        lock (trees)
        {
            if (askTrees.Count > MaxAskTrees)
                askTrees.Clear();
            askTrees[key] = (top, print, remember);
        }
    }

    // False when the code changed since the user was asked: do not run it on that Approve.
    public bool ApprovedAt(string key, string top, string print)
    {
        lock (trees)
        {
            if (!askTrees.Remove(key, out var t) || t.top == null || t.print == null)
                return true;
            if (t.top != top || t.print != print)
                return false;
            if (t.remember)
                trees[top] = print;
            return true;
        }
    }

    public bool CodeUnchanged(int session, string top, string print)
    {
        lock (trees)
            return top != null
                && print != null
                && !editedIn.Contains(session)
                && !editedFiles.Exists(f => UiAgentCore.Inside(f, top))
                && trees.TryGetValue(top, out string p)
                && p == print;
    }

    public object Info(DateTime now) =>
        new
        {
            id = Id,
            name = Name,
            root = Root,
            state = State,
            reason = Reason,
            autonomy = Autonomy,
            dryRun = DryRun,
            scope = ScopeMode,
            sessions = Scope.OrderBy(x => x).ToList(),
            workers = Workers.OrderBy(x => x).ToList(),
            ops = Ops,
            maxOps = MaxOps,
            minutesLeft = State == "saved" ? (int)SavedMinutes : Math.Max(0, (int)(Ends - now).TotalMinutes),
            label = Unattended ? "works on its own" : null,
            maxWorkers = MaxWorkers,
            shareFolder = ShareFolder,
            needsYou = Needs.Count + NeedsDropped,
            tasksOpen = OpenTaskCount,
            tasksTotal = Tasks.Count,
            resumesItself = State == "paused" && ResumeAt.HasValue,
            quiet = QuietFrom >= 0
                ? QuietFrom / 60 + ":" + (QuietFrom % 60).ToString("00") + "-" + QuietTo / 60 + ":" + (QuietTo % 60).ToString("00")
                : null,
            unticked = Unticked.OrderBy(x => x).ToList(),
        };
}

sealed partial class WatcherHub
{
    readonly object g = new object();
    readonly Dictionary<int, Watcher> byId = new Dictionary<int, Watcher>();
    int nextId = 1;
    public Func<DateTime> Now = () => DateTime.UtcNow;
    public Func<DateTime> LocalNow = () => DateTime.Now;
    public Action<Watcher, string> OnPause = (w, why) => { }; // the window shows a message
    public Action<Watcher> OnChange = w => { };
    public double? Usage5h; // use of the 5-hour plan limit in percent; null when unknown
    public const double UsagePause = 85,
        UsageNoNew = 70;
    public const int NoProgressMin = 30,
        HeartbeatMin = 10,
        StuckMin = 15,
        RefusalLimit = 30,
        PolicyLimit = 10,
        SameTypeLimit = 3,
        SameAnswerLimit = 5;
    const int MaxEvents = 2000,
        MaxLogLines = 200;

    // ---- The list of watchers ----
    public Watcher Create(
        string name,
        int root,
        string autonomy,
        bool dry,
        string scopeMode,
        IEnumerable<int> scope,
        IEnumerable<string> roots,
        IEnumerable<string> unticked,
        double hours,
        int maxOps,
        int quietFrom,
        int quietTo,
        string brief,
        int maxWorkers = 0,
        bool shareFolder = false
    )
    {
        Watcher w;
        lock (g)
        {
            foreach (var o in byId.Values)
                if (o.Root == root && (o.Active || o.State == "paused"))
                    throw new InvalidOperationException("that tab is already a watcher");
            var now = Now();
            bool own = autonomy == Watcher.Own;
            w = new Watcher
            {
                Id = nextId++,
                Name = name,
                Root = root,
                Autonomy = autonomy == "safe" || autonomy == "trusted" || own ? autonomy : "report",
                DryRun = dry,
                ScopeMode = scopeMode == "group" || scopeMode == "chosen" ? scopeMode : "all",
                Started = now,
                Ends = now.AddHours(Math.Max(0.1, Math.Min(own ? MaxHoursOwn : 24, hours <= 0 ? 8 : hours))),
                MaxOps = maxOps > 0 ? Math.Min(own ? MaxOpsOwn : 5000, maxOps) : 400,
                MaxWorkers = Math.Max(0, Math.Min(MaxWorkerSetting, maxWorkers)),
                ShareFolder = shareFolder,
                TaskChange = now,
                ProgressFrom = now,
                LastWake = now,
                QuietFrom = quietFrom,
                QuietTo = quietTo,
                Brief = brief ?? "",
                State = "active",
            };
            foreach (var s in scope ?? new int[0])
                if (s > 0 && s != root)
                    w.Scope.Add(s);
            foreach (var r in roots ?? new string[0])
                if (SafePath.IsLocalDrivePath(r))
                    w.Roots.Add(r);
            foreach (var u in unticked ?? new string[0])
                if (Array.IndexOf(WatchPolicy.HardIds, u) >= 0)
                    w.Unticked.Add(u);
            byId[w.Id] = w;
            lastChange = now;
            lastEventAt = now;
            Event(0, "watcher-start", w.Id);
        }
        Persist(w);
        return w;
    }

    public Watcher ForCaller(int session)
    {
        lock (g)
        {
            foreach (var w in byId.Values)
                if (w.Root == session && (w.Active || w.State == "paused" || w.State == "starting"))
                    return w;
            return null;
        }
    }

    // A session that a watcher steers may not steer others: it would carry the watcher past its own scope and rules.
    public bool Steered(int session)
    {
        lock (g)
            return byId.Values.Any(w =>
                w.Root != session && (w.Active || w.State == "paused" || w.State == "starting") && w.InScope(session)
            );
    }

    public volatile bool LoadFailed; // saved runs could not be read: any session may have been a watcher, so none may steer others

    // A watcher whose job is over keeps no powers, else it could leave its scope and rules by ending its own job.
    // A saved one counts only while its tab is still the same process.
    public bool WasWatcher(int session)
    {
        if (LoadFailed)
            return true;
        List<Watcher> l;
        lock (g)
            l = byId.Values.Where(w => w.Root == session).ToList();
        foreach (var w in l)
        {
            if (w.State != "saved" || w.RootKey == null)
                return true;
            string k = null;
            try
            {
                k = SessKey?.Invoke(session);
            }
            catch { }
            if (k == null || k == w.RootKey)
                return true;
        }
        return false;
    }

    public Watcher Get(int id)
    {
        lock (g)
            return byId.TryGetValue(id, out var w) ? w : null;
    }

    public List<Watcher> All()
    {
        lock (g)
            return byId.Values.ToList();
    }

    public bool AnyActive
    {
        get
        {
            lock (g)
                return byId.Values.Any(w => w.Active);
        }
    }

    public void End(Watcher w, string state, string why)
    {
        lock (g)
        {
            if (w.State == "done" || w.State == "stopped" || w.State == "expired")
                return;
            w.State = state;
            w.Reason = why ?? "";
            AddLog(w, "end " + state);
        }
        DropDecisions(w.Id, -1);
        Event(w.Root, "watcher-" + state, w.Id);
        Persist(w);
        OnChange(w);
    }

    public void Pause(Watcher w, string why)
    {
        lock (g)
        {
            if (!w.Active)
                return;
            w.State = "paused";
            w.PauseKind = "";
            w.ResumeAt = null;
            w.Reason = why;
            AddLog(w, "paused");
        }
        DropDecisions(w.Id, -1);
        Event(w.Root, "watcher-paused", w.Id);
        Persist(w);
        OnPause(w, why);
        OnChange(w);
    }

    public object InfoOf(Watcher w, DateTime now)
    {
        lock (g)
            lock (w.Workers)
                return w.Info(now);
    }

    public List<string> LogTail(Watcher w, int n)
    {
        lock (g)
            return w.Log.Skip(Math.Max(0, w.Log.Count - n)).ToList();
    }

    public bool Resume(Watcher w)
    {
        return Resume(w, false);
    }

    // byItself: after a pause for the plan limit. Checked again under the lock, so a pause by the user in between wins.
    bool Resume(Watcher w, bool byItself)
    {
        lock (g)
        {
            if (w.State != "paused")
                return false;
            if (byItself && !(w.Unattended && w.PauseKind == "usage" && w.ResumeAt.HasValue && Now() >= w.ResumeAt.Value && !InQuiet(w)))
                return false;
            var now = Now();
            if (now >= w.Ends)
                return false;
            DropDecisions(w.Id, -1);
            w.State = "active";
            w.Reason = "";
            w.Refusals.Clear();
            w.PolicyRefusals.Clear();
            w.SameType.Clear();
            w.SameAnswer.Clear();
            lastChange = now;
            AddLog(w, "resumed");
            w.PauseKind = "";
            w.ResumeAt = null;
            w.Nudges = 0;
            w.TaskChange = w.ProgressFrom = w.LastWake = now;
        }
        Persist(w);
        OnChange(w);
        return true;
    }

    public void Extend(Watcher w, double hours)
    {
        lock (g)
        {
            w.Ends = (w.Ends > Now() ? w.Ends : Now()).AddHours(Math.Max(0.5, Math.Min(8, hours)));
            AddLog(w, "extended");
        }
        Persist(w);
        OnChange(w);
    }

    public void SessionClosed(int id)
    {
        foreach (var w in All())
        {
            if (w.Root == id && w.State != "saved")
                End(w, "stopped", "the watcher tab was closed");
            else
                lock (g)
                    w.Hands.Remove(id);
        }
        DropDecisions(-1, id);
        Event(id, "ended", 0);
    }

    // ---- What the user decided about escalated questions, by a real click in the window ----
    // A decision belongs to one watcher and one question that was really asked. It is used once, within 2 minutes, and is
    // dropped when the watcher pauses or ends or the question goes away.
    public const int DecisionMinutes = 2;
    readonly Dictionary<string, (bool yes, DateTime at)> approvals = new Dictionary<string, (bool, DateTime)>();
    readonly HashSet<string> asked = new HashSet<string>();

    static string AskKey(int watcher, int session, string hash)
    {
        return watcher + "|" + session + "|" + hash;
    }

    public void OwnerDecided(int watcher, int session, string hash, bool yes)
    {
        lock (g)
        {
            string k = AskKey(watcher, session, hash);
            if (!asked.Remove(k) || !byId.TryGetValue(watcher, out var w) || !w.Active)
                return;
            approvals[k] = (yes, Now());
        }
    }

    // The user's decision for this exact question, or null when there is none or it is too old.
    public bool? TakeDecision(int watcher, int session, string hash)
    {
        lock (g)
        {
            string k = AskKey(watcher, session, hash);
            if (!approvals.TryGetValue(k, out var d))
                return null;
            approvals.Remove(k);
            var age = Now() - d.at;
            return age < TimeSpan.Zero || age > TimeSpan.FromMinutes(DecisionMinutes) ? (bool?)null : d.yes;
        }
    }

    // True the first time a question is escalated, so the window shows it once.
    public bool FirstAsk(int watcher, int session, string hash)
    {
        lock (g)
            return asked.Add(AskKey(watcher, session, hash));
    }

    // The window took the entry away without an answer: the same question may be asked again.
    public void AskGone(int watcher, int session, string hash)
    {
        lock (g)
            asked.Remove(AskKey(watcher, session, hash));
    }

    // -1 stands for any watcher or any session.
    void DropDecisions(int watcher, int session)
    {
        lock (g)
        {
            bool Hit(string k)
            {
                var p = k.Split('|');
                return (watcher < 0 || p[0] == watcher.ToString()) && (session < 0 || p[1] == session.ToString());
            }
            foreach (var k in approvals.Keys.Where(Hit).ToList())
                approvals.Remove(k);
            asked.RemoveWhere(Hit);
        }
    }

    // Asked right before a key press, because the user may have pressed Stop meanwhile. Null when it is still allowed.
    // ownerBrief: quiet hours do not hold back the brief that the user just started.
    public string StillOk(Watcher w, bool ownerBrief = false)
    {
        lock (g)
        {
            if (!w.Active)
                return "the watcher was " + (w.State == "paused" ? "paused" : "ended") + " meanwhile";
            if (Now() >= w.Ends)
                return "the watcher has ended (maximum runtime)";
            return !ownerBrief && InQuiet(w) ? "quiet hours started" : null;
        }
    }

    static void AddLog(Watcher w, string line)
    {
        w.Log.Add(DateTime.Now.ToString("HH:mm:ss") + " " + line);
        if (w.Log.Count > MaxLogLines)
            w.Log.RemoveAt(0);
    }

    public void Note(Watcher w, string line)
    {
        lock (g)
            AddLog(w, line);
        OnChange(w);
    }

    // ---- The gate for every operation of a watcher ----
    // Null to go on, else the refusal. kind: "act" (type, answer, new) or "look" (read, prompt, wait, watch, info).
    public string Gate(Watcher w, string op, string kind)
    {
        lock (g)
        {
            var now = Now();
            if (w.State == "paused")
                return "paused: " + w.Reason + " (the owner resumes it in the watcher panel)";
            if (!w.Active)
                return "the watcher has ended (" + w.State + (w.Reason.Length > 0 ? ": " + w.Reason : "") + ")";
            if (now >= w.Ends)
            {
                w.State = "expired";
                w.Reason = "the maximum runtime was reached";
                AddLog(w, "end expired");
                return "the watcher has ended (maximum runtime)";
            }
            if (op != "watch" && op != "watcher-info" && op != "watcher-done")
            {
                if (w.Ops >= w.MaxOps)
                {
                    w.State = "paused";
                    w.Reason = "the maximum number of actions (" + w.MaxOps + ") was reached";
                    AddLog(w, "paused");
                    return "paused: " + w.Reason;
                }
                w.Ops++;
            }
            var use = UsageFor(w);
            if (use.HasValue && use.Value >= UsagePause && kind == "act")
            {
                PauseUsage(w, use.Value);
                return "paused: " + w.Reason;
            }
            if (op == "new" && use.HasValue && use.Value >= UsageNoNew)
                return "refused: Claude usage (5-hour) is at " + Math.Round(use.Value) + "%: no new workers above " + UsageNoNew + "%";
            if (kind == "act" && InQuiet(w))
                return "refused: quiet hours (no typing, answering or new sessions now)";
            if (kind == "act")
                w.Nudges = 0; // it works, so reminders start again
            return null;
        }
    }

    public bool InQuiet(Watcher w)
    {
        if (w.QuietFrom < 0 || w.QuietTo < 0 || w.QuietFrom == w.QuietTo)
            return false;
        var l = LocalNow();
        int m = l.Hour * 60 + l.Minute;
        return w.QuietFrom < w.QuietTo ? m >= w.QuietFrom && m < w.QuietTo : m >= w.QuietFrom || m < w.QuietTo;
    }

    // Many refusals in a short time mean that the watcher runs in a loop.
    public void Refused(Watcher w, bool policy)
    {
        string why = null;
        lock (g)
        {
            var now = Now();
            w.Refusals.Enqueue(now);
            while (w.Refusals.Count > 0 && now - w.Refusals.Peek() > TimeSpan.FromMinutes(10))
                w.Refusals.Dequeue();
            if (policy)
            {
                w.PolicyRefusals.Enqueue(now);
                while (w.PolicyRefusals.Count > 0 && now - w.PolicyRefusals.Peek() > TimeSpan.FromMinutes(10))
                    w.PolicyRefusals.Dequeue();
            }
            if (w.Refusals.Count > RefusalLimit)
                why = "more than " + RefusalLimit + " refused actions in 10 minutes";
            else if (w.PolicyRefusals.Count > PolicyLimit)
                why = "more than " + PolicyLimit + " policy refusals in 10 minutes";
        }
        if (why != null)
            Pause(w, why);
    }

    // The same text typed into the same worker again and again is a task that fails in a loop.
    public string Typed(Watcher w, int session, string text)
    {
        string k = session + "|" + Hash(text);
        int n;
        lock (g)
        {
            w.SameType.TryGetValue(k, out n);
            w.SameType[k] = ++n;
        }
        if (n >= SameTypeLimit)
        {
            Pause(w, "the same task was typed into session " + session + " " + n + " times");
            return "paused: the same task was typed " + n + " times (a loop)";
        }
        return null;
    }

    // The same permission question that keeps coming back is a loop too.
    public string Answered(Watcher w, int session, string promptHash)
    {
        string k = session + "|" + promptHash;
        int n;
        lock (g)
        {
            w.SameAnswer.TryGetValue(k, out n);
            w.SameAnswer[k] = ++n;
        }
        if (n >= SameAnswerLimit)
        {
            Pause(w, "the same question in session " + session + " came back " + n + " times");
            return "paused: the same question came back " + n + " times (a loop)";
        }
        return null;
    }

    static string Hash(string s)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s ?? ""))).Substring(0, 16);
    }

    // ---- The event log, read by sequence number ----
    public sealed class Ev
    {
        public long Seq;
        public int Session;
        public string Kind;
        public int Watcher;
        public DateTime At;
    }

    readonly List<Ev> events = new List<Ev>();
    long seq;
    DateTime lastChange,
        lastEventAt;
    readonly Dictionary<int, (string state, DateTime since, bool stuckSent)> states = new Dictionary<int, (string, DateTime, bool)>();
    public long Seq
    {
        get
        {
            lock (g)
                return seq;
        }
    }

    public void Event(int session, string kind, int watcher)
    {
        lock (g)
        {
            lastEventAt = Now();
            AddEvent(session, kind, watcher, lastEventAt);
        }
    }

    // The caller holds the lock.
    void AddEvent(int session, string kind, int watcher, DateTime at)
    {
        events.Add(
            new Ev
            {
                Seq = ++seq,
                Session = session,
                Kind = kind,
                Watcher = watcher,
                At = at,
            }
        );
        if (events.Count > MaxEvents)
            events.RemoveRange(0, events.Count - MaxEvents);
        Monitor.PulseAll(g);
    }

    // The state of a session as the page reports it: idle, busy, asking, ended, new or gone.
    public void State(int session, string state)
    {
        lock (g)
        {
            var now = Now();
            if (states.TryGetValue(session, out var s) && s.state == state)
                return;
            states[session] = (state, now, false);
            lastChange = now;
        }
        if (state != "asking")
            DropDecisions(-1, session); // the question went away
        Event(session, state, 0);
    }

    public string StateOf(int session)
    {
        lock (g)
            return states.TryGetValue(session, out var s) ? s.state : "unknown";
    }

    // The events after the cursor in this watcher's scope; those of its own tab only when they are about the watcher.
    // "gap" says that older events are gone, so nothing is missed in silence.
    public object Watch(Watcher w, long cursor, int timeoutMs, Func<bool> stillOn)
    {
        var wallEnd = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        lock (g)
        {
            while (true)
            {
                var list = new List<object>();
                bool gap = events.Count > 0 && cursor > 0 && events[0].Seq > cursor + 1;
                foreach (var e in events)
                    if (
                        e.Seq > cursor
                        && (
                            e.Watcher == w.Id
                            || (
                                e.Watcher == 0 && (w.InScope(e.Session) || (e.Kind == "new" && w.ScopeMode == "all" && e.Session != w.Root))
                            )
                        )
                    )
                        list.Add(
                            new
                            {
                                seq = e.Seq,
                                session = e.Session,
                                kind = e.Kind,
                            }
                        );
                if (list.Count > 0 || gap || !w.Active || !stillOn())
                    return new
                    {
                        cursor = seq,
                        events = list,
                        gap,
                        watcher = w.State,
                        reason = w.Reason,
                    };
                int left = (int)(wallEnd - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0)
                    return new
                    {
                        cursor = seq,
                        events = list,
                        gap = false,
                        watcher = w.State,
                        reason = w.Reason,
                        timedOut = true,
                    };
                Monitor.Wait(g, Math.Min(left, 1000));
            }
        }
    }

    // The window calls this about every 30 seconds: heartbeat, stuck workers, no progress, end of the runtime.
    public void Tick()
    {
        var pauses = new List<(Watcher, string)>();
        var ends = new List<Watcher>();
        var wakes = new List<(Watcher, string)>();
        List<Watcher> resumed = new List<Watcher>(),
            finished = new List<Watcher>(),
            selfAsk = new List<Watcher>(),
            used = new List<Watcher>();
        lock (g)
        {
            var now = Now();
            foreach (var w in byId.Values.Where(x => x.Active))
            {
                if (now >= w.Ends)
                {
                    ends.Add(w);
                    continue;
                }
                foreach (var k in states.Keys.ToList())
                {
                    var s = states[k];
                    if (!w.InScope(k) || s.state != "busy")
                        continue;
                    if (now - s.since >= TimeSpan.FromMinutes(StuckMin * 2))
                    {
                        pauses.Add((w, "session " + k + " has been busy for " + StuckMin * 2 + " minutes (stuck)"));
                        continue;
                    }
                    if (!s.stuckSent && now - s.since >= TimeSpan.FromMinutes(StuckMin))
                    {
                        states[k] = (s.state, s.since, true);
                        AddEvent(k, "stuck", 0, now);
                    }
                }
                if (w.Unattended)
                    TickOwn(w, now, pauses, wakes, finished, selfAsk, used);
                if (!w.Active)
                    continue; // just paused for the usage limit
                var prog = w.Unattended && w.ProgressFrom > lastChange ? w.ProgressFrom : lastChange; // quiet hours do not count
                if (now - prog >= TimeSpan.FromMinutes(NoProgressMin) && now - w.Started >= TimeSpan.FromMinutes(NoProgressMin))
                    pauses.Add((w, "no session changed state for " + NoProgressMin + " minutes"));
                if (now - lastEventAt >= TimeSpan.FromMinutes(HeartbeatMin))
                {
                    AddEvent(0, "heartbeat", w.Id, now);
                    lastEventAt = now;
                }
            }
            TickPaused(resumed, ends);
        }
        foreach (var w in All())
            if (w.Active || w.State == "paused")
            {
                bool changed = FillKeys(w);
                if (changed || (Now() - w.SavedAt).TotalMinutes >= 5)
                {
                    w.SavedAt = Now();
                    Persist(w);
                }
            }
            else if (w.State != w.SavedState)
                Persist(w);
        foreach (var w in used)
        {
            DropDecisions(w.Id, -1);
            Event(w.Root, "watcher-paused", w.Id);
            Persist(w);
            if (!w.ResumeAt.HasValue)
                OnPause(w, w.Reason);
            OnChange(w);
        }
        foreach (var w in ends)
            End(w, "expired", "the maximum runtime was reached");
        foreach (var (w, why) in pauses)
            Pause(w, why);
        foreach (var w in finished)
            End(w, "done", "every task is done or blocked");
        foreach (var w in selfAsk)
            AddNeed(w, w.Root, "(the watcher's own tab)", "", "watcher-tab-asks");
        foreach (var w in resumed)
        {
            if (Resume(w, true))
            {
                Event(w.Root, "watcher-start", w.Id);
                OnWake(w, UsageText);
            }
        }
        foreach (var (w, text) in wakes)
            if (w.Active)
            {
                OnWake(w, text);
                Note(w, "reminder " + w.Nudges);
            }
    }
}
