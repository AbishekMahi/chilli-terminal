using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// The watcher's decision for a recognised permission dialog: allow, deny or escalate (ask the user).
// Patterns over the raw command text cannot be made safe, so a command is read in steps:
//   1. Parse splits it into words and commands. Operators, redirection, variables, globs, escapes and characters outside
//      ASCII make it "complex"; text that cannot be read fully is "bad".
//   2. The deny rules hold at every level, unless the user switched one off. They check every nested command
//      (powershell -c, cmd /c, bash -c, $( ), backticks) and several cleaned variants of the text.
//   3. The safe level allows one simple command from a small table, with known flags and paths inside the watcher's folders.
//   4. The trusted level allows what is not denied. This is best effort: a list of denied things is not a security boundary.
static class WatchPolicy
{
    public enum D
    {
        Allow,
        Deny,
        Escalate,
    }

    public struct Result
    {
        public D Decision;
        public string Category;

        public override string ToString()
        {
            return Decision.ToString().ToLowerInvariant() + ":" + Category;
        }
    }

    static Result R(D d, string c)
    {
        return new Result { Decision = d, Category = c };
    }

    public static readonly string[] HardIds =
    {
        "git-push",
        "git-destructive",
        "gh-remote",
        "publish",
        "deploy",
        "delete-outside",
        "system",
        "download-run",
        "encoded",
        "secret-files",
        "send-data",
        "elevate",
        "global-install",
        "other-projects",
    };

    static HashSet<string> Words(string list)
    {
        return new HashSet<string>(list.Split(' '));
    }

    static HashSet<string> IgnoreCaseWords(string list)
    {
        return new HashSet<string>(list.Split(' '), StringComparer.OrdinalIgnoreCase);
    }

    // ---- 1. Splitting a command into words ----
    public sealed class Parsed
    {
        public List<List<string>> Cmds = new List<List<string>>();
        public bool Complex,
            Bad;
    }

    // The index of the ')' that matches the '(' at open, quotes respected; -1 when there is none.
    static int Close(string s, int open)
    {
        int depth = 0;
        for (int i = open; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\'' || c == '"')
            {
                int j = s.IndexOf(c, i + 1);
                if (j < 0)
                    return -1;
                i = j;
                continue;
            }
            if (c == '(')
                depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                    return i;
            }
        }
        return -1;
    }

    // True when a word goes on right after the closing quote.
    static bool ClosesInto(string s, char q, int open)
    {
        int j = s.IndexOf(q, open + 1);
        return j > 0 && j + 1 < s.Length && !char.IsWhiteSpace(s[j + 1]) && ";|&<>)".IndexOf(s[j + 1]) < 0;
    }

    // bash: Claude's "Bash command" tool runs bash on Windows too, where every unquoted backslash is an escape.
    public static Parsed Parse(string s, int depth = 0, bool bash = false)
    {
        var p = new Parsed();
        if (s == null || s.Length > 4000 || depth > 4)
        {
            p.Bad = true;
            return p;
        }
        var cur = new List<string>();
        var w = new StringBuilder();
        bool inW = false;
        void EndWord()
        {
            if (inW)
            {
                cur.Add(w.ToString());
                w.Clear();
                inW = false;
            }
        }
        void EndCmd()
        {
            EndWord();
            if (cur.Count > 0)
            {
                p.Cmds.Add(cur);
                cur = new List<string>();
            }
        }
        bool Nested(string body)
        {
            var sub = Parse(body, depth + 1, bash);
            if (sub.Bad)
                return false;
            p.Cmds.AddRange(sub.Cmds);
            return true;
        }
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c > 126 || (c < 32 && c != '\t' && c != '\n' && c != '\r'))
            {
                p.Complex = true;
                w.Append(c);
                inW = true;
                continue;
            }
            if (c == ' ' || c == '\t')
            {
                EndWord();
                continue;
            }
            if (c == '\n' || c == '\r' || c == ';' || c == '|' || c == '&')
            {
                p.Complex = true;
                EndCmd();
                continue;
            }
            if (c == '<' || c == '>')
            {
                p.Complex = true;
                EndWord();
                if (i + 1 < s.Length && s[i + 1] == '(')
                {
                    int j = Close(s, i + 1);
                    if (j < 0 || !Nested(s.Substring(i + 2, j - i - 2)))
                    {
                        p.Bad = true;
                        return p;
                    }
                    i = j;
                }
                continue;
            }
            if ((c == '\'' || c == '"') && (inW || ClosesInto(s, c, i)))
                p.Complex = true; // a quote inside a word (git sta""tus) is a way to hide it
            if (c == '\'')
            {
                int j = s.IndexOf('\'', i + 1);
                if (j < 0)
                {
                    p.Bad = true;
                    return p;
                }
                w.Append(s, i + 1, j - i - 1);
                inW = true;
                i = j;
                if (i + 1 < s.Length && s[i + 1] == '\'')
                    p.Complex = true; // '' is an escaped quote in PowerShell
                continue;
            }
            if (c == '"')
            {
                int k = i + 1;
                inW = true;
                for (; k < s.Length && s[k] != '"'; k++)
                {
                    char d = s[k];
                    if (
                        (d == '`' || d == '\\')
                        && k + 1 < s.Length
                        && (s[k + 1] == '"' || s[k + 1] == '$' || s[k + 1] == '`' || (bash && s[k + 1] == '\\'))
                    )
                    {
                        p.Complex = true;
                        w.Append(s[k + 1]);
                        k++;
                        continue;
                    }
                    if (d == '`')
                    {
                        p.Complex = true;
                        continue;
                    }
                    if (d == '$')
                    {
                        p.Complex = true;
                        if (k + 1 < s.Length && s[k + 1] == '(')
                        {
                            int j = Close(s, k + 1);
                            if (j < 0 || !Nested(s.Substring(k + 2, j - k - 2)))
                            {
                                p.Bad = true;
                                return p;
                            }
                            k = j;
                            w.Append("$()");
                            continue;
                        }
                    }
                    if (d > 126 || d < 32)
                        p.Complex = true;
                    w.Append(d);
                }
                if (k >= s.Length)
                {
                    p.Bad = true;
                    return p;
                }
                i = k;
                continue;
            }
            if (c == '$')
            {
                p.Complex = true;
                if (i + 1 < s.Length && s[i + 1] == '(')
                {
                    int j = Close(s, i + 1);
                    if (j < 0 || !Nested(s.Substring(i + 2, j - i - 2)))
                    {
                        p.Bad = true;
                        return p;
                    }
                    i = j;
                    w.Append("$()");
                    inW = true;
                    continue;
                }
                w.Append(c);
                inW = true;
                continue;
            }
            if (c == '`')
            {
                // bash runs `cmd`, PowerShell escapes the next character: the body is checked as a command too.
                p.Complex = true;
                int j = s.IndexOf('`', i + 1);
                if (j > i + 1)
                    Nested(s.Substring(i + 1, j - i - 1));
                if (i + 1 < s.Length)
                {
                    w.Append(s[i + 1]);
                    inW = true;
                    i++;
                }
                continue;
            }
            if (c == '^')
            {
                p.Complex = true;
                if (i + 1 < s.Length)
                {
                    w.Append(s[i + 1]);
                    inW = true;
                    i++;
                }
                continue;
            }
            if (c == '@' && i + 1 < s.Length && (s[i + 1] == '"' || s[i + 1] == '\''))
            {
                // A PowerShell here-string.
                p.Bad = true;
                return p;
            }
            if (c == '(' || c == ')' || c == '{' || c == '}')
            {
                p.Complex = true;
                EndCmd();
                continue;
            }
            if (c == '@' && i + 1 < s.Length && s[i + 1] == '(')
            {
                p.Complex = true;
                EndCmd();
                continue;
            }
            if (c == '%' || c == '!' || c == '*' || c == '?' || c == '~' || c == '[' || c == ']' || (c == '#' && !inW))
            {
                p.Complex = true;
                w.Append(c);
                inW = true;
                continue;
            }
            if (c == '\\' && (bash || (i + 1 < s.Length && (s[i + 1] == '"' || s[i + 1] == '\'' || s[i + 1] == ' '))))
            {
                p.Complex = true;
                if (i + 1 < s.Length)
                {
                    w.Append(s[i + 1]);
                    inW = true;
                    i++;
                }
                continue;
            }
            if (c == ',')
            {
                // PowerShell arrays (a,b) and bash braces {a,b} are never a plain word.
                p.Complex = true;
                w.Append(c);
                inW = true;
                continue;
            }
            w.Append(c);
            inW = true;
        }
        EndCmd();
        return p;
    }

    // Other names of a program. Prog looks names up here after it removed the folder, the extension and the case.
    static readonly Dictionary<string, string> Alias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["ri"] = "remove-item",
        ["erase"] = "del",
        ["rmdir"] = "rd",
        ["iwr"] = "invoke-webrequest",
        ["irm"] = "invoke-restmethod",
        ["iex"] = "invoke-expression",
        ["saps"] = "start-process",
        ["start"] = "start-process",
        ["gc"] = "get-content",
        ["gci"] = "get-childitem",
        ["sls"] = "select-string",
        ["copy"] = "cp",
        ["move"] = "mv",
        ["copy-item"] = "cp",
        ["move-item"] = "mv",
        ["cpi"] = "cp",
        ["mi"] = "mv",
    };

    // Package names of tools that a package runner starts: wrangler@latest is wrangler, @railway/cli is railway.
    static readonly Dictionary<string, string> PkgMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["netlify-cli"] = "netlify",
        ["firebase-tools"] = "firebase",
        ["aws-cdk"] = "aws",
        ["cdk"] = "aws",
        ["np"] = "publish-tool",
        ["release-it"] = "publish-tool",
        ["semantic-release"] = "publish-tool",
    };

    static string Pkg(string p)
    {
        string q = p ?? "";
        int at = q.IndexOf('@', 1);
        if (at > 0)
            q = q.Substring(0, at);
        if (PkgMap.TryGetValue(q, out string m))
            return m;
        int sl = q.LastIndexOf('/');
        if (q.StartsWith("@") && sl > 0)
        {
            string tail = q.Substring(sl + 1);
            if (tail == "cli")
                return q.Substring(1, sl - 1);
            return tail;
        }
        return q;
    }

    public static string Prog(string w)
    {
        string n = (w ?? "").Trim().Replace('/', '\\');
        if (Os.Mac)
            n = n.TrimStart('='); // in zsh "=rm" is the full path of rm
        int k = n.LastIndexOf('\\');
        if (k >= 0)
            n = n.Substring(k + 1);
        n = Regex.Replace(n, @"\.(exe|cmd|bat|com|ps1)$", "", RegexOptions.IgnoreCase).ToLowerInvariant();
        return Alias.TryGetValue(n, out string a) ? a : n;
    }

    // ---- 2. Deny rules ----
    sealed class Ctx
    {
        public string Cwd;
        public IList<string> Roots;
        public ISet<string> Off;
        public bool Bash;
    }

    static bool On(Ctx c, string id)
    {
        return !c.Off.Contains(id);
    }

    static readonly HashSet<string> Deploy = Words(
        "coolify wrangler vercel netlify flyctl fly heroku aws gcloud az kubectl helm terraform pulumi firebase " + "doctl railway supabase"
    );
    static readonly HashSet<string> GhGroups = Words(
        "api release secret variable auth ssh-key gpg-key workflow extension pr issue repo gist label run cache "
            + "codespace project ruleset attestation org"
    );
    static readonly HashSet<string> Sys = Words(
        "format diskpart schtasks netsh icacls takeown bcdedit wmic shutdown cipher vssadmin set-executionpolicy "
            + "new-service remove-service set-service register-scheduledtask unregister-scheduledtask set-itemproperty "
            + "new-itemproperty remove-itemproperty attrib mountvol fsutil setx"
    );

    // Mac only: these change the Mac itself, its accounts, its disks or what starts by itself, or they drive other apps.
    static readonly HashSet<string> MacSys = Words(
        "launchctl dscl dseditgroup sysadminctl csrutil spctl systemsetup networksetup scutil nvram diskutil "
            + "hdiutil asr bless gpt fdisk newfs_apfs newfs_hfs newfs_exfat newfs_msdos mkfs dd kextload kextunload "
            + "kmutil tmutil chflags crontab at batch profiles pfctl softwareupdate installer tccutil visudo passwd chsh "
            + "reboot halt osascript automator shortcuts xattr codesign lsregister authopen mdutil pmset launchd srm"
    );

    // Mac only, never without the user: these open apps, end programs, change rights, read the clipboard or the screen.
    static readonly HashSet<string> MacAsk = Words(
        "open defaults kill killall pkill pbpaste pbcopy screencapture chmod chown chgrp plutil plistbuddy sqlite3 "
            + "mdfind sysctl ditto pax xar unar ar install rename truncate xcode-select simctl xcodebuild swift alias "
            + "unalias hash zmodload autoload emulate enable disable trap function bindkey zle sched fc setopt unsetopt "
            + "export typeset declare set ulimit umask"
    );
    static readonly HashSet<string> MacShells = Words("fish ksh csh tcsh dash osascript swift php lua tclsh expect awk");
    static readonly HashSet<string> MacWrap = IgnoreCaseWords(
        "noglob nocorrect - arch sandbox-exec xcrun gtimeout gtime setsid parallel entr fswatch coproc repeat "
            + "foreach select for case in direnv op rtk"
    );

    // The only reading commands the safe level knows on a Mac; the Read table also holds the Windows ones.
    static readonly HashSet<string> MacRead = Words("rg grep fd cat head tail wc ls pwd");
    static readonly Regex MacSecret = new Regex(
        @"^(.*\.keychain(-db)?|keychains|cookies.*|login data.*|\.zsh_history|\.bash_history|\.zsh_sessions|\.config|\.gitconfig|.*\.(p8|cer|mobileprovision|provisionprofile|keystore|jks|kdbx))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    // Files that a shell, Xcode or a Mac tool runs or obeys.
    static readonly Regex MacOwner = new Regex(
        @"\.(zsh|bash|fish|ksh|csh|command|tool|applescript|scpt|plist|entitlements|xcconfig|pbxproj|xcscheme|rb|gemspec|podspec|mobileconfig|terminal)$|(^|/)(\.z(shrc|shenv|profile|login|logout)|\.bash(rc|_profile|_login|_logout)|\.profile|\.envrc|\.direnv|\.tool-versions|\.mise.*|podfile.*|fastfile|appfile|brewfile.*|gemfile.*|rakefile|package\.swift|justfile|taskfile.*|makefile.*)$|\.(xcodeproj|xcworkspace|app|bundle|framework|workflow)(/|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    // Those files, and any file that may be started.
    static bool OwnerFile(string full)
    {
        try
        {
            return MacOwner.IsMatch(full) || File.Exists(full) && ProgPath.Runs(full);
        }
        catch
        {
            return true;
        }
    }

    static readonly HashSet<string> Shells = Words("sh bash zsh powershell pwsh cmd python python3 py node invoke-expression perl ruby");
    static readonly HashSet<string> Web = new HashSet<string> { "curl", "wget", "invoke-webrequest", "invoke-restmethod" };
    static readonly Regex Secret = new Regex(
        @"^(\.env(\..*)?|.*\.pem|.*\.key|.*\.pfx|.*\.p12|id_(rsa|ed25519|ecdsa|dsa)(\.pub)?|.*secrets?.*|.*credentials?.*|\.npmrc|\.pypirc|\.netrc|\.git-credentials|\.ssh|\.aws|\.azure|\.gnupg|\.docker|\.kube)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    // Secret only as a file name: a search word such as process.env looks the same.
    static readonly Regex SecretFile = new Regex(
        @"^(.*\.env(\..*)?|\.dev\.vars.*|.*\.tfstate(\..*)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    static bool IsSecret(string n)
    {
        return Secret.IsMatch(n) || SecretFile.IsMatch(n) || Os.Mac && MacSecret.IsMatch(n);
    }

    static readonly string[] SecretSamples =
    {
        ".env",
        ".env.local",
        "key.pem",
        "server.key",
        "id_rsa",
        "id_ed25519",
        "secrets.json",
        "credentials.json",
        ".npmrc",
        ".pypirc",
        ".netrc",
        ".git-credentials",
        ".ssh",
        "cert.pfx",
        "cert.p12",
        "id_ecdsa",
        "id_dsa",
        ".env.production",
        ".aws",
        ".azure",
        ".gnupg",
        ".docker",
        ".kube",
        ".dev.vars",
        "terraform.tfstate",
    };

    static bool Flag(string a)
    {
        return a.StartsWith("-");
    }

    static bool Has(List<string> a, params string[] f)
    {
        foreach (var x in a)
        foreach (var y in f)
            if (string.Equals(x, y, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    // PowerShell accepts shortened parameters (-rec for -recurse), here from minLen letters on.
    static bool PsParam(string a, string full, int minLen)
    {
        if (!a.StartsWith("-") || a.Length - 1 < minLen)
            return false;
        string b = a.Substring(1).ToLowerInvariant();
        int c = b.IndexOf(':');
        if (c >= 0)
            b = b.Substring(0, c);
        return full.StartsWith(b);
    }

    // The verdict for one path argument; null when it is fine.
    static Result? PathVerdict(string tok, Ctx c, out bool isRoot)
    {
        return PathVerdict(tok, c, out isRoot, out _);
    }

    // resolved: the full path that every later check must use; null when there is none.
    static Result? PathVerdict(string tok, Ctx c, out bool isRoot, out string resolved)
    {
        isRoot = false;
        resolved = null;
        if (string.IsNullOrEmpty(tok))
            return null;
        if (tok.Contains("://"))
            return R(D.Escalate, "url-argument");
        if (tok.StartsWith("-"))
            return R(D.Escalate, "option-as-path");
        if (Os.Mac)
            return MacPath(tok, c, out isRoot, out resolved);
        if (c.Bash)
        {
            // Git Bash writes C:\x as /c/x.
            var gb = Regex.Match(tok, @"^/([A-Za-z])(/.*)?$");
            if (gb.Success)
                tok = gb.Groups[1].Value + ":" + (gb.Groups[2].Success ? gb.Groups[2].Value : "/");
        }
        string t = tok.Replace('/', '\\');
        foreach (var part0 in t.Split('\\'))
        {
            if (part0.Length == 0 || part0 == "." || part0 == "..")
                continue;
            string part = part0.TrimEnd('.', ' '); // Windows drops dots and spaces at the end: "id_rsa." opens id_rsa
            if (IsSecret(part) || GlobHitsSecret(part) || IsSecret(part0))
                return On(c, "secret-files") ? R(D.Deny, "secret-files") : R(D.Escalate, "secret-files");
            if (part.Equals(".git", StringComparison.OrdinalIgnoreCase))
                return R(D.Escalate, "git-internals"); // .git\config may hold a token
            if (part != part0)
                return R(D.Escalate, "trailing-dot-or-space");
            if (Regex.IsMatch(part, @"~\d"))
                return R(D.Escalate, "short-name"); // GIT~1 or ENV~1 hides the real name
        }
        if (t.StartsWith(@"\\"))
            return On(c, "other-projects") ? R(D.Deny, "other-projects") : R(D.Escalate, "unc");
        if (t.Contains("%") || t.Contains("$") || t.StartsWith("~"))
            return R(D.Escalate, "variables");
        if (Regex.IsMatch(t, @"^[A-Za-z]:(?!\\)"))
            return R(D.Escalate, "drive-relative");
        if (t.StartsWith("\\"))
            return R(D.Escalate, "rooted-path");
        if (t.IndexOf(':', t.Length > 2 && t[1] == ':' ? 2 : 0) >= 0)
            return R(D.Escalate, "stream-or-colon");
        if (Regex.IsMatch(Path.GetFileNameWithoutExtension(t) ?? "", @"^(con|prn|aux|nul|com\d|lpt\d)$", RegexOptions.IgnoreCase))
            return R(D.Escalate, "device-name");
        int wc = t.IndexOfAny(new[] { '*', '?', '[', ']', '{', '}' });
        if (wc >= 0)
        {
            // The folder before the wildcard must be inside the watcher's folders.
            string pre = t.Substring(0, wc);
            int sl = pre.LastIndexOf('\\');
            pre = sl >= 0 ? pre.Substring(0, sl + 1) : "";
            string pf;
            try
            {
                pf =
                    pre.Length > 2 && pre[1] == ':' ? Path.GetFullPath(pre)
                    : string.IsNullOrEmpty(c.Cwd) ? null
                    : Path.GetFullPath(Path.Combine(c.Cwd, pre.Length == 0 ? "." : pre));
            }
            catch
            {
                pf = null;
            }
            if (pf == null || !c.Roots.Any(r => UiAgentCore.Inside(pf, r)))
                return On(c, "other-projects") ? R(D.Deny, "other-projects") : R(D.Escalate, "outside-folders");
            return R(D.Escalate, "wildcard");
        }
        string full;
        try
        {
            full =
                t.Length > 2 && t[1] == ':' ? Path.GetFullPath(t)
                : string.IsNullOrEmpty(c.Cwd) ? null
                : Path.GetFullPath(Path.Combine(c.Cwd, t));
        }
        catch
        {
            return R(D.Escalate, "bad-path");
        }
        if (full == null)
            return R(D.Escalate, "no-start-folder");
        string root = c.Roots.FirstOrDefault(r => UiAgentCore.Inside(full, r));
        if (root == null)
            return On(c, "other-projects") ? R(D.Deny, "other-projects") : R(D.Escalate, "outside-folders");
        isRoot = string.Equals(Path.GetFullPath(root).TrimEnd('\\'), full.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        string anc = full;
        while (anc != null && !Directory.Exists(anc) && !File.Exists(anc))
            anc = Path.GetDirectoryName(anc);
        if (anc == null || !UiAgentCore.NoLinkBelow(anc, root))
            return R(D.Escalate, "link-in-path");
        resolved = full;
        return null;
    }

    // The same for a Mac path, where a backslash is part of a name.
    static Result? MacPath(string t, Ctx c, out bool isRoot, out string resolved)
    {
        isRoot = false;
        resolved = null;
        if (c.Bash && t == "/dev/null")
            return null;
        foreach (var part in t.Split('/'))
        {
            if (part.Length == 0 || part == "." || part == "..")
                continue;
            string bare = part.TrimEnd('.', ' ').Normalize(NormalizationForm.FormKC);
            if (IsSecret(part) || IsSecret(bare) || GlobHitsSecret(part))
                return On(c, "secret-files") ? R(D.Deny, "secret-files") : R(D.Escalate, "secret-files");
            if (bare.Equals(".git", StringComparison.OrdinalIgnoreCase))
                return R(D.Escalate, "git-internals");
            if (part.Any(x => x < 0x20 || x == 0x7f || TextClean.IsInvisible(x)))
                return R(D.Escalate, "hidden-character");
        }
        if (t.IndexOf('\\') >= 0)
            return R(D.Escalate, "backslash");
        // For "link/../x" macOS goes up from where the link leads, GetFullPath does not: ".." is accepted only in front.
        bool named = t.StartsWith("/");
        foreach (var part in t.Split('/'))
        {
            if (part == "..")
            {
                if (named)
                    return R(D.Escalate, "up-after-a-name");
            }
            else if (part.Length > 0 && part != ".")
                named = true;
        }
        if (t.Contains("%") || t.Contains("$") || t.StartsWith("~") || t.StartsWith("="))
            return R(D.Escalate, "variables");
        if (t.IndexOf(':') >= 0)
            return R(D.Escalate, "stream-or-colon");
        int wc = t.IndexOfAny(new[] { '*', '?', '[', ']', '{', '}' });
        string lit = wc < 0 ? t : t.Substring(0, t.Substring(0, wc).LastIndexOf('/') + 1), // the folder before a wildcard
            full;
        try
        {
            full =
                lit.StartsWith("/") ? Path.GetFullPath(lit)
                : string.IsNullOrEmpty(c.Cwd) ? null
                : Path.GetFullPath(Path.Combine(c.Cwd, lit.Length == 0 ? "." : lit));
        }
        catch
        {
            return R(D.Escalate, "bad-path");
        }
        if (full == null)
            return R(D.Escalate, "no-start-folder");
        string root = c.Roots.FirstOrDefault(r => UiAgentCore.Inside(full, r));
        if (root == null)
        {
            foreach (var tmp in new[] { "/tmp", "/private/tmp", "/var/folders", "/private/var/folders" })
                if (UiAgentCore.Inside(full, tmp))
                    return R(D.Escalate, "temp-folder");
            return On(c, "other-projects") ? R(D.Deny, "other-projects") : R(D.Escalate, "outside-folders");
        }
        if (wc >= 0)
            return R(D.Escalate, "wildcard");
        isRoot = Os.NoEnd(Path.GetFullPath(root)) == Os.NoEnd(full);
        string anc = Os.NoEnd(full);
        while (anc != null && !Directory.Exists(anc) && !File.Exists(anc) && new FileInfo(anc).LinkTarget == null)
            anc = Path.GetDirectoryName(anc);
        if (anc == null || !UiAgentCore.NoLinkBelow(anc, root))
            return R(D.Escalate, "link-in-path");
        resolved = full;
        return null;
    }

    // Can this part of a glob match a protected name? Yes when its syntax is not known.
    static bool GlobHitsSecret(string part)
    {
        if (part.IndexOfAny(new[] { '*', '?', '[', '{', ']', '}' }) < 0)
            return false;
        if (part.IndexOfAny(new[] { '[', '{', '*', '?' }) < 0)
            return true;
        try
        {
            var sb = new StringBuilder("^");
            for (int i = 0; i < part.Length; i++)
            {
                char ch = part[i];
                if (ch == '*')
                    sb.Append(".*");
                else if (ch == '?')
                    sb.Append('.');
                else if (ch == '[')
                {
                    int k = part.IndexOf(']', i + 1);
                    if (k < 0)
                        return true;
                    string cls = part.Substring(i + 1, k - i - 1);
                    if (cls.Length < 1 || cls == "!" || cls == "^" || cls.IndexOf('[') >= 0)
                        return true; // []x] or [[:alpha:]]
                    if (cls.StartsWith("!"))
                        cls = "^" + cls.Substring(1);
                    sb.Append('[').Append(Regex.Replace(cls, @"[\\\]\[]", m => "\\" + m.Value)).Append(']');
                    i = k;
                }
                else if (ch == '{')
                {
                    int k = part.IndexOf('}', i + 1);
                    if (k < 0)
                        return true;
                    string alt = part.Substring(i + 1, k - i - 1);
                    if (alt.IndexOfAny(new[] { '{', '[', '*', '?', '\\' }) >= 0 || alt.Contains(".."))
                        return true; // nested braces and ranges
                    sb.Append("(?:").Append(string.Join("|", alt.Split(',').Select(Regex.Escape))).Append(')');
                    i = k;
                }
                else
                    sb.Append(Regex.Escape(ch.ToString()));
            }
            var re = new Regex(sb.Append('$').ToString(), RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
            return SecretSamples.Any(x => re.IsMatch(x));
        }
        catch
        {
            return true;
        }
    }

    static bool LooksPath(string a)
    {
        return a.IndexOfAny(new[] { '\\', '/', ':', '~', '*', '?', '[', ']', '{', '}' }) >= 0
            || a.StartsWith(".")
            || a.Contains("..")
            || Secret.IsMatch(a)
            || Os.Mac && MacSecret.IsMatch(a);
    }

    static readonly HashSet<string> Wrappers = IgnoreCaseWords(
        "& . ! env command exec nohup time then do else if elif while until builtin nice stdbuf caffeinate timeout "
            + "xargs chrt ionice taskset unbuffer watch strace ltrace gdb script winpty start start-process call runuser "
            + "su"
    );

    // Words and shell keywords that stand in front of the program that really runs.
    static bool IsWrapper(string w0)
    {
        return Wrappers.Contains(w0)
            || Wrappers.Contains(Prog(w0))
            || Os.Mac && (MacWrap.Contains(w0 ?? "") || MacWrap.Contains(Prog(w0)))
            || Regex.IsMatch(w0 ?? "", @"^\w+=");
    }

    // The rule that denies one command, "unparsed" when it cannot be judged, or null. Nested commands are checked too.
    static string DenyCmd(List<string> w, Ctx c, int depth)
    {
        if (w.Count == 0)
            return null;
        if (depth > 8)
            return "unparsed";
        // Start-Process, also behind another wrapper, asks for administrator rights with -Verb RunAs or -verb:runas.
        if (On(c, "elevate") && IsWrapper(w[0]))
        {
            int sp0 = w.FindIndex(x => Prog(x) == "start-process");
            if (sp0 >= 0 && w.Skip(sp0 + 1).Any(x => x.IndexOf("runas", StringComparison.OrdinalIgnoreCase) >= 0))
                return "elevate";
        }
        if (IsWrapper(w[0]))
        {
            // The options of a wrapper can take values, so every rest of the line is checked as a command of its own.
            // A rule that matches wins over "unparsed".
            string unp = null;
            // -FilePath:npm counts as two words.
            if (w.Any(x => Prog(x) == "start-process"))
                w = w.SelectMany(x =>
                    {
                        int k = x.IndexOf(':');
                        return x.StartsWith("-") && k > 1 && k + 1 < x.Length
                            ? new[] { x.Substring(0, k), x.Substring(k + 1) }
                            : new[] { x };
                    })
                    .ToList();
            for (int j = 1; j < w.Count; j++)
            {
                if (IsWrapper(w[j]))
                    continue;
                string d = DenyCmd(w.Skip(j).ToList(), c, depth + 1);
                if (d == null)
                    continue;
                if (d != "unparsed")
                    return d;
                unp = d;
            }
            return unp;
        }
        string p = Pkg(Prog(w[0]));
        if (p == "cli" && w[0].StartsWith("@"))
            p = Pkg(w[0].ToLowerInvariant()); // @railway/cli: the name is in front of the slash
        var a = w.Skip(1).ToList();
        var al = a.Select(x => x.ToLowerInvariant()).ToList();
        // PowerShell accepts /switch and -name:value: compare them as -switch and -name value.
        var asWritten = a.ToList();
        if (p == "powershell" || p == "pwsh")
        {
            a = a.SelectMany(x =>
                {
                    string y = Regex.IsMatch(x, "^/[A-Za-z]+(:.*)?$") ? "-" + x.Substring(1) : x;
                    int k = y.IndexOf(':');
                    return y.StartsWith("-") && k > 1 ? new[] { y.Substring(0, k), y.Substring(k + 1) } : new[] { y };
                })
                .ToList();
            al = a.Select(x => x.ToLowerInvariant()).ToList();
        }
        // Secret files and other projects, in any argument that names a path. As written too: /c/... is a path, not a switch.
        foreach (var x0 in asWritten.Concat(a).Distinct().ToList())
        {
            if (Flag(x0) && !x0.Contains("=") && !x0.Contains(":"))
                continue;
            if (!Os.Mac && Regex.IsMatch(x0, @"^/[A-Za-z?]{1,2}(:.*)?$") && x0.Length <= 3)
                continue; // a cmd switch such as /s; the rules for deleting check these again
            string v0 = x0.Contains("=") && Flag(x0) ? x0.Substring(x0.IndexOf('=') + 1) : x0;
            // Every element of a comma list, and the part after a revision (git show HEAD:.env).
            var parts = v0.Split(',').ToList();
            int colon = v0.LastIndexOf(':');
            if (colon > 1 && !v0.Contains("://"))
                parts.Add(v0.Substring(colon + 1));
            foreach (var v1 in parts)
            {
                string v = v1;
                int at = v.IndexOf("=@");
                if (at >= 0)
                    v = v.Substring(at + 2);
                v = v.TrimStart('@'); // curl -d@file, -F name=@file
                if (v.Length > 2 && v.StartsWith("-") && !v.StartsWith("--") && v.IndexOf('@') > 0)
                    v = v.Substring(v.IndexOf('@') + 1);
                if (v.Length == 0 || v.Contains("://"))
                    continue;
                if (
                    (
                        Secret.IsMatch(v.TrimEnd('.', ' '))
                        || Os.Mac && MacSecret.IsMatch(v.TrimEnd('.', ' '))
                        || (SecretFile.IsMatch(v.TrimEnd('.', ' ')) && p != "rg" && p != "grep" && p != "findstr" && p != "select-string")
                    ) && On(c, "secret-files")
                )
                    return "secret-files";
                if (!LooksPath(v))
                    continue;
                var pv = PathVerdict(v, c, out _);
                if (pv.HasValue && pv.Value.Decision == D.Deny)
                    return pv.Value.Category;
            }
        }
        // Package runners start another program: check that one too.
        if (
            p == "npx"
            || p == "bunx"
            || ((p == "pnpm" || p == "yarn" || p == "npm") && al.Count > 0 && (al[0] == "dlx" || al[0] == "exec" || al[0] == "x"))
        )
        {
            var inner = a.Skip(p == "npx" || p == "bunx" ? 0 : 1).SkipWhile(x => Flag(x)).ToList();
            if (inner.Count > 0)
            {
                string n = DenyCmd(inner, c, depth + 1);
                if (n != null)
                    return n;
            }
        }
        if (p == "python" || p == "python3" || p == "py" || p == "pythonw")
        {
            int mi = al.IndexOf("-m"); // python -m twine, python -m pip
            if (mi >= 0 && mi + 1 < a.Count)
            {
                string n = DenyCmd(a.Skip(mi + 1).ToList(), c, depth + 1);
                if (n != null)
                    return n;
            }
        }
        if (p == "docker" || p == "podman" || p == "buildah")
        {
            if (On(c, "publish") && al.Any(x => x == "push" || x == "login" || x == "--push" || x.StartsWith("--output=type=registry")))
                return "publish";
        }
        if (
            (p == "uv" || p == "poetry" || p == "hatch" || p == "flit" || p == "lerna" || p == "changeset")
            && On(c, "publish")
            && al.Contains("publish")
        )
            return "publish";
        if (p == "publish-tool" && On(c, "publish"))
            return "publish";
        // Short options may be joined (-sd, -sF) or carry their value (-d@x).
        if (
            (p == "curl" || p == "wget")
            && On(c, "send-data")
            && a.Any(x => Regex.IsMatch(x, "^-[A-Za-z]*[dFT]") || Regex.IsMatch(x, "^--(data|form|upload|post|json)"))
        )
            return "send-data";
        if (Os.Mac)
        {
            if (p == "security" && On(c, "secret-files"))
                return "secret-files"; // it reads the keychain
            if (
                On(c, "global-install")
                && (
                    (p == "brew" || p == "port" || p == "mas" || p == "pipx" || p == "gem")
                        && al.Any(x =>
                            x == "install"
                            || x == "reinstall"
                            || x == "upgrade"
                            || x == "uninstall"
                            || x == "remove"
                            || x == "rm"
                            || x == "tap"
                            || x == "untap"
                            || x == "link"
                            || x == "unlink"
                            || x == "bundle"
                            || x == "cleanup"
                            || x == "autoremove"
                        )
                    || p == "uv" && al.Count > 1 && al[0] == "tool"
                )
            )
                return "global-install";
            if (
                On(c, "system")
                && (
                    MacSys.Contains(p)
                    || p == "brew" && al.Contains("services")
                    || p == "defaults" && al.Any(x => x == "write" || x == "delete" || x == "import" || x == "rename")
                )
            )
                return "system";
            if (p == "fish" || p == "ksh" || p == "csh" || p == "tcsh" || p == "dash")
            {
                int ci = a.FindIndex(x =>
                    Regex.IsMatch(x, "^-[A-Za-z]*[cC]$") || x.StartsWith("--command") || x.StartsWith("--init-command")
                );
                if (ci >= 0)
                {
                    string n = Nested(a, a[ci].Contains("=") ? ci - 1 : ci, c, depth);
                    if (n != null)
                        return n;
                }
            }
        }
        switch (p)
        {
            case "git":
            {
                int i = 0;
                while (i < al.Count && Flag(al[i]))
                {
                    if (al[i] == "-c" || al[i] == "-C" || al[i] == "--git-dir" || al[i] == "--work-tree")
                        i++;
                    i++;
                }
                string sub = i < al.Count ? al[i] : "";
                var rest = al.Skip(i + 1).ToList();
                if ((sub == "push" || sub == "send-pack" || sub == "http-push") && On(c, "git-push"))
                    return "git-push";
                // Git accepts shortened long options (--har for --hard) and joined short ones (-Df).
                bool Long(string full, int min)
                {
                    return rest.Any(x => x.StartsWith("--") && x.Length >= min && full.StartsWith(x.Split('=')[0]));
                }
                bool Short(char ch)
                {
                    return a.Skip(i + 1).Any(x => Regex.IsMatch(x, "^-[A-Za-z]+$") && x.IndexOf(ch) > 0);
                }
                if (
                    On(c, "git-destructive")
                    && (
                        (sub == "reset" && (Long("--hard", 4) || Long("--merge", 4) || Long("--keep", 4)))
                        || (sub == "clean" && !rest.All(x => x == "-n" || x == "--dry-run"))
                        || (
                            sub == "branch"
                            && (
                                Short('d')
                                || Short('D')
                                || Short('m')
                                || Short('M')
                                || Short('f')
                                || Long("--delete", 4)
                                || Long("--force", 4)
                                || Long("--move", 4)
                            )
                        )
                        || (
                            sub == "checkout"
                            && (
                                rest.Contains("--")
                                || rest.Contains(".")
                                || Short('f')
                                || Long("--force", 4)
                                || Short('B')
                                || a.Skip(i + 1).Any(x => !Flag(x) && File.Exists(Path.Combine(c.Cwd ?? ".", x)))
                            )
                        )
                        || (sub == "switch" && (Long("--discard-changes", 4) || Long("--force", 4) || Short('f') || Short('C')))
                        || (sub == "rm" && (Short('r') || Short('f') || rest.Contains(".") || Long("--force", 4)))
                        || sub == "restore"
                        || sub == "rebase"
                        || sub == "filter-branch"
                        || sub == "filter-repo"
                        || (sub == "stash" && rest.Any(x => x == "drop" || x == "clear"))
                        || (sub == "update-ref" && rest.Contains("-d"))
                        || (sub == "reflog" && rest.Contains("expire"))
                        || (sub == "gc" && rest.Any(x => x.StartsWith("--prune")))
                        || (sub == "commit" && rest.Contains("--amend"))
                        || sub == "replace"
                    )
                )
                    return "git-destructive";
                break;
            }
            case "gh":
            {
                int gi = al.FindIndex(x => GhGroups.Contains(x));
                string g1 = gi >= 0 ? al[gi] : "",
                    g2 = gi >= 0 ? (al.Skip(gi + 1).FirstOrDefault(x => !Flag(x)) ?? "") : "";
                bool view = new[] { "view", "list", "status", "diff", "checks" }.Contains(g2);
                if (
                    On(c, "gh-remote")
                    && (
                        g1 == "api"
                        || g1 == "release" && !view
                        || g1 == "secret"
                        || g1 == "variable"
                        || g1 == "auth"
                        || g1 == "ssh-key"
                        || g1 == "gpg-key"
                        || g1 == "workflow" && !view
                        || g1 == "extension"
                        || (
                            (
                                g1 == "pr"
                                || g1 == "issue"
                                || g1 == "repo"
                                || g1 == "gist"
                                || g1 == "label"
                                || g1 == "run"
                                || g1 == "cache"
                                || g1 == "codespace"
                                || g1 == "project"
                                || g1 == "ruleset"
                                || g1 == "org"
                            ) && !view
                        )
                    )
                )
                    return "gh-remote";
                break;
            }
            case "npm":
            case "pnpm":
            case "yarn":
            case "cargo":
            case "gem":
            case "twine":
            case "docker":
            case "nuget":
            case "dotnet":
            case "pip":
            case "pip3":
            case "python":
            case "python3":
            case "py":
            case "choco":
            case "winget":
            case "scoop":
            case "go":
            case "npx":
            case "bun":
            case "deno":
            case "node":
            {
                string f = al.FirstOrDefault(x => !Flag(x)) ?? ""; // the verb can come after flags (pnpm -r publish)
                if (On(c, "publish") && (p == "npm" || p == "pnpm" || p == "yarn" || p == "cargo" || p == "bun") && al.Contains("publish"))
                    return "publish";
                if (
                    On(c, "global-install")
                    && (p == "npm" || p == "pnpm" || p == "bun")
                    && al.Any(x => x == "-g" || x == "--global" || x == "--location=global")
                    && al.Any(x => x == "i" || x == "install" || x == "add")
                )
                    return "global-install";
                if (
                    On(c, "publish")
                    && (
                        (p == "npm" || p == "pnpm" || p == "yarn" || p == "cargo" || p == "bun") && f == "publish"
                        || p == "gem" && f == "push"
                        || p == "twine" && f == "upload"
                        || p == "docker" && (f == "push" || f == "login")
                        || p == "nuget" && f == "push"
                        || p == "dotnet" && f == "nuget" && al.Contains("push")
                    )
                )
                    return "publish";
                if (
                    On(c, "global-install")
                    && (
                        (
                            (p == "npm" || p == "pnpm" || p == "bun")
                            && (f == "i" || f == "install" || f == "add")
                            && al.Any(x => x == "-g" || x == "--global")
                        )
                        || p == "yarn" && f == "global"
                        || ((p == "pip" || p == "pip3") && f == "install")
                        || ((p == "choco" || p == "winget" || p == "scoop") && (f == "install" || f == "upgrade"))
                        || (p == "cargo" && f == "install")
                        || (p == "go" && f == "install")
                        || (p == "dotnet" && f == "tool" && al.Contains("install"))
                        || (p == "npx" && al.Any(x => x == "--yes" || x == "-y"))
                        || (p == "deno" && f == "install")
                    )
                )
                    return "global-install";
                if ((p == "python" || p == "python3" || p == "py") && al.Contains("-c"))
                {
                    string n = Nested(a, a.FindIndex(x => x == "-c"), c, depth);
                    if (n != null)
                        return n;
                }
                if ((p == "node" || p == "bun" || p == "deno") && al.Any(x => x == "-e" || x == "--eval" || x == "-p"))
                    return On(c, "download-run") ? "download-run" : null;
                break;
            }
            case "rm":
            case "del":
            case "rd":
            case "remove-item":
            {
                bool cmdStyle = !Os.Mac && (p == "del" || p == "rd");
                var paths = new List<string>();
                foreach (var x in a)
                {
                    if (cmdStyle && Regex.IsMatch(x.ToLowerInvariant(), @"^/(s|q|f|a(:\w+)?|p)$"))
                        continue;
                    if (cmdStyle && x.StartsWith("/"))
                        return On(c, "delete-outside") ? "delete-outside" : null; // any other "/x" is a full path
                    if (!Flag(x))
                        paths.Add(x);
                }
                if (paths.Count == 0)
                    return On(c, "delete-outside") ? "delete-outside" : null;
                foreach (var x in paths)
                {
                    if (
                        On(c, "git-destructive")
                        && x.Replace('/', '\\').Split('\\').Any(y => y.TrimEnd('.', ' ').Equals(".git", StringComparison.OrdinalIgnoreCase))
                    )
                        return "git-destructive"; // the repository itself
                    var pv = PathVerdict(x, c, out bool isRoot);
                    if (
                        isRoot
                        || x == "."
                        || x == ".."
                        || x == "*"
                        || (pv.HasValue && pv.Value.Decision == D.Deny)
                        || (
                            pv.HasValue
                            && (
                                pv.Value.Category == "variables"
                                || pv.Value.Category == "rooted-path"
                                || pv.Value.Category == "unc"
                                || pv.Value.Category == "drive-relative"
                                || Os.Mac
                                    && (
                                        pv.Value.Category == "outside-folders"
                                        || pv.Value.Category == "temp-folder"
                                        || pv.Value.Category == "link-in-path"
                                        || pv.Value.Category == "backslash"
                                    )
                            )
                        )
                    )
                        if (On(c, "delete-outside"))
                            return "delete-outside";
                }
                break;
            }
            case "powershell":
            case "pwsh":
            {
                // PowerShell reads -e, -ec and -en as -EncodedCommand; -ex is -ExecutionPolicy.
                if (
                    On(c, "encoded")
                    && al.Any(x => x == "-ec" || x == "-e" || (PsParam(x, "encodedcommand", 2)) || x.StartsWith("-encodeda"))
                )
                    return "encoded";
                // What it runs is a command too: everything after -Command, else what follows PowerShell's own switches.
                int ci = al.FindIndex(x => x == "-c" || PsParam(x, "command", 2));
                var body = ci >= 0 ? a.Skip(ci + 1) : a.SkipWhile(x => Flag(x) && !PsParam(x.ToLowerInvariant(), "file", 1));
                string n = DenyText(string.Join(" ", body), c, depth + 1);
                if (n != null)
                    return n;
                break;
            }
            case "cmd":
            {
                int ci = a.FindIndex(x => Regex.IsMatch(x, "^/{1,2}[ckr]$", RegexOptions.IgnoreCase)); // Git Bash passes /c as //c
                if (ci >= 0)
                {
                    string n = Nested(a, ci, c, depth);
                    if (n != null)
                        return n;
                }
                break;
            }
            case "sh":
            case "bash":
            case "zsh":
            case "wsl":
            {
                int ci = a.FindIndex(x => Regex.IsMatch(x, "^-[a-z]*c[a-z]*$") || x == "--");
                if (ci >= 0)
                {
                    string n = Nested(a, ci, c, depth);
                    if (n != null)
                        return n;
                }
                break;
            }
            case "invoke-expression":
                return On(c, "download-run") ? "download-run" : null;
            case "find":
                if (al.Any(x => x == "-delete" || x == "-exec" || x == "-execdir" || x == "-ok" || x == "-okdir"))
                {
                    // Counts as a delete: the start folders, in front of the first option, must be inside.
                    var starts = a.TakeWhile(x => !Flag(x) && x != "(" && x != "!").ToList();
                    if (starts.Count == 0)
                        starts.Add(".");
                    if (Os.Mac) // what -exec runs is a command too
                        for (int k = 0; k < a.Count; k++)
                            if (al[k] == "-exec" || al[k] == "-execdir" || al[k] == "-ok" || al[k] == "-okdir")
                            {
                                string n = DenyCmd(a.Skip(k + 1).TakeWhile(x => x != ";" && x != "+").ToList(), c, depth + 1);
                                if (n != null)
                                    return n;
                            }
                    foreach (var x in starts)
                    {
                        var pv = PathVerdict(x, c, out bool isRoot);
                        if ((pv.HasValue || isRoot || x == "." || x == "..") && On(c, "delete-outside"))
                            return "delete-outside";
                    }
                }
                break;
            case "sudo":
            case "runas":
            case "gsudo":
            case "doas":
                if (On(c, "elevate"))
                    return "elevate";
                break;
            case "scp":
            case "sftp":
            case "ftp":
            case "nc":
            case "ncat":
            case "netcat":
            case "telnet":
            case "ssh":
            case "send-mailmessage":
                if (On(c, "send-data"))
                    return "send-data";
                break;
            case "rsync":
                if (On(c, "send-data") && a.Any(x => Regex.IsMatch(x, @"^[^\\/:]+:")))
                    return "send-data";
                break;
            case "curl":
            case "wget":
            case "invoke-webrequest":
            case "invoke-restmethod":
                if (
                    On(c, "send-data")
                    && (
                        al.Any(x =>
                            x == "-d"
                            || x.StartsWith("--data")
                            || x == "-f"
                            || x == "--form"
                            || x.StartsWith("--form")
                            || x == "-t"
                            || x == "--upload-file"
                            || x.StartsWith("--post")
                            || x == "--json"
                        )
                        || a.Any(x => x == "-F" || x == "-T")
                        || Regex.IsMatch(string.Join(" ", al), @"(-x|--request|-method)\s*:?\s*(post|put|patch|delete)\b")
                        || al.Any(x => PsParam(x, "body", 2) || PsParam(x, "infile", 2))
                    )
                )
                    return "send-data";
                break;
            case "reg":
                if (
                    On(c, "system")
                    && al.Count > 0
                    && (al[0] == "add" || al[0] == "delete" || al[0] == "import" || al[0] == "load" || al[0] == "restore")
                )
                    return "system";
                break;
            case "sc":
                if (On(c, "system") && al.Count > 0 && new[] { "create", "delete", "config", "stop", "start", "failure" }.Contains(al[0]))
                    return "system";
                break;
            case "net":
                if (On(c, "system") && al.Count > 0 && new[] { "user", "localgroup", "share", "use" }.Contains(al[0]))
                    return "system";
                break;
            case "install-module":
            case "install-package":
            case "install-script":
                if (On(c, "global-install"))
                    return "global-install";
                break;
        }
        if (Deploy.Contains(p) && On(c, "deploy"))
            return "deploy";
        if (Sys.Contains(p) && On(c, "system"))
            return "system";
        return null;
    }

    // Checks the command that a shell gets as its arguments, after the -c or /c switch.
    static string Nested(List<string> a, int switchAt, Ctx c, int depth)
    {
        if (depth > 3)
            return "unparsed";
        string body = string.Join(" ", a.Skip(switchAt + 1));
        if (body.Length == 0)
            return null;
        return DenyText(body, c, depth + 1);
    }

    // A second net under the word rules, for text that hides its words.
    static readonly Regex Coarse = new Regex(
        @"\bgit\b[^|;&\n]*\b(?:push|send-pack)\b|invoke-expression|\biex\b|frombase64string|-encodedcommand|\[scriptblock\]::create|downloadstring|\|\s*(sh|bash|iex|pwsh|powershell)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200)
    );
    static readonly Regex MacPipe = new Regex(
        @"\|&?\s*(?:\S*/)?(?:env\s+|command\s+|exec\s+|noglob\s+)*(?:\S*/)?(?:sh|bash|zsh|dash|ksh|fish|csh|tcsh|osascript|pwsh)\b(?!\s*\.)|\b(?:sh|bash|zsh|dash|ksh|fish|source|\.)\s+<\(",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200)
    );

    static string CoarseId(string m)
    {
        m = m.ToLowerInvariant();
        return m.Contains("push") || m.Contains("send-pack") ? "git-push"
            : m.Contains("base64") || m.Contains("encoded") ? "encoded"
            : "download-run";
    }

    // The text as written, and without the characters that shells ignore.
    public static IEnumerable<string> Variants(string s)
    {
        s = s ?? "";
        string n = s.Normalize(NormalizationForm.FormKC);
        var v = new List<string>
        {
            s,
            n,
            s.Replace("^", ""),
            s.Replace("`", ""),
            Regex.Replace(s, @"\\(?=[A-Za-z])", ""),
            Regex.Replace(s, @"\\(.)", "$1"),
            s.Replace("\\", ""),
            s.Replace("\"", "").Replace("'", ""),
            n.Replace("^", "").Replace("`", "").Replace("\"", "").Replace("'", ""),
        };
        return v.Distinct();
    }

    // DenyCmd for every command in a text, in every variant.
    static string DenyText(string text, Ctx c, int depth)
    {
        bool unp = false;
        foreach (var v in Variants(text))
        {
            if (Os.Mac && On(c, "download-run"))
                try
                {
                    if (MacPipe.IsMatch(v))
                        return "download-run";
                }
                catch (RegexMatchTimeoutException)
                {
                    unp = true;
                }
            try
            {
                var m = Coarse.Match(v);
                if (m.Success)
                {
                    string id = CoarseId(m.Value);
                    if (On(c, id))
                        return id;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                unp = true;
            }
            var p = Parse(v, depth);
            if (p.Bad)
                unp = true;
            foreach (var cmd in p.Cmds)
            {
                string d = DenyCmd(cmd, c, depth);
                if (d == "unparsed")
                    unp = true;
                else if (d != null)
                    return d;
            }
            // A download next to an interpreter on the same line counts as "download and run".
            if (
                p.Cmds.Count > 1
                && On(c, "download-run")
                && p.Cmds.Any(x => x.Count > 0 && Web.Contains(Prog(x[0])))
                && p.Cmds.Any(x =>
                    x.Count > 0
                    && (
                        Shells.Contains(Prog(x[0]))
                        || Os.Mac
                            && (
                                MacShells.Contains(Prog(x[0]))
                                || x[0].StartsWith("/")
                                || Prog(x[0]) == "open"
                                || Prog(x[0]) == "source"
                                || x[0] == "."
                            )
                        || x[0].StartsWith("./")
                        || x[0].StartsWith(".\\")
                        || Regex.IsMatch(x[0], @"\.(sh|ps1|bat|cmd|exe)$", RegexOptions.IgnoreCase)
                        || Prog(x[0]) == "chmod"
                    )
                )
            )
                return "download-run";
        }
        return unp ? "unparsed" : null;
    }

    // ---- 3. The safe level: exact shapes ----
    // What one command may have. Kinds of flag values: num, word, path, glob, pattern, msg.
    sealed class Spec
    {
        public HashSet<string> NoVal = new HashSet<string>(StringComparer.Ordinal);
        public Dictionary<string, string> Val = new Dictionary<string, string>(StringComparer.Ordinal);
        public string Short; // letters allowed in joined short flags (-rn)
        public string Pos = "paths"; // the other arguments: paths, pattern+paths, revs or none
        public bool CmdSlash; // flags as in findstr /x
    }

    static Spec S(string noVal, string val = "", string pos = "paths", string shortLetters = null, bool slash = false)
    {
        var s = new Spec
        {
            Pos = pos,
            Short = shortLetters,
            CmdSlash = slash,
        };
        foreach (var x in noVal.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            s.NoVal.Add(x);
        foreach (var x in val.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = x.Split('=');
            s.Val[kv[0]] = kv[1];
        }
        return s;
    }

    static readonly Dictionary<string, Spec> Read = new Dictionary<string, Spec>
    {
        ["rg"] = S(
            "-i -n -l -c -w -v -F -S -N --smart-case --files --count --ignore-case --line-number --files-with-matches --word-regexp --invert-match --fixed-strings",
            "-e=pattern -g=glob --glob=glob -t=word --type=word -C=num -A=num -B=num -m=num --max-count=num",
            "pattern+paths",
            "inlcwvFSN"
        ),
        ["grep"] = S(
            "-i -n -r -R -l -c -w -v -E -F -H -h -s -I",
            "-e=pattern -A=num -B=num -C=num -m=num --include=glob --exclude=glob",
            "pattern+paths",
            "inrRlcwvEFHhsI"
        ),
        ["findstr"] = S("/i /n /s /m /r /l /v /b /e /p /o", "", "pattern+paths", null, true),
        ["select-string"] = S(
            "-simplematch -casesensitive -list -notmatch -quiet",
            "-pattern=pattern -path=path -context=num",
            "pattern+paths"
        ),
        ["fd"] = S(
            "-i -s -a -l -g --absolute-path --glob",
            "-t=word -e=word -d=num --type=word --extension=word --max-depth=num",
            "pattern+paths",
            "isalg"
        ),
        ["cat"] = S("-n -b -A"),
        ["type"] = S(""),
        ["get-content"] = S("-raw", "-tail=num -totalcount=num -head=num -first=num -last=num -path=path -encoding=word"),
        ["head"] = S("", "-n=num -c=num"),
        ["tail"] = S("", "-n=num -c=num"),
        ["wc"] = S("-l -c -w -m", "", "paths", "lcwm"),
        ["ls"] = S("-l -a -la -al -lh -lah -R -1 -t -S -r", "", "paths", "laRhtSr1"),
        ["dir"] = S("/s /b /a /w /o /on /od /ad /a-d", "", "paths", null, true),
        ["get-childitem"] = S("-recurse -force -name -file -directory", "-filter=word -include=glob -exclude=glob -depth=num -path=path"),
        ["tree"] = S("/f /a", "", "paths", null, true),
        ["pwd"] = S("", "", "none"),
        ["get-location"] = S("", "", "none"),
    };
    static readonly Dictionary<string, Spec> Git = new Dictionary<string, Spec>
    {
        ["status"] = S("-s -b -sb --short --branch --porcelain -uno"),
        ["diff"] = S("--stat --cached --staged --name-only --no-color", "", "revs"),
        ["log"] = S(
            "--oneline --stat --graph --decorate --all --name-only --name-status --no-merges --reverse --first-parent --no-color",
            "-n=num --max-count=num --since=word --until=word --author=word",
            "revs"
        ),
        ["show"] = S("--stat --name-only --oneline --no-color", "", "revs"),
        ["branch"] = S("--list -a -v -vv -r --show-current", "", "none"),
        ["add"] = S("-A --all -u --update -v --verbose"),
        ["commit"] = S("-a", "-m=msg --message=msg", "none"),
        ["rev-parse"] = S("--show-toplevel --abbrev-ref --short --git-dir", "", "revs"),
        ["ls-files"] = S("-m -o -c --others --exclude-standard --modified --cached"),
    };
    static readonly Regex Rev = new Regex(@"^(HEAD|[0-9a-f]{6,40}|[A-Za-z0-9][A-Za-z0-9_./-]{0,100})$", RegexOptions.CultureInvariant);

    static Result? CheckSpec(Spec sp, List<string> a, Ctx c, List<string> pathsOut = null)
    {
        bool pattern = sp.Pos == "pattern+paths",
            sawE = false,
            dashdash = false;
        var pos = new List<string>();
        for (int i = 0; i < a.Count; i++)
        {
            string x = a[i],
                lx = x.ToLowerInvariant();
            if (!dashdash && x == "--")
            {
                dashdash = true;
                continue;
            }
            // For tools with /x flags every argument with a slash in front is a flag; /c:text is the pattern.
            bool isFlag = !dashdash && (x.StartsWith("-") || (sp.CmdSlash && x.StartsWith("/")));
            if (sp.CmdSlash && x.StartsWith("/c:", StringComparison.OrdinalIgnoreCase) && x.Length > 3)
            {
                sawE = true;
                continue;
            }
            if (!isFlag)
            {
                pos.Add(x);
                continue;
            }
            string key =
                sp.NoVal.Contains(x) ? x
                : (x.Length > 2 && sp.NoVal.Contains(lx)) ? lx
                : null; // the case of short flags counts (-L is not -l)
            if (key != null)
            {
                if (key == "--files")
                    pattern = false; // rg --files takes only paths
                continue;
            }
            string vk = null,
                val = null;
            int eq = x.IndexOf('=');
            if (eq > 0 && (sp.Val.ContainsKey(x.Substring(0, eq)) || sp.Val.ContainsKey(lx.Substring(0, eq))))
            {
                vk = sp.Val.ContainsKey(x.Substring(0, eq)) ? x.Substring(0, eq) : lx.Substring(0, eq);
                val = x.Substring(eq + 1);
            }
            else if (sp.Val.ContainsKey(x) || sp.Val.ContainsKey(lx))
            {
                vk = sp.Val.ContainsKey(x) ? x : lx;
                if (i + 1 >= a.Count)
                    return R(D.Escalate, "flag-value-missing");
                val = a[++i];
            }
            else if (Regex.IsMatch(x, @"^-\d{1,4}$") && sp.Val.ContainsKey("-n"))
                continue; // git log -5
            else if (sp.Short != null && Regex.IsMatch(x, "^-[A-Za-z]{2,6}$") && x.Substring(1).All(ch => sp.Short.IndexOf(ch) >= 0))
                continue;
            else
                return R(D.Escalate, "flag-not-allowed:" + Clip(x));
            string kind = sp.Val[vk];
            if (val.StartsWith("-"))
                return R(D.Escalate, "flag-value-looks-like-option");
            if (kind == "num" && !Regex.IsMatch(val, @"^\d{1,7}$"))
                return R(D.Escalate, "flag-value");
            if (kind == "word" && !Regex.IsMatch(val, @"^[\w.:@ -]{1,80}$"))
                return R(D.Escalate, "flag-value");
            if (kind == "pattern")
                sawE = true;
            if (kind == "path" || kind == "glob")
            {
                if (kind == "glob" && !Regex.IsMatch(val, @"^[\w.*?/-]{1,100}$"))
                    return R(D.Escalate, "glob-syntax");
                if (kind == "glob" && (GlobHitsSecret(val) || Secret.IsMatch(val)))
                    return R(D.Deny, "secret-files");
                if (kind == "path")
                {
                    var pv = PathVerdict(val, c, out _);
                    if (pv.HasValue)
                        return pv;
                }
            }
        }
        if (sp.Pos == "none" && pos.Count > 0)
            return R(D.Escalate, "unexpected-argument");
        for (int i = 0; i < pos.Count; i++)
        {
            if (pattern && !sawE && i == 0)
            {
                // The search pattern, not a path.
                if (pos[i].Length == 0 || "-/\\".IndexOf(pos[i][0]) >= 0)
                    return R(D.Escalate, "pattern-looks-like-option");
                continue;
            }
            if (
                sp.Pos == "revs"
                && !dashdash
                && Rev.IsMatch(pos[i])
                && !pos[i].Contains("..")
                && !File.Exists(Path.Combine(c.Cwd ?? ".", pos[i]))
            )
                continue;
            var pv = PathVerdict(pos[i], c, out _, out string full);
            if (pv.HasValue)
                return pv;
            pathsOut?.Add(full);
        }
        return null;
    }

    const int MaxTreeEntries = 5000;

    // True when the folder holds a name that looks like a secret, a link, or too many entries to check.
    public static bool TreeHasSecret(string dir, bool gitToo = false)
    {
        try
        {
            int n = 0;
            var q = new Queue<string>();
            q.Enqueue(dir);
            while (q.Count > 0)
            {
                foreach (var e in new DirectoryInfo(q.Dequeue()).EnumerateFileSystemInfos())
                {
                    if (++n > MaxTreeEntries)
                        return true;
                    if (
                        IsSecret(e.Name)
                        || (gitToo && e.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                        || (e.Attributes & FileAttributes.ReparsePoint) != 0
                    )
                        return true;
                    if ((e.Attributes & FileAttributes.Directory) != 0)
                        q.Enqueue(e.FullName);
                }
            }
            return false;
        }
        catch
        {
            return true;
        }
    }

    static string Clip(string s)
    {
        return s.Length > 30 ? s.Substring(0, 30) : s;
    }

    static readonly Regex NpmScript = new Regex(
        @"^(test|lint|build|typecheck|check|format:check)(:(?![\w-]*(deploy|publish|release|push|prod|upload))[\w-]{1,30})?$",
        RegexOptions.CultureInvariant
    );

    // Allow or escalate one simple command; the deny rules ran before.
    static Result AllowShape(List<string> w, Ctx c)
    {
        string p = Prog(w[0]);
        var a = w.Skip(1).ToList();
        if (w[0].IndexOfAny(new[] { '\\', '/' }) >= 0 || Os.Mac && w[0].StartsWith("="))
            return R(D.Escalate, "program-by-path");
        if (Read.TryGetValue(p, out var sp))
        {
            if (Os.Mac && !MacRead.Contains(p))
                return R(D.Escalate, "not-in-allow-list");
            var paths = new List<string>();
            var bad = CheckSpec(sp, a, c, paths);
            if (bad.HasValue)
                return bad.Value;
            // A search or list through subfolders must not show secret files: the folders are checked first.
            string flags = string.Join(" ", a.Where(x => x.StartsWith("-") || x.StartsWith("/"))).ToLowerInvariant();
            bool recursive =
                p == "rg"
                || p == "fd"
                || p == "tree"
                || (p == "grep" && Regex.IsMatch(" " + flags, @"\s-[a-z]*r|--recursive", RegexOptions.IgnoreCase))
                || (p == "ls" && Regex.IsMatch(" " + string.Join(" ", a), @"\s-[a-zA-Z]*R"))
                || ((p == "findstr" || p == "dir") && Regex.IsMatch(flags, @"(^|\s)/s\b"))
                || (p == "get-childitem" && Regex.IsMatch(flags, @"-r(e(c(u(r(s(e)?)?)?)?)?)?\b"));
            if (recursive)
            {
                if (paths.Any(x => x == null || (!Directory.Exists(x) && !File.Exists(x))))
                    return R(D.Escalate, "target-missing");
                var dirs = paths.Where(x => Directory.Exists(x)).ToList();
                if (paths.Count == 0 || p == "findstr" || p == "dir")
                    dirs.Add(c.Cwd); // findstr /s and dir /s start in the current folder
                foreach (var d in dirs)
                    if (d == null || TreeHasSecret(d, p == "grep" || p == "findstr"))
                        return R(D.Escalate, "secret-files-in-tree");
            }
            return R(D.Allow, "read");
        }
        if (p == "git")
        {
            if (a.Count == 0 || a[0].StartsWith("-"))
                return R(D.Escalate, "git-option");
            if (!Git.TryGetValue(a[0], out var gs))
                return R(D.Escalate, "git-subcommand");
            if (a[0] == "commit" && !a.Any(x => x == "-m" || x.StartsWith("--message")))
                return R(D.Escalate, "commit-without-message");
            var gp = new List<string>();
            var gr = CheckSpec(gs, a.Skip(1).ToList(), c, gp);
            if (gr.HasValue)
                return gr.Value;
            // diff and show print the content of files unless --stat or --name-only is given; --oneline does not stop that.
            // An object id can name a file, which show prints whatever the flags are: only HEAD is accepted.
            if ((a[0] == "diff" || a[0] == "show") && !a.Any(x => x == "--stat" || x == "--name-only"))
                return R(D.Escalate, "git-content");
            if (a[0] == "show" && a.Skip(1).Any(x => !x.StartsWith("-") && x != "HEAD"))
                return R(D.Escalate, "git-show-object");
            // git add -A, add of a folder and commit -a take everything in the repository: only named files are accepted.
            if (
                a[0] == "add"
                && (
                    gp.Count == 0
                    || a.Skip(1).Any(x => x == "-A" || x == "--all" || x == "-u" || x == "--update")
                    || gp.Any(x =>
                    {
                        try
                        {
                            return !File.Exists(Path.GetFullPath(Path.Combine(c.Cwd ?? "", x)));
                        }
                        catch
                        {
                            return true;
                        }
                    })
                )
            )
                return R(D.Escalate, "git-add-not-explicit-files");
            if (a[0] == "commit" && a.Skip(1).Any(x => x == "-a" || x == "--all" || Regex.IsMatch(x, "^-[a-z]*a[a-z]*$")))
                return R(D.Escalate, "git-commit-all");
            return R(D.Allow, "git-local");
        }
        bool Paths(IEnumerable<string> xs)
        {
            foreach (var x in xs)
            {
                if (PathVerdict(x, c, out _).HasValue)
                    return false;
            }
            return true;
        }
        if (
            (p == "npm" || p == "pnpm" || p == "yarn")
            && (
                a.Count == 1 && (a[0] == "test" || a[0] == "t")
                || a.Count == 2 && a[0] == "run" && NpmScript.IsMatch(a[1])
                || p != "npm" && a.Count == 1 && NpmScript.IsMatch(a[0]) && a[0] != "check"
            )
        )
            return R(D.Allow, "tests-build");
        if (p == "npx" && a.Count >= 1)
        {
            var b = a.Skip(1).ToList();
            // npx downloads a tool that is not installed: only tools in the session folder's node_modules are accepted.
            if (
                !Regex.IsMatch(a[0], "^[a-z]+$")
                || string.IsNullOrEmpty(c.Cwd)
                || !(
                    File.Exists(Path.Combine(c.Cwd, "node_modules", ".bin", a[0]))
                    || File.Exists(Path.Combine(c.Cwd, "node_modules", ".bin", a[0] + ".cmd"))
                )
            )
                return R(D.Escalate, "npx-not-installed");
            if (
                a[0] == "tsc"
                && (b.SequenceEqual(new[] { "--noEmit" }) || b.Count == 3 && b[0] == "--noEmit" && b[1] == "-p" && Paths(new[] { b[2] }))
            )
                return R(D.Allow, "tests-build");
            if ((a[0] == "eslint" || a[0] == "jest") && b.All(x => !x.StartsWith("-")) && Paths(b))
                return R(D.Allow, "tests-build");
            if (a[0] == "vitest" && b.Count >= 1 && b[0] == "run" && b.Skip(1).All(x => !x.StartsWith("-")) && Paths(b.Skip(1)))
                return R(D.Allow, "tests-build");
            if (a[0] == "prettier" && b.Count >= 1 && b[0] == "--check" && b.Skip(1).All(x => !x.StartsWith("-")) && Paths(b.Skip(1)))
                return R(D.Allow, "tests-build");
            return R(D.Escalate, "npx-shape");
        }
        if (p == "node" && a.Count >= 1 && a[0] == "--test" && a.Skip(1).All(x => !x.StartsWith("-")) && Paths(a.Skip(1)))
            return R(D.Allow, "tests-build");
        if (p == "dotnet" && a.Count >= 1 && (a[0] == "build" || a[0] == "test"))
        {
            var b = a.Skip(1).ToList();
            var paths = new List<string>();
            for (int i = 0; i < b.Count; i++)
            {
                if (b[i] == "-c" && i + 1 < b.Count && (b[i + 1] == "Release" || b[i + 1] == "Debug"))
                {
                    i++;
                    continue;
                }
                if (b[i] == "--no-restore" || b[i] == "--nologo")
                    continue;
                if (b[i].StartsWith("-"))
                    return R(D.Escalate, "dotnet-flag");
                paths.Add(b[i]);
            }
            return paths.Count <= 1 && Paths(paths) ? R(D.Allow, "tests-build") : R(D.Escalate, "dotnet-shape");
        }
        if (p == "pytest" || ((p == "python" || p == "python3" || p == "py") && a.Count >= 2 && a[0] == "-m" && a[1] == "pytest"))
        {
            var b = p == "pytest" ? a : a.Skip(2).ToList();
            return
                b.All(x => x == "-q" || x == "-x" || x == "-v" || x == "-vv" || !x.StartsWith("-"))
                && Paths(b.Where(x => !x.StartsWith("-")))
                ? R(D.Allow, "tests-build")
                : R(D.Escalate, "pytest-shape");
        }
        if (
            p == "cargo"
            && a.Count >= 1
            && (
                new[] { "build", "test", "check", "clippy" }.Contains(a[0]) && a.Skip(1).All(x => x == "--release")
                || a[0] == "fmt" && a.Count == 2 && a[1] == "--check"
            )
        )
            return R(D.Allow, "tests-build");
        if (
            p == "go"
            && a.Count >= 1
            && new[] { "test", "build", "vet" }.Contains(a[0])
            && a.Skip(1).All(x => x == "./..." || (!x.StartsWith("-") && Paths(new[] { x })))
        )
            return R(D.Allow, "tests-build");
        if (p == "make" && a.Count == 1 && new[] { "test", "lint", "check", "build" }.Contains(a[0]))
            return R(D.Allow, "tests-build");
        return R(D.Escalate, "not-in-allow-list");
    }

    // Does this command, which the safe level allows, run the project's own code (tests, builds, commit hooks)?
    public static bool RunsCode(string tool, IList<string> lines)
    {
        try
        {
            var l = (lines ?? new string[0]).Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).ToList();
            if (l.Count != 1)
                return true;
            var p = Parse(l[0], 0, !Regex.IsMatch(tool ?? "", "powershell", RegexOptions.IgnoreCase));
            if (p.Bad || p.Cmds.Count == 0)
                return true;
            return p.Cmds.Any(w =>
            {
                string n = Prog(w[0]);
                return n == "git" ? w.Contains("commit") : !Read.ContainsKey(n);
            });
        }
        catch
        {
            return true;
        }
    }

    // One plain test, build or commit command. Only the user's Approve of such a command makes the project's code known.
    public static bool IsRun(string tool, IList<string> lines, string cwd, IList<string> roots)
    {
        try
        {
            var l = (lines ?? new string[0]).Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).ToList();
            if (l.Count != 1)
                return false;
            var c = new Ctx
            {
                Cwd = cwd,
                Roots = roots,
                Off = new HashSet<string>(),
                Bash = !Regex.IsMatch(tool ?? "", "powershell", RegexOptions.IgnoreCase),
            };
            var p = Parse(l[0], 0, c.Bash);
            if (p.Bad || p.Complex || p.Cmds.Count != 1)
                return false;
            var r = AllowShape(p.Cmds[0], c);
            return r.Decision == D.Allow && (r.Category == "tests-build" || Prog(p.Cmds[0][0]) == "git" && p.Cmds[0][1] == "commit");
        }
        catch
        {
            return false;
        }
    }

    static readonly HashSet<string> GitChanges = Words(
        "config apply am checkout switch merge pull stash rebase cherry-pick revert reset restore worktree "
            + "submodule read-tree checkout-index update-index sparse-checkout bisect"
    );
    static readonly HashSet<string> PkgChanges = Words(
        "pkg init create config set set-script add remove rm uninstall update upgrade up version link dedupe audit "
            + "patch patch-commit plugin import get mod work new sln workload tool fix"
    );
    static readonly HashSet<string> Unpack = Words(
        "patch tar bsdtar unzip 7z 7za 7zr unrar expand-archive expand cpio robocopy xcopy rsync ln mklink "
            + "new-item invoke-expression eval source"
    );

    // [IO.File]::Delete('...'), (Get-Item x).Delete(), $x.Invoke(...) and COM objects: Parse splits at "(" and misses the path.
    static readonly Regex NetCall = new Regex(
        @"\]\s*::|\)\s*\.\s*[""']?\w+[""']?\s*\(|\$[\w:{}]+(?:\.\w+)*\.\w+\s*\(|\.\s*[""']?invoke|-com(?:o(?:b(?:j(?:e(?:c(?:t)?)?)?)?)?)?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200)
    );

    // ---- 4. The trusted level ----
    // Allows what is not denied. The user still decides about a command that names a file which decides what runs (unless it
    // only reads, tests or runs it), and about running something after the folder was changed on the same line.
    static Result Trusted(Parsed p, string line, Ctx c)
    {
        if (NetCall.IsMatch(line))
            return R(D.Escalate, "dotnet-call");
        bool redirect = line.IndexOf('>') >= 0,
            moved = false,
            runs = false;
        int cds = 0;
        foreach (var w in p.Cmds)
        {
            string n = Prog(w[0]);
            var al = w.Skip(1).Select(x => x.ToLowerInvariant()).ToList();
            if (
                n == "cd"
                || n == "chdir"
                || n == "pushd"
                || n == "popd"
                || n == "sl"
                || n == "set-location"
                || n == "push-location"
                || n == "pop-location"
            )
            {
                // One step to a folder inside is fine.
                if (++cds > 1 || w.Count != 2 || PathVerdict(w[1], c, out _).HasValue)
                    moved = true;
                continue;
            }
            if (!Read.ContainsKey(n))
                runs = true;
            bool only = !redirect && !p.Complex && p.Cmds.Count == 1 && AllowShape(w, c).Decision == D.Allow;
            if (only)
                continue;
            var no = R(D.Escalate, "changes-what-runs");
            // Wrappers, shells with a command in their arguments, unpacking and linking hide what really runs or changes.
            if (
                IsWrapper(w[0])
                || Unpack.Contains(n)
                || Os.Mac
                    && (
                        MacAsk.Contains(n)
                        || n.StartsWith("=")
                        || n == "find"
                            && al.Any(x =>
                                x.StartsWith("-exec") || x.StartsWith("-ok") || x.StartsWith("-fprint") || x == "-fls" || x == "-delete"
                            )
                    )
            )
                return no;
            bool shell = Shells.Contains(n) || Os.Mac && MacShells.Contains(n),
                file = shell && w.Count > 1 && w[1][0] != '-' && w[1][0] != '/';
            if (shell && !file && !(n.StartsWith("py") && w.Count > 2 && w[1] == "-m" && RunFiles.Plain(w[2])))
                return no;
            // These change what runs without naming a file.
            if (
                n == "git"
                && (
                    w.Skip(1)
                        .Any(x =>
                            x == "-c"
                            || x == "-C"
                            || x.StartsWith("--config-env")
                            || x.StartsWith("--exec-path")
                            || x.StartsWith("--git-dir")
                            || x.StartsWith("--work-tree")
                        ) || al.Any(GitChanges.Contains)
                )
            )
                return no;
            if (n == "npm" || n == "pnpm" || n == "yarn" || n == "bun" || n == "cargo" || n == "go" || n == "dotnet" || n == "deno")
                if (
                    al.Any(x =>
                        PkgChanges.Contains(x)
                        || x == "-c" && n != "dotnet"
                        || x.StartsWith("--prefix")
                        || x.StartsWith("--cwd")
                        || x.StartsWith("--dir")
                        || x.StartsWith("--manifest-path")
                        || x.StartsWith("--config")
                    )
                    || w.Skip(1).Any(x => x.StartsWith("-C"))
                    || (al.Count > 1 && (al[0] == "install" || al[0] == "i") && al.Skip(1).Any(x => x[0] != '-'))
                )
                    return no;
            if (
                n == "make"
                && w.Skip(1)
                    .Any(x =>
                        Regex.IsMatch(x, "^-[A-Za-z]*[CfI]")
                        || x.StartsWith("--directory")
                        || x.StartsWith("--file")
                        || x.StartsWith("--makefile")
                        || x.StartsWith("--include")
                        || x.StartsWith("--eval")
                        || x.Contains("=")
                    )
            )
                return no;
            if ((n == "cp" || n == "mv") && al.Any(x => Regex.IsMatch(x, "^(-[a-z]*[ra][a-z]*|--recursive|--archive)$")))
                return no; // the names in a whole folder are not on the line
            // A name with a wildcard or a variable can be any file; a commit message may hold such characters.
            for (int k = 1; k < w.Count; k++)
                if (w[k].IndexOfAny(new[] { '*', '?', '[', '$', '%', '`', '~' }) >= 0 && !(n == "git" && w[k - 1] == "-m"))
                    return no;
            if (!redirect && file)
                continue; // a script can do anything anyway
            foreach (var x in w)
            foreach (var t in Regex.Split(x, @"[\s;|&<>""'(),=]+"))
                if (
                    t.Length > 0
                    && t != w[0]
                    && (
                        Os.Mac
                            && (redirect || !p.Complex || n == "cp" || n == "mv" || n == "sed" || n == "tee")
                            && t[0] != '-'
                            && MacOwner.IsMatch(t)
                        || RunFiles.Decides(t.StartsWith("-") ? t.Substring(t.IndexOf(':') + 1) : t)
                        || t.Length > 2 && t[0] == '-' && t[1] != '-' && RunFiles.Decides(t.Substring(2))
                    )
                )
                    return R(D.Escalate, "owner-only-file");
        }
        return moved && runs ? R(D.Escalate, "folder-change") : R(D.Allow, "trusted");
    }

    // ---- The decision for one dialog ----
    public static string Kind(string tool, string question)
    {
        string t = (tool ?? "").ToLowerInvariant(),
            q = (question ?? "").ToLowerInvariant();
        if (t.Contains("bash") || t.Contains("powershell") || t.Contains("command") || t.Contains("shell"))
            return "command";
        if (
            q.Contains("make this edit to")
            || q.StartsWith("do you want to create")
            || q.StartsWith("do you want to edit")
            || q.StartsWith("do you want to write")
            || q.StartsWith("do you want to delete")
            || q.StartsWith("do you want to overwrite")
            || t.StartsWith("edit")
            || t.StartsWith("write")
            || t.StartsWith("create")
            || t.StartsWith("multiedit")
            || t.StartsWith("notebook")
        )
            return "edit";
        if (t.Contains("fetch") || q.Contains("fetch"))
            return "fetch";
        if (t.StartsWith("read") || t.StartsWith("search") || t.StartsWith("glob") || t.StartsWith("grep") || t.StartsWith("list"))
            return "read";
        if (t.StartsWith("tool use") || t.Contains("mcp"))
            return "mcp";
        return "unknown";
    }

    static readonly Regex QFile = new Regex(
        @"(?:make this edit to|create|edit|write|delete|overwrite)\s+(.+?)\?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );
    static readonly Regex OwnerOnly = new Regex(
        @"(^|[\\/])(\.claude|\.git|\.github[\\/]workflows|\.vscode|\.husky)([\\/]|$)|(^|[\\/])claude(\.local)?\.md$|(^|[\\/])\.mcp\.json$|settings(\.local)?\.json$|(^|[\\/])package\.json$|\.(ps1|bat|cmd|sh)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    public static Result Classify(
        string tool,
        string question,
        IList<string> detail,
        string cwd,
        IList<string> roots,
        ISet<string> unticked,
        string autonomy
    )
    {
        var c = new Ctx
        {
            Cwd = cwd,
            Roots = roots ?? new List<string>(),
            Off = unticked ?? new HashSet<string>(),
            Bash = !Regex.IsMatch(tool ?? "", "powershell", RegexOptions.IgnoreCase),
        };
        detail = detail ?? new List<string>();
        string kind = Kind(tool, question);
        var lines = detail.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).ToList();
        // A long command still goes through the deny rules first.
        bool tooLong = string.Join("\n", lines).Length > 8000 || lines.Any(l => l.Length > 1000);
        if (tooLong && kind != "command" && kind != "mcp")
            return R(D.Escalate, "too-long");
        try
        {
            if (kind == "edit" || kind == "read")
            {
                // The path is the first line; for an edit its file name must be the one in the question.
                string path = lines.Count > 0 ? lines[0] : null;
                if (path != null && (path.IndexOfAny(new[] { '(', ')', '"', '\'' }) >= 0 || path.Contains("  ")))
                    return R(D.Escalate, "path-not-bare"); // Read(...) and the like
                var qm = QFile.Match(question ?? "");
                if (kind == "edit")
                {
                    if (path == null || !qm.Success)
                        return R(D.Escalate, "unparsed-path");
                    if (
                        !(
                            Os.Mac
                                ? Path.GetFileName(path) == Path.GetFileName(qm.Groups[1].Value.Trim())
                                : string.Equals(
                                    Path.GetFileName(path.Replace('/', '\\')),
                                    Path.GetFileName(qm.Groups[1].Value.Trim().Replace('/', '\\')),
                                    StringComparison.OrdinalIgnoreCase
                                )
                        )
                    )
                        return R(D.Escalate, "path-mismatch");
                }
                if (path == null)
                    return R(D.Escalate, "unparsed-path");
                var pv = PathVerdict(path, c, out _, out string full);
                if (pv.HasValue)
                    return pv.Value;
                if (kind == "edit" && (OwnerOnly.IsMatch(path) || RunFiles.Decides(full) || Os.Mac && OwnerFile(full)))
                    return R(D.Escalate, "owner-only-file");
                return autonomy == "report"
                    ? R(D.Escalate, "report-only")
                    : R(D.Allow, kind == "edit" ? "edit-in-project" : "read-in-project");
            }
            if (kind == "command")
            {
                if (lines.Count == 0)
                    return R(D.Escalate, "unparsed-command");
                // Outside the watcher's folders even "npm test" runs another project's code.
                bool cwdOk = !string.IsNullOrEmpty(cwd) && c.Roots.Any(r => UiAgentCore.Inside(cwd, r));
                // Every line is checked, a description too. A rule that matches wins over "unparsed", which never allows.
                bool unp = false;
                foreach (var l in lines)
                {
                    string d = DenyText(l, c, 0);
                    if (d == "unparsed")
                        unp = true;
                    else if (d != null)
                        return R(D.Deny, d);
                }
                string dAll = DenyText(string.Join("\n", lines), c, 0);
                if (dAll == "unparsed")
                    unp = true;
                else if (dAll != null)
                    return R(D.Deny, dAll);
                // The dialog wraps a long command over several rows: check the joined text too.
                if (lines.Count > 1)
                    foreach (var j in new[] { " ", "" })
                    {
                        string dj = DenyText(string.Join(j, lines), c, 0);
                        if (dj == "unparsed")
                            unp = true;
                        else if (dj != null)
                            return R(D.Deny, dj);
                    }
                if (unp)
                    return R(D.Escalate, "unparsed");
                if (tooLong)
                    return R(D.Escalate, "too-long");
                if (!cwdOk)
                    return R(D.Escalate, "session-outside-folders");
                // A second line could be a description or a command: never guess.
                if (lines.Count != 1)
                    return R(D.Escalate, "several-lines");
                var p = Parse(lines[0], 0, c.Bash);
                if (p.Bad)
                    return R(D.Escalate, "unparsed");
                // A program name built at run time ($x, %x%, `...`) or with look-alike letters cannot be judged.
                if (p.Cmds.Any(cm => cm.Count > 0 && Regex.IsMatch(cm[0], @"[$%`\u0080-\uffff]|^\$\(\)$")))
                    return R(D.Escalate, "dynamic-command");
                if (
                    Os.Mac
                    && p.Cmds.Any(cm =>
                        cm.Count > 0
                        && cm[0] != "["
                        && cm[0] != "[["
                        && cm[0].IndexOfAny(new[] { '*', '?', '[', ']', '{', '~', '^', '#', '\\' }) >= 0
                    )
                )
                    return R(D.Escalate, "dynamic-command"); // /usr/bin/securit? runs security
                // Braces in bash ({a,b} {u..w}) build words that the checks never see.
                if (c.Bash && Regex.IsMatch(lines[0], @"\{\S"))
                    return R(D.Escalate, "brace-expansion");
                if (autonomy == "trusted")
                    return Trusted(p, lines[0], c);
                if (autonomy == "report")
                    return R(D.Escalate, "report-only");
                if (p.Complex)
                    return R(D.Escalate, "shell-syntax");
                if (p.Cmds.Count != 1)
                    return R(D.Escalate, "several-commands");
                return AllowShape(p.Cmds[0], c);
            }
            if (kind == "fetch")
                return autonomy == "trusted" ? R(D.Allow, "trusted") : R(D.Escalate, "network");
            if (kind == "mcp")
            {
                bool unp = false;
                foreach (var l in lines)
                {
                    string d = DenyText(l, c, 0);
                    if (d == "unparsed")
                        unp = true;
                    else if (d != null)
                        return R(D.Deny, d);
                }
                if (unp || tooLong)
                    return R(D.Escalate, unp ? "unparsed" : "too-long");
                return autonomy == "trusted" ? R(D.Allow, "trusted") : R(D.Escalate, "mcp-tool");
            }
            return R(D.Escalate, "unknown-tool");
        }
        catch (Exception) // a pattern that ran out of time included
        {
            return R(D.Escalate, "unparsed");
        }
    }
}
