using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

// Folder facts (app\AwayFacts.cs) on real throw-away git repos, and keep awake (app\KeepAwake.cs): the rule with a
// made-up clock, the real Windows power request read back through the system execution state.
static class AwayTests
{
    static void Git(string dir, params string[] a)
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
            var x in new[]
            {
                "-c",
                "user.name=demo",
                "-c",
                "user.email=demo@example.com",
                "-c",
                "commit.gpgsign=false",
                "-c",
                "core.autocrlf=false",
            }.Concat(a)
        )
            p.ArgumentList.Add(x);
        using (var r = Process.Start(p))
        {
            r.StandardOutput.ReadToEnd();
            r.StandardError.ReadToEnd();
            r.WaitForExit();
            if (r.ExitCode != 0)
                throw new Exception("git " + string.Join(" ", a) + " = " + r.ExitCode);
        }
    }

    static readonly Func<GitTrust.Repo, bool> All = _ => true; // the user's yes; the real one is tested below (GitTrust)

    static string St(string cwd, out string why)
    {
        return GitSafe.Status(cwd, All, out why, out _);
    }

    static string Show(AwayFacts.FolderFacts f, string root)
    {
        return string.Join(",", f.files.Select(x => x.s + ":" + x.path.Substring(root.Length + 1)).OrderBy(x => x, StringComparer.Ordinal));
    }

    [System.Runtime.InteropServices.DllImport("powrprof")]
    static extern uint CallNtPowerInformation(int level, IntPtr inb, uint inl, out uint state, uint len);

    static bool SystemHeld()
    {
        return CallNtPowerInformation(16, IntPtr.Zero, 0, out uint s, 4) == 0 && (s & 1) != 0;
    } // SystemExecutionState, ES_SYSTEM_REQUIRED

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "away: status -z parsed (rename = new + deleted)",
            () =>
                string.Join(
                    ",",
                    AwayFacts
                        .ParseStatus("## main\0 M a b.txt\0?? new/\0R  to.txt\0from.txt\0 D gone.txt\0A  add.txt\0")
                        .Select(x => x.s + ":" + x.path)
                ) == "M:a b.txt,A:new/,D:from.txt,A:to.txt,D:gone.txt,A:add.txt"
        );
        T(
            "away: diff-tree -z parsed",
            () =>
                string.Join(",", AwayFacts.ParseNames("M\0a.txt\0D\0b c.txt\0A\0d.txt\0").Select(x => x.s + ":" + x.path))
                == "M:a.txt,D:b c.txt,A:d.txt"
        );
        T(
            "away: home, its parents and a drive root are too broad",
            () =>
            {
                string h = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return AwayFacts.TooBroad(h)
                    && AwayFacts.TooBroad(Path.GetDirectoryName(h))
                    && AwayFacts.TooBroad("C:\\")
                    && !AwayFacts.TooBroad(Path.Combine(h, "work", "app"));
            }
        );
        T("away: network folder refused", () => !AwayFacts.Folder("\\\\server\\share", 0, null).ok);

        string root = Path.Combine(Path.GetTempPath(), "chilli-away-" + Guid.NewGuid().ToString("N"));
        try
        {
            string r = Path.Combine(root, "repo");
            Directory.CreateDirectory(Path.Combine(r, "sub"));
            Git(r, "init", "-q");
            foreach (var n in new[] { "keep.txt", "edit me.txt", "gone.txt", "later.txt", "sub\\in.txt" })
                File.WriteAllText(Path.Combine(r, n), n);
            var env = DateTimeOffset.UtcNow.AddHours(-2);
            Git(r, "add", "-A");
            Environment.SetEnvironmentVariable("GIT_COMMITTER_DATE", env.ToUnixTimeSeconds() + " +0000");
            Git(r, "commit", "-q", "-m", "one");
            Environment.SetEnvironmentVariable("GIT_COMMITTER_DATE", null);
            var old = DateTime.UtcNow.AddHours(-2);
            foreach (var f in Directory.GetFiles(r, "*.txt", SearchOption.AllDirectories))
                File.SetLastWriteTimeUtc(f, old);
            long since = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeMilliseconds();
            var none = AwayFacts.Folder(r, since, All);
            T("away: git, nothing changed", () => none.ok && none.git && none.files.Count == 0 && none.commits == 0);
            File.AppendAllText(Path.Combine(r, "edit me.txt"), "x");
            File.Delete(Path.Combine(r, "gone.txt"));
            Directory.CreateDirectory(Path.Combine(r, "new", "deep"));
            File.WriteAllText(Path.Combine(r, "new", "deep", "n.txt"), "n");
            File.WriteAllText(Path.Combine(r, "caf\u00e9.txt"), "n");
            var a = AwayFacts.Folder(r, since, All);
            T(
                "away: edited, deleted, new (deep in a new folder, spaces, accents)",
                () => Show(a, r) == "A:caf\u00e9.txt,A:new\\deep\\n.txt,D:gone.txt,M:edit me.txt"
            );
            T("away: every listed change has a time after the last look", () => a.files.All(x => x.at > since));
            var sb = AwayFacts.Folder(Path.Combine(r, "sub"), since, All);
            T("away: a session in a subfolder gets full paths of the repo", () => Show(sb, r) == Show(a, r));
            Git(r, "add", "-A");
            Git(r, "commit", "-q", "-m", "two");
            File.AppendAllText(Path.Combine(r, "later.txt"), "x");
            var c = AwayFacts.Folder(r, since, All);
            T(
                "away: committed work is still listed, with the commit",
                () => c.commits == 1 && Show(c, r) == "A:caf\u00e9.txt,A:new\\deep\\n.txt,D:gone.txt,M:edit me.txt,M:later.txt" && !c.cut
            );
            string q = Path.Combine(root, "fresh");
            Directory.CreateDirectory(q);
            Git(q, "init", "-q");
            File.WriteAllText(Path.Combine(q, "a.txt"), "a");
            var e = AwayFacts.Folder(q, since, All);
            T("away: repo without commits", () => e.ok && Show(e, q) == "A:a.txt");
            Git(q, "add", "-A");
            Git(q, "commit", "-q", "-m", "first");
            var e2 = AwayFacts.Folder(q, since, All);
            T("away: first commit made while away", () => e2.commits == 1 && Show(e2, q) == "A:a.txt");

            // a repo that tries to run its own programs: filter, fsmonitor, hooks path, signature check, external diff
            string mark = Path.Combine(root, "ran.txt"),
                evil = Path.Combine(root, "evil.cmd");
            File.WriteAllText(evil, "@echo ran>>\"" + mark + "\"\r\n");
            string sh = evil.Replace('\\', '/');
            File.WriteAllText(Path.Combine(q, ".gitattributes"), "*.txt filter=evil diff=evil\n");
            foreach (
                var kv in new[]
                {
                    ("filter.evil.clean", sh),
                    ("filter.evil.process", sh),
                    ("core.fsmonitor", sh),
                    ("log.showSignature", "true"),
                    ("gpg.program", sh),
                    ("diff.evil.textconv", sh),
                    ("diff.external", sh),
                    ("diff.evil.command", sh),
                    ("core.pager", sh),
                }
            )
                Git(q, "config", kv.Item1, kv.Item2);
            File.Delete(mark);
            File.WriteAllText(Path.Combine(q, "a.txt"), "b");
            var h = AwayFacts.Folder(q, since, All);
            T("away: a hostile repo runs nothing", () => h.ok && !File.Exists(mark) && h.files.Any(x => x.path.EndsWith("a.txt")));

            // the same repo with driver names the override cannot reach: no name, and a byte that is not text
            string cfg = Path.Combine(q, ".git", "config"),
                clean = File.ReadAllText(cfg);
            foreach (var bad in new[] { "", "ev\u00ff" })
            {
                File.WriteAllText(cfg, clean + "[filter \"" + bad + "\"]\n\tclean = " + sh + "\n", System.Text.Encoding.Latin1);
                File.WriteAllText(Path.Combine(q, ".gitattributes"), "*.txt filter=" + bad + "\n", System.Text.Encoding.Latin1);
                File.WriteAllText(Path.Combine(q, "a.txt"), "c" + bad.Length);
                var hb = AwayFacts.Folder(q, since, All);
                St(q, out _);
                T(
                    "away: hostile filter name (" + (bad == "" ? "empty" : "not valid text") + ") runs nothing, file times are used",
                    () => hb.ok && !hb.git && !File.Exists(mark) && hb.files.Any(x => x.path.EndsWith("a.txt"))
                );
            }
            string y = Path.Combine(root, "far"),
                secret = Path.Combine(root, "outside");
            Directory.CreateDirectory(y);
            Directory.CreateDirectory(secret);
            Git(y, "init", "-q");
            File.WriteAllText(Path.Combine(y, "in.txt"), "i");
            File.WriteAllText(Path.Combine(secret, "private.txt"), "p");
            Git(y, "config", "core.worktree", secret.Replace('\\', '/'));
            var fy = AwayFacts.Folder(y, since, All);
            T("away: a repo cannot point the list at another folder", () => fy.ok && !fy.git && Show(fy, y) == "A:in.txt");
            Git(y, "config", "core.worktree", root.Replace('\\', '/'));
            var fz = AwayFacts.Folder(y, since, All);
            T("away: nor at a folder above it", () => !fz.git && Show(fz, y) == "A:in.txt");
            Func<string, string> look = c => GitTrust.Find(c, out var lr) ?? (lr == null ? null : RepoCheck.Why(lr));
            Func<string, bool> local = c => look(c) == null;
            string z = Path.Combine(root, "net"),
                zc = Path.Combine(z, ".git", "config"),
                alt = Path.Combine(z, ".git", "objects", "info", "alternates");
            Directory.CreateDirectory(z);
            Git(z, "init", "-q");
            string p0 = Path.Combine(root, "nogit");
            Directory.CreateDirectory(p0);
            string zt = File.ReadAllText(zc);
            T(
                "away: a normal repo and a linked worktree pass the look before git",
                () =>
                {
                    Git(r, "worktree", "add", "-q", Path.Combine(root, "wt"));
                    var fw = AwayFacts.Folder(Path.Combine(root, "wt"), since, All);
                    return local(z) && local(r) && fw.git;
                }
            );
            foreach (
                var bad in new[]
                {
                    "[core]\n worktree = //nas.invalid/x\n",
                    "[core]\n worktree = \"\\\\\\\\nas.invalid\\\\x\"\n",
                    "[core]\n worktree = \"/\"/nas.invalid/x\n",
                    "[core]\n worktree = \\\n//nas.invalid/x\n",
                    "[include]\n path = //nas.invalid/x.inc\n",
                    "[include]\n path = %(prefix)/x\n",
                    "[remote \"a]url = \"] worktree = //nas.invalid/x\n",
                }
            )
            {
                File.WriteAllText(zc, zt + bad);
                T("away: config refused before git runs: " + bad.Replace("\n", " ").Trim(), () => !local(z));
            }
            File.WriteAllText(zc, zt + "[remote \"origin\"]\n url = https://example.org/a.git\n");
            T("away: a web address in the config is fine", () => local(z));
            File.WriteAllText(alt, "//nas.invalid/objects\n");
            T("away: network alternates refused", () => !local(z));
            File.Delete(alt);
            string inc = Path.Combine(z, "team.inc");
            File.WriteAllText(zc, zt + "[include]\n path = ../team.inc\n");
            File.WriteAllText(inc, "[alias]\n st = status\n");
            T("git: a harmless included settings file is fine", () => local(z) && St(z, out string w1) != null && w1 == null);
            File.WriteAllText(inc, "[core]\n\tworktree = //nas.invalid/x\n");
            T("git: the included file is looked at too", () => look(z) == "network");
            File.WriteAllText(inc, "[include]\n path = team.inc\n");
            T("git: includes that go round in circles", () => look(z) == "unclear");
            File.WriteAllText(zc, zt + "[remote \"origin\"]\n\turl = //nas.invalid/team/a.git\n\tpushurl = \\\\\\\\nas.invalid\\\\a.git\n");
            T("git: a remote on a company server is fine (status never opens it)", () => local(z));
            File.WriteAllText(zc, zt + "[core]\n\tworktree = \"" + secret.Replace("\\", "\\\\") + "\"\n");
            T("git: Changes panel refuses a work folder elsewhere and says why", () => St(z, out string w2) == null && w2 == "elsewhere");
            File.WriteAllText(zc, zt + "[core]\n\tworktree = ../\n");
            T("git: worktree naming its own folder is fine (submodules do this)", () => local(z) && St(z, out _) != null);
            File.WriteAllText(zc, zt + "[filter \"\"]\n\tclean = x\n");
            T("git: a filter that cannot be switched off says why", () => St(z, out string w4) == null && w4 == "filter");
            File.WriteAllText(zc, zt);
            T("git: no repo = no reason", () => St(p0, out string w5) == null && w5 == null);
            T(
                "git: output over the size limit is stopped",
                () => GitSafe.Run(new List<string> { "help", "-a" }, null, 5000, out int big, 100) == null && big == -2
            );
            T(
                "git: output under the limit comes through",
                () => (GitSafe.Run(new List<string> { "--version" }, null, 5000, out int okx) ?? "").StartsWith("git version") && okx == 0
            );
            string super = Path.Combine(root, "super");
            Directory.CreateDirectory(super);
            Git(super, "init", "-q");
            Git(super, "-c", "protocol.file.allow=always", "submodule", "add", "-q", r.Replace('\\', '/'), "part");
            T(
                "git: a real submodule passes, and so does its parent",
                () => local(super) && local(Path.Combine(super, "part")) && St(Path.Combine(super, "part"), out _) != null
            );
            // settings that hid behind the old line-by-line reading; git's own parser reads them now
            string uni = Path.Combine(z, ".git", "é.cfg"),
                real = Path.Combine(z, ".git", "real.cfg");
            File.WriteAllText(uni, "[core]\n excludesFile = //nas.invalid/s\n");
            File.WriteAllText(real, "[core]\n excludesFile = //nas.invalid/s\n");
            foreach (
                var bad in new[]
                {
                    "[core]\n url = x ;\\\n worktree = //nas.invalid/s\n",
                    "[core]\n url = x\\\\\n worktree = //nas.invalid/s\n",
                    "[include]\n path = é.cfg\n",
                    "[includeIf \"gitdir:**/.gi[tpath=]\"]\n path = real.cfg\n",
                    "[core]\n attributesFile = \\\\\\\\nas.invalid\\\\s\n",
                }
            )
            {
                File.WriteAllText(zc, zt + bad);
                T("git: config refused: " + bad.Replace("\n", " ").Trim(), () => look(z) == "network");
            }
            File.WriteAllText(zc, zt + "[user]\n name = caf\u00e9\n", System.Text.Encoding.Latin1);
            T("git: a config that is not UTF-8 is not guessed at", () => look(z) == "unclear");
            File.WriteAllText(zc, zt + "[core]\n commentString = //\n[remote \"o\"]\n url = //nas.invalid/a.git\n");
            T("git: a comment sign is not a network path", () => local(z));
            File.WriteAllText(zc, zt);
            File.WriteAllText(alt, "\"\\057\\057nas.invalid\\057s\"\n");
            T("git: a quoted alternates line refused", () => look(z) == "unclear");
            File.Delete(alt);
            string bare = Path.Combine(z, "sub");
            Directory.CreateDirectory(Path.Combine(bare, "objects"));
            Directory.CreateDirectory(Path.Combine(bare, "refs"));
            File.WriteAllText(Path.Combine(bare, "HEAD"), "ref: refs/heads/main\n");
            File.WriteAllText(Path.Combine(bare, "config"), "[core]\n bare = false\n worktree = " + secret.Replace('\\', '/') + "\n");
            T(
                "git: a bare repo inside a repo is not used: the folder belongs to the one above",
                () =>
                {
                    string o = GitSafe.Status(bare, All, out string wb, out var rb);
                    return rb.Top.EndsWith("\\net") && (o == null || !o.Contains("private.txt"));
                }
            );
            Directory.CreateDirectory(Path.Combine(z, "plain"));
            Git(super, "-c", "protocol.file.allow=always", "submodule", "add", "-q", r.Replace('\\', '/'), "c#lib");
            T("git: a submodule in a folder with # passes", () => local(super) && local(Path.Combine(super, "c#lib")));

            // hidden test windows (app\TestWindowRule.cs)
            T(
                "test window: the normal install is never hidden, whatever the variables say",
                () =>
                    new[] { null, "" }.All(n =>
                        new[] { null, "", "0", "1" }.All(v =>
                            new[] { null, "", "0", "1" }.All(hd =>
                                new[] { null, "", @"C:\Users\x\AppData\Roaming\Chilli", @"C:\a\.test-profile\x" }.All(d =>
                                    !TestWindowRule.Hidden(n, d, v, hd)
                                )
                            )
                        )
                    )
            );
            T(
                "test window: hidden by default in a test profile",
                () =>
                    TestWindowRule.Hidden("away", @"C:\r\.test-profile\away", null, null)
                    && TestWindowRule.Hidden("away", "C:/r/.Test-Profile/away", "", "")
            );
            T(
                "test window: CHILLI_TEST_VISIBLE=1 shows it, also over the old switch",
                () =>
                    !TestWindowRule.Hidden("away", @"C:\r\.test-profile\away", "1", null)
                    && !TestWindowRule.Hidden("away", @"C:\r\.test-profile\away", "1", "1")
            );
            T(
                "test window: a named profile for daily use keeps its window",
                () =>
                    !TestWindowRule.Hidden("work", @"D:\data\work", null, null)
                    && !TestWindowRule.Hidden("work", null, null, null)
                    && !TestWindowRule.Hidden("work", @"D:\my.test-profile\x", null, null)
                    && TestWindowRule.Hidden("work", @"D:\data\work", null, "1")
            );
            T(
                "test window: no place on a screen is accepted, off-screen places are kept",
                () =>
                    TestWindowRule.KeepOff(0, 1400, 0) == TestWindowRule.FarX
                    && TestWindowRule.KeepOff(-1000, 1400, 0) == TestWindowRule.FarX
                    && TestWindowRule.KeepOff(-3200, 400, 0) == -3200
                    && TestWindowRule.KeepOff(-3200, 400, -3440) == TestWindowRule.FarX
                    && TestWindowRule.KeepOff(-20000, 1400, -1920) == -20000
            );
            // the user's click is the gate
            string store = GitTrust.FileName;
            GitTrust.FileName = Path.Combine(root, "store", "gittrust.dat");
            try
            {
                string h1 = Path.Combine(root, "own"),
                    h2 = Path.Combine(h1, "inner"),
                    h3 = Path.Combine(root, "own2");
                foreach (var x in new[] { h1, h2, h3 })
                {
                    Directory.CreateDirectory(x);
                    Git(x, "init", "-q");
                    File.WriteAllText(Path.Combine(x, "f.txt"), "1");
                }
                Func<string, bool> has = p => GitTrust.Find(p, out var x) == null && GitTrust.Has(x);

                T(
                    "trust: not allowed = the question, no list",
                    () =>
                        GitSafe.Status(h1, GitTrust.Has, out string w, out var rr) == null
                        && w == "ask"
                        && rr.Top == GitTrust.Final(h1, out _)
                );
                T(
                    "trust: not allowed = git is not even looked for",
                    () =>
                    {
                        var src = ProgPath.Source;
                        ProgPath.Forget();
                        bool asked = false;
                        ProgPath.Source = () =>
                        {
                            asked = true;
                            return new List<string>();
                        };
                        try
                        {
                            GitSafe.Status(h1, GitTrust.Has, out _, out _);
                            var fa = AwayFacts.Folder(h1, since, GitTrust.Has);
                            return !asked && fa.ask && !fa.git && Show(fa, h1).Contains("f.txt");
                        }
                        finally
                        {
                            ProgPath.Source = src;
                            ProgPath.Forget();
                        }
                    }
                );
                T(
                    "trust: allowed by the click, also from a subfolder",
                    () =>
                    {
                        GitTrust.Find(h1, out var x);
                        Directory.CreateDirectory(Path.Combine(h1, "s"));
                        return GitTrust.Add(x)
                            && has(h1)
                            && has(Path.Combine(h1, "s"))
                            && GitSafe.Status(h1, GitTrust.Has, out string w, out _) != null
                            && w == null
                            && AwayFacts.Folder(h1, since, GitTrust.Has).git;
                    }
                );
                T("trust: not the repository below it, not the one beside it", () => !has(h2) && !has(h3));
                T("trust: other letters in the path are the same folder", () => has(h1.ToUpperInvariant()) && has(h1.Replace('\\', '/')));
                string j = Path.Combine(root, "link");
                Process
                    .Start(
                        new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + j + "\" \"" + h1 + "\"")
                        {
                            CreateNoWindow = true,
                            UseShellExecute = false,
                        }
                    )
                    .WaitForExit();
                T(
                    "trust: a junction counts as the folder it leads to",
                    () => has(j) && GitTrust.Find(j, out var x) == null && x.Top == GitTrust.Final(h1, out _)
                );
                Directory.Delete(j);
                Process
                    .Start(
                        new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + j + "\" \"" + h3 + "\"")
                        {
                            CreateNoWindow = true,
                            UseShellExecute = false,
                        }
                    )
                    .WaitForExit();
                T("trust: the junction moved to another folder asks again", () => !has(j));
                string inJ = Path.Combine(h1, "jx");
                Process
                    .Start(
                        new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + inJ + "\" \"" + secret + "\"")
                        {
                            CreateNoWindow = true,
                            UseShellExecute = false,
                        }
                    )
                    .WaitForExit();
                T(
                    "status: nothing behind a junction in the folder is shown",
                    () =>
                        GitSafe.Inside(h1, "jx/private.txt") == null
                        && GitSafe.Inside(h1, "f.txt") != null
                        && !AwayFacts.Folder(h1, since, GitTrust.Has).files.Any(x => x.path.EndsWith("private.txt"))
                );
                Directory.Delete(inJ);
                string data = File.ReadAllText(GitTrust.FileName),
                    bytes = Encoding.Latin1.GetString(Convert.FromBase64String(data)); // in base64 any three letters turn up by chance
                T(
                    "trust: the file is not readable text and leaves no older copy",
                    () => !bytes.Contains("own") && !File.Exists(GitTrust.FileName + ".bak")
                );
                T(
                    "trust: a file written by hand counts as empty",
                    () =>
                    {
                        File.WriteAllText(GitTrust.FileName, "{\"v\":1,\"items\":[{\"Top\":\"" + h1.Replace("\\", "\\\\") + "\"}]}");
                        bool a1 = has(h1);
                        File.WriteAllText(
                            GitTrust.FileName,
                            Convert.ToBase64String(
                                LauncherSeal.Lock(System.Text.Encoding.UTF8.GetBytes("{\"v\":1}"), "Chilli.launcher-ack.v1")
                            )
                        );
                        bool a2 = has(h1);
                        File.WriteAllText(GitTrust.FileName, data);
                        return !a1 && !a2 && has(h1);
                    }
                );
                T(
                    "trust: the file copied from another data folder counts as empty",
                    () =>
                    {
                        string mine = GitTrust.FileName;
                        try
                        {
                            GitTrust.FileName = Path.Combine(root, "store2", "gittrust.dat");
                            Directory.CreateDirectory(Path.Combine(root, "store2"));
                            File.WriteAllText(GitTrust.FileName, data);
                            return !has(h1);
                        }
                        finally
                        {
                            GitTrust.FileName = mine;
                        }
                    }
                );
                T(
                    "trust: the same place with another .git asks again",
                    () =>
                    {
                        string g = Path.Combine(h1, ".git");
                        Directory.Move(g, g + "x");
                        Git(h1, "init", "-q");
                        bool r1 = !has(h1);
                        foreach (var x in Directory.GetFiles(g, "*", SearchOption.AllDirectories))
                            File.SetAttributes(x, FileAttributes.Normal);
                        Directory.Delete(g, true);
                        bool none2 = !has(h1);
                        File.WriteAllText(g, "gitdir: " + h3.Replace('\\', '/') + "/.git\n");
                        bool r2 = !has(h1);
                        File.Delete(g);
                        Directory.Move(g + "x", g);
                        return r1 && none2 && r2 && has(h1);
                    }
                );
                T(
                    "trust: removed = asks again",
                    () =>
                    {
                        GitTrust.Find(h1, out var x);
                        return GitTrust.Remove(x.Top) && !has(h1) && GitTrust.List().Count == 0;
                    }
                );
                T(
                    "git: a linked worktree and its main folder are allowed one by one",
                    () =>
                    {
                        GitTrust.Find(r, out var x);
                        GitTrust.Add(x);
                        return has(r) && !has(Path.Combine(root, "wt")) && St(Path.Combine(root, "wt"), out string w) != null && w == null;
                    }
                );

                // programs are never taken from the folder Chilli was started from (NoDefaultCurrentDirectoryInExePath hides that when Claude Code started it)
                string trap = Path.Combine(root, "trap"),
                    cwd0 = Environment.CurrentDirectory,
                    nd = Environment.GetEnvironmentVariable("NoDefaultCurrentDirectoryInExePath"),
                    path0 = Environment.GetEnvironmentVariable("PATH");
                Directory.CreateDirectory(trap);
                foreach (var x in new[] { "git", "ssh", "node", "pwsh", "claude", "explorer", "notepad", "trapme" })
                    File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(trap, x + ".exe"));
                try
                {
                    Environment.SetEnvironmentVariable("NoDefaultCurrentDirectoryInExePath", null);
                    Environment.CurrentDirectory = trap;
                    ProgPath.Forget();
                    T(
                        "programs: the trap works on the old way (this test sees the bug)",
                        () =>
                        {
                            using (
                                var p = Process.Start(
                                    new ProcessStartInfo("trapme")
                                    {
                                        UseShellExecute = false,
                                        CreateNoWindow = true,
                                        RedirectStandardOutput = true,
                                    }
                                )
                            )
                            {
                                p.WaitForExit();
                                return true;
                            }
                        }
                    );
                    T(
                        "programs: git from the start folder is not used",
                        () => (GitSafe.Run(new List<string> { "--version" }, null, 5000, out _) ?? "").StartsWith("git version")
                    );
                    foreach (var pth in new[] { ".;" + path0, ";" + path0, trap.Substring(2) + ";" + path0 })
                    {
                        ProgPath.Source = () => AgentStart.Dirs(AgentStart.Split(pth));
                        ProgPath.Forget();
                        T(
                            "programs: PATH entries that depend on a current folder do not count: " + pth.Substring(0, 2),
                            () => ProgPath.Find("trapme") == null && !(ProgPath.Find("git") ?? trap).StartsWith(trap)
                        );
                    }
                    ProgPath.Source = () => AgentStart.Dirs(AgentStart.Split(trap + ";" + path0));
                    ProgPath.Forget();
                    T(
                        "programs: a PATH folder inside the repository does not count for git",
                        () =>
                            ProgPath.Find("git").StartsWith(trap)
                            && !ProgPath.Find("git", trap).StartsWith(trap)
                            && !ProgPath.Find("git", root).StartsWith(root)
                    );
                    ProgPath.Source = AgentStart.FreshDirs;
                    ProgPath.Forget();
                    T(
                        "programs: Windows' own come from the Windows folder",
                        () =>
                            ProgPath.ForShell("notepad.exe").StartsWith(Environment.SystemDirectory)
                            && ProgPath.ForShell("explorer.exe").StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows))
                            && ProgPath.Explorer.EndsWith(":\\Windows\\explorer.exe", StringComparison.OrdinalIgnoreCase)
                    );
                    T(
                        "programs: a session's command line gets a full path",
                        () =>
                            ProgPath.CommandLine("powershell.exe -NoLogo x").StartsWith("\"" + Environment.SystemDirectory)
                            && ProgPath.CommandLine("powershell.exe -NoLogo x").EndsWith("powershell.exe\" -NoLogo x")
                            && ProgPath.CommandLine("\"cmd\" /k a").EndsWith("cmd.exe\" /k a")
                    );
                    T(
                        "programs: a full path stays as it is",
                        () =>
                            ProgPath.CommandLine("\"C:\\a b\\x.exe\" -y") == "\"C:\\a b\\x.exe\" -y"
                            && ProgPath.CommandLine("C:\\Program Files\\x.exe -y") == "C:\\Program Files\\x.exe -y"
                    );
                    T(
                        "programs: names that are nowhere and paths without a start are refused",
                        () =>
                            new[]
                            {
                                "trapme",
                                "trapme.exe -x",
                                ".\\trapme.exe",
                                "trap\\x.exe",
                                "\\trapme.exe",
                                "C:trapme.exe",
                                "..\\trap\\trapme.exe",
                                "",
                                "\"\"",
                            }.All(x =>
                            {
                                try
                                {
                                    ProgPath.CommandLine(x);
                                    return false;
                                }
                                catch (FileNotFoundException)
                                {
                                    return true;
                                }
                            })
                            && new[] { "trapme", ".\\trapme.exe", "trap/trapme.exe", "C:trapme.exe", "\\\\nas.invalid\\x\\y.exe", "" }.All(
                                x => ProgPath.ForShell(x) == null
                            )
                    );
                    T(
                        "programs: web addresses and files pass to Windows unchanged",
                        () =>
                            ProgPath.ForShell("https://example.org/a%20b") == "https://example.org/a%20b"
                            && ProgPath.ForShell("C:\\a b\\x.txt") == "C:\\a b\\x.txt"
                    );
                    ProgPath.LeaveStartFolder();
                    T(
                        "programs: Chilli leaves the start folder",
                        () => Environment.CurrentDirectory.Equals(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase)
                    );
                    // npm's claude.cmd starts "node" by name through cmd.exe, in the project folder
                    string npm = Path.Combine(root, "npm");
                    Directory.CreateDirectory(npm);
                    File.WriteAllText(Path.Combine(npm, "claude.cmd"), "@echo off\r\nnode -v\r\n");
                    File.WriteAllText(Path.Combine(npm, "node.cmd"), "@echo REAL-NODE\r\n");
                    string Sh(string exe, string args)
                    {
                        var psi = new ProcessStartInfo(ProgPath.CommandLine(exe).Trim('"'), args)
                        {
                            WorkingDirectory = trap,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                        };
                        psi.Environment.Remove("NoDefaultCurrentDirectoryInExePath");
                        psi.Environment["PATH"] = npm + ";" + Environment.SystemDirectory;
                        using (var p = Process.Start(psi))
                        {
                            string o = p.StandardOutput.ReadToEnd();
                            p.WaitForExit();
                            return o;
                        }
                    }
                    File.Delete(Path.Combine(trap, "claude.exe"));
                    T(
                        "agents: without the guard cmd.exe takes node out of the project (this test sees the bug)",
                        () => !Sh("cmd.exe", "/c claude").Contains("REAL-NODE")
                    );
                    T(
                        "agents: cmd.exe shell, node out of the project is not used",
                        () => Sh("cmd.exe", "/c " + AgentStart.GuardCmd("claude")).Contains("REAL-NODE")
                    );
                    string ps = AgentStart.GuardPs("claude") + "; \"left:$env:NoDefaultCurrentDirectoryInExePath.\"";
                    T(
                        "agents: PowerShell, the same, and your own typing afterwards is unchanged",
                        () =>
                        {
                            string o = Sh(
                                "powershell.exe",
                                "-NoProfile -ExecutionPolicy Bypass -EncodedCommand "
                                    + Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ps))
                            );
                            return o.Contains("REAL-NODE") && o.Contains("left:.");
                        }
                    );
                }
                finally
                {
                    Environment.CurrentDirectory = cwd0;
                    Environment.SetEnvironmentVariable("NoDefaultCurrentDirectoryInExePath", nd);
                    ProgPath.Source = AgentStart.FreshDirs;
                    ProgPath.Forget();
                }
            }
            finally
            {
                GitTrust.FileName = store;
            }
            T(
                "programs: %NAME% in a link or a full path is not filled in",
                () =>
                {
                    Environment.SetEnvironmentVariable("CH_T_SECRET", "Zq9");
                    return ProgPath.ForShell("https://x.example/?k=%CH_T_SECRET%") == "https://x.example/?k=%CH_T_SECRET%"
                        && ProgPath.ForShell("C:\\a %CH_T_SECRET%.txt") == "C:\\a %CH_T_SECRET%.txt"
                        && ProgPath.ForShell("%SystemRoot%\\notepad.exe").EndsWith("\\notepad.exe")
                        && ProgPath.ForShell("%CH_T_SECRET%") == null;
                }
            );
            foreach (
                var bad in new[]
                {
                    "[lfs \"extension.x\"]\n clean = cmd /c rem\n priority = 0\n",
                    "[lfs]\n storage = C:/x\n",
                    "[lfs \"customtransfer.x\"]\n path = x\n",
                }
            )
            {
                File.WriteAllText(zc, zt + bad);
                T(
                    "git: LFS settings of the repo that name a program or a folder: git does not run: "
                        + bad.Split('\n')[0]
                        + bad.Split('\n')[1],
                    () => St(z, out string w) == null && w == "filter"
                );
            }
            File.WriteAllText(
                zc,
                zt
                    + "[lfs]\n repositoryformatversion = 0\n[lfs \"https://host.invalid/a.git/info/lfs\"]\n access = basic\n locksverify = true\n"
            );
            T("git: what git-lfs writes itself is fine", () => St(z, out string w) != null && w == null);
            File.WriteAllText(zc, zt);
            // the small ones
            File.WriteAllText(zc, zt);
            File.WriteAllText(Path.Combine(z, "seen.log"), "x");
            string ign = Path.Combine(root, "ign");
            File.WriteAllText(ign, "*.log\n");
            Git(z, "config", "core.excludesFile", ign.Replace('\\', '/'));
            T("git: the repo cannot name a file with ignore rules", () => (St(z, out _) ?? "").Contains("seen.log"));
            File.WriteAllText(zc, zt);
            foreach (
                var bad in new[]
                {
                    "[core]\n excludesFile = /??/UNC/nas.invalid/s\n",
                    "[core]\n attributesFile = \"\\\\??\\\\UNC\\\\nas.invalid\\\\s\"\n",
                    "[include]\n path = \"\\\\??\\\\C:\\\\x\"\n",
                }
            )
            {
                File.WriteAllText(zc, zt + bad);
                T("git: \\??\\ paths refused: " + bad.Replace("\n", " ").Trim(), () => look(z) == "network");
            }
            File.WriteAllText(zc, zt);
            foreach (var bad in new[] { " ../real", "../real ", "\t../real" })
            {
                File.WriteAllText(alt, bad + "\n");
                T("git: a path with a blank at its start or end is not guessed at", () => look(z) == "unclear");
            }
            File.Delete(alt);
            T(
                "git: names outside the folder are dropped",
                () =>
                    new[] { "../x", "a/../../x", "/x", "C:/x", "\\\\nas\\x", "a:b", "" }.All(x => GitSafe.Inside(z, x) == null)
                    && GitSafe.Inside(z, "a/b c.txt") == Path.Combine(z, "a", "b c.txt")
            );
            T(
                "git: lines for the panel (rename = the new name)",
                () =>
                    string.Join(
                        "|",
                        GitSafe
                            .Entries("## main...o/main\0 M a b.txt\0R  new.txt\0old.txt\0?? caf\u00e9.txt\0")
                            .Select(x => x.s + ":" + x.path)
                    ) == "M:a b.txt|R:new.txt|??:caf\u00e9.txt"
            );
            string g2 = Path.Combine(root, "gf");
            Directory.CreateDirectory(g2);
            File.WriteAllText(Path.Combine(g2, ".git"), "gitdir: //nas.invalid/repo\n");
            T(
                "away: a .git file that names a network folder refused, also from below",
                () =>
                {
                    Directory.CreateDirectory(Path.Combine(g2, "s"));
                    return !local(g2) && !local(Path.Combine(g2, "s"));
                }
            );

            string p = Path.Combine(root, "plain");
            Directory.CreateDirectory(Path.Combine(p, "node_modules"));
            File.WriteAllText(Path.Combine(p, "o.txt"), "o");
            File.SetCreationTimeUtc(Path.Combine(p, "o.txt"), old);
            File.SetLastWriteTimeUtc(Path.Combine(p, "o.txt"), old);
            File.WriteAllText(Path.Combine(p, "m.txt"), "m");
            File.SetCreationTimeUtc(Path.Combine(p, "m.txt"), old);
            File.WriteAllText(Path.Combine(p, "n.txt"), "n");
            File.WriteAllText(Path.Combine(p, "node_modules", "x.txt"), "x");
            var w = AwayFacts.Folder(p, since, All);
            T("away: folder without git uses file times", () => w.ok && !w.git && Show(w, p) == "A:n.txt,M:m.txt");
        }
        finally
        {
            try
            {
                foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(root, true);
            }
            catch { }
        }

        // Keep awake
        KeepAwakeRule R(bool on = true, bool bat = false)
        {
            return new KeepAwakeRule
            {
                Known = true,
                On = on,
                Battery = bat,
            };
        }
        void Work(KeepAwakeRule k, int id, long from, long to)
        {
            for (long t = from; t <= to; t += 200)
                k.Output(id, t);
        }
        T(
            "awake: nothing before the settings are known",
            () =>
                !new KeepAwakeRule { On = true }
                    .Decide(1, true)
                    .hold
        );
        T(
            "awake: steady output = working",
            () =>
            {
                var k = R();
                Work(k, 1, 100000, 104000);
                return k.Active(104000).Count == 1 && k.Decide(1, true).hold;
            }
        );
        T(
            "awake: one redraw is not work",
            () =>
            {
                var k = R();
                Work(k, 1, 100000, 100600);
                return k.Active(100700).Count == 0;
            }
        );
        T(
            "awake: echo of typing is not work",
            () =>
            {
                var k = R();
                for (long t = 100000; t < 130000; t += 300)
                {
                    k.Typed(1, t);
                    k.Output(1, t + 20);
                }
                return k.Active(130000).Count == 0;
            }
        );
        T(
            "awake: short silence keeps it, 60 s ends it",
            () =>
            {
                var k = R();
                Work(k, 1, 100000, 104000);
                return k.Active(104000 + 50000).Count == 1 && k.Active(104000 + 60001).Count == 0;
            }
        );
        T(
            "awake: waiting for an answer releases at once, working again counts",
            () =>
            {
                var k = R();
                Work(k, 1, 100000, 104000);
                k.Asking(new[] { 1 });
                bool a = k.Active(104100).Count == 0;
                k.Asking(new int[0]);
                return a && k.Active(104200).Count == 1;
            }
        );
        T(
            "awake: an ended session releases at once",
            () =>
            {
                var k = R();
                Work(k, 1, 100000, 104000);
                k.Ended(1);
                return k.Active(104100).Count == 0;
            }
        );
        T(
            "awake: start is reported once, AnyWorking says when checking can stop",
            () =>
            {
                var k = R();
                int n = 0;
                for (long t = 100000; t <= 104000; t += 200)
                    if (k.Output(1, t))
                        n++;
                k.Asking(new[] { 1 });
                k.Active(104100);
                bool a = k.AnyWorking;
                k.Active(170000);
                return n == 1 && a && !k.AnyWorking;
            }
        );
        T(
            "awake: one of two still working holds",
            () =>
            {
                var k = R();
                Work(k, 1, 100000, 104000);
                Work(k, 2, 100000, 104000);
                k.Ended(1);
                return k.Active(104100).SequenceEqual(new[] { 2 });
            }
        );
        T(
            "awake: battery off by default, on with the setting",
            () => R().Decide(1, false) == (false, "battery") && R(true, true).Decide(1, false) == (true, "working")
        );
        T(
            "awake: switched off or idle = no hold",
            () => R(false).Decide(3, true) == (false, "off") && R().Decide(0, true) == (false, "idle")
        );
        T(
            "awake: agent programs by name",
            () =>
                KeepAwakeRule.IsAgent("codex.exe")
                && KeepAwakeRule.IsAgent("Claude.exe")
                && !KeepAwakeRule.IsAgent("node.exe")
                && !KeepAwakeRule.IsAgent(null)
        );
        bool before = SystemHeld();
        using (var h = new PowerHold())
        {
            T("awake: the Windows request is accepted", () => h.Set(true) && h.Held && h.Set(true));
            T("awake: Windows reports 'system required' while held", SystemHeld);
            T("awake: released", () => !h.Set(false) && !h.Held);
            if (!before)
                T("awake: Windows no longer reports it", () => !SystemHeld());
            else
                Console.WriteLine("note: another program already keeps this PC awake, release not visible system-wide");
            T("awake: can be taken again", () => h.Set(true));
        }
        if (!before)
            T("awake: gone after the object is closed", () => !SystemHeld());
    }
}
