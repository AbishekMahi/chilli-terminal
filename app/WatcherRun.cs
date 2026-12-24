using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// What a long watcher run needs, without window code (that is app/Watcher.cs). At the level "unattended" the allow rules are
// those of the safe level, and every other question is answered No and put on the "Needs you" list. Here are the task list,
// that list, saved runs (no powers until the user clicks Resume), the pause at the plan limit and the limit on workers.
sealed class WatchTask
{
    public int Id;
    public string Title = "",
        Check = "",
        Status = "todo",
        Note = "";
    public DateTime At;
}

sealed class WatchNeed
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Again;
    public int Session,
        Count = 1;
    public string Tool = "",
        Command = "",
        Reason = "";
    public DateTime At;
}

sealed class WatchHand
{
    public string Folder;
    public DateTime At;
}

sealed partial class Watcher
{
    public const string Own = "unattended";
    public bool Unattended => Autonomy == Own;
    const int MaxStepsPerSession = 50;
    readonly Dictionary<int, Dictionary<string, int>> again = new Dictionary<int, Dictionary<string, int>>(); // session, step, how often

    public bool AskAgain(int session, string step)
    {
        lock (again)
        {
            if (!again.TryGetValue(session, out var s) || s.Count > MaxStepsPerSession)
                again[session] = s = new Dictionary<string, int>(StringComparer.Ordinal);
            s.TryGetValue(step, out int n);
            if (n >= WatcherHub.MaxAgain)
                return false;
            s[step] = n + 1;
            return true;
        }
    }

    // A question could be checked: the count starts over.
    public void Checked(int session)
    {
        lock (again)
            again.Remove(session);
    }

    public string Key = Guid.NewGuid().ToString("N"); // the name of its file
    public readonly List<WatchTask> Tasks = new List<WatchTask>();
    public readonly List<WatchNeed> Needs = new List<WatchNeed>();
    public int NeedsDropped;
    public int MaxWorkers; // 0 decides by free memory
    public bool ShareFolder;
    public readonly Dictionary<int, WatchHand> Hands = new Dictionary<int, WatchHand>(); // the sessions it works with now; a negative id is being started
    public string PauseKind = ""; // "usage" for the plan limit
    public DateTime? ResumeAt; // when it resumes by itself, only for "unattended"
    public DateTime TaskChange,
        ProgressFrom,
        LastWake;
    public int Nudges;
    public bool SelfAskNoted;
    public DateTime SavedAt;
    public string SavedState;
    public double SavedMinutes;
    public string RootKey;
    public readonly Dictionary<int, string> Keys = new Dictionary<int, string>(); // session, identity of its shell process
    public bool OpenTasks => OpenTaskCount > 0;
    public int OpenTaskCount => Tasks.Count(t => t.Status == "todo" || t.Status == "doing");
}

sealed partial class WatcherHub
{
    public const int MaxTasks = 200,
        MaxNeeds = 200,
        MaxTitle = 300,
        MaxCheck = 500,
        MaxNote = 2000,
        MaxWorkerSetting = 8;
    public const double MaxHoursOwn = 72;
    public const int MaxOpsOwn = 20000;
    public const int IdleMin = 3,
        MaxNudges = 3,
        NoTaskHours = 4,
        ResetGraceMin = 1,
        HandGraceMin = 3,
        MinFreeMb = 1500;
    public static readonly string[] Statuses = { "todo", "doing", "done", "blocked" };
    public Func<int, string> SessKey = id => null; // process id and start time of the session's shell; null when unknown
    public Func<int, bool> Live = id => true; // Claude runs in that session; true when unknown
    public Func<int> FreeMb = () => -1; // free memory; -1 when unknown
    public Action<string, string> Store = (key, text) => { }; // writes the file of a run; throws when it fails
    public Action<Watcher, string> OnWake = (w, text) => { }; // types one of the fixed texts below into the watcher's own tab

    // ---- Fixed texts that Chilli types, never text from an agent ----
    // Claude sometimes writes a call into its record only after the question was answered, and waiting does not help. Such a
    // No says nothing about the step, so the worker may ask again, up to MaxAgain times for one step. Then the user decides.
    public const int MaxAgain = 3;
    public const string AgainText =
        "Chilli answered No only because it could not check that question in time, not because of what it does. Run exactly the same step again now, unchanged. This can happen a few times in a row; it is not a refusal.";

    // Refused only for its form: "do not try again" would stop work that is allowed.
    public const string SplitText =
        "Chilli answered No to that question because it joins several commands or uses shell signs, which cannot be checked as one. You may run the parts you need as separate simple commands, one per call. Each one is checked by itself; if one gets a No, do not try that one again and go on without it.";

    public static string NoTextFor(string reason)
    {
        return reason == "shell-syntax" || reason == "several-lines" ? SplitText : NoText;
    }

    public const string NoText =
        "Chilli answered No to that question: it needs the owner, who is away. It is on the owner's list. Do not try it again and do not get around it with another command. Find an allowed way to finish the task (one simple command at a time), or say that you are blocked and why, and stop.";
    public const string WakeText =
        "Chilli: you are the watcher and this run is still active. Continue: run chilli-cli ui tasks, then chilli-cli ui manage-status, and go on with the next open task. If every task is done or blocked, finish with chilli-cli ui watcher-done.";
    public const string UsageText =
        "Chilli: the usage limit has reset and this run is active again. Run chilli-cli ui tasks and chilli-cli ui manage-status, tell workers that stopped to continue, and go on with the next open task.";
    public const string ResumeText =
        "Chilli: the owner resumed this run after a restart. The saved task list is the truth: run chilli-cli ui watcher-info, chilli-cli ui tasks and chilli-cli ui manage-status first. Check what is already finished in the folders before you repeat a task that was \"doing\".";

    // ---- Task list ----
    static string CleanLines(string s, int max)
    {
        return string.Join("\n", (s ?? "").Split('\n').Select(l => TextClean.Clean(l, max)));
    }

    public static string TextProblem(string s, int max, bool oneLine, string what)
    {
        if (string.IsNullOrWhiteSpace(s))
            return what + " is empty";
        if (s.Length > max)
            return what + " is longer than " + max + " characters";
        for (int i = 0; i < s.Length; i++)
        {
            // Half characters, and the invisible "tag" characters that can hide instructions.
            if (!char.IsSurrogate(s[i]))
                continue;
            if (
                !char.IsHighSurrogate(s[i])
                || i + 1 >= s.Length
                || !char.IsLowSurrogate(s[i + 1])
                || char.ConvertToUtf32(s[i], s[i + 1]) >= 0xE0000
            )
                return what + " contains control or invisible characters";
            i++;
        }
        foreach (char c in s)
            if ((c < 0x20 && (oneLine || (c != '\n' && c != '\t'))) || (c >= 0x7f && c <= 0x9f) || TextClean.IsInvisible(c))
                return what + " contains control or invisible characters";
        return null;
    }

    public object TaskList(Watcher w)
    {
        lock (g)
            return new
            {
                tasks = TasksOut(w),
                open = w.OpenTaskCount,
                needsYou = w.Needs.Count,
            };
    }

    static object[] TasksOut(Watcher w)
    {
        return w
            .Tasks.Select(t =>
                (object)
                    new
                    {
                        id = t.Id,
                        title = t.Title,
                        doneWhen = t.Check,
                        status = t.Status,
                        note = t.Note,
                    }
            )
            .ToArray();
    }

    public object[] TasksFor(Watcher w)
    {
        lock (g)
            return TasksOut(w);
    }

    public object[] NeedsFor(Watcher w)
    {
        lock (g)
            return w
                .Needs.Select(n =>
                    (object)
                        new
                        {
                            session = n.Session,
                            tool = n.Tool,
                            command = n.Command,
                            reason = n.Reason,
                            count = n.Count,
                            at = n.At.ToLocalTime().ToString("dd MMM HH:mm"),
                        }
                )
                .ToArray();
    }

    // Null when the task was added and saved.
    public string AddTask(Watcher w, string title, string check, out int id)
    {
        id = 0;
        string bad =
            TextProblem(title, MaxTitle, true, "the title")
            ?? (string.IsNullOrEmpty(check) ? null : TextProblem(check, MaxCheck, true, "the \"done when\" check"));
        if (bad != null)
            return bad;
        WatchTask t;
        lock (g)
        {
            if (w.Tasks.Count >= MaxTasks)
                return "at most " + MaxTasks + " tasks";
            t = new WatchTask
            {
                Id = w.Tasks.Count == 0 ? 1 : w.Tasks.Max(x => x.Id) + 1,
                Title = title.Trim(),
                Check = (check ?? "").Trim(),
                At = Now(),
            };
            w.Tasks.Add(t);
            id = t.Id;
        }
        if (Persist(w, SaveMaxTasks))
        {
            OnChange(w);
            return null;
        }
        lock (g)
            w.Tasks.Remove(t);
        return "the task list could not be saved to disk";
    }

    // The watcher may change the status and the note, never the title or the check.
    public string SetTask(Watcher w, int id, string status, string note)
    {
        if (status != null && Array.IndexOf(Statuses, status) < 0)
            return "the status must be todo, doing, done or blocked";
        if (note != null)
        {
            string bad = TextProblem(note, MaxNote, false, "the note");
            if (bad != null)
                return bad;
        }
        WatchTask t;
        string oldStatus,
            oldNote;
        DateTime oldAt,
            oldChange;
        int oldNudges;
        lock (g)
        {
            t = w.Tasks.FirstOrDefault(x => x.Id == id);
            if (t == null)
                return "no task " + id;
            if ((status == "done" || status == "blocked") && status != t.Status && note == null)
                return status == "done" ? "done needs a note: how the \"done when\" check was met" : "blocked needs a note: why";
            oldStatus = t.Status;
            oldNote = t.Note;
            oldAt = t.At;
            oldChange = w.TaskChange;
            oldNudges = w.Nudges;
            if (status != null && status != t.Status)
            {
                t.Status = status;
                w.TaskChange = Now();
                w.Nudges = 0;
            }
            if (note != null)
                t.Note = note;
            t.At = Now();
        }
        if (Persist(w, SaveMaxTasks))
        {
            OnChange(w);
            return null;
        }
        lock (g)
        {
            t.Status = oldStatus;
            t.Note = oldNote;
            t.At = oldAt;
            w.TaskChange = oldChange;
            w.Nudges = oldNudges;
        }
        return "the task list could not be saved to disk";
    }

    // ---- The "Needs you" list ----
    public void AddNeed(Watcher w, int session, string tool, string command, string reason)
    {
        tool = TextClean.Clean(tool ?? "", 60);
        reason = TextClean.Clean(reason ?? "", 60);
        command = string.Join("\n", (command ?? "").Split('\n').Take(20).Select(l => TextClean.Clean(l, 300)));
        if (command.Length > 1000)
            command = command.Substring(0, 1000);
        lock (g)
        {
            var old = w.Needs.FirstOrDefault(n => n.Session == session && n.Tool == tool && n.Command == command && n.Reason == reason);
            if (old != null)
            {
                old.Count++;
                old.At = Now();
            }
            else if (w.Needs.Count >= MaxNeeds)
                w.NeedsDropped++;
            else
                w.Needs.Add(
                    new WatchNeed
                    {
                        Session = session,
                        Tool = tool,
                        Command = command,
                        Reason = reason,
                        At = Now(),
                    }
                );
        }
        Persist(w);
        OnChange(w);
    }

    public void ClearNeeds(Watcher w)
    {
        lock (g)
        {
            w.Needs.Clear();
            w.NeedsDropped = 0;
        }
        Persist(w);
        OnChange(w);
    }

    // ---- Plan limit ----
    public DateTime? UsageReset; // when the 5-hour limit resets, as Claude reported it; null when unknown

    public void SetUsage(double? five, double resetUnix)
    {
        lock (g)
        {
            Usage5h = five;
            UsageReset = null;
            if (five.HasValue && resetUnix > 0 && resetUnix < 1e11)
                UsageReset = DateTime.UnixEpoch.AddSeconds(resetUnix);
        }
    }

    // A figure from before the reset says nothing after it. Only the unattended level uses that.
    double? UsageFor(Watcher w)
    {
        return w.Unattended && UsageReset.HasValue && Now() >= UsageReset.Value ? null : Usage5h;
    }

    // The caller holds the lock.
    void PauseUsage(Watcher w, double used)
    {
        w.State = "paused";
        w.PauseKind = "usage";
        w.ResumeAt = null;
        var now = Now();
        if (w.Unattended && UsageReset.HasValue && UsageReset.Value > now && UsageReset.Value <= now.AddHours(6))
            w.ResumeAt = UsageReset.Value.AddMinutes(ResetGraceMin);
        w.Reason =
            "Claude usage (5-hour) is at "
            + Math.Round(used)
            + "%: "
            + (w.ResumeAt.HasValue ? "resumes by itself at " + w.ResumeAt.Value.ToLocalTime().ToString("HH:mm") : "resume after the reset");
        AddLog(w, "paused");
    }

    // The user pressed "Keep paused": it no longer resumes by itself.
    public void KeepPaused(Watcher w)
    {
        lock (g)
        {
            if (w.State != "paused")
                return;
            w.PauseKind = "";
            w.ResumeAt = null;
            w.Reason = "paused by the owner";
            AddLog(w, "kept paused");
        }
        Persist(w);
        OnChange(w);
    }

    // ---- Parallel workers ----
    public static int AutoWorkers(int freeMb)
    {
        return freeMb <= 0 ? 1 : Math.Max(1, Math.Min(4, (freeMb - 2048) / 1024));
    }

    // The folder with .git that a path belongs to (a worktree counts as its own), else the folder itself.
    public static string FolderKey(string path, out bool git)
    {
        git = false;
        try
        {
            if (string.IsNullOrEmpty(path) || !SafePath.IsLocalDrivePath(path))
                return null;
            if (Os.Mac)
            {
                string m = Os.NoEnd(Path.GetFullPath(path));
                for (string c = m; c != null; c = Path.GetDirectoryName(c))
                    if (Directory.Exists(Path.Combine(c, ".git")) || File.Exists(Path.Combine(c, ".git")))
                    {
                        git = true;
                        return c;
                    }
                return m;
            }
            string full = Path.GetFullPath(path).TrimEnd('\\');
            for (string c = full + (full.EndsWith(":") ? "\\" : ""); c != null; c = Path.GetDirectoryName(c))
                if (Directory.Exists(Path.Combine(c, ".git")) || File.Exists(Path.Combine(c, ".git")))
                {
                    git = true;
                    return c.TrimEnd('\\');
                }
            return full;
        }
        catch
        {
            return null;
        }
    }

    static bool SameFolder(string a, string b)
    {
        string ka = FolderKey(a, out bool ga),
            kb = FolderKey(b, out bool gb);
        if (ka == null || kb == null)
            return true;
        return ga && gb
            ? string.Equals(ka, kb, StringComparison.OrdinalIgnoreCase)
            : UiAgentCore.Inside(ka, kb) || UiAgentCore.Inside(kb, ka);
    }

    // Takes a place for a worker before it starts (id 0) or before the first task goes into an open session. Null when it
    // got one. Checked and taken under one lock, so two calls at once cannot both get the last place.
    public string Reserve(Watcher w, int id, string folder, out int token)
    {
        token = id;
        if (!w.Unattended)
            return null;
        int free = -1;
        try
        {
            free = FreeMb();
        }
        catch { }
        List<int> ids;
        lock (g)
        {
            if (id > 0 && w.Hands.ContainsKey(id))
                return null;
            ids = w.Hands.Keys.Where(x => x > 0).ToList();
        }
        var dead = new HashSet<int>();
        foreach (int x in ids)
        {
            try
            {
                if (!Live(x))
                    dead.Add(x);
            }
            catch { }
        }
        lock (g)
        {
            foreach (int x in dead)
                if (w.Hands.TryGetValue(x, out var hd) && Now() - hd.At > TimeSpan.FromMinutes(HandGraceMin))
                    w.Hands.Remove(x); // Claude has ended there
            int max = w.MaxWorkers > 0 ? w.MaxWorkers : AutoWorkers(free);
            if (w.Hands.Count >= max)
                return "at most "
                    + max
                    + " workers at once"
                    + (w.MaxWorkers > 0 ? "" : " (by free memory)")
                    + ": give the next task to a worker that is idle ("
                    + string.Join(", ", w.Hands.Keys.Where(x => x > 0).OrderBy(x => x))
                    + ")";
            if (id <= 0 && w.Hands.Count > 0 && free < MinFreeMb)
                return "not enough free memory for one more worker: use the ones that are open";
            if (!w.ShareFolder)
                foreach (var kv in w.Hands)
                    if (SameFolder(folder, kv.Value.Folder))
                        return "worker "
                            + (kv.Key > 0 ? kv.Key.ToString() : "(starting)")
                            + " already works in that git folder: give it the task when it is idle, or use another folder / git worktree";
            if (id <= 0)
            {
                token = -1;
                while (w.Hands.ContainsKey(token))
                    token--;
            }
            w.Hands[token] = new WatchHand { Folder = folder, At = Now() };
            return null;
        }
    }

    public void Started(Watcher w, int token, int id)
    {
        lock (g)
            if (w.Hands.TryGetValue(token, out var hd))
            {
                w.Hands.Remove(token);
                if (id > 0)
                    w.Hands[id] = hd;
            }
    }

    // ---- What Tick adds for this level. The caller holds the lock. ----
    void TickOwn(
        Watcher w,
        DateTime now,
        List<(Watcher, string)> pauses,
        List<(Watcher, string)> wakes,
        List<Watcher> finished,
        List<Watcher> selfAsk,
        List<Watcher> used
    )
    {
        if (InQuiet(w))
        {
            w.ProgressFrom = w.TaskChange = now;
            return;
        }
        var u = UsageFor(w);
        if (u.HasValue && u.Value >= UsagePause)
        {
            PauseUsage(w, u.Value);
            used.Add(w);
            return;
        }
        if (w.OpenTasks && now - w.TaskChange >= TimeSpan.FromHours(NoTaskHours))
        {
            pauses.Add((w, "no task was finished or started for " + NoTaskHours + " hours"));
            return;
        }
        if (!states.TryGetValue(w.Root, out var s))
            return;
        if (s.state != "asking")
            w.SelfAskNoted = false;
        if (now - s.since < TimeSpan.FromMinutes(IdleMin))
            return;
        if (s.state == "asking" && !w.SelfAskNoted)
        {
            w.SelfAskNoted = true;
            selfAsk.Add(w);
        }
        if (s.state != "idle" || now - w.LastWake < TimeSpan.FromMinutes(IdleMin))
            return;
        if (w.Tasks.Count > 0 && !w.OpenTasks && w.Nudges > 0)
        {
            finished.Add(w);
            return;
        }
        if (w.Nudges >= MaxNudges)
        {
            pauses.Add((w, "the watcher stopped working and did not react to " + MaxNudges + " reminders"));
            return;
        }
        w.Nudges++;
        w.LastWake = now;
        wakes.Add((w, WakeText));
    }

    void TickPaused(List<Watcher> resumed, List<Watcher> ends)
    {
        var now = Now();
        foreach (
            var w in byId.Values.Where(x =>
                x.State == "paused" && x.Unattended && x.PauseKind == "usage" && x.ResumeAt.HasValue && now >= x.ResumeAt.Value
            )
        )
        {
            if (now >= w.Ends)
            {
                ends.Add(w);
                continue;
            }
            if (InQuiet(w))
                continue;
            var u = UsageFor(w);
            if (u.HasValue && u.Value >= UsagePause)
            {
                PauseUsage(w, u.Value); // the new report is high too: wait for its reset
                continue;
            }
            resumed.Add(w);
        }
    }

    // ---- Saved runs ----
    readonly object saveLock = new object();

    // Notes which processes the sessions are while they are open. True when it learned something new.
    bool FillKeys(Watcher w)
    {
        if (w.State == "saved")
            return false;
        List<int> ids;
        lock (g)
        {
            lock (w.Workers)
                ids = w
                    .Workers.Concat(w.Scope)
                    .Concat(w.Hands.Keys.Where(x => x > 0))
                    .Where(x => !w.Keys.ContainsKey(x))
                    .Distinct()
                    .ToList();
            if (w.RootKey == null)
                ids.Add(w.Root);
        }
        bool learned = false;
        foreach (int id in ids)
        {
            string k = null;
            try
            {
                k = SessKey(id);
            }
            catch { }
            if (k == null)
                continue;
            learned = true;
            lock (g)
            {
                if (id == w.Root)
                    w.RootKey = k;
                else
                    w.Keys[id] = k;
            }
        }
        return learned;
    }

    public const int SaveMax = 1000000,
        SaveMaxTasks = 900000; // bytes; the reader takes 1 MiB. Task changes stop earlier, so that a later "stopped" still fits

    public bool HasHand(Watcher w, int id)
    {
        lock (g)
            return w.Hands.ContainsKey(id);
    }

    public bool Persist(Watcher w, int max = SaveMax)
    {
        try
        {
            lock (saveLock)
            {
                FillKeys(w);
                string t;
                string st;
                lock (g)
                {
                    t = Save(w);
                    st = w.State;
                }
                if (Encoding.UTF8.GetByteCount(t) > max)
                    return false;
                Store(w.Key, t);
                w.SavedState = st;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    static readonly JsonSerializerOptions SaveJson = new JsonSerializerOptions(JsonSerializerOptions.Default)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // for a file, not for a page
    };

    string Save(Watcher w)
    {
        var o = new JsonObject
        {
            ["name"] = w.Name,
            ["autonomy"] = w.Autonomy,
            ["dry"] = w.DryRun,
            ["scopeMode"] = w.ScopeMode,
            ["brief"] = w.Brief,
            ["quietFrom"] = w.QuietFrom,
            ["quietTo"] = w.QuietTo,
            ["maxOps"] = w.MaxOps,
            ["ops"] = w.Ops,
            ["minutes"] = w.State == "saved" ? w.SavedMinutes : Math.Max(0, (w.Ends - Now()).TotalMinutes),
            ["maxWorkers"] = w.MaxWorkers,
            ["share"] = w.ShareFolder,
            ["state"] = w.State,
            ["reason"] = w.Reason,
            ["root"] = w.Root,
            ["rootKey"] = w.RootKey,
            ["needsDropped"] = w.NeedsDropped,
            ["at"] = Now().ToString("o"),
        };
        JsonArray Arr(IEnumerable<string> l)
        {
            var a = new JsonArray();
            foreach (var x in l)
                a.Add(x);
            return a;
        }
        o["roots"] = Arr(w.Roots);
        o["unticked"] = Arr(w.Unticked.OrderBy(x => x));
        var sc = new JsonArray();
        foreach (int id in w.Scope)
            if (w.Keys.TryGetValue(id, out var k))
                sc.Add(new JsonObject { ["id"] = id, ["key"] = k });
        o["scope"] = sc;
        var wk = new JsonArray();
        lock (w.Workers)
            foreach (int id in w.Workers)
                if (w.Keys.TryGetValue(id, out var k))
                    wk.Add(new JsonObject { ["id"] = id, ["key"] = k });
        o["workers"] = wk;
        var hs = new JsonArray();
        foreach (var kv in w.Hands)
            if (w.Keys.TryGetValue(kv.Key, out var k))
                hs.Add(
                    new JsonObject
                    {
                        ["id"] = kv.Key,
                        ["key"] = k,
                        ["folder"] = kv.Value.Folder,
                    }
                );
        o["hands"] = hs;
        var ts = new JsonArray();
        foreach (var t in w.Tasks)
            ts.Add(
                new JsonObject
                {
                    ["id"] = t.Id,
                    ["title"] = t.Title,
                    ["check"] = t.Check,
                    ["status"] = t.Status,
                    ["note"] = t.Note,
                }
            );
        o["tasks"] = ts;
        var ns = new JsonArray();
        foreach (var n in w.Needs)
            ns.Add(
                new JsonObject
                {
                    ["session"] = n.Session,
                    ["tool"] = n.Tool,
                    ["command"] = n.Command,
                    ["reason"] = n.Reason,
                    ["count"] = n.Count,
                    ["at"] = n.At.ToString("o"),
                }
            );
        o["needs"] = ns;
        // Never more than can be read back: the oldest "Needs you" entries are left out and counted.
        string t0 = o.ToJsonString(SaveJson);
        int left = w.NeedsDropped;
        while (Encoding.UTF8.GetByteCount(t0) > SaveMaxTasks && ns.Count > 0)
        {
            for (int i = 0; i < 20 && ns.Count > 0; i++)
            {
                ns.RemoveAt(0);
                left++;
            }
            o["needsDropped"] = left;
            t0 = o.ToJsonString(SaveJson);
        }
        return t0;
    }

    // A run from disk. It is shown in the panel but has no powers: ForCaller never returns one with the state "saved".
    // sealedOk: the file is exactly as Chilli wrote it. If not, its lists are shown and it can never be resumed.
    public Watcher Restore(string key, string text, bool sealedOk)
    {
        JsonElement r;
        using (var d = JsonDocument.Parse(text))
            r = d.RootElement.Clone();
        string S(JsonElement e, string k, int max)
        {
            return e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
                ? (v.GetString().Length > max ? v.GetString().Substring(0, max) : v.GetString())
                : "";
        }
        int N(JsonElement e, string k, int def = 0)
        {
            return e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int x) ? x : def;
        }
        bool B(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        }
        IEnumerable<JsonElement> A(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Take(1000).ToList()
                : new List<JsonElement>();
        }
        string aut = S(r, "autonomy", 20),
            was = S(r, "state", 20),
            sm = S(r, "scopeMode", 10);
        double min = r.TryGetProperty("minutes", out var mv) && mv.ValueKind == JsonValueKind.Number ? mv.GetDouble() : 0;
        var w = new Watcher
        {
            Key = key,
            Name = TextClean.Clean(S(r, "name", 200), 60),
            Brief = S(r, "brief", FirstMessage.Max),
            DryRun = B("dry"),
            ScopeMode = sm == "all" || sm == "group" ? sm : "chosen",
            // The user confirmed "trusted" by typing the name. One click cannot give it back, so it returns as "safe".
            Autonomy =
                aut == Watcher.Own ? aut
                : aut == "safe" || aut == "trusted" ? "safe"
                : "report",
            QuietFrom = N(r, "quietFrom", -1),
            QuietTo = N(r, "quietTo", -1),
            MaxOps = Math.Max(1, Math.Min(aut == Watcher.Own ? MaxOpsOwn : 5000, N(r, "maxOps", 400))),
            Ops = Math.Max(0, N(r, "ops")),
            MaxWorkers = Math.Max(0, Math.Min(MaxWorkerSetting, N(r, "maxWorkers"))),
            ShareFolder = B("share"),
            NeedsDropped = Math.Max(0, N(r, "needsDropped")),
            SavedMinutes = Math.Max(0, Math.Min(aut == Watcher.Own ? MaxHoursOwn * 60 : 24 * 60, min)),
            Root = N(r, "root"),
            RootKey = S(r, "rootKey", 60),
        };
        if (w.RootKey.Length == 0)
            w.RootKey = null;
        foreach (var x in A("roots"))
            if (x.ValueKind == JsonValueKind.String && SafePath.IsLocalDrivePath(x.GetString()))
                w.Roots.Add(x.GetString());
        foreach (var x in A("unticked"))
            if (x.ValueKind == JsonValueKind.String && Array.IndexOf(WatchPolicy.HardIds, x.GetString()) >= 0)
                w.Unticked.Add(x.GetString());
        foreach (var (list, set) in new[] { ("scope", w.Scope), ("workers", w.Workers) })
        foreach (var x in A(list))
        {
            int id = N(x, "id");
            string k = S(x, "key", 60);
            if (id > 0 && k.Length > 0)
            {
                set.Add(id);
                w.Keys[id] = k;
            }
        }
        foreach (var x in A("hands"))
        {
            int id = N(x, "id");
            if (id > 0 && S(x, "key", 60).Length > 0)
            {
                w.Hands[id] = new WatchHand { Folder = S(x, "folder", 1024), At = Now() };
                w.Keys[id] = S(x, "key", 60);
            }
        }
        foreach (var x in A("tasks").Take(MaxTasks))
        {
            string st = S(x, "status", 10);
            w.Tasks.Add(
                new WatchTask
                {
                    Id = N(x, "id"),
                    Title = TextClean.Clean(S(x, "title", MaxTitle), MaxTitle),
                    Check = TextClean.Clean(S(x, "check", MaxCheck), MaxCheck),
                    Note = CleanLines(S(x, "note", MaxNote), MaxNote),
                    Status = Array.IndexOf(Statuses, st) >= 0 ? st : "todo",
                    At = Now(),
                }
            );
        }
        foreach (var x in A("needs").Take(MaxNeeds))
            w.Needs.Add(
                new WatchNeed
                {
                    Session = N(x, "session"),
                    Tool = TextClean.Clean(S(x, "tool", 60), 60),
                    Command = CleanLines(S(x, "command", 1000), 1000),
                    Reason = TextClean.Clean(S(x, "reason", 60), 60),
                    Count = Math.Max(1, N(x, "count", 1)),
                    At = DateTime.TryParse(S(x, "at", 40), null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
                        ? at
                        : Now(),
                }
            );
        if (was == "done" || was == "stopped" || was == "expired")
        {
            w.State = was;
            w.Reason = TextClean.Clean(S(r, "reason", 200), 200);
        }
        else if (!sealedOk)
        {
            w.State = "stopped";
            w.Reason = "its saved file was changed outside Chilli: start a new watcher";
        }
        else if (w.SavedMinutes < 1 || w.Roots.Count == 0)
        {
            w.State = "expired";
            w.Reason = "the maximum runtime was reached";
        }
        else
        {
            w.State = "saved";
            w.Reason = "Chilli was closed: it has no powers until you resume it";
        }
        lock (g)
        {
            w.Id = nextId++;
            w.Started = w.Ends = w.TaskChange = w.ProgressFrom = Now();
            byId[w.Id] = w;
            w.SavedState = w.State;
        }
        return w;
    }

    // Only after a click of the user. root is its old tab when that is still the same process, else a new Claude tab.
    // Sessions come back only when their shell is still the same process, because ids are used again after a restart.
    public bool ResumeSaved(Watcher w, int root, out List<int> adopted)
    {
        adopted = new List<int>();
        string rk = null;
        try
        {
            rk = SessKey(root);
        }
        catch { }
        List<KeyValuePair<int, string>> keys;
        lock (g)
            keys = w.Keys.ToList();
        var same = new HashSet<int>();
        foreach (var kv in keys)
        {
            try
            {
                if (kv.Key != root && kv.Value == SessKey(kv.Key))
                    same.Add(kv.Key);
            }
            catch { }
        }
        lock (g)
        {
            if (w.State != "saved" || root <= 0)
                return false;
            foreach (var o in byId.Values)
                if (o != w && o.Root == root && (o.Active || o.State == "paused"))
                    return false;
            var now = Now();
            lock (w.Workers)
            {
                w.Workers.IntersectWith(same);
                adopted.AddRange(w.Workers);
            }
            w.Scope.IntersectWith(same);
            foreach (int id in w.Hands.Keys.Where(x => !same.Contains(x)).ToList())
                w.Hands.Remove(id);
            foreach (int id in w.Keys.Keys.Where(x => !same.Contains(x)).ToList())
                w.Keys.Remove(id);
            w.Root = root;
            w.RootKey = rk;
            w.Started = w.TaskChange = w.ProgressFrom = w.LastWake = now;
            w.Ends = now.AddMinutes(w.SavedMinutes);
            w.State = "active";
            w.Reason = "";
            w.PauseKind = "";
            w.ResumeAt = null;
            w.Nudges = 0;
            lastChange = lastEventAt = now;
            AddLog(w, "resumed after a restart");
        }
        Event(0, "watcher-start", w.Id);
        Persist(w);
        OnChange(w);
        return true;
    }
}
