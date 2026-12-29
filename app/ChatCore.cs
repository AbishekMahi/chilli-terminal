using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

// The chat with the built-in model: what is saved, what the engine is asked, and what its answers mean. Rules only, no file, no
// network and no window code. The model gets text and gives text: no tools, no files, no commands.

// A text file the user gave with a question. Only its name and text are kept, never where it lies
sealed class ChatFile
{
    public string Name { get; set; }
    public string Text { get; set; } = "";
}

sealed class ChatMessage
{
    public string Role { get; set; } // "user" or "assistant"
    public string Text { get; set; } = "";
    public List<ChatFile> Files { get; set; } // of a question, null = none
    public List<string> Pages { get; set; } // links in a question that Chilli opens for it, null = none
    public List<ChatSource> Sources { get; set; } // of an answer after a web search or with pages, null = none
    public string Searched { get; set; } // the words that went to the search for this answer, null = none
    public List<ChatMissed> Missed { get; set; } // pages this answer had to do without, null = none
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
    public string Summary { get; set; } // what the model reads instead of the messages before From, null = nothing
    public ChatSettings Settings { get; set; } // null = the ones for new chats. The context size is never in here: the engine has one
    public List<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
}

sealed class ChatPreset
{
    public string Name { get; set; }
    public ChatSettings Settings { get; set; }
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
    public double? Presence { get; set; }
    public double? Frequency { get; set; }
    public int? Seed { get; set; }
    public string[] Stops { get; set; } // the answer ends before one of these
    public bool Json { get; set; } // answers are JSON
    public string Service { get; set; } = ""; // id of the user's own service that answers, "" = the model on this computer
    public string Model { get; set; } = ""; // its name there
    public bool Web { get; set; } // search the web with each question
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
    public string Said = ""; // what a service wrote about it
}

static class ChatCore
{
    public const int MaxMessage = 64000, // characters
        MaxTitle = 80,
        MaxInstructions = 8000,
        MaxMessages = 2000,
        MaxSummary = 12000,
        LongestSummary = 1500, // tokens
        ShortThought = 1024, // tokens
        MaxFiles = 8, // of one question
        MaxFileText = 200000, // characters, all files of one question
        MaxStops = 8,
        MaxStop = 100,
        MaxPresets = 30,
        MaxPresetName = 40;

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
        s.Presence = Number(o, "presence", -2, 2);
        s.Frequency = Number(o, "frequency", -2, 2);
        s.Seed = (int?)Number(o, "seed", 0, int.MaxValue);
        s.Json = o.TryGetProperty("json", out var json) && json.ValueKind == JsonValueKind.True;
        string service = Text(o, "service"),
            model = Text(o, "model");
        if (ChatServices.IdOk(service) && ChatServices.ModelOk(model))
            (s.Service, s.Model) = (service, model);
        s.Web = o.TryGetProperty("web", out var web) && web.ValueKind == JsonValueKind.True;
        if (o.TryGetProperty("stops", out var stops) && stops.ValueKind == JsonValueKind.Array)
        {
            var list = stops
                .EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString())
                .Where(x => x.Length > 0 && x.Length <= MaxStop && !x.Contains('\0'))
                .Distinct()
                .Take(MaxStops)
                .ToArray();
            s.Stops = list.Length > 0 ? list : null;
        }
        return s;
    }

    // For a preset and for a chat from a file: neither may decide that text leaves this computer
    public static ChatSettings AtHome(ChatSettings s)
    {
        s.Service = s.Model = "";
        s.Web = false;
        return WithoutContext(s);
    }

    // As a chat keeps them
    public static ChatSettings WithoutContext(ChatSettings s)
    {
        s.Context = 0;
        return s;
    }

    public static List<ChatPreset> Presets(JsonElement o)
    {
        var list = new List<ChatPreset>();
        if (o.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var p in o.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object))
        {
            string name = TextClean.Clean(Text(p, "name"), MaxPresetName).Trim();
            if (name.Length == 0 || list.Count >= MaxPresets || list.Any(x => x.Name == name))
                continue;
            list.Add(
                new ChatPreset { Name = name, Settings = AtHome(Settings(p.TryGetProperty("settings", out var s) ? s : default)) }
            );
        }
        return list;
    }

    // ---------------- files of a question ----------------
    // null = too many or too large
    public static List<ChatFile> Files(JsonElement o)
    {
        var list = new List<ChatFile>();
        if (o.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var f in o.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.Object))
            list.Add(new ChatFile { Name = FileName(Text(f, "name")), Text = Text(f, "text").Replace("\r\n", "\n").Replace("\0", "") });
        return list.Count > MaxFiles || list.Sum(f => (long)f.Text.Length) > MaxFileText ? null : list;
    }

    // one line for the model: no path, nothing that looks like another line
    public static string FileName(string name)
    {
        string last = (name ?? "").Split('/', '\\').Last();
        string clean = TextClean.Clean(last, MaxTitle).Trim();
        return clean.Length > 0 ? clean : "file";
    }

    // null = not a text file
    public static string FileText(byte[] bytes)
    {
        if (Array.IndexOf(bytes, (byte)0) >= 0)
            return null;
        try
        {
            return new System.Text.UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static string Fence(string text)
    {
        int most = 2,
            run = 0;
        foreach (char c in text)
        {
            run = c == '`' ? run + 1 : 0;
            most = Math.Max(most, run);
        }
        return new string('`', most + 1);
    }

    // What the model reads: the files first, then the question. The fence is longer than any inside the file
    public static string Content(ChatMessage m)
    {
        if (m.Files == null || m.Files.Count == 0)
            return m.Text;
        var b = new System.Text.StringBuilder();
        foreach (var f in m.Files)
        {
            string fence = Fence(f.Text);
            b.Append("File: ").Append(f.Name).Append('\n').Append(fence).Append('\n').Append(f.Text).Append('\n').Append(fence).Append("\n\n");
        }
        return b.Append(m.Text).ToString().TrimEnd();
    }

    static long Length(ChatMessage m)
    {
        return m.Text.Length + (m.Files?.Sum(f => (long)f.Text.Length) ?? 0);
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
            if (c.Messages.Any(m => m.Files != null && m.Files.Any(f => f?.Name == null || f.Text == null)))
                return null;
            // a file made by others: names in one line, and no more text than the page may attach
            foreach (var f in c.Messages.Where(m => m.Files != null).SelectMany(m => m.Files))
                f.Name = FileName(f.Name);
            if (c.Messages.Any(m => m.Files != null && (m.Files.Count > MaxFiles || m.Files.Sum(f => (long)f.Text.Length) > MaxFileText)))
                return null;
            c.From = Math.Clamp(c.From, 0, c.Messages.Count);
            c.Summary = c.From > 0 && !string.IsNullOrWhiteSpace(c.Summary) ? Cut(c.Summary, MaxSummary) : null;
            foreach (var m in c.Messages.Where(m => m.Sources != null))
                m.Sources = m.Sources.Where(s => s?.Title != null && ChatWeb.UrlOk(s.Url)).Take(ChatWeb.MostResults + ChatPage.MostLinks).ToList();
            foreach (var m in c.Messages)
            {
                m.Searched = m.Role == "assistant" && m.Searched != null && ChatWeb.Question(m.Searched) is { Length: > 0 } words ? words : null;
                // only what stands in the question, whoever wrote the file
                m.Pages = m.Role == "user" ? ChatPage.Chosen(m.Text, m.Pages) : null;
                m.Missed = m.Missed?.Where(x => x != null && ChatPage.WhyOk(x.Why) && ChatPage.LinkOk(x.Url) != null).Take(ChatPage.MostLinks).ToList();
                foreach (var s in m.Sources ?? new List<ChatSource>())
                    s.Via = s.Via == ChatPage.JinaName ? s.Via : null;
            }
            // written by hand or by another version: the same limits as from the page
            c.Settings = c.Settings == null ? null : Settings(JsonSerializer.SerializeToElement(c.Settings, Json));
            return c;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A chat somebody saved to a file. It gets a new id, so it never replaces one that is there. null = not a chat
    public static Chat Import(string text, long now)
    {
        try
        {
            using var d = JsonDocument.Parse(text ?? "");
            var c = d.RootElement.ValueKind == JsonValueKind.Object ? Read(text, Text(d.RootElement, "id")) : null;
            if (c == null || c.Messages.Count == 0)
                return null;
            c.Id = Guid.NewGuid().ToString("D");
            c.Changed = now;
            c.Settings = c.Settings == null ? null : AtHome(c.Settings);
            return c;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException) // the second: half a character as text
        {
            return null;
        }
    }

    // For reading and printing; the thoughts are left out
    public static string Markdown(Chat chat)
    {
        var b = new System.Text.StringBuilder("# " + chat.Title + "\n");
        foreach (var m in chat.Messages)
            b.Append("\n## ").Append(m.Role == "user" ? "You" : TextClean.Clean(m.Model ?? "Model", MaxTitle)).Append("\n\n").Append(Content(m)).Append('\n').Append(Sources(m));
        return b.ToString();
    }

    static string Sources(ChatMessage m)
    {
        return m.Sources == null || m.Sources.Count == 0
            ? ""
            : "\nSources:\n" + string.Concat(m.Sources.Select((s, i) => (i + 1) + ". " + Regex.Replace(TextClean.Clean(s.Title, MaxTitle), "[<>\\[\\]!`]", "") + " " + s.Url + "\n"));
    }

    public static string ExportName(string title, bool markdown)
    {
        var safe = new string((title ?? "").Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_').Take(60).ToArray()).Trim();
        return (safe.Length > 0 ? safe : "Chat") + (markdown ? ".md" : ".chilli-chat.json");
    }

    public static bool Has(Chat chat, string words)
    {
        return chat.Title.Contains(words, StringComparison.OrdinalIgnoreCase)
            || chat.Messages.Any(m => m.Text.Contains(words, StringComparison.OrdinalIgnoreCase));
    }

    // ---------------- the question ----------------
    // What a model needs to answer a question about itself. Any other question goes to it as it is:
    // a model that thinks would repeat such a text in its thoughts, even for a "hello"
    public static string About(string model, bool local, bool web)
    {
        string name = TextClean.Clean(model ?? "", MaxTitle).Trim();
        return "the model "
            + (name.Length > 0 ? name : "with an unknown name")
            + (local ? " locally on this computer" : "")
            + ". You see only what is written or attached in this chat"
            + (web ? " and the web results given to you" : ", you have no internet access")
            + ", and you cannot see the user's files or screen or run commands";
    }

    static string Earlier(string summary)
    {
        string fence = Fence(summary);
        return "[Summary of the earlier part of this chat, which is no longer here]\n" + fence + "\n" + summary + "\n" + fence + "\n\n";
    }

    // ---------------- a shorter chat ----------------
    // Everything before the last question becomes a summary. -1 = there is nothing to make shorter
    public static int CompactTo(Chat chat)
    {
        int last = chat.Messages.FindLastIndex(m => m.Role == "user");
        return last > chat.From && chat.Messages.Skip(chat.From).Take(last - chat.From).Any(m => Length(m) > 0) ? last : -1;
    }

    // The same messages as before with one more, so that a local model has read most of it already
    public static Chat CompactChat(Chat chat, int to)
    {
        return new Chat
        {
            From = chat.From,
            Summary = chat.Summary,
            Messages = chat
                .Messages.Take(to)
                .Append(
                    new ChatMessage
                    {
                        Role = "user",
                        Text =
                            "Write a summary of our conversation up to here. You will read it instead of the messages, so keep all that is needed to go on: "
                            + "what I want, facts, names, numbers, decisions, short pieces of code or text that still matter, and what is still open. "
                            + "Write in the language of the conversation, in at most 400 words, and write only the summary.",
                    }
                )
                .ToList(),
        };
    }

    public static ChatSettings CompactSettings(ChatSettings s)
    {
        return new ChatSettings
        {
            Service = s.Service,
            Model = s.Model,
            Instructions = s.Instructions,
            Thinking = "off",
            Longest = s.Service.Length > 0 ? 0 : LongestSummary, // a service may count its thoughts too
        };
    }

    // false = the chat changed meanwhile, or nothing was written
    public static bool Compact(Chat chat, int to, string summary)
    {
        summary = Cut((summary ?? "").Trim(), MaxSummary);
        if (summary.Length == 0 || to <= chat.From || to >= chat.Messages.Count || chat.Messages[to].Role != "user")
            return false;
        const int CharsOfToken = 4;
        // how full it is now is not known before the next answer: a good guess until then
        var answer = chat.Messages.FindLast(m => m.Role == "assistant" && m.Used > 0);
        if (answer != null && chat.Messages.IndexOf(answer) > to)
            answer.Used = (int)Math.Min(answer.Used, (summary.Length + chat.Messages.Skip(to).Sum(Length)) / CharsOfToken + 1);
        (chat.From, chat.Summary) = (to, summary);
        return true;
    }

    // web: what a search found, stands before the last question. about: see above
    public static List<object> Messages(Chat chat, ChatSettings s, string web, string about = null)
    {
        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(s.Instructions))
            messages.Add(new { role = "system", content = s.Instructions });
        // an empty answer (stopped before its first word) would only confuse the model
        var last = chat.Messages.LastOrDefault();
        string before = string.Concat(new[] { about == null ? null : ChatHelp.Now(chat, web != null), about == null ? null : ChatHelp.For(chat), web, about == null ? null : ChatHelp.Who(chat, about) }.Where(t => t != null).Select(t => t + "\n\n"));
        // the roles must take turns for many models, so the summary stands in the first question they still see
        var first = chat.Summary == null ? null : chat.Messages.Skip(chat.From).FirstOrDefault(m => m.Role == "user" && Length(m) > 0);
        foreach (var m in chat.Messages.Skip(chat.From).Where(m => Length(m) > 0))
            messages.Add(new { role = m.Role, content = (m == first ? Earlier(chat.Summary) : "") + (m == last ? before : "") + Content(m) });
        return messages;
    }

    public static string Body(Chat chat, ChatSettings s, string web = null, string about = null)
    {
        var o = new Dictionary<string, object>
        {
            ["model"] = EngineCore.ModelName,
            ["messages"] = Messages(chat, s, web, about),
            ["stream"] = true,
            ["return_progress"] = true,
            ["stream_options"] = new { include_usage = true },
        };
        if (s.Thinking != "auto")
            o["chat_template_kwargs"] = new { enable_thinking = s.Thinking != "off" };
        else if (about != null && ChatHelp.NeedsNoThought(chat))
            o["chat_template_kwargs"] = new { enable_thinking = false };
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
        if (s.Presence != null)
            o["presence_penalty"] = s.Presence;
        if (s.Frequency != null)
            o["frequency_penalty"] = s.Frequency;
        if (s.Seed != null)
            o["seed"] = s.Seed;
        if (s.Stops != null)
            o["stop"] = s.Stops;
        if (s.Json)
            o["response_format"] = new { type = "json_object" };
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
            if (o.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
            {
                part.Failed = true;
                part.Said = ChatServices.Said(o);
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
                        if (part.Thought.Length == 0)
                            part.Thought = Text(delta, "reasoning"); // the name other services use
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
        double left = m.Skip(chat.From).Sum(x => (double)Length(x)),
            keep = left * Math.Min(1, context * Keep / tokens);
        int from = chat.From;
        do
        {
            left -= Length(m[from]);
            from++;
        } while (from < last && (left > keep || m[from].Role != "user"));
        return from;
    }
}
