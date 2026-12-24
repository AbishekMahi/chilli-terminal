using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// History, commits, differences and "who changed this line" for the Git view (web/git-view.js, GitHistoryHost.cs).
// Reads only.
// Git runs with the same protection as in GitSafe.cs. The settings below also turn off what these commands could
// start or read: programs for signatures, text converters, external diff tools, and files that the repository names.
static class GitHistory
{
    public const int Page = 200,
        MaxBlameLines = 8000,
        MaxDiff = 1500000;
    const int MaxRefLength = 300,
        MaxRefsShown = 12,
        MaxName = 80,
        MaxRefName = 100,
        MaxSubject = 300,
        MaxBlameText = 2000,
        MaxPath = 2000;
    static readonly string[] Guard =
    {
        "-c",
        "log.showSignature=false",
        "-c",
        "mailmap.file=",
        "-c",
        "mailmap.blob=",
        "-c",
        "log.mailmap=false",
        "-c",
        "diff.orderFile=/dev/null",
        "-c",
        "core.quotePath=false",
    };
    static readonly string[] Patch =
    {
        "--no-color",
        "--no-ext-diff",
        "--no-textconv",
        "--submodule=short",
        "--ignore-submodules=dirty",
        "-M",
    };

    // between the fields of a commit, and in front of a commit
    public const char F = '\x1f',
        R = '\x1e';

    // The names are the names in the message to the page: hash, parents, author, date, refs, subject, file.
    public sealed class Commit
    {
        public string h { get; set; }
        public string[] p { get; set; }
        public string a { get; set; }
        public long d { get; set; }
        public string[] r { get; set; }
        public string s { get; set; }
        public string f { get; set; }
    }

    // State letter, path, old path, lines added and removed, binary.
    public sealed class Change
    {
        public string s { get; set; }
        public string p { get; set; }
        public string old { get; set; }
        public int add { get; set; }
        public int del { get; set; }
        public bool bin { get; set; }
    }

    public static bool IsHash(string h)
    {
        return h != null && Regex.IsMatch(h, @"\A[0-9a-f]{40}([0-9a-f]{24})?\z");
    }

    // A full name below refs/ without the characters that mean something to git.
    public static bool IsRef(string r)
    {
        return r != null
            && r.Length < MaxRefLength
            && Regex.IsMatch(r, @"\Arefs/(heads|remotes|tags)/[^\x00-\x20~^:?*\[\\\x7f]+\z")
            && !r.Contains("..")
            && !r.Contains("@{");
    }

    // One run in an allowed repository. Null = nothing to show; why = the reason in a word (see GitSafe.Status).
    public static string Run(GitTrust.Repo repo, int ms, int max, out string why, params string[] args)
    {
        var env = GitSafe.NoNet;
        env.Add(new KeyValuePair<string, string>("GIT_LITERAL_PATHSPECS", "1"));
        why = GitSafe.Prepare(repo, env);
        if (why != null)
            return null;
        var a = GitSafe.Args(repo);
        a.InsertRange(0, Guard);
        a.AddRange(args);
        string o = GitSafe.Run(a, env, ms, out int x, max, repo.Top);
        if (x == 0 && o != null)
            return o;
        why =
            x == GitSafe.TooBig ? "big"
            : x == -1 ? "slow"
            : "failed";
        return null;
    }

    // ---- Log ----
    static readonly string Format = "--format=" + R + "%H" + F + "%P" + F + "%an" + F + "%at" + F + "%D" + F + "%s" + F;

    public static string[] LogArgs(string reference, string path, int skip, bool ordered)
    {
        var a = new List<string>
        {
            "log",
            Format,
            "--decorate=full",
            "--no-color",
            "--no-show-signature",
            "-n",
            (Page + 1).ToString(CultureInfo.InvariantCulture),
            "--skip=" + Math.Max(0, skip).ToString(CultureInfo.InvariantCulture),
        };
        if (path != null)
        {
            a.AddRange(new[] { "--follow", "--name-only" });
            a.AddRange(Patch);
            a.AddRange(new[] { "HEAD", "--", path });
            return a.ToArray();
        }
        if (ordered)
            a.Add("--date-order");
        if (IsRef(reference))
            a.Add(reference);
        else
            a.AddRange(new[] { "HEAD", "--branches", "--remotes", "--tags" });
        a.Add("--");
        return a.ToArray();
    }

    public static List<Commit> ParseLog(string o)
    {
        var res = new List<Commit>();
        foreach (var rec in (o ?? "").Split(R))
        {
            var f = rec.Split(F);
            if (f.Length < 7 || !IsHash(f[0]))
                continue;
            long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out long at);
            res.Add(
                new Commit
                {
                    h = f[0],
                    p = f[1].Split(' ').Where(IsHash).ToArray(),
                    a = Short(f[2], MaxName),
                    d = at,
                    r = Refs(f[4]),
                    s = Short(string.Join(" ", f.Skip(5).Take(f.Length - 6)), MaxSubject),
                    f = f[f.Length - 1].Trim('\r', '\n'),
                }
            );
        }
        return res;
    }

    // "HEAD -> refs/heads/main, tag: refs/tags/v1" gives "*main" (* = where you are now) and "t:v1"; remote branches
    // get "r:", other branches "b:".
    static string[] Refs(string d)
    {
        var res = new List<string>();
        foreach (var part in d.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
        {
            string x = part.StartsWith("tag: ") ? part.Substring("tag: ".Length) : part,
                mark = "b:";
            if (x.StartsWith("HEAD -> "))
            {
                x = x.Substring("HEAD -> ".Length);
                mark = "*";
            }
            if (x == "HEAD")
                res.Add("*");
            else if (x.StartsWith("refs/heads/"))
                res.Add(mark + Short(x.Substring("refs/heads/".Length), MaxRefName));
            else if (x.StartsWith("refs/tags/"))
                res.Add("t:" + Short(x.Substring("refs/tags/".Length), MaxRefName));
            else if (x.StartsWith("refs/remotes/") && !x.EndsWith("/HEAD"))
                res.Add("r:" + Short(x.Substring("refs/remotes/".Length), MaxRefName));
        }
        return res.Take(MaxRefsShown).ToArray();
    }

    static string Short(string s, int n)
    {
        s = TextClean.Clean(s ?? "", n + 1);
        return s.Length > n ? s.Substring(0, n) + "…" : s;
    }

    // ---- Branches ----
    public static readonly string[] RefArgs =
    {
        "for-each-ref",
        "--count=300",
        "--sort=-committerdate",
        "--format=%(refname)",
        "refs/heads",
        "refs/remotes",
    };

    public static List<string> ParseRefs(string o)
    {
        return (o ?? "").Split('\n').Select(l => l.TrimEnd('\r')).Where(l => IsRef(l) && !l.EndsWith("/HEAD")).ToList();
    }

    // ---- One commit ----
    public static string[] MessageArgs(string h)
    {
        return new[]
        {
            "log",
            "-1",
            "--no-color",
            "--no-show-signature",
            "--decorate=full",
            "--format=%H" + F + "%P" + F + "%an" + F + "%at" + F + "%D" + F + "%B",
            h,
            "--",
        };
    }

    // A merge is compared with its first parent: what this merge brought in.
    static readonly string[] Show = { "show", "--first-parent", "-m", "--format=", "--no-show-signature" };

    public static string[] FilesArgs(string h, bool counts)
    {
        return Show.Concat(Patch).Concat(new[] { "-z", counts ? "--numstat" : "--name-status", h, "--" }).ToArray();
    }

    public static List<Change> ParseFiles(string names, string counts)
    {
        var res = new List<Change>();
        var by = new Dictionary<string, Change>(StringComparer.Ordinal);
        var t = (names ?? "").TrimStart('\n').Split('\0');
        for (int i = 0; i + 1 < t.Length; )
        {
            string s = t[i++].TrimStart('\n');
            if (s.Length == 0)
                continue;
            var c = new Change { s = s.Substring(0, 1) };
            if ((c.s == "R" || c.s == "C") && i + 1 < t.Length)
                c.old = t[i++];
            c.p = t[i++];
            res.Add(c);
            by[c.p] = c;
        }
        t = (counts ?? "").TrimStart('\n').Split('\0');
        for (int i = 0; i < t.Length; i++)
        {
            var f = t[i].TrimStart('\n').Split(new[] { '\t' }, 3);
            if (f.Length < 3)
                continue;
            string p = f[2];
            // renamed: the old and the new name follow
            if (p.Length == 0)
            {
                if (i + 2 >= t.Length)
                    break;
                p = t[i + 2];
                i += 2;
            }
            if (!by.TryGetValue(p, out var c))
                continue;
            c.bin = f[0] == "-";
            int.TryParse(f[0], out int a);
            int.TryParse(f[1], out int d);
            c.add = a;
            c.del = d;
        }
        return res;
    }

    // No hash = the files on disk against the last commit.
    public static string[] DiffArgs(string h, string path, string old)
    {
        var a = new List<string>(h == null ? new[] { "diff" } : Show);
        a.AddRange(Patch);
        a.Add("-p");
        a.Add("-U3");
        a.Add(h ?? "HEAD");
        a.Add("--");
        if (old != null)
            a.Add(old);
        a.Add(path);
        return a.ToArray();
    }

    // ---- Who changed each line ----
    public static string[] BlameArgs(string h, string path)
    {
        var a = new List<string> { "blame", "--porcelain", "--no-textconv" };
        if (h != null)
            a.Add(h);
        a.Add("--");
        a.Add(path);
        return a.ToArray();
    }

    // who = for every line of text the place of its commit in commits.
    public sealed class Blame
    {
        public List<Commit> commits { get; set; } = new List<Commit>();
        public List<int> who { get; set; } = new List<int>();
        public List<string> text { get; set; } = new List<string>();
        public bool more { get; set; }
    }

    public static Blame ParseBlame(string o)
    {
        var b = new Blame();
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        Commit c = null;
        int cur = -1;
        foreach (var raw in (o ?? "").Split('\n'))
        {
            string l = raw.TrimEnd('\r');
            if (l.StartsWith("\t"))
            {
                if (cur < 0)
                    continue;
                if (b.who.Count >= MaxBlameLines)
                {
                    b.more = true;
                    break;
                }
                b.who.Add(cur);
                b.text.Add(l.Length > MaxBlameText + 1 ? l.Substring(1, MaxBlameText) + "…" : l.Substring(1));
                continue;
            }
            int sp = l.IndexOf(' ');
            string k = sp < 0 ? l : l.Substring(0, sp),
                v = sp < 0 ? "" : l.Substring(sp + 1);
            if (IsHash(k))
            {
                if (!at.TryGetValue(k, out cur))
                {
                    cur = at[k] = b.commits.Count;
                    // all zeros = not committed yet
                    b.commits.Add(
                        new Commit
                        {
                            h = k.Trim('0').Length == 0 ? "" : k,
                            a = "",
                            s = "",
                        }
                    );
                }
                c = b.commits[cur];
            }
            else if (c == null)
                continue;
            else if (k == "author")
                c.a = c.h == "" ? "You" : Short(v, MaxName);
            else if (k == "author-time")
            {
                long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out long t);
                c.d = t;
            }
            else if (k == "summary")
                c.s = c.h == "" ? "Not committed yet" : Short(v, MaxSubject);
            else if (k == "filename")
                c.f = v;
        }
        return b;
    }

    // A full path or a path below the top folder -> the path as git writes it ("src/a.cs"), or null when it is
    // outside.
    public static string Relative(string top, string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > MaxPath || path.IndexOf('\0') >= 0)
            return null;
        string rel = path;
        if (Path.IsPathRooted(path))
        {
            string t = Os.NoEnd(top) + Os.Sep;
            if (!path.StartsWith(t, Os.Names))
                return null;
            rel = path.Substring(t.Length);
        }
        if (!Os.Mac)
            rel = rel.Replace('\\', '/');
        return GitSafe.Inside(top, rel) == null ? null : rel;
    }
}
