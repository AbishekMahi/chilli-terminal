using System;
using System.IO;

// Theme and look files chosen in a dialog (app\StyleFile.cs).
static class StyleFileTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string dir = Directory.CreateTempSubdirectory("chilli-style").FullName;
        string Put(string name, byte[] bytes)
        {
            string path = Path.Combine(dir, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }
        T("theme file: text is read without the mark at the start", () =>
            StyleFile.Read(Put("a", new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'=' }), out string e) == "a=" && e == null
        );
        T("theme file: more than 256 KB is refused", () =>
            StyleFile.Read(Put("big", new byte[StyleFile.MaxBytes + 1]), out string e) == null && e.Contains("too large")
        );
        T("theme file: empty and missing are refused", () =>
            StyleFile.Read(Put("none", new byte[0]), out string a) == null
            && a != null
            && StyleFile.Read(Path.Combine(dir, "missing"), out string b) == null
            && b != null
        );
        T("theme file: a folder is refused", () => StyleFile.Read(dir, out string e) == null && e != null);
        T("theme file: the offered name holds no path", () =>
            StyleFile.SuggestedName("../../etc/pass:wd\u202e") == "etcpasswd.chilli-look.json"
            && StyleFile.SuggestedName("/") == "My look.chilli-look.json"
            && StyleFile.SuggestedName(null) == "My look.chilli-look.json"
            && StyleFile.SuggestedName(new string('a', 500)).Length < 80
        );
        T("theme file: only a look of Chilli is written", () => StyleFile.IsLook("{\"chilliLook\":1,\"theme\":{}}"));
        foreach (var bad in new[] { null, "", "#!/bin/sh\nrm -rf ~", "[1]", "{\"a\":1}", "{\"chilliLook\":1", new string(' ', 300_000) })
            T("theme file: not written: " + (bad == null ? "null" : bad.Length + " characters"), () => !StyleFile.IsLook(bad));
        Pictures(T, dir, Put);
    }

    static byte[] Png(int width, int height)
    {
        var b = new byte[40];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        for (int i = 0; i < 4; i++)
        {
            b[16 + i] = (byte)(width >> (24 - 8 * i));
            b[20 + i] = (byte)(height >> (24 - 8 * i));
        }
        return b;
    }

    static void Pictures(Action<string, Func<bool>> T, string dir, Func<string, byte[], string> put)
    {
        var jpeg = new byte[40];
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xC0, 0, 17, 8, 0x04, 0x38, 0x07, 0x80 }.CopyTo(jpeg, 0);
        T(
            "picture: PNG and JPEG are known by their content, with their size",
            () =>
                Wallpaper.Kind(Png(1920, 1080), out int w, out int h) == "image/png"
                && w == 1920
                && h == 1080
                && Wallpaper.Kind(jpeg, out int jw, out int jh) == "image/jpeg"
                && jw == 1920
                && jh == 1080
        );
        T(
            "picture: WebP is known",
            () =>
            {
                var b = new byte[40];
                System.Text.Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8X").CopyTo(b, 0);
                b[24] = 99;
                b[27] = 49;
                return Wallpaper.Kind(b, out int w, out int h) == "image/webp" && w == 100 && h == 50;
            }
        );
        foreach (
            var bad in new[]
            {
                null,
                new byte[0],
                System.Text.Encoding.ASCII.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script/></svg>"),
                System.Text.Encoding.ASCII.GetBytes("GIF89a..........................."),
                Png(0, 10),
                Png(100_000, 100_000),
                Png(8000, 8000),
                // a mark without a length hides the real size
                new byte[] { 0xFF, 0xD8, 0xFF, 0xD0, 0xFF, 0xC0, 0, 17, 8, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            }
        )
            T("picture: refused: " + (bad == null ? "null" : bad.Length + " bytes"), () => Wallpaper.Kind(bad, out _, out _) == null);
        T(
            "picture: an agent can name a file on this disk, but no link",
            () =>
            {
                string file = put("plain.png", Png(10, 10)),
                    link = file + ".link";
                if (!Os.Mac) // a link needs special rights on Windows
                    return UiAgentCore.OnThisDisk(file);
                File.CreateSymbolicLink(link, file);
                return UiAgentCore.OnThisDisk(file) && !UiAgentCore.OnThisDisk(link) && !UiAgentCore.OnThisDisk("/Volumes/stick/a.png");
            }
        );
        T(
            "picture: more than 10 MB is refused",
            () => Wallpaper.Read(put("huge", new byte[Wallpaper.MaxBytes + 1]), out string e) == null && e.Contains("too large")
        );
        T(
            "picture: kept under a fixed name, checked again when read, and removed",
            () =>
            {
                Wallpaper.Store(dir, Png(10, 10));
                bool kept = Wallpaper.Load(dir).StartsWith("data:image/png;base64,");
                File.WriteAllText(Path.Combine(dir, Wallpaper.FileName), "not a picture, but something long enough to look at");
                bool checkedAgain = Wallpaper.Load(dir) == null;
                Wallpaper.Store(dir, Png(20, 10));
                bool nothingBefore = !Wallpaper.HasBefore(dir) && !Wallpaper.Back(dir);
                string mine = Wallpaper.Load(dir);
                Wallpaper.Store(dir, Png(30, 10), true);
                Wallpaper.Store(dir, Png(30, 10), true);
                Wallpaper.Store(dir, Png(40, 10), true);
                bool changed = Wallpaper.Load(dir) != mine;
                // three pictures of an agent later the one of the user is still there
                if (!nothingBefore || !changed || !Wallpaper.Back(dir) || Wallpaper.Load(dir) != mine || Wallpaper.HasBefore(dir))
                    return false;
                Wallpaper.Store(dir, Png(30, 10), true);
                Wallpaper.Remove(dir);
                Wallpaper.Remove(dir);
                return kept && checkedAgain && !Wallpaper.HasBefore(dir) && !File.Exists(Path.Combine(dir, Wallpaper.FileName));
            }
        );
    }
}
