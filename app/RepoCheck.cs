using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Checks that the files of a repository do not send git to another computer or folder. Opening a network path makes
// Windows sign in there with the user's account.
// Pointer reads the .git file, commondir, links and alternates before any run of git; GitTrust.Find uses it. Why
// reads the settings of an allowed repository with git's own parser, one file at a time and without following
// includes.
static class RepoCheck
{
    const int MaxDepth = 5,
        MaxFile = 1 << 20,
        MaxLinks = 8,
        MaxAlternates = 50,
        MaxParsed = 200,
        ParseMs = 3000;

    // Null = git may run. Otherwise "network" (a network or device path), "elsewhere" (the work folder is not the one
    // with the .git) or "unclear".
    public static string Why(GitTrust.Repo r)
    {
        try
        {
            // a linked worktree does not use core.worktree of the shared config (git reads it from config.worktree only)
            return Config(Path.Combine(r.Common, "config"), r.Git, r.Common == r.Git ? r.Top : null, r.Top, 0)
                ?? Config(Path.Combine(r.Git, "config.worktree"), r.Git, r.Top, r.Top, 0);
        }
        catch (Win32Exception)
        {
            // git is not installed: the caller says so
            throw;
        }
        catch
        {
            return "unclear";
        }
    }

    // Null = no link on the way to this folder leads to another computer.
    public static string Way(string dir)
    {
        for (string x = Path.GetFullPath(dir); x != null; x = Path.GetDirectoryName(x))
        {
            string w = Link(x);
            if (w != null)
                return w;
        }
        return null;
    }

    // Where the .git of one folder leads (git = null: there is none), and that everything git opens by name there is
    // on this computer.
    internal static string Pointer(string dir, out string git, out string common)
    {
        git = common = null;
        string g = Path.Combine(dir, ".git"),
            w;
        if ((w = Link(g)) != null)
            return w;
        if (File.Exists(g))
        {
            string t = Small(g);
            if (t == null || !t.StartsWith("gitdir: ", StringComparison.Ordinal))
                return "unclear";
            if ((w = Join(dir, t.Substring("gitdir: ".Length), out g)) != null)
                return w;
        }
        else if (!Directory.Exists(g))
            return null;
        string c = g,
            cd = Path.Combine(g, "commondir");
        if ((w = Link(cd)) != null)
            return w;
        if (File.Exists(cd))
        {
            string t = Small(cd);
            if (t == null)
                return "unclear";
            if ((w = Join(g, t, out c)) != null)
                return w;
        }
        foreach (
            var n in new[]
            {
                "HEAD",
                "index",
                "refs",
                "packed-refs",
                "logs",
                "info",
                Path.Combine("info", "exclude"),
                Path.Combine("info", "attributes"),
                Path.Combine("info", "sparse-checkout"),
                "config",
                "config.worktree",
                "reftable",
            }
        )
            if ((w = Link(Path.Combine(g, n))) != null || (w = Link(Path.Combine(c, n))) != null)
                return w;
        if ((w = Alternates(Path.Combine(c, "objects"), 0, new HashSet<string>(StringComparer.Ordinal))) != null)
            return w;
        git = g;
        common = c;
        return null;
    }

    // ---- Settings ----
    static readonly ConcurrentDictionary<string, (long len, long at, List<KeyValuePair<string, string>> kv)> parsed =
        new ConcurrentDictionary<string, (long, long, List<KeyValuePair<string, string>>)>(
            Os.Mac ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase
        );

    // Name and value of every line, as git itself reads that one file; null = it could not.
    static List<KeyValuePair<string, string>> Parse(string file, string top)
    {
        var fi = new FileInfo(file);
        if (fi.Length > MaxFile)
            return null;
        long at = fi.LastWriteTimeUtc.Ticks;
        if (parsed.TryGetValue(file, out var had) && had.len == fi.Length && had.at == at)
            return had.kv;
        var a = new List<string>(GitSafe.Base) { "-C", Os.Neutral, "config", "--file", file, "--no-includes", "--list", "-z" };
        string o = GitSafe.Run(a, GitSafe.NoNet, ParseMs, out int x, avoid: top);
        if (o == null || x != 0 || o.IndexOf('\uFFFD') >= 0)
            return null;
        var kv = new List<KeyValuePair<string, string>>();
        foreach (var e in o.Split('\0'))
        {
            if (e.Length == 0)
                continue;
            int nl = e.IndexOf('\n');
            kv.Add(new KeyValuePair<string, string>(nl < 0 ? e : e.Substring(0, nl), nl < 0 ? "" : e.Substring(nl + 1)));
        }
        if (parsed.Count > MaxParsed)
            parsed.Clear();
        parsed[file] = (fi.Length, at, kv);
        return kv;
    }

    // Settings whose value git status never opens as a file.
    static readonly Regex Free = new Regex(
        @"^(remote\..*\.(push)?url|submodule\..*\.url|url\..*|core\.comment(char|string)|alias\..*|user\..*|branch\..*)$",
        RegexOptions.CultureInvariant | RegexOptions.Singleline
    );

    // //host or \\host, also after a prefix, and \??\ (a device path of Windows), but not https://
    static readonly Regex Net = new Regex(@"(^|[^:])[\\/]{2}|[\\/]\?\?[\\/]", RegexOptions.CultureInvariant);

    // holder = the folder core.worktree has to name; null = not checked.
    static string Config(string file, string gitDir, string holder, string top, int depth)
    {
        string w = Link(file);
        if (w != null)
            return w;
        if (!File.Exists(file))
            return null;
        if (depth > MaxDepth)
            return "unclear";
        var kv = Parse(file, top);
        if (kv == null)
            return "unclear";
        foreach (var e in kv)
        {
            if (Free.IsMatch(e.Key))
                continue;
            if (Net.IsMatch(e.Value))
                return "network";
            if (e.Key == "core.worktree" && holder != null)
            {
                if ((w = Join(gitDir, e.Value, out string at)) != null)
                    return w;
                if (!Os.NoEnd(at).Equals(Os.NoEnd(holder), Os.Names))
                    return "elsewhere";
            }
            if (e.Key != "include.path" && !(e.Key.StartsWith("includeif.") && e.Key.EndsWith(".path")))
                continue;
            string v = e.Value;
            if (v.StartsWith("~/"))
                v = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), v.Substring(2));
            // ~user, %(prefix), :(optional)
            else if (v.Length == 0 || v[0] == '~' || v[0] == '%' || v[0] == ':')
                return "unclear";
            if (
                (w = Join(Path.GetDirectoryName(file), v, out string inc)) != null
                || (w = Config(inc, gitDir, holder, top, depth + 1)) != null
            )
                return w;
        }
        return null;
    }

    static string Alternates(string objects, int depth, HashSet<string> seen)
    {
        // files that name each other would be read again and again
        if (!seen.Add(objects))
            return null;
        if (seen.Count > MaxAlternates)
            return "unclear";
        string w = Link(objects);
        if (w != null)
            return w;
        if (depth > MaxDepth)
            return "unclear";
        if ((w = Link(Path.Combine(objects, "info"))) != null)
            return w;
        string a = Path.Combine(objects, "info", "alternates");
        if ((w = Link(a)) != null)
            return w;
        if (!File.Exists(a))
            return null;
        string t = Small(a);
        if (t == null)
            return "unclear";
        foreach (var p in t.Split('\n'))
        {
            if (p.Trim('\r').Length == 0 || p[0] == '#')
                continue;
            if (p[0] == '"')
                // a quoted line can hide any path
                return "unclear";
            if ((w = Join(objects, p, out string o)) != null || (w = Alternates(o, depth + 1, seen)) != null)
                return w;
        }
        return null;
    }

    // ---- Files and paths ----
    static readonly UTF8Encoding Strict = new UTF8Encoding(false, true); // anything but UTF-8 throws, which means "unclear"

    static string Small(string file)
    {
        using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (f.Length > MaxFile)
                return null;
            var b = new byte[f.Length];
            int n = f.ReadAtLeast(b, b.Length, false);
            return Strict.GetString(b, 0, n);
        }
    }

    static bool Slash(char c)
    {
        return c == '/' || c == '\\';
    }

    static string Join(string dir, string p, out string full)
    {
        // git removes only the line end, so a path with a blank at an end means another path to git than to Windows
        full = null;
        p = p.TrimEnd('\r', '\n');
        if (p.Length == 0 || char.IsWhiteSpace(p[0]) || char.IsWhiteSpace(p[p.Length - 1]))
            return "unclear";
        if (Net.IsMatch(p))
            return "network";
        full = Path.GetFullPath(Path.Combine(dir, p));
        if (!SafePath.IsLocalDrivePath(full))
            return "unclear";
        return Way(full);
    }

    // Null = no link, or one that stays on this computer. Files of a cloud folder are marked like links but have no
    // target.
    static string Link(string p)
    {
        for (int hop = 0; hop < MaxLinks; hop++)
        {
            var i = new FileInfo(p);
            if ((int)i.Attributes == -1 || (i.Attributes & FileAttributes.ReparsePoint) == 0)
                return null;
            string l = i.LinkTarget;
            if (l == null)
                return null;
            if (l.Length > 1 && Slash(l[0]) && Slash(l[1]))
                return "network";
            p = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(p) ?? p, l));
            if (!SafePath.IsLocalDrivePath(p))
                return "unclear";
        }
        return "unclear";
    }
}
