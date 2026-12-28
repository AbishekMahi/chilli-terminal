using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// "My machines" without window code: the keys, the ssh programs, the questions that ssh asks, and the terminal sessions.
// The window part is app/MachinesHost.cs, the design is in docs/MACHINES-DESIGN.txt.

sealed class MachineError : Exception
{
    public readonly string Kind;

    public MachineError(string kind, string text)
        : base(text)
    {
        Kind = kind;
    }
}

// Chilli.exe started by ssh (SSH_ASKPASS) to ask one question. It passes the question to the window that started that ssh
// and prints the answer. When anything is wrong it prints nothing.
static class MachineAsk
{
    public const string Var = "CHILLI_ASK";
    internal const int MaxLine = 8192;
    const int ConnectMs = 3000,
        AnswerMs = 200000,
        MaxPrompt = 2000;

    public static bool Wanted(string[] args)
    {
        return args.Length == 1 && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Var));
    }

    public static int Run(string prompt)
    {
        try
        {
            var p = Environment.GetEnvironmentVariable(Var).Split('|');
            if (p.Length != 2 || !Regex.IsMatch(p[0], @"^Chilli\.ask\.[0-9a-f]{32}\z"))
                return 1;
            using (
                var c = new NamedPipeClientStream(
                    ".",
                    Os.Pipe(p[0]),
                    PipeDirection.InOut,
                    PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous
                )
            )
            {
                c.Connect(ConnectMs);
                if (PipeTrust.Check(PipeTrust.Read(c), WindowsIdentity.GetCurrent().User, Environment.ProcessPath) != null)
                    return 1;
                var b = Encoding.UTF8.GetBytes(
                    JsonSerializer.Serialize(
                        new { token = p[1], prompt = prompt.Length > MaxPrompt ? prompt.Substring(0, MaxPrompt) : prompt }
                    ) + "\n"
                );
                c.Write(b, 0, b.Length);
                c.Flush();
                string line = UiAgentCore.ReadLine(c, MaxLine, AnswerMs, out _);
                if (line == null)
                    return 1;
                using (var d = JsonDocument.Parse(line))
                {
                    if (!d.RootElement.TryGetProperty("answer", out var a) || a.ValueKind != JsonValueKind.String)
                        return 1;
                    var o = new UTF8Encoding(false).GetBytes(a.GetString() + "\n");
                    using (var s = Console.OpenStandardOutput())
                        s.Write(o, 0, o.Length);
                    return 0;
                }
            }
        }
        catch
        {
            return 1;
        }
    }
}

sealed class MachineHub : IDisposable
{
    const int MaxMachines = 100,
        MaxSessions = 50,
        MaxRunning = 50, // tmux sessions listed for one machine
        MaxOutput = 64 * 1024, // characters or bytes kept of what a program prints
        MaxQuestions = 8, // for each started program
        IdleCheckMs = 60000,
        KeyMs = 60000,
        KeyTestMs = 20000,
        CommandMs = 60000,
        LoginMs = 180000, // a command that may first ask the user something
        FilesMs = 200000,
        AnswerMs = 170000,
        ExitMs = 1500,
        SecretHours = 12,
        TicketMinutes = 10;

    // What the user is asked. Kind: host (trust this fingerprint?), key (passphrase of Chilli's key), other (text from ssh).
    public sealed class Question
    {
        public int Rid;
        public Machine M;
        public string Kind,
            Fingerprint,
            KeyType,
            Text;
        public bool Retry;
    }

    readonly string exe,
        listPath,
        root;
    readonly string sshDir;
    public string ConfigFile; // tests only: an ssh config for machines with an alias
    public Action<Question> Ask = q => { }; // the answer comes back through Answer
    public Action<int> AskGone = rid => { }; // ssh ended or took too long
    public Action Changed = () => { };
    readonly object g = new object();
    List<Machine> list = new List<Machine>();
    volatile bool closed;

    public MachineHub(string appExe, string listFile, string keyRoot, string opensshDir = null)
    {
        exe = appExe;
        listPath = listFile;
        root = keyRoot;
        sshDir = opensshDir ?? FindSsh();
        list = Machine.Parse(SafeFile.ReadValid(listPath, SafeFile.IsJsonArray));
        idle = new Timer(
            _ =>
            {
                try
                {
                    IdleCheck();
                }
                catch { }
            },
            null,
            IdleCheckMs,
            IdleCheckMs
        );
    }

    // Only the copy of the system or the one in Program Files, never one from PATH or the current folder. 8.4 is needed for
    // SSH_ASKPASS_REQUIRE.
    static string FindSsh()
    {
        if (Os.Mac)
            return File.Exists("/usr/bin/ssh") && File.Exists("/usr/bin/ssh-keygen") ? "/usr/bin" : null;
        foreach (
            var d in new[]
            {
                Path.Combine(Environment.SystemDirectory, "OpenSSH"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenSSH"),
            }
        )
            try
            {
                if (File.Exists(Path.Combine(d, "ssh.exe")) && File.Exists(Path.Combine(d, "ssh-keygen.exe")))
                {
                    var v = FileVersionInfo.GetVersionInfo(Path.Combine(d, "ssh.exe"));
                    if (v.FileMajorPart > 8 || v.FileMajorPart == 8 && v.FileMinorPart >= 4)
                        return d;
                }
            }
            catch { }
        return null;
    }

    public string Missing
    {
        get
        {
            return sshDir != null
                ? null
                : Os.Say(
                    "Windows' SSH client (8.4 or newer) was not found. Add it in Windows Settings > System > Optional features > OpenSSH Client, or run Windows Update.",
                    "The SSH client of macOS (/usr/bin/ssh) was not found."
                );
        }
    }

    string Tool(string n)
    {
        if (sshDir == null)
            throw new MachineError("ssh", Missing);
        return Path.Combine(sshDir, Os.Shown(n));
    }

    // ---- The list ----

    public List<Machine> All()
    {
        lock (g)
            return list.ToList();
    }

    public Machine Get(string id)
    {
        lock (g)
            return list.FirstOrDefault(m => m.id == id);
    }

    void SaveList()
    {
        lock (g)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(listPath));
            SafeFile.WriteAtomic(listPath, JsonSerializer.Serialize(list));
        }
        Changed();
    }

    string Dir(string id)
    {
        if (!Machine.ValidId(id))
            throw new ArgumentException("id");
        return Path.Combine(root, id);
    }

    public string KeyFile(string id)
    {
        return Path.Combine(Dir(id), "key");
    }

    string Known(string id)
    {
        return Path.Combine(Dir(id), "known_hosts");
    }

    public string Pub(string id)
    {
        try
        {
            string p = File.ReadAllText(KeyFile(id) + ".pub").Trim();
            return MachineSetup.ValidPub(p) ? p : null;
        }
        catch
        {
            return null;
        }
    }

    public bool HasKey(string id)
    {
        return File.Exists(KeyFile(id)) && Pub(id) != null;
    }

    public string Add(Machine m)
    {
        m.id = Machine.NewId();
        m.tmux = "";
        m.system = "";
        string why = m.Problem();
        if (why != null)
            return why;
        lock (g)
        {
            if (list.Count >= MaxMachines)
                return "At most 100 machines.";
            list.Add(m);
        }
        Directory.CreateDirectory(Dir(m.id));
        SaveList();
        return null;
    }

    public string Rename(string id, string name)
    {
        var m = Get(id);
        name = TextClean.Clean(name, 60).Trim();
        if (m == null || name.Length == 0)
            return "Give the machine a name.";
        m.name = name;
        SaveList();
        return null;
    }

    // Forgets everything Chilli has for it: connections, passphrase, key and identity.
    public void Remove(string id)
    {
        var m = Get(id);
        if (m == null)
            return;
        lock (g)
            list.Remove(m);
        Disconnect(id, true); // after it is off the list, so nothing can start a new connection
        foreach (var f in new[] { "key", "key.pub", "known_hosts", "known_hosts.old" })
            try
            {
                File.Delete(Path.Combine(Dir(id), f));
            }
            catch { }
        try
        {
            Directory.Delete(Dir(id));
        }
        catch { }
        SaveList();
        if (File.Exists(KeyFile(id)))
            throw new MachineError("key", "The machine was removed, but its key file could not be deleted: " + KeyFile(id));
    }

    // Only when the user chose it after a changed identity. The next connection shows the new fingerprint like a first one.
    public void ForgetIdentity(string id)
    {
        if (Get(id) == null)
            return;
        Disconnect(id, true);
        File.Delete(Known(id));
    }

    public bool Trusted(string id)
    {
        try
        {
            return new FileInfo(Known(id)).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    // ---- Passphrases: only in memory, until "Lock", 12 hours without use, or the end of the window ----

    sealed class Secret
    {
        public string S;
        public DateTime At;
    }

    readonly Dictionary<string, Secret> secrets = new Dictionary<string, Secret>();

    string SecretOf(string id)
    {
        lock (secrets)
        {
            if (!secrets.TryGetValue(id, out var s))
                return null;
            if ((DateTime.UtcNow - s.At).TotalHours > SecretHours)
            {
                secrets.Remove(id);
                return null;
            }
            s.At = DateTime.UtcNow;
            return s.S;
        }
    }

    public bool Unlocked(string id)
    {
        lock (secrets)
            return secrets.TryGetValue(id, out var s) && (DateTime.UtcNow - s.At).TotalHours <= SecretHours;
    }

    void Forget(string id)
    {
        lock (secrets)
            secrets.Remove(id);
    }

    public void Lock(string id)
    {
        Disconnect(id, true);
        Changed();
    }

    public static string PassphraseProblem(string s)
    {
        if (s == null || s.Length < 8)
            return "Use at least 8 characters. A few random words are easy to remember.";
        if (s.Length > 200 || s.Any(char.IsControl))
            return "That passphrase cannot be used.";
        return s.Distinct().Count() < 4 ? "That passphrase is too simple." : null;
    }

    // Makes a key for one machine. ssh-keygen asks for the passphrase like ssh does, so it is never on a command line.
    public void MakeKey(string id, string passphrase)
    {
        var m = Get(id);
        if (m == null || m.key != "chilli")
            throw new MachineError("key", "This machine uses your own keys.");
        string why = PassphraseProblem(passphrase);
        if (why != null)
            throw new MachineError("key", why);
        if (File.Exists(KeyFile(id)))
            throw new MachineError("key", "This machine already has a key.");
        Directory.CreateDirectory(Dir(id));
        using (var t = NewTicket(m))
        {
            t.NewKey = passphrase;
            RunTool(
                "ssh-keygen.exe",
                new[] { "-q", "-t", "ed25519", "-a", "64", "-C", "chilli-" + id, "-f", KeyFile(id) },
                t,
                KeyMs,
                null,
                out _
            );
        }
        // Opening it without a passphrase must fail, else the file is not encrypted.
        int rc = HasKey(id) ? RunTool("ssh-keygen.exe", new[] { "-y", "-P", "", "-f", KeyFile(id) }, null, KeyTestMs, null, out _) : 0;
        if (rc == 0 || rc == int.MinValue)
        {
            try
            {
                File.Delete(KeyFile(id));
                File.Delete(KeyFile(id) + ".pub");
            }
            catch { }
            throw new MachineError("key", "The key could not be made. Nothing was kept.");
        }
        lock (secrets)
            secrets[id] = new Secret { S = passphrase, At = DateTime.UtcNow };
        Changed();
    }

    // ---- Questions from ssh ----

    // One for each started program: a random token that works only for a Chilli.exe running under exactly that process.
    internal sealed class Ticket : IDisposable
    {
        public MachineHub Hub;
        public string Token;
        public Machine M;
        public string NewKey; // the passphrase for ssh-keygen
        public bool Quiet; // a reconnect in the background asks nothing
        public string Refused, // why a question got no answer
            Shown; // the new fingerprint of a changed machine
        public int Pid;
        public long Start;
        public int Asked;
        public bool KeyTried;
        public DateTime Until = DateTime.UtcNow.AddMinutes(TicketMinutes);
        public readonly CancellationTokenSource Over = new CancellationTokenSource();

        public void Dispose()
        {
            Hub.tickets.TryRemove(Token, out _);
            try
            {
                Over.Cancel();
            }
            catch { }
        }
    }

    readonly ConcurrentDictionary<string, Ticket> tickets = new ConcurrentDictionary<string, Ticket>();
    readonly string askName = "Chilli.ask." + Guid.NewGuid().ToString("N");
    string PipeName => Os.Pipe(askName);
    int listening;

    static string Token()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    }

    static long StartOf(int pid)
    {
        try
        {
            using (var p = Process.GetProcessById(pid))
                return p.StartTime.ToFileTimeUtc();
        }
        catch
        {
            return 0;
        }
    }

    // era: how often the machine had been disconnected when the work was asked for. After a Lock or Remove since then there is
    // no connection and no question.
    Ticket NewTicket(Machine m, int era = -1)
    {
        if (closed)
            throw new MachineError("closed", "Chilli is closing.");
        if (Interlocked.Exchange(ref listening, 1) == 0)
        {
            var first = AskServer(true);
            new Thread(() => Listen(first)) { IsBackground = true, Name = "machine-ask" }.Start();
        }
        var t = new Ticket
        {
            Hub = this,
            M = m,
            Token = Token(),
        };
        tickets[t.Token] = t;
        Thread.MemoryBarrier();
        // Disconnect counts first and then ends the tickets, so one of the two always sees the other.
        if (era >= 0 && Era(m.id) != era)
        {
            t.Dispose();
            throw Gone();
        }
        return t;
    }

    void Bind(Ticket t, int pid)
    {
        t.Start = StartOf(pid);
        Volatile.Write(ref t.Pid, pid);
    }

    IDictionary<string, string> AskEnv(Ticket t)
    {
        return new Dictionary<string, string>
        {
            ["SSH_ASKPASS"] = exe,
            ["SSH_ASKPASS_REQUIRE"] = "force",
            ["DISPLAY"] = "chilli",
            [MachineAsk.Var] = PipeName + "|" + t.Token,
            ["TERM"] = "xterm-256color",
        };
    }

    NamedPipeServerStream AskServer(bool first)
    {
        var ps = new PipeSecurity();
        var me = WindowsIdentity.GetCurrent().User;
        ps.SetOwner(me);
        ps.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, AccessControlType.Allow));
        ps.AddAccessRule(
            new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Deny
            )
        );
        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.InOut,
            16,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None),
            0,
            0,
            ps
        );
    }

    void Listen(NamedPipeServerStream s)
    {
        while (!closed)
        {
            try
            {
                s.WaitForConnection();
            }
            catch
            {
                s.Dispose();
                s = null;
                if (closed)
                    return;
            }
            var c = s;
            NamedPipeServerStream n = null;
            for (int i = 0; n == null && !closed && i < 100; i++)
                try
                {
                    n = AskServer(false);
                }
                catch
                {
                    Thread.Sleep(50);
                }
            if (c != null)
                Task.Factory.StartNew(
                    () =>
                    {
                        using (c)
                            try
                            {
                                Serve(c);
                            }
                            catch { }
                    },
                    TaskCreationOptions.LongRunning
                );
            if ((s = n) == null)
                return;
        }
        s?.Dispose();
    }

    void Serve(NamedPipeServerStream c)
    {
        var f = PipeTrust.ReadClient(c);
        if (PipeTrust.Check(f, WindowsIdentity.GetCurrent().User, exe) != null)
            return;
        string line = UiAgentCore.ReadLine(c, MachineAsk.MaxLine, 3000, out _);
        if (line == null)
            return;
        string token,
            prompt;
        using (var d = JsonDocument.Parse(line))
        {
            token = d.RootElement.GetProperty("token").GetString();
            prompt = d.RootElement.GetProperty("prompt").GetString();
        }
        if (token == null || !tickets.TryGetValue(token, out var t))
            return;
        for (int i = 0; Volatile.Read(ref t.Pid) == 0 && i < 100; i++)
            Thread.Sleep(20);
        if (!Under((int)f.Pid.Value, t))
            return;
        string a = Reply(t, prompt);
        if (a == null)
            return;
        var b = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { answer = a }) + "\n");
        c.Write(b, 0, b.Length);
        c.Flush();
        try
        {
            c.WaitForPipeDrain();
        }
        catch { }
    }

    // Was the asking Chilli.exe started by the ssh that this ticket was made for?
    static bool Under(int pid, Ticket t)
    {
        int root = Volatile.Read(ref t.Pid);
        if (root <= 0 || t.Start == 0 || StartOf(root) != t.Start || pid == root)
            return false;
        var snap = MemInfo
            .Snapshot()
            .Select(p => new UiProcTree.P
            {
                Id = p.Id,
                Parent = p.Parent,
                Name = p.Name,
            })
            .ToList();
        return UiDrive.Trace(pid, snap, new Dictionary<int, int> { [root] = 1 }, StartOf) == 1;
    }

    readonly ConcurrentDictionary<int, TaskCompletionSource<string>> open = new ConcurrentDictionary<int, TaskCompletionSource<string>>();
    int rids;
    readonly ConcurrentDictionary<string, SemaphoreSlim> askLock = new ConcurrentDictionary<string, SemaphoreSlim>();

    public void Answer(int rid, string text)
    {
        if (open.TryRemove(rid, out var t))
            t.TrySetResult(text);
    }

    string Put(Ticket t, Question q)
    {
        if (t.Over.IsCancellationRequested)
            return null;
        if (t.Quiet)
        {
            t.Refused = "locked";
            return null;
        }
        q.Rid = Interlocked.Increment(ref rids);
        q.M = t.M;
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        open[q.Rid] = tcs;
        Ask(q);
        string a = null;
        try
        {
            if (tcs.Task.Wait(AnswerMs, t.Over.Token))
                a = tcs.Task.Result;
        }
        catch { }
        open.TryRemove(q.Rid, out _);
        AskGone(q.Rid);
        if (a == null)
            t.Refused = "cancelled";
        return a;
    }

    string Reply(Ticket t, string prompt)
    {
        if (DateTime.UtcNow > t.Until || Interlocked.Increment(ref t.Asked) > MaxQuestions || t.Over.IsCancellationRequested)
            return null;
        if (t.NewKey != null)
            return Regex.IsMatch(prompt, "^Enter (same )?passphrase") ? t.NewKey : null;
        var q = AskKind.Read(prompt, t.M, KeyFile(t.M.id));
        if (q.Kind == "host")
        {
            // A trusted machine that offers another kind of key now has a changed identity. It is not a first contact.
            if (Trusted(t.M.id) && prompt.Contains("'" + t.M.HostAlias))
            {
                t.Refused = "changed";
                t.Shown = q.Fingerprint;
                return null;
            }
            string h = Put(
                t,
                new Question
                {
                    Kind = "host",
                    Fingerprint = q.Fingerprint,
                    KeyType = q.KeyType,
                    Text = t.M.alias == null ? "" : TextClean.Clean(prompt, 300),
                }
            );
            return h == "trust" ? q.Fingerprint : null; // ssh takes the fingerprint as a yes to exactly that key
        }
        if (q.Kind == "key")
        {
            var l = askLock.GetOrAdd(t.M.id, _ => new SemaphoreSlim(1));
            l.Wait(LoginMs, t.Over.Token);
            try
            {
                // The remembered passphrase is offered once for each connection. When ssh asks again it was wrong.
                if (t.Over.IsCancellationRequested)
                    return null;
                bool again = t.KeyTried;
                string s = again ? null : SecretOf(t.M.id);
                t.KeyTried = true;
                if (s != null)
                    return s;
                if (again)
                    Forget(t.M.id);
                s = Put(t, new Question { Kind = "key", Retry = again });
                if (string.IsNullOrEmpty(s) || s.Any(char.IsControl))
                    return null;
                lock (secrets)
                {
                    if (t.Over.IsCancellationRequested)
                        return null;
                    secrets[t.M.id] = new Secret { S = s, At = DateTime.UtcNow };
                }
                return s;
            }
            finally
            {
                l.Release();
            }
        }
        if (q.Kind == "other")
        {
            string s = Put(t, new Question { Kind = "other", Text = q.Text });
            return s != null && !s.Any(char.IsControl) ? s : null;
        }
        return null;
    }

    // ---- Programs ----

    // The start of what ssh prints on its error channel. Add(null) marks the end.
    internal sealed class LogBuf
    {
        readonly StringBuilder b = new StringBuilder();
        readonly ManualResetEventSlim done = new ManualResetEventSlim();

        public void Add(string s)
        {
            if (s == null)
            {
                done.Set();
                return;
            }
            lock (b)
                if (b.Length < MaxOutput)
                    b.Append(s, 0, Math.Min(s.Length, MaxOutput - b.Length));
        }

        public string Now
        {
            get
            {
                lock (b)
                    return b.ToString();
            }
        }

        // For after the program ended.
        public string All()
        {
            done.Wait(1000);
            return Now;
        }
    }

    Process StartTool(string tool, IEnumerable<string> args, Ticket t, LogBuf log = null)
    {
        var i = new ProcessStartInfo(Tool(tool))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var a in args)
            i.ArgumentList.Add(a);
        if (t != null)
            foreach (var kv in AskEnv(t))
                i.Environment[kv.Key] = kv.Value;
        var p = Process.Start(i);
        if (t != null)
            Bind(t, p.Id);
        // Read in pieces, because a server may never send a line end.
        new Thread(() =>
        {
            try
            {
                var b = new char[2048];
                int n;
                while ((n = p.StandardError.Read(b, 0, b.Length)) > 0)
                    log?.Add(new string(b, 0, n));
            }
            catch { }
            log?.Add(null);
        })
        {
            IsBackground = true,
            Name = "ssh-err",
        }.Start();
        return p;
    }

    // Returns the exit code, or int.MinValue when the program did not end in time and was stopped.
    int RunTool(string tool, IEnumerable<string> args, Ticket t, int ms, LogBuf log, out string output)
    {
        using (var p = StartTool(tool, args, t, log))
        {
            try
            {
                p.StandardInput.Close();
            }
            catch { }
            var kept = new MemoryStream();
            var rd = Task.Run(() =>
            {
                var b = new byte[8192];
                int n;
                var s = p.StandardOutput.BaseStream;
                try
                {
                    while ((n = s.Read(b, 0, b.Length)) > 0)
                        if (kept.Length < MaxOutput)
                            kept.Write(b, 0, n);
                }
                catch { }
            });
            bool ok = p.WaitForExit(ms);
            if (!ok)
                try
                {
                    p.Kill(true);
                }
                catch { }
            if (!rd.Wait(2000))
                ok = false;
            output = Encoding.UTF8.GetString(kept.ToArray());
            return ok ? p.ExitCode : int.MinValue;
        }
    }

    List<string> Common(Machine m)
    {
        return SshArgs.Common(m, KeyFile(m.id), Known(m.id), ConfigFile);
    }

    void Ready(Machine m)
    {
        if (m == null)
            throw new MachineError("gone", "This machine is not in the list any more.");
        if (m.key == "chilli" && !HasKey(m.id))
            throw new MachineError("nokey", "Make a key for this machine first.");
        Directory.CreateDirectory(Dir(m.id));
    }

    static MachineError Why(string log, Ticket t)
    {
        if (t.Refused == "changed")
            return new MachineError(
                "changed",
                "This machine shows a different identity than before. Chilli stopped before logging in.\nNew fingerprint: " + t.Shown
            );
        if (t.Refused == "locked")
            return new MachineError("locked", "Locked. Connect again to type the passphrase.");
        if (t.Refused == "cancelled")
            return new MachineError("cancelled", "Not connected: the question was not answered.");
        var v = SshSays.Read(log);
        return new MachineError(v.Kind, v.Text + (string.IsNullOrEmpty(v.Fingerprint) ? "" : "\nNew fingerprint: " + v.Fingerprint));
    }

    // The output of one command. Throws a MachineError when the connection itself did not work.
    string Command(Machine m, string command, int ms, int era, out int code)
    {
        if (Era(m.id) != era)
            throw Gone();
        Ready(m);
        var log = new LogBuf();
        using (var t = NewTicket(m, era))
        {
            int rc = RunTool("ssh.exe", SshArgs.Run(m, Common(m), command), t, ms, log, out string o);
            string l = log.All();
            code = rc;
            if (rc == int.MinValue || rc == 255 || rc == -1 || !SshSays.LoggedIn(l))
                throw rc == int.MinValue ? new MachineError("net", "The machine took too long to answer.") : Why(l, t);
            return o;
        }
    }

    // What "Check" found: what the machine is, and whether a promised folder limit is really there.
    public sealed class Report
    {
        public string System = "",
            Tmux = "",
            Limit = "";
        public List<string> Running = new List<string>();
    }

    public Report Check(string id, int era = -1)
    {
        if (era < 0)
            era = Era(id);
        var m = Get(id);
        if (Era(id) != era)
            throw Gone();
        Ready(m);
        var r = new Report();
        if (m.access == "folders")
        {
            lock (g)
                limitOk.Remove(id);
            Files(id, true, era, true);
            r.Limit = "ok";
            return r;
        }
        string o = Command(
            m,
            "uname -s; tmux -V >/dev/null 2>&1 && echo chilli-tmux; tmux ls -F 'chilli-run #{session_name}' 2>/dev/null; exit 0",
            LoginMs,
            era,
            out int code
        );
        if (code != 0)
            throw new MachineError("net", "The machine did not answer the check to the end. Try again.");
        var lines = o.Replace("\r", "").Split('\n').Select(x => TextClean.Clean(x, 100).Trim()).ToList();
        r.Tmux = lines.Contains("chilli-tmux") ? "yes" : "no";
        r.System = lines.Count > 0 && Regex.IsMatch(lines[0], @"^[A-Za-z0-9_.-]{2,40}\z") ? lines[0] : "";
        foreach (var x in lines)
        {
            var k = Regex.Match(x, @"^chilli-run chilli-([a-z0-9]{6})\z");
            if (k.Success && r.Running.Count < MaxRunning)
                r.Running.Add(k.Groups[1].Value);
        }
        if (m.tmux != r.Tmux || m.system != r.System)
        {
            m.tmux = r.Tmux;
            m.system = r.System;
            SaveList();
        }
        return r;
    }

    public void EndRemote(string id, string slot, int era = -1)
    {
        if (!SshArgs.ValidSlot(slot))
            throw new ArgumentException("slot");
        Command(Get(id), "tmux kill-session -t =chilli-" + slot, CommandMs, era < 0 ? Era(id) : era, out _);
    }

    readonly HashSet<string> limitOk = new HashSet<string>();

    // Makes sure that a login limited to folders cannot run commands. A dropped connection, a banner or a login that refuses
    // shells proves nothing; see LimitProved. The folders themselves are checked at every connection, in Files.
    void VerifyLimit(Machine m, int era)
    {
        lock (g)
            if (limitOk.Contains(m.id))
                return;
        string o = Command(m, "echo chilli-shell-$((40+2))", LoginMs, era, out int code);
        if (o.IndexOf("chilli-shell", StringComparison.Ordinal) >= 0)
            throw new MachineError("limit", "The folder limit is NOT in place: this login can run commands. Chilli did not open it.");
        if (!LimitProved(code, o))
            throw new MachineError(
                "limit",
                "Chilli could not make sure that the folder limit is in place, so it did not open it. Run the setup lines again, or try once more."
            );
        lock (g)
            if (Era(m.id) == era)
                limitOk.Add(m.id);
    }

    // ---- Files: one connection for each machine, kept open ----

    sealed class Conn
    {
        public Process P;
        public SftpClient C;
        public Ticket T;
    }

    readonly Dictionary<string, Conn> conns = new Dictionary<string, Conn>();
    readonly ConcurrentDictionary<string, object> connLock = new ConcurrentDictionary<string, object>();

    public bool Connected(string id)
    {
        lock (conns)
            return conns.TryGetValue(id, out var c) && !c.C.Dead || Sessions().Any(s => s.M.id == id && s.State == "connected");
    }

    // What a server answers when it starts its file program instead of the command: internal-sftp (Chilli's own setup) ends with
    // 1 and this sentence, sftp-server with 0 and no text.
    internal static bool LimitProved(int code, string output)
    {
        string o = (output ?? "").Trim();
        return code == 1 && o == "This service allows sftp connections only." || code == 0 && o == "";
    }

    public int EraOf(string id)
    {
        return id == null ? 0 : Era(id);
    }

    static MachineError Gone()
    {
        return new MachineError("cancelled", "Disconnected.");
    }

    //   connect  false: use only an open connection, else fail with "ask", and the page shows a button
    //   era      see NewTicket
    //   fresh    make a new connection even when one is open
    public SftpClient Files(string id, bool connect = true, int era = -1, bool fresh = false)
    {
        if (era < 0)
            era = Era(id);
        lock (connLock.GetOrAdd(id, _ => new object()))
        {
            if (Era(id) != era)
                throw Gone();
            Conn c;
            lock (conns)
                if (conns.TryGetValue(id, out c) && !c.C.Dead && !fresh)
                {
                    c.C.LastUse = DateTime.UtcNow;
                    return c.C;
                }
            if (!connect)
                throw new MachineError("ask", "Not connected.");
            if (fresh && c != null)
                c.C.Dispose();
            var m = Get(id);
            Ready(m);
            if (m.access == "folders")
                VerifyLimit(m, era);
            var log = new LogBuf();
            var t = NewTicket(m, era);
            Process p = null;
            SftpClient cl = null;
            try
            {
                p = StartTool("ssh.exe", SshArgs.Files(m, Common(m)), t, log);
                cl = new SftpClient(p.StandardInput.BaseStream, p.StandardOutput.BaseStream);
                try
                {
                    cl.Start(FilesMs);
                }
                catch (SftpError)
                {
                    p.WaitForExit(ExitMs);
                    string l = log.All();
                    if (SshSays.LoggedIn(l))
                        throw new MachineError(
                            "files",
                            "Connected, but the machine does not offer files (sftp is off there, or its login script prints text)."
                        );
                    throw Why(l, t);
                }
                if (m.access == "folders")
                {
                    var top = cl.List("/", 2000, out bool more);
                    if (more || MachineSetup.LooksLikeWholeDisk(top.Select(e => RemotePath.Name(e.Raw, out _) ?? "")))
                        throw new MachineError(
                            "limit",
                            "The folder limit is NOT in place: this login can see the whole disk. Chilli did not open it."
                        );
                }
                var n = new Conn
                {
                    P = p,
                    C = cl,
                    T = t,
                };
                lock (conns)
                {
                    if (closed || Era(id) != era)
                        throw Gone(); // locked or removed while it was connecting
                    conns[id] = n;
                }
                cl.Closed = () => Drop(n);
                if (cl.Dead)
                    throw new MachineError("net", "The connection was lost.");
                Changed();
                return cl;
            }
            catch
            {
                cl?.Dispose();
                t.Dispose();
                try
                {
                    if (p != null && !p.HasExited)
                        p.Kill(true);
                    p?.Dispose();
                }
                catch { }
                throw;
            }
        }
    }

    void Drop(Conn n)
    {
        n.T.Dispose();
        lock (conns)
            if (conns.TryGetValue(n.T.M.id, out var now) && now == n)
                conns.Remove(n.T.M.id);
        Task.Run(() =>
        {
            try
            {
                if (!n.P.WaitForExit(ExitMs))
                    n.P.Kill(true);
            }
            catch { }
            try
            {
                n.P.Dispose();
            }
            catch { }
            if (!closed)
                Changed();
        });
    }

    readonly Timer idle;
    public int IdleMinutes = 10;

    void IdleCheck()
    {
        List<Conn> old;
        lock (conns)
            old = conns.Values.Where(c => !c.C.Dead && (DateTime.UtcNow - c.C.LastUse).TotalMinutes > IdleMinutes).ToList();
        foreach (var c in old)
            c.C.Dispose();
    }

    // ---- Terminal sessions ----

    public sealed class Session
    {
        public int Id;
        public Machine M;
        public string Slot;
        public int Cols,
            Rows;
        public Pty P;
        public string State = "";
        internal Ticket T;
        internal LogBuf Log;
        internal int Tries;
        internal bool Was, // it was connected once
            Closed;
        internal Timer Again; // the next try
        internal long Gen; // counts the connections
        internal int Era;
    }

    readonly Dictionary<int, Session> sess = new Dictionary<int, Session>();
    public Action<int, string> Output = (id, s) => { };
    public Action<int, string, string> StateIs = (id, state, text) => { }; // connecting, connected, waiting (tries again), stopped, blocked, ended

    List<Session> Sessions()
    {
        lock (sess)
            return sess.Values.ToList();
    }

    // Without tmux on the other side, closing the window ends what runs there.
    public bool LosesWork => Sessions().Any(s => s.State == "connected" && s.M.tmux != "yes");
    public int SessionCount
    {
        get
        {
            lock (sess)
                return sess.Count;
        }
    }
    public static readonly int[] Backoff = { 1, 2, 5, 10, 20, 30 }; // seconds

    public void Open(int id, string mid, string slot, int cols, int rows)
    {
        if (!MachineIds.Is(id))
            throw new ArgumentException("id");
        var m = Get(mid);
        if (m == null)
            throw new MachineError("gone", "This machine is not in the list any more.");
        if (m.access == "folders")
            throw new MachineError("limit", "This machine is files only.");
        if (!SshArgs.ValidSlot(slot))
            throw new ArgumentException("slot");
        int era = Era(mid);
        Session s;
        lock (sess)
        {
            if (sess.TryGetValue(id, out s))
            {
                if (s.P != null || s.M.id != mid)
                    return;
                s.Again?.Dispose();
                s.Again = null;
                s.Tries = 0;
            }
            else
            {
                if (sess.Count >= MaxSessions)
                    throw new MachineError("many", "Too many open machine sessions.");
                sess[id] = s = new Session
                {
                    Id = id,
                    M = m,
                    Slot = slot,
                };
            }
            s.Cols = Math.Clamp(cols, 20, 500);
            s.Rows = Math.Clamp(rows, 5, 300);
        }
        Task.Run(() => Connect(s, false, era));
    }

    void Set(Session s, string state, string text)
    {
        if (s.Closed || closed)
            return;
        s.State = state;
        StateIs(s.Id, state, text);
        Changed();
    }

    void Connect(Session s, bool quiet, int want = -1)
    {
        lock (s)
        {
            if (s.Closed || closed || s.P != null)
                return;
            int era = Era(s.M.id);
            if (want >= 0 && want != era)
            {
                if (!quiet)
                    Set(s, "stopped", "Disconnected.");
                return;
            }
            s.Era = era;
            try
            {
                Ready(s.M);
                if (Get(s.M.id) == null)
                    throw new MachineError("gone", "This machine is not in the list any more.");
                Set(s, "connecting", s.Was ? "Reconnecting…" : "Connecting…");
                var log = s.Log = new LogBuf();
                s.T = NewTicket(s.M, era);
                s.T.Quiet = quiet;
                long gen = ++s.Gen;
                var p = new Pty(
                    s.Id,
                    SshArgs.Line(Tool("ssh.exe"), SshArgs.Terminal(s.M, Common(s.M), s.Slot)),
                    Os.Neutral,
                    s.Cols,
                    s.Rows,
                    AskEnv(s.T),
                    log.Add
                );
                Bind(s.T, p.ProcessId);
                s.P = p;
                Thread.MemoryBarrier();
                // Closed, locked or removed meanwhile.
                if (s.Closed || closed || Era(s.M.id) != era)
                {
                    s.P = null;
                    s.T.Dispose();
                    p.Dispose();
                    if (!s.Closed)
                        Set(s, "stopped", "Disconnected.");
                    return;
                }
                p.HasOutput += x =>
                {
                    string o = x.Take();
                    if (o.Length > 0 && s.P == x)
                        Output(s.Id, o);
                    else
                        x.Ack(o.Length);
                };
                p.Exited += (x, code) => Ended(s, x, code);
                p.Start();
                if (p.HasPending)
                {
                    string o = p.Take();
                    if (o.Length > 0)
                        Output(s.Id, o);
                }
                if (p.HasExited)
                {
                    Ended(s, p, p.ExitCode);
                    return;
                }
                Task.Run(async () =>
                {
                    while (s.P == p && s.Gen == gen)
                    {
                        if (SshSays.LoggedIn(log.Now))
                        {
                            bool again = s.Was;
                            s.Was = true;
                            s.Tries = 0;
                            Set(s, "connected", again ? "again" : "");
                            return;
                        }
                        await Task.Delay(150);
                    }
                });
            }
            catch (Exception e)
            {
                s.T?.Dispose();
                s.P = null;
                Set(s, "stopped", e.Message);
            }
        }
    }

    void Ended(Session s, Pty p, int code)
    {
        lock (s)
        {
            if (s.P != p)
                return;
            s.P = null;
            string log = s.Log.All();
            var t = s.T;
            bool inside = SshSays.LoggedIn(log);
            s.Was |= inside;
            var why = Why(log, t);
            t.Dispose();
            p.Dispose();
            if (inside && code != 255 && code != -1)
            {
                if (code == 127 && s.M.tmux == "yes")
                {
                    s.M.tmux = "";
                    Set(s, "stopped", "tmux is not on that machine any more. Use Check in Machines, then connect again.");
                }
                else
                {
                    lock (sess)
                        sess.Remove(s.Id);
                    Set(s, "ended", "");
                }
                return;
            }
            if (why.Kind == "net" && s.Was)
            {
                Retry(s, why.Message);
                return;
            }
            Set(s, why.Kind == "changed" ? "blocked" : "stopped", why.Message);
        }
    }

    void Retry(Session s, string text)
    {
        int wait = Backoff[Math.Min(s.Tries++, Backoff.Length - 1)];
        int era = s.Era;
        Set(s, "waiting", text);
        s.Again = new Timer(_ => Connect(s, true, era), null, wait * 1000, Timeout.Infinite);
        Thread.MemoryBarrier();
        // Locked or removed just now.
        if (Era(s.M.id) != era)
        {
            s.Again.Dispose();
            s.Was = false;
            Set(s, "stopped", "Disconnected.");
        }
    }

    // The network came back, for example after sleep: try now and do not wait.
    public void NetworkBack()
    {
        foreach (var s in Sessions())
            if (s.State == "waiting")
            {
                s.Tries = 0;
                int era = s.Era;
                Task.Run(() => Connect(s, true, era));
            }
    }

    Session Of(int id)
    {
        lock (sess)
            return sess.TryGetValue(id, out var s) ? s : null;
    }

    public void Input(int id, string text)
    {
        Of(id)?.P?.Write(text);
    }

    public void Ack(int id, int n)
    {
        if (n > 0)
            Of(id)?.P?.Ack(n);
    }

    public void Resize(int id, int cols, int rows)
    {
        var s = Of(id);
        if (s == null)
            return;
        s.Cols = Math.Clamp(cols, 20, 500);
        s.Rows = Math.Clamp(rows, 5, 300);
        s.P?.Resize(s.Cols, s.Rows);
    }

    public void Close(int id)
    {
        Session s;
        lock (sess)
        {
            if (!sess.TryGetValue(id, out s))
                return;
            sess.Remove(id);
        }
        End(s);
        Changed();
    }

    void End(Session s)
    {
        s.Closed = true;
        Thread.MemoryBarrier();
        s.Again?.Dispose();
        var p = s.P;
        s.P = null;
        s.T?.Dispose();
        p?.Dispose();
    }

    readonly ConcurrentDictionary<string, int> eras = new ConcurrentDictionary<string, int>(); // how often each machine was disconnected

    int Era(string id)
    {
        return eras.TryGetValue(id, out int n) ? n : 0;
    }

    // Ends every connection to a machine. Its tabs stay and say why.
    void Disconnect(string id, bool forget)
    {
        eras.AddOrUpdate(id, 1, (_, n) => n + 1);
        Thread.MemoryBarrier();
        Conn c;
        lock (conns)
        {
            if (conns.TryGetValue(id, out c))
                conns.Remove(id);
        }
        c?.C.Dispose();
        lock (g)
            limitOk.Remove(id);
        foreach (var t in tickets.Values)
            if (t.M.id == id)
                t.Dispose();
        if (forget)
            Forget(id); // after the tickets, so a late answer is not remembered
        foreach (var s in Sessions())
            if (s.M.id == id)
            {
                s.Again?.Dispose();
                var p = s.P;
                s.P = null;
                p?.Dispose();
                s.Was = false;
                Set(s, "stopped", "Disconnected.");
            }
    }

    // Whether something answers on that port. Null for a machine of the ssh config, whose address Chilli does not know.
    public static bool? Online(Machine m, int ms)
    {
        if (m.alias != null)
            return null;
        try
        {
            using (var c = new TcpClient())
                return c.ConnectAsync(m.host.Trim('[', ']'), m.port).Wait(ms) && c.Connected;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        closed = true;
        idle.Dispose();
        foreach (var t in tickets.Values)
            t.Dispose();
        foreach (var s in Sessions())
            End(s);
        List<Conn> cs;
        lock (conns)
        {
            cs = conns.Values.ToList();
            conns.Clear();
        }
        foreach (var c in cs)
            c.C.Dispose();
        foreach (var c in cs)
            try
            {
                if (!c.P.HasExited)
                    c.P.Kill(true);
            }
            catch { }
        lock (secrets)
            secrets.Clear();
        // Wakes the thread that waits for a connection, so that it ends.
        try
        {
            using (var c = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut))
                c.Connect(50);
        }
        catch { }
    }
}
