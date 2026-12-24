using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Microsoft.Win32;

// Where is a program Chilli starts by name? Windows looks in the folder Chilli was started from before it looks in the
// search path, so a "git.exe" lying in a downloaded project would run instead of the real one. (Hidden when Chilli is started
// from Claude Code: that sets NoDefaultCurrentDirectoryInExePath.) So every name is looked up here, only in the Windows
// folders and in full local PATH folders (AgentStart.FreshDirs), and the full path is started.
static class ProgPath
{
    const int MaxName = 100,
        FileNotFound = 2;
    static readonly char[] NotInNames = { '\\', '/', ':', '*', '?', '"', '<', '>', '|', '%', ';' };
    static readonly string[] AsNamed =  { "" },
        Programs =  { ".exe", ".com" },
        ProgramsAndScripts =  { ".exe", ".com", ".cmd", ".bat" };

    internal static Func<List<string>> Source = AgentStart.FreshDirs; // tests replace it
    static readonly ConcurrentDictionary<string, string> found = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    internal static void Forget()
    {
        found.Clear();
    }

    static string Win
    {
        get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); }
    }

    static bool Under(string file, string dir)
    {
        return !string.IsNullOrEmpty(dir) && file.StartsWith(dir.TrimEnd('\\', '/') + Os.Sep, StringComparison.OrdinalIgnoreCase);
    }

    static bool IsName(string s)
    {
        return !string.IsNullOrWhiteSpace(s)
            && s.Length <= MaxName
            && (!Os.Mac || !s.StartsWith('-'))
            && s.IndexOfAny(NotInNames) < 0
            && s.Trim('.', ' ').Length > 0;
    }

    // Full path of a program from the search path, or null. avoid = the folder being worked on: a PATH entry inside it
    // (node_modules\.bin of the shell Chilli was started from) does not count. Found once, then remembered.
    public static string Find(string name, string avoid = null, bool scripts = false)
    {
        if (!IsName(name))
            return null;
        if (found.TryGetValue(name, out var had) && !Under(had, avoid) && File.Exists(had))
            return had;
        string[] endings =
            Os.Mac || HasEnding(name, scripts) ? AsNamed
            : scripts ? ProgramsAndScripts
            : Programs;
        foreach (string dir in Source())
        foreach (string ending in endings)
            try
            {
                string file = Path.Combine(dir, name + ending);
                if (!Under(file, avoid) && (Os.Mac ? Runs(file) : File.Exists(file)))
                {
                    found[name] = file;
                    return file;
                }
            }
            catch { } // a folder that cannot be read
        return null;
    }

    static bool HasEnding(string name, bool scripts)
    {
        string ending = Path.GetExtension(name).ToLowerInvariant();
        return ending == ".exe" || ending == ".com" || scripts && (ending == ".cmd" || ending == ".bat");
    }

    // a file with the "may be started" mark (macOS)
    internal static bool Runs(string p)
    {
        return File.Exists(p)
            && (File.GetUnixFileMode(p) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
    }

    // programs of Windows itself come first, as Windows does it
    static string Windows(string name)
    {
        if (Os.Mac)
            return null;
        string file = Path.HasExtension(name) ? name : name + ".exe",
            system = Environment.SystemDirectory;
        if (
            !IsName(name)
            || !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".com", StringComparison.OrdinalIgnoreCase)
        )
            return null;
        foreach (string dir in new[] { system, Win, Path.Combine(system, "WindowsPowerShell", "v1.0") })
        {
            string full = Path.Combine(dir, file);
            if (File.Exists(full))
                return full;
        }
        return null;
    }

    // a program of Windows, or one from the search path; null = not there
    public static string Any(string name, bool scripts = false)
    {
        return Windows(name) ?? Find(name, null, scripts);
    }

    public static string Explorer
    {
        get { return Path.Combine(Win, "explorer.exe"); }
    }

    // The command line of a session with its first word as a full path. A full path stays as it is; a path that depends on
    // some current folder (".\x.exe") and a name that is nowhere are refused with a plain sentence.
    public static string CommandLine(string cmd)
    {
        string s = (cmd ?? "").TrimStart(),
            first,
            rest;
        if (s.StartsWith('"'))
        {
            int end = s.IndexOf('"', 1);
            first = end < 0 ? s.Substring(1) : s.Substring(1, end - 1);
            rest = end < 0 ? "" : s.Substring(end + 1);
        }
        else
        {
            int end = s.IndexOfAny(new[] { ' ', '\t' });
            first = end < 0 ? s : s.Substring(0, end);
            rest = end < 0 ? "" : s.Substring(end);
        }
        if (Path.IsPathFullyQualified(first))
            return s;
        string file = Any(first);
        if (file == null)
            throw new FileNotFoundException(
                "Chilli could not find the program \"" + TextClean.Clean(first, 80) + "\". Install it or give its full path"
            );
        return "\"" + file + "\"" + rest;
    }

    // What the Windows shell is asked to open: a web address and a full path stay, a name (the "editor" setting) becomes a full
    // path (Windows, the registered App Paths, the search path). null = not found, nothing is started.
    public static string ForShell(string file)
    {
        file = (file ?? "").Trim().Trim('"');
        // %NAME% in an address or a full path stays as it is: a link in the output could carry the value of a variable away
        if (
            file.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || file.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || file.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
        )
            return file;
        if (SafePath.IsLocalDrivePath(file))
            return file;
        if (Os.Mac)
            return null; // the "editor" setting is looked up by the Mac window
        if (file.StartsWith('%'))
        {
            file = Environment.ExpandEnvironmentVariables(file); // the editor as %LOCALAPPDATA%\...
            if (SafePath.IsLocalDrivePath(file))
                return file;
        }
        if (!IsName(file))
            return null;
        return Windows(file) ?? AppPath(Path.HasExtension(file) ? file : file + ".exe") ?? Find(file, null, true);
    }

    static string AppPath(string exe)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            try
            {
                using (var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                {
                    string p = Environment.ExpandEnvironmentVariables(k?.GetValue(null) as string ?? "").Trim().Trim('"');
                    if (SafePath.IsLocalDrivePath(p) && File.Exists(p))
                        return p;
                }
            }
            catch { }
        return null;
    }

    public static Exception Missing()
    {
        return new Win32Exception(FileNotFound);
    }

    // Chilli's own current folder: not the one it was started from. Sessions get their folder explicitly.
    public static void LeaveStartFolder()
    {
        try
        {
            Environment.CurrentDirectory = Os.Mac ? "/" : Environment.SystemDirectory;
        }
        catch { }
    }
}
