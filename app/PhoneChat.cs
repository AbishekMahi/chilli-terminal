using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// The chat a paired phone sees: the end of Claude's own record of exactly this session, as short items. Only what was said and
// one line for each step: no results, no thinking, no sub-agents. A picture is only named here (p = its key).
// web/remote.js hides keys and passwords before anything leaves the computer and cuts after that: half a key would not be
// recognised, so nothing is cut here. A text over the limit is left out whole.
static class PhoneChat
{
    public sealed class Item
    {
        public string k { get; set; }
        public string x { get; set; }
        public string n { get; set; }
        public string p { get; set; }
    } // k: me | ai | step (n = tool) | note | pic (x = name, p = key)

    public const int Most = 60,
        MaxText = 100000,
        Tail = 1536 * 1024,
        Far = 16 * 1024 * 1024,
        PerText = 4,
        Enough = 12;
    static readonly int[] Steps = { Tail, 5 * 1024 * 1024, Far };
    static readonly Regex Notice = new Regex(@"^\s*<[a-z][\w-]*[ >/]"); // system notices and command echoes, not the user's words

    // a picture's place in the picture folder of the PC, written by Claude: `/a b/c.png` or /a/c.png, C:\a\c.png
    static readonly Regex Named = new Regex(
        @"`((?:[A-Za-z]:[\\/]|/)[^`\r\n]{1,400}\.(?:png|jpe?g|gif|webp))`|(?<![\w/\\:.~-])((?:[A-Za-z]:[\\/]|/)[^\s`""'<>|*?()\[\]]{1,400}\.(?:png|jpe?g|gif|webp))(?!\w)",
        RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(200)
    );

    public static List<Item> Read(string file)
    { // pictures make lines long: look further back only as far as needed
        List<Item> l = null;
        foreach (int most in Steps)
        {
            l = Parse(End(file, most, out bool cut));
            if (!cut || l.Count >= Enough)
                break;
        }
        return l;
    }

    static byte[] End(string file, int most, out bool cut)
    {
        byte[] b;
        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            long len = fs.Length,
                from = Math.Max(0, len - most);
            cut = from > 0;
            fs.Seek(from, SeekOrigin.Begin);
            b = new byte[len - from];
            int n = 0;
            while (n < b.Length)
            {
                int r = fs.Read(b, n, b.Length - n);
                if (r <= 0)
                    break;
                n += r;
            }
            if (n < b.Length)
                Array.Resize(ref b, n);
        }
        int a = cut ? Array.IndexOf(b, (byte)10) + 1 : 0,
            z = Array.LastIndexOf(b, (byte)10); // whole lines only
        return z < a ? new byte[0] : b.AsSpan(a, z - a).ToArray();
    }

    // the picture with this key, if it still stands among the items a phone sees now: bytes out of the record, or the path of a file
    public static byte[] Picture(string file, string key, out string path)
    {
        path = null;
        if (key == null || !Regex.IsMatch(key, @"\A[rf][0-9a-f-]{1,60}\z"))
            return null;
        foreach (int most in Steps)
        {
            var b = End(file, most, out bool cut);
            var found = new Found { Key = key };
            var l = Parse(b, found);
            if ((!cut || l.Count >= Enough || most == Far) && l.Exists(i => i.p == key))
            {
                path = found.Path;
                return found.Data;
            }
            if (!cut)
                return null;
        }
        return null;
    }

    sealed class Found
    {
        public string Key,
            Path;
        public byte[] Data;
    }

    static string FileKey(string path)
    {
        return "f"
            + Convert
                .ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(path)))
                .Substring(0, 32)
                .ToLowerInvariant();
    }

    static void Pic(List<Item> l, JsonElement x, string uuid, ref int part, string name, Found want)
    {
        string key = "r" + uuid + "-" + part++;
        l.Add(
            new Item
            {
                k = "pic",
                x = name,
                p = key,
            }
        );
        if (want != null && want.Key == key && x.TryGetProperty("source", out var s) && Str(s, "data") is string d)
            try
            {
                want.Data = Convert.FromBase64String(d);
            }
            catch (FormatException) { }
    }

    static void Files(List<Item> l, string s, Found want)
    {
        if (s == null || s.Length > MaxText)
            return;
        int n = 0,
            tried = 0;
        var seen = new HashSet<string>();
        try
        {
            foreach (Match m in Named.Matches(s))
            {
                string f = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                if (n >= PerText || tried >= 12)
                    break;
                if (!seen.Add(f))
                    continue;
                tried++;
                try
                {
                    if (!SafePath.IsLocalDrivePath(f) || !File.Exists(f))
                        continue;
                }
                catch
                {
                    continue;
                }
                n++;
                string key = FileKey(f);
                l.Add(
                    new Item
                    {
                        k = "pic",
                        x = f.Substring(f.LastIndexOfAny(new[] { '/', '\\' }) + 1),
                        p = key,
                    }
                );
                if (want != null && want.Key == key)
                    want.Path = f;
            }
        }
        catch (RegexMatchTimeoutException) { }
    }

    static readonly byte[] Has = Encoding.UTF8.GetBytes("\"message\"");

    public static List<Item> Parse(string text)
    {
        return Parse(Encoding.UTF8.GetBytes(text));
    }

    static List<Item> Parse(byte[] all, Found want = null)
    {
        var l = new List<Item>();
        for (int from = 0, to; from < all.Length; from = to + 1)
        {
            to = Array.IndexOf(all, (byte)10, from);
            if (to < 0)
                to = all.Length;
            var line = new ReadOnlyMemory<byte>(all, from, to - from);
            if (line.Length < 10 || line.Span.IndexOf(Has) < 0)
                continue;
            try
            {
                using (var d = JsonDocument.Parse(line))
                {
                    var r = d.RootElement;
                    string t = Str(r, "type");
                    if (t != "user" && t != "assistant")
                        continue;
                    if (Yes(r, "isSidechain") || Yes(r, "isMeta") || Yes(r, "isCompactSummary") || Yes(r, "isVisibleInTranscriptOnly"))
                        continue;
                    if (
                        !r.TryGetProperty("message", out var m)
                        || m.ValueKind != JsonValueKind.Object
                        || !m.TryGetProperty("content", out var c)
                    )
                        continue;
                    string uuid = Str(r, "uuid");
                    if (uuid == null || !Regex.IsMatch(uuid, @"\A[0-9a-f-]{8,40}\z"))
                        uuid = null;
                    int part = 0;
                    if (c.ValueKind == JsonValueKind.String)
                    {
                        Say(l, t, c.GetString());
                        if (t == "assistant")
                            Files(l, c.GetString(), want);
                    }
                    else if (c.ValueKind == JsonValueKind.Array)
                        foreach (var x in c.EnumerateArray())
                        {
                            string k = Str(x, "type");
                            if (k == "text")
                            {
                                Say(l, t, Str(x, "text"));
                                if (t == "assistant")
                                    Files(l, Str(x, "text"), want);
                            }
                            else if (k == "image" && t == "user")
                            {
                                if (uuid == null)
                                    l.Add(new Item { k = "note", x = "Picture sent" });
                                else
                                    Pic(l, x, uuid, ref part, "Picture you sent", want);
                            }
                            else if (
                                k == "tool_result"
                                && t == "user"
                                && uuid != null
                                && x.TryGetProperty("content", out var rc)
                                && rc.ValueKind == JsonValueKind.Array
                            )
                            {
                                foreach (var y in rc.EnumerateArray())
                                    if (Str(y, "type") == "image")
                                        Pic(l, y, uuid, ref part, "Picture Claude looked at", want);
                            }
                            else if (k == "tool_use" && t == "assistant")
                                l.Add(
                                    new Item
                                    {
                                        k = "step",
                                        n = OneLine(Str(x, "name")),
                                        x = What(x),
                                    }
                                );
                        }
                }
            }
            catch (JsonException) { }
            catch (InvalidOperationException) { }
            if (l.Count > Most * 4)
                l.RemoveRange(0, l.Count - Most * 2);
        }
        if (l.Count > Most)
            l.RemoveRange(0, l.Count - Most);
        return l;
    }

    static void Say(List<Item> l, string who, string s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return;
        if (who == "user")
        {
            if (Notice.IsMatch(s) || s.StartsWith("Caveat:", StringComparison.Ordinal))
                return;
            if (s.StartsWith("[Request interrupted", StringComparison.Ordinal))
            {
                l.Add(new Item { k = "note", x = "Stopped by you" });
                return;
            }
        }
        s = s.Replace("\r", "").Trim();
        l.Add(new Item { k = who == "user" ? "me" : "ai", x = s.Length <= MaxText ? s : "(A very long text. It is on your computer.)" });
    }

    static string What(JsonElement tool)
    {
        if (!tool.TryGetProperty("input", out var i) || i.ValueKind != JsonValueKind.Object)
            return "";
        foreach (var k in new[] { "description", "command", "file_path", "path", "pattern", "url", "query" })
        {
            string v = Str(i, k);
            if (string.IsNullOrWhiteSpace(v))
                continue;
            if (k == "file_path" || k == "path")
                v = v.Substring(v.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            return OneLine(v);
        }
        return "";
    }

    static string OneLine(string s)
    {
        return s == null || s.Length > 20000 ? "" : Regex.Replace(s, @"\s+", " ").Trim();
    }

    static string Str(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
    }

    static bool Yes(JsonElement e, string k)
    {
        return e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
    }
}
