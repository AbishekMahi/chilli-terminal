using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

// How a session starts on a Mac. A command line is a JSON list, so nothing is ever quoted and split again:
//   ["/bin/zsh","<login>",{"env":{"CHILLI_RUN":"claude --resume ..."}}]
// The first command of a session goes through the shell's own start hook (shell/), so the user's start files (PATH, nvm,
// aliases) have run before it, and the shell stays open when it ends.
static class MacShell
{
    public const string Login = "<login>";
    public static string HookDir = Path.Combine(AppContext.BaseDirectory, "..", "Resources", "shell");

    // "auto" or nothing = the login shell of this user.
    public static string Find(string setting)
    {
        string s = (setting ?? "").Trim();
        if (s.StartsWith("~/"))
            s = Path.Combine(Home, s.Substring(2));
        if (s.Length > 0 && s != "auto")
        {
            string f = Path.IsPathFullyQualified(s) ? s : ProgPath.Any(s);
            if (f != null && File.Exists(f))
                return f;
        }
        string sh = Environment.GetEnvironmentVariable("SHELL");
        return !string.IsNullOrEmpty(sh) && Path.IsPathFullyQualified(sh) && File.Exists(sh) ? sh : "/bin/zsh";
    }

    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static bool Fish(string shell)
    {
        return Path.GetFileName(shell) == "fish";
    }

    // run = shell text for the first command, or null; env = more variables.
    public static string Command(string shell, string run, IDictionary<string, string> env = null)
    {
        var e = env == null ? new Dictionary<string, string>() : new Dictionary<string, string>(env);
        var a = new List<object> { shell };
        string dir = Path.GetFullPath(HookDir),
            name = Path.GetFileName(shell);
        if (!string.IsNullOrEmpty(run))
            e["CHILLI_RUN"] = run;
        if (name == "zsh" && File.Exists(Path.Combine(dir, "zsh", ".zshenv")))
        {
            string z = Environment.GetEnvironmentVariable("ZDOTDIR");
            if (!string.IsNullOrEmpty(z))
                e["CHILLI_ZDOTDIR"] = z;
            e["ZDOTDIR"] = Path.Combine(dir, "zsh");
            a.Add(Login);
        }
        else if (name == "bash" && File.Exists(Path.Combine(dir, "bash.sh")))
        {
            a.Add("--init-file");
            a.Add(Path.Combine(dir, "bash.sh"));
            a.Add("-i");
        }
        else if (name == "fish" && File.Exists(Path.Combine(dir, "chilli.fish")))
        {
            a.Add("-l");
            a.Add("-i");
            a.Add("--init-command");
            a.Add("source " + Os.ShQuote(Path.Combine(dir, "chilli.fish")));
        }
        else if (!string.IsNullOrEmpty(run))
        {
            e.Remove("CHILLI_RUN");
            a.Add("-c");
            a.Add(run + "\nexec " + Os.ShQuote(shell));
        }
        else
            a.Add(Login);
        if (e.Count > 0)
            a.Add(new { env = e });
        return JsonSerializer.Serialize(a);
    }

    // The page and ClaudeArgs write options with PowerShell quotes: '...' with '' for a quote inside. This gives the
    // same words for zsh, bash and fish. Outside the quotes only plain characters may stand; null = refused.
    public static string FromPs(string s)
    {
        if (s == null)
            return null;
        var o = new StringBuilder();
        for (int i = 0; i < s.Length; )
        {
            char c = s[i];
            if (c != '\'')
            {
                if (!(c == ' ' || c < 0x80 && char.IsLetterOrDigit(c) || "._:=/,@+-".IndexOf(c) >= 0))
                    return null;
                o.Append(c);
                i++;
                continue;
            }
            var t = new StringBuilder();
            i++;
            bool end = false;
            while (i < s.Length)
            {
                if (s[i] != '\'')
                {
                    t.Append(s[i++]);
                    continue;
                }
                if (i + 1 < s.Length && s[i + 1] == '\'')
                {
                    t.Append('\'');
                    i += 2;
                    continue;
                }
                i++;
                end = true;
                break;
            }
            if (!end || t.ToString().IndexOf('\0') >= 0)
                return null;
            o.Append(Os.ShQuote(t.ToString()));
        }
        return o.ToString();
    }

    // One program with its arguments, without a shell.
    public static string Direct(string program, IEnumerable<string> args)
    {
        return JsonSerializer.Serialize(new[] { program }.Concat(args));
    }

    // Anything that is not such a list is refused: no text is ever guessed into words.
    public static void Parse(string commandLine, List<string> argv, IDictionary<string, string> vars)
    {
        string s = (commandLine ?? "").Trim();
        if (!s.StartsWith("["))
            throw new ArgumentException("not a Mac command list");
        using (var d = JsonDocument.Parse(s))
            foreach (var x in d.RootElement.EnumerateArray())
            {
                if (x.ValueKind == JsonValueKind.String)
                {
                    string t = x.GetString();
                    if (t.IndexOf('\0') >= 0)
                        throw new ArgumentException("zero byte in a command");
                    argv.Add(t);
                }
                else if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty("env", out var e))
                    foreach (var kv in e.EnumerateObject())
                    {
                        string t = kv.Value.GetString() ?? "";
                        if (t.IndexOf('\0') < 0)
                            vars[kv.Name] = t;
                    }
                else
                    throw new ArgumentException("bad command list");
            }
        if (argv.Count == 0 || argv[0].Length == 0)
            throw new ArgumentException("empty command");
    }
}
