using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// The session host runs from a private copy of the app in Chilli's data folder, not from the app itself, so the app can be
// replaced by an update while the sessions live on. .NET loads parts of a program only when it first needs them, from the
// place the program started: a host inside a replaced app would get the parts of another version. A copy is an APFS clone and
// takes next to no space. It is named after its version and the hash of its program file, whose signature seals every other
// file of the app, and it is checked with codesign before each start.
static class MacHostCopy
{
    public const string Folder = "host.noindex", // Spotlight and Launchpad must not show the copies
        AppName = "Chilli Terminal.app",
        BundleId = "io.github.abishekmahi.chilli",
        WindowArgument = "--window=";
    const string Inside = "/Contents/MacOS/Chilli",
        NewPrefix = ".new-";
    const int KeyHashChars = 32,
        CheckMs = 60000,
        CopyMs = 120000;
    static readonly Regex Key = new Regex(@"\A(\d{1,5}\.\d{1,5}\.\d{1,5})-[0-9a-f]{32}\z");

    // in the session host: the program file of the window it was started by, the only one that may attach
    public static string WindowExe;

    public static string Root
    {
        get { return Path.Combine(Profile.LocalDir, Folder); }
    }

    // ".../Name.app" for its program file, else null
    public static string BundleOf(string exe)
    {
        if (exe == null || !exe.EndsWith(Inside, StringComparison.Ordinal))
            return null;
        string bundle = exe.Substring(0, exe.Length - Inside.Length);
        return bundle.EndsWith(".app", StringComparison.Ordinal) ? bundle : null;
    }

    public static string ExeOf(string bundle)
    {
        return bundle + Inside;
    }

    // the folder of the copies with links resolved; null when it is itself a link or cannot be told
    static string RealRoot(string root)
    {
        root = root ?? Root;
        if (new DirectoryInfo(root).LinkTarget != null)
            return null;
        string real = MacNative.Final(root, out _);
        return string.IsNullOrEmpty(real) ? null : real;
    }

    // the program file is the one its folder is named after
    static bool Matches(string exe, string key)
    {
        try
        {
            using (var f = File.OpenRead(exe))
                return key.EndsWith(
                    "-" + Convert.ToHexString(SHA256.HashData(f)).Substring(0, KeyHashChars).ToLowerInvariant(),
                    StringComparison.Ordinal
                );
        }
        catch
        {
            return false;
        }
    }

    // Is this program file (as the system names it, links resolved) a host copy below root?
    public static bool IsCopy(string exe, string root = null)
    {
        return VersionOf(exe, root) != null;
    }

    // the version of a host copy, from the name of its folder; null = not a host copy
    public static string VersionOf(string exe, string root = null)
    {
        string bundle = BundleOf(exe),
            dir = bundle == null ? null : Path.GetDirectoryName(bundle),
            real = RealRoot(root);
        if (dir == null || real == null || Path.GetFileName(bundle) != AppName)
            return null;
        var m = Key.Match(Path.GetFileName(dir));
        return m.Success && Path.GetDirectoryName(dir) == real && Matches(exe, m.Value) ? m.Groups[1].Value : null;
    }

    // the program files of all host copies
    public static List<string> Exes(string root = null)
    {
        var exes = new List<string>();
        try
        {
            string real = RealRoot(root);
            if (real != null)
                foreach (string dir in Directory.GetDirectories(real))
                {
                    string exe = ExeOf(Path.Combine(dir, AppName));
                    string key = Path.GetFileName(dir);
                    if (Key.IsMatch(key) && Matches(exe, key))
                        exes.Add(exe);
                }
        }
        catch { } // fewer programs are trusted then, never more
        return exes;
    }

    // A host runs from a copy when its program file is below the folder of the copies, sound or not.
    public static bool InCopyFolder(string exe, string root = null)
    {
        string real = MacNative.Final(root ?? Root, out _);
        return exe != null && !string.IsNullOrEmpty(real) && exe.StartsWith(real + "/", StringComparison.Ordinal);
    }

    // The window a host copy serves: the program file in its start words, but only when that very program started this host
    // (parent = the program file of the parent process, null when it is gone) and is this build of Chilli with a whole
    // signature. Anybody can write start words; "open" and the like leave another program as the parent. null = refused.
    public static string WindowFrom(string[] args, string own, string parent, string root = null)
    {
        if (!IsCopy(own, root))
            return null;
        string a = args.FirstOrDefault(x => x.StartsWith(WindowArgument, StringComparison.Ordinal));
        string exe = a?.Substring(WindowArgument.Length),
            bundle = BundleOf(exe);
        if (bundle == null || !SafePath.IsLocalDrivePath(exe) || Path.GetFullPath(exe) != exe || parent != exe)
            return null;
        string key = Path.GetFileName(Path.GetDirectoryName(BundleOf(own)));
        return Matches(exe, key) && Signed(bundle) ? exe : null;
    }

    // the two places an app is installed into
    public static string[] InstallExes(string home = null)
    {
        home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[] { ExeOf("/Applications/" + AppName), ExeOf(Path.Combine(home, "Applications", AppName)) };
    }

    // May this program file attach to a host that was started for the window "given"? That file itself, or, only when
    // nothing is there any more (the app was moved), the app in one of the two places it is installed into.
    public static bool Admits(string given, string exe, string[] installed = null)
    {
        return given != null && exe != null && (exe == given || !File.Exists(given) && (installed ?? InstallExes()).Contains(exe));
    }

    // what the start words of a host name as its window, or null
    public static string GivenTo(string[] words)
    {
        return words?.FirstOrDefault(x => x.StartsWith(WindowArgument, StringComparison.Ordinal))?.Substring(WindowArgument.Length);
    }

    // why a window at another place cannot reach the sessions; the host is never stopped from here
    public static string ElsewhereMessage(string host)
    {
        string app = BundleOf(host) ?? host;
        return "the part that keeps your sessions running belongs to a Chilli at "
            + app
            + ". It was left running. Put the app back there, or open it from there, to reach your sessions"
            + (app.Contains("/AppTranslocation/", StringComparison.Ordinal) ? " (or restart the Mac to end them)" : "");
    }

    // The program file to start the session host from, or null when no sound copy can be made (the host then starts from the
    // app itself, and updating inside the app refuses until it has ended). version = the version of this program.
    public static string Prepare(string exe, string version, string root = null)
    {
        try
        {
            root = root ?? Root;
            string bundle = BundleOf(exe);
            // macOS runs a freshly downloaded app from a temporary place: nothing is made for a path that will be gone
            if (bundle == null || exe.Contains("/AppTranslocation/", StringComparison.Ordinal))
                return null;
            Os.PrivateDir(root);
            string key;
            using (var f = File.OpenRead(exe))
                key = version + "-" + Convert.ToHexString(SHA256.HashData(f)).Substring(0, KeyHashChars).ToLowerInvariant();
            if (!Key.IsMatch(key))
                return null;
            string dir = Path.Combine(root, key),
                copy = Path.Combine(dir, AppName);
            Tidy(root, key);
            if (!Sound(dir, key))
            {
                // a copy is never removed under a program that runs from it
                if (Directory.Exists(dir) && InUse(dir))
                    return null;
                Remove(dir);
                string made = Path.Combine(root, NewPrefix + Environment.ProcessId);
                Remove(made);
                Os.PrivateDir(made);
                Require("/usr/bin/ditto", CopyMs, "--clone", bundle, Path.Combine(made, AppName));
                Directory.Move(made, dir);
                if (!Sound(dir, key))
                    return null;
            }
            string real = MacNative.Final(root, out _);
            return string.IsNullOrEmpty(real) ? null : ExeOf(Path.Combine(real, key, AppName));
        }
        catch (Exception ex)
        {
            Trace.WriteLine("host copy: " + ex.Message);
            return null;
        }
    }

    // the copy is the program it is named after, and nothing in it was changed
    static bool Sound(string dir, string key)
    {
        string copy = Path.Combine(dir, AppName),
            exe = ExeOf(copy);
        if (!File.Exists(exe) || new DirectoryInfo(dir).LinkTarget != null || new DirectoryInfo(copy).LinkTarget != null)
            return false;
        if (!Matches(exe, key))
            return false;
        return Signed(copy);
    }

    public static bool Signed(string bundle)
    {
        return Run("/usr/bin/codesign", CheckMs, out _, "--verify", "--strict", "-R=identifier \"" + BundleId + "\"", bundle) == 0;
    }

    // Removes the copies of earlier versions that no process runs from any more.
    public static void Tidy(string root, string keep)
    {
        try
        {
            string real = RealRoot(root);
            if (real == null)
                return;
            var running = RunningPrograms();
            if (running == null)
                return;
            foreach (string dir in Directory.GetDirectories(real))
            {
                string name = Path.GetFileName(dir);
                bool mine = Key.IsMatch(name) || name.StartsWith(NewPrefix, StringComparison.Ordinal);
                if (mine && name != keep && !running.Any(p => p.StartsWith(dir + "/", StringComparison.Ordinal)))
                    Remove(dir);
            }
        }
        catch { } // a copy stays one start longer
    }

    // does a program run from below this folder? Yes when that cannot be told.
    static bool InUse(string dir)
    {
        string real = MacNative.Final(dir, out _);
        var running = RunningPrograms();
        return running == null || string.IsNullOrEmpty(real) || running.Any(p => p.StartsWith(real + "/", StringComparison.Ordinal));
    }

    // null = the list of processes could not be read
    static List<string> RunningPrograms()
    {
        var all = MacNative.Processes().Select(p => MacNative.PathOf(p.Id)).Where(p => p != null).ToList();
        return all.Contains(MacNative.PathOf(Environment.ProcessId)) ? all : null;
    }

    public static void Remove(string dir)
    {
        var d = new DirectoryInfo(dir);
        if (d.LinkTarget != null)
            d.Delete(); // the link, never what it leads to
        else if (d.Exists)
            d.Delete(true);
    }

    static void Require(string program, int ms, params string[] args)
    {
        if (Run(program, ms, out _, args) != 0)
            throw new IOException(Path.GetFileName(program) + " did not work");
    }

    // one of the programs of macOS, with a list of arguments and a time limit; -1 = it did not finish
    public static int Run(string program, int ms, out string output, params string[] args)
    {
        var info = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Os.Neutral,
        };
        foreach (string a in args)
            info.ArgumentList.Add(a);
        output = "";
        using (var p = Process.Start(info))
        {
            var said = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(ms))
            {
                p.Kill();
                return -1;
            }
            Task.WaitAll(said, errors);
            output = said.Result;
            return p.ExitCode;
        }
    }
}
