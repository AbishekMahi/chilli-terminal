using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// The chats with local models on a paired phone: what a phone may ask, what is refused, and the answers. No window code.
// RemoteServer.cs takes the messages {t:"local", op, n, ...}, PhoneLocalHost.cs does the work.
static class PhoneLocal
{
    public const int MaxChats = 200,
        MaxItems = 30, // of one answer
        MaxText = 20000, // characters of a message before it is shortened
        MaxThought = 8000,
        MaxFull = 400000,
        MaxLive = 100000, // of one answer; the phone asks again for the rest
        MaxWords = 80;
    const int LeastText = 1000; // characters left for one more file; with less it would be cut to nothing

    static readonly string[] Reads = { "list", "open", "full", "live" },
        WritesOf = { "send", "edit", "again", "compact", "stop", "rename", "delete", "set", "model" },
        MayBeNew = { "open", "send", "set", "model" }, // id "" = a new chat, or the settings for new ones
        Thinkings = { "auto", "on", "short", "off" };

    public sealed class Ask
    {
        public string Op = "", // "" = not known
            Id = "",
            Text = "",
            Have = "",
            Words = "",
            Thinking, // null = not given
            Service = "",
            Name = "";
        public long N;
        public int At = -1,
            Before = -1,
            HasText,
            HasThought;
        public bool? Web;
        public int? Longest; // tokens of one answer, 0 = no limit
        public double? Temperature; // null = the model's own, if HasTemperature
        public bool HasTemperature;
        public string Bad; // why it cannot be done, null = fine

        public bool Writes
        {
            get { return WritesOf.Contains(Op); }
        }

        // what is not given stays as it is
        public void Choose(ChatSettings s)
        {
            s.Thinking = Thinking ?? s.Thinking;
            s.Longest = Longest ?? s.Longest;
            if (HasTemperature)
                s.Temperature = Temperature;
        }

        public bool Chooses
        {
            get { return Thinking != null || Longest != null || HasTemperature; }
        }
    }

    // What an answer that is being written has so far
    public sealed class Live
    {
        public string Text = "",
            Thought = "";
        public int Read;
        public long Run; // another number = another answer
        public bool Compact; // no answer: the older messages become a summary
    }

    // What is chosen for a chat and may be known on the phone
    public sealed class Look
    {
        public ChatSettings Settings = new ChatSettings();
        public int Context; // tokens the loaded local model can hold, 0 = none is loaded
        public string LocalModel; // id of the model on this computer that answers, null = none
        public string Error; // why the last answer of this chat failed, null = nothing to say
    }

    // ---------------- the question of the phone ----------------
    public static Ask Read(JsonElement r)
    {
        var a = new Ask();
        string Text(string k, string otherwise = "")
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : otherwise;
        }
        int Number(string k, int otherwise)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n >= 0 ? n : otherwise;
        }
        if (r.ValueKind != JsonValueKind.Object)
        {
            a.Bad = "unknown";
            return a;
        }
        if (r.TryGetProperty("n", out var nv) && nv.ValueKind == JsonValueKind.Number && nv.TryGetInt64(out long l))
            a.N = l;
        string op = Text("op");
        if (!Reads.Contains(op) && !WritesOf.Contains(op))
        {
            a.Bad = "unknown";
            return a;
        }
        a.Op = op;
        a.Id = Text("id");
        if (op != "list" && !ChatCore.IdOk(a.Id) && !(Text("id", null) == "" && MayBeNew.Contains(op)))
        {
            a.Id = "";
            a.Bad = "gone";
            return a;
        }
        a.Have = Text("have");
        a.Words = ChatCore.Cut(Text("q").Trim(), MaxWords);
        a.At = Number("at", -1);
        a.Before = Number("before", -1);
        a.HasText = op == "live" ? Number("text", 0) : 0;
        a.HasThought = op == "live" ? Number("thought", 0) : 0;
        a.Service = Text("service");
        a.Name = Text("name");
        if (r.TryGetProperty("web", out var web) && web.ValueKind != JsonValueKind.Null)
        {
            if (web.ValueKind != JsonValueKind.True && web.ValueKind != JsonValueKind.False)
                a.Bad = "unknown";
            a.Web = web.ValueKind == JsonValueKind.True;
        }
        a.Thinking = Text("thinking", null);
        if (op == "set" && r.TryGetProperty("longest", out _))
        {
            int longest = Number("longest", -1);
            a.Longest = longest;
            if (longest < 0 || longest > EngineCore.MaxContext)
                a.Bad = "unknown";
        }
        if (op == "set" && r.TryGetProperty("temperature", out var warm))
        {
            a.HasTemperature = true;
            if (warm.ValueKind == JsonValueKind.Number && warm.TryGetDouble(out double t) && t >= 0 && t <= 2)
                a.Temperature = t;
            else if (warm.ValueKind != JsonValueKind.Null)
                a.Bad = "unknown";
        }
        if (op == "send" || op == "edit" || op == "rename")
        {
            a.Text = Text("text").Replace("\r\n", "\n").Replace("\0", "").Trim();
            bool files = op == "send" && r.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Array && f.GetArrayLength() > 0;
            if (a.Text.Length > ChatCore.MaxMessage || a.Text.Length == 0 && !files)
                a.Bad = "message";
        }
        else if (op == "set" && (!a.Chooses && a.Web == null || a.Thinking != null && !Thinkings.Contains(a.Thinking)))
            a.Bad = "unknown";
        else if (op == "model" && (a.Name.Length == 0 || a.Service.Length > 0 && !(ChatServices.IdOk(a.Service) && ChatServices.ModelOk(a.Name))))
            a.Bad = "model";
        return a;
    }

    // Before anything reaches the window. last: the number of the last write of this line; one that is not higher counts as sent before
    public static string Refusal(Ask a, bool on, bool can, ref long last)
    {
        if (!on)
            return "off";
        if (a.Writes)
        {
            if (!can)
                return "not_allowed";
            if (a.N <= last)
                return "late";
            last = a.N;
        }
        return a.Bad;
    }

    // ---------------- the answers ----------------
    public static JsonObject No(string why)
    {
        return new JsonObject { ["ok"] = false, ["why"] = why };
    }

    public static JsonObject Yes(string id = null)
    {
        var o = new JsonObject { ["ok"] = true };
        if (id != null)
            o["id"] = id;
        return o;
    }

    public static JsonObject List(
        IEnumerable<ChatStore.ChatRow> chats,
        string busy,
        IEnumerable<ModelEntry> models,
        string now,
        bool loading,
        ChatServiceData own
    )
    {
        var o = Yes();
        o["chats"] = Array(
            chats
                .Take(MaxChats)
                .Select(c => new JsonObject
                {
                    ["id"] = c.Id,
                    ["title"] = c.Title,
                    ["changed"] = c.Changed,
                })
        );
        o["busy"] = string.IsNullOrEmpty(busy) ? null : busy;
        o["models"] = Array(
            models.Select(m => new JsonObject
            {
                ["id"] = m.Id,
                ["label"] = m.Label,
                ["now"] = m.Id == now,
            })
        );
        o["loading"] = loading;
        // names only: a key or an address stays here
        o["services"] = Array(
            own.Services.Select(s => new JsonObject
            {
                ["id"] = s.Id,
                ["name"] = s.Name,
                ["models"] = new JsonArray(s.Models.Select(m => (JsonNode)JsonValue.Create(m)).ToArray()),
            })
        );
        o["web"] = ChatServices.WebProblem(own.Web) == null;
        return o;
    }

    static JsonArray Array(IEnumerable<JsonObject> items)
    {
        return new JsonArray(items.Select(i => (JsonNode)i).ToArray());
    }

    // live: the answer that is being written, null = none. have: the version the phone holds
    public static JsonObject Open(Chat chat, Look look, Live live, string have, int before)
    {
        // the half answer in the file is older than what comes with live
        int total = chat.Messages.Count;
        if (live is { Compact: false } && total > 0 && chat.Messages[^1].Role == "assistant")
            total--;
        int end = before >= 0 ? Math.Min(before, total) : total,
            first = Math.Max(0, end - MaxItems);
        var s = look.Settings;
        var o = Yes(chat.Id ?? "");
        o["title"] = chat.Title;
        o["web"] = s.Web;
        o["thinking"] = s.Thinking;
        o["longest"] = s.Longest;
        o["temperature"] = s.Temperature;
        o["instructions"] = !string.IsNullOrWhiteSpace(s.Instructions);
        o["model"] =
            s.Service.Length > 0 ? new JsonObject { ["service"] = s.Service, ["name"] = s.Model }
            : look.LocalModel != null ? new JsonObject { ["service"] = "", ["name"] = look.LocalModel }
            : null;
        o["total"] = total;
        o["from"] = Math.Min(chat.From, total);
        o["first"] = first;
        // how full the context is: what the model counted at the newest answer it still sees
        o["used"] = chat.Messages.Skip(chat.From).LastOrDefault(m => m.Used > 0)?.Used ?? 0;
        o["context"] = s.Service.Length > 0 ? 0 : look.Context;
        o["compact"] = ChatCore.CompactTo(chat) >= 0;
        o["summary"] = chat.From > 0 && chat.Summary != null ? ChatCore.Cut(chat.Summary, ChatCore.MaxSummary) : null;
        o["error"] = look.Error;
        o["items"] = Array(Enumerable.Range(first, end - first).Select(i => Item(chat.Messages[i], i)));
        string ver = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(o.ToJsonString() + (live == null ? "" : live.Run.ToString()))), 0, 12);
        if (ver == have)
        {
            var same = Yes(chat.Id ?? "");
            same["same"] = true;
            same["ver"] = ver;
            same["error"] = look.Error;
            same["live"] = More(live, 0, 0);
            return same;
        }
        o["ver"] = ver;
        o["live"] = More(live, 0, 0);
        return o;
    }

    static JsonObject Item(ChatMessage m, int at)
    {
        string text = ChatCore.Cut(m.Text, MaxText),
            thought = m.Thought == null ? null : ChatCore.Cut(m.Thought, MaxThought);
        return new JsonObject
        {
            ["at"] = at,
            ["role"] = m.Role,
            ["text"] = text,
            ["cut"] = text.Length < m.Text.Length,
            ["files"] = new JsonArray((m.Files ?? new List<ChatFile>()).Select(f => (JsonNode)JsonValue.Create(f.Name)).ToArray()),
            ["sources"] = Array((m.Sources ?? new List<ChatSource>()).Select(s => new JsonObject { ["title"] = s.Title, ["url"] = s.Url, ["via"] = s.Via })),
            ["searched"] = m.Searched,
            ["thought"] = thought,
            ["thoughtCut"] = thought != null && thought.Length < m.Thought.Length,
            ["model"] = m.Model,
            ["end"] = m.End,
        };
    }

    public static JsonObject Full(Chat chat, int at)
    {
        if (at < 0 || at >= chat.Messages.Count)
            return No("gone");
        string text = ChatCore.Cut(chat.Messages[at].Text, MaxFull);
        var o = Yes(chat.Id);
        o["at"] = at;
        o["text"] = text;
        o["cut"] = text.Length < chat.Messages[at].Text.Length;
        return o;
    }

    // Only what is new for the phone. null = nothing is being written, or the phone holds more than there is: it opens the chat again
    public static JsonObject More(Live live, int text, int thought)
    {
        if (live == null || text > live.Text.Length || thought > live.Thought.Length)
            return null;
        return new JsonObject
        {
            ["text"] = ChatCore.Cut(live.Text.Substring(text), MaxLive),
            ["thought"] = ChatCore.Cut(live.Thought.Substring(thought), MaxLive),
            ["read"] = live.Read,
            ["run"] = live.Run,
            ["compact"] = live.Compact,
        };
    }

    // ---------------- changes ----------------
    // a copy: the caller changes it
    public static ChatSettings Copy(ChatSettings s)
    {
        return ChatCore.Settings(JsonSerializer.SerializeToElement(s, ChatCore.Json));
    }

    // The settings a question of the phone goes out with: those of the chat, as on the desktop
    public static ChatSettings For(Chat chat, ChatSettings defaults, bool? web)
    {
        var s = Copy(chat?.Settings ?? defaults);
        s.Context = defaults.Context;
        s.Web = web ?? s.Web;
        return s;
    }

    // Files the phone sent, as a question holds them. null = why says what is wrong: a code of DocText, or "files" when they
    // are gone, too many or too long together. paths: only what the server itself saved for this phone
    public static List<ChatFile> Files(string[] paths, out string why)
    {
        var list = new List<ChatFile>();
        why = "files";
        if (paths.Length > ChatCore.MaxFiles)
            return null;
        int left = ChatCore.MaxFileText;
        foreach (string path in paths)
        {
            string text,
                name = ChatCore.FileName(Regex.Replace(Path.GetFileName(path), @"\A[0-9a-f]{8}-", "")); // the mark PhoneFiles puts before it
            try
            {
                var f = new FileInfo(path);
                if (!f.Exists || f.LinkTarget != null || left < LeastText)
                    return null;
                if (f.Length > PhoneFiles.MaxBytes)
                {
                    why = "large";
                    return null;
                }
                text = DocText.Read(name, File.ReadAllBytes(path), left, out string bad);
                if (text == null)
                {
                    why = bad;
                    return null;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
            left -= text.Length;
            list.Add(new ChatFile { Name = name, Text = text });
        }
        why = null;
        return list;
    }
}
