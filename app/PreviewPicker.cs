using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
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
                string frame;
                using (var d = JsonDocument.Parse(await c.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}")))
                    frame = Js(Jo(Jo(d.RootElement, "frameTree"), "frame"), "id");
                int world;
                using (
                    var d = JsonDocument.Parse(
                        await c.CallDevToolsProtocolMethodAsync(
                            "Page.createIsolatedWorld",
                            JsonSerializer.Serialize(new { frameId = frame, worldName = "chilli-pick" })
                        )
                    )
                )
                    world = Ji(d.RootElement, "executionContextId");
                string script = await File.ReadAllTextAsync(Path.Combine(f.webDir, "preview-pick.js"));
                if (gen != pvPickGen || pcore != c)
                    return;
                pvPickWorld = world;
                pv.Focus(); // Esc and the arrow keys go to the page
                string json;
                using (
                    var d = JsonDocument.Parse(
                        await c.CallDevToolsProtocolMethodAsync(
                            "Runtime.evaluate",
                            JsonSerializer.Serialize(
                                new
                                {
                                    expression = script + "\nchilliPick.start()",
                                    contextId = world,
                                    awaitPromise = true,
                                    returnByValue = true,
                                }
                            )
                        )
                    )
                )
                    json = Js(Jo(d.RootElement, "result"), "value");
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
