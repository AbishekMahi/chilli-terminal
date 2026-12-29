using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

// The window-control pipe (app\UiAgentCore.cs) with a fake in-memory page.
static class UiAgentTests
{
    sealed class Fake
    {
        public bool on;
        public DateTime now = new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        public List<string> audit = new List<string>();
        public List<string> calls = new List<string>();
        public Func<string, JsonObject, string> page;
        public AskCache ask = new AskCache();
        public string start = Path.GetTempPath().TrimEnd('\\');
        public List<int> made = new List<int>();

        public UiAgentHost Host()
        {
            return new UiAgentHost
            {
                Fence = a => ask.Answer(a),
                StartCwd = id => start,
                AgentCreated = id => made.Add(id),
                Enabled = () => on,
                AppVersion = () => "1.4.0",
                Now = () => now = now.AddMilliseconds(10), // a fake clock that moves 10 ms per look (about 50 requests a second)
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
                Processes = a => UiAgentCore.Ok(new { sessions = a["known"].AsArray().Count }),
                Screenshot = a =>
                    UiAgentCore.Ok(
                        new
                        {
                            path = "x",
                            width = 1,
                            height = 1,
                        }
                    ),
                EnrichState = n =>
                {
                    n["window"] = new JsonObject { ["maximized"] = false };
                    return n;
                },
            };
        }
    }

    static JsonElement J(string s)
    {
        using (var d = JsonDocument.Parse(s))
            return d.RootElement.Clone();
    }

    static bool IsOk(string r)
    {
        return J(r).GetProperty("ok").GetBoolean();
    }

    static string Err(string r)
    {
        var e = J(r);
        return e.GetProperty("ok").GetBoolean() ? "ok" : e.GetProperty("error").GetString();
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        // gate
        var f = new Fake();
        var s = new UiAgentServer(f.Host(), "unused");
        T(
            "ui: hello works while off",
            () =>
            {
                var r = J(s.Handle("{\"op\":\"hello\"}"));
                var d = r.GetProperty("data");
                return d.GetProperty("version").GetInt32() == 1
                    && !d.GetProperty("enabled").GetBoolean()
                    && d.GetProperty("app").GetString() == "Chilli"
                    && d.GetProperty("appVersion").GetString() == "1.4.0";
            }
        );
        f.ask.Set(3, "shell", true, true);
        f.ask.Set(4, "claude", false, true);
        f.ask.Set(5, "claude", false, false);
        T(
            "ui: fence works while the switch is OFF, from the cache (page not asked)",
            () =>
            {
                f.calls.Clear();
                var d = J(s.Handle("{\"op\":\"fence\",\"sessions\":[3,4,5,99]}")).GetProperty("data").GetProperty("sessions");
                return f.calls.Count == 0
                    && d.GetArrayLength() == 4
                    && d[0].GetProperty("asking").GetBoolean()
                    && d[0].GetProperty("kind").GetString() == "shell"
                    && d[0].GetProperty("known").GetBoolean() // a shell tab running claude, asking
                    && !d[1].GetProperty("asking").GetBoolean()
                    && d[1].GetProperty("known").GetBoolean()
                    && !d[2].GetProperty("known").GetBoolean() // replaying: no usable screen yet
                    && d[3].GetProperty("id").GetInt32() == 99
                    && !d[3].GetProperty("known").GetBoolean()
                    && d[3].GetProperty("kind").ValueKind == JsonValueKind.Null; // unknown id
            }
        );
        T(
            "ui: fence accepts chilli-cli ids above 1,000,000; ids over the cap are bad_request",
            () =>
            {
                var d = J(s.Handle("{\"op\":\"fence\",\"sessions\":[1000001,1500000]}"));
                var bad = J(s.Handle("{\"op\":\"fence\",\"sessions\":[2000000001]}"));
                return d.GetProperty("ok").GetBoolean()
                    && d.GetProperty("data").GetProperty("sessions").GetArrayLength() == 2
                    && !d.GetProperty("data").GetProperty("sessions")[0].GetProperty("known").GetBoolean() // unknown id: fails closed
                    && !bad.GetProperty("ok").GetBoolean()
                    && bad.GetProperty("error").GetString() == "bad_request";
            }
        );
        T(
            "ui: fence without ids lists every known session",
            () => J(s.Handle("{\"op\":\"fence\"}")).GetProperty("data").GetProperty("sessions").GetArrayLength() == 3
        );
        T(
            "ui: fence latency (10 sessions, 2000 calls under 1 s)",
            () =>
            {
                var c = new Fake();
                for (int i = 1; i <= 10; i++)
                    c.ask.Set(i, i % 2 == 0 ? "claude" : "shell", i == 7, true);
                var fs = new UiAgentServer(c.Host(), "unused");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 2000; i++)
                {
                    c.ask.Set(1 + i % 10, "shell", i % 3 == 0, true);
                    fs.Handle("{\"op\":\"fence\",\"sessions\":[" + (1 + i % 10) + "]}");
                }
                return sw.ElapsedMilliseconds < 1000;
            }
        );
        T(
            "ui: fence asking change is seen by the next call",
            () =>
            {
                f.ask.Set(4, "claude", true, true);
                bool a1 = J(s.Handle("{\"op\":\"fence\",\"sessions\":[4]}"))
                    .GetProperty("data")
                    .GetProperty("sessions")[0]
                    .GetProperty("asking")
                    .GetBoolean();
                f.ask.Remove(4);
                bool k2 = J(s.Handle("{\"op\":\"fence\",\"sessions\":[4]}"))
                    .GetProperty("data")
                    .GetProperty("sessions")[0]
                    .GetProperty("known")
                    .GetBoolean();
                return a1 && !k2;
            }
        );
        T(
            "ui: state refused while off (disabled), page not asked",
            () =>
            {
                f.calls.Clear();
                return Err(s.Handle("{\"op\":\"state\"}")) == "disabled" && f.calls.Count == 0;
            }
        );
        foreach (
            var op in new[]
            {
                "split",
                "focus",
                "move",
                "close-pane",
                "rename",
                "rename-group",
                "group",
                "open-file",
                "panel",
                "processes",
                "screenshot",
            }
        )
            T("ui: " + op + " disabled while off", () => Err(s.Handle("{\"op\":\"" + op + "\",\"session\":1}")) == "disabled");
        T(
            "ui: disabled message names the switch",
            () => J(s.Handle("{\"op\":\"state\"}")).GetProperty("message").GetString().Contains("Let an agent control the window")
        );
        f.on = true;
        T("ui: hello reports enabled", () => J(s.Handle("{\"op\":\"hello\"}")).GetProperty("data").GetProperty("enabled").GetBoolean());
        T(
            "ui: state passes when on and is enriched",
            () =>
            {
                var r = J(s.Handle("{\"op\":\"state\"}"));
                return r.GetProperty("ok").GetBoolean()
                    && r.GetProperty("data").GetProperty("window").GetProperty("maximized").ValueKind == JsonValueKind.False;
            }
        );

        // Request validation
        T("ui: not JSON", () => Err(s.Handle("{op")) == "bad_request");
        T("ui: no op", () => Err(s.Handle("{\"x\":1}")) == "bad_request");
        T("ui: array request", () => Err(s.Handle("[1]")) == "bad_request");
        T(
            "ui: unknown op (no typing op exists)",
            () =>
                Err(s.Handle("{\"op\":\"send\",\"text\":\"y\"}")) == "bad_request"
                && Err(s.Handle("{\"op\":\"type\"}")) == "bad_request"
                && Err(s.Handle("{\"op\":\"capture\"}")) == "bad_request"
        );
        T("ui: null line", () => Err(s.Handle(null)) == "bad_request");
        string tmp = Path.GetTempPath();
        var bad = new[]
        {
            "{\"op\":\"split\",\"session\":1,\"side\":\"right\"}", // kind required
            "{\"op\":\"split\",\"session\":1,\"side\":\"left\",\"kind\":\"shell\"}",
            "{\"op\":\"split\",\"session\":0,\"side\":\"right\",\"kind\":\"shell\"}",
            "{\"op\":\"split\",\"session\":\"1\",\"side\":\"right\",\"kind\":\"shell\"}",
            "{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\",\"cwd\":\"\\\\\\\\host\\\\share\"}",
            "{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\",\"cwd\":\"C:\\\\no-such-folder-uiagent-x\"}",
            "{\"op\":\"focus\"}",
            "{\"op\":\"move\",\"session\":1}",
            "{\"op\":\"move\",\"session\":1,\"index\":2,\"target\":3,\"edge\":\"left\"}",
            "{\"op\":\"move\",\"session\":1,\"target\":3,\"edge\":\"middle\"}",
            "{\"op\":\"move\",\"session\":1,\"index\":-1}",
            "{\"op\":\"move\",\"session\":1,\"group\":5}",
            "{\"op\":\"rename\",\"session\":1}",
            "{\"op\":\"rename\",\"session\":1,\"name\":\"" + new string('a', 121) + "\"}",
            "{\"op\":\"rename-group\",\"group\":\"\",\"name\":\"x\"}",
            "{\"op\":\"group\",\"session\":1}",
            "{\"op\":\"group\",\"session\":1,\"group\":\"" + new string('g', 65) + "\"}",
            "{\"op\":\"open-file\",\"path\":\"relative\\\\x.txt\"}",
            "{\"op\":\"open-file\",\"path\":\"\\\\\\\\server\\\\x.txt\"}",
            "{\"op\":\"open-file\",\"path\":\"C:\\\\no-such-file-uiagent.txt\"}",
            "{\"op\":\"open-file\",\"path\":" + JsonSerializer.Serialize(tmp) + ",\"mode\":\"run\"}",
            "{\"op\":\"open-file\",\"path\":" + JsonSerializer.Serialize(tmp) + ",\"line\":0}",
            "{\"op\":\"panel\",\"name\":\"preview\",\"open\":true}",
            "{\"op\":\"panel\",\"name\":\"explorer\",\"open\":\"yes\"}",
            "{\"op\":\"processes\",\"session\":-2}",
            "{\"op\":\"fence\",\"sessions\":\"3\"}",
            "{\"op\":\"fence\",\"sessions\":[\"3\"]}",
        };
        foreach (var b in bad)
            T(
                "ui: bad_request " + (b.Length > 70 ? b.Substring(0, 70) : b),
                () =>
                {
                    f.calls.Clear();
                    return Err(s.Handle(b)) == "bad_request" && f.calls.Count == 0;
                }
            );
        T(
            "ui: fence list capped",
            () =>
            {
                var ids = new List<int>();
                for (int i = 1; i <= 201; i++)
                    ids.Add(i);
                return Err(s.Handle("{\"op\":\"fence\",\"sessions\":" + JsonSerializer.Serialize(ids) + "}")) == "bad_request";
            }
        );
        T(
            "ui: valid split reaches the page with checked args only",
            () =>
            {
                f.calls.Clear();
                var r = s.Handle(
                    "{\"op\":\"split\",\"session\":2,\"side\":\"down\",\"kind\":\"claude\",\"cwd\":"
                        + JsonSerializer.Serialize(tmp.TrimEnd('\\'))
                        + ",\"evil\":\"x\"}"
                );
                return IsOk(r)
                    && f.calls.Count == 1
                    && f.calls[0].StartsWith("split {\"session\":2,\"side\":\"down\",\"kind\":\"claude\",\"cwd\":")
                    && !f.calls[0].Contains("evil");
            }
        );
        T(
            "ui: rename name is cleaned (control/bidi chars)",
            () =>
            {
                f.calls.Clear();
                s.Handle("{\"op\":\"rename\",\"session\":2,\"name\":\"a\\u202Eb\\u0007c\"}");
                return f.calls.Count == 1 && f.calls[0].Contains("\"name\":\"ab c\"");
            }
        );
        T(
            "ui: group null removes",
            () =>
            {
                f.calls.Clear();
                return IsOk(s.Handle("{\"op\":\"group\",\"session\":2,\"group\":null}"))
                    && f.calls[0] == "group {\"session\":2,\"group\":null}";
            }
        );
        T(
            "ui: open-file folder flagged dir",
            () =>
            {
                f.calls.Clear();
                return IsOk(s.Handle("{\"op\":\"open-file\",\"path\":" + JsonSerializer.Serialize(tmp) + "}"))
                    && f.calls[0].Contains("\"dir\":true")
                    && f.calls[0].Contains("\"mode\":\"viewer\"");
            }
        );

        T(
            "ui: open-file goes to the session of the caller, whatever the request says",
            () =>
            {
                f.calls.Clear();
                return IsOk(s.Handle("{\"op\":\"open-file\",\"by\":9,\"path\":" + JsonSerializer.Serialize(tmp) + "}"))
                    && f.calls[0].Contains("\"by\":0");
            }
        );

        // screenshot: its own opt-in + the modal rule
        var sf = new Fake { on = true };
        bool shotOn = false;
        var sh = sf.Host();
        sh.ShotEnabled = () => shotOn;
        var ss = new UiAgentServer(sh, "unused");
        T(
            "shot: hello reports the screenshot switch",
            () => J(ss.Handle("{\"op\":\"hello\"}")).GetProperty("data").GetProperty("screenshot").ValueKind == JsonValueKind.False
        );
        T(
            "shot: control switch on but screenshot switch off = disabled (page not asked)",
            () =>
            {
                sf.calls.Clear();
                var r = J(ss.Handle("{\"op\":\"screenshot\"}"));
                return r.GetProperty("error").GetString() == "disabled"
                    && r.GetProperty("message").GetString().Contains("see the window")
                    && sf.calls.Count == 0;
            }
        );
        shotOn = true;
        sf.page = (op, a) =>
            op == "check" ? "{\"ok\":false,\"error\":\"window_busy\",\"message\":\"a confirmation dialog is open\"}" : null;
        T("shot: a dialog is open = window_busy (no picture)", () => Err(ss.Handle("{\"op\":\"screenshot\"}")) == "window_busy");
        sf.page = (op, a) => op == "check" ? "{\"ok\":true,\"data\":{}}" : null;
        T(
            "shot: both switches on, no dialog = picture",
            () =>
            {
                var r = J(ss.Handle("{\"op\":\"screenshot\"}"));
                return r.GetProperty("ok").GetBoolean() && r.GetProperty("data").GetProperty("path").GetString() == "x";
            }
        );
        T(
            "shot: audited",
            () =>
                sf.audit.Contains("screenshot disabled")
                && sf.audit.Contains("screenshot window_busy")
                && sf.audit.Contains("screenshot ok")
        );
        sf.on = false;
        T("shot: control switch off = disabled", () => Err(ss.Handle("{\"op\":\"screenshot\"}")) == "disabled");

        // Fence cache staleness
        var ac = new AskCache();
        long tick = 1000;
        long lastOut = 0;
        ac.Now = () => tick;
        ac.LastOutput = id => lastOut;
        ac.Set(1, "claude", false, true);
        T(
            "cache: fresh entry known",
            () => J(ac.Answer(null)).GetProperty("data").GetProperty("sessions")[0].GetProperty("known").GetBoolean()
        );
        lastOut = 3500;
        T(
            "cache: output within 3 s of the report still known",
            () => J(ac.Answer(null)).GetProperty("data").GetProperty("sessions")[0].GetProperty("known").GetBoolean()
        );
        lastOut = 4100;
        T(
            "cache: output more than 3 s after the last report = unknown",
            () => !J(ac.Answer(null)).GetProperty("data").GetProperty("sessions")[0].GetProperty("known").GetBoolean()
        );
        tick = 4200;
        ac.Set(1, "claude", true, true);
        T(
            "cache: a new report makes it known again (asking kept)",
            () =>
            {
                var e = J(ac.Answer(null)).GetProperty("data").GetProperty("sessions")[0];
                return e.GetProperty("known").GetBoolean() && e.GetProperty("asking").GetBoolean();
            }
        );
        ac.MarkAllUnknown();
        T(
            "cache: host connection lost / page reload = every entry unknown, asking kept",
            () =>
            {
                var e = J(ac.Answer(null)).GetProperty("data").GetProperty("sessions")[0];
                return !e.GetProperty("known").GetBoolean() && e.GetProperty("asking").GetBoolean();
            }
        );

        // FenceGate: sequence numbers, host state, fail closed
        {
            var gate = new FenceGate();
            var cache = new AskCache();
            cache.Set(1, "claude", false, true);
            cache.Set(2, "shell", false, true);
            string Pg(int id, bool known, bool asking, long seq) =>
                "{\"ok\":true,\"data\":{\"sessions\":[{\"id\":"
                + id
                + ",\"kind\":\"claude\",\"known\":"
                + (known ? "true" : "false")
                + ",\"asking\":"
                + (asking ? "true" : "false")
                + ",\"seq\":"
                + seq
                + "}]}}";
            JsonElement One(string r) => J(r).GetProperty("data").GetProperty("sessions")[0];
            var req = new JsonObject { ["sessions"] = new JsonArray(1) };
            T(
                "gate: host not connected yet = known false",
                () => !One(gate.Fence(req, cache, x => Pg(1, true, false, 0))).GetProperty("known").GetBoolean()
            );
            gate.HostUp();
            T(
                "gate: host up, page known, seq equal = known",
                () => One(gate.Fence(req, cache, x => Pg(1, true, false, 0))).GetProperty("known").GetBoolean()
            );
            gate.FrameIn('O', 1);
            gate.FrameIn('O', 1);
            T(
                "gate: output received but page parsed less = known false",
                () => !One(gate.Fence(req, cache, x => Pg(1, true, false, 1))).GetProperty("known").GetBoolean()
            );
            T(
                "gate: page parsed all frames = known",
                () => One(gate.Fence(req, cache, x => Pg(1, true, false, 2))).GetProperty("known").GetBoolean()
            );
            T(
                "gate: output RACING the fence (arrives while the page answers) = known false",
                () =>
                    One(
                            gate.Fence(
                                req,
                                cache,
                                x =>
                                {
                                    gate.FrameIn('O', 1);
                                    return Pg(1, true, false, 2);
                                }
                            )
                        )
                        .GetProperty("known")
                        .GetBoolean() == false
            );
            T(
                "gate: page says known false = known false",
                () => !One(gate.Fence(req, cache, x => Pg(1, false, false, 3))).GetProperty("known").GetBoolean()
            );
            T(
                "gate: page asking = asking",
                () => One(gate.Fence(req, cache, x => Pg(1, true, true, 3))).GetProperty("asking").GetBoolean()
            );
            cache.Set(1, "claude", true, true);
            T(
                "gate: page silent (timeout) = known false, cached asking wins",
                () =>
                {
                    var e = One(gate.Fence(req, cache, x => null));
                    return !e.GetProperty("known").GetBoolean() && e.GetProperty("asking").GetBoolean();
                }
            );
            T(
                "gate: page throws = known false",
                () => !One(gate.Fence(req, cache, x => throw new Exception("x"))).GetProperty("known").GetBoolean()
            );
            T(
                "gate: page garbage = known false",
                () => !One(gate.Fence(req, cache, x => "{\"ok\":true,\"data\":{\"sessions\":\"no\"}}")).GetProperty("known").GetBoolean()
            );
            cache.Set(1, "claude", false, true);
            T(
                "gate: page omits the session = known false",
                () => !One(gate.Fence(req, cache, x => "{\"ok\":true,\"data\":{\"sessions\":[]}}")).GetProperty("known").GetBoolean()
            );
            T(
                "gate: unknown id = known false, kind null",
                () =>
                {
                    var e = One(
                        gate.Fence(
                            new JsonObject { ["sessions"] = new JsonArray(77) },
                            cache,
                            x => "{\"ok\":true,\"data\":{\"sessions\":[]}}"
                        )
                    );
                    return !e.GetProperty("known").GetBoolean() && e.GetProperty("kind").ValueKind == JsonValueKind.Null;
                }
            );
            // host drop + reconnect + replay
            gate.HostLost(new[] { 1, 2 });
            T(
                "gate: host lost = known false",
                () => !One(gate.Fence(req, cache, x => Pg(1, true, false, 3))).GetProperty("known").GetBoolean()
            );
            gate.HostUp();
            T(
                "gate: reconnected but the replay is not complete = known false",
                () => !One(gate.Fence(req, cache, x => Pg(1, true, false, 3))).GetProperty("known").GetBoolean()
            );
            gate.FrameIn('Y', 1);
            gate.FrameIn('Y', 1);
            T(
                "gate: replay frames still coming = known false",
                () => !One(gate.Fence(req, cache, x => Pg(1, true, false, 5))).GetProperty("known").GetBoolean()
            );
            gate.FrameIn('Z', 1);
            T(
                "gate: replay complete and parsed = known again",
                () => One(gate.Fence(req, cache, x => Pg(1, true, false, 5))).GetProperty("known").GetBoolean()
            );
            var req2 = new JsonObject { ["sessions"] = new JsonArray(2) };
            T(
                "gate: another session still waiting for its re-attach = known false",
                () =>
                    !One(
                            gate.Fence(
                                req2,
                                cache,
                                x =>
                                    "{\"ok\":true,\"data\":{\"sessions\":[{\"id\":2,\"kind\":\"shell\",\"known\":true,\"asking\":false,\"seq\":0}]}}"
                            )
                        )
                        .GetProperty("known")
                        .GetBoolean()
            );
            gate.FrameIn('N', 2);
            T(
                "gate: a session started fresh on the new host = known",
                () =>
                    One(
                            gate.Fence(
                                req2,
                                cache,
                                x =>
                                    "{\"ok\":true,\"data\":{\"sessions\":[{\"id\":2,\"kind\":\"shell\",\"known\":true,\"asking\":false,\"seq\":0}]}}"
                            )
                        )
                        .GetProperty("known")
                        .GetBoolean()
            );
            T(
                "gate: the page's reason is passed on (cleaned, capped)",
                () =>
                    One(
                            gate.Fence(
                                req2,
                                cache,
                                x =>
                                    "{\"ok\":true,\"data\":{\"sessions\":[{\"id\":2,\"kind\":\"shell\",\"known\":true,\"asking\":true,\"seq\":0,\"reason\":\"new session not yet seen by the owner\\u202e\"}]}}"
                            )
                        )
                        .GetProperty("reason")
                        .GetString() == "new session not yet seen by the owner"
            );
            T(
                "gate: a missing seq = known false",
                () =>
                    !One(
                            gate.Fence(
                                req2,
                                cache,
                                x => "{\"ok\":true,\"data\":{\"sessions\":[{\"id\":2,\"kind\":\"shell\",\"known\":true,\"asking\":false}]}}"
                            )
                        )
                        .GetProperty("known")
                        .GetBoolean()
            );
        }

        // split: start folder bound, agent-created sessions recorded
        {
            var sp = new Fake { on = true };
            var sps = new UiAgentServer(sp.Host(), "unused");
            sp.page = (op, a) => op == "split" ? "{\"ok\":true,\"data\":{\"newSession\":12,\"view\":1}}" : null;
            T(
                "split: the new session is recorded as agent-created",
                () => IsOk(sps.Handle("{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"claude\"}")) && sp.made.Contains(12)
            );
            T(
                "split: no cwd = the session's START folder is sent",
                () => sp.calls[sp.calls.Count - 1].Contains(JsonSerializer.Serialize(sp.start).Trim('"'))
            );
            string outside = Path.GetDirectoryName(sp.start);
            T(
                "split: a folder outside the start folder is refused (an OSC-changed cwd cannot widen it)",
                () =>
                    Err(
                        sps.Handle(
                            "{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\",\"cwd\":"
                                + JsonSerializer.Serialize(outside)
                                + "}"
                        )
                    ) == "refused"
            );
            T(
                "split: '..' cannot climb out",
                () =>
                    Err(
                        sps.Handle(
                            "{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\",\"cwd\":"
                                + JsonSerializer.Serialize(sp.start + "\\..")
                                + "}"
                        )
                    ) == "refused"
            );
            sp.start = null;
            T(
                "split: unknown start folder = refused (fail closed)",
                () => Err(sps.Handle("{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\"}")) == "refused"
            );
            T(
                "Inside: same, child, sibling-prefix, parent",
                () =>
                    UiAgentCore.Inside("C:\\w", "C:\\w\\")
                    && UiAgentCore.Inside("c:\\W\\a\\b", "C:\\w")
                    && !UiAgentCore.Inside("C:\\w2", "C:\\w")
                    && !UiAgentCore.Inside("C:\\", "C:\\w")
                    && UiAgentCore.Inside("C:\\x", "C:\\")
                    && !UiAgentCore.Inside(null, "C:\\")
            );
            var g2 = new FenceGate();
            g2.HostUp();
            var c2 = new AskCache();
            T(
                "gate: a session in the window's agent-created list is asking even if the page says not (page reload lost it)",
                () =>
                {
                    var e = J(
                            g2.Fence(
                                new JsonObject { ["sessions"] = new JsonArray(12) },
                                c2,
                                x =>
                                    "{\"ok\":true,\"data\":{\"sessions\":[{\"id\":12,\"kind\":\"claude\",\"known\":true,\"asking\":false,\"seq\":0}]}}",
                                id => id == 12
                            )
                        )
                        .GetProperty("data")
                        .GetProperty("sessions")[0];
                    return e.GetProperty("asking").GetBoolean() && e.GetProperty("reason").GetString().Contains("not yet seen");
                }
            );
        }

        // Page replies
        f.page = (op, a) => null;
        T("ui: no page reply in time = window_busy", () => Err(s.Handle("{\"op\":\"focus\",\"session\":1}")) == "window_busy");
        f.page = (op, a) => "{\"ok\":false,\"error\":\"window_busy\",\"message\":\"a dialog is open\"}";
        T("ui: page window_busy passes through", () => Err(s.Handle("{\"op\":\"focus\",\"session\":1}")) == "window_busy");
        f.page = (op, a) => "{\"ok\":false,\"error\":\"pwned\",\"message\":\"x\"}";
        T("ui: unknown page error code becomes internal", () => Err(s.Handle("{\"op\":\"focus\",\"session\":1}")) == "internal");
        f.page = (op, a) => "{\"ok\":true,\"data\":{\"a\":1},\"extra\":\"dropped\"}";
        T(
            "ui: page reply re-serialised (only ok + data)",
            () =>
            {
                var r = s.Handle("{\"op\":\"focus\",\"session\":1}");
                return r == "{\"ok\":true,\"data\":{\"a\":1}}";
            }
        );
        f.page = (op, a) => "not json";
        T("ui: garbage page reply = internal", () => Err(s.Handle("{\"op\":\"focus\",\"session\":1}")) == "internal");
        f.page = (op, a) => op == "sessions" ? "{\"ok\":true,\"data\":{\"ids\":[1,2]}}" : null;
        T(
            "ui: processes of an unknown session = no_such_session",
            () => Err(s.Handle("{\"op\":\"processes\",\"session\":9}")) == "no_such_session"
        );
        T(
            "ui: processes of all known sessions",
            () => J(s.Handle("{\"op\":\"processes\"}")).GetProperty("data").GetProperty("sessions").GetInt32() == 2
        );
        f.page = null;

        // Rate limits
        var g = new Fake { on = true };
        var rs = new UiAgentServer(g.Host(), "unused");
        int okN = 0;
        for (int i = 0; i < 30; i++)
            if (IsOk(rs.Handle("{\"op\":\"focus\",\"session\":1}")))
                okN++;
        T("ui: 30 control ops per minute pass", () => okN == 30);
        T("ui: the 31st is rate_limited", () => Err(rs.Handle("{\"op\":\"focus\",\"session\":1}")) == "rate_limited");
        T("ui: reads still work while control ops are limited", () => IsOk(rs.Handle("{\"op\":\"state\"}")));
        T(
            "ui: fence capped at 30 a second (fail closed: rate_limited)",
            () =>
            {
                for (int i = 0; i < 30; i++)
                    if (!IsOk(rs.Handle("{\"op\":\"fence\"}")))
                        return false;
                return Err(rs.Handle("{\"op\":\"fence\"}")) == "rate_limited";
            }
        );
        g.now = g.now.AddSeconds(1.1);
        T("ui: a second later fence answers again", () => IsOk(rs.Handle("{\"op\":\"fence\"}")));
        g.now = g.now.AddSeconds(61);
        T("ui: a minute later control ops pass again", () => IsOk(rs.Handle("{\"op\":\"focus\",\"session\":1}")));
        var h = new Fake { on = true };
        var cs = new UiAgentServer(h.Host(), "unused");
        int made = 0;
        for (int i = 0; i < 25; i++)
        {
            var r = cs.Handle("{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\"}");
            if (IsOk(r))
                made++;
            h.now = h.now.AddMinutes(1);
        }
        T("ui: at most 20 new sessions per hour", () => made == 20);
        h.now = h.now.AddHours(1);
        T(
            "ui: an hour later splits pass again",
            () => IsOk(cs.Handle("{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\"}"))
        );
        var k = new Fake { on = true };
        var ks = new UiAgentServer(k.Host(), "unused");
        int reads = 0;
        for (int i = 0; i < 245; i++)
            if (IsOk(ks.Handle("{\"op\":\"state\"}")))
                reads++;
        T("ui: reads capped at 240 per minute", () => reads == 240);

        // audit
        var a = new Fake { on = true };
        var au = new UiAgentServer(a.Host(), "unused");
        au.Handle("{\"op\":\"rename\",\"session\":4,\"name\":\"SecretProjectName\"}");
        au.Handle("{\"op\":\"open-file\",\"path\":" + JsonSerializer.Serialize(Path.Combine(tmp, "")) + "}");
        au.Handle("{\"op\":\"rename-group\",\"group\":\"Alpha\",\"name\":\"BetaGroup\"}");
        au.Handle(
            "{\"op\":\"split\",\"session\":4,\"side\":\"right\",\"kind\":\"shell\",\"cwd\":"
                + JsonSerializer.Serialize(tmp.TrimEnd('\\'))
                + "}"
        );
        a.on = false;
        au.Handle("{\"op\":\"state\"}");
        string all = string.Join("\n", a.audit);
        T("ui: audit has one line per call", () => a.audit.Count == 5);
        T("ui: audit keeps op, ids and result", () => a.audit[0] == "rename s=4 len=17 ok" && a.audit[4] == "state disabled");
        T(
            "ui: audit never holds names or paths",
            () =>
                !all.Contains("Secret")
                && !all.Contains("Alpha")
                && !all.Contains("Beta")
                && !all.Contains(tmp.TrimEnd('\\'))
                && !all.ToLowerInvariant().Contains("temp")
        );
        T(
            "ui: audit path is drive letter + file",
            () =>
                a.audit[1].Contains(" path=" + char.ToUpperInvariant(tmp[0]) + ":file ")
                && a.audit[3].Contains(" cwd=" + char.ToUpperInvariant(tmp[0]) + ":file")
        );
        T(
            "ui: audit for an unknown op does not echo it",
            () =>
            {
                au.Handle("{\"op\":\"my secret op\"}");
                return a.audit[a.audit.Count - 1] == "unknown bad_request";
            }
        );
        T(
            "audit: hello is not logged",
            () =>
            {
                int n0 = a.audit.Count;
                au.Handle("{\"op\":\"hello\"}");
                return a.audit.Count == n0;
            }
        );
        T(
            "audit: a request that cannot be read (lone surrogate) = bad_request and logged",
            () =>
            {
                a.on = true;
                int n0 = a.audit.Count;
                var r = au.Handle("{\"op\":\"rename\",\"session\":1,\"name\":\"\\ud800x\"}");
                return Err(r) == "bad_request" && a.audit.Count == n0 + 1 && a.audit[a.audit.Count - 1].EndsWith("bad_request");
            }
        );
        {
            var ag = new AuditGate();
            var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var w = new List<string>();
            for (int i = 0; i < 50; i++)
                w.AddRange(ag.Take("fence s=3 ok asking", t0.AddMilliseconds(i * 10)));
            w.AddRange(ag.Take("split s=3 ok new=9", t0.AddSeconds(1)));
            T(
                "audit gate: identical lines collapse into one + a count",
                () =>
                    w.Count == 3
                    && w[0] == "fence s=3 ok asking"
                    && w[1] == "(previous line repeated 49 more times)"
                    && w[2] == "split s=3 ok new=9"
            );
            var ag2 = new AuditGate();
            var w2 = new List<string>();
            for (int i = 0; i < 300; i++)
                w2.AddRange(ag2.Take("state ok " + i, t0.AddMilliseconds(i)));
            for (int i = 0; i < 40; i++)
                w2.AddRange(ag2.Take("focus s=" + i + " ok", t0.AddMilliseconds(400 + i)));
            T("audit gate: read noise capped at 120 a minute", () => w2.FindAll(x => x.StartsWith("state")).Count == 120);
            T("audit gate: control-op lines are never dropped by noise", () => w2.FindAll(x => x.StartsWith("focus")).Count == 40);
            T("audit gate: dropped noise is counted", () => w2.Exists(x => x.Contains("180 refused / read / fence lines not written")));
        }
        {
            var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            T(
                "audit gate: only SUCCEEDED control ops are important",
                () =>
                    AuditGate.Important("split s=1 ok new=4")
                    && !AuditGate.Important("split s=1 rate_limited")
                    && !AuditGate.Important("focus s=1 disabled")
                    && !AuditGate.Important("? bad_request")
                    && AuditGate.Important("switch on (owner)")
                    && AuditGate.Important("new-session s=4 fenced")
            );
            var ag3 = new AuditGate();
            var w3 = new List<string>();
            for (int i = 0; i < 300; i++)
                w3.AddRange(ag3.Take("focus s=" + i + " disabled", t0.AddMilliseconds(i)));
            T("audit gate: refusals a client can produce at will are capped", () => w3.FindAll(x => x.StartsWith("focus")).Count == 120);
            var fz = new Fake { on = true };
            var fh = fz.Host();
            fh.Now = () => t0;
            var fs2 = new UiAgentServer(fh, "unused");
            int okc = 0;
            string lastR = null;
            for (int i = 0; i < 61; i++)
            {
                lastR = fs2.Handle("{\"op\":\"hello\"}");
                if (IsOk(lastR))
                    okc++;
            }
            T(
                "ui: at most 60 requests a second, checked before the request is read",
                () => okc == 60 && Err(lastR) == "rate_limited" && Err(fs2.Handle("not json at all")) == "rate_limited"
            );
        }
        { // a junction inside the session's folder that points outside is refused
            string root = Path.Combine(Path.GetTempPath(), "uiagent-junction-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string target = root + "-outside";
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(target);
            string link = Path.Combine(root, "link");
            var pi = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                }
            );
            pi.WaitForExit(5000);
            T(
                "cwd: junction below the session folder is refused (NoLinkBelow)",
                () => Directory.Exists(link) && !UiAgentCore.NoLinkBelow(link, root) && UiAgentCore.NoLinkBelow(root, root)
            );
            var jf = new Fake { on = true, start = root };
            var js = new UiAgentServer(jf.Host(), "unused");
            T(
                "split: cwd through a junction is refused",
                () =>
                    Err(
                        js.Handle(
                            "{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\",\"cwd\":"
                                + JsonSerializer.Serialize(link)
                                + "}"
                        )
                    ) == "refused"
                    && jf.calls.Count == 0
            );
            jf.page = (op, a) => "{\"ok\":true,\"data\":{\"newSession\":5}}";
            T(
                "split: the page gets a deadline",
                () =>
                    IsOk(js.Handle("{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\"}"))
                    && jf.calls[0].Contains("\"deadline\":")
            );
            try
            {
                Directory.Delete(link);
                Directory.Delete(root, true);
                Directory.Delete(target, true);
            }
            catch { }
        }
        { // the window's list of agent-created sessions and start folders
            var asx = new AgentSessions();
            asx.FirstStart(3, "C:\\work\\proj");
            asx.Mark(3);
            bool ch;
            asx.Prune(new HashSet<int>(), new HashSet<int> { 3 }, new HashSet<int>(), out ch);
            T("sessions: a session host restart (id not live, still a saved tab) keeps the fence", () => asx.IsMade(3));
            T(
                "sessions: ... and keeps the first start folder; a restart cannot change it",
                () => !asx.FirstStart(3, "C:\\") && asx.StartOf(3) == "C:\\work\\proj"
            );
            var s2 = new AgentSessions();
            s2.Load(asx.Save());
            T("sessions: survives a window restart (save / load)", () => s2.IsMade(3) && s2.StartOf(3) == "C:\\work\\proj");
            var instA = new Dictionary<int, string> { [3] = "i3", [8] = "i8a" };
            var fenced = s2.Prune(new HashSet<int> { 3, 8 }, new HashSet<int>(), new HashSet<int> { 8 }, instA, out ch);
            T(
                "sessions: a chilli-cli session started while the window was closed is fenced at start",
                () => s2.IsMade(8) && fenced.Contains(8) && ch
            );
            T("sessions: only the user's touch clears it", () => s2.Touch(8) && !s2.IsMade(8));
            s2.Prune(new HashSet<int> { 3, 8 }, new HashSet<int>(), new HashSet<int> { 8 }, instA, out ch);
            T(
                "sessions: a session the user already touched is not fenced again at the next start (same instance)",
                () => !s2.IsMade(8) && s2.IsSeen(8)
            );
            var s2b = new AgentSessions();
            s2b.Load(s2.Save());
            s2b.Prune(new HashSet<int> { 3, 8 }, new HashSet<int>(), new HashSet<int> { 8 }, instA, out ch);
            T("sessions: user-seen + its instance survive a window restart (save / load)", () => !s2b.IsMade(8) && s2b.IsSeen(8));
            var fz = s2.Prune(
                new HashSet<int> { 3, 8 },
                new HashSet<int>(),
                new HashSet<int> { 8 },
                new Dictionary<int, string> { [3] = "i3", [8] = "i8b" },
                out ch
            );
            T(
                "id 8 reused by a new session instance (host restart) does not inherit 'user-seen': fenced again",
                () => s2.IsMade(8) && fz.Contains(8) && !s2.IsSeen(8)
            );
            s2.Touch(8);
            var fo = s2.Prune(new HashSet<int> { 3, 8 }, new HashSet<int>(), new HashSet<int> { 8 }, new Dictionary<int, string>(), out ch);
            T(
                "a host that sends no instance (older host) = unknown instance: user-seen dropped, fenced again",
                () => s2.IsMade(8) && fo.Contains(8)
            );
            var sx = new AgentSessions();
            sx.SetInst(4, "i4a");
            sx.SetStart(4, "C:\\proj");
            sx.Prune(new HashSet<int> { 4 }, new HashSet<int>(), new HashSet<int>(), new Dictionary<int, string> { [4] = "i4b" }, out ch);
            T(
                "start folder of an older instance is dropped when the id comes back as a new instance (splits refused)",
                () => sx.StartOf(4) == null
            );
            T(
                "a session that the window starts again after a restart of the host keeps its folder, for that instance only",
                () =>
                {
                    var one = new HashSet<int> { 4 };
                    var none = new HashSet<int>();
                    var a = new AgentSessions();
                    a.SetInst(4, "i4a");
                    a.SetStart(4, "C:\\proj");
                    var b = new AgentSessions();
                    b.Load(a.Save());
                    b.Restarted(4, b.StartOf(4));
                    b.Prune(one, one, none, new Dictionary<int, string> { [4] = "i4b" }, out _);
                    b.Prune(one, one, none, new Dictionary<int, string> { [4] = "i4b" }, out _);
                    bool kept = b.StartOf(4) == "C:\\proj";
                    b.Prune(one, one, none, new Dictionary<int, string> { [4] = "i4c" }, out _);
                    a.Restarted(4, "C:\\other"); // not the recorded folder: the record stays with the old instance
                    a.Prune(one, one, none, new Dictionary<int, string> { [4] = "i4b" }, out _);
                    return kept && b.StartOf(4) == null && a.StartOf(4) == null;
                }
            );
            var sn = new AgentSessions();
            sn.FirstStart(6, "C:\\old");
            sn.Touch(6);
            sn.NewStart(6, "C:\\new");
            T(
                "a brand-new session with a known id (page 'new', restart=false) overwrites the start folder and clears user-seen",
                () => sn.StartOf(6) == "C:\\new" && !sn.IsSeen(6)
            );
            T(
                "a brand-new session with an unknown folder has no start folder (splits refused)",
                () =>
                {
                    sn.NewStart(6, "\\\\host\\share");
                    return sn.StartOf(6) == null;
                }
            );
            s2.Prune(new HashSet<int>(), new HashSet<int>(), new HashSet<int>(), out ch);
            T(
                "sessions: ids neither live nor saved are dropped (an id can come back for another session)",
                () => !s2.IsMade(3) && s2.StartOf(3) == null && ch
            );
            var s3 = new AgentSessions();
            s3.Mark(5);
            s3.FirstStart(5, "C:\\a");
            s3.Close(5);
            T("sessions: closing a session clears its fence and folder", () => !s3.IsMade(5) && s3.StartOf(5) == null);
            T(
                "sessions: an unknown start folder stays unknown",
                () => new AgentSessions().StartOf(9) == null && !new AgentSessions().FirstStart(9, "\\\\host\\share")
            );
            T(
                "sessions: garbage file is ignored",
                () =>
                {
                    var s4 = new AgentSessions();
                    try
                    {
                        s4.Load("{\"made\":\"x\",\"start\":[1]}");
                    }
                    catch
                    {
                        return false;
                    }
                    return s4.MadeIds().Count == 0;
                }
            );
        }
        T(
            "cwd: a fixed disk passes, unknown roots fail closed",
            () => UiAgentCore.FixedDrive(Path.GetTempPath()) && !UiAgentCore.FixedDrive("Q:\\nothing-here") && !UiAgentCore.FixedDrive(null)
        );
        T(
            "cwd: '..' is resolved before the page sees it",
            () =>
            {
                a.on = true;
                var c = new Fake { on = true };
                var cs2 = new UiAgentServer(c.Host(), "unused");
                string sub = Path.Combine(Path.GetTempPath().TrimEnd('\\'), "..", Path.GetFileName(Path.GetTempPath().TrimEnd('\\')));
                cs2.Handle(
                    "{\"op\":\"split\",\"session\":1,\"side\":\"right\",\"kind\":\"shell\",\"cwd\":" + JsonSerializer.Serialize(sub) + "}"
                );
                return c.calls.Count == 1 && !c.calls[0].Contains("..");
            }
        );
        T(
            "ui: Drive() never returns the path",
            () =>
                UiAgentCore.Drive("D:\\private\\x.txt") == "D:file"
                && UiAgentCore.Drive("\\\\h\\s") == "file"
                && UiAgentCore.Drive(null) == "file"
        );

        // Client user check
        var me = WindowsIdentity.GetCurrent().User;
        var other = new SecurityIdentifier("S-1-5-21-1-2-3-500");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        T("ui: client SID same user ok", () => UiAgentCore.ClientCheck(me, me) == null);
        T(
            "ui: client SID other user refused",
            () => UiAgentCore.ClientCheck(other, me) != null && UiAgentCore.ClientCheck(system, me) != null
        );
        T(
            "ui: client SID unreadable refused (fail closed)",
            () => UiAgentCore.ClientCheck(null, me) != null && UiAgentCore.ClientCheck(me, null) != null
        );

        // Line reader
        int st;
        T(
            "ui: ReadLine reads one line",
            () =>
                UiAgentCore.ReadLine(new MemoryStream(Encoding.UTF8.GetBytes("{\"op\":\"hello\"}\r\nrest")), 100, 1000, out st)
                    == "{\"op\":\"hello\"}"
                && st == 0
        );
        T(
            "ui: ReadLine refuses over the cap",
            () =>
                UiAgentCore.ReadLine(new MemoryStream(new byte[UiAgentCore.MaxLine + 10]), UiAgentCore.MaxLine, 3000, out st) == null
                && st == 3
        );
        T("ui: ReadLine EOF with nothing = closed", () => UiAgentCore.ReadLine(new MemoryStream(), 100, 1000, out st) == null && st == 1);
        T(
            "ui: LineReader keeps the bytes after a line for the next call",
            () =>
            {
                var lr = new LineReader(new MemoryStream(Encoding.UTF8.GetBytes("a\nbb\n\nccc")));
                int s1,
                    s2,
                    s3,
                    s4,
                    s5;
                return lr.Read(10, 500, out s1) == "a"
                    && lr.Read(10, 500, out s2) == "bb"
                    && lr.Read(10, 500, out s3) == ""
                    && lr.Read(10, 500, out s4) == "ccc"
                    && lr.Read(10, 500, out s5) == null
                    && s5 == 1;
            }
        );
        T(
            "ui: ReadLine last line without newline counts",
            () => UiAgentCore.ReadLine(new MemoryStream(Encoding.UTF8.GetBytes("abc")), 100, 1000, out st) == "abc" && st == 0
        );

        // Session environment (CHILLI_SESSION_ID / CHILLI_TAB_ID)
        T("env: PowerShell prefix", () => SessionEnv.PowerShell(3) == "$env:CHILLI_SESSION_ID='3';$env:CHILLI_TAB_ID='3'; ");
        T("env: cmd prefix", () => SessionEnv.Cmd(12) == "set \"CHILLI_SESSION_ID=12\"&& set \"CHILLI_TAB_ID=12\"");
        T("env: negative id clamps", () => SessionEnv.Id(-5) == "0");
        string lc = "powershell.exe -NoLogo -NoExit -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes("npm run dev"));
        T(
            "env: command launcher re-encoded with the prefix",
            () =>
            {
                string w = SessionEnv.WrapCustom(lc, 7);
                string b = w.Substring(w.LastIndexOf(' ') + 1);
                return w.StartsWith("powershell.exe -NoLogo -NoExit -EncodedCommand ")
                    && Encoding.Unicode.GetString(Convert.FromBase64String(b))
                        == "$env:CHILLI_SESSION_ID='7';$env:CHILLI_TAB_ID='7'; npm run dev";
            }
        );
        T(
            "env: any other custom command unchanged",
            () =>
                SessionEnv.WrapCustom("wsl.exe -d Ubuntu", 7) == "wsl.exe -d Ubuntu"
                && SessionEnv.WrapCustom(lc + " & calc", 7) == lc + " & calc"
                && SessionEnv.WrapCustom(null, 1) == null
        );

        // Process tree
        var ps = new List<UiProcTree.P>
        {
            new UiProcTree.P
            {
                Id = 10,
                Parent = 1,
                Name = "pwsh.exe",
            },
            new UiProcTree.P
            {
                Id = 11,
                Parent = 10,
                Name = "node.exe",
            },
            new UiProcTree.P
            {
                Id = 12,
                Parent = 11,
                Name = "C:\\x\\git.exe",
            },
            new UiProcTree.P
            {
                Id = 13,
                Parent = 99,
                Name = "other.exe",
            },
            new UiProcTree.P
            {
                Id = 14,
                Parent = 14,
                Name = "loop.exe",
            },
        };
        T(
            "ui: process tree has the children with image names only",
            () =>
            {
                var j = J(JsonSerializer.Serialize(UiProcTree.Tree(10, ps)));
                var c = j.GetProperty("children");
                return j.GetProperty("pid").GetInt32() == 10
                    && j.GetProperty("name").GetString() == "pwsh.exe"
                    && c.GetArrayLength() == 2
                    && c[1].GetProperty("name").GetString() == "git.exe"
                    && c[1].GetProperty("parentPid").GetInt32() == 11;
            }
        );
        T("ui: process tree of a gone pid is null", () => UiProcTree.Tree(55, ps) == null);
        var many = new List<UiProcTree.P>
        {
            new UiProcTree.P
            {
                Id = 1,
                Parent = 0,
                Name = "a",
            },
        };
        for (int i = 2; i < 600; i++)
            many.Add(
                new UiProcTree.P
                {
                    Id = i,
                    Parent = i - 1,
                    Name = "x",
                }
            );
        T(
            "ui: process tree capped",
            () => J(JsonSerializer.Serialize(UiProcTree.Tree(1, many))).GetProperty("children").GetArrayLength() == 200
        );

        // The real pipe (fake page)
        string name = "Chilli.ui.test" + Guid.NewGuid().ToString("N").Substring(0, 12);
        var pf = new Fake { on = true };
        var srv = new UiAgentServer(pf.Host(), name);
        srv.Start();
        T(
            "ui pipe: two requests on one connection",
            () =>
            {
                using (var c = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
                {
                    c.Connect(3000);
                    var w = new StreamWriter(c, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                    var rd = new StreamReader(c, Encoding.UTF8);
                    w.WriteLine("{\"op\":\"hello\"}");
                    string r1 = rd.ReadLine();
                    w.WriteLine("{\"op\":\"state\"}");
                    string r2 = rd.ReadLine();
                    return IsOk(r1) && IsOk(r2) && J(r1).GetProperty("data").GetProperty("enabled").GetBoolean();
                }
            }
        );
        T(
            "ui pipe: one-shot client (write, read, close)",
            () =>
            {
                for (int i = 0; i < 5; i++)
                    using (var c = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
                    {
                        c.Connect(3000);
                        var b = Encoding.UTF8.GetBytes("{\"op\":\"fence\"}\n");
                        c.Write(b, 0, b.Length);
                        if (!IsOk(new StreamReader(c, Encoding.UTF8).ReadLine()))
                            return false;
                    }
                return true;
            }
        );
        T(
            "ui pipe: oversized line answered bad_request then closed",
            () =>
            { // asynchronous client handle: a synchronous one cannot read while its own big write is still pending
                using (
                    var c = new NamedPipeClientStream(
                        ".",
                        name,
                        PipeDirection.InOut,
                        PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous
                    )
                )
                {
                    c.Connect(3000);
                    var big = Encoding.UTF8.GetBytes("{\"op\":\"" + new string('x', UiAgentCore.MaxLine + 100) + "\"}\n");
                    var wt = new Thread(() =>
                    {
                        try
                        {
                            c.Write(big, 0, big.Length);
                        }
                        catch { }
                    })
                    {
                        IsBackground = true,
                    };
                    wt.Start();
                    string r = null;
                    try
                    {
                        r = new StreamReader(c, Encoding.UTF8).ReadLine();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("  oversized read threw " + ex.GetType().Name + " " + ex.Message);
                    }
                    if (r == null || Err(r) != "bad_request")
                        Console.WriteLine("  oversized got " + (r ?? "<null>") + " audit=" + string.Join("|", pf.audit));
                    return r != null && Err(r) == "bad_request";
                }
            }
        );
        T(
            "ui pipe: three clients at once are all answered",
            () =>
            {
                var res = new bool[3];
                var ts = new Thread[3];
                for (int i = 0; i < 3; i++)
                {
                    int n = i;
                    ts[i] = new Thread(() =>
                    {
                        try
                        {
                            using (var c = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
                            {
                                c.Connect(5000);
                                var b = Encoding.UTF8.GetBytes("{\"op\":\"hello\"}\n");
                                c.Write(b, 0, b.Length);
                                res[n] = IsOk(new StreamReader(c).ReadLine());
                            }
                        }
                        catch { }
                    });
                    ts[i].Start();
                }
                foreach (var t in ts)
                    t.Join(8000);
                return res[0] && res[1] && res[2];
            }
        );
        srv.Stop();
        // a pipe name somebody else created first is never served (FirstPipeInstance, fail closed)
        string taken = "Chilli.ui.test" + Guid.NewGuid().ToString("N").Substring(0, 12);
        using (var squat = new NamedPipeServerStream(taken, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            var qf = new Fake();
            var q = new UiAgentServer(qf.Host(), taken);
            q.Start();
            for (int i = 0; i < 40 && q.FailedReason == null; i++)
                Thread.Sleep(50);
            T(
                "ui pipe: name already in use = not served (fail closed)",
                () => q.FailedReason != null && qf.audit.Contains("pipe refused name-in-use")
            );
            squat.Dispose();
            for (int i = 0; i < 160 && q.FailedReason != null; i++)
                Thread.Sleep(50);
            T(
                "ui pipe: served again once the name is free, told once each way",
                () =>
                    q.FailedReason == null
                    && qf.audit.FindAll(x => x == "pipe refused name-in-use").Count == 1
                    && qf.audit.Contains("pipe free again")
            );
            q.Stop();
        }
    }
}
