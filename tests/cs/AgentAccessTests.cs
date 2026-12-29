using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// The user's saved agent switches, the settings / action commands, what a session that is no watcher may do, and the
// Files tab's reader (app\AgentAccess.cs, UiAgentCore.cs, UiDriveCore.cs, SessionFiles.cs) + live output (Activity.cs).
static class AgentAccessTests
{
    static string Err(string r)
    {
        using (var d = JsonDocument.Parse(r))
            return d.RootElement.GetProperty("ok").GetBoolean() ? "ok" : d.RootElement.GetProperty("error").GetString();
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-access-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        string f = Path.Combine(dir, "sw.json");
        try
        {
            T(
                "access: nothing saved = control, see, type and read are on, answering is off",
                () =>
                {
                    var a = new AgentAccess(f);
                    return a.Start("control", null)
                        && a.Start("shot", null)
                        && a.Start("type", null)
                        && a.Start("read", null)
                        && !a.Start("answer", null);
                }
            );
            T(
                "access: config.json false wins",
                () =>
                {
                    var a = new AgentAccess(f);
                    return !a.Start("control", false) && !a.Start("type", false) && a.Start("answer", true);
                }
            );
            T(
                "access: off is kept for the next start, on again too",
                () =>
                {
                    var a = new AgentAccess(f);
                    if (!a.Set("type", false))
                        return false;
                    var b = new AgentAccess(f);
                    if (b.Start("type", null) || !b.Start("read", null) || b.Start("type", true))
                        return false;
                    b.Set("type", true);
                    return new AgentAccess(f).Start("type", null);
                }
            );
            T(
                "access: answering is never kept",
                () =>
                {
                    new AgentAccess(f).Set("answer", true);
                    return !new AgentAccess(f).Start("answer", null);
                }
            );
            foreach (var bad in new[] { "{", "[]", "", "null", "{\"control\":" })
                T(
                    "access: a damaged file = everything off: " + bad,
                    () =>
                    {
                        File.WriteAllText(f, bad);
                        var a = new AgentAccess(f);
                        return a.Broken && !a.Start("control", null) && !a.Start("read", true) && !a.Start("answer", true);
                    }
                );
            T(
                "access: after a damaged file only what the user switches on comes back",
                () =>
                {
                    File.WriteAllText(f, "{");
                    var a = new AgentAccess(f);
                    a.Tell();
                    if (File.ReadAllText(f) != "{")
                        return false;
                    a.Set("control", true);
                    var b = new AgentAccess(f);
                    return b.Start("control", null) && !b.Start("type", null) && !b.Start("read", null) && !b.Start("shot", null);
                }
            );
            T(
                "access: a value that is not true counts as off",
                () =>
                {
                    File.WriteAllText(f, "{\"control\":1,\"read\":\"true\",\"type\":null}");
                    var a = new AgentAccess(f);
                    return !a.Start("control", null) && !a.Start("read", null) && !a.Start("type", null) && a.Start("shot", null);
                }
            );
            T(
                "hint: no quotes or shell characters, kept out when the user has their own",
                () =>
                    AgentHint.Text.IndexOfAny("'\"`$%&|<>^!\\\r\n".ToCharArray()) < 0
                    && AgentHint.Args("claude", x => "'" + x + "'").StartsWith(" --append-system-prompt 'You")
                    && AgentHint.Args("claude --append-system-prompt x", x => x) == ""
            );

            T("hint: points to the manual", () => AgentHint.Text.Contains("chilli-cli guide") && AgentHint.Text.Length < 2400);
            T(
                "allowed without asking: only the manual, the command list and facts of the window",
                () =>
                    AgentHint.Allow.All(a =>
                        a.StartsWith("Bash(chilli-cli ") && a.EndsWith(")") && (a.StartsWith("Bash(chilli-cli guide") || !a.Contains("*"))
                    )
                    && !AgentHint.Allow.Any(a =>
                        new[] { " set ", " type", " read", " answer", " new", " send", " capture", "screenshot", " action " }.Any(
                            a.Contains
                        )
                    )
            );
            T(
                "allowed for keys only by the switch of the owner, and never a command that starts programs",
                () => !AgentHint.Allow.Contains(AgentHint.AllowKeys) && AgentHint.AllowKeys == "Bash(chilli-cli keys call:*)"
            );
            var gp = Guide.Parse(Guide.Load());
            string First(string q)
            {
                var r = Guide.Find(gp, q);
                return r.Count == 0 ? "" : r[0].Id;
            }
            T(
                "rules only with fixed folders in PATH",
                () =>
                    AgentHint.PathFixed("/usr/bin:/opt/homebrew/bin", true)
                    && !AgentHint.PathFixed("/usr/bin:.", true)
                    && !AgentHint.PathFixed("/usr/bin::/bin", true)
                    && !AgentHint.PathFixed("node_modules/.bin:/bin", true)
                    && !AgentHint.PathFixed("", true)
                    && AgentHint.PathFixed("C" + ":\\Windows;\"C" + ":\\Program Files\\x\";", false)
                    && !AgentHint.PathFixed("C" + ":\\Windows;.\\bin", false)
                    && !AgentHint.PathFixed("C" + ":\\Windows;C" + ":bin", false)
            );
            T(
                "guide: is in the program, with every topic",
                () => gp.Count > 100 && gp[0].Id == "start" && gp.Select(p => p.Id).Distinct().Count() == gp.Count
            );
            T(
                "guide: without words the overview and all topics",
                () =>
                {
                    string g = Guide.Answer(Guide.Load(), "");
                    return g.Contains("nothing to set up") && gp.Skip(1).All(p => g.Contains(p.Id)) && g.Length < 9000;
                }
            );
            foreach (
                var (q, id) in new[]
                {
                    ("phone", "phone-remote"),
                    ("how do I connect my phone?", "phone-remote"),
                    ("workspaces", "workspaces"),
                    ("what is new", "whats-new"),
                    ("split pane", "splits"),
                    ("phone-remote", "phone-remote"),
                }
            )
                T("guide finds: " + q, () => First(q) == id || First(q).Contains("phone") && id.Contains("phone"));
            T("guide: a word in a title beats words in the text", () => Guide.Find(gp, "change theme")[0].Id.Contains("theme"));
            T(
                "guide: nothing found is said",
                () => Guide.Answer(Guide.Load(), "zzqqxx").StartsWith("Nothing about that") && Guide.Answer("", "x") == null
            );
            T(
                "hint: the user's own words lead to this window",
                () => AgentHint.Text.Contains("When the user says Chilli") && AgentHint.Text.Contains("chilli-cli ui screenshot")
            );
            T(
                "hint: a typed claude gets it in PowerShell, short enough for a command line",
                () =>
                {
                    string p = AgentHint.PowerShell();
                    return p.Contains("$env:CHILLI_AGENT_NOTE='" + AgentHint.Text + "'")
                        && p.Contains("function global:claude")
                        && p.Contains("-CommandType Function,Alias")
                        && p.IndexOf('\n') < 0
                        && Convert.ToBase64String(Encoding.Unicode.GetBytes(p)).Length < 12000;
                }
            );
            T(
                "hint: left out when the Windows command line would be too long",
                () => AgentHint.WithPowerShell("x").Length > 100 && AgentHint.WithPowerShell(new string('x', 11000)).Length == 11000
            );
            {
                string pf = Environment.GetEnvironmentVariable("CHILLI_TEST_PS_OUT");
                if (!string.IsNullOrEmpty(pf))
                    File.WriteAllText(pf, AgentHint.PowerShell());
            }
            T(
                "access: a switch file that cannot be read = everything off",
                () =>
                {
                    string d2 = Path.Combine(dir, "isdir");
                    Directory.CreateDirectory(d2);
                    var a = new AgentAccess(d2);
                    return a.Broken && !a.Start("control", null);
                }
            );

            string V(string json, out JsonObject a)
            {
                using (var d = JsonDocument.Parse(json))
                {
                    var r = d.RootElement;
                    return UiAgentCore.Validate(r.GetProperty("op").GetString(), r, out a, out _, out _);
                }
            }
            T(
                "set: text, number, yes / no and null are taken",
                () =>
                    V("{\"op\":\"set\",\"key\":\"theme\",\"value\":\"light\"}", out _) == null
                    && V("{\"op\":\"set\",\"key\":\"font.size\",\"value\":15}", out _) == null
                    && V("{\"op\":\"set\",\"key\":\"copyOnSelect\",\"value\":true}", out _) == null
                    && V("{\"op\":\"set\",\"key\":\"theme\",\"value\":null}", out _) == null
            );
            foreach (
                var bad in new[]
                {
                    "{\"op\":\"set\",\"key\":\"theme\"}",
                    "{\"op\":\"set\",\"key\":\"a b\",\"value\":1}",
                    "{\"op\":\"set\",\"key\":\"__proto__\",\"value\":1}",
                    "{\"op\":\"set\",\"key\":\"theme\",\"value\":[1]}",
                    "{\"op\":\"set\",\"key\":\"theme\",\"value\":{\"a\":1}}",
                    "{\"op\":\"set\",\"key\":\"theme\",\"value\":\"" + new string('x', 101) + "\"}",
                    "{\"op\":\"action\"}",
                    "{\"op\":\"action\",\"name\":\"echo:x\"}",
                    "{\"op\":\"action\",\"name\":\"settings\",\"arg\":\"a/b\"}",
                }
            )
                T("set / action refused: " + bad.Substring(0, Math.Min(60, bad.Length)), () => V(bad, out _) != null);

            // a session that is no watcher: looks, types and starts sessions; never answers, never steers a watcher
            int caller = 3;
            bool made = false,
                type = true,
                read = true,
                on = true;
            var pages = new List<string>();
            var hub = new WatcherHub { Now = () => new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc) };
            var h = new UiAgentHost
            {
                Enabled = () => on,
                TypeOn = () => on && type,
                AnswerOn = () => true,
                ReadOn = () => on && read,
                CallerSession = p => caller,
                Received = id => 1,
                IsMade = id => made && id == 3,
                StartCwd = id => dir,
                Hub = hub,
                Page = (op, a) =>
                {
                    pages.Add(op);
                    return op == "type"
                        ? "{\"ok\":true,\"data\":{\"session\":4,\"bytes\":2,\"needEnter\":false}}"
                        : "{\"ok\":true,\"data\":{}}";
                },
            };
            var srv = new UiAgentServer(h, "unused");
            string Op(string s) => Err(srv.Handle(s, 1));
            h.IsLocal = id => id == caller;
            T(
                "a session with a local model: does not type into a cloud session",
                () => Op("{\"op\":\"type\",\"session\":4,\"text\":\"hi\"}") == "refused"
            );
            T(
                "a session with a local model: does not split",
                () => Op("{\"op\":\"split\",\"session\":4,\"side\":\"right\",\"kind\":\"claude\"}") == "refused"
            );
            T(
                "a session with a local model: does not start a session",
                () => Op("{\"op\":\"new\",\"kind\":\"claude\",\"cwd\":\"" + dir.Replace("\\", "\\\\") + "\"}") == "refused"
            );
            h.IsLocal = id => false;
            T("any session: may split", () => Op("{\"op\":\"split\",\"session\":4,\"side\":\"right\",\"kind\":\"claude\"}") == "ok");
            T("any session: may read another one", () => Op("{\"op\":\"read\",\"session\":4}") == "ok");
            T(
                "any session: may type into another one",
                () => Op("{\"op\":\"type\",\"session\":4,\"text\":\"hi\"}") == "ok" && pages.Contains("type")
            );
            T("any session: never into itself", () => Op("{\"op\":\"type\",\"session\":3,\"text\":\"hi\"}") == "refused");
            pages.Clear();
            T(
                "any session: cannot answer a permission question, even with that switch on",
                () =>
                    Op("{\"op\":\"answer\",\"session\":4,\"choice\":\"yes\",\"promptHash\":\"00112233445566\"}") == "refused"
                    && Op("{\"op\":\"answer\",\"session\":4,\"choice\":\"no\",\"promptHash\":\"00112233445566\"}") == "refused"
                    && pages.Count == 0
            );
            T(
                "any session: watcher commands stay the watcher's",
                () => Op("{\"op\":\"watcher-info\"}") == "refused" && Op("{\"op\":\"tasks\"}") == "refused"
            );
            T(
                "outside Chilli: no typing, no reading of sessions",
                () =>
                {
                    caller = 0;
                    bool r =
                        Op("{\"op\":\"type\",\"session\":4,\"text\":\"hi\"}") == "refused"
                        && Op("{\"op\":\"read\",\"session\":4}") == "refused";
                    caller = 3;
                    return r;
                }
            );
            T(
                "a session an agent started and the user has not opened: no powers",
                () =>
                {
                    made = true;
                    bool r = Op("{\"op\":\"read\",\"session\":4}") == "refused";
                    made = false;
                    return r;
                }
            );
            T(
                "switches off: read, type and everything else are refused",
                () =>
                {
                    read = false;
                    type = false;
                    bool r =
                        Op("{\"op\":\"read\",\"session\":4}") == "disabled"
                        && Op("{\"op\":\"type\",\"session\":4,\"text\":\"a\"}") == "disabled";
                    on = false;
                    r &=
                        Op("{\"op\":\"settings\"}") == "disabled"
                        && Op("{\"op\":\"set\",\"key\":\"theme\",\"value\":\"light\"}") == "disabled"
                        && Op("{\"op\":\"action\",\"name\":\"zen\"}") == "disabled"
                        && Op("{\"op\":\"actions\"}") == "disabled";
                    on = true;
                    read = type = true;
                    return r;
                }
            );
            T(
                "no typing back: a session cannot give itself orders through another one",
                () =>
                {
                    caller = 4;
                    bool r = Op("{\"op\":\"type\",\"session\":3,\"text\":\"do it\"}") == "refused";
                    caller = 3;
                    return r;
                }
            );
            T(
                "saved watcher runs not readable: every session counts as a former watcher",
                () =>
                {
                    var hx = new WatcherHub { Now = hub.Now };
                    bool before = hx.WasWatcher(5);
                    hx.LoadFailed = true;
                    return !before && hx.WasWatcher(5);
                }
            );
            T(
                "a session a watcher steers cannot read, type or start others",
                () =>
                {
                    var hs = new WatcherHub { Now = hub.Now };
                    hs.Create("w", 5, "safe", false, "chosen", new[] { 3 }, new List<string> { dir }, null, 8, 400, -1, -1, "brief");
                    h.Hub = hs;
                    bool r =
                        Op("{\"op\":\"read\",\"session\":4}") == "refused"
                        && Op("{\"op\":\"type\",\"session\":6,\"text\":\"x\"}") == "refused"
                        && Op("{\"op\":\"new\",\"kind\":\"shell\",\"cwd\":" + JsonSerializer.Serialize(dir) + "}") == "refused";
                    h.Hub = hub;
                    return r;
                }
            );
            T(
                "a watcher is steered by the user only",
                () =>
                {
                    hub.Create("w", 5, "safe", false, "chosen", new[] { 4 }, new List<string> { dir }, null, 8, 400, -1, -1, "brief");
                    return Op("{\"op\":\"type\",\"session\":5,\"text\":\"stop\"}") == "refused";
                }
            );
            T(
                "set counts as a control command (30 a minute)",
                () =>
                {
                    int ok = 0;
                    for (int i = 0; i < 40; i++)
                        if (Op("{\"op\":\"set\",\"key\":\"theme\",\"value\":\"light\"}") == "ok")
                            ok++;
                    return ok <= 30 && ok > 20;
                }
            );

            // the Files tab
            string rec = Path.Combine(dir, "s.jsonl");
            string J(object o)
            {
                return JsonSerializer.Serialize(o) + "\n";
            }
            string ts = "2026-12-23T07:00:00.000Z";
            string png = Convert.ToBase64String(new byte[] { 1, 2, 3 });
            object Img()
            {
                return new
                {
                    type = "image",
                    source = new
                    {
                        type = "base64",
                        media_type = "image/png",
                        data = png,
                    },
                };
            }
            string edit = J(
                new
                {
                    type = "user",
                    timestamp = ts,
                    message = new
                    {
                        content = new[]
                        {
                            new
                            {
                                type = "tool_result",
                                tool_use_id = "a",
                                content = "ok",
                            },
                        },
                    },
                    toolUseResult = new
                    {
                        filePath = "/w/a.ts",
                        structuredPatch = new[] { new { lines = new[] { "+1", "+2", "-3", " 4" } } },
                    },
                }
            );
            File.WriteAllText(
                rec,
                edit
                    + J(
                        new
                        {
                            type = "user",
                            timestamp = ts,
                            message = new { content = "x" },
                            toolUseResult = new
                            {
                                type = "create",
                                filePath = "/w/new.md",
                                content = "a\nb\n",
                                structuredPatch = new object[0],
                            },
                        }
                    )
                    + J(
                        new
                        {
                            type = "user",
                            timestamp = ts,
                            message = new { content = "x" },
                            toolUseResult = new
                            {
                                stdout = "",
                                bashEditDiff = new
                                {
                                    files = new object[]
                                    {
                                        new { filePath = "/w/a.ts", hunks = new[] { new { lines = new[] { "+z" } } } },
                                        new
                                        {
                                            filePath = "/w/sh.py",
                                            created = true,
                                            hunks = new[] { new { lines = new[] { "+a", "+b" } } },
                                        },
                                    },
                                },
                            },
                        }
                    )
                    + J(
                        new
                        {
                            type = "assistant",
                            message = new
                            {
                                content = new[]
                                {
                                    new
                                    {
                                        type = "tool_use",
                                        id = "r1",
                                        name = "Read",
                                        input = new { file_path = "/w/shot.png" },
                                    },
                                },
                            },
                        }
                    )
                    + J(
                        new
                        {
                            type = "user",
                            timestamp = ts,
                            message = new
                            {
                                content = new[]
                                {
                                    new
                                    {
                                        type = "tool_result",
                                        tool_use_id = "r1",
                                        content = new[] { Img() },
                                    },
                                },
                            },
                        }
                    )
                    + J(
                        new
                        {
                            type = "user",
                            timestamp = ts,
                            message = new { content = new object[] { new { type = "text", text = "see" }, Img(), Img() } },
                        }
                    )
                    + J(
                        new
                        {
                            type = "user",
                            timestamp = ts,
                            isMeta = true,
                            message = new { content = "[Image: source: /tmp/one.png]" },
                        }
                    )
                    + "{\"type\":\"api-request-blob\",\"message\":{\"content\":["
                    + JsonSerializer.Serialize(Img())
                    + "]}}\nnot json \"structuredPatch\" at all, longer than twenty\n"
            );
            var sf = new SessionFiles();
            sf.Read(rec);
            T(
                "files: edits add up, also those of shell commands",
                () =>
                    sf.Edits["/w/a.ts"].Add == 3
                    && sf.Edits["/w/a.ts"].Del == 1
                    && sf.Edits["/w/a.ts"].Times == 2
                    && sf.Edits["/w/sh.py"].Add == 2
                    && sf.Edits["/w/sh.py"].New
            );
            T(
                "files: a new file counts its lines",
                () => sf.Edits["/w/new.md"].Add == 2 && sf.Edits["/w/new.md"].Del == 0 && sf.Edits["/w/new.md"].New
            );
            T(
                "files: pictures: opened by Claude, and sent (named by the line after)",
                () =>
                    sf.Pics.Count == 3
                    && sf.Pics[0].Kind == "claude"
                    && sf.Pics[0].Path == "/w/shot.png"
                    && sf.Pics[1].Kind == "sent"
                    && sf.Pics[1].Path == "/tmp/one.png"
                    && sf.Pics[2].Path == null
            );
            T(
                "files: a picture comes back out of the record",
                () => sf.Pics.All(p => SessionFiles.Bytes(p, out string k)?.Length == 3 && k == "png")
            );
            T(
                "files: nothing new = nothing read; a half line waits; then it counts",
                () =>
                {
                    if (sf.Read(rec))
                        return false;
                    string half = edit.Substring(0, 60);
                    File.AppendAllText(rec, half);
                    if (sf.Read(rec))
                        return false;
                    File.AppendAllText(rec, edit.Substring(60));
                    return sf.Read(rec) && sf.Edits["/w/a.ts"].Add == 5;
                }
            );
            T(
                "files: a record that got shorter starts again",
                () =>
                {
                    File.WriteAllText(rec, edit);
                    sf.Read(rec);
                    return sf.Edits.Count == 1 && sf.Edits["/w/a.ts"].Add == 2 && sf.Pics.Count == 0;
                }
            );

            // live output
            string sid = "11111111-2222-4333-8444-555555555555",
                td = Path.Combine(dir, "claude", "proj", sid, "tasks");
            Directory.CreateDirectory(td);
            string o1 = Path.Combine(td, "b1.output"),
                o2 = Path.Combine(td, "b2.output");
            long now0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            File.WriteAllText(o1, "one\n");
            System.Threading.Thread.Sleep(30);
            File.WriteAllText(o2, "h\u00e9llo \u20ac");
            string Live(long start, int nth, params string[] skip)
            {
                return ActivityTail.LiveFile(new[] { dir }, "proj", sid, start, nth, new HashSet<string>(skip));
            }
            T(
                "live: the files in the order the commands started",
                () =>
                    Live(now0, 0) == o1
                    && Live(now0, 1) == o2
                    && Live(now0, 0, o1) == o2
                    && Live(now0, 2) == null
                    && Live(now0 + 60000, 0) == null
            );
            T(
                "live: links and empty files are never followed or opened",
                () =>
                {
                    string sec = Path.Combine(dir, "secret.txt"),
                        ln = Path.Combine(td, "z.output"),
                        e0 = Path.Combine(td, "e.output");
                    File.WriteAllText(sec, "s");
                    File.WriteAllText(e0, "");
                    if (!ActivityTail.IsPlainOutput(o1, dir) || ActivityTail.From(e0, 0, 10, out _, out _, out _) != "")
                        return false;
                    File.Delete(e0);
                    try
                    {
                        File.CreateSymbolicLink(ln, sec);
                    }
                    catch (IOException)
                    {
                        return true;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        return true;
                    }
                    bool r = !ActivityTail.IsPlainOutput(ln, dir);
                    File.Delete(ln);
                    return r;
                }
            );
            T(
                "live: no way out of the session's folder",
                () =>
                    ActivityTail.LiveFile(new[] { dir }, "..", sid, 0, 0, new HashSet<string>()) == null
                    && ActivityTail.LiveFile(new[] { dir }, "proj", "../x", 0, 0, new HashSet<string>()) == null
            );
            T(
                "live: goes on where it stopped, never inside a character",
                () =>
                {
                    string a = ActivityTail.From(o2, 0, 1000, out long at, out long next, out long size);
                    if (a != "h\u00e9llo \u20ac" || at != 0 || next != size)
                        return false;
                    var all = File.ReadAllBytes(o2);
                    File.WriteAllBytes(o1, all.Take(all.Length - 1).ToArray());
                    string b = ActivityTail.From(o1, 0, 1000, out _, out long n1, out _);
                    File.WriteAllBytes(o1, all);
                    return b == "h\u00e9llo " && ActivityTail.From(o1, n1, 1000, out _, out _, out _) == "\u20ac";
                }
            );
            T(
                "live: a long output starts at a whole line near the end",
                () =>
                {
                    File.WriteAllText(o1, string.Concat(Enumerable.Range(0, 1000).Select(i => "line " + i + "\n")));
                    string a = ActivityTail.From(o1, 0, 100, out long at, out _, out _);
                    return at > 0 && a.StartsWith("line ") && a.EndsWith("line 999\n") && a.Length <= 100;
                }
            );
        }
        finally
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch { }
        }
    }
}
