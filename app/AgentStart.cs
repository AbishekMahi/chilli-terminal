using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Which agents are on this computer, and how to start them so that it works on a fresh Windows.
//  - The search PATH is read from the registry every time: the session host keeps the PATH it was started with, which misses
//    an agent installed later.
//  - npm puts claude.ps1 next to claude.cmd and Windows PowerShell prefers the .ps1, which a fresh Windows refuses to run
//    ("running scripts is disabled"). The .cmd is used instead; the user's script policy is never read or changed.
// No window code, tested in tests/cs/StartTests.cs. The window side is app/StartHost.cs.
static class AgentStart
{
    public sealed class Agent
    {
        public string Id,
            Name,
            Exe;
    }

    // the install commands and links are texts of the page (web/start.js)
    public static readonly Agent[] Known =
    {
        new Agent
        {
            Id = "claude",
            Name = "Claude Code",
            Exe = "claude",
        },
        new Agent
        {
            Id = "codex",
            Name = "Codex",
            Exe = "codex",
        },
        new Agent
        {
            Id = "opencode",
            Name = "OpenCode",
            Exe = "opencode",
        },
    };

    public static Agent ById(string id)
    {
        return Known.FirstOrDefault(a => a.Id == id);
    }

    // ---------------- where to look ----------------
    // folders in search order: this process's PATH, then what the registry has now, then the usual install folders.
    // Only plain local drive paths (a network folder could hang the search or run somebody else's program).
    public static List<string> Dirs(params IEnumerable<string>[] sources)
    {
        var res = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var src in sources)
        foreach (var raw in src ?? new string[0])
        {
            string d = (raw ?? "").Trim().Trim('"');
            if (!Os.Mac)
                d = d.Replace('/', '\\');
            if (d.Length > 3)
                d = d.TrimEnd(Os.Sep);
            if (d.Length == 0 || d.IndexOf('%') >= 0 || !SafePath.IsLocalDrivePath(d))
                continue;
            if (seen.Add(d))
                res.Add(d);
        }
        return res;
    }

    public static string[] Split(string path)
    {
        return (path ?? "").Split(new[] { Os.Mac ? ':' : ';' }, StringSplitOptions.RemoveEmptyEntries);
    }

    // %NAME% from the given lookup (the registry's own variables: %NVM_HOME% may be newer than this process)
    public static string Expand(string s, Func<string, string> lookup)
    {
        for (int i = 0; i < 3 && s != null && s.IndexOf('%') >= 0; i++)
        {
            string t = Regex.Replace(s, "%([^%;]+)%", m => lookup(m.Groups[1].Value) ?? m.Value);
            if (t == s)
                break;
            s = t;
        }
        return s;
    }

    static List<string> RegistryDirs()
    {
        var res = new List<string>();
        try
        {
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string machinePath = null,
                userPath = null;
            foreach (bool machine in new[] { true, false })
                using (
                    var k = machine
                        ? Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment")
                        : Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Environment")
                )
                    if (k != null)
                        foreach (var n in k.GetValueNames())
                        {
                            string v = k.GetValue(n, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                            if (v == null)
                                continue;
                            if (n.Equals("Path", StringComparison.OrdinalIgnoreCase))
                            {
                                if (machine)
                                    machinePath = v;
                                else
                                    userPath = v;
                            }
                            else
                                env[n] = v;
                        }
            Func<string, string> look = n => env.TryGetValue(n, out var v) ? v : Environment.GetEnvironmentVariable(n);
            res.AddRange(Split(Expand(machinePath, look)));
            res.AddRange(Split(Expand(userPath, look)));
        }
        catch
        {
            // the registry cannot be read: the PATH of this process and the usual folders are still searched
        }
        return res;
    }

    static IEnumerable<string> UsualDirs()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (Os.Mac)
        { // after the PATH of the login shell (LoginPath)
            foreach (
                var d in new[]
                {
                    Path.Combine(home, ".local", "bin"),
                    Path.Combine(home, ".claude", "local"),
                    "/opt/homebrew/bin",
                    "/usr/local/bin",
                    Path.Combine(home, ".opencode", "bin"),
                    Path.Combine(home, ".bun", "bin"),
                    Path.Combine(home, ".npm-global", "bin"),
                    Path.Combine(home, ".volta", "bin"),
                    Path.Combine(home, ".cargo", "bin"),
                    "/usr/bin",
                    "/bin",
                    "/usr/sbin",
                    "/sbin",
                }
            )
                yield return d;
            yield break;
        }
        yield return Path.Combine(home, ".local", "bin"); // Claude Code's own installer (it does not always add it to PATH)
        yield return Path.Combine(roam, "npm"); // npm install -g
        yield return Path.Combine(home, ".opencode", "bin");
        yield return Path.Combine(home, ".bun", "bin");
        yield return Path.Combine(home, "scoop", "shims");
        yield return Path.Combine(local, "Microsoft", "WinGet", "Links");
    }

    // Only for tests: with a test profile, CHILLI_TEST_PATH is the whole search path (a PC where nothing is installed)
    public static string TestPath
    {
        get { return Profile.Name.Length > 0 ? Environment.GetEnvironmentVariable("CHILLI_TEST_PATH") : null; }
    }

    public static List<string> FreshDirs()
    {
        string t = TestPath;
        if (t != null)
            return Dirs(Split(t));
        if (Os.Mac)
            return Dirs(Split(LoginPath()), Split(Environment.GetEnvironmentVariable("PATH")), UsualDirs());
        // a mapped network drive that is not reachable would stop the window for many seconds: left out
        var net = new Dictionary<char, bool>();
        return Dirs(Split(Environment.GetEnvironmentVariable("PATH")), RegistryDirs(), UsualDirs())
            .Where(d =>
            {
                char c = char.ToUpperInvariant(d[0]);
                if (!net.TryGetValue(c, out bool n))
                {
                    try
                    {
                        n = new DriveInfo(c + ":\\").DriveType == DriveType.Network;
                    }
                    catch
                    {
                        n = true;
                    }
                    net[c] = n;
                }
                return !n;
            })
            .ToList();
    }

    // An app started from the Dock has almost no PATH; the user's own is made by the start files of their shell (Homebrew, nvm).
    // Asked once from a login shell, in the background at the start, then kept for a while.
    const int LoginShellMs = 5000,
        LoginPathKeepMs = 120000;
    static string loginPath;
    static long loginAt;
    static readonly object loginGate = new object();

    public static string LoginPath()
    {
        if (!Os.Mac)
            return "";
        lock (loginGate)
        {
            if (loginPath != null && Environment.TickCount64 - loginAt < LoginPathKeepMs)
                return loginPath;
            string got = null,
                mark = Guid.NewGuid().ToString("N"),
                sh = Environment.GetEnvironmentVariable("SHELL");
            if (string.IsNullOrEmpty(sh) || !File.Exists(sh))
                sh = "/bin/zsh";
            try
            {
                var i = new System.Diagnostics.ProcessStartInfo(sh)
                {
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                };
                foreach (var a in new[] { "-l", "-i", "-c", "printf '" + mark + "%s" + mark + "' \"$PATH\"" })
                    i.ArgumentList.Add(a);
                if (Path.GetFileName(sh) == "fish")
                    i.ArgumentList[3] = "printf '" + mark + "%s" + mark + "' (string join : $PATH)";
                using (var p = System.Diagnostics.Process.Start(i))
                {
                    p.StandardInput.Close();
                    var o = p.StandardOutput.ReadToEndAsync();
                    var e = p.StandardError.ReadToEndAsync();
                    if (!o.Wait(LoginShellMs))
                        try
                        {
                            p.Kill(true);
                        }
                        catch
                        {
                            // it ended by itself
                        }
                    else
                    {
                        string t = o.Result;
                        int a = t.IndexOf(mark),
                            b = a < 0 ? -1 : t.IndexOf(mark, a + mark.Length);
                        if (b > a)
                            got = t.Substring(a + mark.Length, b - a - mark.Length);
                    }
                }
            }
            catch
            {
                // no login shell: the usual folders are still searched
            }
            loginPath = got ?? loginPath ?? "";
            loginAt = Environment.TickCount64;
            return loginPath;
        }
    }

    // the program file for a bare command name: per folder .exe, then .cmd, then .bat. A .ps1 is never chosen.
    static readonly Regex Bare = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._+-]{0,63}$");

    public static bool IsBareName(string s)
    {
        return s != null && Bare.IsMatch(s);
    }

    public static string Find(string name, List<string> dirs)
    {
        if (!IsBareName(name))
            return null;
        if (Os.Mac)
        {
            foreach (var d in dirs)
                try
                {
                    string p = Path.Combine(d, name);
                    if (ProgPath.Runs(p))
                        return p;
                }
                catch
                {
                    // a folder that cannot be read has no program for us
                }
            return null;
        }
        bool ext = Regex.IsMatch(name, @"\.(exe|cmd|bat|com)$", RegexOptions.IgnoreCase);
        foreach (var d in dirs)
        foreach (var e in ext ? new[] { "" } : new[] { ".exe", ".cmd", ".bat" })
            try
            {
                string p = Path.Combine(d, name + e);
                if (File.Exists(p))
                    return p;
            }
            catch
            {
                // a folder that cannot be read has no program for us
            }
        return null;
    }

    // ---------------- how to start (PowerShell text, sent as -EncodedCommand) ----------------
    public static string Q(string s)
    {
        return "'" + Regex.Replace(s, "['\u2018\u2019\u201A\u201B]", m => m.Value + m.Value) + "'";
    }

    const int MaxPathText = 5000; // the whole command line may hold 32767 characters and base64 of UTF-16 takes 2.7 per character

    // add the folders that this session's PATH does not have yet (at the end, so nothing changes its meaning)
    public static string PathPrefix(List<string> dirs, string testPath = null)
    {
        if (testPath != null)
            return "$env:Path=" + Q(testPath) + "; ";
        var use = new List<string>();
        int n = 0;
        foreach (var d in dirs)
        {
            if (d.IndexOf(';') >= 0 || n + d.Length + 1 > MaxPathText)
                continue;
            use.Add(d);
            n += d.Length + 1;
        }
        if (use.Count == 0)
            return "";
        return "&{$p=$env:Path.Split(';')|ForEach-Object{$_.Trim('\"').TrimEnd('\\')};foreach($d in "
            + Q(string.Join(";", use))
            + ".Split(';')){if($p -notcontains $d.TrimEnd('\\')){$env:Path=$env:Path.TrimEnd(';')+';'+$d}}}; ";
    }

    // the words after the program name that cmd.exe would read as commands when they reach a .cmd file without quotes
    // (PowerShell only quotes an argument that has a space). Then the .ps1 is left to run.
    static bool CmdSafe(string rest)
    {
        return (rest ?? "").IndexOfAny(new[] { '&', '|', '<', '>', '^', '%' }) < 0;
    }

    // "claude" means this program file in this session, unless the user's PowerShell profile already gives the name a meaning
    public static string AliasPrefix(string name, string file, string rest)
    {
        if (!IsBareName(name) || file == null || Regex.IsMatch(file, @"\.(cmd|bat)$", RegexOptions.IgnoreCase) && !CmdSafe(rest))
            return "";
        return "if(!(Test-Path Function:"
            + name
            + ") -and !(Test-Path Alias:"
            + name
            + ")){Set-Alias "
            + name
            + " "
            + Q(file)
            + " -Scope Global}; ";
    }

    // first word of a command text and the rest; null name when it is not a plain program name
    public static string FirstWord(string text, out string rest)
    {
        rest = "";
        var m = Regex.Match(text ?? "", @"^\s*(\S+)(.*)$", RegexOptions.Singleline);
        if (!m.Success || !IsBareName(m.Groups[1].Value))
            return null;
        rest = m.Groups[2].Value;
        return m.Groups[1].Value;
    }

    // While an agent runs, Windows must not look for programs in the project folder first: npm's claude.cmd starts "node" by
    // name through cmd.exe, and a node.exe in the project would run instead. Claude Code sets the same for its own shells.
    // Taken back afterwards, so your own typing in this shell is not changed.
    const string NoCwd = "NoDefaultCurrentDirectoryInExePath";

    public static string GuardPs(string run)
    {
        return "$env:" + NoCwd + "='1'; try{\n" + run + "\n}finally{Remove-Item Env:" + NoCwd + " -ErrorAction SilentlyContinue}";
    }

    public static string GuardCmd(string run)
    {
        return "set \"" + NoCwd + "=1\"&& " + run + "& set \"" + NoCwd + "=\"";
    }

    // cmd.exe as the shell: the folders of the program (and of node, for npm installs) are added in front of "claude"
    public static string CmdPathPrefix(IEnumerable<string> dirs)
    {
        var ok = dirs.Where(d => d != null && d.IndexOfAny(new[] { '"', '%', '&', '^', '<', '>', '|', '!', ';' }) < 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return ok.Count == 0 ? "" : "set \"PATH=%PATH%;" + string.Join(";", ok) + "\"&& ";
    }

    // a command the user typed on the start page: a plain sentence instead of red text when the program does not exist
    public static string TypedCommand(string text)
    {
        text = (text ?? "").Trim();
        string name = FirstWord(text, out _);
        if (name == null)
            return text;
        return "if(Get-Command "
            + Q(name)
            + " -ErrorAction SilentlyContinue){\n"
            + text
            + "\n}else{Write-Host "
            + Q("Chilli could not find \"" + name + "\" on this PC. Install it, or check the spelling, then type it here again.")
            + " -ForegroundColor Yellow}";
    }
}
