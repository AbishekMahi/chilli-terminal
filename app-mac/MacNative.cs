using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// The functions of native/chillipty.c, the C library and the Objective-C runtime that Chilli calls.
static class MacNative
{
    const string Lib = "libchillipty.dylib";
    const int MaxPath = 4200,
        MaxProgramPath = 4096, // macOS refuses a larger buffer
        MaxArguments = 256 * 1024,
        MaxProcesses = 8192,
        VolumeIdSize = 16,
        OtherComputer = -2;

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct Proc
    {
        public int Pid,
            Parent,
            Sid;
        public fixed byte Name[64];
    }

    [DllImport(Lib)]
    public static extern int chilli_pty_spawn(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        IntPtr[] argv,
        IntPtr[] envp,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string cwd,
        int cols,
        int rows,
        int errfd,
        out int master
    );

    // man getxattr; options 0 follows a link
    [DllImport("libSystem.dylib", SetLastError = true)]
    static extern nint getxattr(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        IntPtr value,
        nint size,
        uint position,
        int options
    );

    const int NoFollow = 1,
        NoSuchAttribute = 93; // XATTR_NOFOLLOW, ENOATTR

    // of the file itself or of what a link points to; anything that cannot be told counts as "has it"
    public static bool HasAttribute(string path, string name)
    {
        foreach (int options in new[] { 0, NoFollow })
            if (getxattr(path, name, IntPtr.Zero, 0, 0, options) >= 0 || Marshal.GetLastPInvokeError() != NoSuchAttribute)
                return true;
        return false;
    }

    [DllImport(Lib)]
    public static extern int chilli_pty_resize(int master, int cols, int rows);

    [DllImport(Lib)]
    public static extern int chilli_wait(int pid);

    [DllImport(Lib)]
    public static extern int chilli_proc(int pid, out int ppid, out int uid, out long start);

    [DllImport(Lib)]
    public static extern long chilli_footprint(int pid);

    [DllImport(Lib)]
    public static extern int chilli_peer(int fd, out int pid, out int uid);

    [DllImport(Lib)]
    static extern int chilli_path(int pid, byte[] buf, int cap);

    [DllImport(Lib)]
    static extern int chilli_open_records(int pid, byte[] buf, int cap);

    // the .jsonl files a process has open, null when there are too many to list
    public static string[] OpenRecords(int pid)
    {
        var buf = new byte[64 * 1024];
        int n = chilli_open_records(pid, buf, buf.Length);
        return n < 0 ? null
            : n == 0 ? new string[0] : System.Text.Encoding.UTF8.GetString(buf, 0, n).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    [DllImport(Lib)]
    static extern unsafe int chilli_procs(Proc* list, int cap);

    [DllImport(Lib)]
    static extern int chilli_final(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string dir,
        byte[] path,
        int cap,
        byte[] volume,
        out ulong inode,
        out long born
    );

    // The real path of a folder with links and letter case resolved, "" = on another computer, null = cannot be told.
    public static string Final(string dir, out string id)
    {
        id = "";
        var p = new byte[MaxPath];
        var v = new byte[VolumeIdSize];
        int n = chilli_final(dir, p, p.Length, v, out ulong ino, out long born);
        if (n == OtherComputer)
            return "";
        if (n <= 0)
            return null;
        id = Convert.ToHexString(v).ToLowerInvariant() + ":" + ino.ToString("x") + ":" + born.ToString("x");
        return Encoding.UTF8.GetString(p, 0, n);
    }

    [DllImport(Lib)]
    public static extern int chilli_kill_session(int sid, int sig);

    [DllImport(Lib)]
    public static extern uint chilli_awake([MarshalAs(UnmanagedType.LPUTF8Str)] string why, int screen);

    [DllImport(Lib)]
    public static extern int chilli_awake_end(uint id);

    [DllImport(Lib)]
    public static extern int chilli_plugged();

    // ---- the computer (app/SystemReader.cs) ----
    const int MaxDisks = 32;

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct Disk
    {
        public long Total,
            Free;
        public fixed byte Mount[1024];
    }

    [DllImport(Lib)]
    public static extern int chilli_cpu(out long busy, out long total);

    [DllImport(Lib)]
    public static extern int chilli_vm(long[] parts);

    [DllImport(Lib)]
    public static extern long chilli_number([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Lib)]
    static extern int chilli_text([MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] buf, int cap);

    [DllImport(Lib)]
    public static extern int chilli_swap(out long used, out long total);

    [DllImport(Lib)]
    public static extern long chilli_uptime();

    [DllImport(Lib)]
    public static extern int chilli_usage(int pid, out long cpuNs, out long startUs);

    [DllImport(Lib)]
    static extern unsafe int chilli_disks(Disk* list, int cap);

    [DllImport(Lib)]
    public static extern int chilli_battery(out int percent, out int state);

    [DllImport(Lib)]
    static extern int chilli_model(byte[] buf, int cap);

    [DllImport(Lib)]
    public static extern int chilli_gpu_cores();

    const int MaxText = 256;

    public static string SystemText(string name)
    {
        var b = new byte[MaxText];
        int n = chilli_text(name, b, b.Length);
        return n > 0 ? Encoding.UTF8.GetString(b, 0, n) : null;
    }

    public static string Model()
    {
        var b = new byte[MaxText];
        int n = chilli_model(b, b.Length);
        return n > 0 ? Encoding.UTF8.GetString(b, 0, n) : null;
    }

    public static unsafe List<(string Mount, long Total, long Free)> Disks()
    {
        var all = new List<(string, long, long)>();
        var buf = new Disk[MaxDisks];
        fixed (Disk* p = buf)
        {
            int n = chilli_disks(p, buf.Length);
            for (int i = 0; i < n; i++)
                all.Add((Marshal.PtrToStringUTF8((IntPtr)p[i].Mount), p[i].Total, p[i].Free));
        }
        return all;
    }

    [DllImport("libc")]
    public static extern int getuid();

    [DllImport("libc")]
    public static extern int getppid();

    [DllImport(Lib)]
    static extern int chilli_parents(int[] pids, int[] parents, int cap);

    // every process with its parent, -1 = the parent cannot be read; null = the processes could not be listed
    public static List<(int Pid, int Parent)> Parents()
    {
        var pids = new int[MaxProcesses];
        var parents = new int[MaxProcesses];
        int n = chilli_parents(pids, parents, MaxProcesses);
        if (n <= 0)
            return null;
        var all = new List<(int, int)>(n);
        for (int i = 0; i < n; i++)
            all.Add((pids[i], parents[i]));
        return all;
    }

    [DllImport("libc")]
    public static extern int close(int fd);

    [DllImport("libc")]
    public static extern int pipe(int[] fds);

    [DllImport(Lib)]
    static extern int chilli_detach(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string arg,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string more
    );

    // from a private copy of the app, told which window it serves; from the app itself when no copy can be made
    public static void StartHost(string exe)
    {
        string window = PathOf(Environment.ProcessId),
            copy = MacHostCopy.Prepare(window, typeof(MacNative).Assembly.GetName().Version.ToString(3));
        int pid =
            copy != null ? chilli_detach(copy, "--daemon", MacHostCopy.WindowArgument + window) : chilli_detach(exe, "--daemon", null);
        if (pid <= 0)
            return;
        // somebody has to wait for it, or it stays in the process list after it ends
        new Thread(() => chilli_wait(pid), 256 * 1024) { IsBackground = true, Name = "host-wait" }.Start();
    }

    [DllImport(Lib)]
    static extern int chilli_args(int pid, byte[] buf, int cap);

    [DllImport(Lib)]
    public static extern long chilli_free();

    public static int FreeMb()
    {
        long b = chilli_free();
        return b < 0 ? -1 : (int)Math.Min(int.MaxValue, b >> 20);
    }

    // the words a process was started with; null = not readable
    public static string[] Words(int pid)
    {
        var b = new byte[MaxArguments];
        int n = chilli_args(pid, b, b.Length);
        return n <= 0 ? null : Encoding.UTF8.GetString(b, 0, n).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    // The words a process was started with, each in double quotes as the shared rules expect; null = not readable.
    public static string CommandLine(int pid)
    {
        var b = new byte[MaxArguments];
        int n = chilli_args(pid, b, b.Length);
        if (n <= 0)
            return null;
        var sb = new StringBuilder();
        foreach (var w in Encoding.UTF8.GetString(b, 0, n).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (w.IndexOf('"') >= 0)
                return null;
            sb.Append(sb.Length > 0 ? " " : "").Append('"').Append(w).Append('"');
        }
        return sb.ToString();
    }

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr sel_registerName(string n);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    static extern bool Has(IntPtr o, IntPtr sel, IntPtr arg);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    static extern byte GetBool(IntPtr o, IntPtr sel);

    // 1 or 0, or -1 when the object does not know the question.
    public static int Ask(IntPtr o, string name)
    {
        IntPtr s = sel_registerName(name);
        return Has(o, sel_registerName("respondsToSelector:"), s) ? GetBool(o, s) : -1;
    }

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    static extern void SetBool(IntPtr o, IntPtr sel, [MarshalAs(UnmanagedType.I1)] bool v);

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr objc_getClass(string n);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    static extern IntPtr Send(IntPtr o, IntPtr sel, IntPtr arg);

    // The store of a web view sends everything through this proxy. The library for .NET has no call for it. False: not possible.
    public static bool UseProxy(IntPtr store, IntPtr proxy)
    {
        IntPtr s = sel_registerName("setProxyConfigurations:");
        if (!Has(store, sel_registerName("respondsToSelector:"), s))
            return false;
        IntPtr list = Send(objc_getClass("NSArray"), sel_registerName("arrayWithObject:"), proxy);
        if (list == IntPtr.Zero)
            return false;
        Send(store, s, list);
        return true;
    }

    [DllImport("libc")]
    static extern int getsid(int pid);

    // The program that leads the terminal session of this one, or 0.
    public static int TerminalOf(int pid)
    {
        int lead = pid > 0 ? getsid(pid) : 0;
        return lead > 1 ? lead : 0;
    }

    // For hidden test windows only: macOS slows down a page that is on no screen.
    public static void KeepDrawing(IntPtr web)
    {
        IntPtr s = sel_registerName("_setWindowOcclusionDetectionEnabled:");
        if (Has(web, sel_registerName("respondsToSelector:"), s))
            SetBool(web, s, false);
    }

    public const int HUP = 1,
        KILL = 9;

    public static string PathOf(int pid)
    {
        var b = new byte[MaxProgramPath];
        int n = chilli_path(pid, b, b.Length);
        return n > 0 ? Encoding.UTF8.GetString(b, 0, n) : null;
    }

    public static unsafe List<MemInfo.P> Processes()
    {
        var res = new List<MemInfo.P>();
        var buf = new Proc[MaxProcesses];
        fixed (Proc* p = buf)
        {
            int n = chilli_procs(p, buf.Length);
            for (int i = 0; i < n; i++)
                res.Add(
                    new MemInfo.P
                    {
                        Id = p[i].Pid,
                        Parent = p[i].Parent,
                        Name = Canonical(Marshal.PtrToStringUTF8((IntPtr)p[i].Name), p[i].Pid),
                    }
                );
        }
        return res;
    }

    // "claude.exe" for Claude Code, whose program file is called after its version
    // (~/.local/share/claude/versions/2.1.355).
    internal static string Canonical(string name, int pid)
    {
        // a login shell is "-zsh"
        name = (name ?? "").TrimStart('-');
        if (name.Length > 0 && char.IsDigit(name[0]))
        {
            string path = PathOf(pid);
            if (path != null && path.Contains("/claude/versions/", StringComparison.Ordinal))
                name = "claude";
        }
        return name + ".exe";
    }
}
