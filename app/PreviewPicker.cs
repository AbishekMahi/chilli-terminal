using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using System.Windows.Forms;

// "Pick" in the preview on Windows: runs web/preview-pick.js in a world of its own in the page and takes the picture.
// The Mac does the same in app-mac/MacPreviewPane.cs.
partial class MainForm
{
    static string PvPicksPath => Path.Combine(Profile.LocalDir, "preview-picks");

    static void PvCleanPicks()
    {
        CleanShots(PvPicksPath, PreviewPick.KeepPictures - 1, PreviewPick.KeepMinutes);
    }

    // The picture stays in memory until the user sends it.
    static string PvSavePick(byte[] png)
    {
        PvCleanPicks();
        string file = Path.Combine(PrivateFolder(PvPicksPath), "pick-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
        File.WriteAllBytes(file, png);
        return file;
    }

    sealed partial class PreviewPane
    {
        int pvPickGen; // goes up when a pick starts or ends, so that a late answer does not count
        bool pvPicking;
        byte[] pvPickPng;

        // A script world that the page cannot see or change
        static async Task<int> PvOwnWorld(CoreWebView2 c, string name)
        {
            string frame;
            using (var d = JsonDocument.Parse(await c.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}")))
                frame = Js(Jo(Jo(d.RootElement, "frameTree"), "frame"), "id");
            using (
                var d = JsonDocument.Parse(
                    await c.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld", JsonSerializer.Serialize(new { frameId = frame, worldName = name }))
                )
            )
                return Ji(d.RootElement, "executionContextId");
        }

        static async Task<string> PvInWorld(CoreWebView2 c, int world, string script)
        {
            string args = JsonSerializer.Serialize(
                new
                {
                    expression = script,
                    contextId = world,
                    awaitPromise = true,
                    returnByValue = true,
                }
            );
            using (var d = JsonDocument.Parse(await c.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args)))
                return Js(Jo(d.RootElement, "result"), "value");
        }

        // A script of Chilli and a call to what it made, in a world that the page cannot see.
        async Task<string> PvRunOwn(CoreWebView2 c, string world, string script, string call)
        {
            string key = world + " " + pvNavSeq;
            if (pvOwnKey == key && pvOwnCore == c)
                try
                {
                    return await PvInWorld(c, pvOwnWorld, script + "\n" + call);
                }
                catch (Exception) { } // the page is another one by now
            int id = await PvOwnWorld(c, world);
            (pvOwnKey, pvOwnCore, pvOwnWorld) = (key, c, id);
            return await PvInWorld(c, id, script + "\n" + call);
        }

        // the last world is kept, so that a cursor that was drawn is found again
        string pvOwnKey;
        CoreWebView2 pvOwnCore;
        int pvOwnWorld;

        string pvLastSeen = ""; // the address the user saw when the page went out of sight

        // Only what the user really looked at: an agent can open or change a page that is out of sight
        public bool MayBeRead => pcore != null && pvNavigated && !pvSecret && pvFail.Length == 0 && (!pvAway || pvLastSeen == pcore.Source);

        // For the chat, after a click of the user (app/PreviewRead.cs). A page that changed meanwhile is not the one they saw.
        public async Task<(string Url, string Json)> PvReadPage(string script)
        {
            var c = pcore;
            string url = c.Source,
                json = await PvInWorld(c, await PvOwnWorld(c, "chilli-read"), script);
            return pcore == c && c.Source == url ? (url, json) : (url, null);
        }

        async void PvPick()
        {
            var c = pcore;
            if (c == null || !pvNavigated || pvWaiting || pvFail.Length > 0)
            {
                PvPickDone();
                PvNotice("Open a page first, then pick a part of it");
                return;
            }
            int gen = ++pvPickGen;
            pvPicking = true;
            pvPickPng = null;
            try
            {
                int world = await PvOwnWorld(c, "chilli-pick");
                string script = await File.ReadAllTextAsync(Path.Combine(f.webDir, "preview-pick.js"));
                if (gen != pvPickGen || pcore != c)
                    return;
                pvPickWorld = world;
                pv.Focus(); // Esc and the arrow keys go to the page
                string json = await PvInWorld(c, world, script + "\nchilliPick.start()");
                if (gen != pvPickGen || pcore != c)
                    return;
                var p = PreviewPick.Read(json);
                if (p == null)
                {
                    PvPickDone();
                    return;
                }
                long nav = pvNavSeq;
                byte[] png = null;
                try
                {
                    png = PvCrop(await PvShotPng(0, false), p);
                }
                catch { } // the words are enough
                if (gen != pvPickGen || pcore != c || pvNavSeq != nav)
                    return;
                pvPickPng = png;
                pvPicking = false;
                pvPickGen++;
                PvPost(
                    new
                    {
                        ev = "picked",
                        pick = p,
                        url = PreviewRedact.Url(c.Source),
                        title = TextClean.Clean(c.DocumentTitle, 200),
                        web = pvWeb,
                        signed = PvSignedIn,
                        picture = png == null ? "" : "data:image/png;base64," + Convert.ToBase64String(png),
                    }
                );
                _ = PvPickRun(c, world, "chilliPick.hold()"); // the part stays marked while the question is written
                f.wv.Focus(); // the question is typed in Chilli, where the page cannot read it
            }
            catch
            {
                // the page went away while the user was picking
                if (gen == pvPickGen)
                    PvPickDone();
            }
        }

        int pvPickWorld;

        void PvPickStop()
        {
            var c = pcore;
            PvPickDone();
            if (pvPickWorld != 0 && c != null)
                _ = PvPickRun(c, pvPickWorld, "chilliPick.stop()");
            pvPickWorld = 0;
        }

        static async Task PvPickRun(Microsoft.Web.WebView2.Core.CoreWebView2 c, int world, string script)
        {
            try
            {
                await c.CallDevToolsProtocolMethodAsync(
                    "Runtime.evaluate",
                    JsonSerializer.Serialize(new { expression = script, contextId = world })
                );
            }
            catch { } // the page is gone, and the outline with it
        }

        // Picking is over without a result.
        void PvPickDone()
        {
            pvPickGen++;
            pvPickPng = null;
            if (!pvPicking)
                return;
            pvPicking = false;
            PvPost(new { ev = "pickEnd" });
        }

        static byte[] PvCrop(byte[] png, PreviewPick p)
        {
            using (var ms = new MemoryStream(png))
            using (var img = new Bitmap(ms))
            {
                var a = p.Area(img.Width, img.Height);
                if (a == null)
                    return null;
                var (x, y, w, h) = a.Value;
                using (var part = img.Clone(new Rectangle(x, y, w, h), PixelFormat.Format24bppRgb))
                using (var o = new MemoryStream())
                {
                    part.Save(o, ImageFormat.Png);
                    return o.ToArray();
                }
            }
        }

        void PvPickSave()
        {
            string path = "";
            try
            {
                if (pvPickPng != null)
                    path = PvSavePick(pvPickPng);
            }
            catch { } // the question goes without the picture
            PvPost(new { ev = "pickSaved", path });
        }
    }
}
