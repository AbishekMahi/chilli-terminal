using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// One pseudo console of Windows (ConPTY) with the program in it, per session. The program and everything it starts are in a job
// that ends with the session. Mac: app-mac/MacPty.cs has the same public members.

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct COORD
    {
        public short X,
            Y;

        public COORD(short x, short y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved,
            lpDesktop,
            lpTitle;
        public int dwX,
            dwY,
            dwXSize,
            dwYSize,
            dwXCountChars,
            dwYCountChars,
            dwFillAttribute,
            dwFlags;
        public short wShowWindow,
            cbReserved2;
        public IntPtr lpReserved2,
            hStdInput,
            hStdOutput,
            hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_INFORMATION
    {
        public IntPtr hProcess,
            hThread;
        public int dwProcessId,
            dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit,
            PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize,
            MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass,
            SchedulingClass;
        public ulong ReadOp,
            WriteOp,
            OtherOp,
            ReadTr,
            WriteTr,
            OtherTr;
        public UIntPtr ProcessMemoryLimit,
            JobMemoryLimit,
            PeakProcessMemoryUsed,
            PeakJobMemoryUsed;
    }

    [DllImport("kernel32", SetLastError = true)]
    public static extern bool CreatePipe(out SafeFileHandle r, out SafeFileHandle w, IntPtr attrs, int size);

    [DllImport("kernel32")]
    public static extern int CreatePseudoConsole(COORD size, SafeFileHandle hIn, SafeFileHandle hOut, uint flags, out IntPtr hPC);

    [DllImport("kernel32")]
    public static extern int ResizePseudoConsole(IntPtr hPC, COORD size);

    [DllImport("kernel32")]
    public static extern void ClosePseudoConsole(IntPtr hPC);

    [DllImport("kernel32", SetLastError = true)]
    public static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

    [DllImport("kernel32", SetLastError = true)]
    public static extern bool UpdateProcThreadAttribute(
        IntPtr list,
        uint flags,
        IntPtr attr,
        IntPtr value,
        IntPtr size,
        IntPtr prev,
        IntPtr ret
    );

    [DllImport("kernel32")]
    public static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool CreateProcessW(
        string app,
        StringBuilder cmd,
        IntPtr pa,
        IntPtr ta,
        bool inherit,
        uint flags,
        IntPtr env,
        string cwd,
        ref STARTUPINFOEX si,
        out PROCESS_INFORMATION pi
    );

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    public static extern IntPtr CreateJobObjectW(IntPtr attrs, string name);

    [DllImport("kernel32")]
    public static extern bool SetInformationJobObject(IntPtr job, int cls, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int size);

    [DllImport("kernel32")]
    public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);

    [DllImport("kernel32")]
    public static extern int ResumeThread(IntPtr t);

    [DllImport("kernel32")]
    public static extern bool SetHandleInformation(IntPtr h, uint mask, uint flags);

    [DllImport("kernel32")]
    public static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32")]
    public static extern bool GetExitCodeProcess(IntPtr p, out int code);

    [DllImport("kernel32")]
    public static extern bool TerminateJobObject(IntPtr job, uint code);
}

// All programs of a session are in one job, also those whose parent has ended. Its name lets the window ask whether a program
// belongs to the session. Under that name it can only be asked, not changed or filled.
static class SessionGroup
{
    const uint Query = 4,
        ProcessQueryLimited = 0x1000;
    const int AlreadyExists = 183;

    [StructLayout(LayoutKind.Sequential)]
    struct SECURITY_ATTRIBUTES
    {
        public int Length;
        public IntPtr Descriptor;
        public int Inherit;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateJobObjectW(ref SECURITY_ATTRIBUTES attrs, string name);

    [DllImport("advapi32", CharSet = CharSet.Unicode)]
    static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, uint revision, out IntPtr descriptor, IntPtr size);

    [DllImport("kernel32")]
    static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern IntPtr OpenJobObjectW(uint access, bool inherit, string name);

    [DllImport("kernel32")]
    static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool inside);

    [DllImport("kernel32")]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32")]
    static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);

    // with the start time, because a process id is used again
    static string Name(int shell)
    {
        IntPtr p = OpenProcess(ProcessQueryLimited, false, shell);
        if (p == IntPtr.Zero)
            return null;
        try
        {
            return GetProcessTimes(p, out long start, out _, out _, out _) ? "Local\\Chilli-session-" + shell + "-" + start : null;
        }
        finally
        {
            Native.CloseHandle(p);
        }
    }

    public static IntPtr Create(int shell)
    {
        string name = Name(shell);
        IntPtr job = name == null ? IntPtr.Zero : Named(name);
        // without a name everything works as before, only background programs are not recognised
        return job != IntPtr.Zero ? job : Native.CreateJobObjectW(IntPtr.Zero, null);
    }

    static IntPtr Named(string name)
    {
        // whoever opens it by name may only ask, also the owner (OW); the handle made here can do everything
        string user;
        using (var me = System.Security.Principal.WindowsIdentity.GetCurrent())
            user = me.User?.Value;
        if (user == null || !ConvertStringSecurityDescriptorToSecurityDescriptorW("D:(A;;0x4;;;OW)(A;;0x4;;;" + user + ")", 1, out IntPtr rights, IntPtr.Zero))
            return IntPtr.Zero;
        try
        {
            var attrs = new SECURITY_ATTRIBUTES { Length = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), Descriptor = rights };
            IntPtr job = CreateJobObjectW(ref attrs, name);
            if (job == IntPtr.Zero || Marshal.GetLastWin32Error() != AlreadyExists)
                return job;
            Native.CloseHandle(job); // somebody else has this name
            return IntPtr.Zero;
        }
        finally
        {
            LocalFree(rights);
        }
    }

    // false also for a session that an older version of the session host started
    public static bool Has(int shell, int pid)
    {
        string name = Name(shell);
        IntPtr job = name == null ? IntPtr.Zero : OpenJobObjectW(Query, false, name);
        if (job == IntPtr.Zero)
            return false;
        try
        {
            return Inside(job, shell) && Inside(job, pid);
        }
        finally
        {
            Native.CloseHandle(job); // at once: the last handle that closes ends the session
        }
    }

    static bool Inside(IntPtr job, int pid)
    {
        IntPtr p = OpenProcess(ProcessQueryLimited, false, pid);
        if (p == IntPtr.Zero)
            return false;
        try
        {
            return IsProcessInJob(p, job, out bool inside) && inside;
        }
        finally
        {
            Native.CloseHandle(p);
        }
    }
}

sealed class Pty : IDisposable
{
    const uint EXTENDED_STARTUPINFO_PRESENT = 0x80000,
        CREATE_SUSPENDED = 0x4,
        CREATE_UNICODE_ENVIRONMENT = 0x400,
        JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000,
        HANDLE_FLAG_INHERIT = 1;
    const int STARTF_USESTDHANDLES = 0x100,
        JobObjectExtendedLimitInformation = 9,
        STILL_ACTIVE = 259;
    static readonly IntPtr PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = (IntPtr)0x00020016,
        PROC_THREAD_ATTRIBUTE_HANDLE_LIST = (IntPtr)0x00020002;

    const long MaxInflight = 400000, // characters; more than this on their way to the page: reading waits
        MaxQueuedInput = 4 * 1024 * 1024;
    const int ReadBytes = 32768,
        BehindWaitMs = 50,
        DrainMs = 200,
        KeepCapacity = 1 << 16,
        MaxCapacity = 1 << 20;

    IntPtr hPC,
        job,
        hProcess;
    FileStream input,
        output;
    readonly Decoder decoder = new UTF8Encoding(false).GetDecoder(); // keeps the first half of a character that is split between two reads
    readonly StringBuilder pending = new StringBuilder(); // output nobody has taken yet; also the lock for it
    int scheduled,
        disposed;
    long inflight; // characters taken, but not yet drawn by the page
    readonly ManualResetEventSlim room = new ManualResetEventSlim(true);
    readonly object sizeLock = new object(); // a size must not be set while the console is closed
    readonly Queue<byte[]> inputQueue = new Queue<byte[]>(); // also the lock for the two below
    long queuedBytes;
    bool writing;

    public int Id;
    public event Action<Pty> HasOutput; // on the reader thread, when text is waiting
    public event Action<Pty, int> Exited;
    public int ProcessId { get; private set; }

    // env = variables on top of this program's own (null = none). errors gets what the program writes to its error output,
    // which is then not on the screen, and null at the end.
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
        commandLine = ProgPath.CommandLine(commandLine); // a full path, never a program out of some current folder
        OpenConsole(cols, rows);
        SafeFileHandle errorsRead = null,
            errorsWrite = null;
        if (errors != null && !Native.CreatePipe(out errorsRead, out errorsWrite, IntPtr.Zero, 0))
            errorsRead = errorsWrite = null;
        try
        {
            StartProgram(commandLine, cwd, env, errorsWrite);
        }
        catch
        {
            errorsRead?.Dispose();
            Cleanup();
            throw;
        }
        finally
        {
            errorsWrite?.Dispose();
        }
        if (errorsRead != null)
            new Thread(() => ReadErrors(errorsRead, errors)) { IsBackground = true, Name = "pty-err-" + id }.Start();
    }

    // Once, after HasOutput and Exited are listened to: output and an early end are not reported a second time.
    public void Start()
    {
        new Thread(ReadLoop) { IsBackground = true, Name = "pty-read-" + Id }.Start();
        WatchForEnd();
    }

    void OpenConsole(int cols, int rows)
    {
        if (
            !Native.CreatePipe(out var inRead, out var inWrite, IntPtr.Zero, 0)
            || !Native.CreatePipe(out var outRead, out var outWrite, IntPtr.Zero, 0)
        )
            throw new InvalidOperationException("CreatePipe failed " + Marshal.GetLastWin32Error());
        int result = Native.CreatePseudoConsole(new Native.COORD((short)cols, (short)rows), inRead, outWrite, 0, out hPC);
        // the console has its own copies of these two; only when ours are closed does reading see the end
        inRead.Dispose();
        outWrite.Dispose();
        input = new FileStream(inWrite, FileAccess.Write, 1, false);
        output = new FileStream(outRead, FileAccess.Read, 1, false);
        if (result == 0)
            return;
        hPC = IntPtr.Zero;
        Cleanup();
        throw new InvalidOperationException("CreatePseudoConsole failed 0x" + result.ToString("x"));
    }

    void StartProgram(string commandLine, string cwd, IDictionary<string, string> env, SafeFileHandle errorsWrite)
    {
        var start = new Native.STARTUPINFOEX();
        start.StartupInfo.cb = Marshal.SizeOf<Native.STARTUPINFOEX>();
        // "own handles", and none given: the pseudo console is used, also when the output of this program goes somewhere else
        start.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
        int count = errorsWrite == null ? 1 : 2;
        IntPtr size = IntPtr.Zero,
            block = IntPtr.Zero;
        GCHandle inherited = default;
        Native.PROCESS_INFORMATION process;
        Native.InitializeProcThreadAttributeList(IntPtr.Zero, count, 0, ref size);
        start.lpAttributeList = Marshal.AllocHGlobal(size);
        try
        {
            Native.InitializeProcThreadAttributeList(start.lpAttributeList, count, 0, ref size);
            SetAttribute(start.lpAttributeList, PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, hPC);
            if (errorsWrite != null)
            {
                // the program inherits this one handle and nothing else
                IntPtr handle = errorsWrite.DangerousGetHandle();
                Native.SetHandleInformation(handle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT);
                start.StartupInfo.hStdError = handle;
                inherited = GCHandle.Alloc(new[] { handle }, GCHandleType.Pinned);
                SetAttribute(start.lpAttributeList, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, inherited.AddrOfPinnedObject());
            }
            if (env != null)
                block = EnvBlock(env);
            bool ok = Native.CreateProcessW(
                null,
                new StringBuilder(commandLine),
                IntPtr.Zero,
                IntPtr.Zero,
                errorsWrite != null,
                EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT,
                block,
                string.IsNullOrEmpty(cwd) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : cwd,
                ref start,
                out process
            );
            int error = Marshal.GetLastWin32Error();
            if (!ok)
                throw new InvalidOperationException("CreateProcess failed " + error + " for: " + commandLine);
        }
        finally
        {
            if (block != IntPtr.Zero)
                Marshal.FreeHGlobal(block);
            Native.DeleteProcThreadAttributeList(start.lpAttributeList);
            Marshal.FreeHGlobal(start.lpAttributeList);
            if (inherited.IsAllocated)
                inherited.Free();
        }
        // it only runs once it is in the job, so nothing it starts can be outside
        job = SessionGroup.Create(process.dwProcessId);
        var limits = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION { LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE };
        Native.SetInformationJobObject(
            job,
            JobObjectExtendedLimitInformation,
            ref limits,
            Marshal.SizeOf<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()
        );
        Native.AssignProcessToJobObject(job, process.hProcess);
        Native.ResumeThread(process.hThread);
        Native.CloseHandle(process.hThread);
        hProcess = process.hProcess;
        ProcessId = process.dwProcessId;
    }

    static void SetAttribute(IntPtr list, IntPtr attribute, IntPtr value)
    {
        Native.UpdateProcThreadAttribute(list, 0, attribute, value, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero);
    }

    void WatchForEnd()
    {
        IntPtr process = hProcess;
        var ended = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(process, false) };
        ThreadPool.RegisterWaitForSingleObject(
            ended,
            (state, timedOut) =>
            {
                if (Volatile.Read(ref disposed) != 0)
                    return; // closed meanwhile: the handle may be gone
                Native.GetExitCodeProcess(process, out int code);
                Thread.Sleep(DrainMs); // the last output is still on its way
                Exited?.Invoke(this, code);
            },
            null,
            Timeout.Infinite,
            true
        );
    }

    static void ReadErrors(SafeFileHandle from, Action<string> errors)
    {
        try
        {
            using (var reader = new StreamReader(new FileStream(from, FileAccess.Read, 1, false), new UTF8Encoding(false)))
            {
                var part = new char[2048];
                int got;
                while ((got = reader.Read(part, 0, part.Length)) > 0)
                    errors(new string(part, 0, got));
            }
        }
        catch { } // the program ended
        errors(null);
    }

    // the variables of this program plus "add", as CreateProcessW wants them: sorted, a zero after each and one more at the end
    static IntPtr EnvBlock(IDictionary<string, string> add)
    {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
            all[(string)e.Key] = (string)e.Value;
        foreach (var kv in add)
            all[kv.Key] = kv.Value;
        var text = new StringBuilder();
        foreach (var kv in all)
            text.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
        text.Append('\0');
        var bytes = Encoding.Unicode.GetBytes(text.ToString());
        IntPtr block = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, block, bytes.Length);
        return block;
    }

    // for a program that may have ended before anyone listened to Exited
    public bool HasExited
    {
        get { return Volatile.Read(ref disposed) != 0 || Native.GetExitCodeProcess(hProcess, out int code) && code != STILL_ACTIVE; }
    }
    public int ExitCode
    {
        get { return Native.GetExitCodeProcess(hProcess, out int code) ? code : -1; }
    }

    // ---------------- output ----------------
    void ReadLoop()
    {
        var bytes = new byte[ReadBytes];
        var chars = new char[ReadBytes + 8];
        try
        {
            while (Volatile.Read(ref disposed) == 0)
            {
                while (Interlocked.Read(ref inflight) > MaxInflight && disposed == 0)
                {
                    room.Reset();
                    room.Wait(BehindWaitMs);
                }
                int got = output.Read(bytes, 0, bytes.Length);
                if (got <= 0)
                    break;
                int count = decoder.GetChars(bytes, 0, got, chars, 0);
                if (count == 0)
                    continue;
                lock (pending)
                    pending.Append(chars, 0, count);
                if (Interlocked.Exchange(ref scheduled, 1) == 0)
                    HasOutput?.Invoke(this);
            }
        }
        catch { } // the terminal was closed
    }

    // everything that arrived since the last time; it counts as on its way until Ack
    public string Take()
    {
        Interlocked.Exchange(ref scheduled, 0);
        string text;
        lock (pending)
        {
            text = pending.ToString();
            pending.Clear();
            if (pending.Capacity > MaxCapacity)
                pending.Capacity = KeepCapacity;
        }
        Interlocked.Add(ref inflight, text.Length);
        return text;
    }

    public bool HasPending
    {
        get
        {
            lock (pending)
                return pending.Length > 0;
        }
    }

    // never below zero: an ack can still come from a page that is gone, for output that was already written off
    public void Ack(int chars)
    {
        long now, left;
        do
        {
            now = Interlocked.Read(ref inflight);
            left = Math.Max(0, now - chars);
        } while (Interlocked.CompareExchange(ref inflight, left, now) != now);
        if (left <= MaxInflight)
            room.Set();
    }

    public long Inflight => Interlocked.Read(ref inflight);

    // ---------------- input ----------------
    // Typed text goes through a queue and a thread of its own: a program that stops reading must not hold up the session host.
    // false = not queued.
    public bool Write(string text)
    {
        if (disposed != 0 || string.IsNullOrEmpty(text))
            return false;
        var bytes = Encoding.UTF8.GetBytes(text);
        lock (inputQueue)
        {
            if (queuedBytes > MaxQueuedInput)
                return false;
            inputQueue.Enqueue(bytes);
            queuedBytes += bytes.Length;
            if (!writing)
            {
                writing = true;
                new Thread(WriteLoop) { IsBackground = true, Name = "pty-write" }.Start();
            }
        }
        return true;
    }

    // is there input the terminal has not taken yet?
    public bool WriteQueued
    {
        get
        {
            lock (inputQueue)
                return inputQueue.Count > 0 || writing;
        }
    }

    void WriteLoop()
    {
        while (true)
        {
            byte[] bytes;
            lock (inputQueue)
            {
                if (inputQueue.Count == 0 || disposed != 0)
                {
                    writing = false;
                    return;
                }
                bytes = inputQueue.Dequeue();
                queuedBytes -= bytes.Length;
            }
            try
            {
                input.Write(bytes, 0, bytes.Length);
                input.Flush();
            }
            catch
            {
                lock (inputQueue) // the terminal is gone
                {
                    writing = false;
                    inputQueue.Clear();
                    queuedBytes = 0;
                }
                return;
            }
        }
    }

    // ---------------- size and end ----------------
    public void Resize(int cols, int rows)
    {
        lock (sizeLock)
            if (hPC != IntPtr.Zero && cols > 0 && rows > 0)
                Native.ResizePseudoConsole(hPC, new Native.COORD((short)cols, (short)rows));
    }

    void Cleanup()
    {
        try
        {
            input?.Dispose();
        }
        catch { }
        try
        {
            output?.Dispose();
        }
        catch { }
        IntPtr console;
        lock (sizeLock)
        {
            console = hPC;
            hPC = IntPtr.Zero;
        }
        if (console != IntPtr.Zero)
            new Thread(() => Native.ClosePseudoConsole(console)) { IsBackground = true }.Start(); // may wait for the program
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        room.Set();
        if (job != IntPtr.Zero)
        {
            Native.TerminateJobObject(job, 0);
            Native.CloseHandle(job);
            job = IntPtr.Zero;
        }
        Cleanup();
        if (hProcess != IntPtr.Zero)
        {
            Native.CloseHandle(hProcess);
            hProcess = IntPtr.Zero;
        }
    }
}
