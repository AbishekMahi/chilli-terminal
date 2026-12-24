using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// app\GitSafe.cs: which filter drivers get neutralised, the environment that does it, trusted folders,
// and the fixed argument lists. The live proof (a hostile repo really running / not running its filter) is
// tests\test-git-hardening.ps1.
static class GitTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string listing =
            "system\tfilter.lfs.clean\nglobal\tfilter.lfs.process\nlocal\tfilter.evil.clean\nlocal\tfilter.evil.process\r\n"
            + "worktree\tfilter.wt.smudge\nlocal\tfilter.a.b.c.required\ncommand\tfilter.cmd.clean\nlocal\tnotfilter.x.clean\nbroken line\n";
        var d = GitSafe.RepoDrivers(listing);
        T("git: local + worktree drivers listed once", () => d != null && d.SequenceEqual(new[] { "evil", "wt", "a.b.c" }));
        T("git: global/system (Git LFS) drivers are left alone", () => !d.Contains("lfs"));
        T("git: command-scope drivers are left alone", () => !d.Contains("cmd"));
        T("git: empty listing = nothing to override", () => GitSafe.RepoDrivers("").Count == 0 && GitSafe.RepoDrivers(null).Count == 0);
        var many = string.Join("\n", Enumerable.Range(0, GitSafe.MaxDrivers + 1).Select(i => "local\tfilter.d" + i + ".clean"));
        T(
            "git: a driver without a name, or with a name that is not valid text = refuse",
            () =>
                GitSafe.RepoDrivers("local\tfilter..clean\n") == null
                && GitSafe.RepoDrivers("local\tfilter.ev\uFFFD.clean\n") == null
                && GitSafe.RepoDrivers("local\tfilter.clean\n").Count == 0
        );
        T("git: more drivers than the cap = refuse (status skipped)", () => GitSafe.RepoDrivers(many) == null);

        var env = GitSafe.Neutralise(new[] { "evil", "we=ird name" });
        string Get(string k) => env.First(kv => kv.Key == k).Value;
        T("git: 4 overrides per driver + count", () => Get("GIT_CONFIG_COUNT") == "8" && env.Count == 17);
        T(
            "git: clean/smudge/process emptied, required false",
            () =>
                Get("GIT_CONFIG_KEY_0") == "filter.evil.clean"
                && Get("GIT_CONFIG_VALUE_0") == ""
                && Get("GIT_CONFIG_KEY_2") == "filter.evil.process"
                && Get("GIT_CONFIG_KEY_3") == "filter.evil.required"
                && Get("GIT_CONFIG_VALUE_3") == "false"
        );
        T("git: odd driver names stay one key (never split on =)", () => Get("GIT_CONFIG_KEY_4") == "filter.we=ird name.clean");
        T("git: no drivers = count 0", () => GitSafe.Neutralise(new string[0]).Single().Value == "0");

        var sa = GitSafe.StatusArgs(
            new GitTrust.Repo
            {
                Top = @"C:\r",
                Git = @"C:\r\.git",
                Common = @"C:\r\.git",
                Id = "",
            }
        );
        T(
            "git: status args keep the 1.1 hardening and add submodule + diff guards",
            () =>
                sa.Contains("core.fsmonitor=false")
                && sa.Contains("core.hooksPath=NUL")
                && sa.Contains("protocol.ext.allow=never")
                && sa.Contains("diff.external=")
                && sa.Contains("--no-optional-locks")
                && sa.Contains("--ignore-submodules=dirty")
                && sa.Contains(@"--git-dir=C:\r\.git")
                && sa.Contains(@"--work-tree=C:\r")
                && sa.Any(x => x.StartsWith("core.excludesFile="))
                && sa.Any(x => x.StartsWith("core.attributesFile="))
                && sa.IndexOf("-C") + 1 == sa.IndexOf(@"C:\r")
                && sa.IndexOf("status") > sa.IndexOf(@"C:\r")
        );
        string repo = Path.Combine(Path.GetTempPath(), "chilli-nogit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(repo, ".git", "objects"));
        File.WriteAllText(Path.Combine(repo, ".git", "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(repo, ".git", "config"), "[core]\n");
        try
        { // a PC without git: said as such, not "not a git folder"
            ProgPath.Source = () => new List<string>();
            ProgPath.Forget();
            T(
                "git: missing git is recognised",
                () =>
                {
                    try
                    {
                        GitSafe.Status(repo, _ => true, out _, out _);
                        return false;
                    }
                    catch (Exception e)
                    {
                        return GitSafe.IsMissing(e);
                    }
                }
            );
        }
        finally
        {
            ProgPath.Source = AgentStart.FreshDirs;
            ProgPath.Forget();
            try
            {
                Directory.Delete(repo, true);
            }
            catch { }
        }
        T(
            "git: other errors are not \"missing git\"",
            () => !GitSafe.IsMissing(new System.ComponentModel.Win32Exception(5)) && !GitSafe.IsMissing(new InvalidOperationException())
        );
        var la = GitSafe.ListArgs(
            new GitTrust.Repo
            {
                Top = @"C:\r",
                Git = @"C:\r\.git",
                Common = @"C:\r\.git",
                Id = "",
            }
        );
        T(
            "git: listing uses --show-scope over all scopes (no --local)",
            () => la.Contains("--show-scope") && la.Contains("--get-regexp") && !la.Contains("--local")
        );
    }
}
