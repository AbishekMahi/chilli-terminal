using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public long? a { get; set; } // where its line starts in the record
        public int? i { get; set; } // its place among the items of that line
        public bool? w { get; set; } // sent while Claude works and still waiting
    } // k: me | ai | step (n = tool) | note | pic (x = name, p = key)

    static readonly Regex Pasted = new Regex(@"</?pasted_content\b[^<>\n]{0,200}>\n?");

    public const int Most = 60,
        MaxText = 100000,
        Tail = 1536 * 1024,
        Far = 16 * 1024 * 1024,
        PerText = 4,
        Enough = 12;
    const int Chunk = 1024 * 1024;
    static readonly int[] Steps = { Tail, 5 * 1024 * 1024, Far };
    static readonly Regex Notice = new Regex(@"^\s*<[a-z][\w-]*[ >/]"); // system notices and command echoes, not the user's words

    // a picture's place in the picture folder of the PC, written by Claude: `/a b/c.png` or /a/c.png, C:\a\c.png
    static readonly Regex Named = new Regex(
        @"`((?:[A-Za-z]:[\\/]|/)[^`\r\n]{1,400}\.(?:png|jpe?g|gif|webp))`|(?<![\w/\\:.~-])((?:[A-Za-z]:[\\/]|/)[^\s`""'<>|*?()\[\]]{1,400}\.(?:png|jpe?g|gif|webp))(?!\w)",
        RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(200)
    );

    // one block of the chat: its items, and where it begins in the record (0 = the start of the conversation)
    public sealed record Block(List<Item> Items, long From);

    public static List<Item> Read(string file)
    {
        return Before(file).Items;
    }

    // the items that end before this position (the end of the record by default), read backwards from there and never the
    // whole file. null = the position does not fit this record: it is not the one it was taken from
    public static Block Before(string file, long before = long.MaxValue)
    { // pictures make lines long: look further back only as far as needed
        List<Item> l = null;
        long from = 0;
        foreach (int most in Steps)
        {
            var b = Slice(file, before, most, out long start);
            if (b == null)
                return null;
            l = Parse(b, null, start, before == long.MaxValue);
            from = start;
            if (start == 0 || l.Count >= Enough)
                break;
        }
        // not more than one answer holds (the page cuts each text again); a line is never split between two answers
        int cut = l.Count - Most;
        if (cut > 0)
        {
            int at = cut;
            while (at < l.Count && l[at].a == l[at - 1].a)
                at++;
            if (at == l.Count) // one line holds all of them: it stays whole
                for (at = cut; at > 0 && l[at - 1].a == l[at].a; )
                    at--;
            l.RemoveRange(0, at);
            if (at > 0)
                from = l[0].a.Value;
        }
        return new Block(l, from);
    }

    // one item's whole text, by where it stands; null = not there any more
    public static Item Full(string file, long at, int n)
    {
        var line = LineAt(file, at);
        if (line == null || n < 0)
            return null;
        var l = Parse(line, null, at);
        return n < l.Count && l[n].k is "me" or "ai" ? l[n] : null;
    }

    // the whole line that begins here; null = no line begins here
    static byte[] LineAt(string file, long at)
    {
        using var fs = Open(file);
        if (at < 0 || at >= fs.Length || !LineStart(fs, at))
            return null;
        fs.Seek(at, SeekOrigin.Begin);
        var line = new MemoryStream();
        var buf = new byte[Chunk];
        int r;
        while (line.Length <= Far && (r = fs.Read(buf, 0, buf.Length)) > 0)
        {
            int nl = Array.IndexOf(buf, (byte)10, 0, r);
            line.Write(buf, 0, nl < 0 ? r : nl);
            if (nl >= 0)
                return line.ToArray();
        }
        return null;
    }

    static FileStream Open(string file)
    {
        return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    static bool LineStart(FileStream fs, long at)
    {
        if (at == 0)
            return true;
        fs.Seek(at - 1, SeekOrigin.Begin);
        return fs.ReadByte() == 10;
    }

    // whole lines that end before "before", at most "most" bytes of them; start = where they begin
    static byte[] Slice(string file, long before, int most, out long start)
    {
        start = 0;
        using var fs = Open(file);
        long len = fs.Length,
            end = Math.Min(before, len);
        if (before != long.MaxValue && (before < 0 || before > len || !LineStart(fs, before)))
            return null;
        long from = Math.Max(0, end - most);
        fs.Seek(from, SeekOrigin.Begin);
        var b = new byte[end - from];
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
        int a = from > 0 ? Array.IndexOf(b, (byte)10) + 1 : 0,
            z = Array.LastIndexOf(b, (byte)10); // whole lines only
        if (from > 0 && (a == 0 || a > z))
        { // one line longer than the block: it is left out, and the next block ends where it begins
            var buf = new byte[Chunk];
            for (long at = from; at > 0; )
            {
                int size = (int)Math.Min(Chunk, at);
                at -= size;
                fs.Seek(at, SeekOrigin.Begin);
                for (int got = 0, r; got < size && (r = fs.Read(buf, got, size - got)) > 0; )
                    got += r;
                int nl = Array.LastIndexOf(buf, (byte)10, size - 1);
                if (nl >= 0)
                {
                    start = at + nl + 1;
                    break;
                }
            }
            return Array.Empty<byte>();
        }
        start = from + a;
        return z < a ? Array.Empty<byte>() : b.AsSpan(a, z - a).ToArray();
    }

    // the picture with this key: bytes out of the record, or the path of a file. at: the line it was sent to a phone from;
    // without it, only one that still stands among the newest items
    public static byte[] Picture(string file, string key, out string path, long at = -1)
    {
        path = null;
        if (key == null || !Regex.IsMatch(key, @"\A[rf][0-9a-f-]{1,60}\z"))
            return null;
        if (at >= 0)
        {
            var one = LineAt(file, at);
            var had = new Found { Key = key };
            if (one != null && Parse(one, had).Exists(i => i.p == key))
            {
                path = had.Path;
                return had.Data;
            }
        }
        foreach (int most in Steps)
        {
            var b = Slice(file, long.MaxValue, most, out long start);
            if (b == null)
                return null;
            bool cut = start > 0;
            var found = new Found { Key = key };
            var l = Parse(b, found);
            if (l.Count > Most)
                l.RemoveRange(0, l.Count - Most);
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
        var l = Parse(Encoding.UTF8.GetBytes(text));
        if (l.Count > Most)
            l.RemoveRange(0, l.Count - Most);
        return l;
    }

    static void Mark(List<Item> l, int first, long at)
    {
        for (int n = first; n < l.Count; n++)
            (l[n].a, l[n].i) = (at, n - first);
    }

    static string Uuid(JsonElement e, string k)
    {
        string s = Str(e, k);
        return s != null && Regex.IsMatch(s, @"\A[0-9a-f-]{8,40}\z") ? s : null;
    }

    const int MaxWaiting = 20;

    // the queue of messages sent while Claude works. A name not known here ends the waiting: better gone than for ever
    static void Waits(List<(string words, long at)> waiting, JsonElement r, long at)
    {
        string op = Str(r, "operation"),
            words = Str(r, "content");
        if (op == "enqueue")
        {
            if (words != null && words.Length <= MaxText && waiting.Count < MaxWaiting)
                waiting.Add((words, at));
            return;
        }
        int n = words == null ? -1 : waiting.FindIndex(x => x.words == words);
        if (n >= 0)
            waiting.RemoveAt(n);
        else if (op is "remove" or "dequeue" && words == null && waiting.Count > 0)
            waiting.RemoveAt(0); // the queue gives them out in order
        else
            waiting.Clear();
    }

    // a queued message as Claude got it: only what the user typed, never what another session, agent or task put there
    static void Delivered(List<Item> l, List<(string words, long at)> waiting, List<(int at, string uuid)> said, JsonElement r, Found want)
    {
        if (
            !r.TryGetProperty("attachment", out var a)
            || a.ValueKind != JsonValueKind.Object
            || Str(a, "type") != "queued_command"
            || !a.TryGetProperty("prompt", out var prompt)
        )
            return;
        var parts = prompt.ValueKind == JsonValueKind.Array ? prompt.EnumerateArray().ToList() : null;
        string words = parts == null ? (prompt.ValueKind == JsonValueKind.String ? prompt.GetString() : null) : null;
        foreach (var x in parts ?? new List<JsonElement>())
            if (Str(x, "type") == "text")
                words = (words == null ? "" : words + "\n") + Str(x, "text");
        if (words != null)
            waiting.RemoveAll(x => x.words == words);
        if (Str(a, "commandMode") != "prompt" || Yes(r, "isSidechain") || Yes(r, "isMeta"))
            return;
        if (a.TryGetProperty("origin", out var origin) && origin.ValueKind != JsonValueKind.Null)
        {
            if (Str(origin, "kind") != "human")
                return;
        }
        else if (words != null && Notice.IsMatch(words))
            return;
        string from = Uuid(a, "source_uuid"),
            own = Uuid(r, "uuid");
        if (from != null && said.Exists(x => x.uuid == from))
            return;
        if (words != null)
            Say(l, "user", words);
        int part = 0;
        foreach (var x in parts ?? new List<JsonElement>())
            if (Str(x, "type") == "image" && own != null)
                Pic(l, x, own, ref part, "Picture you sent", want);
        foreach (var id in new[] { from, own })
            if (id != null)
                said.Add((l.Count, id));
    }

    static readonly byte[] Queued = Encoding.UTF8.GetBytes("\"queued_command\""),
        Queue = Encoding.UTF8.GetBytes("\"queue-operation\"");

    // newest: the block ends at the end of the record, so a message that still waits is shown
    static List<Item> Parse(byte[] all, Found want = null, long start = 0, bool newest = true)
    {
        var l = new List<Item>();
        var waiting = new List<(string words, long at)>(); // sent while Claude works, not yet with Claude
        var said = new List<(int at, string uuid)>(); // where a message that came out of the queue stands
        for (int from = 0, to; from < all.Length; from = to + 1)
        {
            to = Array.IndexOf(all, (byte)10, from);
            if (to < 0)
                to = all.Length;
            var line = new ReadOnlyMemory<byte>(all, from, to - from);
            if (line.Length < 10 || line.Span.IndexOf(Has) < 0 && line.Span.IndexOf(Queued) < 0 && line.Span.IndexOf(Queue) < 0)
                continue;
            int first = l.Count;
            try
            {
                using (var d = JsonDocument.Parse(line))
                {
                    var r = d.RootElement;
                    string t = Str(r, "type");
                    if (t == "queue-operation")
                    {
                        Waits(waiting, r, start + from);
                        continue;
                    }
                    if (t == "attachment")
                    {
                        Delivered(l, waiting, said, r, want);
                        Mark(l, first, start + from);
                        continue;
                    }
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
                    string uuid = Uuid(r, "uuid");
                    // the same message written once more as a user line: shown once
                    if (t == "user" && uuid != null && said.Exists(x => x.uuid == uuid))
                        continue;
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
                            else if (k == "tool_use" && t == "assistant" && Asked(x) is string asked)
                                Say(l, t, asked); // a plan or a question is shown in full, to read only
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
            Mark(l, first, start + from);
            if (l.Count > Most * 4)
                l.RemoveRange(0, l.Count - Most * 2);
        }
        if (newest)
            foreach (var (words, at) in waiting)
            {
                int before = l.Count;
                Say(l, "user", words);
                for (int n = before; n < l.Count; n++)
                    (l[n].w, l[n].a, l[n].i) = (true, at, n - before);
            }
        return l;
    }

    const int MaxQuestions = 4,
        MaxOptions = 8;

    // the words of a plan or of a question with its choices; null = another tool. Read only: a phone cannot choose
    static string Asked(JsonElement tool)
    {
        string name = Str(tool, "name");
        if (
            name is not ("ExitPlanMode" or "AskUserQuestion")
            || !tool.TryGetProperty("input", out var i)
            || i.ValueKind != JsonValueKind.Object
        )
            return null;
        if (name == "ExitPlanMode")
            return Str(i, "plan") is string plan && !string.IsNullOrWhiteSpace(plan) ? "**Plan**\n\n" + plan : null;
        if (!i.TryGetProperty("questions", out var all) || all.ValueKind != JsonValueKind.Array)
            return null;
        var s = new StringBuilder();
        int n = 0;
        foreach (var q in all.EnumerateArray())
        {
            string words = Str(q, "question");
            if (string.IsNullOrWhiteSpace(words) || n++ >= MaxQuestions || s.Length > MaxText)
                continue;
            s.Append(s.Length > 0 ? "\n\n" : "").Append("**Question**\n\n").Append(words).Append('\n');
            if (!q.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
                continue;
            int m = 0;
            foreach (var o in options.EnumerateArray())
                if (Str(o, "label") is string label && m++ < MaxOptions)
                {
                    s.Append("\n- ").Append(label);
                    if (Str(o, "description") is string d && d.Length > 0)
                        s.Append(": ").Append(d);
                }
        }
        return s.Length == 0 ? null : s.ToString();
    }

    static void Say(List<Item> l, string who, string s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return;
        if (who == "user")
        {
            // pasted words come in a tag of Claude Code; they are the user's own
            bool pasted = s.TrimStart().StartsWith("<pasted_content", StringComparison.Ordinal);
            s = Pasted.Replace(s, "");
            if (string.IsNullOrWhiteSpace(s))
                return;
            if (!pasted && Notice.IsMatch(s) || s.StartsWith("Caveat:", StringComparison.Ordinal))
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
