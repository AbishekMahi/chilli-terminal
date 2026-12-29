using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;

// chilli-cli ui argument parsing and output (tools\chilli-cli\UiCli.cs) and the fence
// (app\UiFence.cs, used by chilli-cli and enforced by the session host before every CLI write).
static class UiCliTests
{
    static Dictionary<string, object> P(params string[] a)
    {
        return UiCli.Parse(new List<string>(a), out _);
    }

    static bool Bad(params string[] a)
    {
        try
        {
            P(a);
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    static string J(Dictionary<string, object> r)
    {
        return JsonSerializer.Serialize(r);
    }

    public static void Run(string dir, Action<string, Func<bool>> T)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "uicli-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(tmp);
        string file = Path.Combine(tmp, "a.md");
        File.WriteAllText(file, "# a");
        // the page's script with the rules for questions on the screen; the same rules exist in UiFence
        string page = Directory
            .GetFiles(Path.Combine(dir, "..", "web"), "*.js")
            .Select(File.ReadAllText)
            .Single(text => text.Contains("const FENCE_RE"));
        bool PageHas(string name, string value) =>
            System.Text.RegularExpressions.Regex.IsMatch(
                page,
                @"\b" + name + @"\s*=\s*" + System.Text.RegularExpressions.Regex.Escape(value)
            );
        try
        {
            // parsing
            T("ui: no subcommand / help -> null (usage)", () => P() == null && P("help") == null);
            T(
                "an error names its code once",
                () =>
                    UiCli.Problem("refused", "refused: not here") == "chilli-cli: refused: not here"
                    && UiCli.Problem("refused", "not here") == "chilli-cli: refused: not here"
                    && UiCli.Problem("busy", null) == "chilli-cli: busy: "
            );
            T("ui enabled -> op hello", () => J(P("enabled")) == "{\"op\":\"hello\"}");
            T("ui state -> op state", () => J(P("state")) == "{\"op\":\"state\"}");
            T(
                "ui split --below -> side down, kind shell",
                () => J(P("split", "3", "--below")) == "{\"op\":\"split\",\"session\":3,\"side\":\"down\",\"kind\":\"shell\"}"
            );
            T(
                "ui split --right --kind claude --cwd -> full path",
                () =>
                {
                    var r = P("split", "3", "--kind", "claude", "--right", "--cwd", tmp);
                    return (string)r["side"] == "right" && (string)r["kind"] == "claude" && (string)r["cwd"] == Path.GetFullPath(tmp);
                }
            );
            T(
                "ui split: no side / both sides / --down / bad kind refused",
                () =>
                    Bad("split", "3")
                    && Bad("split", "3", "--right", "--below")
                    && Bad("split", "3", "--down")
                    && Bad("split", "3", "--right", "--kind", "cmd /c calc")
            );
            T(
                "ui split: UNC / device / missing cwd refused",
                () =>
                    Bad("split", "3", "--right", "--cwd", @"\\srv\share")
                    && Bad("split", "3", "--right", "--cwd", @"\\?\C:\Windows")
                    && Bad("split", "3", "--right", "--cwd", Path.Combine(tmp, "nope"))
            );
            T(
                "ui split: ID missing / not a number / negative refused",
                () => Bad("split", "--right") && Bad("split", "x", "--right") && Bad("split", "-1", "--right")
            );
            T(
                "ui focus / close-pane",
                () =>
                    J(P("focus", "7")) == "{\"op\":\"focus\",\"session\":7}"
                    && J(P("close-pane", "7")) == "{\"op\":\"close-pane\",\"session\":7}"
            );
            T(
                "ui move --target --edge",
                () => J(P("move", "5", "--target", "3", "--edge", "top")) == "{\"op\":\"move\",\"session\":5,\"target\":3,\"edge\":\"top\"}"
            );
            T("ui move --index", () => J(P("move", "5", "--index", "0")) == "{\"op\":\"move\",\"session\":5,\"index\":0}");
            T(
                "ui move --group / --none (group null)",
                () =>
                    J(P("move", "5", "--group", "G")) == "{\"op\":\"move\",\"session\":5,\"group\":\"G\"}"
                    && J(P("move", "5", "--none")) == "{\"op\":\"move\",\"session\":5,\"group\":null}"
            );
            T(
                "ui move: none / two forms / half a form / bad edge / negative index refused",
                () =>
                    Bad("move", "5")
                    && Bad("move", "5", "--index", "1", "--none")
                    && Bad("move", "5", "--target", "3")
                    && Bad("move", "5", "--edge", "top")
                    && Bad("move", "5", "--target", "3", "--edge", "middle")
                    && Bad("move", "5", "--index", "-2")
            );
            T(
                "ui rename / rename-group",
                () =>
                    J(P("rename", "5", "build and test")) == "{\"op\":\"rename\",\"session\":5,\"name\":\"build and test\"}"
                    && J(P("rename-group", "A", "B")) == "{\"op\":\"rename-group\",\"group\":\"A\",\"name\":\"B\"}"
            );
            T(
                "ui rename: missing / control chars / too long / empty refused",
                () =>
                    Bad("rename", "5")
                    && Bad("rename", "5", "a\u001b[2Jb")
                    && Bad("rename", "5", new string('x', 201))
                    && Bad("rename", "5", "  ")
                    && Bad("rename", "5", "a", "b")
                    && Bad("rename-group", "A")
            );
            T(
                "ui group NAME / --none",
                () =>
                    J(P("group", "5", "G")) == "{\"op\":\"group\",\"session\":5,\"group\":\"G\"}"
                    && J(P("group", "5", "--none")) == "{\"op\":\"group\",\"session\":5,\"group\":null}"
            );
            T("ui group: nothing / both refused", () => Bad("group", "5") && Bad("group", "5", "G", "--none"));
            T(
                "ui open-file: full path, viewer default, --line, --editor",
                () =>
                {
                    var r = P("open-file", file, "--line", "3", "--editor");
                    return (string)r["path"] == file
                        && (string)r["mode"] == "editor"
                        && (int)r["line"] == 3
                        && (string)P("open-file", tmp)["mode"] == "viewer";
                }
            );
            T(
                "ui open-file: UNC / missing / line 0 refused",
                () =>
                    Bad("open-file", @"\\srv\s\a.md")
                    && Bad("open-file", Path.Combine(tmp, "none.md"))
                    && Bad("open-file", file, "--line", "0")
                    && Bad("open-file")
            );
            T(
                "ui panel NAME on|off",
                () =>
                    J(P("panel", "viewer", "on")) == "{\"op\":\"panel\",\"name\":\"viewer\",\"open\":true}"
                    && J(P("panel", "help", "off")) == "{\"op\":\"panel\",\"name\":\"help\",\"open\":false}"
            );
            T(
                "ui panel: unknown panel / bad state refused",
                () => Bad("panel", "preview", "on") && Bad("panel", "explorer", "yes") && Bad("panel", "explorer")
            );
            T(
                "ui processes [ID] / screenshot [--full-page]",
                () =>
                    J(P("processes")) == "{\"op\":\"processes\"}"
                    && J(P("processes", "3")) == "{\"op\":\"processes\",\"session\":3}"
                    && J(P("screenshot", "--full-page")) == "{\"op\":\"screenshot\",\"fullPage\":true}"
            );
            T(
                "ui: unknown command and extra arguments refused",
                () => Bad("type", "3", "x") && Bad("send", "3", "x") && Bad("state", "x") && Bad("enabled", "--force")
            );
            T(
                "no ui command types into a session (no op send/keys/text exists)",
                () =>
                {
                    foreach (var s in new[] { "enabled", "state", "processes", "screenshot" })
                    {
                        string j = J(P(s));
                        if (j.Contains("text") || j.Contains("keys"))
                            return false;
                    }
                    return true;
                }
            );

            // Exit codes
            T(
                "exit codes: 0 ok, 2 timeout, 3 refusals, 1 others",
                () =>
                    UiCli.ExitFor(null) == 0
                    && UiCli.ExitFor("timeout") == 2
                    && UiCli.ExitFor("session_asking") == 3
                    && UiCli.ExitFor("fence_unavailable") == 3
                    && UiCli.ExitFor("disabled") == 3
                    && UiCli.ExitFor("refused") == 3
                    && UiCli.ExitFor("rate_limited") == 3
                    && UiCli.ExitFor("window_busy") == 3
                    && UiCli.ExitFor("no_such_session") == 1
                    && UiCli.ExitFor("untrusted_window") == 1
                    && UiCli.ExitFor("bad_response") == 1
                    && UiCli.ExitFor("internal") == 1
            );
            T("pipe name follows the profile", () => UiCli.PipeName("") == "Chilli.ui" && UiCli.PipeName("uicli") == "Chilli.ui.uicli");

            // replies
            T(
                "normalize ok reply -> CLI shape",
                () =>
                {
                    var r = UiCli.Normalize("{\"ok\":true,\"data\":{\"newSession\":9}}");
                    return r.Ok && r.Line == "{\"ok\":true,\"error\":null,\"data\":{\"newSession\":9}}";
                }
            );
            T(
                "normalize error: top-level message",
                () =>
                {
                    var r = UiCli.Normalize("{\"ok\":false,\"error\":\"refused\",\"message\":\"unsaved edits\"}");
                    return !r.Ok && r.Code == "refused" && r.Message == "unsaved edits";
                }
            );
            T(
                "normalize disabled: friendly Settings message",
                () =>
                    UiCli
                        .Normalize("{\"ok\":false,\"error\":\"disabled\",\"message\":\"x\"}")
                        .Message.StartsWith("switch on 'Let an agent control the window' in Settings")
            );
            T(
                "normalize garbage / not an object / no ok -> bad_response, no throw",
                () =>
                    UiCli.Normalize("not json").Code == "bad_response"
                    && UiCli.Normalize("[1]").Code == "bad_response"
                    && UiCli.Normalize("{\"data\":1}").Code == "bad_response"
                    && UiCli.Normalize("{\"ok\":\"yes\"}").Code == "bad_response"
            );
            T(
                "normalize error code with escapes is cleaned",
                () =>
                    !UiCli
                        .Normalize("{\"ok\":false,\"error\":\"x\\u001b[2J\",\"message\":\"m\\u001b]0;t\\u0007\"}")
                        .Line.Contains("\\u001B")
            );
            T(
                "Clean: control chars -> ?, capped",
                () => UiCli.Clean("a\u001b[31mb\u0007") == "a?[31mb?" && UiCli.Clean(new string('x', 500), 10).Length == 11
            );
            T(
                "host list: has / not / unusable",
                () =>
                    UiCli.HostHas("{\"ok\":true,\"data\":[{\"id\":3,\"kind\":\"claude\"}]}", 3) == true
                    && UiCli.HostHas("{\"ok\":true,\"data\":[]}", 3) == false
                    && UiCli.HostHas("junk", 3) == null
                    && UiCli.HostHas("{\"ok\":false,\"data\":{}}", 3) == null
            );

            // Human state tree
            string state =
                "{\"version\":1,\"window\":{\"width\":1400,\"height\":900,\"maximized\":true,\"theme\":\"chilli\",\"renderer\":\"webgl\",\"tabStripPosition\":\"top\"},\"activeTab\":3,"
                + "\"tabs\":[{\"id\":3,\"name\":\"agent\",\"kind\":\"claude\",\"cwd\":\"C:\\\\w\",\"alive\":true,\"busy\":true,\"asking\":true,\"group\":\"G\",\"pinned\":false,\"inSplit\":true,\"viewId\":1},{\"id\":5,\"name\":\"x\\u001b[2Jy\",\"kind\":\"shell\",\"cwd\":\"C:\\\\w\",\"alive\":false,\"group\":null,\"inSplit\":true,\"viewId\":1}],"
                + "\"groups\":[{\"name\":\"G\",\"collapsed\":true,\"tabIds\":[3]}],\"views\":[{\"id\":1,\"focusedSession\":3,\"zoomed\":null,\"tree\":{\"type\":\"split\",\"dir\":\"down\",\"share\":0.25,\"a\":{\"type\":\"pane\",\"session\":3},\"b\":{\"type\":\"pane\",\"session\":5}}}],"
                + "\"panels\":{\"explorer\":{\"open\":false},\"viewer\":{\"open\":true,\"active\":0,\"tabs\":[{\"kind\":\"md\",\"name\":\"a.md\",\"path\":\"C:\\\\w\\\\a.md\"}]}}}";
            string h = UiCli.Human("state", UiCli.Normalize("{\"ok\":true,\"data\":" + state + "}").Data).Replace("\r", "");
            T("state tree: window line", () => h.StartsWith("Window 1400x900 maximized, theme chilli, renderer webgl, tabs top\n"));
            T(
                "state tree: active tab marked, ASKING and group shown",
                () => h.Contains("\n  * [3] agent  (claude, busy, ASKING, view 1, group: G)  C:\\w\n")
            );
            T(
                "state tree: ended tab, escape neutralised",
                () => h.Contains("[5] x?[2Jy  (shell, ended, view 1)") && h.IndexOf('\u001b') < 0
            );
            T(
                "state tree: groups, split 25% with panes indented",
                () => h.Contains("\n  G (collapsed): 3\n") && h.Contains("\n    split down 25%\n      pane 3\n      pane 5\n")
            );
            T(
                "state tree: panels and viewer tabs",
                () => h.Contains("\n  explorer: closed\n") && h.Contains("\n  viewer: open\n    * md  a.md  C:\\w\\a.md")
            );
            T(
                "state tree: hostile shapes do not throw",
                () =>
                {
                    foreach (
                        var s in new[]
                        {
                            "{}",
                            "[]",
                            "1",
                            "{\"tabs\":5,\"views\":[{\"tree\":7}],\"panels\":[]}",
                            "{\"tabs\":[{\"id\":\"x\",\"name\":5}],\"window\":3}",
                        }
                    )
                        UiCli.Human("state", UiCli.Normalize("{\"ok\":true,\"data\":" + s + "}").Data);
                    return true;
                }
            );
            T(
                "state tree: very deep split tree is cut, no stack overflow",
                () =>
                {
                    var sb = new StringBuilder();
                    for (int i = 0; i < 60; i++)
                        sb.Append("{\"type\":\"split\",\"a\":");
                    sb.Append("{\"type\":\"pane\",\"session\":1}");
                    sb.Append('}', 60);
                    using (
                        var d = JsonDocument.Parse(
                            "{\"views\":[{\"id\":1,\"tree\":" + sb + "}]}",
                            new JsonDocumentOptions { MaxDepth = 200 }
                        )
                    )
                        return UiCli.Human("state", d.RootElement).Contains("...");
                }
            );
            T(
                "processes / split / screenshot / enabled human lines",
                () =>
                    UiCli.Human("split", JsonDocument.Parse("{\"newSession\":12}").RootElement) == "12"
                    && UiCli
                        .Human(
                            "processes",
                            JsonDocument
                                .Parse(
                                    "{\"sessions\":[{\"session\":3,\"running\":true,\"process\":{\"pid\":10,\"name\":\"pwsh.exe\",\"children\":[{\"pid\":11,\"name\":\"node.exe\",\"parentPid\":10}]}},{\"session\":4,\"running\":false,\"process\":null}]}"
                                )
                                .RootElement
                        )
                        .Replace("\r", "") == "session 3  pwsh.exe  pid 10\n  node.exe  pid 11  parent 10\nsession 4  not running"
                    && UiCli.Human(
                        "enabled",
                        JsonDocument.Parse("{\"version\":1,\"enabled\":false,\"app\":\"Chilli\",\"appVersion\":\"1.4.0\"}").RootElement
                    ) == "Let an agent control the window: off  (Chilli 1.4.0, protocol 1)"
            );

            // THE FENCE: decision matrix (no kind exception, no override)
            Func<string, string> F = reply =>
                UiFence.Check(3, req => (reply, reply == null ? "the Chilli window is not running" : null), out _);
            string S(string entry)
            {
                return "{\"ok\":true,\"data\":{\"sessions\":[" + entry + "]}}";
            }
            T(
                "fence: known + asking=false -> allowed",
                () => F(S("{\"id\":3,\"kind\":\"claude\",\"known\":true,\"asking\":false}")) == null
            );
            T(
                "fence: shell known + not asking -> allowed",
                () => F(S("{\"id\":3,\"kind\":\"shell\",\"known\":true,\"asking\":false}")) == null
            );
            T(
                "fence: asking=true -> session_asking",
                () => F(S("{\"id\":3,\"kind\":\"claude\",\"known\":true,\"asking\":true}")) == "session_asking"
            );
            T(
                "fence: asking=true on a shell -> session_asking",
                () => F(S("{\"id\":3,\"kind\":\"shell\",\"known\":true,\"asking\":true}")) == "session_asking"
            );
            T(
                "fence: asking=true is checked before known (known=false) -> session_asking",
                () => F(S("{\"id\":3,\"known\":false,\"asking\":true}")) == "session_asking"
            );
            T(
                "fence: known=false claude -> fence_unavailable",
                () => F(S("{\"id\":3,\"kind\":\"claude\",\"known\":false}")) == "fence_unavailable"
            );
            T(
                "fence: known=false SHELL -> fence_unavailable (a shell tab can run claude)",
                () => F(S("{\"id\":3,\"kind\":\"shell\",\"known\":false,\"asking\":false}")) == "fence_unavailable"
            );
            T(
                "fence: session missing from the reply -> fence_unavailable",
                () => F(S("{\"id\":4,\"known\":true,\"asking\":false}")) == "fence_unavailable" && F(S("")) == "fence_unavailable"
            );
            T(
                "fence: asking not a boolean ('no', 0, null, missing) -> fence_unavailable",
                () =>
                    F(S("{\"id\":3,\"known\":true,\"asking\":\"no\"}")) == "fence_unavailable"
                    && F(S("{\"id\":3,\"known\":true,\"asking\":0}")) == "fence_unavailable"
                    && F(S("{\"id\":3,\"known\":true,\"asking\":null}")) == "fence_unavailable"
                    && F(S("{\"id\":3,\"known\":true}")) == "fence_unavailable"
            );
            T(
                "fence: known not a real true ('true', 1) -> fence_unavailable",
                () =>
                    F(S("{\"id\":3,\"known\":\"true\",\"asking\":false}")) == "fence_unavailable"
                    && F(S("{\"id\":3,\"known\":1,\"asking\":false}")) == "fence_unavailable"
            );
            T("fence: window unreachable -> fence_unavailable", () => F(null) == "fence_unavailable");
            T(
                "fence: garbage / not ok / disabled / wrong shape -> fence_unavailable",
                () =>
                    F("not json") == "fence_unavailable"
                    && F("{\"ok\":false,\"error\":\"disabled\"}") == "fence_unavailable"
                    && F("{\"ok\":true,\"data\":{\"sessions\":{}}}") == "fence_unavailable"
                    && F("{\"ok\":true}") == "fence_unavailable"
                    && F("") == "fence_unavailable"
            );
            T(
                "fence: id as string or float does not match -> fence_unavailable",
                () =>
                    F(S("{\"id\":\"3\",\"known\":true,\"asking\":false}")) == "fence_unavailable"
                    && F(S("{\"id\":3.5,\"known\":true,\"asking\":false}")) == "fence_unavailable"
            );
            T(
                "fence: a throwing call -> fence_unavailable",
                () => UiFence.Check(3, req => throw new IOException("broken pipe"), out _) == "fence_unavailable"
            );
            T(
                "fence: window over its 30/s fence limit (rate_limited) or window_busy -> fence_unavailable",
                () =>
                    F("{\"ok\":false,\"error\":\"rate_limited\",\"message\":\"x\"}") == "fence_unavailable"
                    && F("{\"ok\":false,\"error\":\"window_busy\",\"message\":\"x\"}") == "fence_unavailable"
            );
            T(
                "fence: window answer with reason and kind null (window shape) is read",
                () =>
                    F(
                        "{\"ok\":true,\"data\":{\"sessions\":[{\"id\":3,\"kind\":null,\"known\":true,\"asking\":true,\"reason\":\"not yet seen\"}]}}"
                    ) == "session_asking"
                    && F("{\"ok\":true,\"data\":{\"sessions\":[{\"id\":3,\"kind\":null,\"known\":true,\"asking\":false,\"reason\":null}]}}")
                        == null
            );
            T(
                "fence: the request asks for exactly this session",
                () =>
                {
                    string seen = null;
                    UiFence.Check(
                        42,
                        req =>
                        {
                            seen = req;
                            return (null, "x");
                        },
                        out _
                    );
                    return seen == "{\"op\":\"fence\",\"sessions\":[42]}";
                }
            );
            T(
                "fence: messages say what to do",
                () =>
                {
                    UiFence.Check(3, r => (S("{\"id\":3,\"known\":true,\"asking\":true}"), null), out string m1);
                    UiFence.Check(3, r => (null, "the Chilli window is not running"), out string m2);
                    return m1.Contains("answer it yourself in the window")
                        && m2.StartsWith("the Chilli window is not running")
                        && m2.Contains("input is refused");
                }
            );

            // host-side gate against a stale window answer
            var t0 = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
            var calm = new List<string> { "PS C:\\work> ", "" };
            string G(
                DateTime last,
                long total,
                Func<long> totalAfter,
                IList<string> screen,
                string windowCode,
                out bool asked,
                bool busy0 = false,
                bool busy1 = false
            )
            {
                bool a = false;
                long cur = total;
                bool busy = busy0;
                string c = UiFence.HostGate(
                    () => (cur, last, busy),
                    () => screen,
                    () =>
                    {
                        a = true;
                        cur = totalAfter();
                        busy = busy1;
                        return (windowCode, windowCode == null ? null : "window says " + windowCode);
                    },
                    () => t0,
                    out string m
                );
                asked = a;
                return c;
            }
            T(
                "host gate: back-pressure (output read but not processed / not acked) -> still changing",
                () => G(t0.AddSeconds(-2), 1, () => 1, calm, null, out bool asked, busy0: true) == "fence_unavailable" && !asked
            );
            T(
                "host gate: back-pressure appears while asking the window -> still changing",
                () => G(t0.AddSeconds(-2), 1, () => 1, calm, null, out _, busy1: true) == "fence_unavailable"
            );
            T("host gate: stable screen + window allows -> allowed", () => G(t0.AddSeconds(-2), 100, () => 100, calm, null, out _) == null);
            T(
                "host gate: output 100 ms ago (window says not asking) -> fence_unavailable, window not even asked",
                () =>
                {
                    string c = G(t0.AddMilliseconds(-100), 100, () => 100, calm, null, out bool asked);
                    return c == "fence_unavailable" && !asked;
                }
            );
            T(
                "host gate: output 599 ms ago refused, 600 ms ago allowed",
                () =>
                    G(t0.AddMilliseconds(-599), 1, () => 1, calm, null, out _) == "fence_unavailable"
                    && G(t0.AddMilliseconds(-600), 1, () => 1, calm, null, out _) == null
            );
            T(
                "host gate: output arrives between the window's answer and the write -> fence_unavailable",
                () => G(t0.AddSeconds(-2), 100, () => 101, calm, null, out _) == "fence_unavailable"
            );
            T(
                "host gate: 'still changing' message tells the agent to retry",
                () =>
                {
                    UiFence.HostGate(() => (1, t0, false), () => calm, () => (null, null), () => t0, out string m);
                    return m == UiFence.Changing && m.Contains("wait a second and try again");
                }
            );
            T(
                "host gate: own screen shows a prompt, window says not asking -> session_asking, window not asked",
                () =>
                {
                    string c = G(
                        t0.AddSeconds(-2),
                        5,
                        () => 5,
                        new List<string> { "Bash command", " Do you want to proceed?", " 1. Yes", " 2. No" },
                        null,
                        out bool asked
                    );
                    return c == "session_asking" && !asked;
                }
            );
            T(
                "host gate: prompt patterns (y/n), Allow this, waiting for your approval, plan prompt",
                () =>
                    UiFence.ScreenAsks(new[] { "Continue? (y/n)" })
                    && UiFence.ScreenAsks(new[] { "Allow this edit?" })
                    && UiFence.ScreenAsks(new[] { "waiting for your approval" })
                    && UiFence.ScreenAsks(new[] { "Would you like to proceed?" })
                    && !UiFence.ScreenAsks(new[] { "PS C:\\> npm test", "Tests: 4 passed" })
            );
            T(
                "host gate: prompt followed by 24 blank rows -> session_asking (whole screen scanned)",
                () =>
                {
                    var l = new List<string> { "Do you want to continue" };
                    for (int i = 0; i < 24; i++)
                        l.Add("");
                    return G(t0.AddSeconds(-2), 1, () => 1, l, null, out _) == "session_asking";
                }
            );
            T(
                "host gate: tall screen, prompt at row 1 of 80 -> session_asking",
                () =>
                {
                    var l = new List<string> { " Do you want to proceed?" };
                    for (int i = 1; i < 80; i++)
                        l.Add(i == 40 ? "PS C:\\work> " : "");
                    return G(t0.AddSeconds(-2), 1, () => 1, l, null, out _) == "session_asking";
                }
            );
            T(
                "host gate: prompt followed by 60 blank rows -> session_asking",
                () =>
                {
                    var l = new List<string> { "output", "Allow this edit?" };
                    for (int i = 0; i < 60; i++)
                        l.Add("");
                    return G(t0.AddSeconds(-2), 1, () => 1, l, null, out _) == "session_asking";
                }
            );
            T(
                "host gate: prompt wrapped across two rows (inside a word or at a space) -> session_asking",
                () =>
                    UiFence.ScreenAsks(new[] { "xxxxxxxx Do you wa", "nt to proceed?" })
                    && UiFence.ScreenAsks(new[] { "Would you like to", "proceed?" })
                    && UiFence.ScreenAsks(new[] { "Continue? (y/", "n)" })
                    && G(t0.AddSeconds(-2), 1, () => 1, new List<string> { "waiting for your appr", "oval" }, null, out _)
                        == "session_asking"
            );
            T(
                "host gate: a calm tall screen is not refused",
                () =>
                {
                    var l = new List<string>();
                    for (int i = 0; i < 80; i++)
                        l.Add(i % 2 == 0 ? "PS C:\\work> npm test" : "Tests: 4 passed");
                    return !UiFence.ScreenAsks(l);
                }
            );
            T(
                "host gate: window refusal passes through",
                () =>
                    G(t0.AddSeconds(-2), 1, () => 1, calm, "session_asking", out _) == "session_asking"
                    && G(t0.AddSeconds(-2), 1, () => 1, calm, "fence_unavailable", out _) == "fence_unavailable"
            );
            T(
                "prompt patterns: the list here, FENCE_RE of the page and tests\\fixtures\\prompt-pattern.txt are the same",
                () =>
                {
                    var m = System.Text.RegularExpressions.Regex.Match(page, @"\bFENCE_RE\s*=\s*/(.*)/i;");
                    string txt = File.ReadAllText(Path.Combine(dir, "fixtures", "prompt-pattern.txt")).Trim();
                    return m.Success && m.Groups[1].Value == UiFence.AttnPattern && txt == UiFence.AttnPattern;
                }
            );
            T(
                "widened patterns: trust, [Y/n], password, sudo, Esc to cancel, numbered selector",
                () =>
                    UiFence.ScreenAsks(new[] { "Do you trust the files in this folder?" })
                    && UiFence.ScreenAsks(new[] { "Proceed? [Y/n]" })
                    && UiFence.ScreenAsks(new[] { "Enter password:" })
                    && UiFence.ScreenAsks(new[] { "[sudo] password for me" })
                    && UiFence.ScreenAsks(new[] { "Esc to cancel" })
                    && UiFence.ScreenAsks(new[] { " ❯ 1. Yes", "   2. No" })
                    && UiFence.ScreenAsks(new[] { "Confirm [Y] Yes [A] Yes to All [N] No" })
            );
            T(
                "final window pattern: PowerShell confirm lines with any spacing, (default is \"Y\"), Are you sure",
                () =>
                    UiFence.ScreenAsks(
                        new[]
                        {
                            "Confirm",
                            "Are you sure you want to perform this action?",
                            "[Y] Yes  [A] Yes to All  [N] No  [L] No to All  [?] Help (default is \"Y\"):",
                        }
                    )
                    && UiFence.ScreenAsks(new[] { "[Y] Yes  [N] No" })
                    && UiFence.ScreenAsks(new[] { "Password for user me: " })
            );
            T(
                "final window pattern: the word password / sudo / navigate in normal output is not a prompt",
                () => !UiFence.ScreenAsks(new[] { "Reset your password in Settings", "sudo apt install x", "navigate to the folder" })
            );
            T(
                "selector rule (= fenceSelector of the page): '1. x' with a '2. y' ANYWHERE below asks; a marker on any option asks; a lone '1.' does not",
                () =>
                    UiFence.Selector(new[] { " ❯ 1. Yes", "   2. No" })
                    && UiFence.Selector(new[] { "1. Yes", "", "", "2. No" })
                    && UiFence.Selector(new[] { "1. Yes", "a", "b", "c", "d", "e", "f", "2. No" })
                    && UiFence.Selector(new[] { "Pick", " ❯ 3. Other" })
                    && UiFence.Selector(new[] { "> 12. last" })
                    && !UiFence.Selector(new[] { "Steps:", "1. install the deps" })
                    && !UiFence.Selector(new[] { "2. b", "1. a" })
                    && UiFence.ScreenAsks(new[] { "Pick one", " > 1. Fast", "   2. Slow" })
                    && !UiFence.ScreenAsks(new[] { "1. done" })
            );
            T(
                "secret rule (= fenceSecret): password / passphrase / PIN on the last non-empty row asks (any length, no colon, masks)",
                () =>
                    UiFence.ScreenAsks(new[] { "PS C:\\w> ssh-add", "Enter passphrase for C:\\k\\id (will not echo)" })
                    && UiFence.ScreenAsks(new[] { "x", "PIN: ****", "" })
                    && UiFence.ScreenAsks(new[] { "Please type your new password now and wait for the server to confirm it" })
                    && !UiFence.ScreenAsks(new[] { "Reset your password in Settings", "PS C:\\w>" })
            );
            T(
                "selector rule: same patterns as fenceSelector of the page (with the marked option)",
                () => PageHas("marked", @"/^\s*[❯>]\s*\d+\.\s+\S/") && PageHas("FENCE_SECRET", @"/password|passphrase|\bPIN\b/i")
            );
            // After the window typed: the input row itself must be an empty prompt
            T(
                "window-typed idle: rows ['>', 'PS C:\\work> git pu'] are not idle (half-typed text on the real prompt)",
                () => !UiFence.ScreenIdleStrict(new[] { ">", "PS C:\\work> git pu" })
            );
            T(
                "window-typed idle: an empty shell prompt as the last row is idle",
                () => UiFence.ScreenIdleStrict(new[] { "output", "PS C:\\work>", "" }) && UiFence.ScreenIdleStrict(new[] { "C:\\work>" })
            );
            T(
                "window-typed idle: Claude's empty box with borders above and below is idle; without borders or with text it is not",
                () =>
                    UiFence.ScreenIdleStrict(
                        new[] { "reply text", "╭────────────╮", "│ >          │", "╰────────────╯", "  ? for shortcuts" }
                    )
                    && UiFence.ScreenIdleStrict(new[] { "────────────", ">", "────────────" })
                    && !UiFence.ScreenIdleStrict(new[] { "reply", ">", "more text" })
                    && !UiFence.ScreenIdleStrict(new[] { "╭────╮", "│ > git pu │", "╰────╯" })
                    && !UiFence.ScreenIdleStrict(new[] { "────", ">", "────", "PS C:\\w> git pu" })
            );
            T(
                "window input: text without Enter leaves unsent text; Enter / Ctrl+C clears it; escape sequences change nothing",
                () =>
                    UiFence.UnsentAfter("git pu") == true
                    && UiFence.UnsentAfter("git push\r") == false
                    && UiFence.UnsentAfter("\x03") == false
                    && UiFence.UnsentAfter("\x1b[A") == null
                    && UiFence.UnsentAfter("\x1b[I") == null
                    && UiFence.UnsentAfter("\x1b[<0;10;5M") == null
                    && UiFence.UnsentAfter("ls\rgit") == true
                    && UiFence.UnsentAfter("\x7f") == true
            );
            T(
                "window input: the terminal's automatic replies (CPR, DA, focus, mouse, OSC) are not typing; arrow keys and text are",
                () =>
                {
                    bool r =
                        UiFence.TerminalReply("\x1b[12;1R")
                        && UiFence.TerminalReply("\x1b[?1;2c")
                        && UiFence.TerminalReply("\x1b[I")
                        && UiFence.TerminalReply("\x1b[<0;5;7M\x1b[<0;5;7m")
                        && UiFence.TerminalReply("\x1b]11;rgb:0000/0000/0000\x1b\\")
                        && !UiFence.TerminalReply("\x1b[A")
                        && !UiFence.TerminalReply("a")
                        && !UiFence.TerminalReply("\x1b[12;1Rx")
                        && !UiFence.TerminalReply("\r");
                    var sg = new UiFence.SendGuard(DateTime.UtcNow.AddMinutes(-1));
                    sg.WindowInput("\x1b[12;1R", () => 0, DateTime.UtcNow, () => { });
                    var p = sg.Snapshot(false);
                    sg.WindowInput("\x1b[A", () => 0, DateTime.UtcNow, () => { });
                    return r && p.WindowAt == DateTime.MinValue && sg.Snapshot(false).WindowAt != DateTime.MinValue;
                }
            );
            T(
                "window input: SendGuard refuses CLI sends while window text is unsent, until a window Enter",
                () =>
                {
                    var sg = new UiFence.SendGuard(DateTime.UtcNow.AddMinutes(-1));
                    long tot = 0;
                    sg.WindowInput("git pu", () => tot, DateTime.UtcNow, () => { });
                    bool p1 = sg.Snapshot(false).Unsent;
                    string c1 = sg.CliSend(
                        () => false,
                        (UiFence.Prev p, out string m) =>
                        {
                            m = null;
                            return null;
                        },
                        () => tot,
                        true,
                        false,
                        () => DateTime.UtcNow,
                        () => true,
                        out _
                    );
                    sg.WindowInput("\r", () => tot, DateTime.UtcNow, () => { });
                    return p1 && c1 == "fence_unavailable" && !sg.Snapshot(false).Unsent;
                }
            );
            T(
                "window input: HostGate refuses on Unsent (fail closed, before anything else is asked)",
                () =>
                {
                    bool asked = false;
                    var t0 = DateTime.UtcNow;
                    string c = UiFence.HostGate(
                        () => (1, t0.AddSeconds(-10), false),
                        () => new[] { "PS C:\\w>" },
                        () =>
                        {
                            asked = true;
                            return (null, null, (bool?)false);
                        },
                        () => new UiFence.Prev { Unsent = true },
                        false,
                        () => t0,
                        out string msg
                    );
                    return c == "fence_unavailable" && msg == UiFence.Unsent && !asked;
                }
            );
            T(
                "selector rule: same patterns as fenceSelector of the page, the second option anywhere below",
                () =>
                    PageHas("one", @"/^\s*[❯>]?\s*1\.\s+\S/")
                    && PageHas("two", @"/^\s*[❯>]?\s*2\.\s+\S/")
                    && System.Text.RegularExpressions.Regex.IsMatch(page, @"for \(let (\w+) = \w+ \+ 1; \1 < \w+\.length; \1\+\+\)")
            );

            // type-ahead guard
            string CI(string text, int keys, string composed)
            {
                return UiFence.CheckInput(text, keys, composed, out _);
            }
            T(
                "input: text + one trailing Enter is fine",
                () => CI("npm test", 0, "npm test\r") == null && CI("y\r", 0, "y\r") == null && CI("", 2, "\x1b[B\r") == null
            );
            T(
                "input: two Enters, or an Enter not at the end -> refused",
                () => CI("a", 2, "a\r\r") != null && CI("", 2, "\r\x1b[B") != null && CI("a\rb", 0, "a\rb") != null
            );
            T(
                "input: control characters in text (ESC, CR/LF in the middle, ctrl-c, U+2028) -> refused",
                () =>
                    CI("a\x1b[2Jb", 0, "a\x1b[2Jb") != null
                    && CI("a\nb", 0, "a\nb") != null
                    && CI("a\x03", 0, "a\x03") != null
                    && CI("a\u2028b", 0, "a\u2028b") != null
            );
            T("input: more than 8 keys -> refused; 8 is fine", () => CI("", 9, "123456789") != null && CI("", 8, "12345678") == null);
            T(
                "input: text over 4 KB -> too_large",
                () =>
                {
                    UiFence.CheckInput(new string('x', 4097), 0, new string('x', 4097), out string c);
                    return c == "too_large";
                }
            );

            // Who may attach to the host's window pipe
            var me = WindowsIdentity.GetCurrent().User;
            var other = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            PipeTrust.Facts Fx(string img, SecurityIdentifier u, uint? pid = 42)
            {
                return new PipeTrust.Facts
                {
                    Pid = pid,
                    Image = img,
                    User = u,
                    PathOk = true,
                    Product = "Chilli",
                    Managed = true,
                    Package = true,
                };
            }
            T(
                "window pipe client: each image fact is required (path, product, managed, package)",
                () =>
                {
                    var a = Fx(@"C:\a\Chilli.exe", me);
                    a.PathOk = false;
                    var b = Fx(@"C:\a\Chilli.exe", me);
                    b.Product = "Node.js";
                    var c = Fx(@"C:\a\Chilli.exe", me);
                    c.Managed = false;
                    var d = Fx(@"C:\a\Chilli.exe", me);
                    d.Package = false;
                    var e = Fx(@"C:\a\Chilli.exe", me);
                    e.Product = null;
                    return PipeTrust.CheckWindowClient(a, me) != null
                        && PipeTrust.CheckWindowClient(b, me) != null
                        && PipeTrust.CheckWindowClient(c, me) != null
                        && PipeTrust.CheckWindowClient(d, me) != null
                        && PipeTrust.CheckWindowClient(e, me) != null;
                }
            );
            // on disk: renamed copies of powershell.exe / node.exe inside a fake package, a real Chilli.exe from another folder
            string outDir = Path.GetFullPath(Path.Combine(dir, "..", "out"));
            PipeTrust.Facts Pkg(string exeSrc, string dllSrc, bool web)
            {
                string root = Path.Combine(tmp, "pkg" + Guid.NewGuid().ToString("N").Substring(0, 6)),
                    bin = Path.Combine(root, "bin");
                Directory.CreateDirectory(bin);
                File.Copy(exeSrc, Path.Combine(bin, "Chilli.exe"));
                if (dllSrc != null)
                    File.Copy(dllSrc, Path.Combine(bin, "Chilli.dll"));
                File.Copy(Path.Combine(outDir, "Microsoft.Web.WebView2.Core.dll"), Path.Combine(bin, "Microsoft.Web.WebView2.Core.dll"));
                if (web)
                {
                    Directory.CreateDirectory(Path.Combine(root, "web"));
                    File.WriteAllText(Path.Combine(root, "web", "index.html"), "<html></html>");
                }
                var f = new PipeTrust.Facts
                {
                    Pid = 42,
                    User = me,
                    Image = Path.Combine(bin, "Chilli.exe"),
                };
                PipeTrust.ImageFacts(f);
                return f;
            }
            string ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            string node = null;
            foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    if (p.Length > 0 && File.Exists(Path.Combine(p, "node.exe")))
                    {
                        node = Path.Combine(p, "node.exe");
                        break;
                    }
                }
                catch { }
            }
            T(
                "window pipe client on disk: powershell.exe renamed Chilli.exe in a package folder -> refused",
                () => PipeTrust.CheckWindowClient(Pkg(ps, null, true), me) != null
            );
            T(
                "window pipe client on disk: node.exe renamed Chilli.exe in a package folder -> refused",
                () => node == null || PipeTrust.CheckWindowClient(Pkg(node, null, true), me) != null
            );
            T(
                "window pipe client on disk: the real Chilli.exe + Chilli.dll from another folder -> accepted",
                () =>
                {
                    var f = Pkg(Path.Combine(outDir, "Chilli.exe"), Path.Combine(outDir, "Chilli.dll"), true);
                    return PipeTrust.CheckWindowClient(f, me) == null;
                }
            );
            T(
                "window pipe client on disk: real Chilli.exe without ..\\web\\index.html -> refused",
                () =>
                    PipeTrust.CheckWindowClient(Pkg(Path.Combine(outDir, "Chilli.exe"), Path.Combine(outDir, "Chilli.dll"), false), me)
                    != null
            );
            T(
                "window pipe client on disk: real apphost but a foreign Chilli.dll (not product Chilli) -> refused",
                () =>
                    PipeTrust.CheckWindowClient(
                        Pkg(Path.Combine(outDir, "Chilli.exe"), Path.Combine(outDir, "Microsoft.Web.WebView2.Core.dll"), true),
                        me
                    ) != null
            );
            T(
                "window pipe client on disk: UNC image path -> refused",
                () =>
                {
                    var f = new PipeTrust.Facts
                    {
                        Pid = 1,
                        User = me,
                        Image = @"\\server\share\bin\Chilli.exe",
                    };
                    PipeTrust.ImageFacts(f);
                    return PipeTrust.CheckWindowClient(f, me) != null;
                }
            );

            // type-ahead across sends
            string GP(UiFence.Prev pv, DateTime last, long total, bool? wbusy, IList<string> rows, bool interrupt = false)
            {
                return UiFence.HostGate(
                    () => (total, last, false),
                    () => rows,
                    () => (null, null, wbusy),
                    () => pv,
                    interrupt,
                    () => t0,
                    out _
                );
            }
            var shell = new List<string> { "PS C:\\work> npm test", "ok", "PS C:\\work>" };
            var running = new List<string> { "PS C:\\work> npm test", "building..." };
            T(
                "previous send: input still queued -> refused (pending)",
                () => GP(new UiFence.Prev { Queued = true }, t0.AddSeconds(-5), 1, false, shell) == "fence_unavailable"
            );
            T(
                "previous send: unknown state -> refused",
                () =>
                    UiFence.HostGate(
                        () => (1, t0.AddSeconds(-5), false),
                        () => shell,
                        () => (null, null, false),
                        () => null,
                        false,
                        () => t0,
                        out string m
                    ) == "fence_unavailable"
                    && m == UiFence.Pending
            );
            T(
                "previous Enter, window busy=false, output changed, quiet 2 s -> allowed",
                () => GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-4), EnterTotal = 10 }, t0.AddSeconds(-2), 50, false, shell) == null
            );
            T(
                "previous Enter, window busy=false but quiet only 1 s -> refused",
                () =>
                    GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-4), EnterTotal = 10 }, t0.AddSeconds(-1), 50, false, shell)
                    == "fence_unavailable"
            );
            T(
                "previous Enter, no output since it -> refused",
                () =>
                    GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-9), EnterTotal = 50 }, t0.AddSeconds(-9), 50, false, shell)
                    == "fence_unavailable"
            );
            T(
                "previous Enter, window busy=true -> refused",
                () =>
                    GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-9), EnterTotal = 10 }, t0.AddSeconds(-5), 50, true, shell)
                    == "fence_unavailable"
            );
            T(
                "previous Enter, window cannot say busy: quiet 3.5 s + shell prompt -> allowed; no prompt -> refused; quiet 2 s -> refused",
                () =>
                    GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-9), EnterTotal = 10 }, t0.AddSeconds(-3.5), 50, null, shell) == null
                    && GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-9), EnterTotal = 10 }, t0.AddSeconds(-3.5), 50, null, running)
                        == "fence_unavailable"
                    && GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-9), EnterTotal = 10 }, t0.AddSeconds(-2), 50, null, shell)
                        == "fence_unavailable"
            );
            T(
                "previous Enter, window cannot say busy: Claude's empty input box counts as idle",
                () =>
                    GP(
                        new UiFence.Prev { EnterAt = t0.AddSeconds(-9), EnterTotal = 10 },
                        t0.AddSeconds(-4),
                        50,
                        null,
                        new List<string> { "● Done.", "╭──────╮", "│ >    │", "╰──────╯", "  ? for shortcuts" }
                    ) == null
            );
            T(
                "previous Enter still running: Ctrl+C alone may interrupt (other rules still apply)",
                () =>
                    GP(
                        new UiFence.Prev { EnterAt = t0.AddSeconds(-2), EnterTotal = 10 },
                        t0.AddSeconds(-1),
                        50,
                        true,
                        running,
                        interrupt: true
                    ) == null
                    && GP(new UiFence.Prev { Queued = true }, t0.AddSeconds(-1), 50, true, running, interrupt: true) == "fence_unavailable"
            );
            T(
                "busy=false is only a hint: the host screen still shows a running command -> refused",
                () =>
                    GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-9), EnterTotal = 10 }, t0.AddSeconds(-5), 50, false, running)
                    == "fence_unavailable"
            );
            T(
                "window says busy=true -> refused even with no pending Enter; a lone Ctrl+C still allowed",
                () =>
                    GP(new UiFence.Prev(), t0.AddSeconds(-5), 50, true, shell) == "fence_unavailable"
                    && GP(new UiFence.Prev(), t0.AddSeconds(-5), 50, true, shell, interrupt: true) == null
            );
            T(
                "new session (armed at creation, no output yet) -> first send refused; after its prompt and quiet -> allowed",
                () =>
                    GP(
                        new UiFence.Prev { EnterAt = t0.AddSeconds(-1), EnterTotal = 0 },
                        t0.AddSeconds(-1),
                        0,
                        false,
                        new List<string> { "" }
                    ) == "fence_unavailable"
                    && GP(new UiFence.Prev { EnterAt = t0.AddSeconds(-6), EnterTotal = 0 }, t0.AddSeconds(-4), 120, null, shell) == null
            );
            T(
                "Enter typed in the window just now (EnterTotal = current output) -> CLI send refused",
                () =>
                    GP(new UiFence.Prev { EnterAt = t0.AddMilliseconds(-50), EnterTotal = 50 }, t0.AddSeconds(-5), 50, false, shell)
                    == "fence_unavailable"
            );
            // Window typing vs CLI sends (SendGuard)
            UiFence.SendGuard Idle()
            {
                var g = new UiFence.SendGuard(t0.AddMinutes(-1));
                g.CliSend(
                    () => false,
                    (UiFence.Prev pv, out string m) =>
                    {
                        m = null;
                        return null;
                    },
                    () => 0,
                    false,
                    false,
                    () => t0,
                    () => true,
                    out _
                );
                return g;
            } // armed state cleared
            T(
                "guard: window typing is never delayed while a CLI send waits on a slow fence ask (< 20 ms)",
                () =>
                {
                    var g = Idle();
                    var inGate = new ManualResetEventSlim();
                    long ms = -1;
                    string code = null;
                    var th = new Thread(
                        () =>
                            code = g.CliSend(
                                () => false,
                                (UiFence.Prev pv, out string m) =>
                                {
                                    inGate.Set();
                                    Thread.Sleep(500);
                                    m = null;
                                    return null;
                                },
                                () => 0,
                                true,
                                false,
                                () => t0,
                                () => true,
                                out _
                            )
                    );
                    th.Start();
                    inGate.Wait(2000);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    g.WindowInput("a", () => 0, t0, () => { });
                    ms = sw.ElapsedMilliseconds;
                    th.Join(3000);
                    return ms < 20 && code == "fence_unavailable"; // and the CLI send then sees the window typed: refused
                }
            );
            T(
                "guard: window typed during the ask (counter changed) -> CLI send refused, nothing written",
                () =>
                {
                    var g = Idle();
                    bool wrote = false;
                    string c = g.CliSend(
                        () => false,
                        (UiFence.Prev pv, out string m) =>
                        {
                            g.WindowInput("x", () => 0, t0, () => { });
                            m = null;
                            return null;
                        },
                        () => 0,
                        false,
                        false,
                        () => t0,
                        () =>
                        {
                            wrote = true;
                            return true;
                        },
                        out string msg
                    );
                    return c == "fence_unavailable" && (msg == UiFence.WindowTyping || msg == UiFence.Unsent) && !wrote; // "x" without Enter is also unsent text
                }
            );
            T(
                "guard: CLI write and window write never interleave (window waits only for the enqueue itself)",
                () =>
                {
                    var g = Idle();
                    var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
                    var inWrite = new ManualResetEventSlim();
                    var th = new Thread(
                        () =>
                            g.CliSend(
                                () => false,
                                (UiFence.Prev pv, out string m) =>
                                {
                                    m = null;
                                    return null;
                                },
                                () => 0,
                                false,
                                false,
                                () => t0,
                                () =>
                                {
                                    log.Enqueue("cli-start");
                                    inWrite.Set();
                                    Thread.Sleep(100);
                                    log.Enqueue("cli-end");
                                    return true;
                                },
                                out _
                            )
                    );
                    th.Start();
                    inWrite.Wait(2000);
                    g.WindowInput("y", () => 0, t0, () => log.Enqueue("win"));
                    th.Join(2000);
                    return string.Join(",", log) == "cli-start,cli-end,win";
                }
            );
            T(
                "guard: half-typed window text (no Enter) then a CLI send -> refused (recent typing; later: prompt not empty)",
                () =>
                {
                    var g = Idle();
                    g.WindowInput("git pu", () => 0, t0.AddSeconds(-1), () => { });
                    var pv = g.Snapshot(false);
                    string recent = UiFence.HostGate(
                        () => (5, t0.AddSeconds(-1), false),
                        () => shell,
                        () => (null, null, false),
                        () => pv,
                        false,
                        () => t0,
                        out string m1
                    );
                    string later = UiFence.HostGate(
                        () => (5, t0.AddSeconds(-9), false),
                        () => new List<string> { "PS C:\\work> git pu" },
                        () => (null, null, false),
                        () => pv,
                        false,
                        () => t0.AddSeconds(9),
                        out _
                    );
                    string clean = UiFence.HostGate(
                        () => (5, t0.AddSeconds(-9), false),
                        () => shell,
                        () => (null, null, false),
                        () => pv,
                        false,
                        () => t0.AddSeconds(9),
                        out _
                    );
                    // Unsent window text refuses until a window Enter / Ctrl+C, even on a clean screen
                    return recent == "fence_unavailable"
                        && m1 == UiFence.Unsent
                        && later == "fence_unavailable"
                        && clean == "fence_unavailable";
                }
            );
            T(
                "guard: a non-Enter CLI send does not clear an Enter typed in the window",
                () =>
                {
                    var g = Idle();
                    g.WindowInput("ls\r", () => 7, t0, () => { });
                    g.CliSend(
                        () => false,
                        (UiFence.Prev pv, out string m) =>
                        {
                            m = null;
                            return null;
                        },
                        () => 9,
                        false,
                        false,
                        () => t0,
                        () => true,
                        out _
                    );
                    var s = g.Snapshot(false);
                    return s.EnterAt == t0 && s.EnterTotal == 7;
                }
            );
            T(
                "guard: a new session is armed (first CLI send needs idle evidence)",
                () => new UiFence.SendGuard(t0).Snapshot(false).EnterAt == t0
            );
            T(
                "rapid sequence of 3 sends: only the first passes",
                () =>
                {
                    var pv = new UiFence.Prev();
                    long total = 100;
                    var last = t0.AddSeconds(-5);
                    bool s1 = GP(pv, last, total, false, shell) == null;
                    pv.EnterAt = t0;
                    pv.EnterTotal = total; // send 1 "do X\r"
                    total = 140;
                    last = t0.AddMilliseconds(-700); // a prompt starts drawing
                    bool s2 = GP(pv, last, total, false, shell) != null,
                        s3 = GP(pv, last, total, null, shell) != null;
                    return s1 && s2 && s3;
                }
            );
            T(
                "window pipe client: Chilli.exe in any folder (rollback) -> allowed",
                () =>
                    PipeTrust.CheckWindowClient(Fx(@"C:\Users\x\Tools\Chilli-new6\bin\Chilli.exe", me), me) == null
                    && PipeTrust.CheckWindowClient(Fx(@"D:\old\Chilli.exe", me), me) == null
            );
            T(
                "window pipe client: powershell / node / python -> refused",
                () =>
                    PipeTrust.CheckWindowClient(Fx(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", me), me) != null
                    && PipeTrust.CheckWindowClient(Fx(@"C:\nvm4w\nodejs\node.exe", me), me) != null
                    && PipeTrust.CheckWindowClient(Fx(@"C:\x\Chilli.exe.py", me), me) != null
            );
            T(
                "window pipe client: other user, unknown pid / user / image -> refused",
                () =>
                    PipeTrust.CheckWindowClient(Fx(@"C:\a\Chilli.exe", other), me) != null
                    && PipeTrust.CheckWindowClient(Fx(@"C:\a\Chilli.exe", me, null), me) != null
                    && PipeTrust.CheckWindowClient(Fx(@"C:\a\Chilli.exe", null), me) != null
                    && PipeTrust.CheckWindowClient(Fx(null, me), me) != null
                    && PipeTrust.CheckWindowClient(null, me) != null
            );

            // The screen model cannot be blinded by an unterminated string sequence
            Func<string, bool> Sees = feed =>
            {
                var scr = new VtScreen(120, 10);
                scr.Feed(feed);
                return UiFence.ScreenAsks(scr.Screen());
            };
            T(
                "vt: unterminated OSC, then a prompt after ESC [ -> prompt still seen (screen + Strip)",
                () =>
                    Sees("\x1b]0;title never ends\x1b[2K\rDo you want to proceed?")
                    && VtText.Strip("\x1b]0;x\x1b[1mDo you want to proceed?").Contains("Do you want to proceed?")
            );
            T(
                "vt: unterminated DCS/APC aborted by CAN or SUB",
                () => Sees("\x1bPqqq\u0018Do you want to proceed?") && Sees("\x1b_abc\u001aAllow this edit?")
            );
            T(
                "vt: a string over 4 KB stops swallowing output",
                () =>
                    Sees("\x1b]" + new string('x', 5000) + "\r\nDo you want to proceed?")
                    && VtText.Strip("\x1b]" + new string('x', 5000) + "\nok").EndsWith("ok")
            );
            T(
                "vt: U+009D / U+0090 in text do not start a string (prompt after them is seen)",
                () => Sees("a\u009d b\u0090 Do you want to proceed?") && VtText.Strip("a\u009dDo you want").Contains("Do you want")
            );
            T(
                "vt: OSC ended by BEL or ESC \\ still works",
                () => VtText.Strip("\x1b]0;t\x07ok\x1b]0;t\x1b\\!") == "ok!" && !Sees("\x1b]0;Do you want to proceed?\x07PS C:\\> ")
            );

            // CLI output cleaning
            T(
                "Clean: bidi, zero-width, tag block, private use, lone surrogate -> ?; emoji and Tamil kept",
                () =>
                    UiCli.Clean("a\u202Eb\u200Bc\U000E0041d\uE000e\uD800f") == "a?b?c?d?e?f"
                    && UiCli.Clean("ok \U0001F600 \u0BB5\u0BA3") == "ok \U0001F600 \u0BB5\u0BA3"
            );

            // The fence over a real pipe: wrong server identity / no server
            string prof = "ut" + Guid.NewGuid().ToString("N").Substring(0, 10),
                pipe = UiFence.PipeName(prof);
            T(
                "fence over the pipe: no window -> fence_unavailable, fast",
                () =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    return UiFence.Ask(pipe, 3, 500, 500, out string m) == "fence_unavailable"
                        && m.Contains("not running")
                        && sw.ElapsedMilliseconds < 1500;
                }
            );
            using (var srv = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
            {
                int got = -1;
                var th = new Thread(() =>
                {
                    try
                    {
                        srv.WaitForConnection();
                        var buf = new byte[4096];
                        got = srv.Read(buf, 0, buf.Length);
                        if (got > 0)
                        {
                            var b = Encoding.UTF8.GetBytes(S("{\"id\":3,\"known\":true,\"asking\":false}") + "\n");
                            srv.Write(b, 0, b.Length);
                        }
                    }
                    catch
                    {
                        got = 0;
                    }
                })
                {
                    IsBackground = true,
                };
                th.Start();
                T(
                    "fence over the pipe: server is not the Chilli.exe next to us (this test process) -> fence_unavailable, nothing sent to it",
                    () =>
                        UiFence.Ask(pipe, 3, 1000, 1000, out string m) == "fence_unavailable"
                        && m.Contains("not served by Chilli")
                        && th.Join(2000)
                        && got == 0
                );
            }
        }
        finally
        {
            try
            {
                Directory.Delete(tmp, true);
            }
            catch { }
        }
    }
}
