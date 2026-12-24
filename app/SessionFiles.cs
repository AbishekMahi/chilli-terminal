using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// The Files tab: what a session really touched, from the record of Claude Code and those of its sub-agents.
// Edits = every finished edit with its line counts. Pictures = given to Claude by the user ("sent"), or opened by
// Claude or returned by a tool ("claude").
// Only new bytes are read. The record is untrusted text: paths are only shown, the window checks them before it
// touches a file, and a picture is addressed by its place in the record.
sealed class SessionFiles
{
    public const int MaxLine = 48 * 1024 * 1024,
        MaxEdits = 1000,
        MaxPics = 500;
    const int MaxOpened = 4000,
        MinLine = 20,
        ChunkSize = 1 << 20;

    public sealed class Edit
    {
        public string Path;
        public int Add,
            Del,
            Times;
        public long At;
        public bool New;
    }

    // Pos and Len = the line in the record, Part = which picture of that line. Pos -1 = only the file in Path.
    public sealed class Pic
    {
        public string Kind,
            Path,
            File;
        public long At,
            Pos = -1;
        public int Len,
            Part;
        public string Key => Pos >= 0 ? System.IO.Path.GetFileNameWithoutExtension(File) + ":" + Pos + ":" + Part : "file:" + Path;
    }

    readonly Dictionary<string, long> offs = new Dictionary<string, long>(Os.NameSet);
    public readonly Dictionary<string, Edit> Edits = new Dictionary<string, Edit>(Os.NameSet);
    public readonly List<Pic> Pics = new List<Pic>();

    // tool call -> the picture file it opened
    readonly Dictionary<string, string> opened = new Dictionary<string, string>();

    // sent pictures whose file is named in a later line
    readonly List<Pic> unnamed = new List<Pic>();
    public int Version { get; private set; }
    static readonly byte[][] Wanted = new[]
    {
        "\"structuredPatch\"",
        "\"bashEditDiff\"",
        "\"type\":\"image\"",
        "[Image: source: ",
        "\"inlinedImagePaths\"",
        "\"tool_use\"",
    }
        .Select(Encoding.UTF8.GetBytes)
        .ToArray();
    static readonly byte[] Blob = Encoding.UTF8.GetBytes("{\"type\":\"api-request-blob\"");
    static readonly Regex Source = new Regex(@"\[Image: source: ([^\]\r\n]{1,1024})\]"),
        Picture = new Regex(@"\.(?:png|jpe?g|gif|webp|bmp)$", RegexOptions.IgnoreCase);

    // Reads what is new in one record; true = something was added. After a record got shorter, everything starts
    // again.
    public bool Read(string file)
    {
        offs.TryGetValue(file, out long at);
        int was = Version;
        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
        {
            long len = fs.Length;
            if (len == at)
                return false;
            if (len < at)
            {
                offs.Clear();
                Edits.Clear();
                Pics.Clear();
                opened.Clear();
                unnamed.Clear();
                Version++;
                at = 0;
            }
            fs.Seek(at, SeekOrigin.Begin);
            var chunk = new byte[(int)Math.Clamp(fs.Length - at, 1, ChunkSize)]; // most reads are one new line
            var line = new MemoryStream();
            long start = at;
            bool skip = false;
            int n;
            while ((n = fs.Read(chunk, 0, chunk.Length)) > 0)
            {
                int s = 0;
                while (s < n)
                {
                    int nl = Array.IndexOf(chunk, (byte)'\n', s, n - s);
                    if (nl < 0)
                    {
                        if (!skip)
                            line.Write(chunk, s, n - s);
                        if (line.Length > MaxLine)
                        {
                            skip = true;
                            line.SetLength(0);
                        }
                        break;
                    }
                    int take = nl - s;
                    if (!skip)
                    {
                        line.Write(chunk, s, take);
                        try
                        {
                            Line(file, start, line.GetBuffer(), (int)line.Length);
                        }
                        catch (JsonException) { }
                        catch (InvalidOperationException) { }
                    }
                    start = fs.Position - n + nl + 1;
                    line.SetLength(0);
                    skip = false;
                    s = nl + 1;
                }
            }
            offs[file] = start; // a line still being written is read again next time
        }
        return Version != was;
    }

    static string Str(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
    }

    static IEnumerable<JsonElement> List(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().ToArray()
            : new JsonElement[0];
    }

    static bool HasWanted(ReadOnlySpan<byte> line)
    {
        foreach (var w in Wanted)
            if (line.IndexOf(w) >= 0)
                return true;
        return false;
    }

    void Line(string file, long pos, byte[] b, int n)
    {
        var sp = new ReadOnlySpan<byte>(b, 0, n);
        if (n < MinLine || sp.StartsWith(Blob))
            return;
        if (!HasWanted(sp))
            return;
        using (var d = JsonDocument.Parse(new ReadOnlyMemory<byte>(b, 0, n)))
        {
            var r = d.RootElement;
            string type = Str(r, "type");
            if (type != "user" && type != "assistant" && type != "attachment")
                return;
            long at = DateTimeOffset.TryParse(Str(r, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts)
                ? ts.ToUnixTimeMilliseconds()
                : 0;
            if (type == "attachment")
            {
                // a message typed while Claude was working: its pictures are files
                if (r.TryGetProperty("attachment", out var a))
                    foreach (var p in List(a, "inlinedImagePaths"))
                        if (p.ValueKind == JsonValueKind.String)
                            Add(
                                new Pic
                                {
                                    Kind = "sent",
                                    Path = p.GetString(),
                                    File = file,
                                    At = at,
                                }
                            );
                return;
            }
            var m = r.TryGetProperty("message", out var mv) ? mv : default;
            if (type == "assistant")
            {
                foreach (var c in List(m, "content"))
                    if (
                        Str(c, "type") == "tool_use"
                        && c.TryGetProperty("input", out var inp)
                        && Str(inp, "file_path") is string fp
                        && Picture.IsMatch(fp)
                        && Str(c, "id") is string id
                    )
                    {
                        if (opened.Count > MaxOpened)
                            opened.Clear();
                        opened[id] = fp;
                    }
                return;
            }
            if (
                r.TryGetProperty("toolUseResult", out var res)
                && Str(res, "filePath") is string path
                && res.TryGetProperty("structuredPatch", out _)
            )
                Count(path, List(res, "structuredPatch"), Str(res, "type") == "create", Str(res, "content"), at);
            // files that a shell command changed
            if (res.ValueKind == JsonValueKind.Object && res.TryGetProperty("bashEditDiff", out var bd))
                foreach (var f in List(bd, "files"))
                    if (Str(f, "filePath") is string fp2)
                        Count(
                            fp2,
                            List(f, "hunks"),
                            f.TryGetProperty("created", out var cr) && cr.ValueKind == JsonValueKind.True,
                            null,
                            at
                        );
            var content = List(m, "content");
            int part = 0;
            bool sent = false;
            if (m.ValueKind == JsonValueKind.Object && m.TryGetProperty("content", out var text) && text.ValueKind == JsonValueKind.String)
                Names(text.GetString());
            foreach (var c in content)
            {
                string k = Str(c, "type");
                if (k == "text")
                    Names(Str(c, "text"));
                else if (k == "image")
                {
                    if (!sent)
                    {
                        unnamed.Clear();
                        sent = true;
                    }
                    var p = new Pic
                    {
                        Kind = "sent",
                        File = file,
                        At = at,
                        Pos = pos,
                        Len = n,
                        Part = part++,
                    };
                    unnamed.Add(p);
                    Add(p);
                }
                else if (k == "tool_result")
                    foreach (var x in List(c, "content"))
                        if (Str(x, "type") == "image")
                        {
                            string f = Str(c, "tool_use_id") is string id && opened.TryGetValue(id, out string o) ? o : null;
                            Add(
                                new Pic
                                {
                                    Kind = "claude",
                                    Path = f,
                                    File = file,
                                    At = at,
                                    Pos = pos,
                                    Len = n,
                                    Part = part++,
                                }
                            );
                        }
            }
        }
    }

    void Names(string text)
    {
        if (unnamed.Count == 0 || text == null || !text.StartsWith("[Image: source: ", StringComparison.Ordinal))
            return;
        foreach (Match x in Source.Matches(text))
        {
            if (unnamed.Count == 0)
                break;
            unnamed[0].Path = x.Groups[1].Value;
            unnamed.RemoveAt(0);
            Version++;
        }
    }

    void Add(Pic p)
    {
        Pics.Add(p);
        if (Pics.Count > MaxPics)
            Pics.RemoveAt(0);
        Version++;
    }

    void Count(string path, IEnumerable<JsonElement> hunks, bool made, string whole, long at)
    {
        int add = 0,
            del = 0;
        foreach (var h in hunks)
        foreach (var l in List(h, "lines"))
            if (l.ValueKind == JsonValueKind.String)
            {
                string s = l.GetString();
                if (s.StartsWith("+", StringComparison.Ordinal))
                    add++;
                else if (s.StartsWith("-", StringComparison.Ordinal))
                    del++;
            }
        if (made && add == 0)
            add = Lines(whole);
        if (!Edits.TryGetValue(path, out var e))
        {
            if (Edits.Count >= MaxEdits)
                Edits.Remove(Edits.Values.OrderBy(x => x.At).First().Path);
            Edits[path] = e = new Edit { Path = path, New = made };
        }
        e.Add += add;
        e.Del += del;
        e.Times++;
        e.At = Math.Max(e.At, at);
        Version++;
    }

    public static int Lines(string s)
    {
        if (string.IsNullOrEmpty(s))
            return 0;
        int n = 1;
        foreach (char c in s)
            if (c == '\n')
                n++;
        return s[s.Length - 1] == '\n' ? n - 1 : n;
    }

    // One entry per file: the newest picture.
    public List<Pic> Shown()
    {
        var seen = new HashSet<string>(Os.NameSet);
        var o = new List<Pic>();
        foreach (var p in Pics.OrderByDescending(x => x.At))
            if (p.Path == null || seen.Add(p.Kind + p.Path))
                o.Add(p);
        return o;
    }

    // The picture itself, out of the record; null = not there any more.
    public static byte[] Bytes(Pic p, out string kind)
    {
        kind = null;
        if (p == null || p.Pos < 0 || p.Len <= 0 || p.Len > MaxLine)
            return null;
        var b = new byte[p.Len];
        using (var fs = new FileStream(p.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            fs.Seek(p.Pos, SeekOrigin.Begin);
            if (fs.ReadAtLeast(b, b.Length, false) < b.Length)
                return null;
        }
        using (var d = JsonDocument.Parse(b))
        {
            int i = 0;
            if (!d.RootElement.TryGetProperty("message", out var m))
                return null;
            foreach (var c in List(m, "content"))
            foreach (var x in Str(c, "type") == "tool_result" ? List(c, "content") : new[] { c })
            {
                if (Str(x, "type") != "image" || i++ != p.Part)
                    continue;
                if (!x.TryGetProperty("source", out var s))
                    return null;
                string mt = Str(s, "media_type"),
                    data = Str(s, "data");
                if (data == null)
                    return null;
                kind =
                    mt == "image/jpeg" ? "jpg"
                    : mt == "image/gif" ? "gif"
                    : mt == "image/webp" ? "webp"
                    : "png";
                return Convert.FromBase64String(data);
            }
        }
        return null;
    }
}
