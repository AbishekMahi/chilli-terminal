using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// Commands a phone types into a plain shell, and the shell's own history for it. Only with "Type commands in shells" on.
// Everything here refuses when unsure and keeps no log or file of what was typed. See docs/REMOTE-SECURITY.txt.
static class PhoneShell
{
    public const int MaxLine = 1000,
        MaxLines = 20,
        MaxText = 4000,
        MaxName = 40;

    // State: "prompt" | "program" | "agent" | "ended" | "unknown"
    public sealed record Seen(string State, string Name)
    {
        public static readonly Seen Unknown = new Seen("unknown", "");
        public static readonly Seen Ended = new Seen("ended", "");
    }

    public sealed record Ask(int Id, string Op, string Text, string Key, string Expect, bool Many);

    static readonly HashSet<string> Shells = new HashSet<string>(StringComparer.Ordinal)
    {
        "zsh",
        "bash",
        "fish",
        "sh",
        "dash",
        "ksh",
        "tcsh",
        "csh",
        "pwsh",
        "powershell",
        "cmd",
        "nu",
    };

    // agents Chilli has no rules for are still agents: a phone command must not become their prompt
    static readonly string[] Agents =
    {
        "claude",
        "codex",
        "opencode",
        "gemini",
        "aider",
        "goose",
        "crush",
        "copilot",
        "amp",
        "cursor-agent",
        "qwen",
        "droid",
    };

    // the programs whose command line says what they really run
    static readonly Regex Runner = new Regex(@"\A(?:node|bun|deno|python[0-9.]*|pythonw)\z");

    static string Bare(string exe)
    {
        string n = (exe ?? "").ToLowerInvariant();
        return n.EndsWith(".exe", StringComparison.Ordinal) ? n.Substring(0, n.Length - 4) : n;
    }

    // Is this process a coding agent? null = cannot say
    static bool? IsAgent(MemInfo.P p, Func<int, string> commandLine)
    {
        string name = Bare(p.Name);
        if (Array.IndexOf(Agents, name) >= 0)
            return true;
        if (!Runner.IsMatch(name))
            return false;
        string line = commandLine(p.Id);
        if (string.IsNullOrEmpty(line))
            return null;
        if (QueueCore.Kind(name + ".exe", () => line).Length > 0)
            return true;
        // a script or module named after an agent, in any folder of its path
        return line.ToLowerInvariant()
            .Split(new[] { ' ', '"', '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
            .Any(w => Array.IndexOf(Agents, Path.GetFileNameWithoutExtension(w)) >= 0 || w == "claude-code" || w == "gemini-cli");
    }

    // What runs in a session now. group = process group and the terminal's foreground group (Mac); null on Windows.
    public static Seen Look(int root, List<MemInfo.P> all, Func<int, (int pgid, int tpgid)?> group, Func<int, string> commandLine)
    {
        if (root <= 0 || all == null)
            return Seen.Unknown;
        var by = new Dictionary<int, MemInfo.P>();
        foreach (var p in all)
            by[p.Id] = p;
        if (!by.ContainsKey(root))
            return Seen.Ended;
        var tree = MemInfo.Tree(root, all);
        if (tree.Count >= 400)
            return Seen.Unknown;
        bool unsure = false;
        foreach (int id in tree)
        {
            if (!by.TryGetValue(id, out var p))
                continue;
            bool? agent = IsAgent(p, commandLine);
            if (agent == true)
                return new Seen("agent", "");
            unsure |= agent == null;
        }
        if (unsure)
            return Seen.Unknown;
        int front = root;
        if (group != null)
        {
            var g = group(root);
            if (g == null || g.Value.tpgid <= 0)
                return Seen.Unknown;
            if (g.Value.tpgid != g.Value.pgid)
            {
                // the leader of the group has its number; it may belong to another user (sudo), then only its name is known
                front = tree.Contains(g.Value.tpgid) ? g.Value.tpgid : tree.FirstOrDefault(id => group(id)?.pgid == g.Value.tpgid);
                if (front == 0 || front == root)
                    return Seen.Unknown;
            }
        }
        else
        {
            for (int depth = 0; depth < 20; depth++)
            {
                var kids = all.Where(p => p.Parent == front && p.Id != front && Bare(p.Name) is not ("conhost" or "openconsole")).ToList();
                if (kids.Count == 0)
                    break;
                if (kids.Count > 1)
                {
                    if (front == root)
                        return Seen.Unknown;
                    break;
                }
                front = kids[0].Id;
            }
        }
        if (!by.TryGetValue(front, out var f))
            return Seen.Unknown;
        string name = TextClean.Clean(Bare(f.Name), MaxName);
        if (name.Length == 0)
            return Seen.Unknown;
        return new Seen(front == root && Shells.Contains(name) ? "prompt" : "program", name);
    }

#if MAC
    // struct proc_bsdinfo: pbi_pgid at byte 100, e_tpgid at byte 112
    [DllImport("/usr/lib/libproc.dylib")]
    static extern int proc_pidinfo(int pid, int flavor, ulong arg, byte[] buffer, int size);

    public static (int pgid, int tpgid)? Group(int pid)
    {
        var b = new byte[136];
        if (proc_pidinfo(pid, 3, 0, b, b.Length) != b.Length)
            return null;
        return (BitConverter.ToInt32(b, 100), BitConverter.ToInt32(b, 112));
    }
#endif

    // The lines of a command: no control or invisible characters. null = refused
    public static List<string> Lines(string text)
    {
        if (text == null || text.Length > MaxText)
            return null;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n').Split('\n').ToList();
        if (lines.Count > MaxLines)
            return null;
        for (int i = 0; i < lines.Count; i++)
        {
            string l = lines[i] = lines[i].Replace('\t', ' ');
            if (l.Length > MaxLine)
                return null;
            for (int j = 0; j < l.Length; j++)
            {
                if (char.IsControl(l[j]) || TextClean.IsInvisible(l[j]) || TextClean.IsTag(l, j))
                    return null;
                if (char.IsSurrogate(l[j]))
                {
                    if (!char.IsHighSurrogate(l[j]) || j + 1 >= l.Length || !char.IsLowSurrogate(l[j + 1]))
                        return null;
                    j++;
                }
            }
        }
        return lines.All(l => l.Trim().Length == 0) ? null : lines;
    }

    // the only keys a phone can press; never its own bytes
    public static string Key(string name)
    {
        return name switch
        {
            "enter" => "\r",
            "esc" => "\x1b",
            "tab" => "\t",
            "up" => "\x1b[A",
            "down" => "\x1b[B",
            "right" => "\x1b[C",
            "left" => "\x1b[D",
            "ctrl-c" => "\x03",
            "ctrl-d" => "\x04",
            "ctrl-l" => "\x0c",
            "ctrl-r" => "\x12",
            _ => null,
        };
    }

    // what goes to the terminal; why = the refusal
    public static string Data(Ask a, out string why)
    {
        why = "bad";
        if (a == null || a.Expect == null || a.Expect.Length > MaxName)
            return null;
        if (a.Op == "key")
        {
            string k = Key(a.Key);
            why = k == null ? "bad" : null;
            return k;
        }
        if (a.Op != "run")
            return null;
        var lines = Lines(a.Text);
        if (lines == null)
            return null;
        if (lines.Count > 1 && !a.Many)
        {
            why = "many";
            return null;
        }
        why = null;
        return string.Join("\r", lines) + "\r";
    }

    // does what runs now fit what the phone saw? null = yes
    public static string Check(Ask a, Seen s)
    {
        return s?.State switch
        {
            "prompt" => a.Expect.Length == 0 ? null : "changed",
            "program" => a.Expect == s.Name ? null : "changed",
            "agent" => "agent",
            "ended" => "session",
            _ => "unknown",
        };
    }
}

// One per window: how often a phone may type, and which prompts hold text that the phone's own keys put there.
sealed class PhoneShellGate
{
    public sealed class Env
    {
        public Func<int, bool> Mine; // a session of this computer that the window runs
        public Func<int, PhoneShell.Seen> See; // a fresh look
        public Func<int, Task<bool?>> Draft; // is something typed on the computer? null = the window does not know the session
        public Func<Func<string>, Task<string>> OnWindow;
        public Func<Action, string> Commit; // runs the write if the phone still may; else says why not
        public Action<int, string> Write;
        public Action<int> Cleared; // the line of this session was sent or thrown away
    }

    readonly Func<long> now;
    readonly HashSet<int> held = new HashSet<int>();
    readonly Dictionary<string, Queue<long>> hits = new Dictionary<string, Queue<long>>();

    public PhoneShellGate(Func<long> clock = null)
    {
        now = clock ?? (() => Environment.TickCount64);
    }

    public bool Allow(string who, int max, int ms)
    {
        lock (hits)
        {
            if (!hits.TryGetValue(who, out var q))
            {
                if (hits.Count >= 64)
                    hits.Clear();
                hits[who] = q = new Queue<long>();
            }
            long t = now();
            while (q.Count > 0 && t - q.Peek() >= ms)
                q.Dequeue();
            if (q.Count >= max)
                return false;
            q.Enqueue(t);
            return true;
        }
    }

    // "sent" or why not
    public async Task<string> Send(Env e, string device, PhoneShell.Ask a)
    {
        if (a == null || !Allow(device + " " + a.Op, a.Op == "key" ? 60 : 20, 10000))
            return a == null ? "bad" : "fast";
        string data = PhoneShell.Data(a, out string why);
        if (data == null)
            return why;
        if (!e.Mine(a.Id))
            return "session";
        why = PhoneShell.Check(a, e.See(a.Id));
        if (why != null)
            return why;
        bool? draft = await e.Draft(a.Id);
        if (draft == null)
            return "session";
        // the look, the switch and the write are one step on the window's thread
        return await e.OnWindow(() =>
            {
                if (!e.Mine(a.Id))
                    return "session";
                var seen = e.See(a.Id);
                string no = PhoneShell.Check(a, seen);
                if (no != null)
                    return no;
                // a command is never glued behind text that is already in the line
                lock (held)
                    if (a.Op == "run" && seen.State == "prompt" && (draft.Value || held.Contains(a.Id)))
                        return "draft";
                no = e.Commit(() => e.Write(a.Id, data));
                if (no != null)
                    return no;
                bool clears = a.Op == "run" || a.Key == "enter" || a.Key == "ctrl-c";
                lock (held)
                    if (clears)
                        held.Remove(a.Id);
                    else if (seen.State == "prompt" && a.Key is "tab" or "up" or "down" or "ctrl-r")
                        held.Add(a.Id);
                if (clears)
                    e.Cleared(a.Id);
                return "sent";
            }) ?? "unsure";
    }
}

// The history file of the shell, read only when the phone opens its list. Never written, never logged.
static class PhoneHistory
{
    public const int Max = 200,
        MaxEntry = 500,
        MaxBytes = 256 * 1024;

    // only the usual files in the user's own home; no links anywhere below it
    static string[] Where(string shell, bool windows)
    {
        return shell switch
        {
            "zsh" => new[] { ".zsh_history" },
            "bash" => new[] { ".bash_history" },
            "fish" => new[] { ".local/share/fish/fish_history" },
            "pwsh" or "powershell" => new[]
            {
                windows
                    ? "AppData/Roaming/Microsoft/Windows/PowerShell/PSReadLine/ConsoleHost_history.txt"
                    : ".local/share/powershell/PSReadLine/ConsoleHost_history.txt",
            },
            _ => Array.Empty<string>(),
        };
    }

    // newest first
    public static List<string> Read(string shell, string home, bool windows)
    {
        var none = new List<string>();
        if (string.IsNullOrEmpty(home) || !Path.IsPathFullyQualified(home))
            return none;
        foreach (string rel in Where(shell, windows))
        {
            try
            {
                string path = home;
                bool link = false;
                foreach (string part in rel.Split('/'))
                {
                    path = Path.Combine(path, part);
                    FileSystemInfo info = new FileInfo(path);
                    if (info.LinkTarget != null || (Directory.Exists(path) && new DirectoryInfo(path).LinkTarget != null))
                        link = true;
                }
                var file = new FileInfo(path);
                // Length 0 also keeps out a pipe, which would block
                if (link || !file.Exists || file.Length <= 0)
                    continue;
                byte[] bytes;
                bool cut;
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    cut = s.Length > MaxBytes;
                    if (cut)
                        s.Seek(-MaxBytes, SeekOrigin.End);
                    bytes = new byte[(int)Math.Min(s.Length, MaxBytes)];
                    int n = 0,
                        r;
                    while (n < bytes.Length && (r = s.Read(bytes, n, bytes.Length - n)) > 0)
                        n += r;
                    Array.Resize(ref bytes, n);
                }
                if (cut)
                {
                    int nl = Array.IndexOf(bytes, (byte)'\n');
                    bytes = nl < 0 ? Array.Empty<byte>() : bytes.Skip(nl + 1).ToArray();
                }
                return Parse(shell, bytes);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return none;
            }
        }
        return none;
    }

    // zsh writes bytes it cannot keep as 0x83 followed by the byte with one bit turned
    static byte[] Unmeta(byte[] b)
    {
        var o = new List<byte>(b.Length);
        for (int i = 0; i < b.Length; i++)
            o.Add(b[i] == 0x83 && i + 1 < b.Length ? (byte)(b[++i] ^ 0x20) : b[i]);
        return o.ToArray();
    }

    public static List<string> Parse(string shell, byte[] bytes)
    {
        var lines = Encoding.UTF8.GetString(shell == "zsh" ? Unmeta(bytes) : bytes).Replace("\r\n", "\n").Split('\n');
        var entries = new List<string>();
        var more = new StringBuilder();
        foreach (string line in lines)
        {
            string l = line;
            if (shell == "fish")
            {
                if (l.StartsWith("- cmd: ", StringComparison.Ordinal))
                    entries.Add(Regex.Replace(l.Substring(7), @"\\([\\n])", m => m.Groups[1].Value == "n" ? "\n" : "\\"));
                continue;
            }
            if (shell == "bash" && Regex.IsMatch(l, @"\A#\d+\z"))
                continue;
            if (shell == "zsh" && more.Length == 0)
                l = Regex.Replace(l, @"\A: \d+:\d+;", "");
            bool goesOn =
                shell == "zsh" ? (l.Length - l.TrimEnd('\\').Length) % 2 == 1 : shell is "pwsh" or "powershell" && l.EndsWith('`');
            if (goesOn)
            {
                if (more.Length < MaxEntry * 2)
                    more.Append(l, 0, l.Length - 1).Append('\n');
                continue;
            }
            entries.Add(more.Append(l).ToString());
            more.Clear();
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        for (int i = entries.Count - 1; i >= 0 && result.Count < Max; i--)
        {
            string e = entries[i].TrimEnd();
            // a secret on any line hides the whole entry
            if (e.Length == 0 || e.Length > MaxEntry || PhoneShell.Lines(e) == null || Secret(e) || !seen.Add(e))
                continue;
            result.Add(e);
        }
        return result;
    }

    static readonly Regex[] SecretForms = new[]
    {
        @"passw|passwd|passphrase|secret|token|api[-_]?key|access[-_]?key|private[-_]?key|credential|authorization|bearer|cookie",
        @"(?:key|pass|pwd|auth)[a-z0-9_]*\s*=",
        @"[a-z0-9]_(?:key|pass|pwd)\b",
        @"--(?:pass|pwd|key)\b",
        @"\bsk-[a-z0-9_-]{8,}|\bgh[pousr]_[a-z0-9]|github_pat_|\bAKIA[0-9A-Z]{8}|\bxox[abprs]-|\bAIza[0-9a-z_-]{10}|\beyJ[a-z0-9_-]{8,}|-----BEGIN",
        @"://[^/\s:@]*:[^/\s@]+@|://[^/\s:@]{16,}@",
        @"(?:^|\s)(?:-u|--user)(?:\s+|=)?[^\s:]+:\S",
        @"\b(?:sshpass|htpasswd)\b|\b(?:mysql|mysqldump|mariadb)\b.*\s-p\S|\blogin\b.*\s-p(?:\s|=|\S)|\bsudo\b.*\s-S\b",
        @"\bredis-cli\b.*\s-a\s*\S|\b7z[a-z]?\b.*\s-p\S|SecureString",
    }
        .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)))
        .ToArray();

    static readonly Regex Word = new Regex(@"[A-Za-z0-9]{20,}"),
        Blob = new Regex(@"[A-Za-z0-9+_=-]{32,}");

    // does the line look like it holds a secret? Better one line too few than one too many
    public static bool Secret(string s)
    {
        try
        {
            return SecretForms.Any(r => r.IsMatch(s))
                || Word.Matches(s).Any(m => m.Value.Any(char.IsDigit) && m.Value.Any(char.IsLetter))
                || Blob.Matches(s).Any(m => m.Value.Any(char.IsDigit) && m.Value.Any(char.IsUpper) && m.Value.Any(char.IsLower));
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }
}
