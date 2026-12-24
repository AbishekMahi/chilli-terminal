using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Files of another machine for the explorer and the viewer. The answers look like those for local files (ListDir and ReadFile
// in app/UiExplorer.cs), so the page shows them with the same code.
static class MachineFiles
{
    public const int MaxEntries = 10000,
        MaxImage = 10 * 1024 * 1024;
    const int MaxLinks = 500,
        HeadBytes = 4096, // enough to tell what kind of file it is
        PartBytes = 1024 * 1024; // shown of a file that is too big to edit
    const long KeepFree = 200L * 1024 * 1024;

    public sealed class Item
    {
        public string n { get; set; } // name
        public bool d { get; set; } // folder
        public bool x { get; set; } // the name has characters that could mislead: shown cleaned, cannot be opened
    }

    public static List<Item> List(SftpClient c, string path, out bool more)
    {
        var raw = c.List(path, MaxEntries, out more);
        c.FollowLinks(path, raw, MaxLinks);
        var res = new List<Item>();
        foreach (var e in raw)
        {
            string n = RemotePath.Name(e.Raw, out bool ok);
            if (n != null)
                res.Add(
                    new Item
                    {
                        n = n,
                        d = e.A.IsDir,
                        x = !ok,
                    }
                );
        }
        res.Sort((a, b) => a.d != b.d ? (a.d ? -1 : 1) : StringComparer.OrdinalIgnoreCase.Compare(a.n, b.n));
        return res;
    }

    public sealed class FileAnswer
    {
        public string t { get; set; } = "file";
        public int rid { get; set; }
        public string path { get; set; }
        public string kind { get; set; } = "text";
        public string text { get; set; } = "";
        public long size { get; set; }
        public string part { get; set; } = "";
        public string error { get; set; }
        public string code { get; set; }
        public bool parent { get; set; }
        public string enc { get; set; }
        public string eol { get; set; }
        public string hash { get; set; }
        public bool editable { get; set; }
        public string why { get; set; }
        public string hex { get; set; }
        public bool risky { get; set; }
    }

    public static FileAnswer Read(SftpClient c, string page, string path, bool tail, bool edit)
    {
        var o = new FileAnswer { path = page };
        var st = c.TryStat(path);
        if (st == null)
        {
            o.kind = "err";
            o.code = "missing";
            o.error = "Not found on the machine";
            o.parent = c.TryStat(RemotePath.Dir(path)) != null;
            return o;
        }
        if (st.IsDir)
        {
            o.kind = "dir";
            return o;
        }
        if (!st.IsFile)
        {
            o.kind = "err";
            o.error = "This is not a normal file (a device or a pipe).";
            return o;
        }
        string leaf = RemotePath.Leaf(path);
        int dot = leaf.LastIndexOf('.');
        string ext = dot >= 0 ? leaf.Substring(dot).ToLowerInvariant() : "";
        o.size = Math.Max(0, st.Size);
        o.risky = FileKind.IsRisky(ext);
        // One read is enough for a normal file. The size that the machine gives is not believed.
        var head = c.ReadAll(path, o.size > UserFile.MaxEdit ? HeadBytes : UserFile.MaxEdit + 1);
        int hn = Math.Min(HeadBytes, head.Length);
        o.kind = FileKind.Detect(ext, head, hn);
        if (o.kind == "svg")
            o.kind = edit ? "text" : "img";
        bool whole = o.size <= UserFile.MaxEdit && head.Length <= UserFile.MaxEdit;
        if (o.kind == "img")
        {
            var b = whole ? head : c.ReadAll(path, MaxImage + 1);
            if (b.Length > MaxImage)
            {
                o.kind = "big";
                return o;
            }
            o.size = b.Length;
            string mime =
                ext == ".svg" ? "image/svg+xml"
                : ext == ".jpg" ? "image/jpeg"
                : ext == ".ico" ? "image/x-icon"
                : "image/" + ext.TrimStart('.');
            o.text = "data:" + mime + ";base64," + Convert.ToBase64String(b);
            return o;
        }
        if (o.kind != "text")
        {
            o.kind = "bin";
            o.why = "Chilli shows text and pictures from machines. Download this file to open it.";
            o.hex = Convert.ToBase64String(head, 0, hn);
            return o;
        }
        if (!whole)
        {
            var ms = new MemoryStream();
            long size = Math.Max(o.size, head.Length);
            c.ReadTo(path, tail ? Math.Max(0, size - PartBytes) : 0, PartBytes, b => ms.Write(b, 0, b.Length));
            var buf = ms.ToArray();
            if (buf.AsSpan(0, Math.Min(HeadBytes, buf.Length)).Contains((byte)0))
            {
                o.kind = "bin";
                o.hex = Convert.ToBase64String(head, 0, hn);
                return o;
            }
            int s = 0;
            // Do not start in the middle of a UTF-8 character.
            if (tail)
                while (s < buf.Length && s < 4 && (buf[s] & 0xC0) == 0x80)
                    s++;
            o.size = size;
            o.text = new UTF8Encoding(false, false).GetString(buf, s, buf.Length - s).TrimStart('\uFEFF');
            o.part = tail ? "tail" : "head";
            o.why = "Files over 2 MB open read-only.";
            return o;
        }
        o.size = head.Length;
        o.text = TextCodec.Decode(head, head.Length, out string enc, out bool exact);
        o.enc = enc;
        o.eol = TextCodec.Eol(o.text);
        o.hash = TextCodec.Hash(head, head.Length);
        o.editable = exact;
        if (!exact)
            o.why = "This file is not valid UTF-8 or UTF-16, so it opens read-only: saving it would change characters.";
        return o;
    }

    // Null when saved, CHANGED or DELETED when the editor must ask, else a message.
    public static string Write(SftpClient c, string path, string text, string enc, string eol, string hash, bool force, out string newHash)
    {
        newHash = null;
        if (Array.IndexOf(new[] { "utf8", "utf8bom", "utf16le", "utf16be" }, enc) < 0)
            return "Unknown encoding; not saved.";
        var b = TextCodec.Encode(text, enc, eol);
        if (b.Length > UserFile.MaxEdit)
            return "The file would be larger than 2 MB; Chilli's editor does not save files that big.";
        string e = c.Save(path, b, hash, force);
        if (e == null)
            newHash = TextCodec.Hash(b, b.Length);
        return e;
    }

    // The space for a download, or no limit when it cannot be known, as for a network folder.
    static long Room(string to)
    {
        try
        {
            return Math.Max(0, new DriveInfo(Path.GetPathRoot(Path.GetFullPath(to))).AvailableFreeSpace - KeepFree);
        }
        catch (Exception e) when (e is ArgumentException || e is IOException || e is UnauthorizedAccessException)
        {
            return long.MaxValue;
        }
    }

    public static long DownloadSlack = 16L * 1024 * 1024;

    // Writes beside the path that the user picked, marks the file as coming from the internet, and then moves it there.
    public static void Download(SftpClient c, string path, string to, Action<long> progress, Func<bool> stop, long size = long.MaxValue)
    {
        // A log may grow meanwhile, but a "file" must not go on for ever.
        long most = size > long.MaxValue / 4 ? long.MaxValue : Math.Max(0, size) + Math.Max(DownloadSlack, Math.Max(0, size) / 10);
        long room = Room(to);
        if (size < long.MaxValue / 4 && size > room)
            throw new SftpError(SftpError.Limit, "There is not enough free space on this drive for this file.");
        most = Math.Min(most, room);
        string tmp = to + ".chilli-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
        try
        {
            long n = 0;
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                c.ReadTo(
                    path,
                    0,
                    long.MaxValue,
                    b =>
                    {
                        n += b.Length;
                        if (n > most)
                            throw new SftpError(
                                SftpError.Limit,
                                "Stopped: the machine sent much more than the size it gave for this file."
                            );
                        f.Write(b, 0, b.Length);
                        progress?.Invoke(n);
                    },
                    stop
                );
            try
            {
                // On a Mac this would be a second file with that name.
                if (!Os.Mac)
                    File.WriteAllText(tmp + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", Encoding.ASCII);
            }
            catch (Exception e) when (e is IOException || e is NotSupportedException || e is ArgumentException) { } // FAT and exFAT disks have no marks
            File.Move(tmp, to, true);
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
    }
}
