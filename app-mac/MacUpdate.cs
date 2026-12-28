using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

// Putting another version in place of the running app (window side: app/UpdateHost.cs). The download is unpacked into a
// folder beside the app and checked there. When the window has closed, both change places in one step of the file system, and
// the new version opens. The session host runs from its own copy (MacHostCopy.cs), so sessions are not touched.
static class MacUpdate
{
    public const string StageName = ".chilli-update",
        // in Info.plist: this version can attach to a session host that runs from a copy
        HostCopyMark = "ChilliHostCopy";
    const string ZipRoot = MacHostCopy.AppName + "/";
    const int MaxEntries = 20000,
        PlistMs = 20000;
    const long MaxUnpacked = 1500L << 20;
    const uint RenameSwap = 0x2; // RENAME_SWAP of renamex_np(2)

    // waits up to a minute for this window to end, then opens the new one. The values are arguments, never part of the text.
    const string Reopen =
        "n=0; while /bin/kill -0 \"$1\" 2>/dev/null && [ $n -lt 300 ]; do /bin/sleep 0.2; n=$((n+1)); done; shift; exec \"$@\"";

    [DllImport("libc", SetLastError = true)]
    static extern int renamex_np(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string from,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string to,
        uint flags
    );

    sealed class Waiting
    {
        public string App,
            Staged,
            Version,
            Digest;
        public Func<bool> Idle; // null = sessions may run
        public Action Before;
    }

    static Waiting waiting;

    // one update and the closing it asked for
    public sealed class CloseWatch
    {
        bool asked;

        // Called at every try to close: asks = the window will ask about unsaved work first; answered = the user said "close"
        // to such a question. False = the closing the update asked for was not carried out.
        public bool Stays(bool asks, bool answered)
        {
            if (!asks)
                return !asked || answered;
            bool first = !asked;
            asked = true;
            return first;
        }
    }

    // No session: the session host (and this window) are in the list and no process is, or may be, a child of the host.
    public static bool Idle(IReadOnlyCollection<(int Pid, int Parent)> all, int self, int host)
    {
        return all != null
            && host > 0
            && all.Any(p => p.Pid == self)
            && all.Any(p => p.Pid == host)
            && !all.Any(p => p.Parent == host || p.Parent < 0);
    }

    static string Digest(string app)
    {
        using (var f = File.OpenRead(MacHostCopy.ExeOf(app)))
            return Convert.ToHexString(SHA256.HashData(f));
    }

    static string StageOf(string app)
    {
        return Path.Combine(Path.GetDirectoryName(app), StageName);
    }

    // Why the app at this place cannot be replaced, or null.
    public static string PlaceRefusal(string app)
    {
        if (app == null)
            return "This Chilli does not run from an app, so it cannot update itself.";
        if (app.Contains("/AppTranslocation/", StringComparison.Ordinal))
            return "macOS runs this Chilli from a temporary place. Choose \"Quit and End All Sessions\", move Chilli Terminal into "
                + "Applications, open it again, then update.";
        if (new DirectoryInfo(app).LinkTarget != null)
            return "The app is a link to another place, so it was not replaced.";
        try
        {
            string stage = StageOf(app);
            MacHostCopy.Remove(stage);
            Os.PrivateDir(stage);
            Directory.Delete(stage);
        }
        catch (Exception)
        {
            return "Chilli may not write into "
                + Path.GetDirectoryName(app)
                + ". Move the app into a folder of yours, or download the new version by hand.";
        }
        return null;
    }

    // Why programs that run from the app forbid to replace it, or null. A session host there would lose its sessions; it is
    // never stopped from here. chilli-cli is over in a moment and holds nothing.
    public static string ProcessRefusal(string app)
    {
        var all = MacNative.Processes();
        if (!all.Any(p => p.Id == Environment.ProcessId))
            return "The running programs could not be listed, so nothing was changed.";
        foreach (var p in all)
        {
            string path = p.Id == Environment.ProcessId ? null : MacNative.PathOf(p.Id);
            if (path == null || !path.StartsWith(app + "/", StringComparison.Ordinal))
                continue;
            var words = MacNative.Words(p.Id);
            if (words != null && words.Length > 1 && words[1] == "--cli")
                continue;
            return words != null && words.Contains("--daemon")
                ? "The part of Chilli that keeps your sessions running was started from the app itself, so replacing the app would "
                    + "break it. Choose \"Quit and End All Sessions\" in the Chilli Terminal menu, open Chilli again, then update."
                : "Another program is running from the Chilli app. Close it, then update.";
        }
        return null;
    }

    // Unpacks the checked download beside the app and checks what came out. Returns the new app; current = it can attach to
    // a session host that runs from a copy. digest = its program file, compared again right before the swap.
    public static string Stage(Stream zip, string app, string version, out bool current, out string digest)
    {
        string stage = StageOf(app);
        MacHostCopy.Remove(stage);
        Os.PrivateDir(stage);
        try
        {
            zip.Position = 0;
            Unpack(zip, stage);
            string made = Path.Combine(stage, MacHostCopy.AppName);
            current = Check(made, version);
            digest = Digest(made);
            return made;
        }
        catch
        {
            MacHostCopy.Remove(stage);
            throw;
        }
    }

    // Only plain files and folders below "Chilli Terminal.app/". No link, no way out of the folder, no more than the limits.
    public static void Unpack(Stream zip, string into, long maxBytes = MaxUnpacked)
    {
        using (var a = new ZipArchive(zip, ZipArchiveMode.Read, true))
        {
            if (a.Entries.Count > MaxEntries)
                throw Bad();
            long left = maxBytes;
            foreach (var e in a.Entries)
            {
                string name = e.FullName;
                bool folder = name.EndsWith('/');
                var parts = (folder ? name.Substring(0, name.Length - 1) : name).Split('/');
                int mode = (e.ExternalAttributes >> 16) & 0xFFFF,
                    kind = mode & 0xF000;
                if (
                    !name.StartsWith(ZipRoot, StringComparison.Ordinal)
                    || parts.Any(p => p.Length == 0 || p == "." || p == ".." || p.Any(c => c == '\\' || char.IsControl(c)))
                    || kind != 0 && kind != (folder ? 0x4000 : 0x8000)
                )
                    throw Bad();
                string target = Path.Combine(into, Path.Combine(parts));
                if (folder)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var from = e.Open())
                using (var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    UpdateCore.Copy(from, to, left, null, CancellationToken.None).GetAwaiter().GetResult();
                    left -= to.Length;
                }
                File.SetUnixFileMode(
                    target,
                    UnixFileMode.UserRead
                        | UnixFileMode.UserWrite
                        | UnixFileMode.GroupRead
                        | UnixFileMode.OtherRead
                        | ((mode & 0x49) != 0 ? UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute : 0)
                );
            }
        }
    }

    static InvalidDataException Bad()
    {
        return new InvalidDataException("The download does not have the form of a Chilli app, so it was not used.");
    }

    // The app is Chilli, of the wanted version, and its signature holds every file. Returns whether it has the mark.
    public static bool Check(string app, string version)
    {
        string plist = Path.Combine(app, "Contents", "Info.plist");
        if (
            !File.Exists(plist)
            || !File.Exists(MacHostCopy.ExeOf(app))
            || MacHostCopy.Run("/usr/bin/plutil", PlistMs, out string json, "-convert", "json", "-o", "-", plist) != 0
        )
            throw Bad();
        bool current;
        using (var d = JsonDocument.Parse(json))
        {
            string Text(string k) =>
                d.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (Text("CFBundleIdentifier") != MacHostCopy.BundleId)
                throw new InvalidDataException("The download is another app, so it was not used.");
            if (Text("CFBundleShortVersionString") != version)
                throw new InvalidDataException("The download is not version " + version + ".");
            current = d.RootElement.TryGetProperty(HostCopyMark, out _);
        }
        if (!MacHostCopy.Signed(app))
            throw new InvalidDataException("The signature of the download is broken, so it was not used.");
        return current;
    }

    // Both change places in one step: at every moment there is a whole app at the old place.
    public static void Swap(string a, string b)
    {
        if (renamex_np(a, b, RenameSwap) != 0)
            throw new IOException("macOS did not let Chilli replace the app (error " + Marshal.GetLastWin32Error() + ").");
    }

    // Remembers what Finish has to do. The swap is tried once here, both ways, so that a refusal of macOS is told now.
    public static void Prepare(string app, string staged, string version, string digest, Func<bool> idle, Action before)
    {
        Swap(staged, app);
        Swap(staged, app);
        waiting = new Waiting
        {
            App = app,
            Staged = staged,
            Version = version,
            Digest = digest,
            Idle = idle,
            Before = before,
        };
    }

    // the closing was cancelled: nothing is installed
    public static void Cancel()
    {
        var w = waiting;
        waiting = null;
        try
        {
            if (w != null)
                MacHostCopy.Remove(StageOf(w.App));
        }
        catch { } // it goes at the next start
    }

    // The new app in place of the old one. Everything that fails leaves, or puts back, the old one.
    public static void Replace(string app, string staged, string version, string digest, Func<bool> idle = null)
    {
        const string Running = "A session was started meanwhile, so the older version was not put in.";
        string busy = ProcessRefusal(app);
        if (busy != null)
            throw new InvalidOperationException(busy);
        Check(staged, version);
        if (idle != null && !idle())
            throw new InvalidOperationException(Running);
        if (Digest(staged) != digest)
            throw new InvalidDataException("The unpacked download changed after its check, so it was not used.");
        Swap(staged, app);
        try
        {
            Check(app, version);
            if (idle != null && !idle())
                throw new InvalidOperationException(Running);
        }
        catch
        {
            Swap(staged, app);
            throw;
        }
    }

    // When the window has closed (MacProgram.cs). wanted = the closing was the one the update asked for. Nothing else of
    // Chilli is loaded after the swap: this process still has the old version in memory.
    public static void Finish(bool wanted)
    {
        var w = waiting;
        waiting = null;
        if (w == null || !wanted)
            return;
        try
        {
            Replace(w.App, w.Staged, w.Version, w.Digest, w.Idle);
            w.Before?.Invoke();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("update not installed: " + ex.Message);
            try
            {
                File.AppendAllText(
                    Path.Combine(Profile.LocalDir, "update.log"),
                    DateTime.Now.ToString("s") + " version " + w.Version + " was not installed: " + ex.Message + "\n"
                );
            }
            catch { } // the old version opens again, which says enough
        }
        Open(w.App);
    }

    static void Open(string app)
    {
        var info = new System.Diagnostics.ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = Os.Neutral };
        // a test profile lives in the environment, which "open" would not pass on
        var start = Profile.Name.Length == 0 ? new[] { "/usr/bin/open", app } : new[] { MacHostCopy.ExeOf(app) };
        foreach (string a in new[] { "-c", Reopen, "chilli-reopen", Environment.ProcessId.ToString() }.Concat(start))
            info.ArgumentList.Add(a);
        System.Diagnostics.Process.Start(info)?.Dispose();
    }

    // at the start of a window: the version that was replaced is removed
    public static void Tidy(string app)
    {
        try
        {
            if (app != null && Directory.Exists(StageOf(app)) && ProcessRefusal(StageOf(app)) == null)
                MacHostCopy.Remove(StageOf(app));
        }
        catch { } // it goes at the next update
    }
}
