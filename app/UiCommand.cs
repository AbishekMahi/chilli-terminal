using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Starting a session: its folder, its first message, the options of a launcher and the settings file for Claude Code.
// The command line itself is made by BuildCommand (UiShell.cs, app-mac/UiMac.cs).
partial class MainForm
{
    const long MaxStartLogBytes = 256 * 1024;

    static string Home
    {
        get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }
    }

    readonly SessionKeys keys = new SessionKeys(Profile.LocalDir);

    void NewSession(JsonElement r)
    {
        if (client == null)
            return;
        int id = Int(r, "id");
        if (LocalHold(r, id))
            return;
        // The start folder limits which splits an agent may open. A session that is started again keeps the folder recorded at
        // its first start, never the one its terminal reported; without a record it stays unknown, and such splits are refused.
        bool restart = IsTrue(r, "restart");
        string stored = UiStoredStart(id),
            cwd = StartDir(restart && stored != null ? stored : Str(r, "cwd"));
        if (!AccountReady(r, id))
            return;
        if (!SchedStillAllowed(r, id, cwd))
            return;
        if (StartAgentMissing(r, id, cwd))
            return;
        if (!restart)
            SchedSessionGone(id);
        if (!restart)
            UiSessionStarted(id, cwd);
        else if (stored != null)
            UiSessionRestarted(id, cwd);
        string args = Str(r, "args"),
            firstMessage = null;
        if (Str(r, "kind") == "claude" && Str(r, "cmd").Length == 0 && args.Length > 0)
            firstMessage = TakeFirstMessage(ref args);
        string extras = LauncherExtrasFor(r, id, out bool skip, out List<string> dirs),
            sid = null;
        string command = AgentCommand(r, id) ?? BuildCommand(Str(r, "kind"), Str(r, "cmd"), args, out sid, extras, id);
        HandedCommand(r, id, ref command);
        if (sid != null)
            SetSid(id, sid);
        if (!Os.Mac)
            try
            {
                command = ProgPath.CommandLine(command);
            }
            catch { } // not found: the session host says so
        client.Send(
            'N',
            id,
            JsonSerializer.Serialize(
                new
                {
                    kind = Str(r, "kind"),
                    cmd = command,
                    key = keys.New(id),
                    cwd,
                    cols = Int(r, "cols", 120),
                    rows = Int(r, "rows", 30),
                    name = Str(r, "name"),
                    skip,
                    dirs,
                }
            )
        );
        string account = AccountOf(id)?.Dir;
        if (extras.Length > 0)
            PostNow(
                new
                {
                    t = "started",
                    id,
                    cwd,
                    skip,
                    dirs,
                    account,
                }
            );
        else
            PostNow(
                new
                {
                    t = "started",
                    id,
                    cwd,
                    account,
                }
            );
        if (firstMessage != null)
            QueueFirstMessage(id, firstMessage);
    }

    // Mac: a file or ssh link that the user said yes to (app-mac/MacDefault.cs)
    partial void HandedCommand(JsonElement r, int id, ref string command);

    // The first message is typed once Claude runs; it never goes on a command line. Returns it, and leaves the options in args.
    string TakeFirstMessage(ref string args)
    {
        bool readable = ClaudeArgs.Split(args, out string options, out string message);
        args = options;
        string problem =
            !readable ? "it is not one quoted text"
            : message == null ? null
            : FirstMessage.Problem(message);
        if (problem == null)
            return message;
        PostToast("The first message was not sent: " + problem);
        return null;
    }

    // the folder a session starts in; anything that is not an existing folder on a local drive means home, and is not touched
    string StartDir(string cwd)
    {
        string dir = string.IsNullOrWhiteSpace(cwd) ? CfgStr("startDir", "~") : cwd;
        if (dir == "~" || dir.Length == 0)
            return Home;
        dir = Os.Mac && dir.StartsWith("~/") ? Path.Combine(Home, dir.Substring(2)) : Environment.ExpandEnvironmentVariables(dir);
        return SafePath.IsLocalDrivePath(dir) && Directory.Exists(dir) ? dir : Home;
    }

    // With an id that is known from the start, the transcript of this tab is known exactly (chat view, context meter).
    static string WithSessionId(string claude, out string sid)
    {
        var resumed = Regex.Match(claude, @"--resume\s+([0-9a-fA-F-]{36})(\s|$)");
        sid = resumed.Success ? resumed.Groups[1].Value : null;
        if (Regex.IsMatch(claude, @"(^|\s)(--session-id|--resume|--continue|-r|-c)(\s|=|$)"))
            return claude;
        sid = Guid.NewGuid().ToString();
        return claude + " --session-id " + sid;
    }

    // The settings file given to Claude Code: the status line that reports context use, which chilli-cli commands need no
    // question, and how long conversations are kept when the user's own settings say nothing. null = nothing to set.
    string EnsureClaudeSettings(int id, bool hasCli = true)
    {
        try
        {
            string script = Path.GetFullPath(Path.Combine(webDir, "..", "chilli-status.js"));
            // a full path: Claude Code would look for a bare "node" in the project folder too
            string node = File.Exists(script) ? ProgPath.Find(Os.Mac ? "node" : "node.exe") : null;
            var allow = hasCli && AgentHint.PathFixed(Environment.GetEnvironmentVariable("PATH"), Os.Mac) ? AgentHint.Allow : new string[0];
            if (allow.Length > 0 && Vault.Read()?.Free == true)
                allow = allow.Append(AgentHint.AllowKeys).ToArray();
            bool keep = !ClaudeKeep.UserDecides(ClaudeFolderOf(id));
            if (node == null && allow.Length == 0 && !keep)
                return null;
            var settings = new Dictionary<string, object> { ["permissions"] = new { allow } };
            if (keep)
                settings["cleanupPeriodDays"] = ClaudeKeep.ChilliDays;
            if (node != null)
                settings["statusLine"] = new
                {
                    type = "command",
                    command = Os.Mac ? Os.ShQuote(node) + " " + Os.ShQuote(script) : "\"" + node + "\" \"" + script + "\"",
                };
            // two names: a running session reads its file again when it changes
            string file = Path.Combine(CfgDir, keep ? "claude-settings.json" : "claude-settings-own.json");
            File.WriteAllText(file, JsonSerializer.Serialize(settings), new UTF8Encoding(false));
            return file;
        }
        catch
        {
            return null;
        }
    }

    // ---------------- options that only the user's own launchers may give ----------------
    // --dangerously-skip-permissions and --add-dir come in "lopts" {name, folder, opts, seal}, which the page only sends for a
    // launcher. They are read from "opts", the exact text the seal covers; the folder must be the one this session starts in,
    // and skipping permissions needs a seal made on this account for exactly this launcher (LauncherSeal).
    // Refused = the session starts with neither option. Both cases write a line to the audit file.
    string LauncherExtrasFor(JsonElement r, int id, out bool skip, out List<string> dirs)
    {
        skip = false;
        dirs = new List<string>();
        if (
            Str(r, "kind") != "claude"
            || Str(r, "cmd").Length > 0
            || !r.TryGetProperty("lopts", out var launcher)
            || launcher.ValueKind != JsonValueKind.Object
        )
            return "";
        string name = Str(launcher, "name"),
            options = Str(launcher, "opts");
        string why;
        if (ClaudeArgs.ParseLauncherOptions(options, out bool wantSkip, out List<string> wantDirs, out why))
        {
            if (!wantSkip && wantDirs.Count == 0)
                return "";
            string extras = CheckLauncher(launcher, Str(r, "cwd"), wantSkip, wantDirs, out why);
            if (extras != null)
            {
                skip = wantSkip;
                foreach (string dir in wantDirs)
                {
                    string clean = ClaudeArgs.TrimDir(dir);
                    if (!dirs.Exists(d => string.Equals(d, clean, StringComparison.OrdinalIgnoreCase)))
                        dirs.Add(clean);
                }
                LaunchAudit(ClaudeArgs.AuditLine(name, skip, dirs, "started session " + id));
                return extras;
            }
        }
        LaunchAudit(ClaudeArgs.AuditLine(name, wantSkip, wantDirs, "refused: " + why));
        PostToast("Launcher options refused: " + why + ". The session started without --dangerously-skip-permissions and --add-dir.");
        return "";
    }

    // the text to add to the command line, or null and why not
    string CheckLauncher(JsonElement launcher, string cwd, bool skip, List<string> dirs, out string why)
    {
        string folder = Str(launcher, "folder"),
            seal = Str(launcher, "seal");
        if (folder.Trim() != cwd.Trim())
        {
            why = "the launcher's folder does not match";
            return null;
        }
        bool sealOk = !skip || LauncherSeal.Check(seal, Str(launcher, "name"), "claude", folder, Str(launcher, "opts"));
        if (!sealOk)
        {
            why =
                seal.Length == 0
                    ? "--dangerously-skip-permissions needs \"I understand\" ticked in Settings > Launchers"
                    : "This launcher changed: tick I understand again";
            return null;
        }
        string shell = Path.GetFileName(ResolveShell()).ToLowerInvariant();
        bool quotable = Os.Mac || shell == "powershell.exe" || shell == "pwsh.exe";
        return ClaudeArgs.LauncherExtras(ClaudeArgs.Source.Launcher, skip, sealOk, dirs, quotable, null, out why);
    }

    static readonly object launchAuditLock = new object();

    // logs\launcher-audit.log: name of the launcher, names of the options, folders and the result; never a prompt
    static void LaunchAudit(string line)
    {
        try
        {
            string dir = Path.Combine(Profile.LocalDir, "logs"),
                file = Path.Combine(dir, "launcher-audit.log");
            Directory.CreateDirectory(dir);
            lock (launchAuditLock)
            {
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxStartLogBytes)
                    File.Move(file, file + ".1", true);
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") + " " + line + "\r\n");
            }
        }
        catch { }
    }

    // the user ticked "I understand" in Settings > Launchers: the page gets a seal for exactly this launcher
    void LauncherSealReq(JsonElement r)
    {
        string name = Str(r, "name"),
            options = Str(r, "opts"),
            seal = null;
        if (Str(r, "kind") == "claude" && ClaudeArgs.ParseLauncherOptions(options, out bool skip, out _, out _) && skip)
        {
            seal = LauncherSeal.Make(name, "claude", Str(r, "folder"), options);
            LaunchAudit(ClaudeArgs.AuditLine(name, true, new List<string>(), seal != null ? "acknowledged (seal made)" : "seal failed"));
        }
        PostNow(
            new
            {
                t = "lseal",
                rid = Int(r, "rid"),
                seal,
            }
        );
    }
}
