using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

// The Git view of the page asks here (web/git-view.js): {t:"gitView", op, rid, cwd, ...} -> {t:"gitView", op, rid, ok, why, ...}
partial class MainForm
{
    const int GvLogMs = 6000,
        GvLongLogMs = 12000,
        GvRefsMs = 4000,
        GvCommitMs = 10000,
        GvBlameMs = 20000,
        GvSmallText = 200000,
        GvMaxMessage = 20000,
        GvMaxMessageLine = 2000,
        GvMaxFiles = 1000;

    void OnGitView(JsonElement r)
    {
        string op = Str(r, "op"),
            cwd = Str(r, "cwd"),
            path = Str(r, "path"),
            old = Str(r, "old"),
            hash = Str(r, "hash"),
            reference = Str(r, "ref");
        int Number(string key)
        {
            return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;
        }
        int rid = Number("rid"),
            skip = Number("skip");
        Task.Run(() =>
        {
            object data = null;
            string why;
            bool noGit = false;
            object ask = null;
            string top = "";
            try
            {
                if (!SafePath.IsLocalDrivePath(cwd))
                    why = null;
                else
                {
                    why = GitTrust.Find(cwd, out var repo);
                    if (why == null && repo != null)
                    {
                        top = repo.Top;
                        if (!GitTrust.Has(repo))
                        {
                            why = "ask";
                            ask = new { top, nonce = GitAskTicket(repo) };
                        }
                        else
                            data = GitViewData(repo, op, path, old, hash, reference, skip, out why);
                    }
                }
            }
            catch (Exception e)
            {
                why = "failed";
                noGit = GitSafe.IsMissing(e);
            }
            PostLater(
                new
                {
                    t = "gitView",
                    op,
                    rid,
                    cwd,
                    top,
                    ok = data != null,
                    why,
                    noGit,
                    ask,
                    data,
                }
            );
        });
    }

    static object GitViewData(
        GitTrust.Repo repo,
        string op,
        string path,
        string old,
        string hash,
        string reference,
        int skip,
        out string why
    )
    {
        string rel = path.Length == 0 ? null : GitHistory.Relative(repo.Top, path),
            before = old.Length == 0 ? null : GitHistory.Relative(repo.Top, old),
            h = hash.Length == 0 ? null : hash;
        why = "failed";
        if (path.Length > 0 && rel == null || old.Length > 0 && before == null || h != null && !GitHistory.IsHash(h))
            return null;
        switch (op)
        {
            case "log":
            {
                string o = GitHistory.Run(repo, GvLogMs, GitSafe.MaxOut, out why, GitHistory.LogArgs(reference, rel, skip, true));
                if (why == "slow")
                    // a very large repository: take the order git can give at once
                    o = GitHistory.Run(repo, GvLongLogMs, GitSafe.MaxOut, out why, GitHistory.LogArgs(reference, rel, skip, false));
                if (o == null)
                {
                    if (why != "failed" || GitHistory.Run(repo, GvRefsMs, 1000, out _, "rev-parse", "--verify", "--quiet", "HEAD") != null)
                        return null;
                    // a new repository without a commit
                    why = null;
                    o = "";
                }
                var list = GitHistory.ParseLog(o);
                bool more = list.Count > GitHistory.Page;
                var refs =
                    rel == null && skip == 0
                        ? GitHistory.ParseRefs(GitHistory.Run(repo, GvRefsMs, GvSmallText, out _, GitHistory.RefArgs))
                        : null;
                return new
                {
                    commits = list.Take(GitHistory.Page),
                    more,
                    refs,
                };
            }
            case "commit":
            {
                if (h == null)
                    return null;
                string m = GitHistory.Run(repo, GvLogMs, GvSmallText, out why, GitHistory.MessageArgs(h));
                if (m == null)
                    return null;
                var f = m.Split(new[] { GitHistory.F }, 6);
                if (f.Length < 6)
                {
                    why = "failed";
                    return null;
                }
                var c = GitHistory
                    .ParseLog(GitHistory.R + string.Join(GitHistory.F, f.Take(5)) + GitHistory.F + GitHistory.F)
                    .FirstOrDefault();
                if (c == null)
                {
                    why = "failed";
                    return null;
                }
                string names = GitHistory.Run(repo, GvCommitMs, GitSafe.MaxOut, out why, GitHistory.FilesArgs(h, false));
                if (names == null)
                    return null;
                var files = GitHistory.ParseFiles(
                    names,
                    GitHistory.Run(repo, GvCommitMs, GitSafe.MaxOut, out _, GitHistory.FilesArgs(h, true))
                );
                return new
                {
                    commit = c,
                    message = CleanLines(f[5].Trim(), GvMaxMessage),
                    files = files.Take(GvMaxFiles),
                    count = files.Count,
                };
            }
            case "diff":
            {
                if (rel == null)
                    return null;
                string d = GitHistory.Run(repo, GvCommitMs, GitHistory.MaxDiff, out why, GitHistory.DiffArgs(h, rel, before));
                return d == null ? null : new { text = d };
            }
            case "blame":
            {
                if (rel == null)
                    return null;
                string b = GitHistory.Run(repo, GvBlameMs, GitSafe.MaxOut * 2, out why, GitHistory.BlameArgs(h, rel));
                return b == null ? null : GitHistory.ParseBlame(b);
            }
        }
        return null;
    }

    static string CleanLines(string s, int max)
    {
        return string.Join(
            "\n",
            (s.Length > max ? s.Substring(0, max) + "…" : s).Split('\n').Select(l => TextClean.Clean(l.TrimEnd('\r'), GvMaxMessageLine))
        );
    }
}
