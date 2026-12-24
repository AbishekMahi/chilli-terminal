using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

// app/GitHistory.cs: what git is asked, how its answers are read, and one real repository made in the temp folder
static class GitHistoryTests
{
    const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
        B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
        Zero = "0000000000000000000000000000000000000000";

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "history: only full commit numbers",
            () =>
                GitHistory.IsHash(A)
                && !GitHistory.IsHash("HEAD")
                && !GitHistory.IsHash("--output=x")
                && !GitHistory.IsHash(A + "\n")
                && !GitHistory.IsHash(null)
        );
        T(
            "history: only plain branch names",
            () =>
                GitHistory.IsRef("refs/heads/feat/x")
                && !GitHistory.IsRef("--all")
                && !GitHistory.IsRef("refs/heads/a b")
                && !GitHistory.IsRef("refs/heads/a..b")
                && !GitHistory.IsRef("refs/heads/a@{1}")
                && !GitHistory.IsRef("refs/heads/a\n")
        );
        T("history: a wrong branch name is not passed on", () => !GitHistory.LogArgs("--output=x", null, 0, true).Contains("--output=x"));

        string log =
            "\u001e"
            + A
            + "\u001f"
            + B
            + " "
            + A
            + "\u001fAda\u001f100\u001fHEAD -> refs/heads/main, tag: refs/tags/v1, refs/remotes/origin/main, refs/remotes/origin/HEAD\u001fMerge \u001f odd\u001f\n\u001e"
            + B
            + "\u001f\u001fBob\u202Ex\u001f50\u001f\u001fFirst\u001f\n\nsrc/a b.cs\n";
        var l = GitHistory.ParseLog(log);
        T(
            "history: commits, parents, times",
            () => l.Count == 2 && l[0].p.SequenceEqual(new[] { B, A }) && l[0].d == 100 && l[1].p.Length == 0
        );
        T("history: branches and tags", () => l[0].r.SequenceEqual(new[] { "*main", "t:v1", "r:origin/main" }));
        T("history: a separator in a message does no harm", () => l[0].s.StartsWith("Merge") && l[0].s.EndsWith("odd"));
        T("history: hidden characters are removed, the file name is kept", () => l[1].a == "Bobx" && l[1].f == "src/a b.cs");

        var f = GitHistory.ParseFiles(
            "M\0a.cs\0R090\0old.cs\0new.cs\0A\0pic.png\0",
            "3\t1\ta.cs\0" + "5\t0\t\0old.cs\0new.cs\0-\t-\tpic.png\0"
        );
        T(
            "commit: files with old names and counts",
            () => f.Count == 3 && f[0].add == 3 && f[0].del == 1 && f[1].old == "old.cs" && f[1].p == "new.cs" && f[1].add == 5 && f[2].bin
        );
        T(
            "commit: nothing is not an error",
            () => GitHistory.ParseFiles("", "").Count == 0 && GitHistory.ParseFiles(null, null).Count == 0
        );

        var b = GitHistory.ParseBlame(
            A
                + " 1 1 1\nauthor Ada\nauthor-time 100\nsummary First\nfilename a.cs\n\tone\n"
                + Zero
                + " 2 2 1\nauthor Not Committed Yet\nauthor-time 200\nsummary x\nfilename a.cs\n\ttwo\n"
                + A
                + " 3 3\n\t\tthree\n"
        );
        T(
            "blame: every line has its commit",
            () => b.who.SequenceEqual(new[] { 0, 1, 0 }) && b.text.SequenceEqual(new[] { "one", "two", "\tthree" }) && b.commits.Count == 2
        );
        T("blame: lines not committed yet", () => b.commits[1].h == "" && b.commits[1].a == "You" && b.commits[0].a == "Ada");

        Real(T);
    }

    static void Git(string dir, params string[] args)
    {
        var p = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = dir,
        };
        foreach (
            var a in new[]
            {
                "-c",
                "user.name=Ada",
                "-c",
                "user.email=a@example.com",
                "-c",
                "commit.gpgsign=false",
                "-c",
                "core.autocrlf=false",
            }.Concat(args)
        )
            p.ArgumentList.Add(a);
        using var r = Process.Start(p);
        r.StandardOutput.ReadToEndAsync();
        r.StandardError.ReadToEndAsync();
        r.WaitForExit(20000);
    }

    static void Real(Action<string, Func<bool>> T)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-git-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "a.txt"),
                ran = Path.Combine(dir, "ran.txt");
            Git(dir, "init", "-q");
            File.WriteAllText(file, "one\ntwo\n");
            Git(dir, "add", ".");
            Git(dir, "commit", "-qm", "First");
            Git(dir, "mv", "a.txt", "b.txt");
            Git(dir, "commit", "-qm", "Rename");
            file = Path.Combine(dir, "b.txt");
            File.WriteAllText(file, "one\n2\n");
            // settings of a hostile repository: each of them would create ran.txt or stop git
            string start = "echo x > ran.txt; cat";
            File.WriteAllText(Path.Combine(dir, ".gitattributes"), "* diff=bad filter=bad\n");
            foreach (
                var kv in new[]
                {
                    ("diff.bad.textconv", start),
                    ("diff.bad.command", start),
                    ("diff.external", start),
                    ("filter.bad.clean", start),
                    ("log.showSignature", "true"),
                    ("gpg.program", start),
                    ("core.fsmonitor", start),
                    ("core.pager", start),
                    ("mailmap.file", "nowhere.txt"),
                    ("diff.orderFile", "nowhere.txt"),
                }
            )
                Git(dir, "config", kv.Item1, kv.Item2);
            GitTrust.Find(dir, out var repo);
            if (repo == null)
            {
                T("real repository is found", () => false);
                return;
            }
            string why,
                o = GitHistory.Run(repo, 20000, GitSafe.MaxOut, out why, GitHistory.LogArgs("", null, 0, true));
            var all = GitHistory.ParseLog(o);
            T(
                "real: history (" + why + ")",
                () => all.Count == 2 && all[0].s == "Rename" && all[0].r.Any(r => r[0] == '*') && all[0].p[0] == all[1].h
            );
            var one = GitHistory.ParseLog(GitHistory.Run(repo, 20000, GitSafe.MaxOut, out why, GitHistory.LogArgs("", "b.txt", 0, true)));
            T("real: history of a file goes on before its rename (" + why + ")", () => one.Count == 2 && one[1].f == "a.txt");
            var files = GitHistory.ParseFiles(
                GitHistory.Run(repo, 20000, GitSafe.MaxOut, out why, GitHistory.FilesArgs(all[0].h, false)),
                GitHistory.Run(repo, 20000, GitSafe.MaxOut, out _, GitHistory.FilesArgs(all[0].h, true))
            );
            T("real: files of a commit (" + why + ")", () => files.Count == 1 && files[0].s == "R" && files[0].old == "a.txt");
            string first = GitHistory.Run(repo, 20000, GitHistory.MaxDiff, out why, GitHistory.DiffArgs(all[1].h, "a.txt", null));
            T("real: difference of the first commit (" + why + ")", () => first != null && first.Contains("+one"));
            string disk = GitHistory.Run(repo, 20000, GitHistory.MaxDiff, out why, GitHistory.DiffArgs(null, "b.txt", null));
            T(
                "real: file on disk against the last commit (" + why + ")",
                () => disk != null && disk.Contains("-two") && disk.Contains("+2")
            );
            var blame = GitHistory.ParseBlame(GitHistory.Run(repo, 20000, GitSafe.MaxOut, out why, GitHistory.BlameArgs(null, "b.txt")));
            T(
                "real: who changed each line (" + why + ")",
                () => blame.who.Count == 2 && blame.commits[blame.who[0]].s == "First" && blame.commits[blame.who[1]].h == ""
            );
            T("real: branches", () => GitHistory.ParseRefs(GitHistory.Run(repo, 20000, 200000, out _, GitHistory.RefArgs)).Count == 1);
            T("real: no program of the repository was started", () => !File.Exists(ran));
            T(
                "real: paths stay in the repository",
                () =>
                    GitHistory.Relative(repo.Top, Path.Combine(repo.Top, "b.txt")) == "b.txt"
                    && GitHistory.Relative(repo.Top, "../x") == null
                    && GitHistory.Relative(repo.Top, "C:\\Windows\\win.ini") == null
            );
        }
        finally
        {
            try
            {
                foreach (var x in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    File.SetAttributes(x, FileAttributes.Normal);
                Directory.Delete(dir, true);
            }
            catch { }
        }
    }
}
