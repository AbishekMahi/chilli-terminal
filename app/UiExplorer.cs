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
    const int MaxNestedItems = 500,
        GitAtOnce = 3;
    static readonly TimeSpan ProjectsLife = TimeSpan.FromMinutes(1);
    static readonly TimeSpan GitPassTime = TimeSpan.FromSeconds(20);
    readonly System.Threading.SemaphoreSlim gitPass = new System.Threading.SemaphoreSlim(1);

    // only touched while gitPass is held
    (string cwd, DateTime at, List<(string name, GitTrust.Repo repo)> list, bool more) projects;

    sealed class GitState
    {
        public string Branch = "",
            Why,
            Top = "";
        public bool Ok,
            NoGit;
        public object Ask;
        public List<object> Items = new List<object>();
    }

    GitState GitStateOf(string cwd)
    {
        var g = new GitState();
        try
        {
            if (!SafePath.IsLocalDrivePath(cwd))
                return g;
            string status = GitSafe.Status(cwd, GitTrust.Has, out g.Why, out var repo);
            if (repo != null)
                g.Top = repo.Top;
            if (g.Why == "ask")
                g.Ask = new { top = g.Top, nonce = GitAskTicket(repo) };
            if (status == null)
                return g;
            g.Ok = true;
            if (status.StartsWith("## ", StringComparison.Ordinal))
                g.Branch = status.Split('\0')[0].Substring(3).Split("...")[0];
            var dirs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in GitSafe.Entries(status))
                if (GitSafe.Inside(g.Top, entry.path, dirs) != null)
                    g.Items.Add(new { s = entry.s, p = entry.path }); // a name outside the folder is never shown
        }
        catch (Exception e)
        {
            g.NoGit = GitSafe.IsMissing(e);
        }
        return g;
    }

    // One folder at a time: with many slow projects the passes would pile up. fresh = the user pressed refresh: look for the
    // projects again.
    async Task GitStatus(int rid, string cwd, bool fresh)
    {
        await gitPass.WaitAsync();
        try
        {
            GitStatusNow(rid, cwd, fresh);
        }
        finally
        {
            gitPass.Release();
        }
    }

    void GitStatusNow(int rid, string cwd, bool fresh)
    {
        var end = DateTime.UtcNow + GitPassTime;
        var main = GitStateOf(cwd);
        if (fresh || projects.list == null || projects.cwd != cwd || DateTime.UtcNow - projects.at > ProjectsLife)
        {
            var found = GitProjects.Under(cwd, out bool m);
            projects = (cwd, DateTime.UtcNow, found, m);
        }
        var (_, _, list, more) = projects;
        var states = new GitState[list.Count];
        Parallel.For(
            0,
            list.Count,
            new ParallelOptions { MaxDegreeOfParallelism = GitAtOnce },
            i => states[i] = DateTime.UtcNow < end ? GitStateOf(list[i].repo.Top) : new GitState { Top = list[i].repo.Top, Why = "late" }
        );
        PostLater(
            new
            {
                t = "git",
                rid,
                cwd,
                ok = main.Ok,
                branch = main.Branch,
                items = main.Items,
                noGit = main.NoGit || states.Any(x => x.NoGit),
                why = main.Why,
                top = main.Top,
                ask = main.Ask,
                // a project that was moved since the search is in another repository now, or in none
                repos = states
                    .Select((g, i) => (g, list[i].name, list[i].repo.Top))
                    .Where(x => x.g.Top == x.Top)
                    .Select(x => new
                    {
                        x.name,
                        top = x.Top,
                        ok = x.g.Ok,
                        branch = x.g.Branch,
                        items = x.g.Items.Take(MaxNestedItems),
                        count = x.g.Items.Count,
                        why = x.g.Why,
                        ask = x.g.Ask,
                    }),
                more,
            }
        );
    }
}
