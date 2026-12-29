using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

// chilli-cli: uses the sessions and the window of Chilli from a console or a script (docs/CLI.md).
// Exit codes: 0 ok, 1 error, 2 timeout (wait). With --json one line: {"ok":bool,"error":null|"code","data":...}
static partial class Cli
{
    const string Usage =
        @"chilli-cli - control sessions in the running Chilli Terminal session host (docs\CLI.md)

  chilli-cli guide    [TOPIC or WORDS]             how to use Chilli: every feature, shortcut and setting
  chilli-cli status   [--json]                     host profile, pid, number of sessions
  chilli-cli system   [--json]                     processor, memory, disks, battery and what each session uses
  chilli-cli info     [--name]                     a card about this computer (--name adds user and computer name)
  chilli-cli list     [--json]                     sessions: id, name, kind, cwd, alive, pid, size, exit code
  chilli-cli new      [--kind shell|claude] [--cwd DIR] [--name NAME] [--cols N --rows N] [--json]
  chilli-cli send     ID [TEXT] [--keys k1,k2] [--enter] [--json]
                     keys: enter tab esc space backspace up down left right home end pgup pgdn delete insert
                           shift-tab ctrl-a .. ctrl-z (ctrl-c interrupts)
  chilli-cli wait     ID (--match TEXT | --idle SECONDS) [--timeout SECONDS] [--new-only] [--json]
  chilli-cli capture  ID [--lines N] [--screen] [--json]
  chilli-cli resize   ID COLS ROWS [--json]
  chilli-cli kill     ID [--json]
  chilli-cli ui ...                                see and control the Chilli window (chilli-cli ui help, docs\CLI-UI.md)
  chilli-cli preview ...                           open, read and use a web page of this PC (chilli-cli preview help)
  chilli-cli keys ...                              use saved API keys without seeing them (chilli-cli keys help)

Exit codes: 0 ok, 1 error (no_daemon, host_too_old, no_such_session, session_exited, bad_cwd ...), 2 timeout,
3 refused (send is fenced: session_asking, fence_unavailable; ui: disabled, refused, rate_limited, window_busy).
send is refused while the session waits on a permission prompt: answer it yourself in the window (no override).
The profile comes from CHILLI_PROFILE (same as the app). The CLI never starts Chilli: open Chilli first.";

    const int HostConnectMs = 5000,
        HostReplyMs = 15000,
        WindowConnectMs = 3000,
        AnswerMs = 9000, // the window may look twice for Claude's record of the question
        WaitExtraSeconds = 5,
        MaxHostReply = 64 * 1024 * 1024,
        SettleSeconds = 5,
        SettleStepMs = 300;

    static bool json;

    internal static int Main(string[] argv)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        var a = new List<string>(argv);
        json = TakeJson(a);
        if (Profile.Invalid)
            return Fail("bad_profile", "CHILLI_PROFILE must be 1-16 letters or digits");
        if (a.Count == 0 || a[0] == "help" || a[0] == "--help" || a[0] == "-h" || a[0] == "api")
        {
            Console.WriteLine(Usage);
            return a.Count == 0 ? 1 : 0;
        }
        string cmd = a[0];
        a.RemoveAt(0);
        if (cmd == "guide")
            return ShowGuide(string.Join(" ", a));
        if (cmd == "ui")
            return Ui(a);
        if (cmd == "preview")
            return Preview(a);
        if (cmd == "keys")
            return Keys(a);
        if (cmd == "system")
            return ShowSystem(a);
        if (cmd == "info")
            return ShowInfo(a);
        try
        {
            var request = Request(cmd, a);
            // "send" is the only command that types into a session
            int refused = cmd == "send" ? Fence((int)request["id"]) : -1;
            return refused >= 0 ? refused : Ask(cmd, request);
        }
        catch (Refused ex)
        {
            return Fail(ex.Code, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return Fail("bad_request", ex.Message);
        }
    }

    // what comes after "--" belongs to the program that "keys run" starts
    static bool TakeJson(List<string> a)
    {
        int at = a.IndexOf("--json"),
            end = a.IndexOf("--");
        if (at < 0 || a.Count > 0 && a[0] == "keys" && end >= 0 && end < at)
            return false;
        a.RemoveAt(at);
        return true;
    }

    sealed class Refused : Exception
    {
        public readonly string Code;

        public Refused(string code, string message)
            : base(message)
        {
            Code = code;
        }
    }

    static int ShowGuide(string words)
    {
        string text = Guide.Answer(Guide.Load(), words);
        if (text == null)
            return Fail("internal", "the guide is missing from this build");
        Console.WriteLine(
            json
                ? JsonSerializer.Serialize(
                    new
                    {
                        ok = true,
                        error = (string)null,
                        data = text,
                    }
                )
                : text
        );
        return 0;
    }

    // the request to the session host; ArgumentException or Refused = wrong use
    static Dictionary<string, object> Request(string cmd, List<string> a)
    {
        var req = new Dictionary<string, object> { ["op"] = cmd };
        switch (cmd)
        {
            case "status":
            case "list":
                break;
            case "new":
                New(req, a);
                break;
            case "send":
            {
                string keys = Opt(a, "--keys");
                bool enter = a.Remove("--enter");
                req["id"] = Id(a);
                if (a.Count > 1)
                    throw new ArgumentException("send takes one TEXT argument (quote it)");
                if (a.Count == 1)
                    req["text"] = a[0];
                if (keys != null)
                    req["keys"] = keys.Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (enter)
                    req["enter"] = true;
                return req;
            }
            case "wait":
            {
                string match = Opt(a, "--match"),
                    idle = Opt(a, "--idle"),
                    timeout = Opt(a, "--timeout");
                bool newOnly = a.Remove("--new-only");
                req["id"] = Id(a);
                if (match != null)
                    req["match"] = match;
                if (idle != null)
                    req["idle"] = Dbl(idle, "--idle");
                req["timeout"] = timeout != null ? Dbl(timeout, "--timeout") : 30.0;
                if (newOnly)
                    req["newOnly"] = true;
                break;
            }
            case "capture":
            {
                string lines = Opt(a, "--lines");
                bool screen = a.Remove("--screen");
                req["id"] = Id(a);
                if (lines != null)
                    req["lines"] = Num(lines, "--lines");
                if (screen)
                    req["screen"] = true;
                break;
            }
            case "resize":
                req["id"] = Id(a);
                if (a.Count != 2)
                    throw new ArgumentException("resize ID COLS ROWS");
                req["cols"] = Num(a[0], "COLS");
                req["rows"] = Num(a[1], "ROWS");
                return req;
            case "kill":
                req["id"] = Id(a);
                break;
            default:
                throw new ArgumentException("unknown command: " + cmd + " (chilli-cli help)");
        }
        if (a.Count > 0)
            throw new ArgumentException("unexpected argument: " + a[0]);
        return req;
    }

    static void New(Dictionary<string, object> req, List<string> a)
    {
        string kind = Opt(a, "--kind") ?? "shell",
            cwd = Opt(a, "--cwd"),
            name = Opt(a, "--name"),
            cols = Opt(a, "--cols"),
            rows = Opt(a, "--rows");
        if (kind != "shell" && kind != "claude")
            throw new ArgumentException("--kind must be shell or claude");
        if (cwd != null)
        {
            if (cwd.StartsWith(@"\\", StringComparison.Ordinal) || cwd.StartsWith("//", StringComparison.Ordinal))
                throw new Refused("bad_cwd", "network (UNC) and device paths are refused");
            cwd = Path.GetFullPath(cwd);
            if (!SafePath.IsLocalDrivePath(cwd))
                throw new Refused("bad_cwd", "cwd must be on a local drive");
            if (!Directory.Exists(cwd))
                throw new Refused("bad_cwd", "folder does not exist: " + cwd);
            req["cwd"] = cwd;
        }
        req["kind"] = kind;
        if (name != null)
            req["name"] = name;
        if (cols != null)
            req["cols"] = Num(cols, "--cols");
        if (rows != null)
            req["rows"] = Num(rows, "--rows");
    }

    static int Ask(string cmd, Dictionary<string, object> request)
    {
        string line = JsonSerializer.Serialize(request);
        double wait = cmd == "wait" ? (double)request["timeout"] : 0;
        string answer = Call(line, (int)(wait * 1000) + HostReplyMs, out string code, out string message);
        if (cmd == "send")
        {
            // Nothing is typed while the session still prints. Every try is checked again in full by the host.
            var until = DateTime.UtcNow.AddSeconds(SettleSeconds);
            while (answer != null && IsStillChanging(answer) && DateTime.UtcNow < until)
            {
                Thread.Sleep(SettleStepMs);
                answer = Call(line, HostReplyMs, out code, out message);
            }
        }
        return answer == null ? Fail(code, message) : Print(cmd, answer);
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
        if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
            throw new ArgumentException(what + " must be a whole number");
        return n;
    }

    static double Dbl(string s, string what)
    {
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || n < 0)
            throw new ArgumentException(what + " must be a number of seconds");
        return n;
    }

    static int Id(List<string> a)
    {
        if (a.Count == 0)
            throw new ArgumentException("session ID missing (chilli-cli list)");
        int id = Num(a[0], "ID");
        a.RemoveAt(0);
        return id;
    }

    static string Suffix
    {
        get { return Profile.Name.Length == 0 ? "" : "." + Profile.Name; }
    }
    static string ForProfile
    {
        get { return Profile.Name.Length > 0 ? " for profile '" + Profile.Name + "'" : ""; }
    }

    // one request to the session host; null = err and errMsg say why
    static string Call(string request, int timeoutMs, out string err, out string errMsg)
    {
        err = null;
        errMsg = null;
        string s = PipeCall.Exchange(
            Profile.CliPipe,
            request,
            HostConnectMs,
            timeoutMs,
            MaxHostReply,
            false,
            out var why,
            out string detail
        );
        switch (why)
        {
            case PipeCall.Fail.None:
                return s;
            case PipeCall.Fail.Missing:
                if (PipeCall.Exists(Os.Pipe("Chilli.daemon" + Suffix)))
                {
                    err = "host_too_old";
                    errMsg =
                        "the running session host is older than 1.3.0 and has no command-line pipe: update to Chilli and restart its sessions";
                }
                else
                {
                    err = "no_daemon";
                    errMsg = "no Chilli session host is running" + ForProfile + ": open Chilli first";
                }
                break;
            case PipeCall.Fail.Busy:
                err = "host_busy";
                errMsg = "the session host is busy with other command-line requests: try again shortly";
                break;
            case PipeCall.Fail.NotMine:
            case PipeCall.Fail.Untrusted:
                err = "untrusted_host";
                errMsg =
                    UiCli.Clean(detail, 500)
                    + ": refused. If that is an older copy of your own Chilli, click \"Finish update\" in the Chilli window.";
                break;
            case PipeCall.Fail.Io:
                err = "no_daemon";
                errMsg = detail;
                break;
            case PipeCall.Fail.Timeout:
                err = "no_response";
                errMsg = "the session host did not answer";
                break;
            default:
                err = "no_response";
                errMsg = "empty answer from the session host";
                break;
        }
        return null;
    }

    // one request to the window, one line at most MaxReply long
    static string WindowCall(object request, out string err, out string errMsg, int replyMs = UiCli.ReplyMs)
    {
        return PipeAsk(UiCli.PipeName(Profile.Name), request, out err, out errMsg, replyMs, UiCli.MaxReply);
    }

    static string PipeAsk(string pipe, object request, out string err, out string errMsg, int replyMs, int maxReply)
    {
        err = null;
        errMsg = null;
        string s = PipeCall.Exchange(
            pipe,
            JsonSerializer.Serialize(request),
            WindowConnectMs,
            replyMs,
            maxReply,
            true,
            out var why,
            out string detail
        );
        switch (why)
        {
            case PipeCall.Fail.None:
                return s;
            case PipeCall.Fail.Missing:
            case PipeCall.Fail.Io:
                err = "no_window";
                errMsg = "the Chilli window is not running" + ForProfile + " (or it is older than 1.4.0): open Chilli";
                break;
            case PipeCall.Fail.NotMine:
            case PipeCall.Fail.Untrusted:
                err = "untrusted_window";
                errMsg = UiCli.Clean(detail, 500) + ": refused";
                break;
            case PipeCall.Fail.Busy:
                err = "timeout";
                errMsg =
                    "the Chilli window is not taking requests. The agent switches are not the cause (they answer \"disabled\"). Try once more in a few seconds; if it stays so, closing and reopening the window helps, and the sessions keep running";
                break;
            case PipeCall.Fail.Timeout:
                err = "timeout";
                errMsg = "the Chilli window did not answer within " + replyMs / 1000 + " s";
                break;
            case PipeCall.Fail.TooLarge:
                err = "bad_response";
                errMsg = "the window's answer is larger than " + maxReply / 1024 + " KB: refused";
                break;
            default:
                err = "bad_response";
                errMsg = "empty answer from the Chilli window";
                break;
        }
        return null;
    }

    // Never prints the bytes the window sent: the answer is read and written again.
    static int Ui(List<string> a)
    {
        Dictionary<string, object> req;
        string sub;
        try
        {
            req = UiCli.Parse(a, out sub);
        }
        catch (ArgumentException ex)
        {
            return Fail("bad_request", ex.Message);
        }
        if (req == null)
        {
            Console.WriteLine(UiCli.Usage);
            return a.Count == 0 ? 1 : 0;
        }
        // The window refuses a session that types into itself or answers its own questions. It finds out who asks by itself too;
        // this number can only make it refuse more.
        if (
            UiCli.IsDrive(sub)
            && int.TryParse(
                Environment.GetEnvironmentVariable("CHILLI_SESSION_ID"),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int me
            )
            && me > 0
        )
            req["from"] = me;
        int replyMs =
            sub == "wait" || sub == "watch" ? ((req.TryGetValue("timeout", out var tv) && tv is int ti ? ti : 60) + WaitExtraSeconds) * 1000
            : sub == "answer" ? AnswerMs
            : UiCli.ReplyMs;
        string resp = WindowCall(req, out string err, out string msg, replyMs);
        if (resp == null)
            return Fail(err, msg);
        var r = UiCli.Normalize(resp);
        if (!r.Ok)
            return Fail(r.Code, r.Message);
        if (json)
            Console.WriteLine(r.Line);
        else
            Console.WriteLine(UiCli.Human(sub, r.Data));
        if (
            sub == "wait"
            && r.Data.ValueKind == JsonValueKind.Object
            && r.Data.TryGetProperty("timedOut", out var to)
            && to.ValueKind == JsonValueKind.True
        )
            return 2;
        return 0;
    }

    static int Preview(List<string> a)
    {
        Dictionary<string, object> request;
        string sub,
            save;
        try
        {
            if (a.Count > 0 && a[0] == "run")
                return PreviewSteps(a);
            save = PreviewCli.TakeOut(a);
            request = PreviewCli.Parse(a, out sub);
        }
        catch (ArgumentException ex)
        {
            return Fail("bad_request", ex.Message);
        }
        if (request == null)
        {
            Console.WriteLine(PreviewCli.Usage);
            if (Os.Mac)
                Console.WriteLine(PreviewCli.NotOnMac);
            return a.Count == 0 ? 1 : 0;
        }
        // The window finds out by itself who asks. This helps when it cannot, so that a call never lands in another session.
        if (
            !request.ContainsKey("session")
            && int.TryParse(
                Environment.GetEnvironmentVariable("CHILLI_SESSION_ID"),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int me
            )
            && me > 0
        )
            request["session"] = me;
        string key = Environment.GetEnvironmentVariable("CHILLI_SESSION_KEY");
        if (!string.IsNullOrEmpty(key))
            request["sessionKey"] = key; // shows where this program was started when the window cannot find it out
        string pipe = Os.Pipe("Chilli.preview" + Suffix),
            answer = PipeAsk(pipe, request, out string code, out string message, PreviewCli.ReplyMs, PreviewCli.MaxReply);
        if (answer == null)
            return Fail(code, message);
        PreviewCli.Read(answer, out var data, out code, out message);
        var until = DateTime.UtcNow.AddSeconds(PreviewCli.HandoverSeconds);
        while (sub == "handover" && code == null && data.TryGetProperty("waiting", out var waits) && waits.ValueKind == JsonValueKind.True)
        {
            if (DateTime.UtcNow >= until)
                return Fail(
                    "timeout",
                    "the user is not done yet. Wait on: chilli-cli preview handover --wait. Or give up, which closes the pages: chilli-cli preview handover --end"
                );
            request.Remove("text");
            request["wait"] = true;
            Thread.Sleep(1500);
            answer = PipeAsk(pipe, request, out code, out message, PreviewCli.ReplyMs, PreviewCli.MaxReply);
            if (answer == null)
                return Fail(code, message);
            PreviewCli.Read(answer, out data, out code, out message);
        }
        // the user is asked about something that counts: the same call again until they have decided
        for (until = DateTime.UtcNow.AddSeconds(PreviewCli.HandoverSeconds); code == "confirm" && DateTime.UtcNow < until; )
        {
            Thread.Sleep(1500);
            answer = PipeAsk(pipe, request, out code, out message, PreviewCli.ReplyMs, PreviewCli.MaxReply);
            if (answer == null)
                return Fail(code, message);
            PreviewCli.Read(answer, out data, out code, out message);
        }
        if (code != null)
        {
            if (code == "dialog" && data.TryGetProperty("dialog", out var asks) && asks.ValueKind == JsonValueKind.Object)
                message += " (it says: " + UiCli.Clean(asks.GetProperty("message").ToString(), 500) + ")";
            return Fail(code, message);
        }
        if (save != null)
            try
            {
                PreviewCli.Save(sub, data, save);
                if (!json)
                {
                    Console.WriteLine(Path.GetFullPath(save));
                    // beside the path, so that a script still reads the path alone
                    if (data.TryGetProperty("note", out var note) && note.ValueKind == JsonValueKind.String)
                        Console.Error.WriteLine("note: " + UiCli.Clean(note.GetString(), 500));
                    return 0;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return Fail("not_saved", ex.Message);
            }
        Console.WriteLine(
            json
                ? JsonSerializer.Serialize(
                    new
                    {
                        ok = true,
                        error = (string)null,
                        data,
                    }
                )
                : PreviewCli.Human(sub, data)
        );
        return 0;
    }

    static int PreviewSteps(List<string> a)
    {
        string session = PreviewCli.TakeSession(a);
        if (a.Count != 2)
            throw new ArgumentException("run FILE");
        List<List<string>> steps;
        try
        {
            steps = PreviewCli.Steps(File.ReadAllText(a[1]));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return Fail("bad_request", ex.Message);
        }
        for (int i = 0; i < steps.Count; i++)
        {
            string said = steps[i][0];
            if (session != null && !steps[i].Contains("--session"))
                steps[i].AddRange(new[] { "--session", session });
            int code = Preview(steps[i]);
            if (code != 0)
            {
                Console.Error.WriteLine("stopped at step " + (i + 1) + " of " + steps.Count + " (" + said + ")");
                return code;
            }
        }
        return 0;
    }

    // Asked before a "send", only for a clear answer: the session host asks the same again right before it types, and that is the
    // guard. No option skips it. -1 = may type, else the exit code, and the reason was printed.
    static int Fence(int id)
    {
        string list = Call("{\"op\":\"list\"}", HostReplyMs, out string err, out string msg);
        if (list == null)
            return Fail(err, msg);
        if (UiCli.HostHas(list, id) == false)
            return Fail("no_such_session", "no session " + id + " (chilli-cli list)");
        string code = UiFence.Ask(UiCli.PipeName(Profile.Name), id, WindowConnectMs, UiCli.ReplyMs, out string message);
        return code == null ? -1 : Fail(code, message);
    }

    static bool IsStillChanging(string resp)
    {
        try
        {
            using (var d = JsonDocument.Parse(resp))
            {
                var r = d.RootElement;
                return r.TryGetProperty("error", out var e)
                    && e.ValueKind == JsonValueKind.String
                    && e.GetString() == "fence_unavailable"
                    && r.TryGetProperty("data", out var dt)
                    && dt.ValueKind == JsonValueKind.Object
                    && dt.TryGetProperty("message", out var m)
                    && m.ValueKind == JsonValueKind.String
                    && (m.GetString() == UiFence.Changing || m.GetString() == UiFence.Pending || m.GetString() == UiFence.WindowTyping);
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    static int Fail(string code, string message)
    {
        if (json)
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        ok = false,
                        error = code,
                        data = new { message },
                    }
                )
            );
        else
            Console.Error.WriteLine(UiCli.Problem(code, message));
        return UiCli.ExitFor(code);
    }

    static int Print(string cmd, string resp)
    {
        using (var d = JsonDocument.Parse(resp))
        {
            var r = d.RootElement;
            bool ok = r.GetProperty("ok").GetBoolean();
            string code = ok ? null : r.GetProperty("error").GetString();
            if (json)
                Console.WriteLine(resp);
            else if (!ok)
                Console.Error.WriteLine(
                    UiCli.Problem(
                        UiCli.Clean(code, 40),
                        r.GetProperty("data").TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                            ? UiCli.Clean(m.GetString(), 1000)
                            : ""
                    )
                );
            else
                Human(cmd, r.GetProperty("data"));
            return UiCli.ExitFor(code);
        }
    }

    static void Human(string cmd, JsonElement d)
    {
        switch (cmd)
        {
            case "list":
                Console.WriteLine("ID        KIND    ALIVE  SIZE      NAME / FOLDER");
                foreach (var s in d.EnumerateArray())
                    Console.WriteLine(
                        string.Format(
                            "{0,-9} {1,-7} {2,-6} {3,-9} {4}",
                            s.GetProperty("id").GetInt32(),
                            s.GetProperty("kind").GetString(),
                            s.GetProperty("alive").GetBoolean() ? "yes" : "no",
                            s.GetProperty("cols").GetInt32() + "x" + s.GetProperty("rows").GetInt32(),
                            (s.GetProperty("name").GetString() is string n && n.Length > 0 ? n + "  " : "")
                                + s.GetProperty("cwd").GetString()
                        )
                    );
                break;
            case "capture":
                foreach (var l in d.GetProperty("lines").EnumerateArray())
                    Console.WriteLine(l.GetString());
                break;
            case "new":
                Console.WriteLine(d.GetProperty("id").GetInt32());
                break;
            case "wait":
                Console.WriteLine(d.GetProperty("reason").GetString());
                break;
            default:
                Console.WriteLine(d.ToString());
                break;
        }
    }
}
