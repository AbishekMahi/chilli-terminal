using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Foundation;
using WebKit;

// "Stay signed in" for the preview of a Mac, from macOS 14 on. WebKit keeps two stores under names that only Chilli knows: one for
// websites, one for pages of this Mac, which never meet. A store counts only while the sealed file names it. Off, as at the start,
// everything stays in memory. The rules for agents are the same as on Windows (app/PreviewShared.cs).
partial class MainForm
{
    const int StoreTries = 25,
        StoreTryMs = 200,
        MaxTrash = 50;
    const string PvKeepEntropy = "chilli-preview-signins-on-v1";

    static string PvKeepOn => Path.Combine(Profile.LocalDir, "preview-signins.on");

    // The stores that the user asked to delete, one in a line. It counts more than the file above, also after a crash.
    static string PvKeepDel => Path.Combine(Profile.LocalDir, "preview-signins.delete");

    Task pvKeepClosing = Task.CompletedTask;
    bool? pvKeepOn;
    bool PvKeepWeb => PvKeep; // here the yes has always covered websites
    string[] pvStores; // for websites, for pages of this Mac

    bool PvKeep
    {
        get
        {
            if (!pvKeepOn.HasValue)
            {
                pvStores = PvReadStores();
                pvKeepOn = pvStores != null;
            }
            return pvKeepOn.Value;
        }
    }

    const bool PvPasswords = false; // WebKit does not offer it to other programs

    static bool PvWebSafe => OperatingSystem.IsMacOSVersionAtLeast(14, 0); // older ones cannot filter one web view
    WebFilter pvFilter;

    static bool PvCanKeep => OperatingSystem.IsMacOSVersionAtLeast(14, 0);

    static string PvKeepText(string[] ids)
    {
        return "preview-signins|" + Path.GetFullPath(PvKeepOn) + "|" + string.Join("|", ids);
    }

    // Null when the user did not turn it on, or when the file is not the one that Chilli wrote for this user.
    static string[] PvReadStores()
    {
        const int maxBytes = 8192;
        try
        {
            if (!PvCanKeep || !File.Exists(PvKeepOn) || new FileInfo(PvKeepOn).Length > maxBytes)
                return null;
            var lines = File.ReadAllLines(PvKeepOn);
            if (lines.Length != 3)
                return null;
            var ids = lines.Take(2).ToArray();
            return
                ids.All(x => Guid.TryParseExact(x, "D", out _))
                && ids[0] != ids[1]
                && !PvTrash().Intersect(ids).Any()
                && LauncherSeal.CheckWith(lines[2], PvKeepText(ids), PvKeepEntropy)
                ? ids
                : null;
        }
        catch
        {
            return null;
        }
    }

    static List<string> PvTrash()
    {
        return File.Exists(PvKeepDel)
            ? File.ReadAllLines(PvKeepDel).Where(x => Guid.TryParseExact(x, "D", out _)).Distinct().Take(MaxTrash).ToList()
            : new List<string>();
    }

    WKWebsiteDataStore PvKeptStore(bool web)
    {
        return WKWebsiteDataStore.Create(new NSUuid(pvStores[web ? 0 : 1]));
    }

    // The user said yes: two new stores. What was kept before is never used again.
    static bool PvTurnOn()
    {
        var ids = new[] { Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D") };
        string seal = LauncherSeal.MakeWith(PvKeepText(ids), PvKeepEntropy);
        if (seal == null)
            return false;
        // stores of a file that does not count any more still hold sign-ins, so they are deleted first
        if (File.Exists(PvKeepOn))
        {
            var old = File.ReadLines(PvKeepOn).Take(2).Where(x => Guid.TryParseExact(x, "D", out _));
            SafeFile.WriteAtomic(PvKeepDel, string.Join("\n", PvTrash().Union(old)));
        }
        SafeFile.WriteAtomic(PvKeepOn, string.Join("\n", ids) + "\n" + seal);
        return true;
    }

    bool pvEmptying;

    // Finishes a delete that the user asked for, also at the next start. True when nothing is left. A store can go only when no page
    // uses it any more, so its content is deleted first.
    async Task<bool> PvEmptyTrash()
    {
        while (pvEmptying)
            await Task.Delay(StoreTryMs);
        pvEmptying = true;
        try
        {
            var left = PvTrash();
            if (left.Count == 0 || !PvCanKeep)
                return left.Count == 0;
            foreach (string id in left)
                using (var s = WKWebsiteDataStore.Create(new NSUuid(id)))
                    await s.RemoveDataOfTypesAsync(WKWebsiteDataStore.AllWebsiteDataTypes, NSDate.DistantPast);
            for (int i = 0; i < StoreTries && left.Count > 0; i++)
            {
                // the objects of the closed pages still hold the store until they are collected
                GC.Collect();
                await Task.Delay(StoreTryMs);
                foreach (string id in left.ToArray())
                    try
                    {
                        await WKWebsiteDataStore.RemoveAsync(new NSUuid(id));
                        left.Remove(id);
                    }
                    catch (Exception) { } // still in use, the next round tries again
            }
            if (left.Count == 0)
                File.Delete(PvKeepDel);
            else
                SafeFile.WriteAtomic(PvKeepDel, string.Join("\n", left));
            return left.Count == 0;
        }
        catch (Exception e)
        {
            MacLog.Write("preview", e);
            return false;
        }
        finally
        {
            pvEmptying = false;
        }
    }

    // Closes the previews and deletes the two stores. "" when all is gone, else what to tell the user.
    async Task<string> PvDeleteSignins()
    {
        // from here on they count as deleted, whatever happens
        SafeFile.WriteAtomic(PvKeepDel, string.Join("\n", PvTrash().Concat(pvStores ?? new string[0])));
        pvKeepOn = null;
        await PvEndAll(pvPanes.Values.ToList());
        File.Delete(PvKeepOn);
        return await PvEmptyTrash()
            ? ""
            : "Some saved files are still in use. The preview cannot use them any more, and Chilli deletes them when it starts next time.";
    }

    async void PvKeepSet(bool on)
    {
        if (pvKeepBusy || on == PvKeep)
        {
            PvStateAll();
            return;
        }
        if (on && !PvCanKeep)
        {
            PvKeepDone("on", "Staying signed in needs macOS 14 or newer.");
            return;
        }
        string why = "";
        pvKeepBusy = true;
        try
        {
            if (on)
            {
                await PvEndAll(pvPanes.Values.ToList());
                if (!PvTurnOn())
                    why = "Staying signed in could not be turned on: the keychain did not answer.";
            }
            else
                why = await PvDeleteSignins();
        }
        catch (Exception e)
        {
            MacLog.Write("preview", e);
            why = on ? "Staying signed in could not be turned on." : "The saved sign-ins could not be deleted.";
        }
        PvKeepDone(on ? "on" : "off", why);
    }

    // Kept sign-ins belong to all sessions, the others to the previews of one.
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
                why = await PvDeleteSignins();
                if (!PvTurnOn() && why.Length == 0)
                    why = "The sign-ins are deleted, but staying signed in is off now. Turn it on again.";
            }
            else
                await PvEndAll(pvPanes.Values.Where(p => p.Session == session).ToList());
        }
        catch (Exception e)
        {
            MacLog.Write("preview", e);
            why = "The saved sign-ins could not be deleted.";
        }
        PvKeepDone("deleted", why);
    }

    // Messages of the page that need no preview. True when it was one.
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
                if (pvImportPath != null && File.Exists(pvImportPath))
                    AppKit.NSWorkspace.SharedWorkspace.ActivateFileViewer(new[] { NSUrl.CreateFileUrl(pvImportPath, false, null) });
                return true;
            case "passwords":
                PostToast("macOS does not let other programs save passwords for a web page");
                return true;
            default:
                return false;
        }
    }

    sealed partial class PreviewPane
    {
        // The cookies go into an empty page of their own (PvStore), before anything is opened in it. The page that was there comes
        // back after that, but only when the user opened it, because cookies count for all ports of a host.
        async void PvImportGo(string id, List<string> hosts)
        {
            var im = PvImportTake(id, hosts);
            if (im == null)
                return;
            string url = PvReopenUrl();
            bool own = url != null && !pvWeb && f.pvOrigins.Has(PreviewUrl.Check(url, f.PvAllowHosts()));
            bool left = url != null && !own;
            PvEnd();
            pvWeb = false;
            pvSleepUrl = null;
            pvImported = true;
            PvSignChanged(); // shuts out agents before the first cookie goes in
            int gen = pvGen,
                want,
                added;
            try
            {
                await f.pvKeepClosing;
                if (gen != pvGen)
                {
                    f.PvImportFail("The preview was closed.");
                    return;
                }
                PvMake();
                var c = pcore;
                (want, added) = await PvImportPut(c, im, hosts);
                if (gen != pvGen || pcore != c)
                {
                    f.PvImportFail("The preview was closed.");
                    return;
                }
            }
            catch (Exception e)
            {
                MacLog.Write("preview", e);
                PvEnd();
                PvState();
                f.PvImportFail("The preview could not start.");
                return;
            }
            PvKeepSoon();
            PvState();
            PvImportDone(im, hosts, want, added, left);
            if (own)
                PvOpen(url, PvBy.Reopen);
        }

        CookieWatch pvCookies;

        // A site that sets a cookie may just have signed the user in. Only that one changed is looked at.
        void PvKeepWatch(bool on)
        {
            var store = pv?.Configuration.WebsiteDataStore.HttpCookieStore;
            if (on)
                store.AddObserver(pvCookies = new CookieWatch(this));
            else
            {
                pvCookies?.Stop();
                pvCookies = null;
            }
        }

        sealed class CookieWatch : NSObject, IWKHttpCookieStoreObserver
        {
            readonly PreviewPane p;
            readonly WKHttpCookieStore store;

            public CookieWatch(PreviewPane x)
            {
                p = x;
                store = x.pv.Configuration.WebsiteDataStore.HttpCookieStore;
            }

            public void Stop()
            {
                store.RemoveObserver(this);
            }

            [Export("cookiesDidChangeInCookieStore:")]
            public void Changed(WKHttpCookieStore s)
            {
                p.PvKeepSoon();
            }
        }
    }
}
