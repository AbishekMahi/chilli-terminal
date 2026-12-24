using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

// Which files of a folder changed since a moment, for "While you were away". In a git folder: git status and the
// files of newer commits; elsewhere a limited walk over the file times.
// Git runs only through GitSafe.cs, and only with commands that start no pager, no diff program and no connection.
static class AwayFacts
{
    public const int MaxFiles = 500,
        MaxVisit = 20000,
        WalkMs = 1500;

    public class FileFact
    {
        public string path { get; set; }
        public string s { get; set; }
        public long at { get; set; }
    }

    public class FolderFacts
    {
        // the folder could be checked
        public bool ok { get; set; }
        public bool git { get; set; }

        // the user has not allowed git here: file times only
        public bool ask { get; set; }

        // there may be more than is listed
        public bool cut { get; set; }
        public int commits { get; set; }
        public List<FileFact> files { get; set; } = new List<FileFact>();
    }

    static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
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
        ".venv",
        "venv",
        "target",
        ".gradle",
        ".pytest_cache",
        "coverage",
        "$RECYCLE.BIN",
        "System Volume Information",
    };
    const int GitMs = 3000,
        StatusMs = 5000,
        DiffMs = 4000;

    // the id git gives to an empty folder
    const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    public static long Ms(DateTime utc)
    {
        return new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
    }

    public static FolderFacts Folder(string cwd, long sinceMs, Func<GitTrust.Repo, bool> allowed)
    {
        var f = new FolderFacts();
        try
        {
            if (!SafePath.IsLocalDrivePath(cwd) || !Directory.Exists(cwd))
                return f;
        }
        catch
        {
            return f;
        }
        try
        {
            if (Git(cwd, sinceMs, allowed, f))
                return f;
        }
        catch
        {
            // no git, or it failed: use the file times
        }
        f = new FolderFacts { ask = f.ask };
        try
        {
            if (!TooBroad(cwd))
                Walk(cwd, sinceMs, f);
        }
        catch
        {
            f.ok = false;
        }
        return f;
    }

    // A drive root, the home folder or anything above it: that is the whole computer, not a project.
    public static bool TooBroad(string dir)
    {
        if (Os.Mac)
        {
            // "/", "/Users", a whole disk below /Volumes, the home folder
            string m = Path.GetFullPath(dir).TrimEnd('/') + "/",
                h = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('/') + "/";
            int parts = m.Count(c => c == '/') - 1;
            return parts < 2
                || parts == 2 && m.StartsWith("/Volumes/", StringComparison.OrdinalIgnoreCase)
                || h.StartsWith(m, StringComparison.OrdinalIgnoreCase);
        }
        string d = Path.GetFullPath(dir).TrimEnd('\\', '/') + "\\";
        if (d.Length <= 3)
            return true;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var x in new[] { home, win })
            if (!string.IsNullOrEmpty(x) && (x.TrimEnd('\\') + "\\").StartsWith(d, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    static bool Git(string cwd, long sinceMs, Func<GitTrust.Repo, bool> allowed, FolderFacts f)
    {
        if (GitTrust.Find(cwd, out var r) != null || r == null)
            return false;
        if (allowed == null || !allowed(r))
        {
            f.ask = true;
            return false;
        }
        string top = r.Top;
        var env = GitSafe.NoNet;
        if (GitSafe.Prepare(r, env) != null)
            return false;
        string Run(int ms, out int x, params string[] a)
        {
            return GitSafe.Run(GitSafe.Args(r, a), GitSafe.NoNet, ms, out x, avoid: top);
        }
        string st = GitSafe.Run(GitSafe.StatusArgs(r), env, StatusMs, out int sx, avoid: top);
        if (sx != 0 || st == null)
            return false;
        f.git = true;
        f.ok = true;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sw = Stopwatch.StartNew();
        int visited = 0;
        var dirs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in ParseStatus(st))
        {
            string full = GitSafe.Inside(top, e.path, dirs);
            if (full == null)
                continue;
            // a new folder is one line
            if (e.s == "A" && e.path.EndsWith("/"))
            {
                WalkInto(full, sinceMs, f, seen, sw, ref visited);
                continue;
            }
            Add(f, seen, full, e.s);
            if (f.files.Count >= MaxFiles)
            {
                f.cut = true;
                break;
            }
        }
        // files that were changed and committed are no longer in git status
        string head = Run(GitMs, out int hx, "rev-parse", "--verify", "-q", "HEAD");
        if (hx == 0 && IsSha(head = (head ?? "").Trim()))
        {
            string bas = Run(GitMs, out int bx, "rev-list", "-1", "--min-age=" + sinceMs / 1000, head, "--");
            bas = (bas ?? "").Trim();
            if (bx != 0)
                f.cut = true;
            else if (bas != head)
            {
                // every commit is newer: compare with nothing
                bool first = bas.Length == 0;
                if (first)
                    bas = head.Length == 40 ? EmptyTree : "";
                if (!IsSha(bas))
                    f.cut = true;
                else
                {
                    string cnt = Run(GitMs, out int cx, "rev-list", "--count", first ? head : bas + ".." + head, "--");
                    if (cx == 0 && int.TryParse((cnt ?? "").Trim(), out int n))
                        f.commits = n;
                    string dt = Run(
                        DiffMs,
                        out int dx,
                        "diff-tree",
                        "-r",
                        "-z",
                        "--name-status",
                        "--no-renames",
                        "--no-ext-diff",
                        "--no-textconv",
                        "--ignore-submodules=all",
                        bas,
                        head,
                        "--"
                    );
                    if (dx != 0 || dt == null)
                        f.cut = true;
                    else
                        foreach (var e in ParseNames(dt))
                        {
                            if (f.files.Count >= MaxFiles)
                            {
                                f.cut = true;
                                break;
                            }
                            string full = GitSafe.Inside(top, e.path, dirs);
                            if (full != null)
                                Add(f, seen, full, e.s);
                        }
                }
            }
        }
        return true;
    }

    static bool IsSha(string s)
    {
        return s != null && (s.Length == 40 || s.Length == 64) && s.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');
    }

    // git status --porcelain -b -z: two letters, a space and the path; a rename gives the new and then the old path.
    // s = M, A (new) or D.
    public static List<(string s, string path)> ParseStatus(string o)
    {
        var res = new List<(string, string)>();
        var p = (o ?? "").Split('\0');
        for (int i = 0; i < p.Length; i++)
        {
            string l = p[i];
            if (l.Length < 4 || l[2] != ' ' || l.StartsWith("## "))
                continue;
            char x = l[0],
                y = l[1];
            string path = l.Substring(3);
            if (x == 'R' || x == 'C')
            {
                i++;
                if (x == 'R' && i < p.Length && p[i].Length > 0)
                    res.Add(("D", p[i]));
            }
            res.Add(
                (
                    y == 'D' || x == 'D' && y == ' ' ? "D"
                    : x == '?' || x == 'A' || x == 'R' || x == 'C' ? "A"
                    : "M",
                    path
                )
            );
        }
        return res;
    }

    // git diff-tree -z --name-status: status and path in turn.
    public static List<(string s, string path)> ParseNames(string o)
    {
        var res = new List<(string, string)>();
        var p = (o ?? "").Split('\0');
        for (int i = 0; i + 1 < p.Length; i += 2)
            if (p[i].Length > 0 && p[i + 1].Length > 0)
                res.Add(
                    (
                        p[i][0] == 'D' ? "D"
                        : p[i][0] == 'A' ? "A"
                        : "M",
                        p[i + 1]
                    )
                );
        return res;
    }

    static void Add(FolderFacts f, HashSet<string> seen, string full, string s)
    {
        if (!seen.Add(full))
            return;
        try
        {
            var fi = new FileInfo(full);
            if (fi.Exists)
            {
                f.files.Add(
                    new FileFact
                    {
                        path = full,
                        s = s == "D" ? "M" : s,
                        at = Ms(fi.LastWriteTimeUtc),
                    }
                );
                return;
            }
            // a submodule
            if (s != "D" && Directory.Exists(full))
                return;
            // gone, and nothing keeps the time of that: the nearest folder that still exists changed when it was
            // removed
            var d = fi.Directory;
            while (d != null && !d.Exists)
                d = d.Parent;
            f.files.Add(
                new FileFact
                {
                    path = full,
                    s = "D",
                    at = d == null ? 0 : Ms(d.LastWriteTimeUtc),
                }
            );
        }
        catch
        {
            f.cut = true;
        }
    }

    static void Walk(string root, long sinceMs, FolderFacts f)
    {
        int visited = 0;
        f.ok = true;
        WalkInto(root, sinceMs, f, new HashSet<string>(StringComparer.OrdinalIgnoreCase), Stopwatch.StartNew(), ref visited);
    }

    // Files changed since then. Links are not followed.
    static void WalkInto(string root, long sinceMs, FolderFacts f, HashSet<string> seen, Stopwatch sw, ref int visited)
    {
        var q = new Queue<string>();
        q.Enqueue(root);
        while (q.Count > 0)
        {
            IEnumerable<FileSystemInfo> es;
            try
            {
                es = new DirectoryInfo(q.Dequeue()).EnumerateFileSystemInfos();
            }
            catch
            {
                f.cut = true;
                continue;
            }
            try
            {
                foreach (var e in es)
                {
                    if (++visited > MaxVisit || sw.ElapsedMilliseconds > WalkMs || f.files.Count >= MaxFiles)
                    {
                        f.cut = true;
                        return;
                    }
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    if (e is DirectoryInfo)
                    {
                        if (!Skip.Contains(e.Name))
                            q.Enqueue(e.FullName);
                        continue;
                    }
                    long at = Ms(e.LastWriteTimeUtc),
                        made = Ms(e.CreationTimeUtc);
                    if (Math.Max(at, made) <= sinceMs || !SafePath.IsLocalDrivePath(e.FullName) || !seen.Add(e.FullName))
                        continue;
                    f.files.Add(
                        new FileFact
                        {
                            path = e.FullName,
                            s = made > sinceMs ? "A" : "M",
                            at = Math.Max(at, made),
                        }
                    );
                }
            }
            catch
            {
                f.cut = true;
            }
        }
    }
}
