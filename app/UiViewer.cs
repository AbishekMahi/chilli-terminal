using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

// The file viewer: reads one file for the page, saves it from the built-in editor, and makes small pictures.
partial class MainForm
{
    const int ChatPicturePx = 1000,
        ThumbPx = 260,
        HeadBytes = 4096,
        LongTextPart = 1024 * 1024,
        MaxZipEntries = 500;
    const long MaxPictureBytes = 10 * 1024 * 1024,
        MaxShrinkBytes = 30 * 1024 * 1024;
    static readonly string[] Encodings = { "utf8", "utf8bom", "utf16le", "utf16be" };

    // ---------------- PDF, audio and video ----------------
    // They stream from disk, exactly one file at a time: <scheme>://media.invalid/<random token>/<name>. Chilli answers those
    // requests itself, with a read-only stream of that one file; everything else on that host is refused, so no other file can
    // be reached. The page's own rules keep scripts from fetching it.
    const string MediaHostName = "media.invalid";
#if !MAC
    const string MediaScheme = "https";
#endif
    string mediaToken,
        mediaPath; // null = no file is shown

    static string MediaUrlPath(string token, string path)
    {
        return "/" + token + "/" + Uri.EscapeDataString(Path.GetFileName(path));
    }

    bool IsMediaUrl(string uri)
    {
        string token = mediaToken,
            path = mediaPath;
        if (token == null || path == null || !Uri.TryCreate(uri, UriKind.Absolute, out var u))
            return false;
        return u.Scheme == MediaScheme
            && u.Host.Equals(MediaHostName, StringComparison.OrdinalIgnoreCase)
            && u.AbsolutePath == MediaUrlPath(token, path)
            && string.IsNullOrEmpty(u.Query);
    }

    string MapMedia(string path)
    {
        string token = Guid.NewGuid().ToString("N");
        Invoke(
            new Action(() =>
            {
                mediaToken = token;
                mediaPath = path;
            })
        );
        return MediaScheme + "://" + MediaHostName + MediaUrlPath(token, path);
    }

    void UnmapMedia()
    {
        mediaToken = null;
        mediaPath = null;
    }

    // ---------------- reading ----------------
    // what the page is told about a file; the names are those of the message
    sealed class FileView
    {
        public string kind = "text",
            text = "",
            part = "",
            error,
            code,
            enc,
            eol,
            hash,
            why, // a sentence for the user: why it is read-only, or not shown
            url,
            hex;
        public long size;
        public bool parent, // the folder of a missing file exists
            editable,
            risky;
        public List<ZipList.Entry> entries;
        public int total;
    }

    void ReadFile(int rid, string path, bool tail = false, bool edit = false)
    {
        var view = new FileView();
        try
        {
            if (!SafePath.IsPlainFilePath(path))
                throw new IOException("Only plain files on a local drive are opened");
            string what = SafePath.Classify(path, out view.parent);
            if (what == "dir")
            {
                PostLater(
                    new
                    {
                        t = "file",
                        rid,
                        path,
                        kind = "dir",
                    }
                );
                return;
            }
            var info = new FileInfo(path);
            if (what == "missing" || !info.Exists)
            {
                view.code = "missing";
                throw new FileNotFoundException("Not found: " + path);
            }
            FillView(view, info, path, tail, edit);
        }
        catch (Exception ex)
        {
            view.error = ex.Message;
            view.kind = "err";
        }
        PostLater(
            new
            {
                t = "file",
                rid,
                path,
                view.kind,
                view.text,
                view.size,
                view.part,
                view.error,
                view.code,
                view.parent,
                view.enc,
                view.eol,
                view.hash,
                view.editable,
                view.why,
                view.url,
                view.hex,
                view.risky,
                view.entries,
                view.total,
                mime = view.url != null ? FileKind.Mime(Path.GetExtension(path)) : null,
            }
        );
    }

    void FillView(FileView view, FileInfo info, string path, bool tail, bool edit)
    {
        view.size = info.Length;
        view.risky = FileKind.IsRisky(info.Extension);
        var head = ReadPart(path, 0, HeadBytes);
        view.kind = FileKind.Detect(info.Extension, head, head.Length);
        if (edit && view.kind == "svg")
            view.kind = "text";
        switch (view.kind)
        {
            case "img":
            case "svg":
                FillPicture(view, path, info.Extension.ToLowerInvariant());
                break;
            case "pdf":
            case "audio":
            case "video":
                if (LocalDrive.IsLocalDisk(path))
                    view.url = MapMedia(info.FullName);
                else
                    view.why = "Only files on a local disk are played or shown here.";
                break;
            case "zip":
                try
                {
                    view.entries = ZipList.List(path, MaxZipEntries, out view.total);
                }
                catch (Exception ex)
                {
                    view.kind = "bin";
                    view.why = "Not a readable zip: " + ex.Message;
                }
                break;
            case "text":
                if (view.size > UserFile.MaxEdit)
                    FillLongText(view, path, tail);
                else
                    FillText(view, path);
                break;
        }
        if (view.kind == "bin" || view.kind == "office" || view.kind == "archive" || view.kind == "zip")
            view.hex = Convert.ToBase64String(head);
    }

    static byte[] ReadPart(string path, long from, int count)
    {
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var bytes = new byte[(int)Math.Max(0, Math.Min(count, file.Length - from))];
            file.Seek(from, SeekOrigin.Begin);
            int got = file.ReadAtLeast(bytes, bytes.Length, false);
            if (got < bytes.Length)
                Array.Resize(ref bytes, got);
            return bytes;
        }
    }

    static void FillPicture(FileView view, string path, string ext)
    {
        if (view.size > MaxPictureBytes)
        {
            view.kind = "big";
            return;
        }
        // an SVG is drawn as a picture too: scripts in it never run there
        string type =
            view.kind == "svg" ? "svg+xml"
            : ext == ".jpg" ? "jpeg"
            : ext == ".ico" ? "x-icon"
            : ext.TrimStart('.');
        view.kind = "img";
        view.text = "data:image/" + type + ";base64," + Convert.ToBase64String(File.ReadAllBytes(path));
    }

    // long logs: the first or the last part, read-only
    static void FillLongText(FileView view, string path, bool tail)
    {
        var bytes = ReadPart(path, tail ? view.size - LongTextPart : 0, LongTextPart);
        if (Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, HeadBytes)) >= 0)
        {
            view.kind = "bin";
            return;
        }
        int start = 0;
        if (tail)
            while (start < bytes.Length && start < 4 && (bytes[start] & 0xC0) == 0x80)
                start++; // not inside a character
        view.text = new UTF8Encoding(false, false).GetString(bytes, start, bytes.Length - start).TrimStart('\uFEFF');
        view.part = tail ? "tail" : "head";
        view.why = "Files over 2 MB open read-only.";
    }

    static void FillText(FileView view, string path)
    {
        var bytes = File.ReadAllBytes(path);
        view.text = TextCodec.Decode(bytes, bytes.Length, out view.enc, out view.editable);
        view.eol = TextCodec.Eol(view.text);
        view.hash = TextCodec.Hash(bytes, bytes.Length);
        if (!view.editable)
            view.why =
                "This file is not valid UTF-8 or UTF-16 (probably an older ANSI encoding), so it opens read-only: saving it would change characters.";
    }

    // ---------------- saving ----------------
    // The file keeps its encoding and line endings. Refused if it changed on disk since it was read, unless "force" says so.
    void SaveFile(System.Text.Json.JsonElement r)
    {
        int rid = Int(r, "rid");
        string path = Str(r, "path"),
            text = Str(r, "text"),
            enc = Str(r, "enc"),
            eol = Str(r, "eol"),
            hash = Str(r, "hash");
        bool force = IsTrue(r, "force");
        Task.Run(() =>
        {
            string error,
                newHash = null;
            try
            {
                error =
                    Array.IndexOf(Encodings, enc) < 0
                        ? "Unknown encoding; not saved."
                        : UserFile.Save(path, TextCodec.Encode(text, enc, eol), hash, force, out newHash);
            }
            catch (Exception ex)
            {
                error = "Could not save: " + ex.Message;
            }
            PostLater(
                new
                {
                    t = "saved",
                    rid,
                    path,
                    ok = error == null,
                    error,
                    hash = newHash,
                }
            );
        });
    }

    // ---------------- small pictures ----------------
    static string ImgFromFile(string path, int max = ChatPicturePx)
    {
        return PictureFile(path, max, out _, out _);
    }

    static string PictureFile(string path, int max, out int w, out int h)
    {
        w = h = 0;
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length <= MaxShrinkBytes ? SmallPicture(path, max, out w, out h) : null;
        }
        catch
        {
            return null; // not a picture, or in use
        }
    }

    // for the picture list of a tab
    void MakeThumb(string path)
    {
        int w = 0,
            h = 0;
        string data = SafePath.IsLocalDrivePath(path) ? PictureFile(path, ThumbPx, out w, out h) : null;
        if (data == null)
            PostLater(
                new
                {
                    t = "thumb",
                    path,
                    ok = false,
                }
            );
        else
            PostLater(
                new
                {
                    t = "thumb",
                    path,
                    ok = true,
                    data,
                    w,
                    h,
                }
            );
    }
}
