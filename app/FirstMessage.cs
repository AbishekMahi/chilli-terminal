using System;

// The first message of a new Claude session (from a launcher or chilli --prompt). It never goes through a command line: it is
// typed into the session, as one paste and an Enter, once Claude itself runs there (FirstMessageHost.cs). If Claude never
// starts nothing is typed, so the text can never reach a shell as a command.
static class FirstMessage
{
    public const int Max = 16000;

    // null = fine, else why it is refused. Every printable text is allowed, with tabs and line breaks. Control characters are
    // not: an Escape could end the paste.
    public static string Problem(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "empty";
        if (text.Length > Max)
            return "longer than " + Max + " characters";
        foreach (char c in text)
        {
            if (c == '\n' || c == '\r' || c == '\t')
                continue;
            if (c < 0x20 || (c >= 0x7F && c <= 0x9F))
                return "it contains a control character";
        }
        return null;
    }

    // what is typed: a "bracketed paste", in which an Enter is only a new line. The Enter that sends it (Submit) follows.
    public static string Paste(string text)
    {
        return "\u001b[200~" + text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r") + "\u001b[201~";
    }

    public const string Submit = "\r";

    // node.exe: Claude Code installed with npm
    public static bool IsClaudeProcess(string name)
    {
        return string.Equals(name, "claude.exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "node.exe", StringComparison.OrdinalIgnoreCase);
    }
}
