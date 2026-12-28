using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Which conversation a Codex session holds, and which folder keeps an account: the rules, without a window.
//
// Codex (openai/codex, codex-rs/rollout) keeps each conversation in <home>/sessions/YYYY/MM/DD/rollout-<time>-<id>.jsonl,
// the first line being {"type":"session_meta","payload":{"id","cwd","source",...}}, and holds the file open while it runs.
// So a conversation belongs to a tab only when a Codex process of that tab has its file open. Nothing is ever taken by date.
static class AgentConversations
{
    const int MaxFirstLine = 4 * 1024 * 1024; // the line carries the instructions of the model
    static readonly Regex Id = new Regex(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z");
    static readonly Regex Rollout = new Regex(@"^rollout-[0-9T-]{19}-[0-9a-fA-F-]{36}(_[0-9a-fA-F-]{36})?\.jsonl\z");

    public static bool IsId(string id) => id != null && Id.IsMatch(id);

    // the command that continues exactly this conversation, or null
    public static string CodexResume(string id) => IsId(id) ? "codex resume " + id : null;

    public static bool IsCodex(string program) =>
        program != null
        && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && (
            program.Equals("codex.exe", StringComparison.OrdinalIgnoreCase)
            || program.StartsWith("codex-x86_64", StringComparison.OrdinalIgnoreCase)
            || program.StartsWith("codex-aarch64", StringComparison.OrdinalIgnoreCase)
        );

    // a folder the way the system names it: a shell may say /tmp where the program says /private/tmp
    public static string Real(string path)
    {
        try
        {
            string full = Path.GetFullPath(path),
                done = Path.GetPathRoot(full);
            foreach (string part in full.Substring(done.Length).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                done = Path.Combine(done, part);
                var to = new DirectoryInfo(done).ResolveLinkTarget(true);
                if (to != null)
                    done = to.FullName;
            }
            return done;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
        {
            return path;
        }
    }

    // the id of the conversation in this file, when it is one a person started in a terminal in this folder; else null
    public static string IdOf(string file, string cwd)
    {
        string name = Path.GetFileName(file);
        if (!Rollout.IsMatch(name))
            return null;
        try
        {
            using var d = JsonDocument.Parse(FirstLine(file));
            var root = d.RootElement;
            if (Text(root, "type") != "session_meta" || !root.TryGetProperty("payload", out var p))
                return null;
            string id = Text(p, "id"),
                folder = Text(p, "cwd");
            // sub-agents, "codex exec" and editors have another source
            if (!IsId(id) || Text(p, "source") != "cli" || !name.Contains(id, StringComparison.OrdinalIgnoreCase))
                return null;
            // the file is not trusted: a folder on another computer is never looked at
            return SafePath.IsLocalDrivePath(folder) && SafePath.IsLocalDrivePath(cwd) && string.Equals(Os.NoEnd(Real(folder)), Os.NoEnd(Real(cwd)), Os.Names) ? id : null;
        }
        catch (Exception e)
            when (e is IOException || e is UnauthorizedAccessException || e is JsonException || e is InvalidOperationException)
        {
            return null;
        }
    }

    static string Text(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static string FirstLine(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var line = new MemoryStream();
        var buffer = new byte[64 * 1024];
        for (int n; line.Length < MaxFirstLine && (n = s.Read(buffer, 0, buffer.Length)) > 0; )
        {
            int end = Array.IndexOf(buffer, (byte)'\n', 0, n);
            line.Write(buffer, 0, end < 0 ? n : end);
            if (end >= 0)
                return Encoding.UTF8.GetString(line.ToArray());
        }
        throw new IOException("the first line is not complete");
    }

    // What is known about the Codex conversation of one tab.
    public sealed class Tab
    {
        public string Id,
            File;
        public HashSet<int> Pids = new HashSet<int>(); // the processes that had it open; empty = taken over from the saved tabs
        public bool Seen; // Codex was seen running in this tab
    }

    // is the id saved with the tab? While its account folder is away the file cannot be looked at, so the id is kept
    public static bool Keeps(Tab tab, bool away) => tab.Id != null && (away || tab.File == null || System.IO.File.Exists(tab.File));

    // codex = the Codex processes of the tab now, held = the files they have open, null = not all of them could be listed.
    // True = what is saved changes.
    public static bool Update(Tab tab, ICollection<int> codex, IEnumerable<string> held, string home, string cwd)
    {
        if (codex.Count == 0)
            return tab.Seen && Drop(tab); // the user ended Codex: the tab is a plain shell again
        tab.Seen = true;
        if (held == null)
            return Drop(tab); // cannot tell which is meant: none is taken
        string sessions = Path.Combine(Real(home), "sessions") + Path.DirectorySeparatorChar;
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in held)
            if (file.StartsWith(sessions, Os.Names) && IdOf(file, cwd) is string id)
                found[id] = file;
        if (found.Count > 1)
            return Drop(tab); // more than one could be meant: none is taken
        if (found.Count == 0)
            return tab.Pids.Count > 0 && !tab.Pids.Overlaps(codex) && Drop(tab); // another Codex now, its id not known yet
        var one = found.First();
        bool changed = tab.Id != one.Key;
        (tab.Id, tab.File, tab.Pids) = (one.Key, one.Value, new HashSet<int>(codex));
        return changed;
    }

    static bool Drop(Tab tab)
    {
        bool had = tab.Id != null;
        (tab.Id, tab.File) = (null, null);
        tab.Pids.Clear();
        return had;
    }

    // ---------------- accounts ----------------
    public static string AccountVariable(string agent) =>
        agent == "claude" ? "CLAUDE_CONFIG_DIR"
        : agent == "codex" ? "CODEX_HOME"
        : null;

    // "~/x" is the home folder's x; anything that is not a full path on this computer gives null
    public static string AccountFolder(string typed, string home)
    {
        string dir = (typed ?? "").Trim();
        if (dir.StartsWith("~/") || dir.StartsWith("~\\"))
            dir = Path.Combine(home, dir.Substring(2));
        return SafePath.IsLocalDrivePath(dir) ? Os.NoEnd(dir) : null;
    }

    // why a session with this account is not started, or null
    public static string AccountProblem(string agent, string dir)
    {
        if (AccountVariable(agent) == null || !SafePath.IsLocalDrivePath(dir))
            return "The account folder must be a full folder path on this computer, so this session was not started.";
        return Directory.Exists(dir)
            ? null
            : "The account folder "
                + dir
                + " is not there, so this session was not started. Chilli never uses another account instead. Make or bring back the folder, then start it again.";
    }

    // why a Mac shell cannot be trusted to set the variable, or null. In another shell "export" may fail and the agent
    // would start with the usual account.
    public static string ShellProblem(string shell) =>
        Path.GetFileName(shell) is "zsh" or "bash" or "fish" or "sh"
            ? null
            : "An account folder needs zsh, bash, fish or sh as the shell, so this session was not started. Change the shell in Settings.";

    // the line for the shell that selects the account; dir has passed AccountProblem
    public static string AccountLine(string agent, string dir, bool posix, bool fish)
    {
        string name = AccountVariable(agent);
        if (name == null || dir == null)
            return "";
        if (posix)
            return fish ? "set -gx " + name + " " + Os.ShQuote(dir) + "; " : "export " + name + "=" + Os.ShQuote(dir) + "; ";
        var q = new StringBuilder();
        foreach (char c in dir)
        {
            q.Append(c);
            if (c == '\'' || c >= '\u2018' && c <= '\u201B') // PowerShell ends a text at each of these
                q.Append(c);
        }
        return "$env:" + name + "='" + q + "'; ";
    }
}
