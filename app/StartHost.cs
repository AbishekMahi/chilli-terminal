using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

// Window side of the start page (web/start.js): the "not installed" card, starting Codex, OpenCode or a typed command, and the
// "Finish update" question while the session host is still the previous version. Finding agents and the command texts are in
// app/AgentStart.cs.
partial class MainForm
{
    const int MaxRecentFolders = 20;

    static string Str(JsonElement r, string name)
    {
        return r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    }

    // The program behind "claude" in the config, or null: a full path or "node script.js" is the user's own and not looked up
    string ClaudeName()
    {
        string c = CfgStr("claude.command", "claude").Trim();
        return AgentStart.IsBareName(c) ? c : null;
    }

    void OnStart(JsonElement r)
    {
        switch (Str(r, "op"))
        {
            case "scan":
            {
                // which agents are here now, and which of the remembered folders still exist
                var folders = new List<string>();
                if (r.TryGetProperty("folders", out var fl) && fl.ValueKind == JsonValueKind.Array)
                    foreach (var x in fl.EnumerateArray())
                        if (x.ValueKind == JsonValueKind.String && folders.Count < MaxRecentFolders)
                            folders.Add(x.GetString());
                string claude = ClaudeName();
                Task.Run(() =>
                {
                    var dirs = AgentStart.FreshDirs();
                    var agents = AgentStart
                        .Known.Select(a => new
                        {
                            id = a.Id,
                            name = a.Name,
                            found = a.Id == "claude" && claude == null || AgentStart.Find(a.Id == "claude" ? claude : a.Exe, dirs) != null,
                        })
                        .ToList();
                    PostLater(
                        new
                        {
                            t = "startInfo",
                            agents,
                            npm = AgentStart.Find("npm", dirs) != null,
                            folders = folders.Where(FolderOk).ToArray(),
                            version = AppVersion,
                        }
                    );
                });
                break;
            }
            case "folder": // a typed folder: does it exist?
            {
                string typed = CleanFolder(Str(r, "path"));
                PostLater(
                    new
                    {
                        t = "startFolder",
                        path = typed,
                        ok = FolderOk(typed),
                        go = Str(r, "go"),
                    }
                );
                break;
            }
            case "pick":
                using (
                    var dlg = new FolderBrowserDialog
                    {
                        Description = "Choose the folder to work in",
                        UseDescriptionForTitle = true,
                        ShowNewFolderButton = true,
                    }
                )
                {
                    string at = CleanFolder(Str(r, "path"));
                    if (FolderOk(at))
                        dlg.SelectedPath = at;
                    bool ok = AskDialog(dlg) == DialogResult.OK;
                    string p = ok ? dlg.SelectedPath : "";
                    PostLater(
                        new
                        {
                            t = "startFolder",
                            path = p,
                            ok = ok && FolderOk(p),
                            go = Str(r, "go"),
                            cancelled = !ok,
                        }
                    );
                    break;
                }
            case "account": // a folder for another account of an agent; one that is there already is used again
            {
                string made = NewAccountFolder(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Str(r, "agent"),
                    Str(r, "name")
                );
                PostLater(
                    new
                    {
                        t = "startFolder",
                        path = made ?? "",
                        ok = made != null,
                        go = Str(r, "go"),
                    }
                );
                break;
            }
            case "hostRestart": // only from the question in the page: ends every session, then the page starts them again
                client?.Send('Q', 0, "");
                break;
        }
    }

    // ".claude-work" in the home folder, or null. Only the user can read what the agent keeps in it.
    internal static string NewAccountFolder(string home, string agent, string name)
    {
        if (agent is not ("claude" or "codex") || !Regex.IsMatch(name ?? "", @"^[a-z0-9][a-z0-9-]{0,29}\z") || !FolderOk(home))
            return null;
        string path = Path.Combine(home, "." + agent + "-" + name);
        try
        {
            var there = new DirectoryInfo(path);
            if (there.Exists)
                return there.LinkTarget == null ? path : null;
            if (Os.Mac)
#pragma warning disable CA1416 // not on Windows
                Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
#pragma warning restore CA1416
            else
                Directory.CreateDirectory(path); // the home folder of Windows is private already
            return path;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return null;
        }
    }

    static string CleanFolder(string p)
    {
        p = (p ?? "").Trim().Trim('"');
        if (!Os.Mac)
            p = p.Replace('/', '\\');
        else if (p.StartsWith("~/"))
            p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), p.Substring(2));
        return p == "~" ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : p;
    }

    static bool FolderOk(string p)
    {
        try
        {
            return SafePath.IsLocalDrivePath(p) && Directory.Exists(p);
        }
        catch
        {
            return false;
        }
    }

    // true = the agent this session asks for is not on this computer: the page shows the card, no process is started.
    // "force" (the card's "Start it anyway") skips the check: a PowerShell profile may define the name as a function.
    bool StartAgentMissing(JsonElement r, int id, string cwd)
    {
        if (r.TryGetProperty("force", out var f) && f.ValueKind == JsonValueKind.True)
            return false;
        string agent = LocalFor(id)?.Agent ?? Str(r, "agent"),
            exe;
        if (agent.Length == 0)
        {
            if (Str(r, "kind") != "claude" || Str(r, "cmd").Length > 0)
                return false;
            agent = "claude";
        }
        if (agent == "claude")
            exe = ClaudeName();
        else
            exe = AgentStart.ById(agent)?.Exe;
        if (exe == null || AgentStart.Find(exe, AgentStart.FreshDirs()) != null)
            return false;
        Post(
            JsonSerializer.Serialize(
                new
                {
                    t = "agentMissing",
                    id,
                    agent,
                    cwd,
                }
            )
        );
        return true;
    }

    // OpenCode takes a note only from a file. The same text for everybody; nothing of the user is in it.
    static string noteFile;

    static string NoteFile()
    {
        if (noteFile != null)
            return noteFile;
        string file = Path.Combine(Profile.LocalDir, "agent-note.md");
        try
        {
            if (!File.Exists(file) || File.ReadAllText(file) != AgentHint.Text)
                File.WriteAllText(file, AgentHint.Text);
            return noteFile = file;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return ""; // OpenCode starts without the note
        }
    }

#if !MAC
    // Codex, OpenCode ("agent") or a command typed on the start page ("typed"), in PowerShell like a "command" launcher.
    // null = not one of these (Claude and plain shells go through BuildCommand).
    string AgentCommand(JsonElement r, int id)
    {
        var local = LocalFor(id);
        if (local != null && local.Agent == "claude")
            return null;
        var agent = AgentStart.ById(Str(r, "agent"));
        if (local != null)
            agent = AgentStart.ById(local.Agent);
        string program = CodexResumeOf(r, id) ?? (agent != null && agent.Id != "claude" ? agent.Exe : null),
            typed = Str(r, "typed").Trim();
        if (program == null && typed.Length == 0)
            return null;
        string note = uiOn && id > 0 && local == null ? AgentHint.WithPowerShell(CliPath(), NoteFile()) : "";
        string script =
            (id > 0 ? SessionEnv.PowerShell(id) : "")
            + StartPrefix("claude", agent != null ? agent.Exe : program ?? typed)
            + LocalVariables(id)
            + PromptHook
            + PromptStyle.PowerShell(PromptStyle.Chosen(CfgStr("prompt.style", null)), PromptStyle.ScriptFile(Profile.LocalDir))
            + "; "
            + (note.Length > 0 ? note + "; " : "")
            + AgentStart.GuardPs(local != null ? LocalModels.PowerShellCommand(local) : program ?? AgentStart.TypedCommand(typed));
        return PowerShellCommandLine(script);
    }

    // the user's shell if it is a PowerShell, else the one of Windows
    string PowerShellPath()
    {
        string shell = ResolveShell(),
            name = Path.GetFileName(shell).ToLowerInvariant();
        return name == "powershell.exe" || name == "pwsh.exe"
            ? shell
            : Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    }

    string PowerShellCommandLine(string script)
    {
        return "\"" + PowerShellPath() + "\" -NoLogo -NoExit -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }

    // in front of every PowerShell session: the PATH as it is now (the session host may be older than an installed program),
    // and for an agent the .cmd file instead of a .ps1 that Windows may refuse
    static string FreshPathPrefix()
    {
        return AgentStart.PathPrefix(AgentStart.FreshDirs(), AgentStart.TestPath);
    }

    static string StartPrefix(string kind, string command)
    {
        var dirs = AgentStart.FreshDirs();
        string p = AgentStart.PathPrefix(dirs, AgentStart.TestPath);
        if (kind != "claude")
            return p;
        string name = AgentStart.FirstWord(command, out string rest);
        return name == null ? p : p + AgentStart.AliasPrefix(name, AgentStart.Find(name, dirs), rest);
    }

    static string CmdStartPrefix(string command)
    {
        var dirs = AgentStart.FreshDirs();
        string name = AgentStart.FirstWord(command, out _),
            file = name == null ? null : AgentStart.Find(name, dirs);
        if (file == null)
            return "";
        return AgentStart.CmdPathPrefix(
            new[] { Path.GetDirectoryName(file), Path.GetDirectoryName(AgentStart.Find("node", dirs) ?? "") }.Where(d =>
                !string.IsNullOrEmpty(d)
            )
        );
    }
#endif

    // ---------------- finish update ----------------
    static string VersionOf(string file)
    {
#if MAC
        // a session host runs from a copy that is named after its version; any other file counts as this version
        if (MacHostCopy.VersionOf(file) is string copy)
            return copy;
#endif
        if (Os.Mac)
            return typeof(MainForm).Assembly.GetName().Version.ToString(3);
        try
        {
            string v = FileVersionInfo.GetVersionInfo(file).ProductVersion ?? "";
            int i = v.IndexOf('+');
            return i >= 0 ? v.Substring(0, i) : v;
        }
        catch
        {
            return "";
        }
    }

    static readonly string AppVersion = VersionOf(Application.ExecutablePath);

    // the page shows "Finish update" when the background part (session host) is another version than this window
    void PostHostInfo(DaemonClient c)
    {
        string hv = c.HostImage == null ? "" : VersionOf(c.HostImage);
        Post(
            JsonSerializer.Serialize(
                new
                {
                    t = "hostInfo",
                    version = AppVersion,
                    host = hv,
                    differs = hv.Length > 0 && AppVersion.Length > 0 && hv != AppVersion,
                }
            )
        );
    }
}
