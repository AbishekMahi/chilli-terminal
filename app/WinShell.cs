using System;
using System.IO;
using System.Text;

// Which shell a session gets on Windows, and how PowerShell is started. Used by the window and by the session host (chilli-cli
// new). Mac: app-mac/MacShell.cs.
static class WinShell
{
    // PowerShell reports its folder to the terminal (OSC 9;9), so a tab can be named after it and relative paths can be opened
    public const string PromptHook =
        "$global:__orig=$function:prompt; function global:prompt { $e=[char]27; \"$e]9;9;$($PWD.ProviderPath)$([char]7)\" + (& $global:__orig) }";

    // setting = the "shell" setting. "auto" or empty: PowerShell 7 if it is installed, else Windows PowerShell
    public static string Find(string setting)
    {
        if (!string.IsNullOrWhiteSpace(setting) && setting != "auto")
        {
            setting = Environment.ExpandEnvironmentVariables(setting);
            return ProgPath.Any(setting) ?? setting;
        }
        string found = ProgPath.Find("pwsh.exe");
        if (found != null)
            return found;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (string root in new[] { Path.Combine(local, "Programs"), programs })
        {
            string exe = Path.Combine(root, "PowerShell", "7", "pwsh.exe");
            if (File.Exists(exe))
                return exe;
        }
        return Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    }

    public static bool IsPowerShell(string shell)
    {
        string name = Path.GetFileName(shell).ToLowerInvariant();
        return name == "powershell.exe" || name == "pwsh.exe";
    }

    public static bool IsCmd(string shell)
    {
        return Path.GetFileName(shell).Equals("cmd.exe", StringComparison.OrdinalIgnoreCase);
    }

    // the script goes in as Base64, so no quote in it can end the command line
    public static string PowerShell(string shell, string script)
    {
        return "\"" + shell + "\" -NoLogo -NoExit -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }
}
