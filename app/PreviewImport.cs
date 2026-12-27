using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// Importing sign-ins into the preview from a file that the user exported: the part that Windows and the Mac share. The cookies stay
// in memory until the user has chosen the sites. How a tab gets a place of its own for them is in PreviewSignin.cs and
// MacPreviewSignin.cs. No cookie goes to the page, a log or the pipe for agents.
partial class MainForm
{
    const int ImportMinutes = 5,
        MaxImportSites = 200;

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
            PvImportFail(Os.Mac ? "Choose a file on this Mac." : "Choose a file on a drive of this PC.");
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

    sealed partial class PreviewPane
    {
        static List<string> PvImportHosts(JsonElement r)
        {
            var hosts = new List<string>();
            if (r.TryGetProperty("hosts", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var h in list.EnumerateArray())
                    if (h.ValueKind == JsonValueKind.String && hosts.Count < MaxImportSites)
                        hosts.Add(h.GetString());
            return hosts;
        }

        // Null when there is nothing to import now; the user has been told why.
        PvImport PvImportTake(string id, List<string> hosts)
        {
            var im = f.pvImport;
            f.pvImport = null; // used once, also when it fails
            if (pvSecret)
            {
                // the scripts of an agent could be in it
                f.PvImportFail("Sign-ins do not go into an incognito tab. Open a normal tab and choose the file again.");
                return null;
            }
            if (im == null || im.Id != id || hosts.Count == 0 || (DateTime.UtcNow - im.At).TotalMinutes > ImportMinutes)
            {
                f.PvImportFail("Choose the file again.");
                return null;
            }
            if (f.pvKeepBusy)
            {
                f.PvImportFail("The saved sign-ins are being changed. Try again in a moment.");
                return null;
            }
            return im;
        }

        // Shuts out agents before the first cookie goes in. Kept sign-ins are one set for all tabs with pages of this PC, so a yes
        // for another one of them does not count any more either.
        void PvImportShut()
        {
            PvSignChanged();
            foreach (var p in f.pvPanes.Values)
                if (p != this && PvKeeps && p.PvKeeps && p.pvWeb == pvWeb)
                {
                    p.PvSignChanged();
                    p.PvState();
                }
        }

        async Task<(int want, int added)> PvImportPut(CoreWebView2 c, PvImport im, List<string> hosts)
        {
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
            return (want, added);
        }

        void PvImportDone(PvImport im, List<string> hosts, int want, int added, bool left)
        {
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
        }
    }
}
