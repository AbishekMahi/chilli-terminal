using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

// chilli-cli ui ...: turns the words after "ui" into a request for the window, and checks its answer before anything is printed.
// Nothing here opens a pipe, so the tests check it with made-up input (the request itself: Program.cs). Text output: UiCliText.cs.
static partial class UiCli
{
    public const int MaxReply = 256 * 1024;
    public const int ReplyMs = 5000;

    public const string Usage =
        @"chilli-cli ui - see and control the Chilli window (docs\CLI-UI.md). Needs Chilli 1.4.0+ and the switch
'Let an agent control the window' in Settings (on unless you switched it off); `ui enabled` and the send fence work without it.

  chilli-cli ui enabled                               is the switch on? (app, version)
  chilli-cli ui state                                 tabs, groups, split views, panels (an indented tree; --json for data)
  chilli-cli ui split ID --right|--below [--kind shell|claude] [--cwd DIR]
  chilli-cli ui focus ID
  chilli-cli ui move ID --target ID2 --edge left|right|top|bottom    put the pane next to another pane
  chilli-cli ui move ID --index N                     tab order (0 = first)
  chilli-cli ui move ID --group NAME | --none         into a group / out of its group
  chilli-cli ui close-pane ID                         refused when the window would ask for a confirmation
  chilli-cli ui rename ID NAME
  chilli-cli ui rename-group OLD NEW
  chilli-cli ui group ID NAME | --none
  chilli-cli ui open-file PATH [--line N] [--editor]
  chilli-cli ui panel explorer|viewer|activity|help on|off
  chilli-cli ui settings                              every setting: name, value, what it can be, and the steps by hand
  chilli-cli ui set KEY VALUE | --default             change one (theme, font.size, list.arrange, tabs.position ...)
  chilli-cli ui actions                               the buttons and menus you can use
  chilli-cli ui action NAME [ARG]                     use one (settings notify, palette, zen, sidebar, zoomIn, close ...)
  chilli-cli ui note TEXT [--group NAME] [--color pink|green|blue|plain]   adds a sticky note to the user's quick notes; it cannot read them
  chilli-cli ui processes [ID]                        child processes (image names only)
  chilli-cli ui screenshot [--full-page]              a PNG in a temp folder only you can open (deleted after 10 minutes)

Other sessions (from inside a Chilli session; each has its own switch in Settings > System; answer needs a watcher):
  chilli-cli ui manage-status                         every session: id, kind, state (idle / busy / ASKING / ended), folder
  chilli-cli ui new --kind claude|shell --cwd DIR [--name NAME] [--message TEXT]   a new tab (message: typed once Claude runs)
  chilli-cli ui type ID [--text TEXT] [--keys Enter,Tab,Up,Down,Left,Right,Esc,Ctrl+C] [--enter]
  chilli-cli ui wait ID [--until idle|asking|any] [--timeout SECONDS]   (max 120; exit 2 when it timed out)
  chilli-cli ui read ID [--lines N]                   the screen + recent history as text (max 200 lines, secrets masked)
  chilli-cli ui prompt ID                             the permission question a session shows (+ its promptHash)
  chilli-cli ui answer ID yes|no --prompt-hash H      the plain Yes (never ""don't ask again"") or No; never your own session

Suggest (only from a Chilli session; the window shows it and the user decides, nothing is added or started before that):
  chilli-cli ui suggest-launcher --name NAME --kind claude|shell|command [--cwd DIR] [--command TEXT]
                [--group NAME] [--message TEXT] [--options TEXT]
                                                      command: only for --kind command; message, options: only claude;
                                                      options can never skip permissions; DIR may start with ~/
  chilli-cli ui suggest-watcher --name NAME --goal TEXT [--done TEXT] [--dont TEXT] [--rules TEXT] [--escalate TEXT]
                [--report TEXT] [--cadence TEXT] [--extra TEXT] [--tasks TEXT] [--folder DIR ...] [--template 1|2|3]
                                                      opens the watcher form filled in; what it may decide, its sessions,
                                                      the never-allowed list and the hours are set by the user only

Watcher mode (only inside a watcher tab the user started: Settings > System > Start watcher):
  chilli-cli ui watcher-info                          your limits, autonomy, scope, the event cursor
  chilli-cli ui watch [--cursor C] [--timeout S]      blocks until a session in your scope changes (idle / busy /
                                                      asking / ended / new / stuck / heartbeat); pass back the cursor
  chilli-cli ui watcher-done --summary TEXT | --summary-file FILE   the final report; ends your powers
  chilli-cli ui tasks                                 the saved task list: number, status, task, done when, note
  chilli-cli ui task-add --title TEXT [--check TEXT]  add a task (check = how you know it is done)
  chilli-cli ui task-set N [--status todo|doing|done|blocked] [--note TEXT]   (done / blocked need a note)
Exit code 3 with error ""policy"": the watcher policy refused (deny) or the user must decide (escalate).

All take --json. Exit codes: 0 ok, 1 error, 2 timeout, 3 refused (disabled, refused, rate_limited, window_busy).
Your own session id is in $env:CHILLI_SESSION_ID (sessions started by Chilli 1.4.0+).";

    public static string PipeName(string profile)
    {
        return UiFence.PipeName(profile);
    }

    public static bool IsDrive(string sub)
    {
        return sub == "type"
            || sub == "prompt"
            || sub == "answer"
            || sub == "read"
            || sub == "wait"
            || sub == "new"
            || sub == "watch"
            || sub == "watcher-info"
            || sub == "watcher-done"
            || sub == "tasks"
            || sub == "task-add"
            || sub == "task-set"
            || sub == "suggest-launcher"
            || sub == "suggest-watcher";
    }

    // the exit code of every command: 0 ok, 1 error, 2 timeout, 3 refused by a safety rule
    public static int ExitFor(string code)
    {
        switch (code)
        {
            case null:
                return 0;
            case "timeout":
                return 2;
            case "disabled":
            case "paused":
            case "denied":
            case "confirm":
            case "refused":
            case "rate_limited":
            case "window_busy":
            case "session_asking":
            case "fence_unavailable":
            case "policy":
                return 3;
            default:
                return 1;
        }
    }

    public static readonly string DisabledMessage =
        "switch on 'Let an agent control the window' in Settings (or the palette: Let an agent control the window: on)";

    // ---------------- the request ----------------
    static readonly string[] Edges =  { "left", "right", "top", "bottom" },
        Panels =  { "explorer", "viewer", "activity", "help" };
    public const int MaxName = 200,
        MaxJsonOut = 512 * 1024;
    const int MaxSummaryFile = 64 * 1024,
        MaxWaitSeconds = 120;

    // the words after "ui"; null = show the help; ArgumentException = wrong use, with a sentence for the user
    public static Dictionary<string, object> Parse(List<string> a, out string sub)
    {
        sub = a.Count > 0 ? a[0] : null;
        if (sub == null || sub == "help" || sub == "--help" || sub == "-h")
            return null;
        a = new List<string>(a);
        a.RemoveAt(0);
        var r = new Dictionary<string, object>();
        switch (sub)
        {
            case "enabled":
                r["op"] = "hello";
                break;
            case "state":
                r["op"] = "state";
                break;
            case "split":
            {
                bool right = a.Remove("--right"),
                    below = a.Remove("--below");
                string kind = Opt(a, "--kind") ?? "shell",
                    cwd = Opt(a, "--cwd");
                r["op"] = "split";
                r["session"] = Id(a);
                if (right == below)
                    throw new ArgumentException("split needs exactly one of --right or --below");
                if (kind != "shell" && kind != "claude")
                    throw new ArgumentException("--kind must be shell or claude");
                r["side"] = right ? "right" : "down";
                r["kind"] = kind;
                if (cwd != null)
                    r["cwd"] = Folder(cwd);
                break;
            }
            case "focus":
                r["op"] = "focus";
                r["session"] = Id(a);
                break;
            case "close-pane":
                r["op"] = "close-pane";
                r["session"] = Id(a);
                break;
            case "move":
            {
                string target = Opt(a, "--target"),
                    edge = Opt(a, "--edge"),
                    index = Opt(a, "--index"),
                    group = Opt(a, "--group");
                bool none = a.Remove("--none");
                r["op"] = "move";
                r["session"] = Id(a);
                int forms = (target != null || edge != null ? 1 : 0) + (index != null ? 1 : 0) + (group != null || none ? 1 : 0);
                if (forms != 1 || (group != null && none))
                    throw new ArgumentException("move ID needs one of: --target ID2 --edge E | --index N | --group NAME | --none");
                if (target != null || edge != null)
                {
                    if (target == null || edge == null)
                        throw new ArgumentException("move ID --target ID2 --edge left|right|top|bottom");
                    if (Array.IndexOf(Edges, edge) < 0)
                        throw new ArgumentException("--edge must be left, right, top or bottom");
                    r["target"] = Num(target, "--target");
                    r["edge"] = edge;
                }
                else if (index != null)
                {
                    int n = Num(index, "--index");
                    if (n < 0)
                        throw new ArgumentException("--index must be 0 or more");
                    r["index"] = n;
                }
                else
                    r["group"] = none ? null : Name(group, "group name");
                break;
            }
            case "rename":
                r["op"] = "rename";
                r["session"] = Id(a);
                if (a.Count != 1)
                    throw new ArgumentException("rename ID NAME (quote a name with spaces)");
                r["name"] = Name(a[0], "name");
                a.Clear();
                break;
            case "rename-group":
                if (a.Count != 2)
                    throw new ArgumentException("rename-group OLD NEW");
                r["op"] = "rename-group";
                r["group"] = Name(a[0], "group name");
                r["name"] = Name(a[1], "new group name");
                a.Clear();
                break;
            case "group":
            {
                bool none = a.Remove("--none");
                r["op"] = "group";
                r["session"] = Id(a);
                if (none == (a.Count == 1) || a.Count > 1)
                    throw new ArgumentException("group ID NAME | group ID --none");
                r["group"] = none ? null : Name(a[0], "group name");
                a.Clear();
                break;
            }
            case "open-file":
            {
                string line = Opt(a, "--line");
                bool editor = a.Remove("--editor");
                if (a.Count != 1)
                    throw new ArgumentException("open-file PATH [--line N] [--editor]");
                string p = LocalPath(a[0], "PATH");
                if (!File.Exists(p) && !Directory.Exists(p))
                    throw new ArgumentException("no such file or folder: " + p);
                r["op"] = "open-file";
                r["path"] = p;
                r["mode"] = editor ? "editor" : "viewer";
                if (line != null)
                {
                    int n = Num(line, "--line");
                    if (n < 1)
                        throw new ArgumentException("--line must be 1 or more");
                    r["line"] = n;
                }
                a.Clear();
                break;
            }
            case "panel":
                if (a.Count != 2 || Array.IndexOf(Panels, a[0]) < 0 || (a[1] != "on" && a[1] != "off"))
                    throw new ArgumentException("panel explorer|viewer|activity|help on|off");
                r["op"] = "panel";
                r["name"] = a[0];
                r["open"] = a[1] == "on";
                a.Clear();
                break;
            case "settings":
            case "actions":
                r["op"] = sub;
                break;
            case "set":
            {
                if (a.Count != 2)
                    throw new ArgumentException("set KEY VALUE (or KEY --default); chilli-cli ui settings lists them");
                r["op"] = "set";
                r["key"] = a[0];
                string v = a[1];
                a.Clear();
                if (v == "--default")
                    r["value"] = null;
                else if (v == "true" || v == "on")
                    r["value"] = true;
                else if (v == "false" || (v == "off" && (string)r["key"] != "splits.newSessionAsSplit"))
                    r["value"] = false;
                else if (
                    double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double num)
                    && !double.IsNaN(num)
                    && !double.IsInfinity(num)
                )
                    r["value"] = num;
                else
                    r["value"] = v;
                break;
            }
            case "action":
                if (a.Count < 1 || a.Count > 2)
                    throw new ArgumentException("action NAME [ARG]; chilli-cli ui actions lists them");
                r["op"] = "action";
                r["name"] = a[0];
                if (a.Count == 2)
                    r["arg"] = a[1];
                a.Clear();
                break;
            case "background":
            {
                if (a.Count != 1)
                    throw new ArgumentException("background FILE (a PNG, JPEG or WebP picture)");
                string picture = LocalPath(a[0], "FILE");
                if (!File.Exists(picture))
                    throw new ArgumentException("no such file: " + picture);
                r["op"] = "background";
                r["path"] = picture;
                a.Clear();
                break;
            }
            case "note":
                string color = Opt(a, "--color");
                if (color != null)
                    r["color"] = color == "yellow" ? "" : color;
                string into = Opt(a, "--group");
                if (into != null)
                    r["group"] = into;
                if (a.Count != 1)
                    throw new ArgumentException("note TEXT [--group NAME] [--color yellow|pink|green|blue|plain]");
                r["op"] = "note";
                r["text"] = a[0].Replace("\r\n", "\n");
                a.Clear();
                break;
            case "processes":
                r["op"] = "processes";
                if (a.Count > 0)
                    r["session"] = Id(a);
                break;
            case "screenshot":
                r["op"] = "screenshot";
                if (a.Remove("--full-page"))
                    r["fullPage"] = true;
                break;
            // for a watcher
            case "watch":
            {
                string cursor = Opt(a, "--cursor"),
                    timeout = Opt(a, "--timeout");
                r["op"] = "watch";
                if (cursor != null)
                {
                    if (!long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out long from))
                        throw new ArgumentException("--cursor must be a whole number from 0");
                    r["cursor"] = from;
                }
                if (timeout != null)
                    r["timeout"] = WaitSeconds(timeout);
                break;
            }
            case "watcher-info":
                r["op"] = "watcher-info";
                break;
            case "tasks":
                r["op"] = "tasks";
                break;
            case "task-add":
            {
                string title = Opt(a, "--title"),
                    check = Opt(a, "--check");
                if (string.IsNullOrWhiteSpace(title))
                    throw new ArgumentException("task-add needs --title TEXT");
                r["op"] = "task-add";
                r["title"] = title;
                if (check != null)
                    r["check"] = check;
                break;
            }
            case "task-set":
            {
                string status = Opt(a, "--status"),
                    note = Opt(a, "--note");
                r["op"] = "task-set";
                if (a.Count == 0)
                    throw new ArgumentException("task-set N (the task's number, see: chilli-cli ui tasks)");
                int n = Num(a[0], "N");
                if (n < 1)
                    throw new ArgumentException("the task's number must be 1 or more");
                a.RemoveAt(0);
                r["task"] = n;
                if (status == null && note == null)
                    throw new ArgumentException("task-set needs --status or --note");
                if (status != null)
                {
                    if (status != "todo" && status != "doing" && status != "done" && status != "blocked")
                        throw new ArgumentException("--status must be todo, doing, done or blocked");
                    r["status"] = status;
                }
                if (note != null)
                    r["note"] = note.Replace("\r\n", "\n");
                break;
            }
            case "watcher-done":
            {
                string summary = Opt(a, "--summary"),
                    file = Opt(a, "--summary-file");
                if ((summary == null) == (file == null))
                    throw new ArgumentException("watcher-done needs --summary TEXT or --summary-file FILE");
                if (file != null)
                {
                    string p = LocalPath(file, "--summary-file");
                    if (!File.Exists(p))
                        throw new ArgumentException("no such file: " + p);
                    if (new FileInfo(p).Length > MaxSummaryFile)
                        throw new ArgumentException("the summary file is larger than 64 KB");
                    summary = File.ReadAllText(p);
                }
                r["op"] = "watcher-done";
                r["summary"] = summary;
                break;
            }
            // other sessions
            case "manage-status":
                r["op"] = "state";
                break;
            case "type":
            {
                string text = Opt(a, "--text"),
                    keys = Opt(a, "--keys");
                bool enter = a.Remove("--enter");
                r["op"] = "type";
                r["session"] = Id(a);
                if (text != null)
                    r["text"] = text.Replace("\r\n", "\n");
                if (keys != null)
                    r["keys"] = new List<string>(keys.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                if (enter)
                    r["enter"] = true;
                if (text == null && keys == null && !enter)
                    throw new ArgumentException("type ID needs --text TEXT, --keys K1,K2 or --enter");
                break;
            }
            case "prompt":
                r["op"] = "prompt";
                r["session"] = Id(a);
                break;
            case "answer":
            {
                string hash = Opt(a, "--prompt-hash");
                r["op"] = "answer";
                r["session"] = Id(a);
                if (a.Count != 1 || (a[0] != "yes" && a[0] != "no"))
                    throw new ArgumentException("answer ID yes|no --prompt-hash H (H from: chilli-cli ui prompt ID)");
                if (hash == null)
                    throw new ArgumentException("answer needs --prompt-hash H (from: chilli-cli ui prompt ID)");
                r["choice"] = a[0];
                r["promptHash"] = hash;
                a.Clear();
                break;
            }
            case "read":
            {
                string lines = Opt(a, "--lines");
                r["op"] = "read";
                r["session"] = Id(a);
                if (lines != null)
                    r["lines"] = Num(lines, "--lines");
                break;
            }
            case "wait":
            {
                string until = Opt(a, "--until"),
                    timeout = Opt(a, "--timeout");
                r["op"] = "wait";
                r["session"] = Id(a);
                if (until != null)
                {
                    if (until != "idle" && until != "asking" && until != "any")
                        throw new ArgumentException("--until must be idle, asking or any");
                    r["until"] = until;
                }
                if (timeout != null)
                    r["timeout"] = WaitSeconds(timeout);
                break;
            }
            case "new":
            {
                string kind = Opt(a, "--kind"),
                    cwd = Opt(a, "--cwd"),
                    name = Opt(a, "--name"),
                    message = Opt(a, "--message");
                if (kind != "claude" && kind != "shell")
                    throw new ArgumentException("new needs --kind claude|shell");
                if (cwd == null)
                    throw new ArgumentException("new needs --cwd DIR (a folder on a local disk)");
                r["op"] = "new";
                r["kind"] = kind;
                r["cwd"] = Folder(cwd);
                if (name != null)
                    r["name"] = Name(name, "name");
                if (message != null)
                {
                    if (kind != "claude")
                        throw new ArgumentException("--message is only for --kind claude");
                    r["message"] = message.Replace("\r\n", "\n");
                }
                break;
            }
            case "suggest-launcher":
                SuggestLauncher(a, r);
                break;
            case "suggest-watcher":
                SuggestWatcher(a, r);
                break;
            default:
                throw new ArgumentException("unknown ui command: " + sub + " (chilli-cli ui help)");
        }
        if (a.Count > 0)
            throw new ArgumentException("unexpected argument: " + a[0]);
        return r;
    }

    static void SuggestLauncher(List<string> a, Dictionary<string, object> r)
    {
        r["op"] = "suggest-launcher";
        foreach (string key in new[] { "name", "kind", "cwd", "command", "group", "message", "options" })
        {
            string v = Opt(a, "--" + key);
            if (v != null)
                r[key] = key == "cwd" ? HomeOrLocal(v, "--" + key) : v.Replace("\r\n", "\n");
        }
        if (a.Contains("--dangerously-skip-permissions"))
            throw new ArgumentException("a suggestion cannot skip permission questions: only the user adds that");
        if (!r.ContainsKey("name") || !r.ContainsKey("kind"))
            throw new ArgumentException("suggest-launcher needs --name NAME --kind claude|shell|command");
    }

    static readonly string[] WatcherUserOnly =
    {
        "--autonomy",
        "--scope",
        "--sessions",
        "--group",
        "--unticked",
        "--untick",
        "--allow",
        "--hours",
        "--max-ops",
        "--quiet",
        "--dry-run",
        "--workers",
        "--share",
        "--ack",
    };

    static void SuggestWatcher(List<string> a, Dictionary<string, object> r)
    {
        r["op"] = "suggest-watcher";
        foreach (string key in new[] { "name", "goal", "done", "dont", "rules", "escalate", "report", "cadence", "extra", "tasks" })
        {
            string v = Opt(a, "--" + key);
            if (v != null)
                r[key] = v.Replace("\r\n", "\n");
        }
        var folders = new List<string>();
        for (string f = Opt(a, "--folder"); f != null; f = Opt(a, "--folder"))
            folders.Add(LocalPath(f, "--folder"));
        if (folders.Count > 0)
            r["folders"] = folders;
        string template = Opt(a, "--template");
        if (template != null)
            r["template"] = Num(template, "--template");
        foreach (string x in a)
            if (Array.IndexOf(WatcherUserOnly, x) >= 0)
                throw new ArgumentException(x + " cannot be suggested: only the user sets it, in the watcher form");
        if (!r.ContainsKey("name") || !r.ContainsKey("goal"))
            throw new ArgumentException("suggest-watcher needs --name NAME --goal TEXT");
    }

    // "~/..." is left as it is: the window reads it as the user's home folder
    static string HomeOrLocal(string s, string what)
    {
        return s == "~" || s.StartsWith("~/", StringComparison.Ordinal) || s.StartsWith(@"~\", StringComparison.Ordinal)
            ? s
            : LocalPath(s, what);
    }

    static string Opt(List<string> a, string name)
    {
        int i = a.IndexOf(name);
        if (i < 0)
            return null;
        if (i + 1 >= a.Count)
            throw new ArgumentException(name + " needs a value");
        string v = a[i + 1];
        a.RemoveRange(i, 2);
        return v;
    }

    static int Num(string s, string what)
    {
        if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n))
            throw new ArgumentException(what + " must be a whole number");
        return n;
    }

    static int WaitSeconds(string s)
    {
        int n = Num(s, "--timeout");
        if (n < 1 || n > MaxWaitSeconds)
            throw new ArgumentException("--timeout must be 1 to 120 seconds");
        return n;
    }

    static int Id(List<string> a)
    {
        if (a.Count == 0 || a[0].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException("session ID missing (chilli-cli ui state, or $env:CHILLI_SESSION_ID for your own)");
        int id = Num(a[0], "ID");
        if (id < 0)
            throw new ArgumentException("ID must be 0 or more");
        a.RemoveAt(0);
        return id;
    }

    static string Name(string s, string what)
    {
        if (string.IsNullOrWhiteSpace(s))
            throw new ArgumentException(what + " is empty");
        if (s.Length > MaxName)
            throw new ArgumentException(what + " is longer than " + MaxName + " characters");
        foreach (char c in s)
            if (char.IsControl(c))
                throw new ArgumentException(what + " contains control characters");
        return s;
    }

    static string LocalPath(string s, string what)
    {
        if (string.IsNullOrEmpty(s))
            throw new ArgumentException(what + " is empty");
        if (s.StartsWith(@"\\", StringComparison.Ordinal) || s.StartsWith("//", StringComparison.Ordinal))
            throw new ArgumentException("network (UNC) and device paths are refused");
        string p;
        try
        {
            p = Path.GetFullPath(s);
        }
        catch (Exception ex)
        {
            throw new ArgumentException("bad " + what + ": " + ex.Message);
        }
        if (!SafePath.IsLocalDrivePath(p))
            throw new ArgumentException(what + " must be on a local drive");
        return p;
    }

    static string Folder(string s)
    {
        string p = LocalPath(s, "--cwd");
        if (!Directory.Exists(p))
            throw new ArgumentException("folder does not exist: " + p);
        return p;
    }

    // ---------------- the answer ----------------
    public sealed class Reply
    {
        public bool Ok;
        public string Code;
        public string Message;
        public JsonElement Data;
        public string Line;
    }

    // The answer of the window as this program's own line {"ok","error","data"}. One that is not understood becomes bad_response.
    public static Reply Normalize(string raw)
    {
        var rep = new Reply();
        try
        {
            using (var d = JsonDocument.Parse(raw))
            {
                var r = d.RootElement;
                if (
                    r.ValueKind != JsonValueKind.Object
                    || !r.TryGetProperty("ok", out var okv)
                    || (okv.ValueKind != JsonValueKind.True && okv.ValueKind != JsonValueKind.False)
                )
                    return Bad("the window's answer is not a protocol reply");
                rep.Ok = okv.ValueKind == JsonValueKind.True;
                if (rep.Ok)
                    rep.Data = r.TryGetProperty("data", out var dv) ? dv.Clone() : Empty();
                else
                {
                    rep.Code =
                        r.TryGetProperty("error", out var ev) && ev.ValueKind == JsonValueKind.String && ev.GetString().Length > 0
                            ? Clean(ev.GetString(), 40)
                            : "internal";
                    string m =
                        r.TryGetProperty("message", out var mv) && mv.ValueKind == JsonValueKind.String ? mv.GetString()
                        : r.TryGetProperty("data", out var dm)
                        && dm.ValueKind == JsonValueKind.Object
                        && dm.TryGetProperty("message", out var m2)
                        && m2.ValueKind == JsonValueKind.String
                            ? m2.GetString()
                        : "";
                    rep.Message = rep.Code == "disabled" ? DisabledMessage : Clean(m, 500);
                }
            }
        }
        catch (JsonException)
        {
            return Bad("the window's answer is not JSON");
        }
        rep.Line = rep.Ok
            ? JsonSerializer.Serialize(
                new
                {
                    ok = true,
                    error = (string)null,
                    data = rep.Data,
                }
            )
            : JsonSerializer.Serialize(
                new
                {
                    ok = false,
                    error = rep.Code,
                    data = new { message = rep.Message },
                }
            );
        return rep.Line.Length > MaxJsonOut ? Bad("the window's answer is too large to print") : rep;
    }

    static Reply Bad(string why)
    {
        var r = new Reply
        {
            Ok = false,
            Code = "bad_response",
            Message = why + ": refused",
        };
        r.Line = JsonSerializer.Serialize(
            new
            {
                ok = false,
                error = r.Code,
                data = new { message = r.Message },
            }
        );
        return r;
    }

    static JsonElement Empty()
    {
        using (var d = JsonDocument.Parse("{}"))
            return d.RootElement.Clone();
    }

    // many messages of the window already begin with their code
    public static string Problem(string code, string message)
    {
        return "chilli-cli: " + ((message ?? "").StartsWith(code + ": ", StringComparison.Ordinal) ? message : code + ": " + message);
    }

    // Names and paths come from other programs: as one printable line of limited length they cannot steer the console.
    public static string Clean(string s, int max = MaxName)
    {
        if (s == null)
            return "";
        // Also shown as "?": characters that turn the direction of the text, "tag" characters, private ones, halves of characters.
        var sb = new StringBuilder(Math.Min(s.Length, max));
        foreach (var r in s.EnumerateRunes())
        {
            if (sb.Length >= max)
            {
                sb.Append('~');
                break;
            }
            var cat = Rune.GetUnicodeCategory(r);
            bool bad =
                cat == UnicodeCategory.Control
                || cat == UnicodeCategory.Format
                || cat == UnicodeCategory.PrivateUse
                || cat == UnicodeCategory.Surrogate
                || cat == UnicodeCategory.LineSeparator
                || cat == UnicodeCategory.ParagraphSeparator
                || r.Value == 0xFFFD
                || (r.Value >= 0xE0000 && r.Value <= 0xE007F);
            if (bad)
                sb.Append('?');
            else
                sb.Append(r.ToString());
        }
        return sb.ToString();
    }

    // in the host's answer to "list": is this session there? null = the answer is not a list
    public static bool? HostHas(string raw, int id)
    {
        try
        {
            using (var d = JsonDocument.Parse(raw))
            {
                var r = d.RootElement;
                if (
                    r.ValueKind != JsonValueKind.Object
                    || !r.TryGetProperty("ok", out var ok)
                    || ok.ValueKind != JsonValueKind.True
                    || !r.TryGetProperty("data", out var data)
                    || data.ValueKind != JsonValueKind.Array
                )
                    return null;
                foreach (var s in data.EnumerateArray())
                    if (
                        s.ValueKind == JsonValueKind.Object
                        && s.TryGetProperty("id", out var iv)
                        && iv.ValueKind == JsonValueKind.Number
                        && iv.TryGetInt32(out int sid)
                        && sid == id
                    )
                        return true;
                return false;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
