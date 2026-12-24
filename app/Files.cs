using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// Helpers for the viewer, the editor, the explorer and media files. No window code, so the tests run them.

// Which view a file gets: by its extension first, then by its first bytes. Programs and scripts are "risky": never started from
// Chilli, only shown in their folder.
static class FileKind
{
    const int LookedAt = 4096; // a zero byte in here: not text

    static readonly HashSet<string> Img = Set(".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".ico");
    static readonly HashSet<string> Audio = Set(".mp3", ".wav", ".ogg", ".oga", ".m4a", ".aac", ".flac", ".opus");
    static readonly HashSet<string> Video = Set(".mp4", ".m4v", ".webm", ".ogv", ".mov");
    static readonly HashSet<string> Zip = Set(".zip", ".nupkg", ".vsix", ".whl", ".apk");
    static readonly HashSet<string> Office = Set(
        ".docx",
        ".xlsx",
        ".pptx",
        ".docm",
        ".xlsm",
        ".pptm",
        ".odt",
        ".ods",
        ".odp",
        ".doc",
        ".xls",
        ".ppt",
        ".rtf"
    );
    static readonly HashSet<string> Archive = Set(".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".zst", ".cab", ".iso");

    // Text files that the system or an interpreter runs when they are opened. They are shown as text. SCRIPT_EXTS in web/safe.js
    // must hold the same entries; a test compares the two.
    public static readonly HashSet<string> Script = Set(
        ".bat",
        ".cmd",
        ".ps1",
        ".psm1",
        ".psd1",
        ".ps1xml",
        ".vbs",
        ".vbe",
        ".js",
        ".jse",
        ".mjs",
        ".cjs",
        ".wsf",
        ".wsh",
        ".ws",
        ".wsc",
        ".sct",
        ".hta",
        ".py",
        ".pyw",
        ".sh",
        ".bash",
        ".zsh",
        ".reg",
        ".inf",
        ".url",
        ".scf",
        ".vb",
        ".ahk",
        ".rb",
        ".pl",
        ".php",
        ".lua",
        // macOS: Terminal or Script Editor starts these
        ".command",
        ".tool",
        ".ksh",
        ".csh",
        ".tcsh",
        ".fish",
        ".applescript"
    );

    // never started from Chilli: every script, and what the system runs or installs on a double click
    public static readonly HashSet<string> Risky = Union(
        Script,
        Set(
            ".exe",
            ".com",
            ".scr",
            ".msi",
            ".msp",
            ".lnk",
            ".jar",
            ".cpl",
            ".appref-ms",
            ".application",
            ".pif",
            ".msc",
            ".gadget",
            ".dll",
            ".sys",
            ".settingcontent-ms",
            ".pyz",
            ".pyzw",
            ".pyc",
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
            ".mht",
            ".mhtml",
            ".ocx",
            ".iso",
            ".img",
            ".vhd",
            ".vhdx",
            // macOS
            ".app",
            ".pkg",
            ".mpkg",
            ".dmg",
            ".sparseimage",
            ".sparsebundle",
            ".workflow",
            ".action",
            ".scpt",
            ".scptd",
            ".osax",
            ".terminal",
            ".prefpane",
            ".saver",
            ".qlgenerator",
            ".mobileconfig",
            ".shortcut",
            ".fileloc",
            ".inetloc",
            ".webloc",
            ".jnlp",
            ".kext",
            ".bundle",
            ".dylib"
        )
    );

    public static bool IsMarkdown(string ext)
    {
        return string.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".markdown", StringComparison.OrdinalIgnoreCase);
    }

    static HashSet<string> Union(HashSet<string> a, HashSet<string> b)
    {
        var u = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
        u.UnionWith(b);
        return u;
    }

    static HashSet<string> Set(params string[] a)
    {
        return new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
    }

    // text, svg, img, pdf, audio, video, zip, office, archive or bin. Risky is something else: a .ps1 is still text to read.
    public static string Detect(string ext, byte[] head, int n)
    {
        ext = ext ?? "";
        if (ext.Equals(".svg", StringComparison.OrdinalIgnoreCase))
            return "svg";
        if (Img.Contains(ext))
            return "img";
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) || Starts(head, n, "%PDF-"))
            return "pdf";
        if (Audio.Contains(ext))
            return "audio";
        if (Video.Contains(ext))
            return "video";
        if (Office.Contains(ext))
            return "office";
        if (Zip.Contains(ext))
            return "zip";
        if (Archive.Contains(ext))
            return "archive";
        if (Starts(head, n, "PK\x03\x04") || Starts(head, n, "PK\x05\x06"))
            return "zip";
        if (TextCodec.Bom(head, n) != null)
            return "text";
        for (int i = 0; i < Math.Min(n, LookedAt); i++)
            if (head[i] == 0)
                return "bin";
        return "text";
    }

    public static bool IsRisky(string ext)
    {
        return Risky.Contains(ext ?? "");
    }

    public static bool IsScript(string ext)
    {
        return Script.Contains(ext ?? "");
    }

    static bool Starts(byte[] b, int n, string sig)
    {
        if (b == null || n < sig.Length)
            return false;
        for (int i = 0; i < sig.Length; i++)
            if (b[i] != (byte)sig[i])
                return false;
        return true;
    }

    public static string Mime(string ext)
    {
        switch ((ext ?? "").ToLowerInvariant())
        {
            case ".pdf":
                return "application/pdf";
            case ".mp3":
                return "audio/mpeg";
            case ".wav":
                return "audio/wav";
            case ".ogg":
            case ".oga":
            case ".opus":
                return "audio/ogg";
            case ".m4a":
            case ".aac":
                return "audio/mp4";
            case ".flac":
                return "audio/flac";
            case ".mp4":
            case ".m4v":
                return "video/mp4";
            case ".webm":
                return "video/webm";
            case ".ogv":
                return "video/ogg";
            case ".mov":
                return "video/quicktime";
            default:
                return "application/octet-stream";
        }
    }
}

// Reads text without guessing. UTF-8, and UTF-16 with a mark at the start, can be edited. Anything else is shown read-only: saving
// it would change bytes nobody touched.
static class TextCodec
{
    public static string Bom(byte[] b, int n)
    {
        if (n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
            return "utf8bom";
        if (n >= 2 && b[0] == 0xFF && b[1] == 0xFE)
            return "utf16le";
        if (n >= 2 && b[0] == 0xFE && b[1] == 0xFF)
            return "utf16be";
        return null;
    }

    static Encoding Enc(string enc, bool strict)
    {
        switch (enc)
        {
            case "utf16le":
                return new UnicodeEncoding(false, false, strict);
            case "utf16be":
                return new UnicodeEncoding(true, false, strict);
            default:
                return new UTF8Encoding(false, strict);
        }
    }

    static int BomLen(string enc)
    {
        return enc == "utf8bom" ? 3
            : enc == "utf16le" || enc == "utf16be" ? 2
            : 0;
    }

    // enc = utf8, utf8bom, utf16le or utf16be. exact = false: some bytes were not valid, so the text must not be saved.
    public static string Decode(byte[] b, int n, out string enc, out bool exact)
    {
        enc = Bom(b, n) ?? "utf8";
        int skip = BomLen(enc);
        try
        {
            exact = true;
            return Enc(enc, true).GetString(b, skip, n - skip);
        }
        catch (DecoderFallbackException)
        {
            exact = false;
            return Enc(enc, false).GetString(b, skip, n - skip);
        }
    }

    // line endings of the file: crlf, lf, cr, mixed or none
    public static string Eol(string s)
    {
        int crlf = 0,
            lf = 0,
            cr = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\r')
            {
                if (i + 1 < s.Length && s[i + 1] == '\n')
                {
                    crlf++;
                    i++;
                }
                else
                    cr++;
            }
            else if (s[i] == '\n')
                lf++;
        }
        int kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
        if (kinds == 0)
            return "none";
        if (kinds > 1)
            return "mixed";
        return crlf > 0 ? "crlf"
            : lf > 0 ? "lf"
            : "cr";
    }

    // for saving: the page knows only \n, the file gets its own line ends and its mark back
    public static byte[] Encode(string text, string enc, string eol)
    {
        text = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
        if (eol == "crlf")
            text = text.Replace("\n", "\r\n");
        else if (eol == "cr")
            text = text.Replace("\n", "\r");
        var e = Enc(enc, true);
        byte[] body = e.GetBytes(text);
        byte[] pre =
            enc == "utf8bom" ? new byte[] { 0xEF, 0xBB, 0xBF }
            : enc == "utf16le" ? new byte[] { 0xFF, 0xFE }
            : enc == "utf16be" ? new byte[] { 0xFE, 0xFF }
            : new byte[0];
        var all = new byte[pre.Length + body.Length];
        Buffer.BlockCopy(pre, 0, all, 0, pre.Length);
        Buffer.BlockCopy(body, 0, all, pre.Length, body.Length);
        return all;
    }

    public static string Hash(byte[] b, int n)
    {
        return Convert.ToHexString(SHA256.HashData(b.AsSpan(0, n)));
    }
}

// Saves a file the user edited. The new text goes to a second file first and is then swapped in, which keeps the rights of the
// file; no .bak stays next to it. Refused when the file on the disk is no longer the one that was opened.
static class UserFile
{
    public const int MaxEdit = 2 * 1024 * 1024;
    const int SwapTries = 5,
        SwapWaitMs = 60;
    const FileAttributes Settable =
        FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive | FileAttributes.NotContentIndexed;

    // null = saved, CHANGED or DELETED = on the disk since it was opened, else a sentence for the user. newHash = what is there now.
    public static string Save(string path, byte[] bytes, string expectHash, bool force, out string newHash)
    {
        newHash = null;
        if (!SafePath.IsPlainFilePath(path))
            return "Only plain files on a local drive can be saved.";
        if (bytes.Length > MaxEdit)
            return "The file would be larger than 2 MB; Chilli's editor does not save files that big.";
        var fi = new FileInfo(path);
        if (fi.Exists && fi.LinkTarget != null)
        {
            // write the file the link points to, never put a plain file in place of the link
            var target = fi.ResolveLinkTarget(true) as FileInfo;
            if (target == null || !SafePath.IsPlainFilePath(target.FullName))
                return "This is a link to a file that is not on a local drive; it was not saved.";
            fi = target;
            path = target.FullName;
        }
        if (fi.Exists)
        {
            if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                return "The file is read-only. Clear its read-only attribute to save it.";
            if (!force)
            {
                byte[] cur;
                try
                {
                    cur = File.ReadAllBytes(path);
                }
                catch (Exception ex)
                {
                    return "Could not check the file before saving: " + ex.Message;
                }
                if (TextCodec.Hash(cur, cur.Length) != expectHash)
                    return "CHANGED";
            }
        }
        else if (!force && !string.IsNullOrEmpty(expectHash))
            return "DELETED";
        string dir = Path.GetDirectoryName(path);
        string tmp = Path.Combine(dir, "." + Path.GetFileName(path) + ".chilli-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
        FileAttributes? before = fi.Exists ? fi.Attributes : (FileAttributes?)null;
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            try
            {
                File.SetAttributes(tmp, File.GetAttributes(tmp) | FileAttributes.Hidden);
            }
            catch { }
            Swap(tmp, path);
            PutBack(path, before);
        }
        catch (UnauthorizedAccessException)
        {
            return Os.Say("Windows refused to write this file (no permission).", "macOS refused to write this file (no permission).");
        }
        catch (IOException ex)
        {
            return "Could not save: " + ex.Message;
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch { }
        }
        newHash = TextCodec.Hash(bytes, bytes.Length);
        return null;
    }

    static void Swap(string tmp, string path)
    {
        for (int attempt = 1; ; attempt++)
            try
            {
                if (File.Exists(path))
                    File.Replace(tmp, path, null, true);
                else
                    File.Move(tmp, path);
                return;
            }
            catch (IOException) when (attempt < SwapTries)
            {
                Thread.Sleep(SwapWaitMs); // another program has it open for a moment
            }
    }

    // the attributes the file had (a hidden one stays hidden); a new file is not hidden
    static void PutBack(string path, FileAttributes? before)
    {
        try
        {
            var now = File.GetAttributes(path);
            var want = before.HasValue ? (now & ~Settable) | (before.Value & Settable) : now & ~FileAttributes.Hidden;
            if (now != want)
                File.SetAttributes(path, want);
        }
        catch { } // the text is saved, that counts
    }
}

// The names in a zip, at most cap of them. Nothing is unpacked.
static class ZipList
{
    public sealed class Entry
    {
        public string n { get; set; }
        public long size { get; set; }
        public long packed { get; set; }
        public string at { get; set; }
    }

    public static List<Entry> List(string path, int cap, out int total)
    {
        var list = new List<Entry>();
        total = 0;
        using (var z = ZipFile.OpenRead(path))
        {
            foreach (var e in z.Entries)
            {
                total++;
                if (list.Count < cap)
                    list.Add(
                        new Entry
                        {
                            n = TextClean.Clean(e.FullName, 1024),
                            size = e.Length,
                            packed = e.CompressedLength,
                            at = e.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                        }
                    );
            }
        }
        return list;
    }
}

// Which folders to watch: the page sends all it shows, first the most important. Local paths only, each once, at most cap.
static class WatchPlan
{
    public static List<string> Wanted(IEnumerable<string> paths, int cap)
    {
        var wanted = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            if (wanted.Count >= cap)
                break;
            if (!SafePath.IsLocalDrivePath(p))
                continue;
            string k = Os.Mac ? Os.NoEnd(p) : p.TrimEnd('\\', '/');
            if (!Os.Mac && k.Length == 2)
                k += "\\";
            if (seen.Add(k))
                wanted.Add(k);
        }
        return wanted;
    }

    public static void Diff(ICollection<string> current, List<string> wanted, out List<string> add, out List<string> remove)
    {
        var w = new HashSet<string>(wanted, StringComparer.OrdinalIgnoreCase);
        var c = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
        add = new List<string>();
        remove = new List<string>();
        foreach (var p in wanted)
            if (!c.Contains(p))
                add.Add(p);
        foreach (var p in current)
            if (!w.Contains(p))
                remove.Add(p);
    }
}

// Many events in a row become one: the callback for a key runs once, ms after the last Fire(key). For any thread.
sealed class Debouncer : IDisposable
{
    readonly int ms;
    readonly Action<string> act;
    readonly Dictionary<string, Timer> timers = new Dictionary<string, Timer>(StringComparer.OrdinalIgnoreCase);
    bool disposed;

    public Debouncer(int ms, Action<string> act)
    {
        this.ms = ms;
        this.act = act;
    }

    public void Fire(string key)
    {
        lock (timers)
        {
            if (disposed)
                return;
            if (timers.TryGetValue(key, out var t))
            {
                t.Change(ms, Timeout.Infinite);
                return;
            }
            timers[key] = new Timer(
                _ =>
                {
                    lock (timers)
                    {
                        if (timers.TryGetValue(key, out var x))
                        {
                            x.Dispose();
                            timers.Remove(key);
                        }
                        if (disposed)
                            return;
                    }
                    try
                    {
                        act(key);
                    }
                    catch { }
                },
                null,
                ms,
                Timeout.Infinite
            );
        }
    }

    public void Cancel(string key)
    {
        lock (timers)
        {
            if (timers.TryGetValue(key, out var t))
            {
                t.Dispose();
                timers.Remove(key);
            }
        }
    }

    public void Dispose()
    {
        lock (timers)
        {
            disposed = true;
            foreach (var t in timers.Values)
                t.Dispose();
            timers.Clear();
        }
    }
}

// The part of a media file the player asks for: "bytes=a-b", "bytes=a-" or "bytes=-n". Anything else = the whole file.
struct ByteRange
{
    public long Start,
        Length;
    public bool Partial,
        Unsatisfiable;

    public static ByteRange Parse(string header, long len)
    {
        var all = new ByteRange { Start = 0, Length = len };
        if (string.IsNullOrWhiteSpace(header))
            return all;
        string h = header.Trim();
        if (!h.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || h.IndexOf(',') >= 0)
            return all;
        string spec = h.Substring(6).Trim();
        int dash = spec.IndexOf('-');
        if (dash < 0)
            return all;
        string a = spec.Substring(0, dash).Trim(),
            b = spec.Substring(dash + 1).Trim();
        long s,
            e;
        if (a.Length == 0)
        {
            // the last n bytes
            if (!long.TryParse(b, out long n) || n <= 0)
                return all;
            if (len == 0)
                return new ByteRange { Unsatisfiable = true };
            s = Math.Max(0, len - n);
            e = len - 1;
        }
        else
        {
            if (!long.TryParse(a, out s) || s < 0)
                return all;
            if (s >= len)
                return new ByteRange { Unsatisfiable = true };
            e = b.Length == 0 ? len - 1 : (long.TryParse(b, out long eb) && eb >= s ? Math.Min(eb, len - 1) : -1);
            if (e < 0)
                return all;
        }
        return new ByteRange
        {
            Start = s,
            Length = e - s + 1,
            Partial = true,
        };
    }
}

// A part of another stream. It closes the file as soon as the part is read, not only when the garbage is collected.
sealed class SliceStream : Stream
{
    readonly Stream inner;
    long left;
    bool closed;

    public SliceStream(Stream inner, long length)
    {
        this.inner = inner;
        left = length;
    }

    public override bool CanRead => !closed;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (closed || left <= 0)
        {
            Close();
            return 0;
        }
        int n = inner.Read(buffer, offset, (int)Math.Min(count, left));
        left -= n;
        if (n == 0 || left <= 0)
            Close();
        return n;
    }

    protected override void Dispose(bool disposing)
    {
        if (!closed)
        {
            closed = true;
            try
            {
                inner.Dispose();
            }
            catch { }
        }
        base.Dispose(disposing);
    }

    public override void Flush() { }

    public override long Seek(long o, SeekOrigin k) => throw new NotSupportedException();

    public override void SetLength(long v) => throw new NotSupportedException();

    public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
}

static class LocalDrive
{
    // SafePath only looks at how a path is written, and a network drive (Z:\) passes. Watching and playing need a real disk.
    public static bool IsLocalDisk(string p)
    {
        if (!SafePath.IsLocalDrivePath(p))
            return false;
        try
        {
            var t = new DriveInfo(p.Substring(0, 1)).DriveType;
            return t == DriveType.Fixed || t == DriveType.Removable;
        }
        catch
        {
            return false;
        }
    }
}
