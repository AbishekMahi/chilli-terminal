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
// - Imported cookies stay in memory until the user has chosen the sites. Agents are shut out of a signed-in preview until the
//   user allows them, each time it is opened. No cookie and no folder goes to the page, a log or the pipe for agents.
partial class MainForm
{
    const int SessionCookieDays = 30,
        KeepDelayMs = 700,
        ReleaseMs = 1500,
        EngineEndMs = 8000,
        EngineKillMs = 3000,
        TrashTryMs = 200,
        MoveTries = 40,
        DeleteTries = 25,
        LeaveTries = 50,
        LeaveTryMs = 100,
        ImportMinutes = 5,
        MaxImportSites = 200;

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
    bool? pvKeepWeb;
    bool PvKeepWeb => PvKeep && (pvKeepWeb ??= PvSealed(PvKeepWebText));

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

    bool pvKeepBusy;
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

    // Many sites use cookies that end with the browser. These get a date, so that the user stays signed in.
    static async Task PvKeepSessions(CoreWebView2 c)
    {
        try
        {
            var m = c.CookieManager;
            foreach (var k in await m.GetCookiesAsync(null))
                if (k.IsSession)
                {
                    k.Expires = DateTime.UtcNow.AddDays(SessionCookieDays);
                    m.AddOrUpdateCookie(k);
                }
        }
        catch { }
    }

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

    // Closes these previews and remembers their addresses. Returns when their engine has let go of the sign-ins.
    async Task PvEndAll(List<PreviewPane> panes)
    {
        var starting = panes.Select(p => p.PvEndKeepingAddress()).ToArray();
        try
        {
            await Task.WhenAll(starting);
            await pvKeepClosing;
        }
        catch { } // a preview that could not start has nothing to save
    }

    static void PvSeal(bool web)
    {
        string seal = LauncherSeal.MakeWith(web ? PvKeepWebText : PvKeepText, PvKeepEntropy);
        if (seal == null)
            throw new IOException();
        SafeFile.WriteAtomic(PvKeepOn, seal);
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

    void PvKeepDone(string done, string why)
    {
        pvKeepOn = null;
        pvKeepWeb = null;
        pvKeepBusy = false;
        foreach (var p in pvPanes.Values)
            p.PvSignChanged();
        PvStateAll();
        PvPost(
            new
            {
                ev = "signins",
                done,
                ok = why.Length == 0,
                why,
            }
        );
        // The others open again when they are shown.
        PvPane(pvOnScreen)?.PvWakeUp();
    }

    // ---- Import from a file that the user picks ----

    sealed class PvImport
    {
        public string Id,
            File;
        public List<CookieItem> Items;
        public DateTime At;
    }

    PvImport pvImport;
    string pvImportPath;

    void PvImportFail(string why)
    {
        PvPost(new { ev = "importFailed", why });
    }

    void PvImportPick()
    {
        string path = null;
        pvImport = null;
        // Tests cannot use the file dialog, so a test profile may name the file.
        if (Profile.Name.Length > 0)
            path = Environment.GetEnvironmentVariable("CHILLI_TEST_COOKIES");
        if (string.IsNullOrEmpty(path))
            using (
                var dlg = new OpenFileDialog
                {
                    Title = "Choose the cookies file you exported",
                    Filter = "Cookie files (*.txt, *.json)|*.txt;*.json|All files|*.*",
                    CheckFileExists = true,
                    AddToRecent = false,
                }
            )
                if (AskDialog(dlg) == DialogResult.OK)
                    path = dlg.FileName;
        if (string.IsNullOrEmpty(path))
            return;
        if (!SafePath.IsPlainFilePath(path))
        {
            PvImportFail("Choose a file on a drive of this PC.");
            return;
        }
        byte[] data = null;
        CookieFileResult r;
        try
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (fs.Length > CookieFile.MaxBytes)
                {
                    PvImportFail("The file is too big (the limit is 2 MB).");
                    return;
                }
                data = new byte[(int)fs.Length];
                int n = fs.ReadAtLeast(data, data.Length, false);
                if (n < data.Length)
                {
                    var cut = new byte[n];
                    Array.Copy(data, cut, n);
                    Array.Clear(data, 0, data.Length);
                    data = cut;
                }
            }
            r = CookieFile.Parse(data, DateTime.UtcNow);
        }
        catch
        {
            PvImportFail("The file could not be read.");
            return;
        }
        finally
        {
            if (data != null)
                Array.Clear(data, 0, data.Length);
        }
        if (!r.Ok)
        {
            PvImportFail(r.Why);
            return;
        }
        var mine = pvImport = new PvImport
        {
            Id = Guid.NewGuid().ToString("N"),
            File = TextClean.Clean(Path.GetFileName(path), 120),
            Items = r.Items,
            At = DateTime.UtcNow,
        };
        pvImportPath = path;
        Task.Delay(TimeSpan.FromMinutes(ImportMinutes))
            .ContinueWith(_ =>
            {
                try
                {
                    BeginInvoke(
                        new Action(() =>
                        {
                            if (pvImport == mine)
                                pvImport = null;
                        })
                    );
                }
                catch { }
            });
        var sites = CookieFile.Sites(mine.Items, PvAllowHosts(), MaxImportSites, out int more);
        PvPost(
            new
            {
                ev = "import",
                id = mine.Id,
                file = mine.File,
                sites,
                more,
                bad = r.Bad,
                expired = r.Expired,
                keep = PvKeep,
            }
        );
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
        bool pvKept, // the open page uses the folder
            pvImported,
            pvSignOk, // the user allowed agents to look at this signed-in preview
            pvSignAct; // and to click and type in it
        int pvSignGen; // goes up when the sign-ins change, so an old yes does not count
        System.Windows.Forms.Timer pvKeepT;

        // Also true before a kept preview is opened, so an agent cannot be the one who opens it.
        // Websites have the switch for the whole browser instead, and an incognito tab has no sign-ins of the user.
        public bool PvSignedIn => pvImported || (pvKept || PvKeeps) && !pvWeb;

        public void PvSignChanged()
        {
            pvSignOk = false;
            pvSignAct = false;
            pvSignGen++;
            pvNavSeq++; // a read that is running now is refused
            PvCdp();
        }

        public void PvPasswordsNow()
        {
            if (pvKept && pcore != null)
                pcore.Settings.IsPasswordAutosaveEnabled = f.PvPasswords; // counts from the next page on
        }

        void PvKeepSoon()
        {
            if (!pvKept || pcore == null)
                return;
            if (pvKeepT == null)
            {
                pvKeepT = new System.Windows.Forms.Timer { Interval = KeepDelayMs };
                pvKeepT.Tick += (s, e) =>
                {
                    pvKeepT.Stop();
                    if (pvKept && pcore != null)
                        _ = PvKeepSessions(pcore);
                };
            }
            pvKeepT.Stop();
            pvKeepT.Start();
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
            var im = f.pvImport;
            f.pvImport = null; // used once, also when it fails
            if (pvSecret)
            {
                // the scripts of an agent could be in it
                f.PvImportFail("Sign-ins do not go into an incognito tab. Open a normal tab and choose the file again.");
                return;
            }
            if (im == null || im.Id != id || hosts.Count == 0 || (DateTime.UtcNow - im.At).TotalMinutes > ImportMinutes)
            {
                f.PvImportFail("Choose the file again.");
                return;
            }
            if (f.pvKeepBusy)
            {
                f.PvImportFail("The saved sign-ins are being changed. Try again in a moment.");
                return;
            }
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
            int want = 0,
                added = 0;
            try
            {
                var put = new HashSet<string>(StringComparer.Ordinal);
                var allow = f.PvAllowHosts();
                foreach (var x in im.Items)
                foreach (var t in CookieFile.Targets(x, allow))
                {
                    if (!hosts.Contains(t.Key))
                        continue;
                    want++;
                    try
                    {
                        var k = c.CookieManager.CreateCookie(x.Name, x.Value, t.Value, x.Path);
                        k.IsSecure = x.Secure;
                        k.IsHttpOnly = x.HttpOnly;
                        if (x.SameSite != SameSiteRule.NotGiven)
                            k.SameSite =
                                x.SameSite == SameSiteRule.Lax ? CoreWebView2CookieSameSiteKind.Lax
                                : x.SameSite == SameSiteRule.Strict ? CoreWebView2CookieSameSiteKind.Strict
                                : CoreWebView2CookieSameSiteKind.None;
                        if (x.Expires.HasValue)
                            k.Expires = x.Expires.Value;
                        c.CookieManager.AddOrUpdateCookie(k);
                        put.Add(x.Name + "\n" + t.Value + "\n" + x.Path + "\n" + x.Value);
                    }
                    catch { }
                }
                // The engine refuses some cookies without an error, so only those that are really there are counted.
                foreach (var k in await c.CookieManager.GetCookiesAsync(null))
                    if (put.Contains(k.Name + "\n" + k.Domain + "\n" + k.Path + "\n" + k.Value))
                        added++;
            }
            catch { }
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
            PvPost(
                new
                {
                    ev = "imported",
                    left,
                    added,
                    failed = Math.Max(0, want - added),
                    sites = hosts.Count,
                    file = im.File,
                    keep = pvKept,
                }
            );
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

        // The switch of the session changed. The yes for a signed-in preview is another one: it stays, unless agents were turned off.
        public void PvAgentYesChanged(bool on)
        {
            if (!on)
            {
                PvAgentChanged(false, false, -1);
                return;
            }
            // a website that was opened before the yes is loaded again, so that its names are checked
            if (!PvAgentAllowed)
                pvWebChecked = false;
            bool again = pvWeb ? !pvWebChecked : !pvCdpOn && f.PvAllowHosts().Count > 0;
            if (PvAgentAllowed && pcore != null && again)
            {
                pvFreshFirst = true;
                PvReload();
            }
            PvCdp();
            PvState();
        }

        public void PvAgentChanged(bool on, bool act, int gen)
        {
            bool was = PvAgentAllowed;
            if (!was)
                pvWebChecked = false;
            pvSignOk = on && PvSignedIn && pcore != null && gen == pvSignGen;
            pvSignAct = pvSignOk && act;
            if (!was && PvAgentAllowed && pcore != null && f.PvAllowHosts().Count > 0)
            {
                pvFreshFirst = true;
                PvReload();
            }
            PvCdp();
            PvState();
        }
    }
}
