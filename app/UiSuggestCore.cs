using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

// A session suggests a launcher or a watcher; only the user's click in the window adds or starts it (web/suggest.js).
//   suggest-launcher {name, kind, cwd?, command?, options?, message?, group?, account?}
//   suggest-watcher  {name, goal, done?, dont?, rules?, escalate?, report?, cadence?, extra?, tasks?, folders?, template?}
// Both need the control switch and a caller that may use `new`; a watcher may use neither.
static class UiSuggest
{
    public const string Launcher = "suggest-launcher",
        WatcherForm = "suggest-watcher";
    public const int PerWindow = 3,
        WindowMinutes = 10;
    public const int MaxName = 120,
        MaxWatcherName = 60,
        MaxCommand = 2000,
        MaxMessage = 4096,
        MaxPath = 1024,
        MaxField = 2000,
        MaxTasks = 4000,
        MaxBrief = 8000,
        MaxTaskLines = 200,
        MaxTaskTitle = 300,
        MaxTaskCheck = 500,
        MaxFolders = 8,
        Templates = 3;

    // the keys of FIELDS in web/watcher-brief.js
    public static readonly string[] BriefKeys = { "goal", "done", "dont", "rules", "escalate", "report", "cadence", "extra" };

    // what only the user sets, in the watcher form
    static readonly string[] UserOnly =
    {
        "autonomy",
        "scope",
        "sessions",
        "unticked",
        "allow",
        "hours",
        "maxOps",
        "quiet",
        "dry",
        "workers",
        "share",
        "ack",
    };

    public static bool Is(string op)
    {
        return op == Launcher || op == WatcherForm;
    }

    // Returns null when the request is valid, else what is wrong. Only checked values go into a.
    public static string Validate(string op, JsonElement r, JsonObject a, ref string extra)
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { "op", "from", "name" };
        known.UnionWith(
            op == Launcher
                ? new[] { "kind", "cwd", "command", "options", "message", "group", "account" }
                : BriefKeys.Concat(new[] { "tasks", "folders", "template" })
        );
        foreach (var p in r.EnumerateObject())
            if (!known.Contains(p.Name))
                return op == WatcherForm && UserOnly.Contains(p.Name)
                    ? "\"" + p.Name + "\" cannot be suggested: only the user sets it, in the watcher form"
                    : "unknown field \"" + TextClean.Clean(p.Name, 40) + "\"";
        return op == Launcher ? CheckLauncher(r, a, ref extra) : CheckWatcher(r, a, ref extra);
    }

    // The allow-list of parseLauncherOptions (web/launcher-opts.js): the two launcher options apart, the rest as for any session.
    static string OptionsProblem(string options)
    {
        if (!ClaudeArgs.ParseLauncherOptions(options, out bool skip, out List<string> dirs, out string why))
            return why;
        if (skip)
            return "a suggestion cannot skip permission questions: only the user adds that, in Settings > Launchers";
        foreach (string dir in dirs)
        {
            why = ClaudeArgs.DirProblem(dir);
            if (why != null)
                return why;
        }
        string rest = Regex.Replace(options, "(?<=^|\\s)--add-dir\\s+(\"[^\"]*\"|[^\\s\"]+)", " ").Replace('\t', ' ');
        return rest.Any(ClaudeArgs.IsQuote) || !ClaudeArgs.Ok(rest)
            ? "\"options\" allows only --model, --permission-mode, --resume, --continue and --add-dir"
            : null;
    }

    // Null when the field is absent or fine. value is "" when absent.
    static string Text(JsonElement r, string key, int max, bool lines, out string value)
    {
        value = "";
        if (!r.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null)
            return null;
        if (v.ValueKind != JsonValueKind.String)
            return "\"" + key + "\" must be text";
        string s = v.GetString();
        if (s.Length > max)
            return "\"" + key + "\" is longer than " + max + " characters";
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (lines && (c == '\n' || c == '\t'))
                continue;
            if (char.IsControl(c) || c == '\u2028' || c == '\u2029')
                return "\"" + key + "\" contains a control character" + (lines ? "" : " or a line break");
            if (Hidden(s, i))
                return "\"" + key + "\" contains invisible or bidi characters";
            if (char.IsSurrogate(c))
            {
                if (!char.IsHighSurrogate(c) || i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))
                    return "\"" + key + "\" contains a broken character";
                i++;
            }
        }
        value = s.Trim();
        return null;
    }

    // What the user would confirm without seeing it: also the "tag" characters and the blank letters.
    static bool Hidden(string s, int at)
    {
        return TextClean.IsInvisible(s[at]) || TextClean.IsTag(s, at) || "\u00AD\u115F\u1160\u180E\u3164\uFFA0".IndexOf(s[at]) >= 0;
    }

    // what lets an agent run without asking, as far as a command line shows it
    static readonly string[] SkipWords = { "dangerously", "bypasspermissions", "bypass-permissions", "--yolo" };

    static string CheckLauncher(JsonElement r, JsonObject a, ref string extra)
    {
        string name,
            kind,
            cwd = "",
            command = "",
            options = "",
            message = "",
            group = "",
            account = "";
        string why =
            Text(r, "name", MaxName, false, out name)
            ?? Text(r, "kind", 20, false, out kind)
            ?? Text(r, "cwd", MaxPath, false, out cwd)
            ?? Text(r, "command", MaxCommand, false, out command)
            ?? Text(r, "options", MaxCommand, false, out options)
            ?? Text(r, "message", MaxMessage, true, out message)
            ?? Text(r, "group", UiAgentCore.MaxGroup, false, out group)
            ?? Text(r, "account", MaxPath, false, out account);
        if (why != null)
            return why;
        kind = r.TryGetProperty("kind", out var kv) && kv.ValueKind == JsonValueKind.String ? kv.GetString() : "";
        if (name.Length == 0)
            return "\"name\" is empty";
        if (kind != "claude" && kind != "shell" && kind != "command")
            return "\"kind\" must be claude, shell or command";
        if (kind == "command" && command.Length == 0)
            return "a \"command\" launcher needs \"command\"";
        if (kind != "command" && command.Length > 0)
            return "\"command\" is only for kind command";
        if (kind != "claude" && (options.Length > 0 || message.Length > 0))
            return "\"options\" and \"message\" are only for kind claude";
        if (SkipWords.Any(x => (command + " " + options).Contains(x, StringComparison.OrdinalIgnoreCase)))
            return "a suggestion cannot skip permission questions: only the user adds that, in Settings > Launchers";
        why = options.Length > 0 ? OptionsProblem(options) : null;
        if (why != null)
            return why;
        bool folderMissing = false,
            accountMissing = false;
        if (cwd.Length > 0)
        {
            // the window expands "~/" for a session only on a Mac
            bool home = cwd == "~" || (Os.Mac && cwd.StartsWith("~/", StringComparison.Ordinal));
            why = Folder("cwd", cwd, home, out folderMissing);
            if (why != null)
                return why;
        }
        if (account.Length > 0)
        {
            // the same agents as accountAgent in web/launchers.js
            if (kind == "shell" || (kind == "command" && !Regex.IsMatch(command, @"^(claude|codex)(\s|$)")))
                return "\"account\" is only for a launcher that starts claude or codex";
            bool home = account.StartsWith("~/", StringComparison.Ordinal) || account.StartsWith("~\\", StringComparison.Ordinal);
            why = Folder("account", account, home, out accountMissing);
            if (why != null)
                return why;
        }
        a["name"] = name;
        a["kind"] = kind;
        a["folder"] = cwd;
        a["cmd"] = kind == "command" ? command : options;
        a["prompt"] = message;
        a["group"] = group;
        a["account"] = account;
        a["folderMissing"] = folderMissing;
        a["accountMissing"] = accountMissing;
        extra += " kind=" + kind;
        return null;
    }

    // A full local folder, or one below the home folder when home is true. A folder that is not there is reported, not made.
    static string Folder(string key, string path, bool home, out bool missing)
    {
        missing = false;
        if (path.Split('/', '\\').Any(part => part == ".."))
            return "\"" + key + "\" cannot contain .. parts";
        string full = path;
        if (home)
            full = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path.Substring(1).Replace('\\', Os.Sep);
        else if (!SafePath.IsLocalDrivePath(path))
            return "\"" + key + "\" must be a full folder path on a local drive, or start with ~/";
        // on a Mac a folder that is not there has no drive to ask about
        if ((!Os.Mac || Directory.Exists(full)) && !UiAgentCore.FixedDrive(full))
            return "\"" + key + "\" must be on a fixed local disk (not a network, removable or virtual drive)";
        missing = !Directory.Exists(full);
        return null;
    }

    static string CheckWatcher(JsonElement r, JsonObject a, ref string extra)
    {
        string why = Text(r, "name", MaxWatcherName, false, out string name);
        if (why != null)
            return why;
        if (name.Length == 0)
            return "\"name\" is empty";
        int total = 0;
        var texts = new JsonObject();
        foreach (string key in BriefKeys)
        {
            why = Text(r, key, MaxField, true, out string s);
            if (why != null)
                return why;
            total += s.Length;
            if (s.Length > 0)
                texts[key] = s;
        }
        if (!texts.ContainsKey("goal"))
            return "\"goal\" is empty";
        why = Text(r, "tasks", MaxTasks, true, out string tasks);
        if (why != null)
            return why;
        if (total + tasks.Length > MaxBrief)
            return "the texts together are longer than " + MaxBrief + " characters";
        var lines = tasks.Split('\n').Where(x => x.Trim().Length > 0).ToList();
        foreach (string line in lines)
        {
            int bar = line.IndexOf('|');
            string title = (bar < 0 ? line : line.Substring(0, bar)).Trim(),
                check = bar < 0 ? "" : line.Substring(bar + 1).Trim();
            if (lines.Count > MaxTaskLines || title.Length == 0 || title.Length > MaxTaskTitle || check.Length > MaxTaskCheck)
                return "\"tasks\": at most 200 lines \"task | done when\", a task up to 300 characters and its check up to 500";
        }
        var folders = new JsonArray();
        if (r.TryGetProperty("folders", out var fl) && fl.ValueKind != JsonValueKind.Null)
        {
            if (fl.ValueKind != JsonValueKind.Array || fl.GetArrayLength() > MaxFolders)
                return "\"folders\" must be a list of at most " + MaxFolders + " folders";
            foreach (var x in fl.EnumerateArray())
            {
                string p = x.ValueKind == JsonValueKind.String ? x.GetString() : null;
                if (
                    p == null
                    || p.Length > MaxPath
                    || p.Where((c, i) => char.IsControl(c) || Hidden(p, i)).Any()
                    || !SafePath.IsLocalDrivePath(p)
                    || !UiAgentCore.FixedDrive(p)
                    || !Directory.Exists(p)
                )
                    return "each folder must be an existing folder on a fixed local disk, as a full path";
                // the user confirms where the folder really leads, not the name of a link to it
#if MAC
                string real = MacNative.Final(Path.GetFullPath(p), out _);
#else
                string real = Path.GetFullPath(p);
                if (!UiAgentCore.NoLinkBelow(real, Path.GetPathRoot(real)))
                    real = null;
#endif
                if (string.IsNullOrEmpty(real))
                    return "a folder that is reached through a link cannot be suggested: give the folder itself";
                folders.Add(real);
            }
        }
        if (r.TryGetProperty("template", out var tv) && tv.ValueKind != JsonValueKind.Null)
        {
            if (tv.ValueKind != JsonValueKind.Number || !tv.TryGetInt32(out int n) || n < 1 || n > Templates)
                return "\"template\" must be 1 to " + Templates;
            a["template"] = n;
        }
        a["name"] = name;
        a["texts"] = texts;
        a["tasks"] = tasks;
        a["folders"] = folders;
        extra += " folders=" + folders.Count;
        return null;
    }
}

sealed partial class UiAgentServer
{
    readonly RateLimiter suggestions = new RateLimiter(UiSuggest.PerWindow, TimeSpan.FromMinutes(UiSuggest.WindowMinutes));
    readonly SemaphoreSlim suggestOne = new SemaphoreSlim(1);

    // Only a suggestion that the window showed counts. The page refuses while something else is open, so one is on screen at most.
    string Suggest(string op, JsonObject a, int caller, DateTime now)
    {
        if (!suggestOne.Wait(0))
            return UiAgentCore.Fail("window_busy", "another suggestion is on its way to the window");
        try
        {
            if (suggestions.Full(now))
                return UiAgentCore.Fail(
                    "rate_limited",
                    "at most " + UiSuggest.PerWindow + " suggestions in " + UiSuggest.WindowMinutes + " minutes"
                );
            a["by"] = caller;
            a["deadline"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + UiAgentCore.PageMs - 300;
            string reply = h.Page(op, a);
            if (reply == null)
                return Busy();
            string res = Pass(reply);
            if (res.StartsWith("{\"ok\":true", StringComparison.Ordinal))
                suggestions.Take(now);
            return res;
        }
        finally
        {
            suggestOne.Release();
        }
    }
}
