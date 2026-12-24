using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

// app\Files.cs: file-kind detection, exact text decode/encode (BOM, line endings, UTF-16), the editor's save (refused
// when changed / deleted / read-only, attributes kept), zip listing cap, watcher plan and debounce.
static class FileTests
{
    public static void Run(string casesDir, Action<string, Func<bool>> T)
    {
        // plain-file guard: same cases as web/safe.js (tests/test-safe.js)
        using (
            var d = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(casesDir, OperatingSystem.IsMacOS() ? "file-cases-mac.json" : "file-cases.json"))
            )
        )
            foreach (var c in d.RootElement.EnumerateArray())
            {
                string p = c.GetProperty("p").GetString();
                bool want = c.GetProperty("ok").GetBoolean();
                T("IsPlainFilePath " + JsonSerializer.Serialize(p), () => SafePath.IsPlainFilePath(p) == want);
            }

        // a clicked .md opens in Chilli's own viewer; no source file starts a program from a folder above Chilli's own
        T(
            "markdown: .md and .MARKDOWN are Chilli's own viewer",
            () =>
                FileKind.IsMarkdown(".md") && FileKind.IsMarkdown(".MARKDOWN") && !FileKind.IsMarkdown(".mdx") && !FileKind.IsMarkdown(null)
        );
        T(
            "no program is looked up above the program folder",
            () =>
            {
                string app = Path.GetFullPath(Path.Combine(casesDir, "..", "app"));
                int seen = 0;
                foreach (string f in Directory.GetFiles(app, "*.cs"))
                {
                    seen++;
                    string src = File.ReadAllText(f);
                    if (
                        src.Contains("MdViewer")
                        || System.Text.RegularExpressions.Regex.IsMatch(src, @"BaseDirectory\s*,\s*""\.\.""[^;]*\.exe""")
                    )
                    {
                        Console.WriteLine("  " + f);
                        return false;
                    }
                }
                return seen > 10;
            }
        );

        // A clicked path is classified before it is read: folder, file, missing (+ parent exists), refused
        {
            string root = Path.Combine(Path.GetTempPath(), "chilliapply-classify-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string dir = Path.Combine(root, "previews"),
                file = Path.Combine(root, "setlist.md");
            Directory.CreateDirectory(dir);
            File.WriteAllText(file, "# Setlist");
            bool par;
            T("Classify: existing folder is dir", () => SafePath.Classify(dir, out par) == "dir");
            T("Classify: folder with trailing backslash is dir", () => SafePath.Classify(dir + "\\", out par) == "dir");
            T("Classify: existing file is file", () => SafePath.Classify(file, out par) == "file");
            T(
                "Classify: missing file, parent exists",
                () => SafePath.Classify(Path.Combine(root, "nope.txt"), out par) == "missing" && par
            );
            T(
                "Classify: missing file, parent missing",
                () => SafePath.Classify(Path.Combine(root, "gone", "nope.txt"), out par) == "missing" && !par
            );
            T("Classify: UNC refused (never touched)", () => SafePath.Classify(@"\\server\share\x.txt", out par) == "refused" && !par);
            T("Classify: device path refused", () => SafePath.Classify(@"\\?\C:\x.txt", out par) == "refused");
            T("Classify: device name refused", () => SafePath.Classify(Path.Combine(root, "CON"), out par) == "refused");
            T("Classify: drive root is dir", () => SafePath.Classify(Path.GetPathRoot(root), out par) == "dir");
            try
            {
                Directory.Delete(root, true);
            }
            catch { }
        }

        // kind detection
        byte[] B(string s)
        {
            return Encoding.ASCII.GetBytes(s);
        }
        T("kind: .png is img", () => FileKind.Detect(".png", new byte[0], 0) == "img");
        T("kind: .svg is svg", () => FileKind.Detect(".SVG", new byte[0], 0) == "svg");
        T(
            "kind: renamed PDF by magic",
            () =>
            {
                var h = B("%PDF-1.7 x");
                return FileKind.Detect(".dat", h, h.Length) == "pdf";
            }
        );
        T(
            "kind: renamed zip by magic",
            () =>
            {
                var h = B("PK\x03\x04rest");
                return FileKind.Detect(".bin", h, h.Length) == "zip";
            }
        );
        T(
            "kind: .docx is office (not zip)",
            () =>
            {
                var h = B("PK\x03\x04");
                return FileKind.Detect(".docx", h, h.Length) == "office";
            }
        );
        T("kind: NUL byte is bin", () => FileKind.Detect(".dat", new byte[] { 65, 0, 66 }, 3) == "bin");
        T("kind: UTF-16 with BOM is text despite NULs", () => FileKind.Detect(".txt", new byte[] { 0xFF, 0xFE, 65, 0 }, 4) == "text");
        T(
            "kind: plain text",
            () =>
            {
                var h = B("hello\r\n");
                return FileKind.Detect(".log", h, h.Length) == "text";
            }
        );
        T(
            "kind: mp4 video, mp3 audio",
            () => FileKind.Detect(".mp4", new byte[0], 0) == "video" && FileKind.Detect(".mp3", new byte[0], 0) == "audio"
        );
        T(
            "risky: exe, ps1, py, lnk; not txt/png",
            () =>
                FileKind.IsRisky(".EXE")
                && FileKind.IsRisky(".ps1")
                && FileKind.IsRisky(".py")
                && FileKind.IsRisky(".lnk")
                && !FileKind.IsRisky(".txt")
                && !FileKind.IsRisky(".png")
                && !FileKind.IsRisky(null)
        );

        // The list of script types exists twice, in app\Files.cs (FileKind.Script) and web\safe.js (SCRIPT_EXTS).
        string safeJs = File.ReadAllText(Path.Combine(casesDir, "..", "web", "safe.js"));
        var m = System.Text.RegularExpressions.Regex.Match(safeJs, @"const SCRIPT_EXTS\s*=\s*\[([^\]]*)\]");
        var jsSet = new HashSet<string>(
            System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, "\"(\\.[a-z0-9]+)\"").Select(x => x.Groups[1].Value)
        );
        T("script list: safe.js SCRIPT_EXTS found", () => m.Success && jsSet.Count > 10);
        T(
            "script list: Files.cs and safe.js hold the same entries",
            () => jsSet.SetEquals(FileKind.Script.Select(s => s.ToLowerInvariant()))
        );
        T("script list: every script is also risky (never started)", () => FileKind.Script.All(FileKind.IsRisky));
        T(
            "script: ps1, BAT, sh, py are scripts; exe, txt are not",
            () =>
                FileKind.IsScript(".ps1")
                && FileKind.IsScript(".BAT")
                && FileKind.IsScript(".sh")
                && FileKind.IsScript(".py")
                && !FileKind.IsScript(".exe")
                && !FileKind.IsScript(".txt")
                && !FileKind.IsScript(null)
        );
        string[] risky11 =
        {
            ".exe",
            ".com",
            ".bat",
            ".cmd",
            ".scr",
            ".msi",
            ".msp",
            ".lnk",
            ".hta",
            ".js",
            ".jse",
            ".vbs",
            ".vbe",
            ".wsf",
            ".wsh",
            ".ps1",
            ".psm1",
            ".psd1",
            ".reg",
            ".jar",
            ".cpl",
            ".url",
            ".appref-ms",
            ".application",
            ".pif",
            ".msc",
            ".gadget",
            ".dll",
            ".sys",
            ".scf",
            ".inf",
            ".settingcontent-ms",
            ".py",
            ".pyw",
            ".chm",
            ".msix",
            ".msixbundle",
            ".appx",
            ".appxbundle",
            ".appinstaller",
            ".diagcab",
            ".library-ms",
            ".search-ms",
            ".searchconnector-ms",
            ".website",
            ".xbap",
            ".ws",
            ".mht",
            ".mhtml",
            ".vb",
            ".ocx",
            ".iso",
            ".img",
            ".vhd",
            ".vhdx",
        };
        T("risky: nothing from the 1.1.0 list was dropped", () => risky11.All(FileKind.IsRisky));
        T(
            "risky: new .sh .pyz .pyc .wsc are never started",
            () => FileKind.IsRisky(".sh") && FileKind.IsRisky(".pyz") && FileKind.IsRisky(".pyc") && FileKind.IsRisky(".wsc")
        );

        // decode / encode round trips
        bool Round(byte[] raw, string wantEnc, string wantEol)
        {
            string text = TextCodec.Decode(raw, raw.Length, out var enc, out var exact);
            string eol = TextCodec.Eol(text);
            var back = TextCodec.Encode(text.Replace("\r\n", "\n"), enc, eol); // the page edits with \n only
            return exact && enc == wantEnc && eol == wantEol && back.SequenceEqual(raw);
        }
        var u8 = new UTF8Encoding(false);
        T("round trip UTF-8 LF", () => Round(u8.GetBytes("a\nb\n"), "utf8", "lf"));
        T("round trip UTF-8 CRLF", () => Round(u8.GetBytes("caf\u00e9\r\nx\r\n"), "utf8", "crlf"));
        T(
            "round trip UTF-8 BOM CRLF",
            () =>
                Round(
                    new byte[] { 0xEF, 0xBB, 0xBF }
                        .Concat(u8.GetBytes("x\r\ny"))
                        .ToArray(),
                    "utf8bom",
                    "crlf"
                )
        );
        T(
            "round trip UTF-16 LE BOM",
            () =>
                Round(
                    new byte[] { 0xFF, 0xFE }
                        .Concat(new UnicodeEncoding(false, false).GetBytes("\u65e5\u672c\r\n"))
                        .ToArray(),
                    "utf16le",
                    "crlf"
                )
        );
        T(
            "round trip UTF-16 BE BOM",
            () =>
                Round(
                    new byte[] { 0xFE, 0xFF }
                        .Concat(new UnicodeEncoding(true, false).GetBytes("ab\n"))
                        .ToArray(),
                    "utf16be",
                    "lf"
                )
        );
        T("round trip CR only", () => Round(u8.GetBytes("a\rb\r"), "utf8", "cr"));
        T("eol none / mixed", () => TextCodec.Eol("abc") == "none" && TextCodec.Eol("a\r\nb\nc") == "mixed");
        T(
            "ANSI bytes are not exact (read-only)",
            () =>
            {
                var raw = new byte[] { 0x63, 0x61, 0x66, 0xE9 };
                TextCodec.Decode(raw, raw.Length, out _, out var exact);
                return !exact;
            }
        );

        // media byte ranges
        T(
            "range: none = whole file",
            () =>
            {
                var r = ByteRange.Parse(null, 100);
                return !r.Partial && r.Start == 0 && r.Length == 100;
            }
        );
        T(
            "range: a-b",
            () =>
            {
                var r = ByteRange.Parse("bytes=10-19", 100);
                return r.Partial && r.Start == 10 && r.Length == 10;
            }
        );
        T(
            "range: a- (open end)",
            () =>
            {
                var r = ByteRange.Parse("bytes=90-", 100);
                return r.Partial && r.Start == 90 && r.Length == 10;
            }
        );
        T(
            "range: end clamped",
            () =>
            {
                var r = ByteRange.Parse("bytes=50-5000", 100);
                return r.Start == 50 && r.Length == 50;
            }
        );
        T(
            "range: suffix -n",
            () =>
            {
                var r = ByteRange.Parse("bytes=-30", 100);
                return r.Start == 70 && r.Length == 30;
            }
        );
        T("range: start past end = 416", () => ByteRange.Parse("bytes=100-", 100).Unsatisfiable);
        T(
            "range: junk / multi-range = whole file",
            () =>
                !ByteRange.Parse("bytes=x-y", 100).Partial
                && !ByteRange.Parse("bytes=0-1,5-6", 100).Partial
                && !ByteRange.Parse("items=0-1", 100).Partial
                && !ByteRange.Parse("bytes=9-3", 100).Partial
        );
        T(
            "slice stream reads only its window, then closes the file",
            () =>
            {
                var ms = new MemoryStream(Enumerable.Range(0, 100).Select(i => (byte)i).ToArray());
                ms.Seek(10, SeekOrigin.Begin);
                var s = new SliceStream(ms, 5);
                var buf = new byte[64];
                int n = s.Read(buf, 0, 64);
                int n2 = s.Read(buf, 0, 64);
                return n == 5 && buf[0] == 10 && buf[4] == 14 && n2 == 0 && !ms.CanRead;
            }
        );

        RunSaveTests(T);
        RunZipTests(T);

        // watcher plan
        T(
            "watch plan: local only, dedupe, cap",
            () =>
            {
                var w = WatchPlan.Wanted(new[] { "C:\\a", "c:\\A\\", "\\\\h\\s", "D:", "C:\\b", "C:\\c", "C:\\d" }, 3);
                return w.Count == 3 && w[0] == "C:\\a" && w[1] == "C:\\b" && w[2] == "C:\\c"; // "D:" is not a local drive path; C:\d is over the cap
            }
        );
        T(
            "watch plan: diff",
            () =>
            {
                WatchPlan.Diff(new List<string> { "C:\\a", "C:\\b" }, new List<string> { "c:\\B", "C:\\c" }, out var add, out var rem);
                return add.SequenceEqual(new[] { "C:\\c" }) && rem.SequenceEqual(new[] { "C:\\a" });
            }
        );

        // debounce: a burst = one call per key
        T(
            "debounce coalesces bursts per key",
            () =>
            {
                var calls = new List<string>();
                using (
                    var deb = new Debouncer(
                        120,
                        k =>
                        {
                            lock (calls)
                                calls.Add(k);
                        }
                    )
                )
                {
                    for (int i = 0; i < 50; i++)
                    {
                        deb.Fire("C:\\a");
                        if (i < 3)
                            deb.Fire("C:\\b");
                        System.Threading.Thread.Sleep(2);
                    }
                    System.Threading.Thread.Sleep(500);
                    lock (calls)
                        return calls.Count(x => x == "C:\\a") == 1 && calls.Count(x => x == "C:\\b") == 1;
                }
            }
        );
        T(
            "debounce: cancel and dispose drop pending calls",
            () =>
            {
                int n = 0;
                var deb = new Debouncer(100, k => System.Threading.Interlocked.Increment(ref n));
                deb.Fire("x");
                deb.Cancel("x");
                deb.Fire("y");
                deb.Dispose();
                deb.Fire("z");
                System.Threading.Thread.Sleep(300);
                return n == 0;
            }
        );
    }

    static void RunSaveTests(Action<string, Func<bool>> T)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-save-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "a.txt");
            File.WriteAllBytes(f, Encoding.ASCII.GetBytes("one\r\n"));
            string h0 = TextCodec.Hash(File.ReadAllBytes(f), 5);
            T(
                "save: ok with matching hash",
                () =>
                    UserFile.Save(f, Encoding.ASCII.GetBytes("two\r\n"), h0, false, out var nh) == null
                    && File.ReadAllText(f) == "two\r\n"
                    && nh != null
            );
            T("save: no temp file left", () => Directory.GetFiles(dir).Length == 1);
            T(
                "save: refused when changed on disk",
                () => UserFile.Save(f, Encoding.ASCII.GetBytes("three"), h0, false, out _) == "CHANGED" && File.ReadAllText(f) == "two\r\n"
            );
            T(
                "save: force overwrites",
                () => UserFile.Save(f, Encoding.ASCII.GetBytes("three"), h0, true, out _) == null && File.ReadAllText(f) == "three"
            );
            string gone = Path.Combine(dir, "gone.txt");
            T(
                "save: refused when deleted since open",
                () => UserFile.Save(gone, new byte[] { 65 }, "ABC", false, out _) == "DELETED" && !File.Exists(gone)
            );
            string ro = Path.Combine(dir, "ro.txt");
            File.WriteAllText(ro, "x");
            File.SetAttributes(ro, FileAttributes.ReadOnly);
            T(
                "save: read-only refused",
                () =>
                    UserFile.Save(ro, new byte[] { 65 }, TextCodec.Hash(new byte[] { 120 }, 1), false, out var _x)?.Contains("read-only")
                    == true
            );
            File.SetAttributes(ro, FileAttributes.Normal);
            string hid = Path.Combine(dir, "hid.txt");
            File.WriteAllText(hid, "x");
            File.SetAttributes(hid, FileAttributes.Hidden);
            T(
                "save: hidden file stays hidden",
                () =>
                    UserFile.Save(hid, new byte[] { 65 }, TextCodec.Hash(new byte[] { 120 }, 1), false, out _) == null
                    && (File.GetAttributes(hid) & FileAttributes.Hidden) != 0
                    && File.ReadAllText(hid) == "A"
            );
            T("save: normal file not hidden after save", () => (File.GetAttributes(f) & FileAttributes.Hidden) == 0);
            T("save: device name refused", () => UserFile.Save(Path.Combine(dir, "NUL.txt"), new byte[] { 65 }, "", true, out _) != null);
            T(
                "save: over 2 MB refused",
                () => UserFile.Save(f, new byte[UserFile.MaxEdit + 1], "", true, out _) != null && File.ReadAllText(f) == "three"
            );
        }
        finally
        {
            try
            {
                foreach (var x in Directory.GetFiles(dir))
                    File.SetAttributes(x, FileAttributes.Normal);
                Directory.Delete(dir, true);
            }
            catch { }
        }
    }

    static void RunZipTests(Action<string, Func<bool>> T)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-zip-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string z = Path.Combine(dir, "big.zip");
            using (var a = ZipFile.Open(z, ZipArchiveMode.Create))
                for (int i = 0; i < 600; i++)
                    using (var s = a.CreateEntry("dir/f" + i + ".txt").Open())
                        s.WriteByte(65);
            T(
                "zip: capped at 500 entries, total counted",
                () =>
                {
                    var l = ZipList.List(z, 500, out int total);
                    return l.Count == 500 && total == 600 && l[0].n == "dir/f0.txt";
                }
            );
            T("zip: listing extracts nothing", () => Directory.GetFiles(dir).Length == 1 && Directory.GetDirectories(dir).Length == 0);
            string bad = Path.Combine(dir, "bad.zip");
            File.WriteAllText(bad, "PK\x03\x04 not really");
            T(
                "zip: broken zip throws (viewer shows it as binary)",
                () =>
                {
                    try
                    {
                        ZipList.List(bad, 500, out _);
                        return false;
                    }
                    catch
                    {
                        return true;
                    }
                }
            );
        }
        finally
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch { }
        }
    }
}
