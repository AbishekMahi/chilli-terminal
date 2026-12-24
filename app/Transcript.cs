using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Reads Claude Code's own record of a conversation (<projects>/<folder>/<session>.jsonl, one JSON object per line): its title,
// how full the context is, and the messages for the chat view. No window in here, so the tests run it.
// Records reach tens of megabytes and are read again and again, so everything works on the bytes of a borrowed buffer, and
// only the lines that matter are parsed.
static class Transcript
{
    const int TitleBytes = 400000,
        UseBytesFirst = 64 * 1024,
        UseBytes = 700000,
        ChatBytes = 3 * 1024 * 1024,
        MinLine = 10,
        MaxPictures = 30, // newest first; older ones are only marked
        MaxPathPictures = 4, // per text
        MaxText = 20000,
        MaxResult = 900,
        MaxSummary = 180;

    public sealed class Use
    {
        public string Model;
        public long Input,
            CacheRead,
            CacheWrite,
            Output;
    }

    // a part of a message; the names are those of the message to the page
    public sealed class Block
    {
        public string k { get; set; } // text, tool, result, img, imgskip (a picture that is not sent)
        public string text { get; set; }
        public string name { get; set; }
        public string sum { get; set; }
        public string data { get; set; }
        internal string Base64,
            Path;
    }

    public sealed class Message
    {
        public string r { get; set; } // user, assistant, tool
        public List<Block> blocks { get; set; } = new List<Block>();
    }

    static readonly string[] SummaryKeys = { "command", "file_path", "path", "pattern", "url", "description", "prompt", "query" };
    static readonly Regex PicturePath = new Regex(
        (Os.Mac ? @"(?<![\w:/])/" : @"[A-Za-z]:\\") + @"[^\s""'<>|*?`]+?\.(?:png|jpe?g|gif|webp)\b",
        RegexOptions.IgnoreCase
    );
    static readonly Regex Notice = new Regex(@"^\s*<[a-z][\w-]*[ >/]");

    static FileStream Open(string file)
    {
        return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
    }

    delegate T Reader<T>(ReadOnlyMemory<byte> bytes);

    // gives "read" the bytes from "from" to the end of the file; they are only valid inside it
    static T ReadFrom<T>(FileStream fs, long from, Reader<T> read)
    {
        int size = checked((int)(fs.Length - from));
        var buffer = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            fs.Seek(from, SeekOrigin.Begin);
            int got = fs.ReadAtLeast(buffer.AsSpan(0, size), size, false);
            return read(new ReadOnlyMemory<byte>(buffer, 0, got));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // ---------------- title ----------------
    // the newest title in the last part of the record, "" = none
    public static string Title(string file)
    {
        try
        {
            using (var fs = Open(file))
                return ReadFrom(fs, Math.Max(0, fs.Length - TitleBytes), LastTitle) ?? "";
        }
        catch
        {
            return "";
        }
    }

    static string LastTitle(ReadOnlyMemory<byte> bytes)
    {
        var rest = bytes.Span;
        while (true)
        {
            int at = Math.Max(rest.LastIndexOf("\"aiTitle\":\""u8), rest.LastIndexOf("\"customTitle\":\""u8));
            if (at < 0)
                return null;
            var value = rest.Slice(at + rest.Slice(at).IndexOf((byte)':') + 1);
            int end = EndOfString(value);
            if (end > 0)
                return JsonSerializer.Deserialize<string>(value.Slice(0, end));
            rest = rest.Slice(0, at);
        }
    }

    // value starts with a quote; the length up to and with the closing one, 0 = it is cut off
    static int EndOfString(ReadOnlySpan<byte> value)
    {
        for (int i = 1; i < value.Length; i++)
            if (value[i] == '\\')
                i++;
            else if (value[i] == '"')
                return i + 1;
        return 0;
    }

    // ---------------- how full the context is ----------------
    // from the newest answer of the main conversation; null = none in the last part of the record
    public static Use LastUse(string file)
    {
        using (var fs = Open(file))
        {
            long length = fs.Length;
            // the answer is nearly always close to the end
            var use = ReadFrom(fs, Math.Max(0, length - UseBytesFirst), FindUse);
            return use ?? (length > UseBytesFirst ? ReadFrom(fs, Math.Max(0, length - UseBytes), FindUse) : null);
        }
    }

    static Use FindUse(ReadOnlyMemory<byte> bytes)
    {
        while (bytes.Length > 0)
        {
            int start = bytes.Span.LastIndexOf((byte)'\n') + 1;
            var use = UseOf(bytes.Slice(start));
            if (use != null)
                return use;
            bytes = bytes.Slice(0, Math.Max(0, start - 1));
        }
        return null;
    }

    static Use UseOf(ReadOnlyMemory<byte> line)
    {
        var text = line.Span;
        if (text.IndexOf("\"usage\""u8) < 0 || text.IndexOf("\"assistant\""u8) < 0 || text.IndexOf("\"isSidechain\":true"u8) >= 0)
            return null;
        try
        {
            using (var d = JsonDocument.Parse(line))
            {
                if (!d.RootElement.TryGetProperty("message", out var message) || !message.TryGetProperty("usage", out var usage))
                    return null;
                string model = message.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : "";
                if (model == "<synthetic>")
                    return null; // written by Claude Code itself, without numbers
                return new Use
                {
                    Model = model,
                    Input = Number(usage, "input_tokens"),
                    CacheRead = Number(usage, "cache_read_input_tokens"),
                    CacheWrite = Number(usage, "cache_creation_input_tokens"),
                    Output = Number(usage, "output_tokens"),
                };
            }
        }
        catch
        {
            return null; // the first line of the part is cut, the last one may still be written
        }
    }

    static long Number(JsonElement e, string key)
    {
        return e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
    }

    // ---------------- chat view ----------------
    // The messages after "offset" (0 = the last part of the record), and in offset where to go on next time. null = no complete
    // line yet. picture turns base64 text or a path (one of them is null) into what the page shows, null = cannot be shown.
    public static List<Message> Chat(string file, ref long offset, Func<string, string, string> picture)
    {
        using (var fs = Open(file))
        {
            long length = fs.Length,
                from = offset > 0 ? offset : Math.Max(0, length - ChatBytes);
            if (from >= length)
            {
                offset = length;
                return null;
            }
            bool cut = offset <= 0 && from > 0; // starts somewhere in a line
            int used = 0;
            var messages = ReadFrom(
                fs,
                from,
                bytes =>
                {
                    used = bytes.Span.LastIndexOf((byte)'\n') + 1;
                    if (used == 0)
                        return null;
                    int start = cut ? bytes.Span.IndexOf((byte)'\n') + 1 : 0;
                    return Messages(bytes.Slice(start, used - start), picture);
                }
            );
            offset = from + used;
            return messages;
        }
    }

    // from the last line to the first, so only the newest pictures are ever taken out of the record
    static List<Message> Messages(ReadOnlyMemory<byte> bytes, Func<string, string, string> picture)
    {
        var list = new List<Message>();
        int pictures = 0;
        while (bytes.Length > 0)
        {
            bytes = bytes.Slice(0, bytes.Length - 1); // its line break
            int start = bytes.Span.LastIndexOf((byte)'\n') + 1;
            var line = bytes.Slice(start);
            bytes = bytes.Slice(0, start);
            if (line.Length < MinLine || line.Span.IndexOf("\"message\""u8) < 0)
                continue;
            Message message;
            try
            {
                message = MessageOf(line);
            }
            catch
            {
                continue; // not readable: the others still are
            }
            if (message == null || message.blocks.Count == 0)
                continue;
            for (int i = message.blocks.Count - 1; i >= 0; i--)
            {
                var block = message.blocks[i];
                if (block.k != "img")
                    continue;
                if (pictures++ < MaxPictures)
                    block.data = picture(block.Base64, block.Path);
                block.Base64 = null;
                if (block.data == null)
                    block.k = "imgskip";
            }
            list.Add(message);
        }
        list.Reverse();
        return list;
    }

    static bool IsTrue(JsonElement e, string key)
    {
        return e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
    }

    static string TypeOf(JsonElement e)
    {
        return e.TryGetProperty("type", out var v) ? v.GetString() : "";
    }

    static Message MessageOf(ReadOnlyMemory<byte> line)
    {
        using (var d = JsonDocument.Parse(line))
        {
            var root = d.RootElement;
            string type = TypeOf(root);
            if ((type != "user" && type != "assistant") || IsTrue(root, "isSidechain") || IsTrue(root, "isMeta"))
                return null;
            if (!root.TryGetProperty("message", out var body) || !body.TryGetProperty("content", out var content))
                return null;
            var message = new Message { r = type };
            if (content.ValueKind == JsonValueKind.String)
                AddText(message, content.GetString());
            else if (content.ValueKind == JsonValueKind.Array)
                foreach (var part in content.EnumerateArray())
                    AddPart(message, part);
            return message;
        }
    }

    static void AddPart(Message message, JsonElement part)
    {
        switch (TypeOf(part))
        {
            case "text":
                if (part.TryGetProperty("text", out var text))
                    AddText(message, text.GetString());
                break;
            case "tool_use":
                message.blocks.Add(
                    new Block
                    {
                        k = "tool",
                        name = part.TryGetProperty("name", out var name) ? name.GetString() : "tool",
                        sum = ToolSummary(part),
                    }
                );
                break;
            case "image":
                AddPicture(message, part);
                break;
            case "tool_result":
                message.r = "tool";
                if (!part.TryGetProperty("content", out var content))
                    break;
                if (content.ValueKind == JsonValueKind.String)
                    AddResult(message, content.GetString());
                else if (content.ValueKind == JsonValueKind.Array)
                    foreach (var item in content.EnumerateArray())
                    {
                        string type = TypeOf(item);
                        if (type == "text" && item.TryGetProperty("text", out var result))
                            AddResult(message, result.GetString());
                        else if (type == "image")
                            AddPicture(message, item);
                    }
                break;
        }
    }

    static void AddPicture(Message message, JsonElement part)
    {
        if (part.TryGetProperty("source", out var source) && source.TryGetProperty("data", out var data))
            message.blocks.Add(new Block { k = "img", Base64 = data.GetString() });
    }

    static void AddText(Message message, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        if (message.r == "user" && (Notice.IsMatch(text) || text.StartsWith("Caveat:", StringComparison.Ordinal)))
            return; // not typed by the user: notices of the system, the echo of a command
        message.blocks.Add(new Block { k = "text", text = TextClean.Clip(text, MaxText) });
        AddPathPictures(message, text);
    }

    static void AddResult(Message message, string text)
    {
        if (string.IsNullOrEmpty(text))
            return;
        message.blocks.Add(new Block { k = "result", text = TextClean.Clip(text, MaxResult) });
        AddPathPictures(message, text);
    }

    // "saved to C:\...\shot.png": the picture itself is shown too
    static void AddPathPictures(Message message, string text)
    {
        int added = 0;
        foreach (Match m in PicturePath.Matches(text))
        {
            if (added >= MaxPathPictures)
                break;
            if (message.blocks.Any(b => b.Path == m.Value) || !File.Exists(m.Value))
                continue;
            message.blocks.Add(new Block { k = "img", Path = m.Value });
            added++;
        }
    }

    // one line about what a tool was asked to do
    static string ToolSummary(JsonElement tool)
    {
        if (!tool.TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Object)
            return "";
        foreach (string key in SummaryKeys)
            if (input.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                return OneLine(v.GetString());
        foreach (var property in input.EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.String)
                return OneLine(property.Value.GetString());
        return "";
    }

    static string OneLine(string text)
    {
        return TextClean.Clip(text.Replace("\n", " "), MaxSummary);
    }
}
