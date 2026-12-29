using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

// The names and folders of this copy of Chilli. CHILLI_PROFILE=name (1-16 letters and digits) gives mutexes, pipes and data
// folders their own names, so a test build can run next to the real Chilli without ever reaching its session host or files.
// Its data is in CHILLI_DATA_DIR (a local path), else in %LOCALAPPDATA%\Chilli-profiles\<name>.
static class Profile
{
    public static readonly string Name;
    public static readonly bool Invalid;
    static readonly string root;

    static Profile()
    {
        Name = "";
        string name = Env("CHILLI_PROFILE");
        if (string.IsNullOrEmpty(name))
            return;
        if (!Regex.IsMatch(name, "^[A-Za-z0-9]{1,16}$"))
        {
            Invalid = true; // the program ends: it must never use the normal names instead
            return;
        }
        Name = name;
        string dir = Env("CHILLI_DATA_DIR");
        root =
            !string.IsNullOrEmpty(dir) && SafePath.IsLocalDrivePath(dir)
                ? dir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Chilli-profiles", name);
    }

    const string Folder = "Chilli";
    static string Suffix
    {
        get { return Name.Length == 0 ? "" : "." + Name; }
    }
    public static string WindowMutex
    {
        get { return "Chilli.Single.v1" + Suffix; }
    }
    public static string DaemonMutex
    {
        get { return "Chilli.Daemon.v1" + Suffix; }
    }
    public static string OpenPipe
    {
        get { return Os.Pipe("Chilli.open" + Suffix); }
    }
    public static string DaemonPipe
    {
        get { return Os.Pipe("Chilli.daemon" + Suffix); }
    }
    public static string CliPipe
    {
        get { return Os.Pipe("Chilli.cli" + Suffix); }
    }

    // %APPDATA%\Chilli: config.json, tabs.json, sids.json, window.json
    public static string RoamingDir
    {
        get
        {
            return Name.Length == 0
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Folder)
                : Path.Combine(root, "roaming");
        }
    }

    // Beside Chilli's own folder, so removing Chilli or its settings leaves the notes
    public static string NotesDir
    {
        get
        {
            return Name.Length == 0
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Chilli Notes")
                : Path.Combine(root, "notes");
        }
    }

    // %LOCALAPPDATA%\Chilli: WebView2 data (wv2) and Claude status files (status)
    public static string LocalDir
    {
        get
        {
            return Name.Length == 0
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Folder)
                : Path.Combine(root, "local");
        }
    }

    public static string Env(string name)
    {
        return Environment.GetEnvironmentVariable(name);
    }

    // The processes of exactly this program file: a test build never counts or trims those of the real Chilli.
    public static List<int> OwnChilliPids()
    {
        var pids = new List<int>();
        string me = Environment.ProcessPath ?? "",
            name = Path.GetFileNameWithoutExtension(me);
#if MAC
        var copies = MacHostCopy.Exes(); // the session host runs from a copy of the app
#endif
        foreach (var process in Process.GetProcessesByName(name.Length > 0 ? name : "Chilli"))
            using (process)
                try
                {
                    if (
                        string.Equals(process.MainModule?.FileName, me, StringComparison.OrdinalIgnoreCase)
#if MAC
                        || copies.Contains(MacNative.PathOf(process.Id))
#endif
                    )
                        pids.Add(process.Id);
                }
                catch { } // it just ended, or belongs to an administrator
        return pids;
    }
}
