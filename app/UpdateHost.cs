using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Updates, window side: the list of versions, and "Restart and update" (page: web/updates.js). On a Mac the downloaded app
// takes the place of this one (app-mac/MacUpdate.cs); the rest of this note is about Windows.
// The setup file puts the new version into its own folder next to this one, so running sessions are not touched: only the
// window closes and opens again. The background part follows later through "Finish update" (web/start.js).
// The newest version can be downloaded ahead of time (app/UpdateAhead.cs): the click then only checks and installs it.
partial class MainForm
{
    const int DownloadMinutes = 30,
        RelaunchMinutes = 3,
        AheadPauseMinutes = 60,
        SetupMs = 5 * 60 * 1000;

    // 1 while an update runs
    int updating;

    // one download at a time; the one ahead of time gives way to the click
    readonly SemaphoreSlim downloading = new SemaphoreSlim(1, 1);
    CancellationTokenSource aheadStop = new CancellationTokenSource();
    DateTime aheadFailed;
    static DateTime relaunchUntil;
    static string relaunchExe;

    // The program to start after this window has closed; null when nothing was installed or the closing was cancelled
    // long ago.
    public static string TakeRelaunch()
    {
        string e = DateTime.UtcNow < relaunchUntil ? relaunchExe : null;
        relaunchExe = null;
        return e;
    }

    void OnUpdate(JsonElement r)
    {
        switch (Str(r, "op"))
        {
            case "list":
                // ahead: the page's two switches (daily check and download ahead of time) are on
                bool ahead = IsTrue(r, "ahead"),
                    byHand = IsTrue(r, "hand");
                Task.Run(async () =>
                {
                    try
                    {
                        var list = await UpdateCore.List();
                        string command = UpdateCommand(out string blocked);
                        PostLater(
                            new
                            {
                                t = "updateList",
                                ok = true,
                                version = AppVersion,
                                list,
                                blocked,
                                command,
                            }
                        );
                        if (ahead && blocked == null)
                            await DownloadAhead(UpdateAhead.Target(list, AppVersion), byHand);
                    }
                    catch (Exception ex)
                    {
                        PostLater(
                            new
                            {
                                t = "updateList",
                                ok = false,
                                version = AppVersion,
                                error = Plain(ex),
                            }
                        );
                    }
                });
                break;
            case "aheadOff":
                aheadStop.Cancel();
                Task.Run(async () =>
                {
                    await downloading.WaitAsync();
                    try
                    {
                        UpdateCore.Keep(UpdateFolder, null);
                    }
                    finally
                    {
                        downloading.Release();
                    }
                });
                break;
            case "install":
                string v = Str(r, "version");
                if (!UpdateCore.IsVersion(v) || Interlocked.Exchange(ref updating, 1) == 1)
                    break;
                Task.Run(() => InstallUpdate(v));
                break;
        }
    }

    static string Plain(Exception ex)
    {
        if (ex is OperationCanceledException)
            return "GitHub did not answer in time.";
        if (ex is HttpRequestException h)
            return h.StatusCode == HttpStatusCode.NotFound ? "No published version was found."
                : h.StatusCode == null ? "No connection to GitHub."
                : "GitHub answered with error " + (int)h.StatusCode + ".";
        return ex is JsonException ? "GitHub sent an answer that Chilli cannot read." : ex.Message;
    }

    static string UpdateFolder
    {
        get { return Path.Combine(Profile.LocalDir, "updates"); }
    }

    // Why Chilli must not update itself here (null = it may), and the command that does it instead, if there is one.
    static string UpdateCommand(out string blocked)
    {
#if MAC
        blocked = MacUpdate.PlaceRefusal(MacHostCopy.BundleOf(MacNative.PathOf(Environment.ProcessId)));
        bool brew = Directory.Exists("/opt/homebrew/Caskroom/chilli-terminal") || Directory.Exists("/usr/local/Caskroom/chilli-terminal");
        return blocked != null && brew ? UpdateAhead.Brew : null;
#else
        string command = UpdateAhead.WindowsCommand(
            System.Windows.Forms.Application.ExecutablePath,
            InstallPaths.RootOf(Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath)),
            Environment.GetEnvironmentVariable("SCOOP"),
            Environment.GetEnvironmentVariable("SCOOP_GLOBAL")
        );
        blocked =
            command == null ? null
            : command == UpdateAhead.Scoop ? "Scoop looks after this copy of Chilli."
            : "Chilli may not write into its own folder.";
        return command;
#endif
    }

    // Downloads and checks the newest version and then only offers the restart. Never on a connection that costs money, not
    // again soon after a failure (unless the user asked), and silent when anything goes wrong.
    async Task DownloadAhead(string v, bool byHand)
    {
        if (v == null)
        {
            if (!await downloading.WaitAsync(0))
                return; // a version that somebody asked for is on its way
            try
            {
                UpdateCore.Keep(UpdateFolder, null); // nothing newer: what is left over is not needed
            }
            finally
            {
                downloading.Release();
            }
            return;
        }
        if (!byHand && DateTime.UtcNow - aheadFailed < TimeSpan.FromMinutes(AheadPauseMinutes))
            return;
        // asked by hand: wait a moment for a download that was just switched off to end
        if (NetworkCost.Metered() || !await downloading.WaitAsync(byHand ? 10000 : 0))
            return;
        try
        {
            aheadStop.Dispose();
            aheadStop = new CancellationTokenSource(TimeSpan.FromMinutes(DownloadMinutes));
            using (var f = await UpdateCore.Download(v, UpdateFolder, null, aheadStop.Token))
                CheckVersion(f, v);
            PostLater(new { t = "updateReady", version = v });
        }
        catch (Exception ex)
        {
            aheadFailed = DateTime.UtcNow;
            Trace.WriteLine("update ahead: " + ex.Message);
        }
        finally
        {
            downloading.Release();
        }
    }

    // a release that carries the setup of another version must not go back a version unseen (Mac: MacUpdate.Check)
    static void CheckVersion(FileStream setup, string v)
    {
#if !MAC
        string made = FileVersionInfo.GetVersionInfo(setup.Name).ProductVersion ?? "";
        if (made.Split('+')[0] != v)
        {
            setup.Dispose();
            File.Delete(setup.Name);
            throw new InvalidOperationException("The downloaded setup is not version " + v + ".");
        }
#endif
    }

    async Task InstallUpdate(string v)
    {
        string dir = UpdateFolder;
        bool held = false,
            done = false;
        try
        {
            aheadStop.Cancel();
            await downloading.WaitAsync();
            held = true;
            UpdateCommand(out string blocked);
            if (blocked != null)
                throw new InvalidOperationException(blocked);
#if MAC
            // refused before anything is downloaded
            string app = MacHostCopy.BundleOf(MacNative.PathOf(Environment.ProcessId)),
                no = MacUpdate.PlaceRefusal(app) ?? MacUpdate.ProcessRefusal(app);
            if (no != null)
                throw new InvalidOperationException(no);
#endif
            using (var c = new CancellationTokenSource(TimeSpan.FromMinutes(DownloadMinutes)))
            using (
                var f = await UpdateCore.Download(
                    v,
                    dir,
                    p =>
                        PostLater(
                            new
                            {
                                t = "updateStep",
                                step = "download",
                                percent = p,
                            }
                        ),
                    c.Token
                )
            )
            {
                PostLater(
                    new
                    {
                        t = "updateStep",
                        step = "install",
                        percent = 100,
                    }
                );
#if MAC
                PrepareMac(f, app, v);
            }
            relaunchExe = app;
#else
                CheckVersion(f, v);
                using (var p = Process.Start(new ProcessStartInfo(f.Name, "--quiet") { UseShellExecute = false, WorkingDirectory = dir }))
                    if (!p.WaitForExit(SetupMs) || p.ExitCode != 0)
                        throw new InvalidOperationException("The setup of version " + v + " did not finish.");
            }
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Chilli"),
                now = File.ReadAllText(Path.Combine(root, "current.txt")).Trim();
            if (now != v && !now.StartsWith(v + "-r", StringComparison.Ordinal))
                throw new InvalidOperationException("The new version was not switched on.");
            relaunchExe = Path.Combine(root, "Chilli.exe");
#endif
            relaunchUntil = DateTime.UtcNow.AddMinutes(RelaunchMinutes);
            done = true;
            PostLater(
                new
                {
                    t = "updateStep",
                    step = "restart",
                    percent = 100,
                }
            );
            // asks first when a file is not saved
            BeginInvoke(new Action(Close));
        }
        catch (Exception ex)
        {
            PostLater(
                new
                {
                    t = "updateStep",
                    step = "failed",
                    percent = 0,
                    error = Plain(ex),
                }
            );
        }
        finally
        {
            // after a failure the checked file stays for the next try
            if (done)
                UpdateCore.Keep(dir, null);
            if (held)
                downloading.Release();
            Interlocked.Exchange(ref updating, 0);
        }
    }

#if MAC
    MacUpdate.CloseWatch closeWatch = new MacUpdate.CloseWatch();

    // Unpacks and checks the download; the swap itself waits until the window has closed (MacUpdate.Finish).
    void PrepareMac(Stream zip, string app, string v)
    {
        string staged = MacUpdate.Stage(zip, app, v, out bool current, out string digest);
        Action before = null;
        var host = client;
        bool Idle() => host != null && MacUpdate.Idle(MacNative.Parents(), Environment.ProcessId, host.HostPid);
        // A version from before the host copies cannot attach to one, so it may only come while no session runs.
        if (!current)
        {
            if (!Idle())
                throw new InvalidOperationException(
                    "Version "
                        + v
                        + " cannot take over running sessions on a Mac. Choose \"Quit and End All Sessions\", open Chilli again "
                        + "with no session, then install it."
                );
            before = () =>
            {
                if (Idle())
                    host.Send('Q', 0, "");
            };
        }
        closeWatch = new MacUpdate.CloseWatch();
        MacUpdate.Prepare(app, staged, v, digest, current ? null : Idle, before);
    }

    // The update waits for the closing it asked for. A question about unsaved work that is not answered with "close" ends it:
    // a later closing must not install anything (Ui.cs).
    void UpdateCloseAsked(bool asks)
    {
        if (relaunchUntil == default || closeWatch.Stays(asks, quitOk))
            return;
        relaunchUntil = default;
        relaunchExe = null;
        MacUpdate.Cancel();
        PostLater(
            new
            {
                t = "updateStep",
                step = "failed",
                percent = 0,
                error = "Closing was cancelled.",
            }
        );
    }
#endif
}
