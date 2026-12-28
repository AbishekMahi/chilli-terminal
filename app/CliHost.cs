using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

// chilli-cli in the session host. It has a pipe of its own next to the window's, so it never takes the window's place, never
// changes which sessions are attached and never confirms output. One JSON line comes in, one goes out, then the pipe closes:
//   {"op":"status"|"list"|"new"|"send"|"capture"|"wait"|"resize"|"kill", ...}  ->  {"ok":bool,"error":null|"code","data":...}
// Only this user may open the pipe, and nobody over the network. What is sent to a terminal must first pass the fence: the
// window confirms that the session is not asking anything (UiFence.cs). "new" starts a shell or Claude, never a command line,
// and only in an existing folder on a local drive.
sealed partial class SessionDaemon
{
    public const int CliMaxRequest = 256 * 1024,
        CliMaxSend = 64 * 1024,
        CliIdBase = 1000000; // also in MainForm.PvKeyed
    const int CliConnections = 4, // calls read or answered at once
        MaxWaits = 8, // "wait" calls running beside them
        CliReadMs = 10000,
        FenceMs = 500,
        FenceCols = 120, // at least: a narrow pane would break a question into pieces that are not recognised
        KillsPerMinute = 5,
        MaxMatch = 4096,
        MaxWaitSeconds = 3600,
        WaitStepMs = 150,
        MaxName = 256,
        MinAttachedCols = 80;

    int cliNext = CliIdBase; // number of the next session started here; under lock(sessions), never used twice
    readonly HashSet<int> cliReserved = new HashSet<int>(); // numbers whose session is just starting; under lock(sessions)
    readonly Queue<DateTime> kills = new Queue<DateTime>();
    int waiting; // "wait" calls running now
    static readonly DateTime started = DateTime.UtcNow;

    // ---------------- the pipe ----------------
    // The first instance must be the first of that name at all. If another program holds the name already, chilli-cli stays off
    // and the reason is in cli-pipe-error.txt.
    void StartCli()
    {
        string report = Path.Combine(Profile.LocalDir, "cli-pipe-error.txt");
        NamedPipeServerStream first;
        try
        {
            first = CliServer(true);
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Profile.LocalDir);
                File.WriteAllText(
                    report,
                    DateTime.Now.ToString("s")
                        + " the command-line pipe "
                        + Profile.CliPipe
                        + " is already taken by another process; chilli-cli is off for this session host. "
                        + ex.Message
                );
            }
            catch { }
            return;
        }
        try
        {
            File.Delete(report);
        }
        catch { }
        for (int i = 0; i < CliConnections; i++)
        {
            var ready = i == 0 ? first : null;
            new Thread(() => CliAcceptLoop(ready)) { IsBackground = true, Name = "cli-pipe" }.Start();
        }
    }

    static NamedPipeServerStream CliServer(bool firstInstance = false)
    {
        var rules = new PipeSecurity();
        rules.AddAccessRule(
            new PipeAccessRule(
                WindowsIdentity.GetCurrent().User,
                PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
                AccessControlType.Allow
            )
        );
        rules.AddAccessRule(
            new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Deny
            )
        );
        return NamedPipeServerStreamAcl.Create(
            Profile.CliPipe,
            PipeDirection.InOut,
            CliConnections + MaxWaits,
            PipeTransmissionMode.Byte,
            // asynchronous: while a "wait" runs, a read is pending that tells when the caller is gone
            PipeOptions.Asynchronous | (firstInstance ? PipeOptions.FirstPipeInstance : PipeOptions.None),
            0,
            0,
            rules
        );
    }

    void CliAcceptLoop(NamedPipeServerStream ready)
    {
        while (true)
            try
            {
                var pipe = ready ?? CliServer();
                ready = null;
                try
                {
                    pipe.WaitForConnection();
                }
                catch
                {
                    pipe.Dispose();
                    throw;
                }
                CliConnection(pipe);
            }
            catch
            {
                Thread.Sleep(RetryMs);
            }
    }

    // Reads one request and answers it, then closes the pipe. A "wait" can take an hour: it runs on a thread of its own, so
    // it never keeps the next call out, and only so many run at once.
    void CliConnection(NamedPipeServerStream pipe)
    {
        bool handedOver = false;
        try
        {
            string line = ReadLine(pipe, CliMaxRequest, CliReadMs);
            if (!IsWait(line))
                CliReply(pipe, CliAnswer(line, null));
            else if (Interlocked.Increment(ref waiting) > MaxWaits)
            {
                Interlocked.Decrement(ref waiting);
                CliReply(pipe, Err("busy", MaxWaits + " \"wait\" calls are running already: end one or try again later"));
            }
            else
            {
                new Thread(() =>
                {
                    try
                    {
                        using (pipe)
                            CliReply(pipe, CliAnswer(line, CallerGone(pipe)));
                    }
                    catch { } // the caller is gone
                    finally
                    {
                        Interlocked.Decrement(ref waiting);
                    }
                })
                {
                    IsBackground = true,
                    Name = "cli-wait",
                }.Start();
                handedOver = true;
            }
        }
        finally
        {
            if (!handedOver)
                pipe.Dispose();
        }
    }

    static void CliReply(NamedPipeServerStream pipe, string text)
    {
        var answer = Encoding.UTF8.GetBytes(text + "\n");
        pipe.Write(answer, 0, answer.Length);
        pipe.Flush();
        try
        {
            pipe.WaitForPipeDrain();
        }
        catch { } // it did not wait for the answer
    }

    static bool IsWait(string line)
    {
        try
        {
            var r = JsonSerializer.Deserialize<JsonElement>(line ?? "");
            return r.ValueKind == JsonValueKind.Object && Str(r, "op") == "wait";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // a caller sends nothing after its request, so a read that ends without data means that it has closed the pipe
    static Func<bool> CallerGone(Stream pipe)
    {
        var read = pipe.ReadAsync(new byte[1], 0, 1);
        return () => read.IsCompleted && (!read.IsCompletedSuccessfully || read.Result == 0);
    }

    static string ReadLine(Stream stream, int max, int timeoutMs)
    {
        var line = new MemoryStream();
        var part = new byte[4096];
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            var reading = stream.ReadAsync(part, 0, part.Length);
            if (!reading.Wait((int)Math.Max(1, end - Environment.TickCount64)))
                return null;
            int got = reading.Result;
            if (got <= 0)
                break;
            int lineEnd = Array.IndexOf(part, (byte)'\n', 0, got);
            line.Write(part, 0, lineEnd >= 0 ? lineEnd : got);
            if (line.Length > max)
                return null;
            if (lineEnd >= 0)
                return Encoding.UTF8.GetString(line.ToArray());
        }
        return line.Length > 0 ? Encoding.UTF8.GetString(line.ToArray()) : null;
    }

    string CliAnswer(string line, Func<bool> callerGone)
    {
        if (line == null)
            return Err("bad_request", "no request line (or longer than 256 KiB)");
        try
        {
            return CliHandle(line, callerGone);
        }
        catch (Exception ex)
        {
            return Err("bad_request", ex.Message);
        }
    }

    // ---------------- requests and answers ----------------
    static string Ok(object data)
    {
        return JsonSerializer.Serialize(
            new
            {
                ok = true,
                error = (string)null,
                data,
            }
        );
    }

    static string Err(string code, string message, object extra = null)
    {
        return JsonSerializer.Serialize(
            new
            {
                ok = false,
                error = code,
                data = new { message, extra },
            }
        );
    }

    static string Str(JsonElement r, string key)
    {
        return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    static int Int(JsonElement r, string key, int fallback)
    {
        return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : fallback;
    }

    static double Seconds(JsonElement r, string key, double fallback)
    {
        return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;
    }

    static bool Bool(JsonElement r, string key)
    {
        return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
    }

    string CliHandle(string line, Func<bool> callerGone)
    {
        Interlocked.Increment(ref worked);
        var r = JsonSerializer.Deserialize<JsonElement>(line);
        if (r.ValueKind != JsonValueKind.Object)
            return Err("bad_request", "request must be a JSON object");
        string op = Str(r, "op") ?? "";
        switch (op)
        {
            case "status":
                return CliStatus();
            case "list":
                return CliList();
            case "new":
                return CliNew(r);
        }
        int id = Int(r, "id", 0);
        var s = Get(id);
        if (s == null)
            return Err("no_such_session", "no session " + id + " (see chilli-cli list)");
        switch (op)
        {
            case "send":
                return CliSend(s, r);
            case "capture":
                return CliCapture(s, r);
            case "wait":
                return CliWait(s, r, callerGone);
            case "resize":
                return CliResize(s, r);
            case "kill":
                return CliKill(s);
        }
        return Err("bad_request", "unknown op: " + op);
    }

    string CliStatus()
    {
        int count;
        lock (sessions)
            count = sessions.Count;
        return Ok(
            new
            {
                profile = Profile.Name,
                pid = Environment.ProcessId,
                sessions = count,
                window_connected = hasClient,
                uptime_s = (int)(DateTime.UtcNow - started).TotalSeconds,
                protocol = 1,
            }
        );
    }

    string CliList()
    {
        List<Session> all;
        lock (sessions)
            all = new List<Session>(sessions.Values);
        all.Sort((a, b) => a.Id.CompareTo(b.Id));
        return Ok(all.ConvertAll(Info));
    }

    object Info(Session s)
    {
        lock (s.Lock)
            return new
            {
                id = s.Id,
                name = s.Name,
                cwd = s.Cwd,
                kind = s.Kind,
                alive = s.Alive,
                pid = s.Pty != null ? s.Pty.ProcessId : 0,
                cols = s.Cols,
                rows = s.Rows,
                exit_code = s.Alive ? (int?)null : s.ExitCode,
                window_attached = s.Attached && hasClient,
                from_cli = s.FromCli,
            };
    }

    // the terminal as text, worked out from the history; at least minCols wide
    static VtScreen ScreenOf(Session s, int minCols, out int cols, out int rows)
    {
        string history;
        lock (s.Lock)
        {
            history = s.History.Text();
            cols = s.Cols;
            rows = s.Rows;
        }
        var screen = new VtScreen(Math.Max(cols, minCols), rows);
        screen.Feed(history);
        return screen;
    }

    static string CliCapture(Session s, JsonElement r)
    {
        var screen = ScreenOf(s, 0, out int cols, out int rows);
        List<string> lines = Bool(r, "screen") ? screen.Screen() : screen.Lines();
        int want = Int(r, "lines", 0);
        if (want > 0 && lines.Count > want)
            lines = lines.GetRange(lines.Count - want, want);
        return Ok(
            new
            {
                id = s.Id,
                alive = s.Alive,
                cols,
                rows,
                lines,
            }
        );
    }

    // ---------------- send ----------------
    string CliSend(Session s, JsonElement r)
    {
        string text = Str(r, "text") ?? "";
        var all = new StringBuilder(text);
        int keyCount = 0;
        if (r.TryGetProperty("keys", out var keys) && keys.ValueKind == JsonValueKind.Array)
            foreach (var key in keys.EnumerateArray())
            {
                keyCount++;
                string name = key.ValueKind == JsonValueKind.String ? key.GetString() : "",
                    sequence = CliKeys.Seq(name);
                if (sequence == null)
                    return Err("bad_key", "unknown key name: " + UiFence.Short(name));
                all.Append(sequence);
            }
        if (Bool(r, "enter"))
            all.Append('\r');
        string input = all.ToString();
        if (input.Length == 0)
            return Err("bad_request", "nothing to send (text, --keys or --enter)");
        if (input.Contains('\0'))
            return Err("bad_request", "NUL characters are not sent");
        // at most one Enter, at the very end; no control characters in the text; limits on keys and text
        string problem = UiFence.CheckInput(text, keyCount, input, out string code);
        if (problem != null)
            return Err(code, problem);
        if (!s.Alive)
            return Err("session_exited", "the session has ended", new { exit_code = s.ExitCode });
        code = FencedWrite(s, input, out string why);
        return code != null ? Err(code, why) : Ok(new { id = s.Id, sent = input.Length });
    }

    // The only way from this pipe into a terminal. The window is asked right before every write, never from memory, and no
    // answer means no. The host adds its own checks against an answer that is out of date: output still arriving, a question on
    // its own copy of the screen, output that came while asking. One send at a time per session, and none while earlier input
    // is still queued, or before the session was seen idle after the last Enter. null = written, else the code of the error.
    static string FencedWrite(Session s, string input, out string why)
    {
        bool hasEnter = input.Contains('\r') || input.Contains('\n'),
            interrupt = input == "\x03";
        (long, DateTime, bool) Output()
        {
            bool busy = s.Pty.Inflight != 0 || s.Pty.HasPending;
            lock (s.Lock)
                return (s.OutTotal, s.LastOut, busy);
        }
        (string, string, bool?) AskWindow()
        {
            string code = UiFence.Ask(UiFence.PipeName(Profile.Name), s.Id, FenceMs, FenceMs, out string message, out bool? asksOrRuns);
            return (code, message, asksOrRuns);
        }
        return s.Guard.CliSend(
            () => s.Pty.WriteQueued,
            (UiFence.Prev previous, out string message) =>
                UiFence.HostGate(
                    Output,
                    () => ScreenOf(s, FenceCols, out _, out _).Screen(),
                    AskWindow,
                    () => previous,
                    interrupt,
                    () => DateTime.UtcNow,
                    out message
                ),
            s.OutTotalNow,
            hasEnter,
            interrupt,
            () => DateTime.UtcNow,
            () => s.Pty.Write(input),
            out why
        );
    }

    // ---------------- wait ----------------
    string CliWait(Session s, JsonElement r, Func<bool> callerGone)
    {
        string match = Str(r, "match");
        double idle = Seconds(r, "idle", 0),
            timeout = Seconds(r, "timeout", 30);
        if (string.IsNullOrEmpty(match) && idle <= 0)
            return Err("bad_request", "wait needs --match TEXT or --idle SECONDS");
        if (match != null && match.Length > MaxMatch)
            return Err("too_large", "match text is limited to 4096 characters");
        if (timeout <= 0 || timeout > MaxWaitSeconds)
            return Err("bad_request", "--timeout must be 1..3600 seconds");
        long from = Bool(r, "newOnly") ? s.OutTotalNow() : 0,
            searched = -1;
        var begin = DateTime.UtcNow;
        var end = begin.AddSeconds(timeout);
        string Met(string reason)
        {
            return Ok(
                new
                {
                    id = s.Id,
                    reason,
                    waited_s = Math.Round((DateTime.UtcNow - begin).TotalSeconds, 1),
                }
            );
        }
        while (true)
        {
            if (callerGone?.Invoke() == true)
                return Err("bad_request", "the caller is gone"); // nobody reads this; the place is free again
            bool alive = s.Alive && Get(s.Id) == s; // read first, so the last output of a session that ends is still searched
            if (!string.IsNullOrEmpty(match))
            {
                string text = NewText(s, from, ref searched);
                if (text != null && VtText.Strip(text).Contains(match, StringComparison.Ordinal))
                    return Met("match");
            }
            else
            {
                DateTime last;
                lock (s.Lock)
                    last = s.LastOut;
                if ((DateTime.UtcNow - (last > begin ? last : begin)).TotalSeconds >= idle)
                    return Met("idle");
            }
            if (!alive)
                return Err("session_exited", "the session ended before the wait was met", new { exit_code = s.ExitCode });
            if (DateTime.UtcNow >= end)
                return Err("timeout", "the wait was not met in time; the session is still running (capture it to see why)");
            Thread.Sleep(WaitStepMs);
        }
    }

    // The output after "from" that is still in the history; null = nothing was added since the last search.
    static string NewText(Session s, long from, ref long searched)
    {
        lock (s.Lock)
        {
            if (s.OutTotal == searched)
                return null;
            searched = s.OutTotal;
            string all = s.History.Text();
            long fresh = s.OutTotal - from;
            return from == 0 || fresh >= all.Length ? all : all.Substring(all.Length - (int)fresh);
        }
    }

    // ---------------- resize and kill ----------------
    string CliResize(Session s, JsonElement r)
    {
        int cols = Int(r, "cols", 0),
            rows = Int(r, "rows", 0);
        if (cols < 2 || cols > 1000 || rows < 1 || rows > 500)
            return Err("bad_request", "cols 2..1000, rows 1..500");
        if (!s.Alive)
            return Err("session_exited", "the session has ended");
        if (hasClient && cols < MinAttachedCols)
            return Err("bad_request", "while the Chilli window is open, resize needs at least 80 columns");
        if (s.Attached && hasClient)
            return Ok(
                new
                {
                    id = s.Id,
                    ignored = true,
                    reason = "the Chilli window owns this session's size",
                }
            );
        s.Cols = cols;
        s.Rows = rows;
        s.Pty.Resize(cols, rows);
        return Ok(
            new
            {
                id = s.Id,
                cols,
                rows,
            }
        );
    }

    bool KillAllowed()
    {
        lock (kills)
        {
            var now = DateTime.UtcNow;
            while (kills.Count > 0 && (now - kills.Peek()).TotalSeconds >= 60)
                kills.Dequeue();
            if (kills.Count >= KillsPerMinute)
                return false;
            kills.Enqueue(now);
            return true;
        }
    }

    string CliKill(Session s)
    {
        if (!KillAllowed())
            return Err("rate_limited", "at most " + KillsPerMinute + " kills per minute: wait and try again");
        lock (sessions)
            sessions.Remove(s.Id);
        try
        {
            s.Pty?.Dispose();
        }
        catch { }
        s.Alive = false;
        if (hasClient)
            SendJson('E', s.Id, new { code = -1, error = "ended by chilli-cli kill" });
        return Ok(new { id = s.Id, killed = true });
    }

    // ---------------- new ----------------
    // A text setting of this profile's config.json, null = not set. The host knows nothing of the window's settings.
    static string CfgValue(string path)
    {
        try
        {
            string file = Path.Combine(Profile.RoamingDir, "config.json");
            if (!File.Exists(file))
                return null;
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            using (var d = JsonDocument.Parse(File.ReadAllText(file), options))
            {
                var at = d.RootElement;
                foreach (string key in path.Split('.'))
                    if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(key, out at))
                        return null;
                return at.ValueKind == JsonValueKind.String ? at.GetString() : null;
            }
        }
        catch
        {
            return null;
        }
    }

    static string CliCommand(string sid)
    {
        string claude = null;
        if (sid != null)
        {
            string program = CfgValue("claude.command"),
                args = CfgValue("claude.args");
            claude =
                (string.IsNullOrWhiteSpace(program) ? "claude" : program)
                + (string.IsNullOrWhiteSpace(args) ? "" : " " + args)
                + " --session-id "
                + sid;
        }
#if MAC
        string style = PromptStyle.Chosen(CfgValue("prompt.style"));
        var env =
            style == PromptStyle.Off ? null : new System.Collections.Generic.Dictionary<string, string> { [PromptStyle.Variable] = style };
        return MacShell.Command(MacShell.Find(CfgValue("shell")), claude, env);
#else
        string shell = WinShell.Find(CfgValue("shell"));
        if (WinShell.IsPowerShell(shell))
        {
            string script = WinShell.PromptHook + PromptStyle.PowerShell(PromptStyle.Chosen(CfgValue("prompt.style")));
            return WinShell.PowerShell(shell, script + (claude != null ? "; " + AgentStart.GuardPs(claude) : ""));
        }
        string start = "\"" + shell + "\"";
        if (claude == null)
            return start;
        return WinShell.IsCmd(shell) ? start + " /k " + AgentStart.GuardCmd(claude) : start + " -c \"" + claude + "\"";
#endif
    }

    static bool HasControl(string text)
    {
        foreach (char c in text)
            if (char.IsControl(c) || c == '\u2028' || c == '\u2029')
                return true;
        return false;
    }

    // null = fine, and cwd is then a full path
    static string CheckCwd(ref string cwd)
    {
        if (cwd.Length == 0)
            cwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (HasControl(cwd) || !SafePath.IsLocalDrivePath(cwd))
            return "cwd must be a full path on a local drive (no \\\\server\\share, no device paths)";
        try
        {
            cwd = Path.GetFullPath(cwd);
        }
        catch
        {
            return "cwd is not a valid path";
        }
        return SafePath.IsLocalDrivePath(cwd) && Directory.Exists(cwd) ? null : "cwd does not exist: " + cwd;
    }

    // The number of a session that ended must never point at a new one, so none is used twice while this host runs.
    int ReserveId()
    {
        lock (sessions)
        {
            int id = Math.Max(CliIdBase, cliNext);
            foreach (int used in sessions.Keys)
                id = Math.Max(id, used + 1);
            foreach (int used in cliReserved)
                id = Math.Max(id, used + 1);
            cliReserved.Add(id);
            cliNext = id + 1;
            return id;
        }
    }

    string CliNew(JsonElement r)
    {
        string kind = Str(r, "kind") ?? "shell",
            name = Str(r, "name") ?? "",
            cwd = Str(r, "cwd") ?? "";
        if (kind != "shell" && kind != "claude")
            return Err("bad_request", "kind must be shell or claude");
        if (name.Length > MaxName || HasControl(name))
            return Err("bad_request", "name: at most 256 characters, no control characters");
        string problem = CheckCwd(ref cwd);
        if (problem != null)
            return Err("bad_cwd", problem);
        string sid = kind == "claude" ? Guid.NewGuid().ToString() : null,
            command = CliCommand(sid);
        int id = ReserveId();
        var s = new Session
        {
            Id = id,
            Kind = kind,
            Cwd = cwd,
            Name = name,
            Cols = Math.Clamp(Int(r, "cols", 120), 20, 500),
            Rows = Math.Clamp(Int(r, "rows", 30), 5, 300),
            FromCli = true,
        };
        try
        {
            StartPty(s, command);
            lock (sessions)
                sessions[id] = s;
        }
        catch (Exception ex)
        {
            return Err("start_failed", ex.Message);
        }
        finally
        {
            lock (sessions)
                cliReserved.Remove(id);
        }
        if (hasClient) // the window opens a tab for it
            SendJson(
                'W',
                id,
                new
                {
                    kind,
                    cwd,
                    name,
                    inst = s.Inst,
                    pid = s.Pty.ProcessId,
                }
            );
        return Ok(
            new
            {
                id,
                name,
                cwd,
                kind,
                alive = true,
                pid = s.Pty.ProcessId,
                cols = s.Cols,
                rows = s.Rows,
                session_id = sid,
            }
        );
    }
}

// the key names of chilli-cli send --keys, and what a terminal gets for them
static class CliKeys
{
    static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = "\r",
        ["return"] = "\r",
        ["tab"] = "\t",
        ["esc"] = "\x1b",
        ["escape"] = "\x1b",
        ["space"] = " ",
        ["backspace"] = "\x7f",
        ["bs"] = "\x7f",
        ["up"] = "\x1b[A",
        ["down"] = "\x1b[B",
        ["right"] = "\x1b[C",
        ["left"] = "\x1b[D",
        ["home"] = "\x1b[H",
        ["end"] = "\x1b[F",
        ["pgup"] = "\x1b[5~",
        ["pageup"] = "\x1b[5~",
        ["pgdn"] = "\x1b[6~",
        ["pagedown"] = "\x1b[6~",
        ["delete"] = "\x1b[3~",
        ["del"] = "\x1b[3~",
        ["insert"] = "\x1b[2~",
        ["shift-tab"] = "\x1b[Z",
    };

    public static string Seq(string name)
    {
        name = (name ?? "").Trim();
        if (Map.TryGetValue(name, out var s))
            return s;
        var m = Regex.Match(name, "^ctrl[-+]([a-z\\[\\]\\\\])$", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            char c = char.ToLowerInvariant(m.Groups[1].Value[0]);
            return c >= 'a' && c <= 'z' ? ((char)(c - 'a' + 1)).ToString()
                : c == '[' ? "\x1b"
                : c == '\\' ? "\x1c"
                : "\x1d";
        }
        return null;
    }
}
