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
partial class MainForm
{
    const int DownloadMinutes = 30,
        RelaunchMinutes = 3,
        SetupMs = 5 * 60 * 1000;

    // 1 while an update runs
    int updating;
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
                Task.Run(async () =>
                {
                    try
                    {
                        PostLater(
                            new
                            {
                                t = "updateList",
                                ok = true,
                                version = AppVersion,
                                list = await UpdateCore.List(),
                            }
                        );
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

    async Task InstallUpdate(string v)
    {
        string dir = Path.Combine(Profile.LocalDir, "updates");
        try
        {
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
                // a release that carries the setup of another version must not go back a version unseen
                string made = FileVersionInfo.GetVersionInfo(f.Name).ProductVersion ?? "";
                if (made.Split('+')[0] != v)
                    throw new InvalidOperationException("The downloaded setup is not version " + v + ".");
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
            try
            {
                File.Delete(Path.Combine(dir, UpdateCore.FileName(v)));
            }
            catch { }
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
