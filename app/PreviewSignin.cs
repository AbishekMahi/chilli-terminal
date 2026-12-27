using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// "Stay signed in" for the preview, and importing sign-ins from a file. The design is in docs/BROWSER-DESIGN.txt, section 8.
// - Off, as at the start, the preview is private and forgets everything when it closes.
// - On, it has a browser engine and a data folder of its own, so deleting is real: the engine ends, then the folder goes.
// - Imported cookies (the shared part is in PreviewImport.cs) stay in memory until the user has chosen the sites. Agents are shut out of a signed-in preview until the
//   user allows them, each time it is opened. No cookie and no folder goes to the page, a log or the pipe for agents.
partial class MainForm
{
    const int ReleaseMs = 1500,
        EngineEndMs = 8000,
        EngineKillMs = 3000,
        TrashTryMs = 200,
        MoveTries = 40,
        DeleteTries = 25,
        LeaveTries = 50,
        LeaveTryMs = 100;

    static string PvKeepDir => Path.Combine(Profile.LocalDir, "preview-signins");
    bool? pvKeepOn;

    // While this file exists the user has asked to delete. It counts more than the folder, also after a crash.
    static string PvKeepDel => PvKeepDir + ".delete";

    // The yes of the user, sealed for this user account and this folder. A folder without it is never used.
    static string PvKeepOn => PvKeepDir + ".on";
    const string PvKeepEntropy = "chilli-preview-signins-on-v1";
    const int MaxSealBytes = 4096;
    static string PvKeepText => "preview-signins|" + Path.GetFullPath(PvKeepDir).ToLowerInvariant();

    // A yes from before websites could stay signed in covers only the pages of this PC.
    static string PvKeepWebText => PvKeepText + "|websites";
    static bool? pvKeepWeb;
    bool PvKeepWeb => PvKeep && (pvKeepWeb ??= PvSealed(PvKeepWebText));

    static bool PvWebSafe => true; // every request of a website is judged (PvMustResolve)

    static bool PvMarked()
    {
        return PvSealed(PvKeepText) || PvSealed(PvKeepWebText);
    }

    static bool PvSealed(string text)
    {
        try
        {
            return new FileInfo(PvKeepOn).Length <= MaxSealBytes && LauncherSeal.CheckWith(File.ReadAllText(PvKeepOn), text, PvKeepEntropy);
        }
        catch
        {
            return false;
        }
    }

    bool PvKeep
    {
        get
        {
            if (!pvKeepOn.HasValue)
                pvKeepOn = Directory.Exists(PvKeepDir) && !File.Exists(PvKeepDel) && PvMarked();
            return pvKeepOn.Value;
        }
    }

    // Does the browser offer to save passwords? Only together with "Stay signed in", in the same folder, and off until the user
    // chose it, because a page can show a password that was filled in.
    static string PvPasswordsPath => Path.Combine(Profile.RoamingDir, "preview-passwords.json");
    bool? pvPasswords;
    bool PvPasswords
    {
        get
        {
            pvPasswords = pvPasswords ?? PreviewAlways.Read(PvPasswordsPath);
            return pvPasswords.Value && PvKeep;
        }
    }

    void PvPasswordsSet(bool on)
    {
        if (on && !PvKeep)
            return;
        if (!PreviewAlways.Write(PvPasswordsPath, on))
        {
            PostToast("This could not be saved, so nothing was changed");
            return;
        }
        pvPasswords = on;
        foreach (var p in pvPanes.Values)
            p.PvPasswordsNow();
        PvStateAll();
    }

    Task pvKeepClosing = Task.CompletedTask;
    Process pvKeepProc; // the engine that uses the folder

    // The user said yes. Makes an empty folder and then the sealed file. What was there before is deleted and never used.
    static bool PvTurnOn(bool web = true)
    {
        if (Directory.Exists(PvKeepDir))
            File.WriteAllText(PvKeepDel, "");
        PvEmptyTrash();
        if (Directory.Exists(PvKeepDir) || File.Exists(PvKeepDel))
            return false;
        try
        {
            OnlyThisUser(Directory.CreateDirectory(PvKeepDir));
            PvSeal(web);
        }
        catch
        {
            try
            {
                File.Delete(PvKeepOn);
            }
            catch { }
            Directory.Delete(PvKeepDir, false);
            throw;
        }
        return true;
    }

    // ---- Kept sign-ins ----

    static async Task<bool> PvExited(Process p, int ms)
    {
        try
        {
            using (var ct = new CancellationTokenSource(ms))
                await p.WaitForExitAsync(ct.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch
        {
            return true;
        }
    }

    static readonly object pvTrashLock = new object();

    // Finishes a delete that the user asked for. Also runs at the start, in case Chilli was stopped in the middle. True when
    // nothing is left.
    static bool PvEmptyTrash()
    {
        lock (pvTrashLock)
            return PvEmptyTrashCore();
    }

    static bool PvEmptyTrashCore()
    {
        if (File.Exists(PvKeepDel))
        {
            for (int i = 0; i < MoveTries && Directory.Exists(PvKeepDir); i++)
            {
                try
                {
                    Directory.Move(PvKeepDir, PvKeepDir + ".del-" + Guid.NewGuid().ToString("N"));
                }
                catch
                {
                    Thread.Sleep(TrashTryMs);
                }
            }
            if (Directory.Exists(PvKeepDir))
                return false;
            try
            {
                File.Delete(PvKeepOn);
                File.Delete(PvKeepDel);
            }
            catch
            {
                return false;
            }
        }
        for (int i = 0; ; i++)
        {
            string[] left;
            try
            {
                left = Directory.Exists(Profile.LocalDir)
                    ? Directory.GetDirectories(Profile.LocalDir, "preview-signins.del-*")
                    : new string[0];
            }
            catch
            {
                return false;
            }
            foreach (var d in left)
                try
                {
                    Directory.Delete(d, true);
                }
                catch { }
            if (!left.Any(Directory.Exists))
                return true;
            if (i >= DeleteTries)
                return false;
            Thread.Sleep(TrashTryMs);
        }
    }

    // Closes the preview, waits until its engine has ended and deletes the folder. "" when all is gone, else what to tell the user.
    async Task<string> PvDeleteSignins()
    {
        File.WriteAllText(PvKeepDel, ""); // from here on they count as deleted, whatever happens
        pvKeepOn = null;
        await PvEndAll(pvPanes.Values.ToList());
        var p = pvKeepProc;
        pvKeepProc = null;
        if (p != null)
        {
            // The engine was started for this folder only. It is stopped when it does not end by itself.
            if (!await PvExited(p, EngineEndMs))
            {
                try
                {
                    p.Kill(true);
                }
                catch { }
                await PvExited(p, EngineKillMs);
            }
            p.Dispose();
        }
        return await Task.Run(() => PvEmptyTrash())
            ? ""
            : "Some saved files are still in use. The preview cannot use them any more, and Chilli deletes them when it starts next time.";
    }

    static void PvSeal(bool web)
    {
        string seal = LauncherSeal.MakeWith(web ? PvKeepWebText : PvKeepText, PvKeepEntropy);
        if (seal == null)
            throw new IOException();
        SafeFile.WriteAtomic(PvKeepOn, seal);
        pvKeepWeb = null;
    }

    async void PvKeepSet(bool on)
    {
        if (pvKeepBusy || on == PvKeep && on == PvKeepWeb)
        {
            PvStateAll();
            return;
        }
        string why = "";
        pvKeepBusy = true;
        try
        {
            if (on && PvKeep)
            {
                // what is kept stays; the websites that are open start again in the kept profile
                await PvEndAll(pvPanes.Values.Where(p => p.ShowsWebsite).ToList());
                PvSeal(true);
            }
            else if (on)
            {
                await PvEndAll(pvPanes.Values.ToList());
                if (!await Task.Run(() => PvTurnOn()))
                    why = "The sign-ins you deleted before are still in use by another program. Try again after restarting Chilli.";
            }
            else
                why = await PvDeleteSignins();
        }
        catch
        {
            why = on
                ? "Staying signed in could not be turned on: the folder for it could not be made."
                : "The saved sign-ins could not be deleted.";
        }
        PvKeepDone(on ? "on" : "off", why);
    }

    // Kept sign-ins belong to all sessions, imported ones to the preview of one.
    async void PvForget(int session)
    {
        if (pvKeepBusy)
            return;
        string why = "";
        pvKeepBusy = true;
        try
        {
            if (PvKeep)
            {
                bool web = PvKeepWeb;
                why = await PvDeleteSignins();
                if (!Directory.Exists(PvKeepDir) && !await Task.Run(() => PvTurnOn(web)) && why.Length == 0)
                    why = "The sign-ins are deleted, but staying signed in is off now. Turn it on again.";
            }
            else
                await PvEndAll(pvPanes.Values.Where(p => p.Session == session).ToList());
        }
        catch
        {
            why = "The saved sign-ins could not be deleted.";
        }
        PvKeepDone("deleted", why);
    }

    // Messages of the page that only Windows knows. True when it was one.
    bool PvOwnOp(string op, bool on)
    {
        switch (op)
        {
            case "importPick":
                PvImportPick();
                return true;
            case "importCancel":
                pvImport = null;
                return true;
            case "importReveal":
                PvImportReveal();
                return true;
            case "passwords":
                PvPasswordsSet(on);
                return true;
            default:
                return false;
        }
    }

    void PvImportReveal()
    {
        string p = pvImportPath;
        if (p == null || !SafePath.IsPlainFilePath(p) || !File.Exists(p))
            return;
        try
        {
            ShellOpen(new ProcessStartInfo(ProgPath.Explorer, "/select,\"" + p + "\"") { UseShellExecute = true });
        }
        catch { }
    }

    sealed partial class PreviewPane
    {
        public void PvPasswordsNow()
        {
            if (pvKept && pcore != null)
                pcore.Settings.IsPasswordAutosaveEnabled = f.PvPasswords; // counts from the next page on
        }

        // Saves the last sign-ins of a preview that is closing, then ends it.
        async Task PvKeepRelease(WebView2 w)
        {
            try
            {
                w.Visible = false;
                if (w.CoreWebView2 != null)
                    await Task.WhenAny(PvKeepSessions(w.CoreWebView2), Task.Delay(ReleaseMs));
            }
            catch { }
            try
            {
                f.Controls.Remove(w);
                w.Dispose();
            }
            catch { }
        }

        // Did the user open the page on the screen, and the one that is just loading, in this run?
        bool PvOwnerPage()
        {
            bool Own(string u)
            {
                return f.pvOrigins.Has(PreviewUrl.Check(u ?? "", f.PvAllowHosts()));
            }
            return Own(pcore?.Source) && (pvGoing == null || Own(pvGoing)) && (!pvLoadWatch.IsRunning || Own(pvMainTarget));
        }

        // Goes to an empty page and ends the workers of the old one. False when the old page is still there.
        async Task<bool> PvLeavePage(CoreWebView2 c)
        {
            try
            {
                if (c.IsSuspended)
                    c.Resume();
                c.Stop();
                c.Navigate("about:blank");
            }
            catch
            {
                return false;
            }
            for (int i = 0; i < LeaveTries; i++)
            {
                await Task.Delay(LeaveTryMs);
                if (pcore != c)
                    return false;
                if (c.Source != "about:blank" || pvLoadWatch.IsRunning)
                    continue;
                pvNavigated = false;
                pvGoing = null;
                try
                {
                    await c.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.ServiceWorkers);
                }
                catch
                {
                    return false;
                }
                return pcore == c;
            }
            return false;
        }

        async void PvImportGo(string id, List<string> hosts)
        {
            var im = PvImportTake(id, hosts);
            if (im == null)
                return;
            pvImported = true;
            PvSignChanged(); // shuts out agents before the first cookie goes in
            // The cookies are for this tab only: the other tabs that use its profile go to sleep and get one of their own.
            if (!pvKeptProfile && ProfileName != null)
                await Task.WhenAll(
                    f.pvPanes.Values.Where(p => p != this && p.ProfileName == ProfileName)
                        .ToList()
                        .Select(p => p.PvEndKeepingAddress())
                        .ToList()
                );
            if (!await PvCreate() || pcore == null)
            {
                if (pcore == null)
                {
                    pvImported = false;
                    PvSignChanged();
                }
                PvState();
                f.PvImportFail("The preview could not start.");
                return;
            }
            var c = pcore;
            pvImported = true;
            // Cookies are shared by all ports of a host, so a page that the user did not open is left before the first cookie goes
            // in, and "Back" cannot return to it.
            bool left = pvNavigated && !PvOwnerPage();
            if (left && !await PvLeavePage(c))
            {
                PvState();
                f.PvImportFail("The page that is open could not be closed. Close the preview, then import again.");
                return;
            }
            if (pvNavigated || left || c.CanGoBack || c.CanGoForward)
                try
                {
                    await c.CallDevToolsProtocolMethodAsync("Page.resetNavigationHistory", "{}");
                }
                catch
                {
                    PvState();
                    f.PvImportFail("The preview could not be made ready. Close it, then import again.");
                    return;
                }
            if (pcore != c)
            {
                f.PvImportFail("The preview was closed.");
                return;
            }
            var (want, added) = await PvImportPut(c, im, hosts);
            if (pcore != c)
            {
                f.PvImportFail("The preview was closed.");
                return;
            }
            // It may have gone somewhere else meanwhile.
            if (pvNavigated && !PvOwnerPage())
            {
                left = true;
                await PvLeavePage(c);
            }
            PvKeepSoon();
            PvState();
            PvImportDone(im, hosts, want, added, left);
            try
            {
                if (pvNavigated && !left)
                    c.Reload();
            }
            catch { }
        }

        // Ends the page, also one that is just starting. The address stays.
        public async Task PvEndKeepingAddress()
        {
            string url = PvReopenUrl();
            var starting = pvCreateTask;
            PvEnd();
            pvSleepUrl = url;
            if (starting != null)
                await starting;
        }
    }
}
