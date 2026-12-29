using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// Installs, updates, starts and removes Chilli for one Windows user. No administrator rights, no internet, no packages.
//   %LOCALAPPDATA%\Programs\Chilli\Chilli.exe           starter (this program): opens the version named in current.txt
//                                  current.txt          the version in use; previous.txt: the one before (for --previous-version)
//                                  versions\<version>\  one complete program per version (bin, web, chilli-status.js)
//                                  cli\chilli-cli.exe  what sessions call; it starts the one of the version in use (tools\cli-start)
// A new version goes into its own folder, so the running session host (it keeps the user's sessions alive) and an open
// window are never touched. The switch is one small file replaced in one step: a stopped setup leaves the old version working.
//   Setup.exe [--quiet]                                  install or update
//   Chilli.exe ...                                       start (everything is passed on to the program)
//   Chilli.exe --previous-version                        go back to the version before the last update
//   Chilli.exe --uninstall [--quiet] [--end-sessions] [--delete-data]
// Tests: CHILLI_SETUP_TEST=<folder> moves every folder and the registry (a private file) into that folder.
static class App
{
    const string Q = "\"";
    const int AnyProcess = -1,
        RefusedWithinMs = 2500,
        StarterEndsMs = 3000;

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--uninstall-from"))
                return Remove(args);
            if (Payload() != null)
                return Setup(args);
            string first = args.FirstOrDefault();
            if (first == "--uninstall")
                return UninstallStart(args);
            if (first == "--previous-version")
                return Previous(args.Contains("--quiet"));
            return Launch();
        }
        catch (Exception ex)
        {
            return Fail(args.Contains("--quiet"), "Chilli could not finish this step.", ex.Message);
        }
    }

    static int Fail(bool quiet, string what, string detail)
    {
        if (quiet)
            Console.Error.WriteLine(what + " " + detail);
        else
            MessageBox.Show(what + "\r\n\r\n" + detail, "Chilli", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return 1;
    }

    static Stream Payload()
    {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");
    }

    static readonly string Here = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

    // ---------------- starter ----------------
    static int Launch()
    {
        string exe = null,
            cur = Install.ReadName(Path.Combine(Here, "current.txt"));
        if (cur != null)
            exe = Path.Combine(Here, "versions", cur, "bin", "Chilli.exe");
        if (exe == null || !File.Exists(exe))
            exe = Path.Combine(Here, "app", "bin", "Chilli.exe");
        if (!File.Exists(exe))
            return Fail(
                false,
                "The program files of Chilli are missing.",
                "Chilli.exe needs the folders next to it. If you opened it inside a zip, unpack the whole zip first. If Chilli was installed, run its Setup file again."
            );
        // the rest of the command line exactly as it was typed (no re-quoting)
        string rest = Regex.Match(Environment.CommandLine, "^\\s*(?:\"[^\"]*\"|\\S+)\\s?(.*)$", RegexOptions.Singleline).Groups[1].Value;
        AllowSetForegroundWindow(AnyProcess);
        using (Process.Start(new ProcessStartInfo(exe, rest) { UseShellExecute = false })) { }
        return 0;
    }

    [DllImport("user32")]
    static extern bool AllowSetForegroundWindow(int pid);

    static int Previous(bool quiet)
    {
        string root = Here,
            cur = Install.ReadName(Path.Combine(root, "current.txt")),
            prev = Install.ReadName(Path.Combine(root, "previous.txt"));
        if (cur == null || prev == null || prev == cur || !File.Exists(Path.Combine(root, "versions", prev, "bin", "Chilli.exe")))
            return Fail(quiet, "There is no earlier version to go back to.", "You can also run the Setup file of an older version.");
        if (
            !quiet
            && MessageBox.Show(
                "Go back from version "
                    + cur
                    + " to "
                    + prev
                    + "?\r\n\r\nYour sessions keep running. Close the Chilli window and open it again afterwards.",
                "Chilli",
                MessageBoxButtons.OKCancel
            ) != DialogResult.OK
        )
            return 0;
        Install.Switch(root, prev, cur);
        Install.Register(root, prev);
        return 0;
    }

    // ---------------- install / update ----------------
    static int Setup(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        using (var one = new Mutex(false, "Local\\Chilli.Setup"))
        {
            try
            {
                if (!one.WaitOne(0))
                    return Fail(quiet, "Another Chilli setup is already open.", "");
            }
            catch (AbandonedMutexException) { } // the setup before was stopped: go on
            var install = new Install(Payload);
            if (quiet)
            {
                install.Run(null);
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(install));
            return 0;
        }
    }

    // ---------------- uninstall ----------------
    // Windows cannot delete a running program: a copy in the temp folder does the work.
    static int UninstallStart(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        if (!File.Exists(Path.Combine(Here, "current.txt")))
            return Fail(quiet, "This copy of Chilli was not installed.", "To remove it, close Chilli and delete its folder.");
        // winget reads the exit code of this program, so a quiet refusal is decided here and not by the copy it starts
        if (quiet && !args.Contains("--end-sessions") && new Uninstall(Here).Running().Count > 0)
            return Refuse();
        string tmp = Path.Combine(Path.GetTempPath(), "chilli-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(tmp);
        string copy = Path.Combine(tmp, "Chilli.exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, copy);
        string more = string.Join(" ", args.Skip(1).Where(x => x == "--quiet" || x == "--end-sessions" || x == "--delete-data"));
        using (
            var remover = Process.Start(
                new ProcessStartInfo(copy, "--uninstall-from " + Q + Here + Q + " " + more)
                {
                    UseShellExecute = false,
                    WorkingDirectory = tmp,
                }
            )
        )
        {
            if (!quiet)
                return 0;
            // the result is only known early when it refuses; after that this program must be gone so it can be deleted
            return remover.WaitForExit(RefusedWithinMs) ? remover.ExitCode : 0;
        }
    }

    static int Refuse()
    {
        return Fail(true, "Chilli is running.", "Close it and end its sessions first, or add --end-sessions.");
    }

    static int Remove(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        int at = Array.IndexOf(args, "--uninstall-from");
        string root = at + 1 < args.Length ? Path.GetFullPath(args[at + 1]).TrimEnd('\\') : "";
        int code = 1;
        try
        {
            if (!root.Equals(Install.Root, StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(root, "current.txt")))
                return Fail(quiet, "Chilli is not installed there.", root);
            var uninstall = new Uninstall(root);
            if (quiet)
            {
                if (uninstall.Running().Count > 0 && !args.Contains("--end-sessions"))
                    return Refuse();
                Thread.Sleep(StarterEndsMs); // until the starter that called this has ended
                var left = uninstall.Run(args.Contains("--delete-data"));
                foreach (string what in left)
                    Console.Error.WriteLine("Could not remove: " + what);
                code = left.Count == 0 ? 0 : 1;
            }
            else
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new UninstallForm(uninstall));
                code = 0;
            }
            return code;
        }
        finally
        {
            DeleteThisCopy();
        }
    }

    // this program, in the temp folder, is deleted after it has ended: only the two names UninstallStart made
    static void DeleteThisCopy()
    {
        try
        {
            if (!Regex.IsMatch(Path.GetFileName(Here), "^chilli-uninstall-[0-9a-f]{8}$"))
                return;
            var start = new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/d /c %SystemRoot%\\System32\\ping.exe -n 4 127.0.0.1 >nul & del \"%CHILLI_UN%\\Chilli.exe\" & rmdir \"%CHILLI_UN%\""
            )
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Environment.SystemDirectory,
            };
            start.EnvironmentVariables["CHILLI_UN"] = Here;
            using (Process.Start(start)) { }
        }
        catch { } // a small file stays in the temp folder
    }
}

// folders and registry of this user, or of the test folder
static class Places
{
    const int KEY_ALL_ACCESS = 0xF003F;
    static readonly string TestDir = Environment.GetEnvironmentVariable("CHILLI_SETUP_TEST");

    static string Folder(Environment.SpecialFolder folder, string testName)
    {
        if (string.IsNullOrEmpty(TestDir))
            return Environment.GetFolderPath(folder);
        string d = Path.Combine(Path.GetFullPath(TestDir), testName);
        Directory.CreateDirectory(d);
        return d;
    }

    public static string Local
    {
        get { return Folder(Environment.SpecialFolder.LocalApplicationData, "local"); }
    }
    public static string Roaming
    {
        get { return Folder(Environment.SpecialFolder.ApplicationData, "roaming"); }
    }
    public static string StartMenu
    {
        get { return Folder(Environment.SpecialFolder.Programs, "start-menu"); }
    }

    [DllImport("advapi32", CharSet = CharSet.Unicode)]
    static extern int RegLoadAppKey(string file, out SafeRegistryHandle h, int access, int opt, int res);

    public static RegistryKey User()
    {
        if (string.IsNullOrEmpty(TestDir))
            return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        int error = RegLoadAppKey(Path.Combine(Path.GetFullPath(TestDir), "registry.dat"), out var h, KEY_ALL_ACCESS, 0, 0);
        if (error != 0)
            throw new Win32Exception(error);
        return RegistryKey.FromHandle(h);
    }
}

// one version, put into its own folder
sealed class Install
{
    const int MOVEFILE_REPLACE_EXISTING = 1,
        MOVEFILE_WRITE_THROUGH = 8;
    const long SpareBytes = 50L << 20;
    const int MoveTries = 20,
        StepMs = 250,
        CloseSteps = 60,
        KeepCliDays = 60;
    const string CliName = "chilli-cli.exe";

    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Chilli";
    public static string Root
    {
        get { return Path.Combine(Places.Local, "Programs", "Chilli"); }
    }
    public readonly string New = VersionText(FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).ProductVersion);
    public readonly string Old = ReadName(Path.Combine(Root, "current.txt"));
    readonly Func<Stream> payload;

    public Install(Func<Stream> payload)
    {
        this.payload = payload;
        if (New == null)
            throw new InvalidDataException("This setup file has no version.");
    }

    public static string VersionText(string v)
    {
        v = (v ?? "").Split('+')[0];
        return Regex.IsMatch(v, @"^\d+\.\d+\.\d+[A-Za-z0-9.-]{0,20}$") ? v : null;
    }

    // a folder name below versions\, never a path
    public static string ReadName(string file)
    {
        try
        {
            string s = File.ReadAllText(file).Trim();
            return Regex.IsMatch(s, @"^[0-9][A-Za-z0-9.-]{0,40}$") && !s.EndsWith(".", StringComparison.Ordinal) ? s : null;
        }
        catch
        {
            return null;
        }
    }

    static void WriteFile(string file, string text)
    {
        string tmp = file + ".tmp";
        File.WriteAllText(tmp, text);
        if (!MoveFileEx(tmp, file, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
            throw new Win32Exception();
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileEx(string from, string to, int flags);

    public static void Switch(string root, string to, string from)
    {
        if (from != null && from != to)
            WriteFile(Path.Combine(root, "previous.txt"), from);
        WriteFile(Path.Combine(root, "current.txt"), to);
    }

    public void Run(Action<int> progress)
    {
        string root = Root,
            versions = Path.Combine(root, "versions");
        Directory.CreateDirectory(versions);
        foreach (var d in Directory.GetDirectories(versions, "new-*"))
            Files.Delete(d, null); // left by a setup that was stopped
        string part = Path.Combine(versions, "new-" + Guid.NewGuid().ToString("N").Substring(0, 8)),
            top = Path.Combine(part, "top");
        try
        {
            Unpack(part, top, progress);
            if (
                !File.Exists(Path.Combine(part, "app", "bin", "Chilli.exe")) || !File.Exists(Path.Combine(part, "app", "web", "index.html"))
            )
                throw new InvalidDataException("The setup file is damaged. Download it again.");
            // the same version again (repair): a second folder, because the first may be running
            string name = New;
            for (int k = 2; Directory.Exists(Path.Combine(versions, name)); k++)
                name = New + "-r" + k;
            Retry(() => Directory.Move(Path.Combine(part, "app"), Path.Combine(versions, name)));
            foreach (var f in Directory.GetFiles(top))
                ReplaceFile(f, Path.Combine(root, Path.GetFileName(f)));
            string cli = Path.Combine(top, "cli", CliName);
            if (File.Exists(cli))
            {
                Directory.CreateDirectory(Path.Combine(root, "cli"));
                ReplaceFile(cli, Path.Combine(root, "cli", CliName));
            }
            Switch(root, name, Old);
            Shortcut.Create(Path.Combine(Places.StartMenu, "Chilli.lnk"), Path.Combine(root, "Chilli.exe"));
            Register(root, name);
        }
        finally
        {
            Files.Delete(part, null);
        }
        CleanOld(root);
    }

    // In the zip, <top folder>/app/... is the program; next to it are the starter and the texts.
    void Unpack(string part, string top, Action<int> progress)
    {
        using (var zip = new ZipArchive(payload(), ZipArchiveMode.Read))
        {
            long need = zip.Entries.Sum(e => e.Length),
                free = new DriveInfo(Path.GetPathRoot(part)).AvailableFreeSpace,
                done = 0;
            if (free < need + SpareBytes)
                throw new IOException("There is not enough free space on this drive: " + (need >> 20) + " MB are needed.");
            foreach (var entry in zip.Entries)
            {
                string name = entry.FullName.Replace('/', '\\');
                int topEnd = name.IndexOf('\\');
                if (topEnd < 0 || name.EndsWith("\\", StringComparison.Ordinal))
                    continue;
                name = name.Substring(topEnd + 1);
                bool program = name.StartsWith("app\\", StringComparison.Ordinal);
                string to = Path.GetFullPath(program ? Path.Combine(part, name) : Path.Combine(top, name));
                if (!to.StartsWith(part + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The setup file is damaged. Download it again.");
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                entry.ExtractToFile(to, false);
                done += entry.Length;
                progress?.Invoke((int)(done * 100 / Math.Max(1, need)));
            }
        }
    }

    // a virus scanner may hold a new file for a moment
    static void Retry(Action a)
    {
        for (int i = 0; ; i++)
            try
            {
                a();
                return;
            }
            catch (Exception ex) when (i < MoveTries && (ex is IOException || ex is UnauthorizedAccessException))
            {
                Thread.Sleep(StepMs);
            }
    }

    // the starter may be running for a moment: a running program can be renamed but not overwritten
    static void ReplaceFile(string from, string to)
    {
        if (File.Exists(to))
        {
            string old = to + ".old";
            try
            {
                File.Delete(old);
            }
            catch { } // not there, or still in use
            try
            {
                File.Delete(to);
            }
            catch
            {
                File.Move(to, old);
            }
        }
        File.Move(from, to);
    }

    public static void Register(string root, string name)
    {
        string exe = Path.Combine(root, "Chilli.exe");
        using (var user = Places.User())
        using (var k = user.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "Chilli Terminal");
            // without the "-r2" of a repair folder: winget compares this text and would offer the same version again
            k.SetValue("DisplayVersion", Regex.Replace(name, @"-r\d+$", ""));
            k.SetValue("Publisher", "Abishek Mahi");
            k.SetValue("DisplayIcon", exe);
            k.SetValue("InstallLocation", root);
            k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
            k.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --quiet");
            k.SetValue("NoModify", 1);
            k.SetValue("NoRepair", 1);
            k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, Files.Size(Path.Combine(root, "versions", name)) / 1024));
        }
    }

    // keep: the current one, the one before, and every version whose program is still running (it holds sessions)
    static void CleanOld(string root)
    {
        string cur = ReadName(Path.Combine(root, "current.txt")),
            prev = ReadName(Path.Combine(root, "previous.txt"));
        if (cur == null)
            return;
        var used = Procs.Under(Path.Combine(root, "versions")).Select(p => p.Image).ToList();
        foreach (string dir in Directory.GetDirectories(Path.Combine(root, "versions")))
        {
            string name = Path.GetFileName(dir);
            if (name == cur || name == prev || used.Any(i => i.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)))
                continue;
            string cli = Path.Combine(dir, "bin", CliName);
            if (
                !File.Exists(Path.Combine(dir, "bin", "Chilli.exe"))
                && File.Exists(cli)
                && File.GetLastWriteTimeUtc(cli) > DateTime.UtcNow.AddDays(-KeepCliDays)
            )
                continue; // only the small program is left
            Files.Delete(dir, null);
            LeaveCli(root, cli);
        }
    }

    // Sessions that were started by the version that is gone still look for chilli-cli there.
    static void LeaveCli(string root, string to)
    {
        try
        {
            string from = Path.Combine(root, "cli", CliName);
            if (!File.Exists(from) || File.Exists(to))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to);
            File.SetLastWriteTimeUtc(to, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } // those sessions have no chilli-cli then
    }

    public static List<Procs.P> OpenWindows()
    {
        return Procs.Under(Path.Combine(Root, "versions")).Where(p => p.Window != IntPtr.Zero).ToList();
    }

    // asks the open window to close (as its X does; it may ask about unsaved files), then opens the new one
    public static bool Reopen()
    {
        foreach (var p in OpenWindows())
            Procs.AskToClose(p);
        for (int i = 0; i < CloseSteps && OpenWindows().Count > 0; i++)
            Thread.Sleep(StepMs);
        if (OpenWindows().Count > 0)
            return false;
        Open();
        return true;
    }

    public static void Open()
    {
        using (
            Process.Start(
                new ProcessStartInfo(Path.Combine(Root, "Chilli.exe"))
                {
                    UseShellExecute = false,
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                }
            )
        ) { }
    }
}

sealed class Uninstall
{
    const int CloseSteps = 20,
        StepMs = 250,
        EndMs = 5000;

    // what the setup puts into the folder; anything else there belongs to the user and stays
    static readonly string[] OwnFiles =
    {
        "Chilli.exe",
        "Chilli.exe.old",
        "chilli.cmd",
        "chilli-cli.cmd",
        "README.txt",
        "LICENSE",
        "THIRD-PARTY-NOTICES.md",
        "previous.txt",
        "current.txt",
    };

    // "Open with Chilli" in Explorer
    static readonly string[] MenuKeys =
    {
        @"Software\Classes\Directory\shell\Chilli",
        @"Software\Classes\Directory\Background\shell\Chilli",
    };

    readonly string root;

    public Uninstall(string root)
    {
        this.root = root;
    }

    public List<Procs.P> Running()
    {
        return Procs
            .Under(Path.Combine(root, "versions"))
            .Where(p => Path.GetFileName(p.Image).Equals("Chilli.exe", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public static string[] DataFolders
    {
        get { return new[] { Path.Combine(Places.Roaming, "Chilli"), Path.Combine(Places.Local, "Chilli") }; }
    }

    // returns what could not be removed
    public List<string> Run(bool deleteData)
    {
        var left = new List<string>();
        EndPrograms();
        RemoveShortcut(left);
        RemoveKeys();
        Files.Delete(Path.Combine(root, "versions"), left);
        foreach (string name in OwnFiles)
            Files.Delete(Path.Combine(root, name), left);
        string cli = Path.Combine(root, "cli");
        Files.Delete(Path.Combine(cli, "chilli-cli.exe"), left);
        Files.Delete(Path.Combine(cli, "chilli-cli.exe.old"), left);
        try
        {
            if (Directory.Exists(cli) && !Directory.EnumerateFileSystemEntries(cli).Any())
                Directory.Delete(cli);
        }
        catch { } // an empty folder stays
        try
        {
            if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
                Directory.Delete(root);
        }
        catch { } // an empty folder stays
        if (deleteData)
            foreach (string dir in DataFolders)
                Files.Delete(dir, left);
        return left;
    }

    // the window is asked first; then every program whose file is inside this installation is ended
    void EndPrograms()
    {
        foreach (var p in Running())
            if (p.Window != IntPtr.Zero)
                Procs.AskToClose(p);
        for (int i = 0; i < CloseSteps && Running().Any(p => p.Window != IntPtr.Zero); i++)
            Thread.Sleep(StepMs);
        LidBack();
        foreach (var p in Procs.Under(Path.Combine(root, "versions")))
            try
            {
                using (var process = Process.GetProcessById(p.Id))
                {
                    process.Kill();
                    process.WaitForExit(EndMs);
                }
            }
            catch { } // it has ended by itself
    }

    // Chilli may have changed what Windows does when the lid closes (app/LidAwake.cs); without Chilli nobody puts it back
    void LidBack()
    {
        try
        {
            string exe = Path.Combine(root, "versions", Install.ReadName(Path.Combine(root, "current.txt")) ?? "", "bin", "Chilli.exe");
            if (!File.Exists(Path.Combine(Places.Local, "Chilli", "lid-before.json")) || !File.Exists(exe))
                return;
            using (var p = Process.Start(new ProcessStartInfo(exe, "--lid-restore") { UseShellExecute = false }))
                p.WaitForExit(EndMs);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException || e is IOException) { }
    }

    void RemoveShortcut(List<string> left)
    {
        try
        {
            string file = Path.Combine(Places.StartMenu, "Chilli.lnk");
            if (File.Exists(file) && Shortcut.Target(file).StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                File.Delete(file);
        }
        catch (Exception ex)
        {
            left.Add("Start menu entry (" + ex.Message + ")");
        }
    }

    void RemoveKeys()
    {
        using (var user = Places.User())
        {
            foreach (string key in MenuKeys)
                try
                {
                    string command;
                    using (var k = user.OpenSubKey(key + "\\command"))
                        command = k?.GetValue("") as string;
                    if (command != null && command.IndexOf(root + "\\", StringComparison.OrdinalIgnoreCase) >= 0)
                        user.DeleteSubKeyTree(key, false);
                }
                catch { } // the menu entry stays; it then says that the program is missing
            user.DeleteSubKeyTree(Install.UninstallKey, false);
        }
    }
}

static class Files
{
    const int Tries = 12,
        ShortWaitMs = 50,
        WaitMs = 500;

    // Deletes a file or folder; a link is removed, never followed. What could not be deleted goes into left (null = not important).
    public static void Delete(string p, List<string> left)
    {
        for (int i = 1; i <= Tries; i++)
        {
            try
            {
                if (Directory.Exists(p))
                    Tree(p);
                else if (File.Exists(p))
                {
                    File.SetAttributes(p, FileAttributes.Normal);
                    File.Delete(p);
                }
                return;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (i == Tries)
                    left?.Add(p + " (" + ex.Message + ")");
                else
                    Thread.Sleep(left == null ? ShortWaitMs : WaitMs);
            }
        }
    }

    static void Tree(string dir)
    {
        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
        {
            foreach (var f in Directory.GetFiles(dir))
            {
                if ((File.GetAttributes(f) & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(f, FileAttributes.Normal);
                File.Delete(f);
            }
            foreach (string sub in Directory.GetDirectories(dir))
                Tree(sub);
        }
        Directory.Delete(dir, false);
    }

    public static long Size(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch
        {
            return 0;
        }
    }
}

static class Procs
{
    const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000,
        WM_CLOSE = 0x10,
        MaxImagePath = 2000;

    public struct P
    {
        public int Id;
        public string Image;
        public IntPtr Window;
    }

    [DllImport("kernel32", SetLastError = true)]
    static extern IntPtr OpenProcess(int a, bool i, int pid);

    [DllImport("kernel32")]
    static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);

    [DllImport("user32")]
    static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    // like the X of the window: it may still ask about unsaved files
    public static void AskToClose(P p)
    {
        PostMessage(p.Window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    // processes whose program file is below dir (by full path, never by name)
    public static List<P> Under(string dir)
    {
        var res = new List<P>();
        dir = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                if (
                    !p.ProcessName.StartsWith("chilli", StringComparison.OrdinalIgnoreCase)
                    && !p.ProcessName.Equals("createdump", StringComparison.OrdinalIgnoreCase)
                )
                    continue;
                IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                if (h == IntPtr.Zero)
                    continue;
                try
                {
                    var s = new StringBuilder(MaxImagePath);
                    int n = s.Capacity;
                    if (QueryFullProcessImageName(h, 0, s, ref n) && s.ToString().StartsWith(dir, StringComparison.OrdinalIgnoreCase))
                        res.Add(
                            new P
                            {
                                Id = p.Id,
                                Image = s.ToString(),
                                Window = p.MainWindowHandle,
                            }
                        );
                }
                catch { } // it just ended
                finally
                {
                    CloseHandle(h);
                }
            }
        return res;
    }
}

// Start menu entry through the shell's Unicode interface (WScript.Shell cannot write paths outside the Windows code page)
static class Shortcut
{
    const short VT_LPWSTR = 31;
    const int SLGP_RAWPATH = 4,
        MaxTarget = 2000;

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, IntPtr fd, int f);
        void GetIDList(out IntPtr p);
        void SetIDList(IntPtr p);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short h);
        void SetHotkey(short h);
        void GetShowCmd(out int c);
        void SetShowCmd(int c);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, out int i);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, int r);
        void Resolve(IntPtr h, int f);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct Key
    {
        public Guid Id;
        public int Pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Var
    {
        public short Vt,
            a,
            b,
            c;
        public IntPtr P,
            P2;
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    interface IPropertyStore
    {
        void GetCount(out int n);
        void GetAt(int i, out Key k);
        void GetValue(ref Key k, out Var v);
        void SetValue(ref Key k, ref Var v);
        void Commit();
    }

    public static void Create(string lnk, string target)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(target);
        link.SetWorkingDirectory(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        link.SetDescription("Terminal for AI agents. Sessions keep running when the window closes.");
        link.SetIconLocation(target, 0);
        // the same id as the program's window, so a pinned taskbar button starts this entry (and so always the current version)
        var k = new Key { Id = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };
        var v = new Var { Vt = VT_LPWSTR, P = Marshal.StringToCoTaskMemUni("Chilli.Terminal") };
        try
        {
            var properties = (IPropertyStore)link;
            properties.SetValue(ref k, ref v);
            properties.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(v.P);
        }
        ((IPersistFile)link).Save(lnk, true);
    }

    public static string Target(string lnk)
    {
        var link = (IShellLinkW)new ShellLink();
        ((IPersistFile)link).Load(lnk, 0);
        var s = new StringBuilder(MaxTarget);
        link.GetPath(s, s.Capacity, IntPtr.Zero, SLGP_RAWPATH);
        return s.ToString();
    }
}
