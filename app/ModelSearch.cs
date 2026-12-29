using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

// Finds the models outside of the usual folders. Three ways: Spotlight knows every file name of a Mac at once; on Windows a short
// look through the folders where people put things; and, when the user asks for it, every folder of this computer. No window code.
static class ModelSearch
{
    public const int MaxFound = 200;
    const int QuickDepth = 6,
        QuickMs = 5000,
        FullDepth = 40,
        MaxFolders = 5000000,
        MaxWorkers = 8,
        SpotlightMs = 10000;

    // copies of the system and of programs, a great many small files, and on a Mac folders of other apps, which it would ask about
    static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules",
        ".git",
        ".Trash",
        ".Trashes",
        ".Spotlight-V100",
        ".fseventsd",
        "$Recycle.Bin",
        "System Volume Information",
        "WinSxS",
        "Backups.backupdb",
    };
    static readonly HashSet<string> NeverMac = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Containers",
        "Group Containers",
        "Mobile Documents", // files that are only in the cloud
        "CloudStorage",
    };
    static readonly HashSet<string> NotQuick = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "AppData",
        "Windows",
        "ProgramData",
        "Program Files",
        "Program Files (x86)",
        "Users", // the home folder is looked at by itself
    };

    static bool Skips(DirectoryInfo dir, bool quick)
    {
        string name = dir.Name;
        return Never.Contains(name)
            || quick && (NotQuick.Contains(name) || name.StartsWith('.'))
            || !Os.Mac && name.Equals("Windows", StringComparison.OrdinalIgnoreCase) && dir.Parent?.Parent == null
            || Os.Mac && (NeverMac.Contains(name) && dir.Parent?.Name == "Library" || name.EndsWith(".photoslibrary", StringComparison.OrdinalIgnoreCase));
    }

    // The nearest folders first, so that a short look finds what is easy to find. Links to folders are not followed.
    // looked: the number of folders so far. False = it was stopped or ran out of time.
    public static bool Walk(
        IEnumerable<string> roots,
        bool quick,
        Action<string> found,
        Action<int> looked,
        CancellationToken stop,
        long minSize = ModelFinder.MinSize,
        int quickMs = QuickMs
    )
    {
        var names = Os.Mac ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var level = roots.Distinct(names).ToList();
        var seen = new HashSet<string>(level.Select(Os.NoEnd), names);
        seen.UnionWith(NetworkMounts());
        var many = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 2, 2, MaxWorkers) };
        long end = Environment.TickCount64 + quickMs;
        int folders = 0,
            models = 0;
        var gate = new object();
        bool Over() =>
            stop.IsCancellationRequested || quick && Environment.TickCount64 > end || Volatile.Read(ref folders) >= MaxFolders || Volatile.Read(ref models) >= MaxFound;

        // most of the time goes into waiting for the disk, so many folders are read at once
        for (int depth = 0; level.Count > 0; depth++)
        {
            bool last = depth >= (quick ? QuickDepth : FullDepth);
            var next = new ConcurrentBag<string>();
            Parallel.ForEach(
                Partitioner.Create(level, EnumerablePartitionerOptions.NoBuffering),
                many,
                (dir, loop) =>
                {
                    if (Over())
                    {
                        loop.Stop();
                        return;
                    }
                    int n = Interlocked.Increment(ref folders);
                    if (n % 64 == 1)
                        lock (gate)
                            looked(n);
                    try
                    {
                        foreach (var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                            if (item is DirectoryInfo sub)
                            {
                                if (
                                    !last
                                    && !Skips(sub, quick)
                                    && ((sub.Attributes & FileAttributes.ReparsePoint) == 0 || sub.LinkTarget == null)
                                    && !seen.Contains(sub.FullName)
                                )
                                    next.Add(sub.FullName);
                            }
                            else if (item.Name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && ModelFinder.Fits(item.FullName, minSize) != null)
                                lock (gate)
                                    if (models < MaxFound && !stop.IsCancellationRequested)
                                    {
                                        models++;
                                        found(item.FullName);
                                    }
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is System.Security.SecurityException)
                    {
                        // not ours to read
                    }
                }
            );
            if (Over())
                break;
            level = next.ToList();
        }
        lock (gate)
            looked(folders);
        return !stop.IsCancellationRequested && (models >= MaxFound || !Over());
    }

    // a folder can be a share of another computer
    static IEnumerable<string> NetworkMounts()
    {
        try
        {
            return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Network).Select(d => Os.NoEnd(d.RootDirectory.FullName)).ToList();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return new string[0];
        }
    }

    // The drives in this computer and those that are plugged in, never one of the network
    public static List<string> Roots(string home)
    {
        var list = new List<string> { home };
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                string at = d.RootDirectory.FullName;
                if ((d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable) && d.IsReady && (!Os.Mac || at.StartsWith("/Volumes/", StringComparison.Ordinal)))
                    list.Add(at);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // it was just taken out
        if (Os.Mac)
            list.AddRange(new[] { "/Users/Shared", "/opt", "/usr/local", "/Applications", "/Library/Application Support" });
        return list;
    }

    // What the names in the index of the Mac say; each one is checked like a file that was found by looking.
    public static List<string> Spotlight(long minSize = ModelFinder.MinSize)
    {
        string text = ProgRead.Text("/usr/bin/mdfind", SpotlightMs, "-0", "kMDItemFSName == \"*.gguf\"c");
        return Listed(text, minSize);
    }

    public static List<string> Listed(string text, long minSize)
    {
        return (text ?? "").Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(p => !NotAsked(p) && ModelFinder.Fits(p, minSize) != null).Take(MaxFound).ToList();
    }

    // Nobody clicked for these, so nothing that is thrown away, in the cloud or of another app is opened
    static bool NotAsked(string path)
    {
        return new[] { "/.Trash/", "/.Trashes/", "/Library/Containers/", "/Library/Group Containers/", "/Library/Mobile Documents/", "/Library/CloudStorage/" }.Any(x =>
            path.Contains(x, StringComparison.OrdinalIgnoreCase)
        );
    }
}
