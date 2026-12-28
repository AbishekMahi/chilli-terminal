#if MAC
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Principal;
using System.Threading;

// Updating inside the Mac app (app-mac/MacUpdate.cs) and the session host's own copy (app-mac/MacHostCopy.cs), with small
// signed apps made for the test. Nothing outside the test folder is read or written.
static class MacUpdateTests
{
    static string tmp,
        program;
    static int made;

    static bool Throws(Action a)
    {
        try
        {
            a();
            return false;
        }
        catch
        {
            return true;
        }
    }

    static void Sh(string program, params string[] args)
    {
        if (MacHostCopy.Run(program, 60000, out _, args) != 0)
            throw new IOException(program + " " + string.Join(' ', args));
    }

    static string Fresh()
    {
        return Directory.CreateDirectory(Path.Combine(tmp, "d" + ++made)).FullName;
    }

    // a signed app whose program only waits
    static string App(string dir, string version, string id = MacHostCopy.BundleId, bool mark = true, string name = "Chilli Terminal.app")
    {
        string app = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.Combine(app, "Contents", "MacOS"));
        Directory.CreateDirectory(Path.Combine(app, "Contents", "Resources"));
        File.Copy(program, MacHostCopy.ExeOf(app), true);
        File.WriteAllText(Path.Combine(app, "Contents", "Resources", "version.txt"), version);
        File.WriteAllText(
            Path.Combine(app, "Contents", "Info.plist"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><plist version=\"1.0\"><dict>"
                + "<key>CFBundleExecutable</key><string>Chilli</string>"
                + "<key>CFBundleIdentifier</key><string>"
                + id
                + "</string><key>CFBundleShortVersionString</key><string>"
                + version
                + "</string>"
                + (mark ? "<key>ChilliHostCopy</key><true/>" : "")
                + "</dict></plist>"
        );
        Sh("/usr/bin/codesign", "-f", "-s", "-", app);
        return app;
    }

    static string Said(string app)
    {
        return File.ReadAllText(Path.Combine(app, "Contents", "Resources", "version.txt"));
    }

    static Process Start(string exe, params string[] args)
    {
        var i = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args)
            i.ArgumentList.Add(a);
        var p = Process.Start(i);
        for (int n = 0; n < 100 && MacNative.PathOf(p.Id) != exe; n++)
            Thread.Sleep(20);
        return p;
    }

    static void Stop(Process p)
    {
        p.Kill();
        p.WaitForExit(5000);
        p.Dispose();
    }

    // a zip made by hand; mode = the Unix mode written into the entry
    static MemoryStream Zip(params (string name, string text, int mode)[] entries)
    {
        var m = new MemoryStream();
        using (var a = new ZipArchive(m, ZipArchiveMode.Create, true))
            foreach (var (name, text, mode) in entries)
            {
                var e = a.CreateEntry(name);
                e.ExternalAttributes = mode << 16;
                if (!name.EndsWith('/'))
                    using (var w = new StreamWriter(e.Open()))
                        w.Write(text);
            }
        m.Position = 0;
        return m;
    }

    static bool Refused(params (string name, string text, int mode)[] entries)
    {
        string into = Fresh();
        return Throws(() => MacUpdate.Unpack(Zip(entries), into))
            && Directory.GetFiles(tmp, "evil*", SearchOption.AllDirectories).Length == 0;
    }

    static MemoryStream Zipped(string app)
    {
        string zip = Path.Combine(Fresh(), "app.zip");
        Sh("/usr/bin/ditto", "-c", "-k", "--keepParent", "--norsrc", app, zip);
        return new MemoryStream(File.ReadAllBytes(zip));
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        tmp = GitTrust.Final(Directory.CreateTempSubdirectory("chilli-upd").FullName, out _);
        try
        {
            program = Path.Combine(tmp, "waits");
            File.WriteAllText(program + ".c", "#include <unistd.h>\nint main(void) { sleep(60); return 0; }\n");
            Sh("/usr/bin/clang", "-o", program, program + ".c");
            Copy(T);
            Unpacking(T);
            Checking(T);
            Replacing(T);
        }
        finally
        {
            try
            {
                Directory.Delete(tmp, true);
            }
            catch { }
        }
    }

    static void Copy(Action<string, Func<bool>> T)
    {
        string app = App(Fresh(), "1.2.3"),
            root = Path.Combine(Fresh(), "host.noindex"),
            copy = MacHostCopy.Prepare(MacHostCopy.ExeOf(app), "1.2.3", root);
        T(
            "host copy: made below the folder, signed, named after the version",
            () =>
                copy != null
                && copy.StartsWith(root + "/1.2.3-", StringComparison.Ordinal)
                && MacHostCopy.Signed(MacHostCopy.BundleOf(copy))
                && MacHostCopy.VersionOf(copy, root) == "1.2.3"
                && MacHostCopy.Exes(root).SequenceEqual(new[] { copy })
                && (File.GetUnixFileMode(root) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) == 0
        );
        T(
            "host copy: a changed copy is thrown away and made again",
            () =>
            {
                string extra = Path.Combine(MacHostCopy.BundleOf(copy), "Contents", "Resources", "version.txt");
                File.WriteAllText(extra, "changed");
                return MacHostCopy.Prepare(MacHostCopy.ExeOf(app), "1.2.3", root) == copy && File.ReadAllText(extra) == "1.2.3";
            }
        );
        T(
            "host copy: nothing from a broken app, and nothing from a program that is in no app",
            () =>
            {
                string bad = App(Fresh(), "1.2.4");
                File.WriteAllText(Path.Combine(bad, "Contents", "Resources", "added"), "x");
                return MacHostCopy.Prepare(MacHostCopy.ExeOf(bad), "1.2.4", root) == null
                    && MacHostCopy.Prepare(program, "1.2.4", root) == null;
            }
        );
        // the last call made room for another version: this one again
        copy = MacHostCopy.Prepare(MacHostCopy.ExeOf(app), "1.2.3", root);
        T(
            "host copy: only the exact place counts",
            () =>
                !MacHostCopy.IsCopy(MacHostCopy.ExeOf(app), root)
                && !MacHostCopy.IsCopy(root + "/evil/Chilli Terminal.app/Contents/MacOS/Chilli", root)
                && !MacHostCopy.IsCopy(copy.Replace("/Chilli Terminal.app", "/x/Chilli Terminal.app"), root)
                && !MacHostCopy.IsCopy(copy.Replace("Chilli Terminal.app", "Other.app"), root)
                && !MacHostCopy.IsCopy(copy + "x", root)
                && !MacHostCopy.IsCopy(null, root)
        );
        T(
            "host copy: the window is taken from the start words of a copy only",
            () =>
            {
                string window = MacHostCopy.ExeOf(app),
                    word = MacHostCopy.WindowArgument + window;
                return MacHostCopy.WindowFrom(new[] { "--daemon", word }, copy, window, root) == window
                    && MacHostCopy.WindowFrom(new[] { "--daemon", word }, window, window, root) == null
                    && MacHostCopy.WindowFrom(new[] { "--daemon" }, copy, window, root) == null
                    && MacHostCopy.WindowFrom(new[] { MacHostCopy.WindowArgument + program }, copy, program, root) == null
                    && MacHostCopy.WindowFrom(new[] { word.Replace("/Contents/", "/../x.app/Contents/") }, copy, window, root) == null;
            }
        );
        T(
            "host copy: start words are refused when that program did not start the host, or its parent is gone",
            () =>
            {
                var words = new[] { "--daemon", MacHostCopy.WindowArgument + MacHostCopy.ExeOf(app) };
                return MacHostCopy.WindowFrom(words, copy, "/sbin/launchd", root) == null
                    && MacHostCopy.WindowFrom(words, copy, program, root) == null
                    && MacHostCopy.WindowFrom(words, copy, null, root) == null;
            }
        );
        T(
            "host copy: a parent that is not this build, or whose app was changed, is refused",
            () =>
            {
                string other = App(Fresh(), "1.2.3", "com.example.evil"),
                    changed = App(Fresh(), "1.2.3");
                File.WriteAllText(Path.Combine(changed, "Contents", "Resources", "added"), "x");
                return new[] { other, changed }.All(x =>
                    MacHostCopy.WindowFrom(new[] { MacHostCopy.WindowArgument + MacHostCopy.ExeOf(x) }, copy, MacHostCopy.ExeOf(x), root)
                    == null
                );
            }
        );
        T(
            "host copy: started by a program that its words do not name, it ends at once",
            () =>
            {
                // the real start of a host copy is in tests/test-mac-update.js; here only the place rule
                return MacHostCopy.InCopyFolder(copy, root)
                    && !MacHostCopy.InCopyFolder(MacHostCopy.ExeOf(app), root)
                    && !MacHostCopy.InCopyFolder(root + "x/Chilli", root);
            }
        );
        T(
            "host copy: the installed app counts only when the window's file is gone",
            () =>
            {
                string given = MacHostCopy.ExeOf(App(Fresh(), "1.2.3")),
                    installed = MacHostCopy.ExeOf(App(Fresh(), "1.2.3")),
                    elsewhere = MacHostCopy.ExeOf(App(Fresh(), "1.2.3"));
                var places = new[] { installed };
                bool before = MacHostCopy.Admits(given, given, places) && !MacHostCopy.Admits(given, installed, places);
                File.Delete(given);
                return before
                    && MacHostCopy.Admits(given, installed, places)
                    && !MacHostCopy.Admits(given, elsewhere, places)
                    && !MacHostCopy.Admits(null, installed, places)
                    && MacHostCopy
                        .InstallExes("/h")
                        .SequenceEqual(
                            new[]
                            {
                                "/Applications/Chilli Terminal.app/Contents/MacOS/Chilli",
                                "/h/Applications/Chilli Terminal.app/Contents/MacOS/Chilli",
                            }
                        );
            }
        );
        T(
            "host copy: none for an app that macOS runs from a temporary place",
            () =>
            {
                string moved = App(Directory.CreateDirectory(Fresh() + "/AppTranslocation/x").FullName, "1.2.3"),
                    other = Path.Combine(Fresh(), "host.noindex");
                return MacHostCopy.Prepare(MacHostCopy.ExeOf(moved), "1.2.3", other) == null && !Directory.Exists(other);
            }
        );
        T(
            "host copy: a linked folder of copies is not trusted",
            () =>
            {
                string link = Path.Combine(Fresh(), "host.noindex");
                Directory.CreateSymbolicLink(link, root);
                return !MacHostCopy.IsCopy(copy, link)
                    && MacHostCopy.Exes(link).Count == 0
                    && MacHostCopy.Prepare(MacHostCopy.ExeOf(app), "1.2.3", link) == null;
            }
        );
        T(
            "host copy: a program that does not fit the name of its folder is not trusted",
            () =>
            {
                string dir = Path.Combine(root, "1.2.3-" + new string('0', 32)),
                    fake = App(Directory.CreateDirectory(dir).FullName, "1.2.3");
                bool refused =
                    !MacHostCopy.IsCopy(MacHostCopy.ExeOf(fake), root) && !MacHostCopy.Exes(root).Contains(MacHostCopy.ExeOf(fake));
                Directory.Delete(dir, true);
                return refused;
            }
        );
        T(
            "host copy: a changed copy that a program runs from is left, and none is used",
            () =>
            {
                var running = Start(copy);
                try
                {
                    string extra = Path.Combine(MacHostCopy.BundleOf(copy), "Contents", "Resources", "added");
                    File.WriteAllText(extra, "x");
                    bool left = MacHostCopy.Prepare(MacHostCopy.ExeOf(app), "1.2.3", root) == null && File.Exists(extra);
                    File.Delete(extra);
                    return left && !running.HasExited;
                }
                finally
                {
                    Stop(running);
                }
            }
        );
        T(
            "host copy: it admits the window it was started by, and itself no more",
            () =>
            {
                var me = new MacUser(MacNative.getuid());
                var f = new PipeTrust.Facts
                {
                    Pid = 1,
                    User = me,
                    Image = MacHostCopy.ExeOf(app),
                };
                try
                {
                    MacHostCopy.WindowExe = MacHostCopy.ExeOf(app);
                    bool window = PipeTrust.CheckWindowClient(f, me) == null;
                    f.Image = copy;
                    return window && PipeTrust.CheckWindowClient(f, me) != null;
                }
                finally
                {
                    MacHostCopy.WindowExe = null;
                }
            }
        );
        T(
            "host copy: it asks only the window it was started by before chilli-cli may type",
            () =>
            {
                try
                {
                    MacHostCopy.WindowExe = MacHostCopy.ExeOf(app);
                    return PipeTrust.AppExes(AppContext.BaseDirectory).SequenceEqual(new[] { MacHostCopy.ExeOf(app) });
                }
                finally
                {
                    MacHostCopy.WindowExe = null;
                }
            }
        );
        T(
            "host copy: an old one stays while a program runs from it, then goes",
            () =>
            {
                string next = App(Fresh(), "1.3.0");
                copy = MacHostCopy.Prepare(MacHostCopy.ExeOf(app), "1.2.3", root);
                var old = Start(copy);
                bool kept;
                try
                {
                    MacHostCopy.Prepare(MacHostCopy.ExeOf(next), "1.3.0", root);
                    kept = File.Exists(copy);
                }
                finally
                {
                    Stop(old);
                }
                MacHostCopy.Prepare(MacHostCopy.ExeOf(next), "1.3.0", root);
                return kept && !File.Exists(copy) && MacHostCopy.Exes(root).Count == 1;
            }
        );
    }

    static void Unpacking(Action<string, Func<bool>> T)
    {
        const int File_ = 0x81A4,
            Run = 0x81ED,
            Link = 0xA1FF;
        const string Top = "Chilli Terminal.app/";
        T(
            "unpack: files and folders, programs stay programs",
            () =>
            {
                string into = Fresh();
                MacUpdate.Unpack(Zip((Top, "", 0x41ED), (Top + "Contents/a", "A", File_), (Top + "run", "B", Run)), into);
                return File.ReadAllText(into + "/" + Top + "Contents/a") == "A"
                    && (File.GetUnixFileMode(into + "/" + Top + "run") & UnixFileMode.UserExecute) != 0
                    && (File.GetUnixFileMode(into + "/" + Top + "Contents/a") & UnixFileMode.UserExecute) == 0;
            }
        );
        T("unpack: a path that leads out is refused", () => Refused((Top + "../evil", "x", File_)));
        T("unpack: a path that starts at the root is refused", () => Refused(("/tmp/evil", "x", File_)));
        T("unpack: a file beside the app is refused", () => Refused(("evil", "x", File_)));
        T("unpack: a backslash in a name is refused", () => Refused((Top + "..\\evil", "x", File_)));
        T("unpack: a link is refused", () => Refused((Top + "evil-link", "/etc", Link)));
        T("unpack: the same name twice is refused", () => Refused((Top + "a", "1", File_), (Top + "a", "2", File_)));
        T(
            "unpack: more than the limit is refused",
            () =>
                Throws(
                    () =>
                        MacUpdate.Unpack(
                            Zip((Top + "a", new string('a', 600), File_), (Top + "b", new string('b', 600), File_)),
                            Fresh(),
                            1000
                        )
                )
        );
    }

    static void Checking(Action<string, Func<bool>> T)
    {
        T("check: a whole app of the wanted version", () => MacUpdate.Check(App(Fresh(), "1.4.0"), "1.4.0"));
        T(
            "check: a version from before the host copies is told apart",
            () => !MacUpdate.Check(App(Fresh(), "1.4.0", mark: false), "1.4.0")
        );
        T("check: another version is refused", () => Throws(() => MacUpdate.Check(App(Fresh(), "1.4.1"), "1.4.0")));
        T("check: another app is refused", () => Throws(() => MacUpdate.Check(App(Fresh(), "1.4.0", "com.example.evil"), "1.4.0")));
        T(
            "check: a changed or added file is refused",
            () =>
            {
                string a = App(Fresh(), "1.4.0"),
                    b = App(Fresh(), "1.4.0");
                File.WriteAllText(Path.Combine(a, "Contents", "Resources", "version.txt"), "x");
                File.WriteAllText(Path.Combine(b, "Contents", "Resources", "added"), "x");
                return Throws(() => MacUpdate.Check(a, "1.4.0")) && Throws(() => MacUpdate.Check(b, "1.4.0"));
            }
        );
        T(
            "check: an unsigned app is refused",
            () =>
            {
                string a = App(Fresh(), "1.4.0");
                Sh("/usr/bin/codesign", "--remove-signature", a);
                return Throws(() => MacUpdate.Check(a, "1.4.0"));
            }
        );
    }

    static void Replacing(Action<string, Func<bool>> T)
    {
        T(
            "replace: the download of a zip takes the place of the app, and back",
            () =>
            {
                string app = App(Fresh(), "1.0.0"),
                    staged = MacUpdate.Stage(Zipped(App(Fresh(), "2.0.0")), app, "2.0.0", out bool current, out string digest);
                MacUpdate.Replace(app, staged, "2.0.0", digest);
                bool up = current && Said(app) == "2.0.0" && Said(staged) == "1.0.0";
                MacUpdate.Tidy(app);
                staged = MacUpdate.Stage(Zipped(App(Fresh(), "1.0.0")), app, "1.0.0", out _, out digest);
                MacUpdate.Replace(app, staged, "1.0.0", digest);
                return up && Said(app) == "1.0.0" && !Throws(() => MacUpdate.Check(app, "1.0.0"));
            }
        );
        T(
            "replace: a download that fails its check leaves the app and no rest",
            () =>
            {
                string app = App(Fresh(), "1.0.0");
                return Throws(() => MacUpdate.Stage(Zipped(App(Fresh(), "2.0.1")), app, "2.0.0", out _, out _))
                    && Said(app) == "1.0.0"
                    && !Directory.Exists(Path.Combine(Path.GetDirectoryName(app), MacUpdate.StageName));
            }
        );
        T(
            "replace: a download changed after its check is not put in",
            () =>
            {
                string app = App(Fresh(), "1.0.0"),
                    staged = MacUpdate.Stage(Zipped(App(Fresh(), "2.0.0")), app, "2.0.0", out _, out string digest);
                File.WriteAllText(Path.Combine(staged, "Contents", "Resources", "version.txt"), "evil");
                return Throws(() => MacUpdate.Replace(app, staged, "2.0.0", digest)) && Said(app) == "1.0.0";
            }
        );
        T(
            "replace: a download signed again after its check is not put in",
            () =>
            {
                string app = App(Fresh(), "1.0.0"),
                    staged = MacUpdate.Stage(Zipped(App(Fresh(), "2.0.0")), app, "2.0.0", out _, out string digest);
                // another program with a whole signature of its own
                File.Copy("/usr/bin/true", MacHostCopy.ExeOf(staged), true);
                Sh("/usr/bin/codesign", "-f", "-s", "-", staged);
                return MacUpdate.Check(staged, "2.0.0")
                    && Throws(() => MacUpdate.Replace(app, staged, "2.0.0", digest))
                    && Said(app) == "1.0.0";
            }
        );
        T(
            "replace: a session started before or during the swap stops an older version",
            () =>
            {
                string app = App(Fresh(), "2.0.0"),
                    staged = MacUpdate.Stage(Zipped(App(Fresh(), "1.0.0")), app, "1.0.0", out _, out string digest);
                int asked = 0;
                bool before = Throws(() => MacUpdate.Replace(app, staged, "1.0.0", digest, () => false)) && Said(app) == "2.0.0";
                bool during = Throws(() => MacUpdate.Replace(app, staged, "1.0.0", digest, () => ++asked == 1));
                return before && during && asked == 2 && Said(app) == "2.0.0" && Said(staged) == "1.0.0";
            }
        );
        T(
            "idle: only when the list is there, holds this window and the host, and nothing is or may be its child",
            () =>
            {
                (int, int)[] none = { (10, 1), (20, 10), (30, 1) };
                return MacUpdate.Idle(none, 10, 30)
                    && !MacUpdate.Idle(null, 10, 30)
                    && !MacUpdate.Idle(new (int, int)[0], 10, 30)
                    && !MacUpdate.Idle(none, 11, 30)
                    && !MacUpdate.Idle(none, 10, 31)
                    && !MacUpdate.Idle(none, 10, 0)
                    && !MacUpdate.Idle(new[] { (10, 1), (30, 1), (40, 30) }, 10, 30)
                    && !MacUpdate.Idle(new[] { (10, 1), (30, 1), (40, -1) }, 10, 30);
            }
        );
        T(
            "idle: the list of this Mac names every parent, and a child counts",
            () =>
            {
                var waits = Start(program);
                try
                {
                    var all = MacNative.Parents();
                    return all.Contains((waits.Id, Environment.ProcessId))
                        && all.All(p => p.Parent >= 0)
                        && MacUpdate.Idle(all, Environment.ProcessId, waits.Id)
                        && !MacUpdate.Idle(all, waits.Id, Environment.ProcessId);
                }
                finally
                {
                    Stop(waits);
                }
            }
        );
        T(
            "cancel: a closing that was not carried out ends the update",
            () =>
            {
                MacUpdate.CloseWatch New() => new MacUpdate.CloseWatch();
                var direct = New();
                var answered = New();
                var later = New();
                var again = New();
                return direct.Stays(false, false)
                    && answered.Stays(true, false)
                    && answered.Stays(false, true)
                    && later.Stays(true, false)
                    && !later.Stays(false, false)
                    && again.Stays(true, false)
                    && !again.Stays(true, false);
            }
        );
        T(
            "replace: a session host that runs from the app stops it, and is not touched",
            () =>
            {
                string app = App(Fresh(), "1.0.0"),
                    staged = MacUpdate.Stage(Zipped(App(Fresh(), "2.0.0")), app, "2.0.0", out _, out string digest);
                var host = Start(MacHostCopy.ExeOf(app), "--daemon");
                try
                {
                    return MacUpdate.ProcessRefusal(app)?.Contains("Quit and End All Sessions") == true
                        && Throws(() => MacUpdate.Replace(app, staged, "2.0.0", digest))
                        && Said(app) == "1.0.0"
                        && !host.HasExited;
                }
                finally
                {
                    Stop(host);
                }
            }
        );
        T(
            "replace: chilli-cli does not stop it, another program from the app does",
            () =>
            {
                string app = App(Fresh(), "1.0.0");
                var cli = Start(MacHostCopy.ExeOf(app), "--cli", "events", "a \"b\"");
                bool free;
                try
                {
                    free = MacUpdate.ProcessRefusal(app) == null;
                }
                finally
                {
                    Stop(cli);
                }
                var window = Start(MacHostCopy.ExeOf(app));
                try
                {
                    return free && MacUpdate.ProcessRefusal(app) != null;
                }
                finally
                {
                    Stop(window);
                }
            }
        );
        T(
            "replace: a place that cannot be replaced is told",
            () =>
            {
                string dir = Fresh(),
                    app = App(dir, "1.0.0"),
                    link = Path.Combine(Fresh(), "Chilli Terminal.app");
                Directory.CreateSymbolicLink(link, app);
                File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                try
                {
                    return MacUpdate.PlaceRefusal(app) != null
                        && MacUpdate.PlaceRefusal(link) != null
                        && MacUpdate.PlaceRefusal(null) != null
                        && MacUpdate.PlaceRefusal("/private/var/folders/x/AppTranslocation/y/d/Chilli Terminal.app") != null
                        && MacUpdate.PlaceRefusal(App(Fresh(), "1.0.0")) == null;
                }
                finally
                {
                    File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
        );
    }
}
#endif
