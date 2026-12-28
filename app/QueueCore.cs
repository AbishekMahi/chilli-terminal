using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// The checks of the task queue that need no window: which coding agent runs in a session, and whether a text may be typed.
static class QueueCore
{
    public const int MaxText = 16000,
        MaxSave = 700 * 1024;
    const int MaxDepth = 8;

    public static bool Known(string agent)
    {
        return agent == "claude" || agent == "codex" || agent == "opencode";
    }

    public static string Kind(string name, Func<string> commandLine)
    {
        string n = (name ?? "").ToLowerInvariant();
        if (n == "claude.exe")
            return "claude";
        if (n == "codex.exe")
            return "codex";
        if (n == "opencode.exe")
            return "opencode";
        if (n != "node.exe" && n != "bun.exe")
            return "";
        string c = commandLine() ?? "";
        if (UiDrive.IsClaudeNode(c))
            return "claude";
        string s = Script(c);
        if (s.Contains("\\@openai\\codex\\") || s.EndsWith("\\codex.js") || Os.Mac && s.EndsWith("\\bin\\codex"))
            return "codex";
        if (s.Contains("\\opencode-ai\\") || s.EndsWith("\\opencode") || s.EndsWith("\\opencode.js"))
            return "opencode";
        return "";
    }

    // The script that a node or bun command line runs (the first argument that is no option), in lower case with backslashes.
    static string Script(string c)
    {
        var m = Regex.Match(c, "^(?:\"[^\"]*\"|\\S+)\\s+(?:--?[\\w=.-]+\\s+)*(?:\"([^\"]+)\"|(\\S+))");
        return m.Success
            ? "\\" + (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Replace('/', '\\').ToLowerInvariant().TrimStart('\\')
            : "";
    }

    // The agent nearest to the shell of a session. "" when there is none, or two different ones side by side: then nothing is
    // typed, because it could be a bare shell.
    public static string AgentOf(int root, IList<UiProcTree.P> all, Func<int, string> commandLine)
    {
        return AgentOf(root, all, commandLine, out _);
    }

    // process = the id of that agent's program; 0 when two of them run side by side, so it cannot be named
    public static string AgentOf(int root, IList<UiProcTree.P> all, Func<int, string> commandLine, out int process)
    {
        process = 0;
        if (root <= 0 || all == null)
            return "";
        var kids = new Dictionary<int, List<UiProcTree.P>>();
        foreach (var p in all)
        {
            if (!kids.TryGetValue(p.Parent, out var l))
                kids[p.Parent] = l = new List<UiProcTree.P>();
            l.Add(p);
        }
        var seen = new HashSet<int> { root };
        var level = new List<int> { root };
        for (int depth = 0; depth < MaxDepth && level.Count > 0; depth++)
        {
            string found = "";
            var next = new List<int>();
            int first = 0,
                count = 0;
            foreach (int id in level)
                if (kids.TryGetValue(id, out var l))
                    foreach (var p in l)
                    {
                        if (!seen.Add(p.Id))
                            continue;
                        next.Add(p.Id);
                        string k = Kind(p.Name, () => commandLine(p.Id));
                        if (k.Length == 0)
                            continue;
                        if (found.Length > 0 && found != k)
                            return "";
                        found = k;
                        first = p.Id;
                        count++;
                    }
            if (found.Length > 0)
            {
                process = count == 1 ? first : 0;
                return found;
            }
            level = next;
        }
        return "";
    }

    // Why a text is refused, or null.
    public static string Problem(string s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return "empty";
        if (s.Length > MaxText)
            return "too long";
        if (s.IndexOf('\r') >= 0)
            return "a line break it does not know";
        string p = FirstMessage.Problem(s);
        if (p != null)
            return p;
        foreach (char c in s)
            if (c == '\u061c' || c == '\u200e' || c == '\u200f' || (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069'))
                return "it contains hidden characters";
        return null;
    }
}
