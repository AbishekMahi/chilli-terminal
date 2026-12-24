using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

// Long unattended runs (app\WatcherRun.cs + the gate in app\UiDriveCore.cs) with a fake clock, disk and page.
static class WatcherRunTests
{
    static JsonElement J(string s)
    {
        using (var d = JsonDocument.Parse(s))
            return d.RootElement.Clone();
    }

    static string Err(string r)
    {
        var e = J(r);
        return e.GetProperty("ok").GetBoolean() ? "ok" : e.GetProperty("error").GetString();
    }

    static string Msg(string r)
    {
        var e = J(r);
        return e.TryGetProperty("message", out var m) ? m.GetString() : "";
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        string top = Path.Combine(Path.GetTempPath(), "chilli-run-test-" + Environment.ProcessId),
            g1 = Path.Combine(top, "g1"),
            g2 = Path.Combine(top, "g2"),
            sub = Path.Combine(g1, "src");
        foreach (var d in new[] { Path.Combine(g1, ".git"), g2, sub })
            Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(g2, ".git"), "gitdir: x"); // g2 = a worktree
        var roots = new List<string> { top };
        var now = new DateTime(2026, 12, 23, 1, 0, 0, DateTimeKind.Utc);
        var local = new DateTime(2026, 12, 23, 12, 0, 0);
        double Unix(DateTime t) => (t - DateTime.UnixEpoch).TotalSeconds;
        var disk = new Dictionary<string, string>();
        var keys = new Dictionary<int, string>();
        var wakes = new List<string>();
        int free = 16000;
        bool diskOk = true;
        WatcherHub NewHub() =>
            new WatcherHub
            {
                Now = () => now,
                LocalNow = () => local,
                Store = (k, t) =>
                {
                    if (!diskOk)
                        throw new IOException("full");
                    disk[k] = t;
                },
                SessKey = id => keys.TryGetValue(id, out var k) ? k : null,
                FreeMb = () => free,
                OnWake = (ww, t) => wakes.Add(ww.Root + ":" + t),
            };
        Watcher Mk(
            WatcherHub hb,
            int root,
            string aut = "unattended",
            int workers = 2,
            double hours = 72,
            int ops = 20000,
            bool share = false
        ) => hb.Create("run", root, aut, false, "chosen", new int[0], roots, null, hours, ops, -1, -1, "brief", workers, share);

        // limits
        var hub = NewHub();
        var w = Mk(hub, 2);
        T(
            "auto: up to 72 hours and 20000 actions for this level",
            () =>
                (w.Ends - now).TotalHours == 72
                && w.MaxOps == 20000
                && (Mk(NewHub(), 2, hours: 999, ops: 999999).Ends - now).TotalHours == 72
        );
        T(
            "auto: the other levels keep 24 hours / 5000 actions",
            () =>
            {
                var o = Mk(NewHub(), 2, "safe");
                return (o.Ends - now).TotalHours == 24 && o.MaxOps == 5000 && !o.Unattended;
            }
        );
        T(
            "auto: a missing or misspelt level is still report-only",
            () => Mk(NewHub(), 2, "Unattended").Autonomy == "report" && Mk(NewHub(), 2, null).Autonomy == "report"
        );

        // The pipe: escalate never becomes yes
        string tool = "Bash command",
            cmd = "npm test",
            red = "false",
            kind = "tool",
            pageAns = null;
        int caller = 2,
            opens = 100,
            escal = 0;
        bool typeOk = true,
            newOk = true;
        var pressed = new List<string>();
        var queued = new List<string>();
        var folders = new Dictionary<int, string>
        {
            [4] = g1,
            [5] = sub,
            [6] = g2,
        };
        var host = new UiAgentHost
        {
            Enabled = () => true,
            TypeOn = () => true,
            AnswerOn = () => true,
            ReadOn = () => true,
            Now = () => now,
            CallerSession = p => caller,
            Received = id => 1,
            IsMade = id => false,
            StartCwd = id => folders.TryGetValue(id, out var f) ? f : null,
            Hub = hub,
            ClaudeLive = id => true,
            MadeLive = () => 0,
            Escalate = (a1, a2, a3, a4, a5, a6) => escal++,
            QueueMessage = (id, m, c) => queued.Add(id + ":" + m),
            SaveSummary = (a1, a2) => "C:\\x.md",
            Page = (op, a) =>
            {
                if (op == "prompt")
                    return new JsonObject
                    {
                        ["ok"] = true,
                        ["data"] =
                            kind != "tool"
                                ? new JsonObject { ["kind"] = kind }
                                : new JsonObject
                                {
                                    ["kind"] = "tool",
                                    ["tool"] = tool,
                                    ["question"] = "Do you want to proceed?",
                                    ["command"] = new JsonArray(cmd),
                                    ["redacted"] = JsonNode.Parse(red),
                                    ["promptHash"] = "00112233445566",
                                },
                    }.ToJsonString();
                if (op == "answer")
                {
                    if (pageAns != null)
                        return pageAns;
                    pressed.Add(a["choice"].GetValue<string>());
                    return "{\"ok\":true,\"data\":{\"option\":1,\"qlen\":23,\"tool\":\"Bash command\"}}";
                }
                if (op == "status")
                    return "{\"ok\":true,\"data\":{\"state\":\"idle\",\"kind\":\"claude\"}}";
                if (op == "new")
                    return newOk
                        ? "{\"ok\":true,\"data\":{\"newSession\":" + (++opens) + "}}"
                        : "{\"ok\":false,\"error\":\"refused\",\"message\":\"no\"}";
                return typeOk ? "{\"ok\":true,\"data\":{}}" : "{\"ok\":false,\"error\":\"refused\",\"message\":\"busy\"}";
            },
        };
        var srv = new UiAgentServer(host, "unused");
        void Reset()
        {
            w.PolicyRefusals.Clear();
            w.Refusals.Clear();
            w.SameAnswer.Clear();
            w.SameType.Clear();
            pressed.Clear();
            queued.Clear();
            now = now.AddMinutes(2);
        }
        string A(string choice) =>
            srv.Handle("{\"op\":\"answer\",\"session\":4,\"choice\":\"" + choice + "\",\"promptHash\":\"00112233445566\"}", 1);
        w.Workers.Add(4);
        w.Hands[4] = new WatchHand { Folder = g1, At = now };
        T(
            "auto: a listed safe command in its own worker gets yes",
            () =>
            {
                Reset();
                return Err(A("yes")) == "ok" && pressed.SequenceEqual(new[] { "yes" }) && w.Needs.Count == 0;
            }
        );
        foreach (
            var c in new[]
            {
                "node build.js",
                "npm test && rm -rf x",
                "git push origin main",
                "curl http://x.test",
                "rm -rf src",
                "echo $(id)",
                "cat .env",
                "git add -A",
                "npx cowsay hi",
                "powershell -enc AAAA",
                "",
            }
        )
        {
            string cc = c;
            T(
                "auto: not allowed = No, never yes, no box: " + (c.Length == 0 ? "(empty)" : c),
                () =>
                {
                    Reset();
                    cmd = cc;
                    escal = 0;
                    int n = w.Needs.Count;
                    string r = A("yes");
                    cmd = "npm test";
                    return Err(r) == "policy"
                        && Msg(r).Contains("answered NO")
                        && pressed.SequenceEqual(new[] { "no" })
                        && escal == 0
                        && w.Needs.Count == n + 1
                        && queued.Count == 1
                        && queued[0] == "4:" + (cc.Contains("&&") || cc.Contains("$(") ? WatcherHub.SplitText : WatcherHub.NoText);
                }
            );
        }
        foreach (var t in new[] { "Fetch", "Tool use", "Something new", "Edit file" })
        {
            string tt = t;
            T(
                "auto: tool \"" + t + "\" = No, never yes",
                () =>
                {
                    Reset();
                    tool = tt;
                    string r = A("yes");
                    tool = "Bash command";
                    return Err(r) == "policy" && pressed.SequenceEqual(new[] { "no" });
                }
            );
        }
        foreach (var rv in new[] { "true", "null", "\"no\"" })
        {
            string rr = rv;
            T(
                "auto: hidden text (redacted=" + rv + ") = No even for an allowed command",
                () =>
                {
                    Reset();
                    red = rr;
                    string r = A("yes");
                    red = "false";
                    return Err(r) == "policy" && pressed.SequenceEqual(new[] { "no" }) && w.Needs.Any(n => n.Reason == "hidden-text");
                }
            );
        }
        T(
            "auto: a user decision cannot turn it into yes (there is no box in this level)",
            () =>
            {
                Reset();
                hub.FirstAsk(w.Id, 4, "00112233445566");
                hub.OwnerDecided(w.Id, 4, "00112233445566", true);
                cmd = "node build.js";
                string r = A("yes");
                cmd = "npm test";
                return Err(r) == "policy" && pressed.SequenceEqual(new[] { "no" });
            }
        );
        T(
            "auto: a session it did not start: no key at all, only listed, also for an allowed command",
            () =>
            {
                Reset();
                w.Workers.Remove(4);
                w.Scope.Add(4);
                string r = A("yes");
                w.Workers.Add(4);
                w.Scope.Clear();
                return Err(r) == "policy"
                    && pressed.Count == 0
                    && queued.Count == 0
                    && w.Needs.Any(n => n.Reason == "not-own-worker")
                    && Msg(r).Contains("not-own-worker");
            }
        );
        T(
            "auto: the same question again is counted, not listed twice",
            () =>
            {
                Reset();
                cmd = "node again.js";
                A("yes");
                int n = w.Needs.Count;
                A("yes");
                cmd = "npm test";
                return w.Needs.Count == n && w.Needs[n - 1].Count == 2 && !pressed.Contains("yes");
            }
        );
        T(
            "auto: the question changed before the No: nothing pressed, nothing listed, worker not told",
            () =>
            {
                Reset();
                cmd = "node late.js";
                pageAns = "{\"ok\":false,\"error\":\"refused\",\"message\":\"refused: the prompt changed\"}";
                int n = w.Needs.Count;
                string r = A("yes");
                pageAns = null;
                cmd = "npm test";
                return Err(r) == "refused" && w.Needs.Count == n && queued.Count == 0;
            }
        );
        T(
            "auto: the list holds session, tool, command and reason",
            () =>
            {
                var n = w.Needs.First(x => x.Command == "git push origin main");
                return n.Session == 4 && n.Tool == "Bash command" && n.Reason == "git-push";
            }
        );
        T(
            "auto: stopped / paused = no key at all, not even No",
            () =>
            {
                Reset();
                hub.Pause(w, "owner");
                cmd = "node build.js";
                string r = A("yes");
                cmd = "npm test";
                hub.Resume(w);
                return Err(r) == "refused" && pressed.Count == 0;
            }
        );
        T(
            "auto: more than 10 refused questions in 10 minutes pauses (loop)",
            () =>
            {
                Reset();
                cmd = "node loop.js";
                for (int i = 0; i < 11 && w.Active; i++)
                {
                    w.SameAnswer.Clear();
                    A("yes");
                }
                cmd = "npm test";
                bool p = w.State == "paused" && !pressed.Contains("yes");
                hub.Resume(w);
                return p;
            }
        );
        T(
            "auto: the same question 5 times pauses (loop)",
            () =>
            {
                Reset();
                cmd = "node same.js";
                for (int i = 0; i < 5; i++)
                    A("yes");
                cmd = "npm test";
                bool p = w.State == "paused";
                hub.Resume(w);
                return p;
            }
        );
        T(
            "auto: a login / trust question goes on the user's list",
            () =>
            {
                Reset();
                kind = "other";
                srv.Handle("{\"op\":\"prompt\",\"session\":4}", 1);
                kind = "tool";
                return w.Needs.Any(n => n.Reason == "only-the-owner-can-answer" && n.Session == 4);
            }
        );
        T(
            "auto: dry run presses nothing and lists nothing",
            () =>
            {
                Reset();
                w.DryRun = true;
                cmd = "node dry.js";
                int n = w.Needs.Count;
                string r = A("yes");
                w.DryRun = false;
                cmd = "npm test";
                return Err(r) == "ok"
                    && J(r).GetProperty("data").GetProperty("choice").GetString() == "no"
                    && pressed.Count == 0
                    && w.Needs.Count == n;
            }
        );
        T(
            "auto: the policy itself is exactly safe-auto's",
            () =>
                new[] { "npm test", "git status", "node x.js", "git push", "ls | cat", "dotnet build", "cat a.txt" }.All(c =>
                    WatchPolicy
                        .Classify("Bash command", "Do you want to proceed?", new[] { c }, g1, roots, new HashSet<string>(), "unattended")
                        .ToString()
                    == WatchPolicy
                        .Classify("Bash command", "Do you want to proceed?", new[] { c }, g1, roots, new HashSet<string>(), "safe")
                        .ToString()
                )
        );
        T(
            "other levels: safe-auto still asks the user (box, no key pressed, no list)",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2, "safe");
                o.Workers.Add(4);
                host.Hub = hb;
                pressed.Clear();
                escal = 0;
                now = now.AddMinutes(2);
                cmd = "node build.js";
                string r = A("yes");
                cmd = "npm test";
                host.Hub = hub;
                return Err(r) == "policy" && Msg(r).Contains("escalate") && escal == 1 && pressed.Count == 0 && o.Needs.Count == 0;
            }
        );

        // Task list
        string Op(string j) => srv.Handle(j, 1);
        T(
            "tasks: add and list through the pipe",
            () =>
            {
                Reset();
                return Err(Op("{\"op\":\"task-add\",\"title\":\"Fix login\",\"check\":\"npm test passes\"}")) == "ok"
                    && Err(Op("{\"op\":\"task-add\",\"title\":\"Fix logout\"}")) == "ok"
                    && J(Op("{\"op\":\"tasks\"}")).GetProperty("data").GetProperty("open").GetInt32() == 2;
            }
        );
        T(
            "tasks: done needs a note, then it sticks",
            () =>
                Err(Op("{\"op\":\"task-set\",\"task\":1,\"status\":\"done\"}")) == "refused"
                && Err(Op("{\"op\":\"task-set\",\"task\":1,\"status\":\"done\",\"note\":\"12 tests passed\"}")) == "ok"
                && w.Tasks[0].Status == "done"
        );
        T(
            "tasks: bad status, unknown number, control characters are refused",
            () =>
                Err(Op("{\"op\":\"task-set\",\"task\":2,\"status\":\"finished\"}")) == "bad_request"
                && Err(Op("{\"op\":\"task-set\",\"task\":99,\"status\":\"doing\"}")) == "refused"
                && Err(Op("{\"op\":\"task-add\",\"title\":\"a\\u001b[31m\"}")) == "bad_request"
                && Err(Op("{\"op\":\"task-set\",\"task\":2}")) == "bad_request"
        );
        T(
            "tasks: watcher-done is refused while a task is open",
            () => Err(Op("{\"op\":\"watcher-done\",\"summary\":\"done\"}")) == "refused" && w.Active
        );
        T(
            "tasks: a failed save is reported and undone",
            () =>
            {
                diskOk = false;
                string r = Op("{\"op\":\"task-set\",\"task\":2,\"status\":\"doing\"}"),
                    r2 = Op("{\"op\":\"task-add\",\"title\":\"x\"}");
                diskOk = true;
                return Err(r) == "refused" && Err(r2) == "refused" && w.Tasks[1].Status == "todo" && w.Tasks.Count == 2;
            }
        );
        caller = 3;
        T(
            "tasks: a tab that is no watcher cannot read or change them",
            () =>
                Err(Op("{\"op\":\"tasks\"}")) == "refused" && Err(Op("{\"op\":\"task-set\",\"task\":2,\"status\":\"doing\"}")) == "refused"
        );
        caller = 2;

        // Parallel workers
        string New(string f)
        {
            now = now.AddMinutes(2);
            w.Refusals.Clear();
            return Op("{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":" + JsonSerializer.Serialize(f) + "}");
        }
        string Type(int id)
        {
            now = now.AddMinutes(2);
            w.Refusals.Clear();
            w.SameType.Clear();
            return Op("{\"op\":\"type\",\"session\":" + id + ",\"text\":\"go on\"}");
        }
        w.Hands.Clear();
        T(
            "workers: one per git folder (a sub-folder counts as the same)",
            () => Err(New(g1)) == "ok" && Msg(New(sub)).Contains("git folder") && w.Hands.Count == 1
        );
        T(
            "workers: a worktree is its own folder; then the limit of 2 holds",
            () => Err(New(g2)) == "ok" && Msg(New(g2)).Contains("at most 2")
        );
        T(
            "workers: a closed worker frees its place",
            () =>
            {
                hub.SessionClosed(opens);
                return Err(New(g2)) == "ok";
            }
        );
        T(
            "workers: a tab that failed to open keeps no place",
            () =>
            {
                w.Hands.Clear();
                newOk = false;
                New(g1);
                newOk = true;
                return w.Hands.Count == 0;
            }
        );
        T(
            "workers: typing into an open session takes a place too; a failed typing gives it back",
            () =>
            {
                w.ScopeMode = "all";
                typeOk = false;
                Type(4);
                bool none = w.Hands.Count == 0;
                typeOk = true;
                return none
                    && Err(Type(4)) == "ok"
                    && w.Hands.ContainsKey(4)
                    && Msg(Type(5)).Contains("git folder")
                    && Err(Type(4)) == "ok";
            }
        );
        T("workers: an unknown folder counts as shared (refused)", () => Msg(Type(77)).Contains("git folder"));
        T(
            "workers: two in one folder only when the user allowed it",
            () =>
            {
                w.ShareFolder = true;
                bool ok = Err(Type(5)) == "ok";
                w.ShareFolder = false;
                return ok;
            }
        );
        T(
            "workers: a worker whose Claude ended frees its place after 3 minutes, not before",
            () =>
            {
                w.Hands.Clear();
                w.Hands[4] = new WatchHand { Folder = g1, At = now };
                hub.Live = id => false;
                bool early = hub.Reserve(w, 0, g1, out _) != null;
                now = now.AddMinutes(4);
                bool late = hub.Reserve(w, 0, g1, out int tk) == null && tk < 0;
                hub.Live = id => true;
                w.Hands.Clear();
                return early && late;
            }
        );
        T(
            "workers: little or unknown memory = one worker",
            () =>
            {
                w.MaxWorkers = 4;
                w.Hands[4] = new WatchHand { Folder = g1, At = now };
                free = 900;
                bool a = hub.Reserve(w, 0, g2, out _).Contains("memory");
                free = -1;
                bool b = hub.Reserve(w, 0, g2, out _).Contains("memory");
                free = 16000;
                w.MaxWorkers = 2;
                w.Hands.Clear();
                return a && b;
            }
        );
        T(
            "workers: the automatic number by free memory is 1 to 4",
            () =>
                WatcherHub.AutoWorkers(-1) == 1
                && WatcherHub.AutoWorkers(1000) == 1
                && WatcherHub.AutoWorkers(4200) == 2
                && WatcherHub.AutoWorkers(64000) == 4
        );
        T(
            "workers: the other levels are not limited by this",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2, "safe", 1);
                return hb.Reserve(o, 0, g1, out _) == null && hb.Reserve(o, 0, g1, out _) == null && o.Hands.Count == 0;
            }
        );
        T(
            "workers: two starts at the same moment cannot both get the last place",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2, workers: 1, share: true);
                int got = 0;
                System.Threading.Tasks.Parallel.For(
                    0,
                    16,
                    i =>
                    {
                        if (hb.Reserve(o, 0, g1, out _) == null)
                            System.Threading.Interlocked.Increment(ref got);
                    }
                );
                return got == 1;
            }
        );

        // Usage pause
        var hu = NewHub();
        var u = Mk(hu, 2);
        hu.AddTask(u, "a", "", out _);
        wakes.Clear();
        hu.SetUsage(90, Unix(now.AddHours(2)));
        T(
            "usage: 85% or more pauses at the next tick and says when it goes on",
            () =>
            {
                hu.Tick();
                return u.State == "paused"
                    && Math.Abs((u.ResumeAt.Value - now.AddMinutes(121)).TotalSeconds) < 1
                    && hu.Gate(u, "read", "look").StartsWith("paused");
            }
        );
        T(
            "usage: not before the reset",
            () =>
            {
                now = now.AddMinutes(119);
                hu.Tick();
                return u.State == "paused" && wakes.Count == 0;
            }
        );
        T(
            "usage: after the reset it resumes by itself and wakes the watcher tab once",
            () =>
            {
                now = now.AddMinutes(3);
                hu.Tick();
                hu.Tick();
                return u.Active && wakes.Count == 1 && wakes[0] == "2:" + WatcherHub.UsageText && hu.Gate(u, "type", "act") == null;
            }
        );
        T(
            "usage: a new high report after the reset pauses again",
            () =>
            {
                hu.SetUsage(88, Unix(now.AddHours(5)));
                hu.Tick();
                return u.State == "paused" && u.ResumeAt > now.AddHours(4);
            }
        );
        T(
            "usage: \"Keep paused\" by the user wins over the automatic resume",
            () =>
            {
                hu.KeepPaused(u);
                now = now.AddHours(6);
                hu.Tick();
                return u.State == "paused";
            }
        );
        T(
            "usage: an unknown or impossible reset time never resumes by itself",
            () =>
            {
                foreach (double rs in new[] { 0, Unix(now.AddDays(3)), 1e15 })
                {
                    var hb = NewHub();
                    var o = Mk(hb, 2);
                    hb.SetUsage(95, rs);
                    string gt = hb.Gate(o, "type", "act");
                    if (gt == null || o.State != "paused" || o.ResumeAt.HasValue)
                        return false;
                    var t0 = now;
                    now = now.AddHours(20);
                    hb.Tick();
                    bool bad = o.Active;
                    now = t0;
                    if (bad)
                        return false;
                }
                return true;
            }
        );
        T(
            "usage: past the maximum runtime it ends instead of resuming",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2, hours: 1);
                hb.SetUsage(95, Unix(now.AddHours(2)));
                hb.Tick();
                var t0 = now;
                now = now.AddHours(3);
                hb.Tick();
                now = t0;
                return o.State == "expired";
            }
        );
        T(
            "usage: the other levels still wait for the user",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2, "safe");
                hb.SetUsage(95, Unix(now.AddHours(2)));
                hb.Gate(o, "type", "act");
                var t0 = now;
                now = now.AddHours(3);
                hb.Tick();
                now = t0;
                return o.State == "paused" && !o.ResumeAt.HasValue;
            }
        );
        T(
            "pause: a loop pause never resumes by itself, whatever the usage says",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                hb.SetUsage(95, Unix(now.AddHours(2)));
                hb.Pause(o, "loop");
                var t0 = now;
                now = now.AddHours(3);
                hb.Tick();
                now = t0;
                return o.State == "paused";
            }
        );

        T(
            "usage: no automatic resume in quiet hours, at the first tick after them it goes on",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                hb.SetUsage(95, Unix(now.AddHours(1)));
                hb.Tick();
                o.QuietFrom = 0;
                o.QuietTo = 1439;
                wakes.Clear();
                var t0 = now;
                now = now.AddHours(2);
                hb.Tick();
                bool quiet = o.State == "paused" && wakes.Count == 0;
                o.QuietFrom = o.QuietTo = -1;
                hb.Tick();
                now = t0;
                return quiet && o.Active;
            }
        );
        T(
            "usage: the user's pause in the middle of the tick wins over the automatic resume",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                hb.SetUsage(95, Unix(now.AddHours(1)));
                hb.Tick();
                var t0 = now;
                now = now.AddHours(2);
                hb.Store = (k, t) =>
                {
                    if (o.PauseKind == "usage")
                        hb.KeepPaused(o);
                };
                o.SavedAt = default;
                wakes.Clear();
                hb.Tick();
                now = t0;
                return o.State == "paused" && o.PauseKind == "" && wakes.Count == 0;
            }
        );
        T(
            "tasks: hidden tag characters and half characters are refused, an emoji is fine",
            () =>
                WatcherHub.TextProblem("a" + char.ConvertFromUtf32(0xE0041), 99, true, "x") != null
                && WatcherHub.TextProblem("a\uD83D", 99, true, "x") != null
                && WatcherHub.TextProblem("ok " + char.ConvertFromUtf32(0x1F600), 99, true, "x") == null
        );
        T(
            "saved file: 200 long questions full of quotes still fit what can be read back, the rest is counted",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                for (int i = 0; i < 200; i++)
                    hb.AddTask(o, i + new string('\u0B95', 290), new string('\u0B95', 490), out _);
                for (int i = 0; i < 200; i++)
                    hb.AddNeed(
                        o,
                        4,
                        "Bash command",
                        string.Join("\n", Enumerable.Range(0, 4).Select(q => i + new string('\u0B95', 240))),
                        "x"
                    );
                hb.End(o, "stopped", "x");
                string t = disk[o.Key];
                var q2 = NewHub().Restore("k", t, true);
                return System.Text.Encoding.UTF8.GetByteCount(t) <= WatcherHub.SaveMax
                    && q2.State == "stopped"
                    && q2.Tasks.Count == o.Tasks.Count
                    && q2.Needs.Count + q2.NeedsDropped == 200;
            }
        );
        T(
            "restart: hidden characters in a file are removed",
            () =>
            {
                var ha = NewHub();
                var o = Mk(ha, 2);
                ha.AddTask(o, "a", "", out _);
                ha.SetTask(o, 1, "doing", "note");
                ha.AddNeed(o, 4, "t", "cmd", "x");
                var n = JsonNode.Parse(disk[o.Key]);
                n["tasks"][0]["note"] = "a\u202Eb\nc";
                n["needs"][0]["command"] = "x\u200By\u001b";
                var q = NewHub().Restore("k", n.ToJsonString(), false);
                return q.Tasks[0].Note == "ab\nc" && q.Needs[0].Command == "xy ";
            }
        );

        // reminders, no progress
        T(
            "reminders: an idle watcher tab with open tasks is woken 3 times, then paused",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                hb.AddTask(o, "a", "", out _);
                wakes.Clear();
                hb.State(2, "idle");
                var t0 = now;
                for (int n = 0; n < 40 && o.Active; n++)
                {
                    now = now.AddSeconds(30);
                    hb.Tick();
                }
                now = t0;
                return wakes.Count == 3 && o.State == "paused" && o.Reason.Contains("reminders");
            }
        );
        T(
            "reminders: every task closed = one reminder, then the run ends as done",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                hb.AddTask(o, "a", "", out int id);
                hb.SetTask(o, id, "blocked", "needs a key");
                wakes.Clear();
                hb.State(2, "idle");
                var t0 = now;
                for (int i = 0; i < 20 && o.Active; i++)
                {
                    now = now.AddSeconds(30);
                    hb.Tick();
                }
                now = t0;
                return wakes.Count == 1 && o.State == "done";
            }
        );
        T(
            "reminders: none for the other levels",
            () =>
            {
                var hb = NewHub();
                Mk(hb, 2, "safe");
                wakes.Clear();
                hb.State(2, "idle");
                var t0 = now;
                for (int i = 0; i < 20; i++)
                {
                    now = now.AddSeconds(30);
                    hb.Tick();
                }
                now = t0;
                return wakes.Count == 0;
            }
        );
        T(
            "the watcher's own tab asks something for 3 minutes: on the user's list, once",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                hb.State(2, "asking");
                var t0 = now;
                for (int i = 0; i < 12; i++)
                {
                    now = now.AddSeconds(30);
                    hb.Tick();
                }
                now = t0;
                return o.Needs.Count == 1 && o.Needs[0].Count == 1 && o.Needs[0].Reason == "watcher-tab-asks";
            }
        );
        T(
            "no progress: sessions keep changing but no task moves for 4 hours = paused",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                hb.AddTask(o, "a", "", out _);
                var t0 = now;
                for (int i = 0; i < 500 && o.Active; i++)
                {
                    now = now.AddMinutes(1);
                    hb.State(9, i % 2 == 0 ? "busy" : "idle");
                    hb.Tick();
                }
                bool ok = o.State == "paused" && o.Reason.Contains("4 hours") && (now - t0).TotalHours >= 4;
                now = t0;
                return ok;
            }
        );
        T(
            "no progress: quiet hours do not count",
            () =>
            {
                var hb = NewHub();
                var o = Mk(hb, 2);
                hb.AddTask(o, "a", "", out _);
                o.QuietFrom = 0;
                o.QuietTo = 1439;
                var t0 = now;
                for (int i = 0; i < 400; i++)
                {
                    now = now.AddMinutes(1);
                    hb.Tick();
                }
                bool ok = o.Active;
                o.QuietFrom = o.QuietTo = -1;
                for (int i = 0; i < 31 && o.Active; i++)
                {
                    now = now.AddMinutes(1);
                    hb.Tick();
                }
                ok &= o.State == "paused";
                now = t0;
                return ok;
            }
        );

        // restart: no powers by itself
        disk.Clear();
        keys[2] = "p2";
        keys[4] = "p4";
        keys[6] = "p6";
        keys[8] = "p8";
        var h1 = NewHub();
        var r1 = h1.Create(
            "long",
            2,
            "unattended",
            false,
            "chosen",
            new[] { 8 },
            roots,
            new[] { "publish" },
            72,
            9000,
            60,
            120,
            "the brief",
            3,
            false
        );
        r1.Workers.Add(4);
        r1.Workers.Add(6);
        r1.Hands[4] = new WatchHand { Folder = g1, At = now };
        h1.AddTask(r1, "one", "check one", out _);
        h1.AddTask(r1, "two", "", out _);
        h1.SetTask(r1, 1, "done", "ok");
        h1.SetTask(r1, 2, "doing", "half way");
        h1.AddNeed(r1, 4, "Bash command", "git push", "git-push");
        string file = disk[r1.Key];
        now = now.AddHours(10);
        var h2 = NewHub();
        var r2 = h2.Restore(r1.Key, file, true);
        T(
            "restart: tasks, notes, list, limits and time left are all there",
            () =>
                r2.Tasks.Count == 2
                && r2.Tasks[0].Status == "done"
                && r2.Tasks[0].Check == "check one"
                && r2.Tasks[1].Note == "half way"
                && r2.Needs.Count == 1
                && r2.Needs[0].Command == "git push"
                && r2.MaxOps == 9000
                && r2.MaxWorkers == 3
                && r2.QuietFrom == 60
                && r2.Unticked.Contains("publish")
                && r2.SavedMinutes > 71 * 60
                && r2.Brief == "the brief"
        );
        T(
            "restart: no powers by itself (state saved, no grant, every op refused)",
            () =>
            {
                host.Hub = h2;
                h2.Tick();
                h2.Resume(r2);
                h2.SetUsage(10, 0);
                now = now.AddHours(1);
                h2.Tick();
                bool none = r2.State == "saved" && !r2.Active && h2.ForCaller(2) == null && !h2.AnyActive;
                foreach (
                    var op in new[]
                    {
                        "{\"op\":\"tasks\"}",
                        "{\"op\":\"read\",\"session\":4}",
                        "{\"op\":\"type\",\"session\":4,\"text\":\"x\"}",
                        "{\"op\":\"answer\",\"session\":4,\"choice\":\"yes\",\"promptHash\":\"00112233445566\"}",
                        "{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":" + JsonSerializer.Serialize(g1) + "}",
                        "{\"op\":\"watcher-info\"}",
                    }
                )
                    none &= Err(srv.Handle(op, 1)) == "refused";
                return none && h2.StillOk(r2) != null;
            }
        );
        T(
            "restart: after the user's click only sessions that are still the same process come back",
            () =>
            {
                keys[6] = "another process";
                keys.Remove(8);
                keys[20] = "p20";
                bool ok =
                    h2.ResumeSaved(r2, 20, out var ad)
                    && ad.SequenceEqual(new[] { 4 })
                    && r2.Active
                    && r2.Root == 20
                    && r2.Workers.SetEquals(new[] { 4 })
                    && r2.Scope.Count == 0
                    && r2.Hands.Keys.SequenceEqual(new[] { 4 })
                    && h2.ForCaller(2) == null
                    && h2.ForCaller(20) == r2;
                return ok && (r2.Ends - now).TotalHours <= 72 && !h2.ResumeSaved(r2, 20, out _);
            }
        );
        T(
            "restart: a changed file (broken seal) can be read but never resumed",
            () =>
            {
                var hb = NewHub();
                var o = hb.Restore("k", file, false);
                return o.State == "stopped" && o.Tasks.Count == 2 && !hb.ResumeSaved(o, 20, out _) && !hb.Resume(o);
            }
        );
        T(
            "restart: a paused run and a run in a usage pause come back as saved too",
            () =>
            {
                foreach (var usage in new[] { true, false })
                {
                    var ha = NewHub();
                    var o = Mk(ha, 2);
                    if (usage)
                    {
                        ha.SetUsage(95, Unix(now.AddHours(2)));
                        ha.Tick();
                    }
                    else
                        ha.Pause(o, "x");
                    var hb = NewHub();
                    var q = hb.Restore(o.Key, disk[o.Key], true);
                    var t0 = now;
                    now = now.AddHours(3);
                    hb.Tick();
                    now = t0;
                    if (q.State != "saved")
                        return false;
                }
                return true;
            }
        );
        T(
            "restart: trusted never comes back with one click (it is safe-auto), unknown = report-only",
            () =>
            {
                var ha = NewHub();
                var o = Mk(ha, 2, "trusted");
                return NewHub().Restore("k", disk[o.Key], true).Autonomy == "safe"
                    && NewHub().Restore("k", disk[o.Key].Replace("\"trusted\"", "\"root\""), true).Autonomy == "report";
            }
        );
        T(
            "restart: finished runs stay finished; no time left = expired",
            () =>
            {
                var ha = NewHub();
                var o = Mk(ha, 2);
                ha.End(o, "done", "finished");
                var o2 = Mk(ha, 3);
                var n = JsonNode.Parse(disk[o2.Key]);
                n["minutes"] = 0;
                return NewHub().Restore("k", disk[o.Key], true).State == "done"
                    && NewHub().Restore("k", n.ToJsonString(), true).State == "expired";
            }
        );
        T(
            "restart: limits in the file are capped again",
            () =>
            {
                var ha = NewHub();
                var o = Mk(ha, 2);
                var n = JsonNode.Parse(disk[o.Key]);
                n["minutes"] = 1e9;
                n["maxOps"] = 99999999;
                n["maxWorkers"] = 500;
                var q = NewHub().Restore("k", n.ToJsonString(), true);
                return q.SavedMinutes == 72 * 60 && q.MaxOps == 20000 && q.MaxWorkers == 8;
            }
        );
        T(
            "restart: closing an old tab does not end a saved run; the user can stop it",
            () =>
            {
                var hb = NewHub();
                var o = hb.Restore("k", file, true);
                hb.SessionClosed(2);
                bool kept = o.State == "saved";
                hb.End(o, "stopped", "owner");
                return kept && o.State == "stopped";
            }
        );
        T(
            "the watcher's seal: right text opens, any change fails",
            () =>
            {
                string s = LauncherSeal.MakeWith("a|" + file, "Chilli.watcher-run.v1");
                return LauncherSeal.CheckWith(s, "a|" + file, "Chilli.watcher-run.v1")
                    && !LauncherSeal.CheckWith(s, "a|" + file + " ", "Chilli.watcher-run.v1")
                    && !LauncherSeal.CheckWith(s, "a|" + file, "Chilli.launcher-ack.v1")
                    && !LauncherSeal.CheckWith(null, "a", "b");
            }
        );
        T(
            "Chilli's own texts pass the typing rules",
            () =>
                new[] { WatcherHub.NoText, WatcherHub.WakeText, WatcherHub.UsageText, WatcherHub.ResumeText }.All(t =>
                    FirstMessage.Problem(t) == null && "!/#".IndexOf(t[0]) < 0 && !t.Contains('\n')
                )
        );
        // The CLI
        T(
            "cli: tasks / task-add / task-set",
            () =>
            {
                var a = UiCli.Parse(new List<string> { "task-set", "3", "--status", "done", "--note", "ok" }, out _);
                var b = UiCli.Parse(new List<string> { "task-add", "--title", "x" }, out _);
                bool bad = false;
                try
                {
                    UiCli.Parse(new List<string> { "task-set", "3" }, out _);
                }
                catch (ArgumentException)
                {
                    bad = true;
                }
                return (int)a["task"] == 3
                    && (string)a["status"] == "done"
                    && (string)b["op"] == "task-add"
                    && bad
                    && UiCli.IsDrive("task-set");
            }
        );
        try
        {
            Directory.Delete(top, true);
        }
        catch { }
    }
}
