using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Errors of Chilli itself, in <LocalDir>/logs/errors.log. It stays on this computer. Only the kind of an error and the places in
// Chilli's code are written, never its message: a message can hold a path, a name or text of a session.
static class CrashLog
{
    const long MaxBytes = 128 * 1024;
    const int MaxFrames = 12,
        MaxPlaces = 8,
        MaxAMinute = 20,
        ReportEntries = 15,
        ReportChars = 12000;
    static string DirOverride;
    static readonly object gate = new object();
    static string last = "";
    static long minute;
    static int count;

    internal static void Reset(string dir) // tests
    {
        DirOverride = dir;
        minute = count = 0;
        last = "";
    }

    static string LogDir => DirOverride ?? Path.Combine(Profile.LocalDir, "logs");
    static string LogFile => Path.Combine(LogDir, "errors.log");
    static string RunningFile => Path.Combine(LogDir, "window-running");

    public static void Write(string where, Exception e)
    {
        try
        {
            Add(where + ": " + Describe(e));
        }
        catch { } // the log is never the reason that something fails
    }

    internal static string Describe(Exception e)
    {
        var kinds = new List<string>();
        Exception deepest = e;
        for (var x = e; x != null && kinds.Count < 5; x = x.InnerException)
        {
            kinds.Add(x.GetType().Name + " 0x" + x.HResult.ToString("X8"));
            deepest = x;
        }
        var b = new StringBuilder(kinds.Count > 0 ? string.Join(" < ", kinds) : "unknown");
        // " in C:\...:line 5" is cut off: a path of the computer it was built on
        foreach (
            string line in (deepest?.StackTrace ?? "")
                .Split('\n')
                .Select(l => Regex.Match(l, @"^\s+at ([^\r]{1,300}?)(?: in .*)?\r?$"))
                .Where(m => m.Success)
                .Select(m => m.Groups[1].Value)
                .Take(MaxFrames)
        )
            b.Append("\n  ").Append(line);
        return b.ToString();
    }

    // An error of the page: the kind when it is a plain word, and the places in Chilli's own scripts. All else is dropped.
    public static void Page(string kind, string stack)
    {
        try
        {
            string places = string.Join(
                " ",
                Regex
                    .Matches(
                        stack ?? "",
                        @"^(?:\s+at [^\n]*?|[^\n@]*@)(?:https|chilli)[a-z-]*://[a-z.-]+/(?:lib/)?([a-z0-9-]{1,40}\.js:\d{1,6}:\d{1,6})\)?\r?$",
                        RegexOptions.Multiline
                    )
                    .Take(MaxPlaces)
                    .Select(m => m.Groups[1].Value)
            );
            Add("page: " + (Regex.IsMatch(kind ?? "", "^[A-Za-z]{1,30}$") ? kind : "Error") + (places.Length > 0 ? "\n  " + places : ""));
        }
        catch { }
    }

    // text: words of Chilli only
    public static void Note(string text)
    {
        try
        {
            Add(text);
        }
        catch { }
    }

    static void Add(string text)
    {
        lock (gate)
        {
            long now = Environment.TickCount64 / 60000;
            if (now != minute)
            {
                minute = now;
                count = 0;
                last = "";
            }
            if (text == last || ++count > MaxAMinute)
                return;
            last = text;
            Directory.CreateDirectory(LogDir);
            var fi = new FileInfo(LogFile);
            if (fi.Exists && fi.Length > MaxBytes)
                File.Move(LogFile, LogFile + ".1", true);
            File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + text + "\n");
        }
    }

    // A file says that the window runs. When the next one finds it, the last one never came to its end.
    public static void WindowStarted()
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            if (File.Exists(RunningFile))
                Note("the window before this one did not end normally (a crash, ended by hand, or the computer went off)");
            File.WriteAllText(RunningFile, "");
        }
        catch { }
    }

    public static void WindowEnded()
    {
        try
        {
            File.Delete(RunningFile);
        }
        catch { }
    }

    // The text the user can copy: facts of the computer and the newest errors.
    public static string Report(IEnumerable<string> facts)
    {
        string log = "";
        try
        {
            foreach (string f in new[] { LogFile + ".1", LogFile })
                if (File.Exists(f))
                    log += File.ReadAllText(f);
        }
        catch
        {
            log = "";
        }
        var entries = Regex.Split(log.Replace("\r", ""), @"\n(?=\d{4}-\d\d-\d\d )").Where(x => x.Trim().Length > 0).ToList();
        string errors = string.Join("\n", entries.Skip(Math.Max(0, entries.Count - ReportEntries)).Select(x => x.TrimEnd()));
        if (errors.Length > ReportChars)
            errors = errors.Substring(errors.Length - ReportChars);
        return "Chilli problem report\n" + string.Join("\n", facts) + "\n\nLast errors:\n" + (errors.Length > 0 ? errors : "none") + "\n";
    }
}
