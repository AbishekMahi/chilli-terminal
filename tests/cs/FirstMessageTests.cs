using System;
using System.Text;

// The first message is split off the Claude options and typed into the session (bracketed paste),
// never placed on a command line. These tests prove: the text survives exactly, the command line (options) never holds
// any of it, and only control characters are refused.
static class FirstMessageTests
{
    // the page / chilli.cmd quoting: every quote char doubled with itself (web\launchers.js psq, Ui.cs HandleReq)
    static string PageQuote(string s)
    {
        var sb = new StringBuilder("'");
        foreach (char c in s)
        {
            if (ClaudeArgs.IsQuote(c))
                sb.Append(c).Append(c);
            else
                sb.Append(c);
        }
        return sb.Append('\'').ToString();
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        var msgs = new[]
        {
            "say \"hi\" & calc & \"bye\"",
            "a|b > out.txt < in.txt",
            "^caret ^& %PATH% %USERPROFILE%",
            "--dangerously-skip-permissions",
            "-p hi --add-dir C:\\",
            "line one\nline two\r\nline three",
            "tab\tseparated",
            "it's ‘curly’ ‚low‛ “double”",
            "வணக்கம் 😀 日本",
            "$(calc) `whoami`; rm -rf /",
            "x\" ; Start-Process calc ; \"y",
            new string('é', 8192),
            "end with quote'",
        };
        foreach (var m in msgs)
        {
            string label = m.Length > 40 ? m.Substring(0, 40) + "... (" + m.Length + ")" : m;
            string args = "--model opus " + PageQuote(m);
            bool ok = ClaudeArgs.Split(args, out string opts, out string prompt);
            T("first message arrives intact: " + label, () => ok && prompt == m);
            T(
                "first message never on the command line: " + label,
                () => ok && opts == "--model opus" && ClaudeArgs.Rebuild(opts) == "--model opus"
            );
            T("first message allowed (no control chars): " + label, () => FirstMessage.Problem(m) == null);
            string p = FirstMessage.Paste(m);
            T(
                "typed as one bracketed paste: " + label,
                () =>
                    p.StartsWith("\u001b[200~")
                    && p.EndsWith("\u001b[201~")
                    && p.Split('\u001b').Length == 3
                    && p.Substring(6, p.Length - 12) == m.Replace("\r\n", "\n").Replace("\n", "\r")
            );
        }
        T(
            "a message alone (no options) splits too",
            () => ClaudeArgs.Split(PageQuote("hello & bye"), out string o, out string pm) && o == "" && pm == "hello & bye"
        );
        T(
            "no message: options untouched",
            () => ClaudeArgs.Split("--model opus", out string o, out string pm) && o == "--model opus" && pm == null
        );
        T("anything after the quoted text is refused", () => !ClaudeArgs.Split("--model opus 'hi' ; calc", out _, out _));
        T("a never-closed quote is refused", () => !ClaudeArgs.Split("--model opus 'hi", out _, out _));
        foreach (var bad in new[] { "esc \u001b[201~ then calc\r", "nul \0 x", "bell \u0007", "c1 \u009b31m", "del \u007f" })
            T("control character refused: " + JsonEsc(bad), () => FirstMessage.Problem(bad) != null);
        T("over 16000 characters refused", () => FirstMessage.Problem(new string('a', 16001)) != null);
        T(
            "Claude process names",
            () =>
                FirstMessage.IsClaudeProcess("claude.exe")
                && FirstMessage.IsClaudeProcess("NODE.EXE")
                && !FirstMessage.IsClaudeProcess("powershell.exe")
                && !FirstMessage.IsClaudeProcess("cmd.exe")
        );
    }

    static string JsonEsc(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s)
            sb.Append(c < 0x20 || (c >= 0x7F && c <= 0x9F) ? "\\u" + ((int)c).ToString("x4") : c.ToString());
        return sb.ToString();
    }
}
