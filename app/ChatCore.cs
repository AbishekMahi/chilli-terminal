using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

// The chat with the built-in model: what is saved, what the engine is asked, and what its answers mean. Rules only, no file, no
// network and no window code. The model gets text and gives text: no tools, no files, no commands.

sealed class ChatMessage
{
    public string Role { get; set; } // "user" or "assistant"
    public string Text { get; set; } = "";
    public string Thought { get; set; }
    public string Model { get; set; }
    public string End { get; set; } // of an answer: "stop", "length" (longest answer reached), "full" (no room left), "limit" (the file is full), "cut" (not finished)
    public int Used { get; set; } // tokens of the whole conversation after this answer
    public double Speed { get; set; } // tokens in a second
}

sealed class Chat
{
    public string Id { get; set; }
    public string Title { get; set; }
    public long Created { get; set; }
    public long Changed { get; set; }
    public int From { get; set; } // the first message the model still sees: older ones did not fit any more
    public List<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
}

// Null numbers mean: what the model file or the engine suggests
sealed class ChatSettings
{
    public string Thinking { get; set; } = "auto"; // "auto", "on", "short", "off"
    public int Context { get; set; } // tokens, 0 = what suits this computer
    public int Longest { get; set; } // tokens of one answer, 0 = no limit
    public string Instructions { get; set; } = "";
    public double? Temperature { get; set; }
    public double? TopP { get; set; }
    public int? TopK { get; set; }
    public double? MinP { get; set; }
    public double? Repeat { get; set; }
}

// One line of the answer while it is written
sealed class ChatPart
{
    public string Text = "",
        Thought = "",
        End;
    public int Used,
        Read = -1; // percent of the conversation the model has read, -1 = not said
    public double Speed;
    public bool Failed;
}

static class ChatCore
{
    public const int MaxMessage = 64000, // characters
        MaxTitle = 80,
        MaxInstructions = 8000,
        MaxMessages = 2000,
        ShortThought = 1024; // tokens

    // above this share of the context the start of the conversation is left out before the model has no room to answer
    const double Crowded = 0.85,
        Keep = 0.6;

    static readonly string[] Thinkings = { "auto", "on", "short", "off" };

    public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // letters of other languages stay short in the file
    };

    // The id becomes a file name
    public static bool IdOk(string id)
    {
        return Guid.TryParseExact(id, "D", out var g) && g.ToString("D") == id;
    }

    public static string TitleOf(string text)
    {
        string line = (text ?? "").Split('\n').Select(l => TextClean.Clean(l, MaxTitle).Trim()).FirstOrDefault(l => l.Length > 0);
        return line ?? "New chat";
    }

    // ---------------- settings ----------------
    // From the page or a file: anything that is not usable becomes "not set"
    public static ChatSettings Settings(JsonElement o)
    {
        var s = new ChatSettings();
        if (o.ValueKind != JsonValueKind.Object)
            return s;
        string thinking = Text(o, "thinking");
        if (Thinkings.Contains(thinking))
            s.Thinking = thinking;
        s.Context = (int)(Number(o, "context", EngineCore.MinContext, EngineCore.MaxContext) ?? 0);
        s.Longest = (int)(Number(o, "longest", 1, EngineCore.MaxContext) ?? 0);
        string instructions = Text(o, "instructions").Replace("\0", "");
        s.Instructions = Cut(instructions, MaxInstructions);
        s.Temperature = Number(o, "temperature", 0, 2);
        s.TopP = Number(o, "topP", 0, 1);
        s.TopK = (int?)Number(o, "topK", 0, 1000);
        s.MinP = Number(o, "minP", 0, 1);
        s.Repeat = Number(o, "repeat", 0.5, 2);
        return s;
    }

    public static ChatSettings ReadSettings(string text)
    {
        try
        {
            using var d = JsonDocument.Parse(text ?? "");
            return Settings(d.RootElement);
        }
        catch (JsonException)
        {
            return new ChatSettings();
        }
    }

    // never half of a character
    public static string Cut(string text, int max)
    {
        if (text.Length <= max)
            return text;
        return text.Substring(0, char.IsHighSurrogate(text[max - 1]) ? max - 1 : max);
    }

    static double? Number(JsonElement o, string name, double least, double most)
    {
        return
            o.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.Number
            && v.TryGetDouble(out double n)
            && n >= least
            && n <= most
            ? n
            : null;
    }

    static string Text(JsonElement o, string name)
    {
        return o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    }

    // ---------------- the saved chat ----------------
    // null = not a chat, or one that somebody else wrote in a way Chilli cannot use
    public static Chat Read(string text, string id)
    {
        try
        {
            var c = JsonSerializer.Deserialize<Chat>(text ?? "", Json);
            if (c?.Messages == null || c.Id != id || !IdOk(id) || c.Messages.Count > MaxMessages)
                return null;
            if (c.Messages.Any(m => m == null || m.Text == null || m.Role != "user" && m.Role != "assistant"))
                return null;
            c.Title = TitleOf(c.Title);
            c.From = Math.Clamp(c.From, 0, c.Messages.Count);
            return c;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---------------- the question ----------------
    public static string Body(Chat chat, ChatSettings s)
    {
        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(s.Instructions))
            messages.Add(new { role = "system", content = s.Instructions });
        // an empty answer (stopped before its first word) would only confuse the model
        foreach (var m in chat.Messages.Skip(chat.From).Where(m => m.Text.Length > 0))
            messages.Add(new { role = m.Role, content = m.Text });
        var o = new Dictionary<string, object>
        {
            ["model"] = EngineCore.ModelName,
            ["messages"] = messages,
            ["stream"] = true,
            ["return_progress"] = true,
            ["stream_options"] = new { include_usage = true },
        };
        if (s.Thinking != "auto")
            o["chat_template_kwargs"] = new { enable_thinking = s.Thinking != "off" };
        // for a model that thinks without being asked
        if (s.Thinking == "off")
            o["thinking_budget_tokens"] = 0;
        if (s.Thinking == "short")
            o["thinking_budget_tokens"] = ShortThought;
        if (s.Longest > 0)
            o["max_tokens"] = s.Longest;
        if (s.Temperature != null)
            o["temperature"] = s.Temperature;
        if (s.TopP != null)
            o["top_p"] = s.TopP;
        if (s.TopK != null)
            o["top_k"] = s.TopK;
        if (s.MinP != null)
            o["min_p"] = s.MinP;
        if (s.Repeat != null)
            o["repeat_penalty"] = s.Repeat;
        return JsonSerializer.Serialize(o);
    }

    // ---------------- the answer ----------------
    // null = a line that says nothing
    public static ChatPart Part(string line)
    {
        const string Mark = "data:";
        if (line == null || !line.StartsWith(Mark, StringComparison.Ordinal))
            return null;
        try
        {
            using var d = JsonDocument.Parse(line.AsMemory(Mark.Length));
            var o = d.RootElement;
            if (o.ValueKind != JsonValueKind.Object)
                return null;
            var part = new ChatPart();
            if (o.TryGetProperty("error", out _))
            {
                part.Failed = true;
                return part;
            }
            if (Object(o, "prompt_progress", out var progress))
            {
                double total = Number(progress, "total", 1, int.MaxValue) ?? 0,
                    done = Number(progress, "processed", 0, int.MaxValue) ?? 0;
                if (total > 0)
                    part.Read = (int)Math.Min(100, done * 100 / total);
            }
            if (Object(o, "usage", out var usage))
                part.Used = (int)(Number(usage, "total_tokens", 0, int.MaxValue) ?? 0);
            if (Object(o, "timings", out var timings))
                part.Speed = Math.Round(Number(timings, "predicted_per_second", 0, 1e6) ?? 0, 1);
            if (o.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
                foreach (var c in choices.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object).Take(1))
                {
                    if (Object(c, "delta", out var delta))
                    {
                        part.Text = Text(delta, "content");
                        part.Thought = Text(delta, "reasoning_content");
                    }
                    string end = Text(c, "finish_reason");
                    if (end.Length > 0)
                        part.End = end == "length" ? "length" : "stop";
                }
            return part;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException)
        {
            return null; // "[DONE]", or half a line
        }
    }

    static bool Object(JsonElement o, string name, out JsonElement value)
    {
        return o.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }

    // The refusal of a conversation that does not fit. 0 = refused for another reason
    public static int TooLong(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json ?? "");
            return
                d.RootElement.ValueKind == JsonValueKind.Object
                && Object(d.RootElement, "error", out var e)
                && Text(e, "type") == "exceed_context_size_error"
                ? (int)(Number(e, "n_prompt_tokens", 1, int.MaxValue) ?? 0)
                : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    // ---------------- a conversation that grows too long ----------------
    public static bool IsCrowded(Chat chat, int context)
    {
        // counted since the start was last moved: an older number counts messages that are left out already
        int at = chat.Messages.FindLastIndex(m => m.Role == "assistant" && m.Used > 0);
        return at > chat.From && context > 0 && chat.Messages[at].Used > context * Crowded;
    }

    // The new first message when tokens do not fit into context: a question, never later than the last one. The same number as
    // before = nothing more can be left out
    public static int Shorter(Chat chat, int tokens, int context)
    {
        var m = chat.Messages;
        int last = m.FindLastIndex(x => x.Role == "user");
        if (last <= chat.From || tokens <= 0 || context <= 0)
            return chat.From;
        double left = m.Skip(chat.From).Sum(x => (double)x.Text.Length),
            keep = left * Math.Min(1, context * Keep / tokens);
        int from = chat.From;
        do
        {
            left -= m[from].Text.Length;
            from++;
        } while (from < last && (left > keep || m[from].Role != "user"));
        return from;
    }
}
