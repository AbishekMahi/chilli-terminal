using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

// What one session may do to another: requests on the window pipe (app\UiDriveCore.cs) with a fake page and a fake process table.
static class UiDriveTests
{
    sealed class Fake
    {
        public bool on = true,
            type = true,
            answer = true,
            read = true;
        public int callerSession;
        public HashSet<int> made = new HashSet<int>();
        public Dictionary<int, int> creators = new Dictionary<int, int>();
        public List<string> audit = new List<string>(),
            calls = new List<string>(),
            toasts = new List<string>(),
            queued = new List<string>();
        public Func<string, JsonObject, string> page;
        public int madeLive;
        public DateTime now = new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);

        public UiAgentHost Host()
        {
            return new UiAgentHost
            {
                Enabled = () => on,
                TypeOn = () => on && type,
                AnswerOn = () => on && type && answer,
                ReadOn = () => on && read,
                AppVersion = () => "1.4.2",
                Now = () => now = now.AddMilliseconds(10),
                Audit = s =>
                {
                    lock (audit)
                        audit.Add(s);
                },
                Page = (op, a) =>
                {
                    calls.Add(op + " " + a.ToJsonString());
                    return page != null ? page(op, a) : "{\"ok\":true,\"data\":{}}";
                },
                CallerSession = pid => callerSession,
                Received = id => 7,
                IsMade = id => made.Contains(id),
                Creator = (int id, out int c) => creators.TryGetValue(id, out c),
                SetCreator = (id, c) => creators[id] = c,
                MadeLive = () => madeLive,
                QueueMessage = (id, m, cr) => queued.Add(id + ":" + m),
                Toast = s => toasts.Add(s),
                AgentCreated = id => made.Add(id),
            };
        }
    }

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
        var snap0 = new List<UiProcTree.P>
        {
            new UiProcTree.P
            {
                Id = 200,
                Parent = 100,
                Name = "pwsh.exe",
            },
            new UiProcTree.P
            {
                Id = 300,
                Parent = 200,
                Name = "node.exe",
            },
            new UiProcTree.P
            {
                Id = 400,
                Parent = 300,
                Name = "chilli-cli.exe",
            },
        };
        var shells0 = new Dictionary<int, int> { { 200, 3 } };
        var f = new Fake();
        var s = new UiAgentServer(f.Host(), "unused");
        string H(string line)
        {
            return s.Handle(line, 1234);
        }

        // validation
        T(
            "drive: type with a control character is bad_request (never silently stripped)",
            () => Err(H("{\"op\":\"type\",\"session\":3,\"text\":\"ls\\u001b[A\"}")) == "bad_request"
        );
        T(
            "drive: type with a carriage return is bad_request (Enter is separate)",
            () => Err(H("{\"op\":\"type\",\"session\":3,\"text\":\"ls\\r\"}")) == "bad_request"
        );
        T(
            "drive: type with bidi characters is bad_request",
            () => Err(H("{\"op\":\"type\",\"session\":3,\"text\":\"a\\u202eb\"}")) == "bad_request"
        );
        T(
            "drive: type over 4 KB is bad_request",
            () => Err(H("{\"op\":\"type\",\"session\":3,\"text\":\"" + new string('x', 4097) + "\"}")) == "bad_request"
        );
        T(
            "drive: keys outside the whitelist are bad_request",
            () => Err(H("{\"op\":\"type\",\"session\":3,\"keys\":[\"F5\"]}")) == "bad_request"
        );
        T(
            "drive: Enter not last is bad_request",
            () => Err(H("{\"op\":\"type\",\"session\":3,\"keys\":[\"Enter\",\"Tab\"]}")) == "bad_request"
        );
        T(
            "drive: enter flag plus Enter key is bad_request (one Enter at most)",
            () => Err(H("{\"op\":\"type\",\"session\":3,\"keys\":[\"Enter\"],\"enter\":true}")) == "bad_request"
        );
        T("drive: empty type is bad_request", () => Err(H("{\"op\":\"type\",\"session\":3}")) == "bad_request");
        T(
            "drive: answer needs yes|no and a hex promptHash",
            () =>
                Err(H("{\"op\":\"answer\",\"session\":3,\"choice\":\"always\",\"promptHash\":\"0011223344556677\"}")) == "bad_request"
                && Err(H("{\"op\":\"answer\",\"session\":3,\"choice\":\"yes\"}")) == "bad_request"
        );
        T("drive: read lines over 200 is bad_request", () => Err(H("{\"op\":\"read\",\"session\":3,\"lines\":201}")) == "bad_request");
        T(
            "drive: wait timeout over 120 s is bad_request",
            () => Err(H("{\"op\":\"wait\",\"session\":3,\"timeout\":121}")) == "bad_request"
        );
        T(
            "drive: new with a network path is bad_request",
            () => Err(H("{\"op\":\"new\",\"kind\":\"shell\",\"cwd\":\"\\\\\\\\srv\\\\share\"}")) == "bad_request"
        );
        T(
            "drive: new message only for claude",
            () =>
                Err(
                    H(
                        "{\"op\":\"new\",\"kind\":\"shell\",\"cwd\":\""
                            + System.IO.Path.GetTempPath().TrimEnd('\\').Replace("\\", "\\\\")
                            + "\",\"message\":\"hi\"}"
                    )
                ) == "bad_request"
        );

        // Switches (read per call)
        f.on = false;
        T(
            "drive: every manager op is disabled while the control switch is off",
            () =>
                Err(H("{\"op\":\"type\",\"session\":3,\"text\":\"x\"}")) == "disabled"
                && Err(H("{\"op\":\"read\",\"session\":3}")) == "disabled"
                && Err(H("{\"op\":\"wait\",\"session\":3,\"timeout\":1}")) == "disabled"
        );
        f.on = true;
        f.type = false;
        T("drive: type disabled when its own switch is off", () => Err(H("{\"op\":\"type\",\"session\":3,\"text\":\"x\"}")) == "disabled");
        T(
            "drive: answer disabled while type is off (answer needs type)",
            () => Err(H("{\"op\":\"answer\",\"session\":3,\"choice\":\"yes\",\"promptHash\":\"0011223344556677\"}")) == "disabled"
        );
        f.type = true;
        f.read = false;
        f.answer = false;
        T(
            "drive: read disabled when its switch is off; prompt needs answer or read",
            () => Err(H("{\"op\":\"read\",\"session\":3}")) == "disabled" && Err(H("{\"op\":\"prompt\",\"session\":3}")) == "disabled"
        );
        f.read = true;
        f.answer = true;

        // Caller rules
        f.callerSession = 3;
        f.calls.Clear();
        T(
            "drive: a session cannot type into itself (parent chain); the page is never asked",
            () => Err(H("{\"op\":\"type\",\"session\":3,\"text\":\"x\"}")) == "refused" && f.calls.Count == 0
        );
        T(
            "drive: a session cannot approve itself",
            () =>
                Err(H("{\"op\":\"answer\",\"session\":3,\"choice\":\"yes\",\"promptHash\":\"0011223344556677\"}")) == "refused"
                && f.calls.Count == 0
        );
        f.callerSession = 2;
        T(
            "drive: the from claim also refuses (from == target)",
            () => Err(H("{\"op\":\"type\",\"session\":4,\"text\":\"x\",\"from\":4}")) == "refused" && f.calls.Count == 0
        );
        f.callerSession = 0;
        T(
            "drive: an untraceable caller is refused for every manager op; the page is never asked",
            () =>
                Err(H("{\"op\":\"answer\",\"session\":4,\"choice\":\"yes\",\"promptHash\":\"0011223344556677\"}")) == "refused"
                && Err(H("{\"op\":\"type\",\"session\":4,\"text\":\"x\"}")) == "refused"
                && Err(H("{\"op\":\"read\",\"session\":4}")) == "refused"
                && Err(H("{\"op\":\"prompt\",\"session\":4}")) == "refused"
                && Err(H("{\"op\":\"wait\",\"session\":4,\"timeout\":1}")) == "refused"
                && Err(
                    H(
                        "{\"op\":\"new\",\"kind\":\"shell\",\"cwd\":\""
                            + System.IO.Path.GetTempPath().TrimEnd((char)92).Replace("\\", "\\\\")
                            + "\"}"
                    )
                ) == "refused"
                && f.calls.Count == 0
        );
        f.made.Add(6);
        f.creators[6] = 0;
        T(
            "drive: creator 0 never matches (caller 0 is refused first)",
            () => Err(H("{\"op\":\"type\",\"session\":6,\"text\":\"x\"}")) == "refused" && f.calls.Count == 0
        );
        f.made.Remove(6);
        f.creators.Remove(6);
        f.callerSession = 9;
        f.made.Add(9);
        T(
            "drive: an agent-made session the user has not opened cannot drive others",
            () => Err(H("{\"op\":\"type\",\"session\":4,\"text\":\"x\"}")) == "refused" && f.calls.Count == 0
        );
        T(
            "drive: a worker gets no read, prompt, wait or new either",
            () =>
                Err(H("{\"op\":\"read\",\"session\":4}")) == "refused"
                && Err(H("{\"op\":\"prompt\",\"session\":4}")) == "refused"
                && Err(H("{\"op\":\"wait\",\"session\":4,\"timeout\":1}")) == "refused"
                && f.calls.Count == 0
        );
        f.made.Remove(9);
        f.callerSession = 2;
        f.made.Add(5);
        f.creators[5] = 8;
        T(
            "drive: an agent-made target started by another session is refused",
            () => Err(H("{\"op\":\"type\",\"session\":5,\"text\":\"x\"}")) == "refused" && f.calls.Count == 0
        );
        f.creators[5] = 2;
        T(
            "drive: its creator may type into it (page gets allowMade + the received frame count)",
            () =>
            {
                string r = H("{\"op\":\"type\",\"session\":5,\"text\":\"run the tests\",\"enter\":true}");
                return Err(r) == "ok"
                    && f.calls.Count == 1
                    && f.calls[0].Contains("\"allowMade\":true")
                    && f.calls[0].Contains("\"seq\":7");
            }
        );
        f.made.Remove(5);
        f.creators.Remove(5);
        f.made.Add(6);
        T(
            "drive: unknown creator (e.g. after a restart) = refused for agent-made targets",
            () => Err(H("{\"op\":\"type\",\"session\":6,\"text\":\"x\"}")) == "refused"
        );
        T(
            "drive: audit lines carry sizes and caller, never the typed text",
            () =>
            {
                foreach (var l in f.audit)
                    if (l.Contains("run the tests") || l.Contains("\"text\""))
                        return false;
                return f.audit.Exists(l =>
                    l.StartsWith("type s=5") && l.Contains("bytes=13") && l.Contains("caller=2") && l.EndsWith(" ok")
                );
            }
        );

        // Enter is a second page call with a fresh frame count; undrawn frames are retried
        {
            long rcv = 7;
            int enters = 0;
            var g = new Fake { callerSession = 2 };
            var gh = g.Host();
            gh.Received = id => rcv;
            g.page = (op, a) =>
            {
                if (op == "type")
                {
                    rcv = 9;
                    return "{\"ok\":true,\"data\":{\"bytes\":3,\"needEnter\":true}}";
                }
                if (op == "enter")
                {
                    enters++;
                    return enters == 1
                        ? "{\"ok\":false,\"error\":\"refused\",\"message\":\"the text was typed but Enter was not sent: output for that session is not drawn yet: try again\"}"
                        : "{\"ok\":true,\"data\":{\"enter\":true}}";
                }
                return "{\"ok\":true,\"data\":{}}";
            };
            var gs = new UiAgentServer(gh, "unused");
            T(
                "drive: type + Enter = two page calls; the Enter carries the fresh count and is retried while frames are undrawn",
                () =>
                {
                    var r = J(gs.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"abc\",\"enter\":true}", 1));
                    return r.GetProperty("ok").GetBoolean()
                        && r.GetProperty("data").GetProperty("enter").GetBoolean()
                        && enters == 2
                        && g.calls.Exists(c => c.StartsWith("enter ") && c.Contains("\"seq\":9"));
                }
            );
            g.page = (op, a) =>
                op == "type" ? "{\"ok\":true,\"data\":{\"bytes\":3,\"needEnter\":true}}"
                : op == "enter"
                    ? "{\"ok\":false,\"error\":\"refused\",\"message\":\"the text was typed but Enter was not sent: the session is asking something now\"}"
                : "{\"ok\":true,\"data\":{}}";
            T(
                "drive: a question that appeared before the Enter stops it (final, not retried)",
                () =>
                {
                    g.calls.Clear();
                    string r = gs.Handle("{\"op\":\"type\",\"session\":5,\"text\":\"abc\",\"enter\":true}", 1);
                    return Err(r) == "refused" && g.calls.FindAll(c => c.StartsWith("enter ")).Count == 1;
                }
            );
            // approve-back loop: 2 typed into 4 above, so 4 may not approve 2
            g.callerSession = 4;
            g.page = null;
            T(
                "drive: no approve-back loop: the session that typed into the caller cannot be approved by it",
                () =>
                    Err(gs.Handle("{\"op\":\"answer\",\"session\":2,\"choice\":\"yes\",\"promptHash\":\"0011223344556677\"}", 1))
                    == "refused"
            );
        }

        // Transitive approve-back, driver recorded before the page call
        {
            var g = new Fake { callerSession = 1 };
            var gs = new UiAgentServer(g.Host(), "unused");
            g.page = (op, a) => op == "type" ? null : "{\"ok\":true,\"data\":{}}"; // the page never answers: outcome unknown
            T(
                "drive: a type whose outcome is unknown still records the driver (fail closed)",
                () =>
                {
                    gs.Handle("{\"op\":\"type\",\"session\":2,\"text\":\"x\"}", 1);
                    g.callerSession = 2;
                    return Err(gs.Handle("{\"op\":\"answer\",\"session\":1,\"choice\":\"yes\",\"promptHash\":\"0011223344556677\"}", 1))
                        == "refused";
                }
            );
            g.page = null;
            g.callerSession = 2;
            gs.Handle("{\"op\":\"type\",\"session\":3,\"text\":\"x\"}", 1); // 1 -> 2 -> 3
            g.callerSession = 3;
            T(
                "drive: transitive: A typed into B, B into C: C may not approve B or A",
                () =>
                    Err(gs.Handle("{\"op\":\"answer\",\"session\":2,\"choice\":\"yes\",\"promptHash\":\"0011223344556677\"}", 1))
                        == "refused"
                    && Err(gs.Handle("{\"op\":\"answer\",\"session\":1,\"choice\":\"yes\",\"promptHash\":\"0011223344556677\"}", 1))
                        == "refused"
            );
            T(
                "drive: C may still approve an unrelated session",
                () => Err(gs.Handle("{\"op\":\"answer\",\"session\":9,\"choice\":\"no\",\"promptHash\":\"0011223344556677\"}", 1)) == "ok"
            );
            T(
                "drive: a user click / key in C does not clear who typed into it",
                () =>
                    Err(gs.Handle("{\"op\":\"answer\",\"session\":1,\"choice\":\"no\",\"promptHash\":\"0011223344556677\"}", 1))
                    == "refused"
            );
            gs.Handle("{\"op\":\"type\",\"session\":5,\"text\":\"x\"}", 1); // 3 -> 5
            gs.SessionClosed(3);
            g.callerSession = 5;
            T(
                "drive: a closed session is forgotten in both directions",
                () => Err(gs.Handle("{\"op\":\"answer\",\"session\":3,\"choice\":\"no\",\"promptHash\":\"0011223344556677\"}", 1)) == "ok"
            );
            var fg = new DriveGraph();
            fg.Add(2, 1);
            fg.Add(3, 2);
            fg.Forget(2);
            T(
                "drive graph: 1 -> 2 -> 3, close 2: 3 still reaches 1 (session 3 may not approve 1)",
                () => fg.Reaches(3, 1) && !fg.Reaches(3, 2) && !fg.Reaches(1, 3)
            );
            var gq = new Fake { callerSession = 4 };
            gq.page = (op, a) => "{\"ok\":true,\"data\":{\"newSession\":40}}";
            var gqs = new UiAgentServer(gq.Host(), "unused");
            int qcr = -1;
            var gh2 = gq.Host();
            T(
                "drive: a queued first message carries its creator (recorded again right before it is typed)",
                () =>
                {
                    var hh = gq.Host();
                    hh.QueueMessage = (id, m, cr) => qcr = cr;
                    var ss = new UiAgentServer(hh, "unused");
                    hh.Page = (op, a) => "{\"ok\":true,\"data\":{\"newSession\":41}}";
                    ss.Handle(
                        "{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":\""
                            + System.IO.Path.GetTempPath().TrimEnd((char)92).Replace("\\", "\\\\")
                            + "\",\"message\":\"go\"}",
                        1
                    );
                    return qcr == 4;
                }
            );
            var pg = new DriveGraph();
            pg.Add(7, 3);
            pg.Add(7, 4);
            pg.Add(9, 7);
            var pg2 = new DriveGraph();
            pg2.Load(pg.Save());
            T(
                "drive graph: saved and loaded (survives a window restart)",
                () => pg2.Reaches(9, 3) && pg2.Reaches(9, 4) && !pg2.Reaches(3, 9)
            );
            var pk = new Fake { callerSession = 2 };
            var pkh = pk.Host();
            pkh.PidStart = pid => 222;
            var pks = new UiAgentServer(pkh, "unused");
            T(
                "drive: the caller pid now names another process (start time changed since connect) = untraceable, refused",
                () =>
                    Err(pks.Handle("{\"op\":\"read\",\"session\":4}", 1, 111)) == "refused"
                    && Err(pks.Handle("{\"op\":\"read\",\"session\":4}", 1, 222)) == "ok"
            );
            T("trace: an unknown start time breaks the chain", () => UiDrive.Trace(400, snap0, shells0, pid => pid == 300 ? 0 : 5) == 0);
            var dg = new DriveGraph();
            dg.Add(2, 1);
            dg.Add(1, 2);
            T("drive graph: a cycle terminates", () => dg.Reaches(1, 2) && !dg.Reaches(1, 7));
        }

        // answer: toast, audit
        f.page = (op, a) =>
            op == "answer"
                ? "{\"ok\":true,\"data\":{\"option\":1,\"qlen\":23,\"tool\":\"Bash command\",\"choice\":\"yes\"}}"
                : "{\"ok\":true,\"data\":{}}";
        T(
            "drive: answer ok -> user toast names the tool and the sessions; audit has option + question length only",
            () =>
            {
                string r = H("{\"op\":\"answer\",\"session\":4,\"choice\":\"yes\",\"promptHash\":\"00112233445566\"}");
                return Err(r) == "ok"
                    && f.toasts.Count == 1
                    && f.toasts[0].Contains("Claude approved: Bash command in session 4")
                    && f.audit.Exists(l => l.StartsWith("answer s=4") && l.Contains("opt=1 qlen=23") && l.Contains("hash=00112233"));
            }
        );
        T(
            "drive: answer rate limit 20 an hour",
            () =>
            {
                string last = "";
                for (int i = 0; i < 25; i++)
                    last = H("{\"op\":\"answer\",\"session\":4,\"choice\":\"no\",\"promptHash\":\"00112233445566\"}");
                return Err(last) == "rate_limited";
            }
        );
        f.page = null;
        T(
            "drive: type rate limit 10 a minute",
            () =>
            {
                var s2 = new UiAgentServer(f.Host(), "unused");
                string last = "";
                for (int i = 0; i < 11; i++)
                    last = s2.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"x\"}", 1);
                return Err(last) == "rate_limited";
            }
        );

        // new
        string tmp = System.IO.Path.GetTempPath().TrimEnd('\\').Replace("\\", "\\\\");
        f.madeLive = 12;
        T(
            "drive: at most 12 agent-started sessions open at once",
            () => Err(H("{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":\"" + tmp + "\"}")) == "refused"
        );
        f.madeLive = 0;
        f.callerSession = 2;
        f.page = (op, a) => op == "new" ? "{\"ok\":true,\"data\":{\"newSession\":11}}" : "{\"ok\":true,\"data\":{}}";
        f.calls.Clear();
        T(
            "drive: new -> agent-made (fenced), creator recorded, message queued (never sent to the page as args)",
            () =>
            {
                string r = H(
                    "{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":\"" + tmp + "\",\"name\":\"worker\",\"message\":\"fix the export\"}"
                );
                return Err(r) == "ok"
                    && f.made.Contains(11)
                    && f.creators[11] == 2
                    && f.queued.Contains("11:fix the export")
                    && !f.calls[0].Contains("fix the export")
                    && !f.audit.Exists(l => l.Contains("fix the export"));
            }
        );
        T(
            "drive: a queued first message is charged to the type limiter",
            () =>
            {
                var q = new Fake { callerSession = 2 };
                q.page = (op, a) => "{\"ok\":true,\"data\":{\"newSession\":30}}";
                var qs = new UiAgentServer(q.Host(), "unused");
                for (int i = 0; i < 10; i++)
                    qs.Handle("{\"op\":\"type\",\"session\":4,\"text\":\"x\"}", 1);
                return Err(qs.Handle("{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":\"" + tmp + "\",\"message\":\"go\"}", 1))
                        == "rate_limited"
                    && q.queued.Count == 0;
            }
        );
        f.type = false;
        T(
            "drive: new with a message needs the type switch",
            () => Err(H("{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":\"" + tmp + "\",\"message\":\"x\"}")) == "disabled"
        );
        f.type = true;

        // wait
        f.callerSession = 2;
        int n = 0;
        f.page = (op, a) =>
            op == "status"
                ? "{\"ok\":true,\"data\":{\"state\":\"" + (++n < 3 ? "busy" : "idle") + "\",\"since\":5}}"
                : "{\"ok\":true,\"data\":{}}";
        T(
            "drive: wait until idle returns when the session goes idle",
            () =>
            {
                var d = J(H("{\"op\":\"wait\",\"session\":4,\"until\":\"idle\",\"timeout\":5}")).GetProperty("data");
                return d.GetProperty("state").GetString() == "idle" && !d.GetProperty("timedOut").GetBoolean() && n == 3;
            }
        );
        f.page = (op, a) => "{\"ok\":true,\"data\":{\"state\":\"busy\",\"since\":5}}";
        T(
            "drive: wait times out with timedOut=true",
            () =>
            {
                var d = J(H("{\"op\":\"wait\",\"session\":4,\"until\":\"idle\",\"timeout\":1}")).GetProperty("data");
                return d.GetProperty("timedOut").GetBoolean() && d.GetProperty("state").GetString() == "busy";
            }
        );
        T(
            "drive: WaitDone rules (unknown never ends a wait; asking ends an idle wait; any = a change)",
            () =>
                !UiAgentServer.WaitDone("idle", "busy", "unknown")
                && UiAgentServer.WaitDone("idle", "busy", "asking")
                && UiAgentServer.WaitDone("asking", "busy", "ended")
                && !UiAgentServer.WaitDone("asking", "busy", "idle")
                && UiAgentServer.WaitDone("any", "busy", "idle")
                && !UiAgentServer.WaitDone("any", "busy", "busy")
        );

        // Caller tracing (fake process table)
        var snap = new List<UiProcTree.P>
        {
            new UiProcTree.P
            {
                Id = 100,
                Parent = 4,
                Name = "host.exe",
            },
            new UiProcTree.P
            {
                Id = 200,
                Parent = 100,
                Name = "pwsh.exe",
            },
            new UiProcTree.P
            {
                Id = 300,
                Parent = 200,
                Name = "node.exe",
            },
            new UiProcTree.P
            {
                Id = 400,
                Parent = 300,
                Name = "chilli-cli.exe",
            },
            new UiProcTree.P
            {
                Id = 500,
                Parent = 999,
                Name = "chilli-cli.exe",
            }, // parent gone
            new UiProcTree.P
            {
                Id = 600,
                Parent = 601,
                Name = "a",
            },
            new UiProcTree.P
            {
                Id = 601,
                Parent = 600,
                Name = "b",
            }, // cycle
            new UiProcTree.P
            {
                Id = 700,
                Parent = 200,
                Name = "chilli-cli.exe",
            },
        };
        var shells = new Dictionary<int, int> { { 200, 3 } };
        T("trace: chilli-cli under claude under the session's shell = that session", () => UiDrive.Trace(400, snap, shells) == 3);
        T("trace: a process whose parent is gone = none (0)", () => UiDrive.Trace(500, snap, shells) == 0);
        T("trace: a cycle = none", () => UiDrive.Trace(600, snap, shells) == 0);
        T("trace: unknown pid = none", () => UiDrive.Trace(12345, snap, shells) == 0);
        T(
            "trace: a reused parent pid (parent started after the child) = none",
            () =>
                UiDrive.Trace(
                    700,
                    snap,
                    shells,
                    pid =>
                        pid == 200 ? 50
                        : pid == 700 ? 10
                        : 1
                ) == 0
        );
        T(
            "trace: normal start order keeps the chain",
            () =>
                UiDrive.Trace(
                    700,
                    snap,
                    shells,
                    pid =>
                        pid == 200 ? 10
                        : pid == 700 ? 50
                        : 1
                ) == 3
        );
        var deep = new List<UiProcTree.P>();
        for (int i = 1; i <= 100; i++)
            deep.Add(
                new UiProcTree.P
                {
                    Id = 1000 + i,
                    Parent = 1000 + i + 1,
                    Name = "x",
                }
            );
        T("trace: more than 64 steps = none", () => UiDrive.Trace(1001, deep, new Dictionary<int, int> { { 1090, 5 } }) == 0);
    }
}
