using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// One pseudo terminal and its program per session, with the same public members as the Windows class in app/Pty.cs.
// The command line is the JSON list of MacShell.Command.
sealed class Pty : IDisposable
{
    FileStream io;
    readonly int master;
    readonly Decoder decoder = new UTF8Encoding(false).GetDecoder();
    readonly object sbLock = new object();
    StringBuilder pending = new StringBuilder();
    int scheduled,
        disposed;
    long inflight;
    volatile bool exited;
    int exitCode = -1;
    readonly ManualResetEventSlim room = new ManualResetEventSlim(true),
        readDone = new ManualResetEventSlim(false);
    const long MaxInflight = 400000;
    const int MaxQueued = 4 * 1024 * 1024,
        ReadSize = 32768,
        KeepCapacity = 1 << 16,
        MaxCapacity = 1 << 20,
        SmallStack = 256 * 1024,
        LastOutputMs = 200,
        EndTries = 15,
        EndNowTries = 10,
        EndWaitMs = 100;

    // error numbers of macOS, as chilli_pty_spawn returns them
    const int NotPermitted = -1,
        NotFound = -2,
        NoAccess = -13;

    public int Id;
    public event Action<Pty> HasOutput;
    public event Action<Pty, int> Exited;
    public int ProcessId { get; private set; }

    public Pty(
        int id,
        string commandLine,
        string cwd,
        int cols,
        int rows,
        IDictionary<string, string> env = null,
        Action<string> errors = null
    )
    {
        Id = id;
        var argv = new List<string>();
        var vars = BaseEnv();
        MacShell.Parse(commandLine, argv, vars);
        if (env != null)
            foreach (var kv in env)
                vars[kv.Key] = kv.Value;
        string prog = argv[0];
        if (!Path.IsPathFullyQualified(prog))
            prog =
                ProgPath.Any(prog)
                ?? throw new FileNotFoundException(
                    "Chilli could not find the program \"" + TextClean.Clean(prog, 80) + "\". Install it or give its full path"
                );
        // a login shell is told so by the "-" in front of its name, as Terminal does it
        if (argv.Count > 1 && argv[1] == MacShell.Login)
        {
            argv.RemoveAt(1);
            argv[0] = "-" + Path.GetFileName(prog);
        }
        var err = new int[] { -1, -1 };
        if (errors != null && MacNative.pipe(err) != 0)
            err[0] = err[1] = -1;
        IntPtr[] a = Strings(argv),
            e = Strings(vars.Select(kv => kv.Key + "=" + kv.Value));
        int pid;
        try
        {
            pid = MacNative.chilli_pty_spawn(
                prog,
                a,
                e,
                string.IsNullOrEmpty(cwd) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : cwd,
                Math.Max(2, cols),
                Math.Max(1, rows),
                err[1],
                out master
            );
        }
        finally
        {
            foreach (var p in a.Concat(e))
                if (p != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(p);
            if (err[1] >= 0)
                MacNative.close(err[1]);
        }
        if (pid <= 0)
        {
            if (err[0] >= 0)
                MacNative.close(err[0]);
            throw new InvalidOperationException(
                pid == NotFound ? "Could not start " + prog + ": the program or the folder does not exist"
                : pid == NoAccess || pid == NotPermitted
                    ? "Could not start " + prog + ": macOS does not allow access to it or to the folder"
                : "Could not start " + prog + " (error " + -pid + ")"
            );
        }
        ProcessId = pid;
        io = new FileStream(new SafeFileHandle((IntPtr)master, true), FileAccess.ReadWrite, 0, false);
        if (err[0] >= 0)
            new Thread(() =>
            {
                try
                {
                    using (
                        var r = new StreamReader(
                            new FileStream(new SafeFileHandle((IntPtr)err[0], true), FileAccess.Read, 0, false),
                            new UTF8Encoding(false)
                        )
                    )
                    {
                        var b = new char[2048];
                        int n;
                        while ((n = r.Read(b, 0, b.Length)) > 0)
                            errors(new string(b, 0, n));
                    }
                }
                catch { }
                errors(null);
            })
            {
                IsBackground = true,
                Name = "pty-err-" + id,
            }.Start();
    }

    // Once, after HasOutput and Exited are listened to: output and an early end are not reported a second time.
    public void Start()
    {
        int pid = ProcessId;
        new Thread(ReadLoop, SmallStack) { IsBackground = true, Name = "pty-read-" + Id }.Start();
        new Thread(
            () =>
            {
                int code = MacNative.chilli_wait(pid);
                exitCode = code;
                exited = true;
                // let the last output arrive; a program in the background may keep the terminal open
                readDone.Wait(LastOutputMs);
                if (Volatile.Read(ref disposed) == 0)
                    Exited?.Invoke(this, code);
            },
            SmallStack
        )
        {
            IsBackground = true,
            Name = "pty-wait-" + Id,
        }.Start();
    }

    static IntPtr[] Strings(IEnumerable<string> l)
    {
        return l.Select(Marshal.StringToCoTaskMemUTF8).Append(IntPtr.Zero).ToArray();
    }

    static SortedDictionary<string, string> BaseEnv()
    {
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
            all[(string)e.Key] = (string)e.Value;
        foreach (
            var k in all
                .Keys.Where(k =>
                    k.StartsWith("DOTNET_", StringComparison.Ordinal)
                    || k.StartsWith("DYLD_", StringComparison.Ordinal)
                    || k.StartsWith("CORECLR_", StringComparison.Ordinal)
                    || k.StartsWith("__", StringComparison.Ordinal)
                    || k == "XPC_SERVICE_NAME"
                    || k == "XPC_FLAGS"
                    || k == "OLDPWD"
                    || k == "SHLVL"
                )
                .ToList()
        )
            all.Remove(k);
        all["TERM"] = "xterm-256color";
        if (!all.ContainsKey("LANG") && !all.ContainsKey("LC_ALL"))
            // an app started from the Dock has none, and accents would break
            all["LANG"] = "en_US.UTF-8";
        return all;
    }

    public bool HasExited => exited || Volatile.Read(ref disposed) != 0;
    public int ExitCode => exitCode;

    void ReadLoop()
    {
        var buf = new byte[ReadSize];
        var chars = new char[ReadSize + 8];
        try
        {
            while (Volatile.Read(ref disposed) == 0)
            {
                while (Interlocked.Read(ref inflight) > MaxInflight && disposed == 0)
                {
                    room.Reset();
                    room.Wait(50);
                }
                int n = io.Read(buf, 0, buf.Length);
                if (n <= 0)
                    break;
                int c = decoder.GetChars(buf, 0, n, chars, 0);
                if (c == 0)
                    continue;
                lock (sbLock)
                    pending.Append(chars, 0, c);
                if (Interlocked.Exchange(ref scheduled, 1) == 0)
                    HasOutput?.Invoke(this);
            }
        }
        catch
        {
            // macOS answers with an error when the last program of the terminal has ended
        }
        readDone.Set();
    }

    public string Take()
    {
        Interlocked.Exchange(ref scheduled, 0);
        string s;
        lock (sbLock)
        {
            s = pending.ToString();
            pending.Clear();
            if (pending.Capacity > MaxCapacity)
                pending.Capacity = KeepCapacity;
        }
        Interlocked.Add(ref inflight, s.Length);
        return s;
    }

    public bool HasPending
    {
        get
        {
            lock (sbLock)
                return pending.Length > 0;
        }
    }

    // never below zero: an ack can still come from a page that is gone, for output that was already written off
    public void Ack(int n)
    {
        long now, left;
        do
        {
            now = Interlocked.Read(ref inflight);
            left = Math.Max(0, now - n);
        } while (Interlocked.CompareExchange(ref inflight, left, now) != now);
        if (left <= MaxInflight)
            room.Set();
    }

    public long Inflight => Interlocked.Read(ref inflight);

    readonly Queue<byte[]> wq = new Queue<byte[]>();
    long wqBytes;
    bool wRunning;

    public bool Write(string text)
    {
        if (disposed != 0 || string.IsNullOrEmpty(text))
            return false;
        var b = Encoding.UTF8.GetBytes(text);
        lock (wq)
        {
            if (wqBytes > MaxQueued)
                return false;
            wq.Enqueue(b);
            wqBytes += b.Length;
            if (!wRunning)
            {
                wRunning = true;
                new Thread(WriteLoop, SmallStack) { IsBackground = true, Name = "pty-write" }.Start();
            }
        }
        return true;
    }

    public bool WriteQueued
    {
        get
        {
            lock (wq)
                return wq.Count > 0 || wRunning;
        }
    }

    void WriteLoop()
    {
        while (true)
        {
            byte[] b;
            lock (wq)
            {
                if (wq.Count == 0 || disposed != 0)
                {
                    wRunning = false;
                    return;
                }
                b = wq.Dequeue();
                wqBytes -= b.Length;
            }
            try
            {
                io.Write(b, 0, b.Length);
                io.Flush();
            }
            catch
            {
                lock (wq)
                {
                    wRunning = false;
                    wq.Clear();
                    wqBytes = 0;
                }
                return;
            }
        }
    }

    public void Resize(int cols, int rows)
    {
        if (disposed == 0 && cols > 0 && rows > 0)
            MacNative.chilli_pty_resize(master, cols, rows);
    }

    // When the shell has ended and its number is in use again, that is another session: never signal it.
    int Signal(int sig)
    {
        return exited && MacNative.chilli_proc(ProcessId, out _, out _, out _) == 0 ? 0 : MacNative.chilli_kill_session(ProcessId, sig);
    }

    // Ends everything that was started in this terminal: a hang-up first, as when a Terminal window closes, then for
    // certain.
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        room.Set();
        var f = io;
        Signal(MacNative.HUP);
        new Thread(() =>
        {
            for (int i = 0; i < EndTries && Signal(0) > 0; i++)
                Thread.Sleep(EndWaitMs);
            Signal(MacNative.KILL);
            try
            {
                f?.Dispose();
            }
            catch { }
        })
        {
            IsBackground = false,
            Name = "pty-end",
        }.Start();
    }

    // For the end of the session host: there is no time to do it one by one.
    public static void EndNow(IEnumerable<Pty> all)
    {
        var l = all.Where(p => p != null).ToList();
        foreach (var p in l)
        {
            Interlocked.Exchange(ref p.disposed, 1);
            p.Signal(MacNative.HUP);
        }
        for (int i = 0; i < EndNowTries && l.Any(p => p.Signal(0) > 0); i++)
            Thread.Sleep(EndWaitMs);
        foreach (var p in l)
            p.Signal(MacNative.KILL);
    }
}
