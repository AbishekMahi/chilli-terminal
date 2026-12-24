using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;

// The start page and the installed folders: app\AgentStart.cs and app\InstallPaths.cs
static class StartTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "chilli-start-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            string a = Path.Combine(tmp, "a dir José"),
                b = Path.Combine(tmp, "தமிழ்"),
                c = Path.Combine(tmp, "c");
            foreach (var d in new[] { a, b, c })
                Directory.CreateDirectory(d);
            void Touch(string d, string f)
            {
                File.WriteAllText(Path.Combine(d, f), "");
            }
            Touch(a, "claude.ps1");
            Touch(b, "claude.ps1");
            Touch(b, "claude.cmd");
            Touch(c, "claude.exe");
            Touch(c, "codex.cmd");
            Touch(c, "codex.exe");
            T("find: a .ps1 alone is never chosen", () => AgentStart.Find("claude", AgentStart.Dirs(new[] { a })) == null);
            T(
                "find: the .cmd next to it is",
                () => AgentStart.Find("claude", AgentStart.Dirs(new[] { a, b, c })) == Path.Combine(b, "claude.cmd")
            );
            T(
                "find: .exe before .cmd in one folder",
                () => AgentStart.Find("codex", AgentStart.Dirs(new[] { c })) == Path.Combine(c, "codex.exe")
            );
            T("find: nothing there", () => AgentStart.Find("opencode", AgentStart.Dirs(new[] { a, b, c })) == null);
            T(
                "find: only bare names",
                () =>
                    new[] { "..\\claude", "c:\\x", "a b", "", null, "-x", "a;b" }.All(x =>
                        AgentStart.Find(x, AgentStart.Dirs(new[] { c })) == null
                    )
            );
            T(
                "dirs: no network, relative or unexpanded folders; no doubles",
                () =>
                    AgentStart
                        .Dirs(new[] { "\\\\srv\\x", "bin", "%NOPE%\\x", c, c.ToUpperInvariant() + "\\", "\"" + b + "\"" })
                        .SequenceEqual(new[] { c, b })
            );
            T(
                "expand: registry variables, nested",
                () =>
                    AgentStart.Expand(
                        "%A%\\x;%Z%",
                        n =>
                            n == "A" ? "%B%\\y"
                            : n == "B" ? "C:"
                            : null
                    ) == "C:\\y\\x;%Z%"
            );
            T(
                "path prefix: quotes in a folder name stay text",
                () => AgentStart.PathPrefix(new List<string> { "C:\\it's" }).Contains("'C:\\it''s'")
            );
            T(
                "path prefix: long PATH is cut, not broken",
                () => AgentStart.PathPrefix(Enumerable.Range(0, 2000).Select(i => "C:\\folder" + i).ToList()).Length < 5400
            );
            T(
                "path prefix: test path replaces everything",
                () => AgentStart.PathPrefix(new List<string> { "C:\\x" }, "C:\\t") == "$env:Path='C:\\t'; "
            );
            T(
                "alias: the program file that was found, .cmd or .exe",
                () =>
                    AgentStart
                        .AliasPrefix("claude", "C:\\n\\claude.cmd", " --session-id 1")
                        .Contains("Set-Alias claude 'C:\\n\\claude.cmd'")
                    && AgentStart.AliasPrefix("claude", "C:\\n\\claude.exe", " a|b").Contains("'C:\\n\\claude.exe'")
                    && AgentStart.AliasPrefix("claude", null, "") == ""
            );
            T(
                "alias: not when cmd.exe would read an argument as a command",
                () =>
                    new[] { " --add-dir 'C:\\a&calc'", " x|y", " %PATH%", " ^", " >f" }.All(r =>
                        AgentStart.AliasPrefix("claude", "C:\\n\\claude.cmd", r) == ""
                    )
            );
            T(
                "cmd shell: odd folders are left out",
                () =>
                    AgentStart.CmdPathPrefix(new[] { "C:\\a&b", "C:\\ok dir" }) == "set \"PATH=%PATH%;C:\\ok dir\"&& "
                    && AgentStart.CmdPathPrefix(new[] { "C:\\100%" }) == ""
            );
            T(
                "typed: plain message when missing; comment cannot swallow the end",
                () =>
                {
                    string s = AgentStart.TypedCommand("aider --x # note");
                    return s.Contains("Get-Command 'aider'") && s.Contains("# note\n}else{") && s.Contains("could not find");
                }
            );
            T("typed: a full path is run as it is", () => AgentStart.TypedCommand("& 'C:\\x y\\z.exe' 1") == "& 'C:\\x y\\z.exe' 1");
            // installed layout
            string root = Path.Combine(tmp, "Chilli தமிழ்"),
                v1 = Path.Combine(root, "versions", "1.4.2", "bin"),
                v2 = Path.Combine(root, "versions", "1.5.0", "bin");
            Directory.CreateDirectory(v1);
            Directory.CreateDirectory(v2);
            string e1 = Path.Combine(v1, "Chilli.exe"),
                e2 = Path.Combine(v2, "Chilli.exe");
            T(
                "install: no marker file = not an installation",
                () => InstallPaths.RootOf(v1) == null && InstallPaths.SiblingExes(v2).Count == 0 && InstallPaths.PublicExe(e1) == e1
            );
            File.WriteAllText(Path.Combine(root, "current.txt"), "1.5.0");
            Touch(root, "Chilli.exe");
            T(
                "install: root and starter found",
                () => InstallPaths.RootOf(v1) == root && InstallPaths.PublicExe(e1) == Path.Combine(root, "Chilli.exe")
            );
            var me = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
            Func<string, bool> trusted = img =>
                PipeTrust.CheckAny(
                    new PipeTrust.Facts
                    {
                        Pid = 5,
                        User = me,
                        Image = img,
                    },
                    me,
                    PipeTrust.AppExes(v2)
                ) == null;
            T("cli trust: the previous version of the same installation", () => trusted(e1) && trusted(e2));
            T(
                "cli trust: nothing else",
                () =>
                    !trusted(Path.Combine(root, "Chilli.exe"))
                    && !trusted(Path.Combine(root, "versions", "1.4.2", "Chilli.exe"))
                    && !trusted(Path.Combine(v1, "evil.exe"))
                    && !trusted(Path.Combine(tmp, "versions", "1.4.2", "bin", "Chilli.exe"))
                    && !trusted(null)
            );
            T("cli trust: a plain folder build expects only its own folder", () => PipeTrust.AppExes(@"C:\Apps\Chilli\bin").Length == 1);
        }
        finally
        {
            try
            {
                Directory.Delete(tmp, true);
            }
            catch { }
        }
    }
}
