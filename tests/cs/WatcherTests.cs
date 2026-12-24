using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

// The watcher (app\WatcherCore.cs + the gate in app\UiDriveCore.cs) with a fake clock and a fake page.
static class WatcherTests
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
        string proj = Path.Combine(Path.GetTempPath(), "chilli-watch-proj");
        Directory.CreateDirectory(proj);
        var roots = new List<string> { proj };
        WatchPolicy.Result C(string tool, string q, string autonomy, params string[] detail) =>
            WatchPolicy.Classify(tool, q, detail, proj, roots, new HashSet<string>(), autonomy);
        bool Is(WatchPolicy.Result r, WatchPolicy.D d, string cat = null) => r.Decision == d && (cat == null || r.Category == cat);
        const string BASH = "Bash command",
            Q = "Do you want to proceed?";
        // hub: grants, scope, stop rules (fake clock)
        var now = new DateTime(2026, 12, 23, 1, 0, 0, DateTimeKind.Utc);
        var local = new DateTime(2026, 12, 23, 12, 0, 0);
        WatcherHub NewHub() => new WatcherHub { Now = () => now, LocalNow = () => local };
        var hub = NewHub();
        var w = hub.Create("tickets", 10, "safe", false, "chosen", new[] { 11, 12 }, roots, null, 8, 400, -1, -1, "goal");
        T("watcher: only its own tab gets the grant", () => hub.ForCaller(10) == w && hub.ForCaller(11) == null);
        T(
            "watcher: scope = chosen sessions + its workers, never itself",
            () => w.InScope(11) && !w.InScope(13) && !w.InScope(10) && w.Workers.Add(13) && w.InScope(13)
        );
        T(
            "watcher: the default autonomy is report-only (missing / unknown value)",
            () =>
            {
                var h9 = NewHub();
                return new Watcher().Autonomy == "report"
                    && h9.Create("d1", 90, null, false, "all", null, roots, null, 8, 400, -1, -1, "").Autonomy == "report"
                    && h9.Create("d2", 91, "Safe!", false, "all", null, roots, null, 8, 400, -1, -1, "").Autonomy == "report"
                    && h9.Create("d3", 92, "safe", false, "all", null, roots, null, 8, 400, -1, -1, "").Autonomy == "safe";
            }
        );
        T(
            "watcher: a second watcher on the same tab is refused",
            () =>
            {
                try
                {
                    hub.Create("x", 10, "safe", false, "all", null, roots, null, 8, 400, -1, -1, "");
                    return false;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        );
        T(
            "stop rule: max runtime (8 h) ends the grant",
            () =>
            {
                now = now.AddHours(8).AddMinutes(1);
                string g = hub.Gate(w, "type", "act");
                now = now.AddHours(-8).AddMinutes(-1);
                return g != null && g.Contains("ended") && w.State == "expired";
            }
        );
        w = hub.Create("t2", 20, "safe", false, "all", null, roots, null, 8, 5, -1, -1, "goal");
        T(
            "stop rule: max actions pauses the watcher",
            () =>
            {
                string g = null;
                for (int i = 0; i < 6; i++)
                    g = hub.Gate(w, "read", "look");
                return g != null && g.Contains("maximum number of actions") && w.State == "paused";
            }
        );
        T(
            "watcher: paused refuses everything until the user resumes",
            () => hub.Gate(w, "read", "look").StartsWith("paused") && hub.Resume(w) && w.Active
        );
        w = hub.Create("t3", 30, "safe", false, "all", null, roots, null, 8, 400, -1, -1, "goal");
        T(
            "loop guard: the same task typed 3 times into one worker pauses",
            () =>
                hub.Typed(w, 31, "fix it") == null
                && hub.Typed(w, 31, "fix it") == null
                && hub.Typed(w, 31, "fix it") != null
                && w.State == "paused"
        );
        hub.Resume(w);
        T(
            "loop guard: the same question answered 5 times pauses",
            () =>
            {
                string r = null;
                for (int i = 0; i < 5; i++)
                    r = hub.Answered(w, 31, "abcd1234");
                return r != null && w.State == "paused";
            }
        );
        hub.Resume(w);
        T(
            "loop guard: more than 30 refusals in 10 minutes pauses",
            () =>
            {
                for (int i = 0; i < 31; i++)
                    hub.Refused(w, false);
                return w.State == "paused";
            }
        );
        hub.Resume(w);
        T(
            "loop guard: more than 10 policy refusals in 10 minutes pauses",
            () =>
            {
                for (int i = 0; i < 11; i++)
                    hub.Refused(w, true);
                return w.State == "paused";
            }
        );
        hub.Resume(w);
        T(
            "loop guard: refusals older than 10 minutes do not count",
            () =>
            {
                for (int i = 0; i < 20; i++)
                    hub.Refused(w, false);
                now = now.AddMinutes(11);
                for (int i = 0; i < 20; i++)
                    hub.Refused(w, false);
                return w.Active;
            }
        );
        hub.Usage5h = 86;
        T(
            "usage guard: 5-hour usage at 85% or more pauses on the next action",
            () => hub.Gate(w, "type", "act") != null && w.State == "paused"
        );
        hub.Usage5h = 72;
        hub.Resume(w);
        T(
            "usage guard: above 70% no new workers, typing still allowed",
            () => hub.Gate(w, "new", "act") != null && hub.Gate(w, "type", "act") == null
        );
        hub.Usage5h = null;
        w.QuietFrom = 11 * 60;
        w.QuietTo = 13 * 60;
        T(
            "quiet hours: no typing / answering / new inside the window; reading allowed",
            () => hub.Gate(w, "type", "act").Contains("quiet") && hub.Gate(w, "read", "look") == null
        );
        w.QuietFrom = 23 * 60;
        w.QuietTo = 6 * 60;
        T("quiet hours across midnight (23:00-06:00) at 12:00 = not quiet", () => hub.Gate(w, "type", "act") == null);
        w.QuietFrom = w.QuietTo = -1;
        // events, cursor, heartbeat, stuck, no progress
        var hub2 = NewHub();
        var w2 = hub2.Create("ev", 40, "safe", false, "chosen", new[] { 41 }, roots, null, 8, 400, -1, -1, "");
        long c0 = hub2.Seq;
        hub2.State(41, "busy");
        hub2.State(41, "busy");
        hub2.State(42, "idle");
        hub2.State(41, "asking");
        T(
            "watch: events after the cursor, only in scope, no duplicates for an unchanged state",
            () =>
            {
                var r = JsonSerializer.SerializeToElement(hub2.Watch(w2, c0, 100, () => true));
                var ev = r.GetProperty("events");
                return ev.GetArrayLength() == 2
                    && ev[0].GetProperty("kind").GetString() == "busy"
                    && ev[1].GetProperty("kind").GetString() == "asking"
                    && r.GetProperty("cursor").GetInt64() == hub2.Seq;
            }
        );
        T(
            "watch: nothing new -> waits and returns timedOut (cursor semantics: nothing missed between calls)",
            () =>
            {
                var r = JsonSerializer.SerializeToElement(hub2.Watch(w2, hub2.Seq, 50, () => true));
                return r.GetProperty("events").GetArrayLength() == 0 && r.GetProperty("timedOut").GetBoolean();
            }
        );
        T(
            "watch: a cursor older than the kept log reports gap=true",
            () =>
            {
                var h3 = NewHub();
                var w3 = h3.Create("g", 50, "safe", false, "all", null, roots, null, 8, 400, -1, -1, "");
                for (int i = 0; i < 2100; i++)
                    h3.State(51, i % 2 == 0 ? "busy" : "idle");
                var r = JsonSerializer.SerializeToElement(h3.Watch(w3, 1, 10, () => true));
                return r.GetProperty("gap").GetBoolean();
            }
        );
        hub2.State(41, "busy");
        long cs = hub2.Seq;
        now = now.AddMinutes(16);
        hub2.Tick();
        T(
            "stuck: busy for 15 minutes -> a 'stuck' event",
            () =>
            {
                var r = JsonSerializer.SerializeToElement(hub2.Watch(w2, cs, 10, () => true));
                return r.GetProperty("events")
                    .EnumerateArray()
                    .Any(e => e.GetProperty("kind").GetString() == "stuck" && e.GetProperty("session").GetInt32() == 41);
            }
        );
        now = now.AddMinutes(15);
        hub2.Tick();
        T("stuck: still busy after 30 minutes -> paused", () => w2.State == "paused");
        var hub4 = NewHub();
        var w4 = hub4.Create("np", 60, "safe", false, "all", null, roots, null, 8, 400, -1, -1, "");
        now = now.AddMinutes(11);
        hub4.Tick();
        T(
            "heartbeat after 10 quiet minutes",
            () =>
            {
                var r = JsonSerializer.SerializeToElement(hub4.Watch(w4, 0, 10, () => true));
                return r.GetProperty("events").EnumerateArray().Any(e => e.GetProperty("kind").GetString() == "heartbeat");
            }
        );
        now = now.AddMinutes(20);
        hub4.Tick();
        T("no progress: no state change in 30 minutes pauses", () => w4.State == "paused" && w4.Reason.Contains("no session changed"));
        var hub5 = NewHub();
        var w5 = hub5.Create("close", 70, "safe", false, "all", null, roots, null, 8, 400, -1, -1, "");
        hub5.SessionClosed(70);
        T("closing the watcher tab ends the grant", () => w5.State == "stopped" && hub5.ForCaller(70) == null);

        // Through the pipe (fake page): grant, scope, policy, user decision, dry run, done
        var hub6 = NewHub();
        var w6 = hub6.Create("pipe", 2, "safe", false, "chosen", new[] { 4 }, roots, null, 8, 400, -1, -1, "brief");
        string pageTool = "Bash command",
            pageCmd = "git status",
            pageKind = "claude",
            pageRed = "false";
        bool live = true;
        Action onPrompt = () => { };
        int caller = 2;
        var toasts = new List<string>();
        var escal = new List<string>();
        string saved = null;
        var host = new UiAgentHost
        {
            Enabled = () => true,
            TypeOn = () => true,
            AnswerOn = () => true,
            ReadOn = () => true,
            Now = () => now,
            AppVersion = () => "1.4.2",
            CallerSession = pid => caller,
            Received = id => 1,
            IsMade = id => false,
            StartCwd = id => proj,
            Hub = hub6,
            ClaudeLive = id => live,
            Toast = s => toasts.Add(s),
            Escalate = (ww, s, hash, tool, cat, cmdText) => escal.Add(s + ":" + cat),
            SaveSummary = (ww, s) =>
            {
                saved = s;
                return "C:\\x\\summary.md";
            },
            Page = (op, a) =>
            {
                if (op == "prompt")
                    onPrompt();
                return op == "prompt"
                        ? "{\"ok\":true,\"data\":{\"kind\":\"tool\",\"tool\":\""
                            + pageTool
                            + "\",\"question\":\"Do you want to proceed?\",\"command\":[\""
                            + pageCmd
                            + "\"],\"redacted\":"
                            + pageRed
                            + ",\"promptHash\":\"00112233445566\"}}"
                    : op == "answer" ? "{\"ok\":true,\"data\":{\"option\":1,\"qlen\":23,\"tool\":\"Bash command\"}}"
                    : op == "status" ? "{\"ok\":true,\"data\":{\"state\":\"idle\",\"kind\":\"" + pageKind + "\"}}"
                    : "{\"ok\":true,\"data\":{}}";
            },
        };
        var srv = new UiAgentServer(host, "unused");
        string A(string choice) =>
            srv.Handle("{\"op\":\"answer\",\"session\":4,\"choice\":\"" + choice + "\",\"promptHash\":\"00112233445566\"}", 1);
        caller = 3;
        T(
            "pipe: a session that is not a watcher cannot answer even with every switch on",
            () => Err(A("yes")) == "refused" && Msg(A("yes")).Contains("WATCHER")
        );
        caller = 2;
        T("pipe: the watcher may read a session in its scope", () => Err(srv.Handle("{\"op\":\"read\",\"session\":4}", 1)) == "ok");
        T("pipe: ...but not one outside its scope", () => Err(srv.Handle("{\"op\":\"read\",\"session\":5}", 1)) == "refused");
        T(
            "an allow-list command in a session the watcher did not start goes to the user",
            () =>
            {
                string r = A("yes");
                return Err(r) == "policy" && Msg(r).Contains("not-own-worker");
            }
        );
        escal.Clear();
        w6.Workers.Add(4);
        hub6.State(4, "asking");
        hub6.State(4, "idle");
        hub6.State(4, "asking");
        T("pipe: answer yes to an allow-list command (git status) goes through", () => Err(A("yes")) == "ok");
        pageCmd = "npm test";
        T(
            "pipe: npm test without Claude's own record (old dialog) goes to the user at safe",
            () =>
            {
                string r = A("yes");
                return Err(r) == "policy" && Msg(r).Contains("code-changed");
            }
        );
        pageCmd = "git push origin main";
        T(
            "pipe: answer yes to git push -> policy deny (code policy, exit 3)",
            () =>
            {
                string r = A("yes");
                return Err(r) == "policy" && Msg(r).Contains("git-push") && Msg(r).Contains("deny");
            }
        );
        pageCmd = "node build.js";
        T(
            "pipe: an escalated question -> policy refusal + one user pop-up",
            () =>
            {
                string r1 = A("yes"),
                    r2 = A("yes");
                return Err(r1) == "policy" && Msg(r1).Contains("escalate") && Err(r2) == "policy" && escal.Count == 1;
            }
        );
        hub6.FirstAsk(w6.Id, 4, "00112233445566");
        hub6.OwnerDecided(w6.Id, 4, "00112233445566", true);
        T("pipe: after the user's Approve the watcher's answer succeeds once", () => Err(A("yes")) == "ok" && Err(A("yes")) == "policy");
        hub6.FirstAsk(w6.Id, 4, "00112233445566");
        hub6.OwnerDecided(w6.Id, 4, "00112233445566", false);
        T("pipe: after the user's Deny the yes is refused; no stays allowed", () => Err(A("yes")) == "policy" && Err(A("no")) == "ok");
        pageCmd = "git status";
        pageRed = "true";
        T(
            "a masked / cut question is never auto-approved, not even an allowed command",
            () =>
            {
                escal.Clear();
                string r = A("yes");
                return Err(r) == "policy" && Msg(r).Contains("hidden-text") && escal.Count == 1 && escal[0] == "4:hidden-text";
            }
        );
        hub6.FirstAsk(w6.Id, 4, "00112233445566");
        hub6.OwnerDecided(w6.Id, 4, "00112233445566", true);
        T(
            "even a user Approve does not answer a masked question",
            () =>
            {
                string r = A("yes");
                return Err(r) == "policy" && Msg(r).Contains("hidden-text");
            }
        );
        pageRed = "null";
        hub6.FirstAsk(w6.Id, 4, "00112233445566");
        hub6.OwnerDecided(w6.Id, 4, "00112233445566", true);
        T("an unknown 'redacted' value counts as hidden", () => Err(A("yes")) == "policy");
        pageRed = "false";
        w6.PolicyRefusals.Clear();
        w6.Refusals.Clear();
        // Decisions, last-moment checks
        pageCmd = "node build.js";
        const string HX = "00112233445566";
        void Reset()
        {
            w6.PolicyRefusals.Clear();
            w6.Refusals.Clear();
            w6.SameAnswer.Clear();
            w6.SameType.Clear();
        }
        Reset();
        hub6.OwnerDecided(w6.Id, 4, "aa112233445566", true);
        T("a decision for a question that was never asked is ignored", () => hub6.TakeDecision(w6.Id, 4, "aa112233445566") == null);
        T(
            "a decision belongs to one watcher",
            () =>
            {
                hub6.FirstAsk(w6.Id, 4, HX);
                hub6.OwnerDecided(w6.Id, 4, HX, true);
                return hub6.TakeDecision(w6.Id + 1, 4, HX) == null && hub6.TakeDecision(w6.Id, 4, HX) == true;
            }
        );
        T(
            "a decision expires after 2 minutes",
            () =>
            {
                hub6.FirstAsk(w6.Id, 4, HX);
                hub6.OwnerDecided(w6.Id, 4, HX, true);
                var t0 = now;
                now = now.AddMinutes(3);
                bool ok = hub6.TakeDecision(w6.Id, 4, HX) == null;
                now = t0;
                return ok;
            }
        );
        T(
            "a decision dies when the question goes away",
            () =>
            {
                hub6.State(4, "asking");
                hub6.FirstAsk(w6.Id, 4, HX);
                hub6.OwnerDecided(w6.Id, 4, HX, true);
                hub6.State(4, "busy");
                return hub6.TakeDecision(w6.Id, 4, HX) == null;
            }
        );
        T(
            "a decision dies on pause + resume",
            () =>
            {
                hub6.FirstAsk(w6.Id, 4, HX);
                hub6.OwnerDecided(w6.Id, 4, HX, true);
                hub6.Pause(w6, "t");
                hub6.Resume(w6);
                return hub6.TakeDecision(w6.Id, 4, HX) == null;
            }
        );
        pageCmd = "git status";
        Reset();
        T(
            "Stop / Pause while the answer is on its way: no key is pressed",
            () =>
            {
                onPrompt = () => hub6.Pause(w6, "owner");
                string r = A("yes");
                onPrompt = () => { };
                hub6.Resume(w6);
                return Err(r) == "refused" && Msg(r).Contains("paused");
            }
        );
        live = false;
        T(
            "Claude ended in the tab (bare shell): neither type nor answer",
            () =>
                Err(A("yes")) == "refused"
                && Msg(srv.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"whoami\"}", 1)).Contains("bare shell")
        );
        live = true;
        foreach (var k in new[] { "Ctrl+C", "Left", "Right", "Up", "Tab" })
        {
            string kk = k;
            T(
                "a watcher cannot send " + k,
                () =>
                {
                    Reset();
                    return Err(srv.Handle("{\"op\":\"type\",\"session\":4,\"keys\":[\"" + kk + "\"]}", 1)) == "refused";
                }
            );
        }
        T(
            "a watcher cannot steer another watcher's tab",
            () =>
            {
                var wx = hub6.Create("other", 4, "trusted", false, "all", null, roots, null, 8, 400, -1, -1, "");
                string r1 = srv.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"go on\"}", 1),
                    r2 = A("yes");
                hub6.End(wx, "stopped", "");
                return Msg(r1).Contains("watcher itself") && Msg(r2).Contains("watcher itself");
            }
        );
        T(
            "only Claude's own node process counts as Claude",
            () =>
                UiDrive.IsClaudeNode("\"C:\\Program Files\\nodejs\\node.exe\" C:\\u\\npm\\node_modules\\@anthropic-ai\\claude-code\\cli.js")
                && UiDrive.IsClaudeNode("node \"C:\\t x\\fake-claude-perm.js\"")
                && !UiDrive.IsClaudeNode("node server.js --name claude")
                && !UiDrive.IsClaudeNode("node")
                && !UiDrive.IsClaudeNode("node --inspect dist/index.js")
                && !UiDrive.IsClaudeNode(null)
        );
        T(
            "quiet hours hold back the watcher, not the user's own brief",
            () =>
            {
                w6.QuietFrom = 0;
                w6.QuietTo = 1439;
                hub6.LocalNow = () => new DateTime(2026, 12, 23, 12, 0, 0);
                bool ok = hub6.StillOk(w6) != null && hub6.StillOk(w6, true) == null;
                w6.QuietFrom = w6.QuietTo = -1;
                return ok;
            }
        );
        T(
            "a broken driver graph blocks answers",
            () =>
            {
                host.GraphOk = () => false;
                string r = A("yes");
                host.GraphOk = () => true;
                return Err(r) == "refused" && Msg(r).Contains("who typed into whom");
            }
        );
        Reset();
        T(
            "pipe: a stale prompt hash is refused before any policy",
            () => Err(srv.Handle("{\"op\":\"answer\",\"session\":4,\"choice\":\"yes\",\"promptHash\":\"99999999999999\"}", 1)) == "refused"
        );
        w6.DryRun = true;
        int before = toasts.Count;
        pageCmd = "git status";
        T(
            "dry run: type / answer only log ('DRY RUN would ...'), nothing is typed or answered",
            () =>
            {
                string t1 = srv.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"go\"}", 1),
                    a1 = A("yes");
                return Err(t1) == "ok"
                    && J(t1).GetProperty("data").GetProperty("dryRun").GetBoolean()
                    && Err(a1) == "ok"
                    && J(a1).GetProperty("data").GetProperty("dryRun").GetBoolean()
                    && w6.Log.Count(l => l.Contains("DRY RUN")) >= 2
                    && toasts.Count == before;
            }
        );
        w6.DryRun = false;
        T(
            "a watcher never types ! / # commands into Claude",
            () =>
                Err(srv.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"!rm -rf build\"}", 1)) == "refused"
                && Err(srv.Handle("{\"op\":\"type\",\"session\":4,\"text\":\" /permissions\"}", 1)) == "refused"
                && Err(srv.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"# remember x\"}", 1)) == "refused"
        );
        pageKind = "shell";
        T(
            "a watcher never types into a shell session",
            () => Err(srv.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"npm test\"}", 1)) == "refused"
        );
        pageKind = "claude";
        T(
            "a watcher never starts a shell session",
            () => Err(srv.Handle("{\"op\":\"new\",\"kind\":\"shell\",\"cwd\":\"" + proj.Replace("\\", "\\\\") + "\"}", 1)) == "refused"
        );
        T(
            "new --message gets the type gate (! / # refused)",
            () =>
                Err(
                    srv.Handle(
                        "{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":\"" + proj.Replace("\\", "\\\\") + "\",\"message\":\"!rm -rf .\"}",
                        1
                    )
                ) == "refused"
        );
        w6.Autonomy = "report";
        T(
            "a report-only watcher cannot send a first message",
            () =>
                Err(
                    srv.Handle(
                        "{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":\"" + proj.Replace("\\", "\\\\") + "\",\"message\":\"fix it\"}",
                        1
                    )
                ) == "refused"
        );
        T(
            "a report-only watcher cannot type at all",
            () => Err(srv.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"run the tests\"}", 1)) == "refused"
        );
        w6.Autonomy = "safe";
        T(
            "watcher-info returns its limits, never the mission text",
            () =>
            {
                string r = srv.Handle("{\"op\":\"watcher-info\"}", 1);
                return Err(r) == "ok" && !r.Contains("\"brief\"") && r.Contains("\"autonomy\":\"safe\"");
            }
        );
        T(
            "watcher-done saves the summary and ENDS the grant",
            () =>
            {
                string r = srv.Handle("{\"op\":\"watcher-done\",\"summary\":\"All done: 2 tickets fixed\"}", 1);
                return Err(r) == "ok"
                    && saved == "All done: 2 tickets fixed"
                    && w6.State == "done"
                    && Err(srv.Handle("{\"op\":\"read\",\"session\":4}", 1)) == "refused"
                    && toasts.Any(x => x.Contains("Watcher finished"));
            }
        );
        T(
            "the panel log never holds typed text or commands",
            () => w6.Log.All(l => !l.Contains("\"go\"") && !l.Contains("npm test") && !l.Contains("git push"))
        );
    }
}
