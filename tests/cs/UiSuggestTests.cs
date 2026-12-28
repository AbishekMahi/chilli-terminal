using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

// Suggesting a launcher or a watcher (app\UiSuggestCore.cs) and its chilli-cli commands, with a fake window.
static class UiSuggestTests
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

    public static void Run(Action<string, Func<bool>> T)
    {
        string top = Path.Combine(Path.GetTempPath(), "chilli-suggest-test-" + Environment.ProcessId);
        Directory.CreateDirectory(top);
        string gone = Path.Combine(top, "not-there");
        bool on = true,
            made = false,
            local = false;
        int caller = 3;
        string pageReply = "{\"ok\":true,\"data\":{\"shown\":true}}";
        var calls = new List<(string op, JsonObject a)>();
        var audit = new List<string>();
        var now = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
        WatcherHub hub = null;
        UiAgentServer Server() =>
            new UiAgentServer(
                new UiAgentHost
                {
                    Enabled = () => on,
                    Now = () => now = now.AddMilliseconds(10),
                    CallerSession = pid => caller,
                    IsMade = id => made,
                    IsLocal = id => local,
                    Hub = hub,
                    Audit = s => audit.Add(s),
                    Page = (op, a) =>
                    {
                        calls.Add((op, (JsonObject)a.DeepClone()));
                        return pageReply;
                    },
                }
            );
        string Req(string op, Dictionary<string, object> more)
        {
            var d = new Dictionary<string, object>(more) { ["op"] = op };
            return JsonSerializer.Serialize(d);
        }
        Dictionary<string, object> L(params (string k, object v)[] more)
        {
            var d = new Dictionary<string, object> { ["name"] = "My launcher", ["kind"] = "claude" };
            foreach (var (k, v) in more)
                d[k] = v;
            return d;
        }
        Dictionary<string, object> W(params (string k, object v)[] more)
        {
            var d = new Dictionary<string, object> { ["name"] = "tickets", ["goal"] = "Fix it" };
            foreach (var (k, v) in more)
                d[k] = v;
            return d;
        }
        // a new server each time, so the limit of 3 does not get in the way
        string Launcher(params (string k, object v)[] more) => Server().Handle(Req("suggest-launcher", L(more)), 1);
        string Watch(params (string k, object v)[] more) => Server().Handle(Req("suggest-watcher", W(more)), 1);

        try
        {
            T(
                "suggest: a launcher reaches the window with who asks",
                () =>
                {
                    calls.Clear();
                    string r = Launcher(("cwd", top), ("options", "--model opus"), ("message", "hello\nthere"), ("group", "g"));
                    var a = calls[0].a;
                    return Err(r) == "ok"
                        && calls[0].op == "suggest-launcher"
                        && a["by"].GetValue<int>() == 3
                        && a["cmd"].GetValue<string>() == "--model opus"
                        && a["prompt"].GetValue<string>() == "hello\nthere"
                        && a["folder"].GetValue<string>() == top
                        && !a["folderMissing"].GetValue<bool>()
                        && a["deadline"] != null;
                }
            );
            T(
                "suggest: the log has no text of the message, the command or the name",
                () =>
                {
                    audit.Clear();
                    Launcher(("kind", "command"), ("command", "echo SECRETCOMMAND"), ("name", "SECRETNAME"));
                    Launcher(("message", "SECRETMESSAGE"));
                    Watch(("goal", "SECRETGOAL"));
                    string all = string.Join("\n", audit);
                    return all.Contains("suggest-launcher") && all.Contains("suggest-watcher") && !all.Contains("SECRET");
                }
            );
            T(
                "suggest: missing folders are reported and not made",
                () =>
                {
                    calls.Clear();
                    string r = Launcher(("cwd", gone), ("account", gone));
                    var a = calls[0].a;
                    return Err(r) == "ok"
                        && a["folderMissing"].GetValue<bool>()
                        && a["accountMissing"].GetValue<bool>()
                        && !Directory.Exists(gone);
                }
            );
            T(
                "suggest: an account folder below the home folder is taken as written",
                () =>
                {
                    calls.Clear();
                    Launcher(("kind", "command"), ("command", "codex"), ("account", "~/.codex-chilli-suggest-test"));
                    return calls[0].a["account"].GetValue<string>() == "~/.codex-chilli-suggest-test"
                        && calls[0].a["accountMissing"].GetValue<bool>();
                }
            );
            T(
                "suggest: --add-dir with a folder is allowed, it is shown in full",
                () => Err(Launcher(("options", "--add-dir \"" + top + "\" --model opus"))) == "ok"
            );
            var refused = new (string name, (string, object)[] more)[]
            {
                ("skip permissions", new (string, object)[] { ("options", "--dangerously-skip-permissions") }),
                ("skip permissions after others", new (string, object)[] { ("options", "--model opus --dangerously-skip-permissions") }),
                (
                    "skip permissions in a command",
                    new (string, object)[] { ("kind", "command"), ("command", "claude --Dangerously-skip-permissions") }
                ),
                ("an option outside the list", new (string, object)[] { ("options", "--settings x.json") }),
                ("a quoted first message in the options", new (string, object)[] { ("options", "--model opus 'do it'") }),
                ("a shell sign in the options", new (string, object)[] { ("options", "--model opus; calc") }),
                ("bypassing permissions by mode", new (string, object)[] { ("options", "--permission-mode bypassPermissions") }),
                ("a network folder to add", new (string, object)[] { ("options", "--add-dir \\\\server\\x") }),
                ("a seal", new (string, object)[] { ("ackSkipPermissionsSeal", "x") }),
                ("a command for a shell", new (string, object)[] { ("kind", "shell"), ("command", "dir") }),
                ("a command launcher without one", new (string, object)[] { ("kind", "command") }),
                ("a message for a shell", new (string, object)[] { ("kind", "shell"), ("message", "hi") }),
                ("a line break in a command", new (string, object)[] { ("kind", "command"), ("command", "a\nb") }),
                ("a control character", new (string, object)[] { ("name", "a\u001bb") }),
                ("a direction character", new (string, object)[] { ("message", "a\u202eb") }),
                ("hidden tag characters", new (string, object)[] { ("message", "hi\U000E0041") }),
                ("a blank letter", new (string, object)[] { ("name", "a\u3164") }),
                (
                    "bypassPermissions in a command",
                    new (string, object)[] { ("kind", "command"), ("command", "claude --permission-mode bypassPermissions") }
                ),
                ("yolo in a command", new (string, object)[] { ("kind", "command"), ("command", "codex --yolo") }),
                ("a long name", new (string, object)[] { ("name", new string('a', UiSuggest.MaxName + 1)) }),
                ("a long message", new (string, object)[] { ("message", new string('a', UiSuggest.MaxMessage + 1)) }),
                ("an unknown kind", new (string, object)[] { ("kind", "ssh") }),
                ("a relative folder", new (string, object)[] { ("cwd", "work") }),
                ("a network folder", new (string, object)[] { ("cwd", "\\\\server\\share") }),
                ("a relative account", new (string, object)[] { ("account", ".claude-work") }),
                ("an account that leaves the home folder", new (string, object)[] { ("account", "~/../x") }),
                ("an account for a shell", new (string, object)[] { ("kind", "shell"), ("account", top) }),
                (
                    "an account for another program",
                    new (string, object)[] { ("kind", "command"), ("command", "npm run dev"), ("account", top) }
                ),
                ("a number as text", new (string, object)[] { ("group", 5) }),
            };
            foreach (var (name, more) in refused)
                T(
                    "suggest refuses " + name + " and shows nothing",
                    () =>
                    {
                        calls.Clear();
                        return Err(Launcher(more)) == "bad_request" && calls.Count == 0;
                    }
                );

            T(
                "suggest: a watcher gets texts, folders and a template only",
                () =>
                {
                    calls.Clear();
                    string r = Watch(("done", "tests pass"), ("tasks", "a | b\nc"), ("folders", new[] { top }), ("template", 2));
                    var a = calls[0].a;
                    return Err(r) == "ok"
                        && a["texts"]["goal"].GetValue<string>() == "Fix it"
                        && a["texts"]["done"].GetValue<string>() == "tests pass"
                        && a["folders"].AsArray().Count == 1
                        && a["template"].GetValue<int>() == 2
                        && a["autonomy"] == null;
                }
            );
            foreach (string key in new[] { "autonomy", "scope", "unticked", "hours", "ack", "maxOps", "quiet", "dry", "workers", "share" })
                T(
                    "suggest-watcher refuses " + key + ": only the user sets it",
                    () =>
                    {
                        calls.Clear();
                        string r = Watch((key, "trusted"));
                        return Err(r) == "bad_request" && r.Contains("only the user") && calls.Count == 0;
                    }
                );
            var badWatch = new (string name, (string, object)[] more)[]
            {
                ("an empty goal", new (string, object)[] { ("goal", "  ") }),
                ("a long field", new (string, object)[] { ("rules", new string('a', UiSuggest.MaxField + 1)) }),
                (
                    "too much text in all",
                    new (string, object)[]
                    {
                        ("done", new string('a', 2000)),
                        ("dont", new string('a', 2000)),
                        ("rules", new string('a', 2000)),
                        ("escalate", new string('a', 2000)),
                        ("report", "a"),
                    }
                ),
                ("a task without a title", new (string, object)[] { ("tasks", "| check") }),
                ("a folder that is not there", new (string, object)[] { ("folders", new[] { gone }) }),
                ("a relative folder", new (string, object)[] { ("folders", new[] { "work" }) }),
                ("too many folders", new (string, object)[] { ("folders", new[] { top, top, top, top, top, top, top, top, top }) }),
                ("a template that does not exist", new (string, object)[] { ("template", 4) }),
                ("hidden tag characters", new (string, object)[] { ("rules", "ok\U000E0041") }),
                ("a control character in the name", new (string, object)[] { ("name", "a\nb") }),
            };
            foreach (var (name, more) in badWatch)
                T(
                    "suggest-watcher refuses " + name,
                    () =>
                    {
                        calls.Clear();
                        return Err(Watch(more)) == "bad_request" && calls.Count == 0;
                    }
                );

            T(
                "suggest-watcher: a link is never shown as the folder",
                () =>
                {
                    string target = Path.Combine(top, "real"),
                        link = Path.Combine(top, "docs-link");
                    Directory.CreateDirectory(target);
                    try
                    {
                        Directory.CreateSymbolicLink(link, target);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        return true; // Windows without the right to make links
                    }
                    calls.Clear();
                    string r = Watch(("folders", new[] { link }));
                    return Err(r) == "bad_request" || !calls[0].a["folders"][0].GetValue<string>().Contains("docs-link");
                }
            );
            T(
                "suggest: at most 3 shown in 10 minutes; refused ones do not count",
                () =>
                {
                    var s = Server();
                    string ask = Req("suggest-launcher", L());
                    pageReply = "{\"ok\":false,\"error\":\"window_busy\",\"message\":\"Settings is open\"}";
                    bool busy = true;
                    for (int i = 0; i < 5; i++)
                        busy &= Err(s.Handle(ask, 1)) == "window_busy";
                    pageReply = "{\"ok\":true,\"data\":{}}";
                    bool three = Err(s.Handle(ask, 1)) == "ok" && Err(s.Handle(ask, 1)) == "ok";
                    three &= Err(s.Handle(Req("suggest-watcher", W()), 1)) == "ok";
                    bool fourth = Err(s.Handle(ask, 1)) == "rate_limited";
                    now = now.AddMinutes(10);
                    return busy && three && fourth && Err(s.Handle(ask, 1)) == "ok";
                }
            );
            T(
                "suggest: a window that does not answer is busy",
                () =>
                {
                    pageReply = null;
                    bool r = Err(Launcher()) == "window_busy";
                    pageReply = "{\"ok\":true,\"data\":{}}";
                    return r;
                }
            );
            T(
                "suggest: refused while the control switch is off",
                () =>
                {
                    on = false;
                    calls.Clear();
                    bool r = Err(Launcher()) == "disabled" && Err(Watch()) == "disabled" && calls.Count == 0;
                    on = true;
                    return r;
                }
            );
            T(
                "suggest: refused from outside a session, from an untouched agent session and with a local model",
                () =>
                {
                    calls.Clear();
                    caller = 0;
                    bool r = Err(Launcher()) == "refused" && Err(Watch()) == "refused";
                    caller = 3;
                    made = true;
                    r &= Err(Launcher()) == "refused" && Err(Watch()) == "refused";
                    made = false;
                    local = true;
                    r &= Err(Launcher()) == "refused" && Err(Watch()) == "refused";
                    local = false;
                    return r && calls.Count == 0;
                }
            );
            T(
                "suggest: a watcher, its workers and a former watcher cannot use either",
                () =>
                {
                    hub = new WatcherHub { Now = () => now };
                    var w = hub.Create("w", 7, "trusted", false, "chosen", new[] { 8 }, new[] { top }, null, 8, 100, -1, -1, "b");
                    calls.Clear();
                    caller = 7;
                    bool r = Err(Launcher()) == "policy" || Err(Launcher()) == "refused";
                    r &= Err(Watch()) != "ok";
                    caller = 8; // in its scope
                    r &= Err(Launcher()) == "refused" && Err(Watch()) == "refused";
                    caller = 7;
                    w.State = "done";
                    r &= Err(Launcher()) == "refused" && Err(Watch()) == "refused" && calls.Count == 0;
                    caller = 9; // an ordinary session still may
                    r &= Err(Launcher()) == "ok";
                    caller = 3;
                    hub = null;
                    return r;
                }
            );

            Cli(T, top);
        }
        finally
        {
            try
            {
                Directory.Delete(top, true);
            }
            catch { }
        }
    }

    static Dictionary<string, object> P(params string[] a)
    {
        return UiCli.Parse(new List<string>(a), out _);
    }

    static bool Bad(string says, params string[] a)
    {
        try
        {
            P(a);
            return false;
        }
        catch (ArgumentException e)
        {
            return e.Message.Contains(says);
        }
    }

    static void Cli(Action<string, Func<bool>> T, string top)
    {
        T(
            "cli: suggest-launcher sends every field",
            () =>
            {
                var r = P(
                    "suggest-launcher",
                    "--name",
                    "N",
                    "--kind",
                    "claude",
                    "--cwd",
                    top,
                    "--account",
                    "~/.claude-work",
                    "--group",
                    "G",
                    "--message",
                    "--done",
                    "--options",
                    "--model opus"
                );
                return (string)r["op"] == "suggest-launcher"
                    && (string)r["cwd"] == Path.GetFullPath(top)
                    && (string)r["account"] == "~/.claude-work"
                    && (string)r["message"] == "--done"
                    && (string)r["options"] == "--model opus"
                    && UiCli.IsDrive("suggest-launcher")
                    && UiCli.IsDrive("suggest-watcher");
            }
        );
        T(
            "cli: suggest-watcher sends the brief's fields and folders",
            () =>
            {
                var r = P(
                    "suggest-watcher",
                    "--name",
                    "n",
                    "--goal",
                    "g",
                    "--rules",
                    "r",
                    "--folder",
                    top,
                    "--folder",
                    top,
                    "--template",
                    "1"
                );
                return (string)r["rules"] == "r" && ((List<string>)r["folders"]).Count == 2 && (int)r["template"] == 1;
            }
        );
        T(
            "cli: every field of the brief can be suggested",
            () =>
            {
                foreach (string key in UiSuggest.BriefKeys)
                    if (key != "goal" && !P("suggest-watcher", "--name", "n", "--goal", "g", "--" + key, "x").ContainsKey(key))
                        return false;
                return true;
            }
        );
        T(
            "cli: what only the user sets is refused by name",
            () =>
            {
                foreach (string flag in new[] { "--autonomy", "--scope", "--hours", "--ack", "--untick", "--max-ops", "--quiet" })
                    if (!Bad("only the user", "suggest-watcher", "--name", "n", "--goal", "g", flag, "x"))
                        return false;
                return Bad("skip permission", "suggest-launcher", "--name", "n", "--kind", "claude", "--dangerously-skip-permissions")
                    && Bad("needs --name", "suggest-launcher", "--name", "n")
                    && Bad("needs --name", "suggest-watcher", "--goal", "g")
                    && Bad("unexpected argument", "suggest-launcher", "--name", "n", "--kind", "shell", "--start");
            }
        );
        T(
            "cli: the answer says the user decides",
            () => UiCli.Human("suggest-launcher", J("{}")).StartsWith("Shown to the user, waiting for their decision")
        );
    }
}
