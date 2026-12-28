using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if !MAC
using System.Runtime.InteropServices;
using System.Text;
#endif

// Which of the files under a folder the given processes have open. macOS lists the open files of a process (libproc);
// Windows only tells who has a given file open (Restart Manager), so there the newest files are asked about one by one.
static class OpenFiles
{
#if MAC
    public static List<string> Held(ICollection<int> pids, string folder)
    {
        var held = new HashSet<string>();
        foreach (int pid in pids)
        {
            var records = MacNative.OpenRecords(pid);
            if (records == null)
                return null; // too many to list
            held.UnionWith(records);
        }
        return held.ToList();
    }
#else
    const int MaxAsked = 40,
        MoreData = 234;

    public static List<string> Held(ICollection<int> pids, string folder)
    {
        var held = new List<string>();
        if (pids.Count == 0 || !Directory.Exists(folder))
            return held;
        var newest = new DirectoryInfo(folder).EnumerateFiles("rollout-*.jsonl", SearchOption.AllDirectories)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(MaxAsked);
        foreach (var file in newest)
            if (Holders(file.FullName).Any(pids.Contains))
                held.Add(file.FullName);
        return held;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct UniqueProcess
    {
        public int Id;
        public System.Runtime.InteropServices.ComTypes.FILETIME Start;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessInfo
    {
        public UniqueProcess Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string AppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string ServiceName;
        public int ApplicationType;
        public uint AppStatus,
            SessionId;

        [MarshalAs(UnmanagedType.Bool)]
        public bool Restartable;
    }

    [DllImport("rstrtmgr", CharSet = CharSet.Unicode)]
    static extern int RmStartSession(out uint session, int flags, StringBuilder key);

    [DllImport("rstrtmgr", CharSet = CharSet.Unicode)]
    static extern int RmRegisterResources(uint session, uint files, string[] names, uint apps, IntPtr a, uint services, IntPtr s);

    [DllImport("rstrtmgr")]
    static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[] info, ref uint reasons);

    [DllImport("rstrtmgr")]
    static extern int RmEndSession(uint session);

    static IEnumerable<int> Holders(string file)
    {
        if (RmStartSession(out uint session, 0, new StringBuilder(64)) != 0)
            return new int[0];
        try
        {
            if (RmRegisterResources(session, 1, new[] { file }, 0, IntPtr.Zero, 0, IntPtr.Zero) != 0)
                return new int[0];
            uint count = 0,
                reasons = 0;
            if (RmGetList(session, out uint needed, ref count, null, ref reasons) != MoreData)
                return new int[0];
            var info = new ProcessInfo[needed];
            count = needed;
            return RmGetList(session, out needed, ref count, info, ref reasons) == 0
                ? info.Take((int)count).Select(i => i.Process.Id).ToArray()
                : new int[0];
        }
        finally
        {
            RmEndSession(session);
        }
    }
#endif
}
