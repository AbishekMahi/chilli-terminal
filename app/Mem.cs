using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

// The running processes: which belong to a session, how much memory they use, and giving memory back. "Private" memory is what a
// process really owns; the working set also counts shared pages.
static class MemInfo
{
    const int MaxTree = 400,
        MaxDepth = 20;

    public struct P
    {
        public int Id,
            Parent;
        public string Name;
    }

#if MAC
    public static List<P> Snapshot()
    {
        return MacNative.Processes();
    }

    public static long Priv(int id)
    {
        return Math.Max(0, MacNative.chilli_footprint(id));
    } // the number Activity Monitor shows

    // A Mac gives no way to move another process out of RAM, so there is no "Free memory" button (web/memory.js). Measured
    // after heavy output: a click freed 0 to 40 MB of the window, which it lets go of by itself within two minutes anyway,
    // and nothing of the page or the session host (malloc_zone_pressure_relief: 0 bytes).
    public static void Trim(IEnumerable<int> ids)
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
    } // macOS compresses idle memory by itself
#else
    const uint SnapProcesses = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32
    {
        public uint dwSize,
            cntUsage,
            th32ProcessID;
        public UIntPtr th32DefaultHeapID;
        public uint th32ModuleID,
            cntThreads,
            th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32", SetLastError = true)]
    static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern bool Process32FirstW(IntPtr h, ref PROCESSENTRY32 e);

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern bool Process32NextW(IntPtr h, ref PROCESSENTRY32 e);

    [DllImport("kernel32")]
    static extern bool CloseHandle(IntPtr h);

    [DllImport("psapi")]
    static extern bool EmptyWorkingSet(IntPtr h);

    public static List<P> Snapshot()
    {
        var all = new List<P>();
        IntPtr snapshot = CreateToolhelp32Snapshot(SnapProcesses, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
            return all;
        try
        {
            var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            for (bool ok = Process32FirstW(snapshot, ref e); ok; ok = Process32NextW(snapshot, ref e))
                all.Add(
                    new P
                    {
                        Id = (int)e.th32ProcessID,
                        Parent = (int)e.th32ParentProcessID,
                        Name = e.szExeFile,
                    }
                );
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return all;
    }

    public static long Priv(int id)
    {
        try
        {
            using (var p = Process.GetProcessById(id))
                return p.PrivateMemorySize64;
        }
        catch
        {
            return 0;
        }
    }
#endif

    // a process and everything it started (a shell, the node processes of a Claude session, ...)
    public static List<int> Tree(int root, List<P> all)
    {
        var tree = new List<int> { root };
        var seen = new HashSet<int> { root };
        var children = new Dictionary<int, List<int>>();
        foreach (var p in all)
        {
            if (p.Id == p.Parent)
                continue;
            if (!children.TryGetValue(p.Parent, out var list))
                children[p.Parent] = list = new List<int>();
            list.Add(p.Id);
        }
        for (int i = 0; i < tree.Count && tree.Count < MaxTree; i++)
            if (children.TryGetValue(tree[i], out var list))
                foreach (int child in list)
                    if (seen.Add(child))
                        tree.Add(child);
        return tree;
    }

    // Is this program (or the one that started it) the only thing its shell runs? Then it is not in the background behind
    // another program that prints. Console helpers do not count.
    // Not a proof: a program whose starter has ended, or one that Claude itself runs, is not seen here.
    public static bool Alone(int root, int id, List<P> all)
    {
        for (int step = 0; step < MaxDepth; step++)
        {
            // from the program up to the shell: nobody on the way runs anything else
            if (id == root)
                return true;
            int current = id,
                at = all.FindIndex(p => p.Id == current);
            if (at < 0)
                return false;
            P me = all[at];
            if (me.Parent == me.Id)
                return false;
            if (
                all.FindAll(p =>
                    p.Parent == me.Parent
                    && p.Id != me.Parent
                    && !p.Name.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase)
                    && !p.Name.Equals("OpenConsole.exe", StringComparison.OrdinalIgnoreCase)
                ).Count != 1
            )
                return false;
            id = me.Parent;
        }
        return false;
    }

#if !MAC
    // moves idle pages out of RAM; they return on demand, nothing is lost
    public static void Trim(IEnumerable<int> ids)
    {
        foreach (int id in ids)
            try
            {
                using (var p = Process.GetProcessById(id))
                    EmptyWorkingSet(p.Handle);
            }
            catch { }
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        try
        {
            using (var me = Process.GetCurrentProcess())
                EmptyWorkingSet(me.Handle);
        }
        catch { }
    }
#endif
}
