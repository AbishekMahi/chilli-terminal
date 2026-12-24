using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// The side panels: folder lists that follow the disk, the search for file names, and git changes.
partial class MainForm
{
    const int MaxWatchers = 20,
        WatchQuietMs = 200,
        WatchBufferBytes = 16384,
        MaxListed = 3000,
        MaxFound = 150,
        MaxVisited = 60000;

    static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        "node_modules",
        ".next",
        ".turbo",
        "dist",
        "bin",
        "obj",
        ".cache",
        "__pycache__",
    };

    // one watcher for each folder that is shown (the root and the open ones)
    readonly Dictionary<string, FileSystemWatcher> watchers = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
    Debouncer watchDeb;
    int searchRid; // the newest search; older ones stop

    // ---------------- folders that follow the disk ----------------
    void SetWatches(List<string> asked)
    {
        var wanted = WatchPlan.Wanted(asked, MaxWatchers);
        var failed = wanted.FindAll(dir => !LocalDrive.IsLocalDisk(dir) || !Directory.Exists(dir));
        wanted.RemoveAll(failed.Contains);
        watchDeb ??= new Debouncer(WatchQuietMs, dir => ListDir(0, dir));
        WatchPlan.Diff(watchers.Keys, wanted, out var add, out var remove);
        foreach (string dir in remove)
        {
            StopWatcher(dir);
            watchDeb.Cancel(dir);
        }
        foreach (string dir in add)
            try
            {
                watchers[dir] = Watch(dir);
            }
            catch
            {
                failed.Add(dir);
            }
        PostNow(
            new
            {
                t = "watching",
                paths = watchers.Keys.ToArray(),
                failed,
            }
        );
    }

    FileSystemWatcher Watch(string dir)
    {
        var w = new FileSystemWatcher(dir)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            InternalBufferSize = WatchBufferBytes,
        };
        var changes = watchDeb;
        w.Created += (s, e) => changes.Fire(dir);
        w.Deleted += (s, e) => changes.Fire(dir);
        w.Renamed += (s, e) => changes.Fire(dir);
        w.Error += (s, e) =>
            OnUi(() =>
            {
                if (!watchers.TryGetValue(dir, out var current) || current != w)
                    return;
                StopWatcher(dir);
                PostNow(new { t = "watchErr", path = dir });
            });
        try
        {
            w.EnableRaisingEvents = true;
        }
        catch
        {
            w.Dispose();
            throw;
        }
        return w;
    }

    void StopWatcher(string dir)
    {
        try
        {
            watchers[dir].Dispose();
        }
        catch { }
        watchers.Remove(dir);
    }

    void StopWatchers()
    {
        foreach (string dir in watchers.Keys.ToArray())
            StopWatcher(dir);
        try
        {
            watchDeb?.Dispose();
        }
        catch { }
        watchDeb = null;
    }

    // ---------------- lists ----------------
    void ListDir(int rid, string path)
    {
        var items = new List<object>();
        try
        {
            if (!SafePath.IsLocalDrivePath(path))
                throw new IOException("not a local path");
            var dirs = new List<string>();
            var files = new List<string>();
            foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.Hidden) != 0 && !entry.Name.StartsWith('.'))
                    continue; // what the system hides; names with a dot (.claude) are shown
                (entry is DirectoryInfo ? dirs : files).Add(entry.Name);
                if (dirs.Count + files.Count > MaxListed)
                    break;
            }
            dirs.Sort(StringComparer.OrdinalIgnoreCase);
            files.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string name in dirs)
                items.Add(new { n = name, d = true });
            foreach (string name in files)
                items.Add(new { n = name, d = false });
        }
        catch { } // not readable: an empty list
        PostLater(
            new
            {
                t = "ls",
                rid,
                path,
                items,
            }
        );
    }

    void SearchFiles(int rid, string root, string text)
    {
        var items = new List<object>();
        int visited = 0;
        try
        {
            if (!SafePath.IsLocalDrivePath(root))
                throw new IOException("not a local path");
            var open = new Stack<string>();
            open.Push(root);
            while (open.Count > 0 && items.Count < MaxFound && visited < MaxVisited && searchRid == rid)
            {
                IEnumerable<FileSystemInfo> entries;
                try
                {
                    entries = new DirectoryInfo(open.Pop()).EnumerateFileSystemInfos();
                }
                catch
                {
                    continue; // no access
                }
                foreach (var entry in entries)
                {
                    visited++;
                    bool isDir = entry is DirectoryInfo;
                    if (isDir && SkipDirs.Contains(entry.Name))
                        continue;
                    if (text.Length > 0 && entry.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
                    {
                        items.Add(new { p = entry.FullName.Substring(root.Length).TrimStart(Os.Sep), d = isDir });
                        if (items.Count >= MaxFound)
                            break;
                    }
                    if (isDir)
                        open.Push(entry.FullName);
                }
            }
        }
        catch { } // what was found so far is shown
        if (searchRid == rid)
            PostLater(
                new
                {
                    t = "search",
                    rid,
                    items,
                }
            );
    }

    // which of these files exist: only those become links in the terminal
    void FindExisting(int id, List<string> paths)
    {
        var ok = paths.FindAll(path => SafePath.IsLocalDrivePath(path) && File.Exists(path));
        PostLater(
            new
            {
                t = "exists",
                id,
                paths,
                ok,
            }
        );
    }

    // Which of these files and folders are there: ends a printed path with spaces at the right word. Terminal output decides what is
    // asked, so only disks of this computer are looked at, and at most this many paths.
    const int MaxOnDisk = 150;

    void FindOnDisk(int id, List<string> paths)
    {
        var ok = paths
            .Take(MaxOnDisk)
            .Where(path => SafePath.IsPlainFilePath(path) && LocalDrive.IsLocalDisk(path) && (File.Exists(path) || Directory.Exists(path)))
            .ToList();
        PostLater(
            new
            {
                t = "onDisk",
                id,
                ok,
            }
        );
    }

    // ---------------- git ----------------
    // Asked again and again while the Changes panel is open. Git runs only in a repository the user allowed (GitTrust), and then
    // with its hooks, filters, file monitor and network switched off (GitSafe).
    void GitStatus(int rid, string cwd)
    {
        var items = new List<object>();
        string branch = "",
            why = null,
            top = "";
        bool ok = false,
            noGit = false;
        object ask = null;
        try
        {
            if (SafePath.IsLocalDrivePath(cwd))
            {
                string status = GitSafe.Status(cwd, GitTrust.Has, out why, out var repo);
                if (repo != null)
                    top = repo.Top;
                if (why == "ask")
                    ask = new { top, nonce = GitAskTicket(repo) };
                if (status != null)
                {
                    ok = true;
                    if (status.StartsWith("## ", StringComparison.Ordinal))
                        branch = status.Split('\0')[0].Substring(3).Split("...")[0];
                    var dirs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in GitSafe.Entries(status))
                        if (GitSafe.Inside(top, entry.path, dirs) != null)
                            items.Add(new { s = entry.s, p = entry.path }); // a name outside the folder is never shown
                }
            }
        }
        catch (Exception e)
        {
            noGit = GitSafe.IsMissing(e);
        }
        PostLater(
            new
            {
                t = "git",
                rid,
                ok,
                branch,
                items,
                noGit,
                why,
                top,
                ask,
            }
        );
    }
}
