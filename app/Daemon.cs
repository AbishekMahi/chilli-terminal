using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The session host: it owns every shell and Claude process, so they keep running when the window is closed. The window attaches
// over a pipe, gets the recent output again, and goes away when it likes. chilli-cli has its own pipe: CliHost.cs.
sealed partial class SessionDaemon
{
    const int EmptyCheckMs = 2000,
        EmptyEndSeconds = 10,
        RetryMs = 200,
        MaxRefusedLogged = 200,
        ReplayBytes = 60000,
        NudgeMs = 60;

    readonly Dictionary<int, Session> sessions = new Dictionary<int, Session>(); // under its own lock
    readonly object gate = new object(); // one frame at a time to the window
    Stream client;
    volatile bool hasClient;
    DateTime idleSince = DateTime.UtcNow;

    // grows whenever the host does something: memory is only tidied after work (Program.cs)
    static long worked;
    public static long Worked
    {
        get { return Interlocked.Read(ref worked); }
    }

    public void Run()
    {
        new Thread(EndWhenEmpty) { IsBackground = true }.Start();
        StartCli();
        while (true)
            try
            {
                using (var pipe = Pipes.Server(Profile.DaemonPipe))
                {
                    pipe.WaitForConnection();
                    // Checked before a single frame is read: whoever is on this pipe can type into every session.
                    string why = WhyRefused(pipe);
                    if (why == null)
                        Serve(pipe);
                    else
                        LogRefused(why);
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("session host, window pipe", ex);
                Thread.Sleep(RetryMs);
            }
    }

    void EndWhenEmpty()
    {
        while (true)
        {
            Thread.Sleep(EmptyCheckMs);
            bool empty;
            lock (sessions)
                empty = sessions.Count == 0;
            if (empty && !hasClient && (DateTime.UtcNow - idleSince).TotalSeconds > EmptyEndSeconds)
                Environment.Exit(0);
        }
    }

    static string WhyRefused(System.IO.Pipes.NamedPipeServerStream pipe)
    {
        try
        {
            return PipeTrust.CheckWindowClient(PipeTrust.ReadClient(pipe), WindowsIdentity.GetCurrent().User);
        }
        catch (Exception ex)
        {
            return "could not check the connecting process: " + ex.GetType().Name;
        }
    }

    static int refusedLogged;

    static void LogRefused(string why)
    {
        if (Interlocked.Increment(ref refusedLogged) > MaxRefusedLogged)
            return;
        try
        {
            Directory.CreateDirectory(Profile.LocalDir);
            File.AppendAllText(
                Path.Combine(Profile.LocalDir, "window-pipe-refused.log"),
                DateTime.Now.ToString("s") + " refused a client of the window pipe: " + why + Environment.NewLine
            );
        }
        catch { }
        Thread.Sleep(RetryMs); // a program that tries again and again must not keep the host busy
    }

    // ---------------- to the window ----------------
    void Send(char type, int id, ReadOnlySpan<byte> payload)
    {
        var to = client;
        if (to == null)
            return;
        try
        {
            Frames.Write(to, gate, (byte)type, id, payload);
        }
        catch { } // the window is gone: Serve ends
    }

    void SendJson(char type, int id, object o)
    {
        Send(type, id, JsonSerializer.SerializeToUtf8Bytes(o));
    }

    // ---------------- from the window ----------------
    void Serve(Stream stream)
    {
        client = stream;
        hasClient = true;
        try
        {
            while (Frames.Read(stream, out byte type, out int id, out byte[] payload))
            {
                Interlocked.Increment(ref worked);
                try
                {
                    Handle((char)type, id, payload);
                }
                catch (Exception ex) // one bad frame, or a session that is just ending
                {
                    CrashLog.Write("session host, frame " + (char.IsAsciiLetter((char)type) ? (char)type : '?'), ex);
                }
            }
        }
        catch (IOException) { } // the window ended
        catch (Exception ex)
        {
            CrashLog.Write("session host, serving the window", ex);
        }
        finally
        {
            hasClient = false;
            client = null;
            idleSince = DateTime.UtcNow;
            DetachAll();
        }
    }

    // nobody reads the output any more: the programs run on, only the history is kept
    void DetachAll()
    {
        lock (sessions)
            foreach (var s in sessions.Values)
            {
                s.Attached = false;
                try
                {
                    s.Pty?.Ack((int)Math.Min(int.MaxValue, s.Pty.Inflight));
                }
                catch { }
            }
    }

    Session Get(int id)
    {
        lock (sessions)
            return sessions.TryGetValue(id, out var s) ? s : null;
    }

    static (int cols, int rows) SizeOf(byte[] payload)
    {
        var parts = Encoding.ASCII.GetString(payload).Split(',');
        return (int.Parse(parts[0]), int.Parse(parts[1]));
    }

    void Handle(char type, int id, byte[] payload)
    {
        if (type == 'L')
        {
            SendList();
            return;
        }
        if (type == 'N')
        {
            StartSession(id, JsonSerializer.Deserialize<JsonElement>(payload));
            return;
        }
        if (type == 'Q')
        {
            lock (sessions)
                EndAll();
            Environment.Exit(0);
        }
        var s = Get(id);
        if (s == null)
            return;
        switch (type)
        {
            case 'A':
                Attach(s, payload);
                break;
            case 'I':
                if (s.Alive)
                    s.WindowTyped(Encoding.UTF8.GetString(payload));
                break;
            case 'R':
                if (s.Alive)
                {
                    (s.Cols, s.Rows) = SizeOf(payload);
                    s.Pty.Resize(s.Cols, s.Rows);
                }
                break;
            case 'C': // so many characters have been drawn
                s.Pty?.Ack(int.Parse(Encoding.ASCII.GetString(payload)));
                break;
            case 'M':
                var changed = JsonSerializer.Deserialize<JsonElement>(payload);
                if (changed.TryGetProperty("cwd", out var cwd))
                    s.Cwd = cwd.GetString();
                if (changed.TryGetProperty("name", out var name))
                    s.Name = name.GetString();
                break;
            case 'K':
                lock (sessions)
                    sessions.Remove(id);
                s.Pty?.Dispose();
                break;
        }
    }

    void SendList()
    {
        var list = new List<object>();
        lock (sessions)
            foreach (var s in sessions.Values)
                list.Add(
                    new
                    {
                        id = s.Id,
                        kind = s.Kind,
                        cwd = s.Cwd,
                        name = s.Name,
                        pid = s.Pty != null ? s.Pty.ProcessId : 0,
                        alive = s.Alive,
                        code = s.ExitCode,
                        cols = s.Cols,
                        rows = s.Rows,
                        skip = s.Skip,
                        dirs = s.Dirs,
                        from_cli = s.FromCli,
                        inst = s.Inst,
                    }
                );
        SendJson('S', 0, list);
    }

    void StartSession(int id, JsonElement r)
    {
        var s = new Session
        {
            Id = id,
            Kind = r.GetProperty("kind").GetString(),
            Cwd = r.GetProperty("cwd").GetString(),
            Name = r.TryGetProperty("name", out var name) ? name.GetString() : "",
            Cols = r.GetProperty("cols").GetInt32(),
            Rows = r.GetProperty("rows").GetInt32(),
            Attached = true,
            Skip = Bool(r, "skip"),
        };
        if (r.TryGetProperty("dirs", out var dirs) && dirs.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>();
            foreach (var dir in dirs.EnumerateArray())
                if (dir.ValueKind == JsonValueKind.String && list.Count < ClaudeArgs.MaxDirs)
                    list.Add(dir.GetString());
            s.Dirs = list.ToArray();
        }
        try
        {
            string key = Str(r, "key");
            StartPty(s, r.GetProperty("cmd").GetString(), key);
            lock (sessions)
            {
                if (sessions.TryGetValue(id, out var old))
                    try
                    {
                        old.Pty?.Dispose();
                    }
                    catch { }
                sessions[id] = s;
            }
            SendJson(
                'N',
                id,
                new
                {
                    ok = true,
                    pid = s.Pty.ProcessId,
                    key = !string.IsNullOrEmpty(key),
                }
            );
        }
        catch (Exception ex)
        {
            SendJson('N', id, new { ok = false, error = ex.Message });
        }
    }

    // key: see SessionKeys.cs
    void StartPty(Session s, string command, string key = null)
    {
        var env = string.IsNullOrEmpty(key) ? null : new Dictionary<string, string> { [SessionKeys.Var] = key };
        s.Pty = new Pty(s.Id, command, s.Cwd, s.Cols, s.Rows, env);
        s.Pty.HasOutput += _ => OnOutput(s);
        s.Pty.Exited += (_, code) => OnExit(s, code);
        s.Pty.Start();
    }

    // the history first, then the window gets everything new
    void Attach(Session s, byte[] payload)
    {
        (int cols, int rows) = SizeOf(payload);
        lock (s.Out) // live output of this session waits until its history is through; other sessions run on
        {
            byte[] history;
            lock (s.Lock)
            {
                history = s.History.Copy();
                s.Attached = true;
                // what a page before this one did not confirm will never be confirmed, and reading must not wait for it
                s.Pty?.Ack((int)Math.Min(int.MaxValue, s.Pty.Inflight));
            }
            for (int at = 0; at < history.Length; )
            {
                int length = SessionHistory.PieceLength(history, at, ReplayBytes);
                Send('Y', s.Id, history.AsSpan(at, length));
                at += length;
            }
            Send('Z', s.Id, default);
        }
        s.Cols = cols;
        s.Rows = rows;
        if (s.Alive && s.Pty != null)
            Repaint(s);
    }

    // A program only draws its screen again when the size changes, so it changes for a moment. Not waited for: many sessions
    // attach one after the other when a window opens.
    static void Repaint(Session s)
    {
        s.Pty.Resize(Math.Max(2, s.Cols - 1), s.Rows);
        Task.Delay(NudgeMs).ContinueWith(_ => s.Pty.Resize(s.Cols, s.Rows), TaskScheduler.Default);
    }

    void EndAll()
    {
#if MAC
        var all = new List<Pty>();
        foreach (var s in sessions.Values)
            all.Add(s.Pty);
        Pty.EndNow(all);
#else
        foreach (var s in sessions.Values)
            s.Pty?.Dispose();
#endif
    }

    // ---------------- from the terminals (their reader threads) ----------------
    void OnOutput(Session s)
    {
        lock (s.Out)
        {
            string text = s.Pty.Take();
            if (text.Length == 0)
                return;
            Interlocked.Increment(ref worked);
            var buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(text.Length));
            try
            {
                var utf8 = buffer.AsSpan(0, Encoding.UTF8.GetBytes(text, buffer));
                s.AddOutput(utf8, text.Length, out bool attached);
                if (attached && hasClient)
                    Send('O', s.Id, utf8);
                else
                    s.Pty.Ack(text.Length);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    void OnExit(Session s, int code)
    {
        try
        {
            OnOutput(s);
        }
        catch { }
        lock (s.Out) // not in the middle of a replay
        {
            s.ExitCode = code;
            s.Alive = false;
            if (hasClient)
                SendJson('E', s.Id, new { code });
        }
        try
        {
            s.Pty.Dispose();
        }
        catch { }
    }
}
