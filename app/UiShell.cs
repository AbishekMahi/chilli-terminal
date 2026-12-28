using System;
using System.IO;

// The command line of a session on Windows. Mac: app-mac/UiMac.cs.
partial class MainForm
{
    const string PromptHook = WinShell.PromptHook;

    // what could end the command line of a shell that is not PowerShell
    static readonly char[] UnsafeInCmd = { '"', '&', '|', '<', '>', '^', '%', '`', '$', ';', '\r', '\n' };

    string ResolveShell()
    {
        return WinShell.Find(CfgStr("shell", "auto"));
    }

    // chilli-cli is found in every session, behind everything the user's own PATH has. An installed Chilli has a small one in a
    // place that updates keep (tools/cli-start); otherwise it lies next to this program.
    static string CliPath()
    {
        string dir = AppContext.BaseDirectory.TrimEnd('\\'),
            root = Path.GetFullPath(Path.Combine(dir, "..", "..", ".."));
        if (File.Exists(Path.Combine(root, "current.txt")) && File.Exists(Path.Combine(root, "cli", "chilli-cli.exe")))
            dir = Path.Combine(root, "cli");
        return File.Exists(Path.Combine(dir, "chilli-cli.exe")) ? "$env:PATH=$env:PATH+';" + dir.Replace("'", "''") + "'; " : "";
    }

    // custom = a whole command line of the user's own. envId = the session number the programs in it can read (0 = none).
    // sid = the id of the Claude session when it is known.
    string BuildCommand(string kind, string custom, string extraArgs, out string sid, string launchExtras = "", int envId = 0)
    {
        sid = null;
        if (!string.IsNullOrEmpty(custom))
            return SessionEnv.WrapCustom(custom, envId, FreshPathPrefix());
        string shell = ShellFor(envId);
        bool powerShell = WinShell.IsPowerShell(shell),
            cmd = WinShell.IsCmd(shell);
        string claude = kind == "claude" ? ClaudeCommand(extraArgs, launchExtras, powerShell, cmd, envId, out sid) : null;
        if (powerShell)
        {
            string script =
                (envId > 0 ? SessionEnv.PowerShell(envId) + CliPath() : "")
                + StartPrefix(kind, claude)
                + LocalVariables(envId)
                + PromptHook
                + PromptStyle.PowerShell(PromptStyle.Chosen(CfgStr("prompt.style", null)), PromptStyle.ScriptFile(Profile.LocalDir))
                + (claude != null ? "; " + AgentStart.GuardPs(claude) : "");
            if (uiOn && envId > 0)
                script = AgentHint.WithPowerShell(script, NoteFile()); // last, so a claude typed later knows where it runs too
            return WinShell.PowerShell(shell, script);
        }
        string start = "\"" + shell + "\"";
        if (!cmd)
            return start + (claude != null ? " -c \"" + claude + "\"" : "");
        if (envId > 0)
            return start
                + " /k "
                + SessionEnv.Cmd(envId)
                + (claude != null ? "&& " + CmdStartPrefix(claude) + AgentStart.GuardCmd(claude) : "");
        return start + (claude != null ? " /k " + AgentStart.GuardCmd(claude) : "");
    }

    string ClaudeCommand(string extraArgs, string launchExtras, bool powerShell, bool cmd, int id, out string sid)
    {
        string claude = CfgStr("claude.command", "claude") + ClaudeOptions(id);
        if (!string.IsNullOrEmpty(extraArgs))
        {
            string allowed = ClaudeArgs.Rebuild(extraArgs);
            if (allowed == null)
                PostToast("Claude options refused (not on the allow-list); the session started without them");
            else if (powerShell || allowed.IndexOfAny(UnsafeInCmd) < 0) // their quoting is made for PowerShell
                claude += " " + allowed;
        }
        if (powerShell && !string.IsNullOrEmpty(launchExtras))
            claude += launchExtras;
        claude = WithSessionId(claude, out sid);
        if (claude.IndexOf("--settings", StringComparison.Ordinal) < 0)
        {
            string file = EnsureClaudeSettings(id, powerShell); // only PowerShell sessions get chilli-cli into their PATH
            if (file != null)
                claude += " --settings \"" + file + "\"";
        }
        if (uiOn && (powerShell || cmd))
            claude += AgentHint.Args(claude, x => powerShell ? "'" + x + "'" : "\"" + x + "\"");
        return claude;
    }
}
