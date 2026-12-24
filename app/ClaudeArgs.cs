using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// The options for Claude that come from the page (launchers, restored tabs, workspaces, chilli --prompt). They end up in a
// PowerShell command line, so only these get through, and everything else is refused:
//   --model <word>   --permission-mode default|acceptEdits|plan   --resume [<session id>]   --continue
// then maybe one first message as a PowerShell string in single quotes. PowerShell takes ' and U+2018 to U+201B all for a single
// quote, so each of them counts here. Psq doubles them, so a message can never end its string.
static class ClaudeArgs
{
    // \z and not $, which also allows a line break at the end
    static readonly Regex Guid36 = new Regex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\\z");
    static readonly Regex Word = new Regex("^[A-Za-z0-9._:][A-Za-z0-9._:-]{0,63}\\z");
    const string QuoteChars = "'\u2018\u2019\u201A\u201B";
    const string OptionForbidden = "`$;&|(){}<>@#\"";
    public const int MaxPrompt = 16000;
    const int MaxOptions = 400,
        MaxLauncherOptions = 4000,
        MaxDirLength = 260;

    // A message must not look like an option, nor hold characters that cmd.exe or Windows PowerShell 5.1 treat in a special way
    // when claude is a .cmd file (npm).
    public const string PromptForbidden = "\"&|<>^%";

    public static string PromptProblem(string p)
    {
        if (p == null)
            return null;
        string s = p.TrimStart();
        if (s.Length > 0 && (s[0] == '-' || s[0] == '\u2010' || s[0] == '\u2011' || s[0] == '\u2212'))
            return "a first message cannot start with a dash";
        int i = p.IndexOfAny(PromptForbidden.ToCharArray());
        return i >= 0 ? "a first message cannot contain " + p[i] : null;
    }

    public static bool IsQuote(char c)
    {
        return QuoteChars.IndexOf(c) >= 0;
    }

    public static bool IsGuid(string s)
    {
        return s != null && Guid36.IsMatch(s);
    }

    static bool Control(char c)
    {
        return c < 0x20 || (c >= 0x7F && c <= 0x9F) || c == (char)0x2028 || c == (char)0x2029;
    }

    // a PowerShell string in single quotes: every quote character becomes two plain ones
    public static string Psq(string s)
    {
        var sb = new StringBuilder("'");
        foreach (char c in s)
        {
            if (IsQuote(c))
                sb.Append("''");
            else
                sb.Append(c);
        }
        return sb.Append('\'').ToString();
    }

    public static bool Ok(string args)
    {
        return Rebuild(args) != null;
    }

    // Parts "<options> '<first message>'" into the options, still to be checked by Rebuild, and the text of the message, with its
    // line breaks. The message is never put on a command line (FirstMessage.cs). false = what is quoted is not one string.
    public static bool Split(string args, out string opts, out string prompt)
    {
        opts = args ?? "";
        prompt = null;
        if (string.IsNullOrEmpty(args))
            return true;
        int q = args.IndexOfAny(QuoteChars.ToCharArray());
        if (q < 0)
            return true;
        opts = args.Substring(0, q).Trim();
        prompt = Unquote(args.Substring(q).TrimEnd(' '), true);
        return prompt != null;
    }

    // the safe command-line text for args, or null when anything is not allowed
    public static string Rebuild(string args)
    {
        if (string.IsNullOrWhiteSpace(args))
            return "";
        if (args.Length > MaxPrompt * 2 + MaxOptions)
            return null;
        int q = args.IndexOfAny(QuoteChars.ToCharArray());
        string opts = q >= 0 ? args.Substring(0, q) : args;
        string prompt = null;
        if (q >= 0)
        {
            prompt = Unquote(args.Substring(q).TrimEnd(' '));
            if (prompt == null)
                return null;
        }
        foreach (char c in opts)
            if (Control(c) || OptionForbidden.IndexOf(c) >= 0)
                return null;
        var safe = new StringBuilder();
        var words = opts.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            switch (words[i])
            {
                case "--continue":
                    safe.Append(" --continue");
                    break;
                case "--resume":
                    safe.Append(" --resume");
                    if (i + 1 < words.Length && !words[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        if (!IsGuid(words[++i]))
                            return null;
                        safe.Append(' ').Append(words[i]);
                    }
                    break;
                case "--model":
                    if (i + 1 >= words.Length || !Word.IsMatch(words[++i]))
                        return null;
                    safe.Append(" --model ").Append(words[i]);
                    break;
                case "--permission-mode":
                    if (i + 1 >= words.Length)
                        return null;
                    string mode = words[++i];
                    if (mode != "default" && mode != "acceptEdits" && mode != "plan")
                        return null;
                    safe.Append(" --permission-mode ").Append(mode);
                    break;
                default:
                    return null;
            }
        }
        if (prompt != null)
        {
            if (prompt.Length == 0 || PromptProblem(prompt) != null)
                return null;
            safe.Append(' ').Append(Psq(prompt));
        }
        return safe.ToString().TrimStart();
    }

    // ---------------- options only a launcher may use ----------------
    // --dangerously-skip-permissions and --add-dir <folder> are never accepted by Rebuild. They come only from a launcher that
    // the user made and clicked, and are checked again here: skipping needs the ticked "I understand", a folder must be a full
    // local path that exists, without characters that PowerShell or cmd.exe treat in a special way. PowerShell shells only.
    public enum Source
    {
        Launcher,
        Cli,
        Restore,
        Workspace,
        Remote,
        ChilliCliNew,
        Pipe,
    }

    public const int MaxDirs = 8;
    public const string SkipFlag = "--dangerously-skip-permissions",
        AddDirFlag = "--add-dir";
    public const string DirForbidden = "\"'\u2018\u2019\u201A\u201B\u201C\u201D\u201E\u201F`$&|<>^%!;";

    public static string DirProblem(string d)
    {
        if (string.IsNullOrEmpty(d))
            return "an --add-dir folder is empty";
        if (d.Length > MaxDirLength)
            return "an --add-dir folder is longer than " + MaxDirLength + " characters";
        foreach (char c in d)
        {
            if (Control(c) || TextClean.IsInvisible(c))
                return "an --add-dir folder has control or invisible characters";
            if (DirForbidden.IndexOf(c) >= 0)
                return "an --add-dir folder cannot contain " + c;
        }
        if (!SafePath.IsLocalDrivePath(d))
            return "an --add-dir folder must be a full local path such as "
                + (Os.Mac ? "/Users/you/work" : "C:\\work (no \\\\server, no relative path)");
        foreach (var part in d.Substring(Os.Mac ? 1 : 3).Split('\\', '/'))
            if (part == "." || part == "..")
                return "an --add-dir folder cannot contain . or .. parts";
        if (!SafePath.IsPlainFilePath(d))
            return "an --add-dir folder cannot use a device name (CON, NUL, COM1 ...) or end a part with a dot or space";
        return null;
    }

    // Without the \ at the end (C:\ keeps it): PowerShell puts double quotes around a path with a space, and in "C:\a b\" the \ would
    // take the closing quote with it.
    public static string TrimDir(string d)
    {
        string t = d.TrimEnd('\\', '/');
        if (Os.Mac)
            return t.Length == 0 ? "/" : t;
        return t.Length == 2 && t[1] == ':' ? t + "\\" : t;
    }

    // the checked text for the command line, "" = nothing to add, null = refused (why), and then neither option is used
    public static string LauncherExtras(
        Source from,
        bool skip,
        bool ack,
        IList<string> dirs,
        bool psShell,
        Func<string, bool> dirExists,
        out string why
    )
    {
        why = null;
        int n = dirs == null ? 0 : dirs.Count;
        if (!skip && n == 0)
            return "";
        if (from != Source.Launcher)
        {
            why = "--dangerously-skip-permissions and --add-dir are only allowed in your own launchers";
            return null;
        }
        if (!psShell)
        {
            why = "--dangerously-skip-permissions and --add-dir need a PowerShell shell (config \"shell\")";
            return null;
        }
        if (skip && !ack)
        {
            why = "--dangerously-skip-permissions needs the launcher's \"I understand\" box ticked";
            return null;
        }
        if (n > MaxDirs)
        {
            why = "at most " + MaxDirs + " --add-dir folders";
            return null;
        }
        var sb = new StringBuilder();
        if (skip)
            sb.Append(' ').Append(SkipFlag);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < n; i++)
        {
            string d = dirs[i];
            string p = DirProblem(d);
            if (p != null)
            {
                why = p;
                return null;
            }
            d = TrimDir(d);
            bool ok;
            try
            {
                ok = (dirExists ?? Directory.Exists)(d);
            }
            catch
            {
                ok = false;
            }
            if (!ok)
            {
                why = "--add-dir folder not found (or not a folder): " + d;
                return null;
            }
            if (!seen.Add(d))
                continue;
            sb.Append(' ').Append(AddDirFlag).Append(' ').Append(Psq(d));
        }
        return sb.ToString();
    }

    // Reads the two options out of the launcher's own text, the one its seal covers, and never from other fields of the page: a
    // seal for one text can then not carry other options. A folder with spaces is in double quotes. Other words are left to
    // Rebuild. false (why) = the text cannot be read.
    public static bool ParseLauncherOptions(string text, out bool skip, out List<string> dirs, out string why)
    {
        skip = false;
        dirs = new List<string>();
        why = null;
        text = text ?? "";
        if (text.Length > MaxLauncherOptions)
        {
            why = "Claude options are too long";
            return false;
        }
        var words = SplitWords(text, out why);
        if (words == null)
            return false;
        for (int i = 0; i < words.Count; i++)
        {
            if (words[i].Quoted)
            {
                why = "a quoted value must follow --add-dir";
                return false;
            }
            if (words[i].Text == SkipFlag)
                skip = true;
            else if (words[i].Text == AddDirFlag)
            {
                if (i + 1 >= words.Count || (!words[i + 1].Quoted && words[i + 1].Text.StartsWith('-')))
                {
                    why = "--add-dir needs a folder";
                    return false;
                }
                dirs.Add(words[++i].Text);
            }
        }
        return true;
    }

    static bool IsBlank(char c)
    {
        return c == ' ' || c == '\t';
    }

    // words, or text in double quotes; null (why) = quotes that do not fit
    static List<(string Text, bool Quoted)> SplitWords(string text, out string why)
    {
        why = null;
        var words = new List<(string, bool)>();
        for (int i = 0; i < text.Length; )
        {
            if (IsBlank(text[i]))
            {
                i++;
                continue;
            }
            if (text[i] == '"')
            {
                int end = text.IndexOf('"', i + 1);
                if (end < 0)
                {
                    why = "a double quote in Claude options is not closed";
                    return null;
                }
                if (end + 1 < text.Length && !IsBlank(text[end + 1]))
                {
                    why = "text right after a closing double quote";
                    return null;
                }
                words.Add((text.Substring(i + 1, end - i - 1), true));
                i = end + 1;
                continue;
            }
            int start = i;
            for (; i < text.Length && !IsBlank(text[i]); i++)
                if (text[i] == '"')
                {
                    why = "a double quote inside a word in Claude options";
                    return null;
                }
            words.Add((text.Substring(start, i - start), false));
        }
        return words;
    }

    // one line for the log: the launcher, its options and folders, never a message or anything from a session
    public static string AuditLine(string launcher, bool skip, IList<string> dirs, string result)
    {
        var sb = new StringBuilder("launcher ").Append('"').Append(TextClean.Clean(launcher ?? "", 80)).Append('"');
        sb.Append(" options:")
            .Append(skip ? " " + SkipFlag : "")
            .Append(dirs != null && dirs.Count > 0 ? " " + AddDirFlag + " x" + dirs.Count : "");
        if (dirs != null)
            for (int i = 0; i < dirs.Count && i < MaxDirs + 1; i++)
                sb.Append(i == 0 ? " dirs: " : " | ").Append(TextClean.Clean(dirs[i] ?? "", 300));
        return sb.Append(" -> ").Append(TextClean.Clean(result ?? "", 200)).ToString();
    }

    // 'text' -> text, two quotes in a row = one. null = not exactly one quoted string, or it has control characters.
    // keepLines (a first message): line breaks and tabs are allowed, and quotes stay as they were typed.
    static string Unquote(string s, bool keepLines = false)
    {
        if (s.Length < 2 || !IsQuote(s[0]))
            return null;
        var sb = new StringBuilder();
        int i = 1;
        while (i < s.Length)
        {
            char c = s[i];
            if (IsQuote(c))
            {
                if (i + 1 < s.Length && IsQuote(s[i + 1]))
                {
                    sb.Append(keepLines ? c : '\'');
                    i += 2;
                    continue;
                }
                if (i != s.Length - 1)
                    return null; // the string ended before the end: something follows it
                break;
            }
            if (Control(c) && !(keepLines && (c == '\n' || c == '\r' || c == '\t')))
                return null;
            sb.Append(c);
            i++;
            if (sb.Length > MaxPrompt)
                return null;
        }
        if (i != s.Length - 1)
            return null; // never closed
        return sb.ToString();
    }
}
