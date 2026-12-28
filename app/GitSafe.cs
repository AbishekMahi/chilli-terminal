using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

// The one place that runs git. A repository brings its own settings and attribute files, so it must not be able to
// make a git status in the background run a program:
// - the file system monitor, hooks, the ext transport, the pager and the external diff are off;
// - git status runs the filter program that any attributes file names, and those files cannot be switched off. So
// every filter defined in the settings of the repository is replaced by an empty command, through environment
// variables because the repository chose the names. Filters from the user's own settings (Git LFS) keep working;
// - submodules are not opened, because their own settings would not be covered.
// This is the second layer: git runs only in a repository the user allowed (GitTrust.cs), with its folders named, so
// git never searches for one. Tested by tests/test-git-hardening.ps1.
static class GitSafe
{
    // MaxOut: characters of output; git is ended when it writes more
    public const int MaxDrivers = 64,
        MaxOut = 8 * 1024 * 1024;
    public const int TooBig = -2;
    const int ConfigMs = 3000,
        StatusMs = 4000,
        OwnFileMs = 10 * 60 * 1000;

    // Git must not fetch missing objects of a partial clone: that could start a program or a connection.
    internal static List<KeyValuePair<string, string>> NoNet
    {
        get
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("GIT_ALLOW_PROTOCOL", "none"),
                new KeyValuePair<string, string>("GIT_NO_LAZY_FETCH", "1"),
            };
        }
    }
    internal static readonly string[] Base =
    {
        "-c",
        "core.fsmonitor=false",
        "-c",
        "core.hooksPath=" + (Os.Mac ? "/dev/null" : "NUL"),
        "-c",
        "protocol.ext.allow=never",
        "-c",
        "core.pager=cat",
        "-c",
        "diff.external=",
        "--no-optional-locks",
    };

    // Git in exactly this repository, with the user's own lists of ignored files and attributes: the repository could
    // name any file there, also on another computer.
    public static List<string> Args(GitTrust.Repo r, params string[] rest)
    {
        var a = new List<string>(Base)
        {
            "-c",
            "core.excludesFile=" + OwnFile("core.excludesFile", "ignore", r.Top),
            "-c",
            "core.attributesFile=" + OwnFile("core.attributesFile", "attributes", r.Top),
            "-C",
            r.Top,
            "--git-dir=" + r.Git,
            "--work-tree=" + r.Top,
        };
        a.AddRange(rest);
        return a;
    }

    public static List<string> StatusArgs(GitTrust.Repo r)
    {
        return Args(r, "status", "--porcelain", "-b", "--ignore-submodules=dirty", "-z");
    }

    public static List<string> ListArgs(GitTrust.Repo r)
    {
        return Args(r, "config", "--show-scope", "--name-only", "--get-regexp", "^(filter|lfs)\\.");
    }

    static readonly ConcurrentDictionary<string, (string v, long at)> own = new ConcurrentDictionary<string, (string, long)>();

    // The file the user's own git settings name, or its usual place, or "".
    static string OwnFile(string key, string name, string top)
    {
        if (own.TryGetValue(key, out var had) && Environment.TickCount64 - had.at < OwnFileMs)
            return had.v;
        var a = new List<string>(Base) { "-C", Os.Neutral, "config", "--global", "--type=path", "--get", key };
        string v = Run(a, NoNet, ConfigMs, out int x, avoid: top);
        v = x == 0 ? (v ?? "").TrimEnd('\r', '\n') : "";
        if (x == 1)
        {
            string home = Environment.GetEnvironmentVariable("HOME"),
                xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (!SafePath.IsLocalDrivePath(home))
                home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            v = Path.Combine(SafePath.IsLocalDrivePath(xdg) ? xdg : Path.Combine(home, ".config"), "git", name);
        }
        try
        {
            if (!SafePath.IsLocalDrivePath(v) || !File.Exists(v))
                v = "";
        }
        catch
        {
            v = "";
        }
        own[key] = (v, Environment.TickCount64);
        return v;
    }

    const string FilterKey = "filter.";

    // The filters defined in the settings of the repository, from the output of ListArgs
    // ("local<TAB>filter.<name>.<var>" per line). Null = they cannot all be replaced (too many, an empty name, or a
    // name that is not valid text), so git must not run.
    public static List<string> RepoDrivers(string listing)
    {
        var res = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in (listing ?? "").Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            int tab = line.IndexOf('\t');
            if (tab <= 0)
                continue;
            string scope = line.Substring(0, tab),
                key = line.Substring(tab + 1);
            if (scope != "local" && scope != "worktree")
                continue;
            if (!key.StartsWith(FilterKey, StringComparison.OrdinalIgnoreCase))
                continue;
            // the name itself may contain dots
            int dot = key.LastIndexOf('.');
            if (dot == FilterKey.Length || key.IndexOf('\uFFFD') >= 0)
                return null;
            if (dot < FilterKey.Length)
                continue;
            string name = key.Substring(FilterKey.Length, dot - FilterKey.Length);
            if (name.Length == 0 || name.IndexOf('\0') >= 0)
                continue;
            if (seen.Add(name))
            {
                res.Add(name);
                if (res.Count > MaxDrivers)
                    return null;
            }
        }
        return res;
    }

    // Environment variables that turn those filters off for one run of git (git 2.31 and newer).
    public static List<KeyValuePair<string, string>> Neutralise(IList<string> drivers)
    {
        var env = new List<KeyValuePair<string, string>>();
        int i = 0;
        foreach (var d in drivers)
        foreach (var kv in new[] { ("clean", ""), ("smudge", ""), ("process", ""), ("required", "false") })
        {
            env.Add(new KeyValuePair<string, string>("GIT_CONFIG_KEY_" + i, "filter." + d + "." + kv.Item1));
            env.Add(new KeyValuePair<string, string>("GIT_CONFIG_VALUE_" + i, kv.Item2));
            i++;
        }
        env.Add(new KeyValuePair<string, string>("GIT_CONFIG_COUNT", i.ToString()));
        return env;
    }

    const int FileNotFound = 2;

    // No git on this computer, which is not the same as "not a repository".
    public static bool IsMissing(Exception e)
    {
        return e is Win32Exception w && w.NativeErrorCode == FileNotFound;
    }

    const string AppleGit = "/usr/bin/git";

    // Every Mac has /usr/bin/git. Without Apple's developer tools it only opens a dialog that offers to install them.
    static bool HasAppleTools()
    {
        return Directory.Exists("/Library/Developer/CommandLineTools/usr/bin")
            || Directory.Exists("/var/db/xcode_select_link/usr/bin")
            || Directory.Exists("/Applications/Xcode.app/Contents/Developer/usr/bin");
    }

    // Runs git with a time and size limit. The result is null with exit -1 after too long, and with TooBig after too
    // much output. avoid = a folder whose git.exe never counts.
    public static string Run(
        List<string> args,
        List<KeyValuePair<string, string>> env,
        int ms,
        out int exit,
        int maxOut = MaxOut,
        string avoid = null
    )
    {
        exit = -1;
        string git = ProgPath.Find("git", avoid);
        if (git == null || Os.Mac && git == AppleGit && !HasAppleTools())
            throw ProgPath.Missing();
        var psi = new ProcessStartInfo(git)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Os.Neutral,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        // the git variables of the shell that started Chilli (GIT_DIR, GIT_EXEC_PATH ...) do not count
        var drop = new List<string>();
        foreach (var k in psi.Environment.Keys)
            if (
                k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)
                && !k.Equals("GIT_CONFIG_GLOBAL", StringComparison.OrdinalIgnoreCase)
                && !k.Equals("GIT_CONFIG_SYSTEM", StringComparison.OrdinalIgnoreCase)
                && !k.Equals("GIT_CONFIG_NOSYSTEM", StringComparison.OrdinalIgnoreCase)
            )
                drop.Add(k);
        foreach (var k in drop)
            psi.Environment.Remove(k);
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
        if (env != null)
            foreach (var kv in env)
                psi.Environment[kv.Key] = kv.Value;
        using (var p = Process.Start(psi))
        {
            bool big = false;
            var so = p.StandardOutput;
            var se = p.StandardError;
            var outTask = Task.Run(() =>
            {
                var sb = new StringBuilder();
                var buf = new char[16384];
                int n;
                while ((n = so.Read(buf, 0, buf.Length)) > 0)
                {
                    if (sb.Length + n > maxOut)
                    {
                        big = true;
                        try
                        {
                            p.Kill(true);
                        }
                        catch { }
                        return null;
                    }
                    sb.Append(buf, 0, n);
                }
                return sb.ToString();
            });
            // read and dropped: git would wait on a full pipe
            Task.Run(() =>
            {
                var buf = new char[4096];
                try
                {
                    while (se.Read(buf, 0, buf.Length) > 0) { }
                }
                catch { }
            });
            if (!p.WaitForExit(ms))
            {
                try
                {
                    p.Kill(true);
                }
                catch { }
                return null;
            }
            string o = null;
            try
            {
                if (outTask.Wait(1000))
                    o = outTask.Result;
            }
            catch { }
            exit = big ? TooBig : p.ExitCode;
            return o;
        }
    }

    // Git LFS is usually set up for the whole computer, so it stays on. It also reads settings from the repository,
    // and some of them name programs or folders: only the harmless ones that git-lfs writes itself pass. True = there
    // is another one.
    public static bool LfsSettings(string listing)
    {
        foreach (var l0 in (listing ?? "").Split('\n'))
        {
            string l = l0.TrimEnd('\r');
            int t = l.IndexOf('\t');
            if (t < 0)
                continue;
            string scope = l.Substring(0, t),
                k = l.Substring(t + 1);
            if (scope == "system" || scope == "global" || scope == "command" || !k.StartsWith("lfs.", StringComparison.OrdinalIgnoreCase))
                continue;
            if (
                k == "lfs.repositoryformatversion"
                || k.StartsWith("lfs.http", StringComparison.Ordinal) && (k.EndsWith(".access") || k.EndsWith(".locksverify"))
            )
                continue;
            return true;
        }
        return false;
    }

    // A second look at an allowed repository. Null = fine, and env holds the switches for its filters; otherwise the
    // reason not to run git.
    public static string Prepare(GitTrust.Repo r, List<KeyValuePair<string, string>> env)
    {
        string why = RepoCheck.Why(r);
        if (why != null)
            return why;
        string list = Run(ListArgs(r), NoNet, ConfigMs, out int lx, avoid: r.Top);
        if (lx == TooBig)
            return "big";
        if (list == null || lx != 0 && lx != 1)
            return "failed"; // 1 = no filters
        if (LfsSettings(list))
            return "filter";
        var drivers = RepoDrivers(list);
        if (drivers == null)
            return "filter";
        if (drivers.Count > 0)
            env.AddRange(Neutralise(drivers));
        return null;
    }

    // git status for the Changes panel. When it gives null, why is the reason in a word, which the page turns into a
    // sentence: "ask" = the user has not allowed git here, null = not a repository. allowed = GitTrust.Has.
    public static string Status(string cwd, Func<GitTrust.Repo, bool> allowed, out string why, out GitTrust.Repo repo)
    {
        why = GitTrust.Find(cwd, out repo);
        if (why != null || repo == null)
            return null;
        if (!allowed(repo))
        {
            why = "ask";
            return null;
        }
        var env = NoNet;
        why = Prepare(repo, env);
        if (why != null)
            return null;
        string o = Run(StatusArgs(repo), env, StatusMs, out int sx, avoid: repo.Top);
        if (sx == 0 && o != null)
            return o;
        why = sx == TooBig ? "big" : "failed";
        return null;
    }

    // The lines for the panel: two letters and the path (for a rename, the new path).
    public static List<(string s, string path)> Entries(string o)
    {
        var res = new List<(string, string)>();
        var p = (o ?? "").Split('\0');
        for (int i = 0; i < p.Length; i++)
        {
            string l = p[i];
            if (l.Length < 4 || l[2] != ' ' || l.StartsWith("## "))
                continue;
            if (l[0] == 'R' || l[0] == 'C')
                i++; // the old path is the next text
            res.Add((l.Substring(0, 2).Trim(), l.Substring(3)));
        }
        return res;
    }

    // The full path of a name that git printed, or null when it is outside the top folder or behind a link in it.
    // dirs remembers the folders already checked.
    public static string Inside(string top, string rel, Dictionary<string, bool> dirs = null)
    {
        if (string.IsNullOrEmpty(rel) || rel[0] == '/' || !Os.Mac && rel[0] == '\\')
            return null;
        char s = Os.Sep;
        string t = Os.Mac && top == "/" ? "/" : Os.NoEnd(top) + s,
            p = t + (Os.Mac ? rel : rel.Replace('/', '\\'));
        try
        {
            if (!SafePath.IsLocalDrivePath(p) || p.Split(s).Contains("..") || !Path.GetFullPath(p).StartsWith(t, Os.Names))
                return null;
            for (int i = p.IndexOf(s, t.Length); i > 0; i = p.IndexOf(s, i + 1))
            {
                string d = p.Substring(0, i);
                bool link = false;
                if (dirs == null || !dirs.TryGetValue(d, out link))
                {
                    var fi = new DirectoryInfo(d);
                    link = fi.Exists && (fi.Attributes & FileAttributes.ReparsePoint) != 0 && fi.LinkTarget != null;
                    if (dirs != null)
                        dirs[d] = link;
                }
                if (link)
                    return null;
            }
            return p;
        }
        catch
        {
            return null;
        }
    }
}
