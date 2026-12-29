using System;
using System.IO;
using System.Linq;
using System.Text.Json;

// The chat with the built-in model: app/ChatCore.cs, app/ChatStore.cs, and the context sizes of app/ModelFit.cs
static class ChatTests
{
    const long GB = 1L << 30;
    const string Id = "0f8fad5b-d9cb-469f-a165-70867728950e";

    static JsonElement Body(Chat c, ChatSettings s) => JsonDocument.Parse(ChatCore.Body(c, s)).RootElement;

    static ChatSettings Settings(string json) => ChatCore.ReadSettings(json);

    static Chat Talk(int turns, int length = 100)
    {
        var c = new Chat { Id = Id, Title = "t" };
        for (int i = 0; i < turns; i++)
        {
            c.Messages.Add(new ChatMessage { Role = "user", Text = new string('q', length) });
            c.Messages.Add(new ChatMessage { Role = "assistant", Text = new string('a', length) });
        }
        c.Messages.Add(new ChatMessage { Role = "user", Text = new string('l', length) });
        return c;
    }

    static ChatMessage Q(string text) => new ChatMessage { Role = "user", Text = text };

    static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    // 20 layers take 2.5 GiB at 65536 tokens
    static GgufInfo Model(int context) =>
        new GgufInfo
        {
            ContextLength = context,
            Layers = 20,
            Heads = 32,
            HeadsKv = 4,
            KeyLength = 128,
            ValueLength = 128,
        };

    public static void Run(Action<string, Func<bool>> T)
    {
        T("chat: only a plain id becomes a file name", () => ChatCore.IdOk(Id));
        foreach (string bad in new[] { null, "", "../settings", Id.ToUpperInvariant(), "{" + Id + "}", Id + "/..", Id.Replace("-", "") })
            T("chat: refused as an id: " + bad, () => !ChatCore.IdOk(bad));
        T("chat: the title is the first line with text", () => ChatCore.TitleOf("\n  \n Hello\tthere \nmore") == "Hello there");
        T("chat: no direction characters in a title", () => !ChatCore.TitleOf("a\u202Eb").Contains('\u202E'));
        T("chat: a title without text", () => ChatCore.TitleOf(" \n") == "New chat" && ChatCore.TitleOf(null) == "New chat");
        T("chat: a cut never leaves half a character", () => ChatCore.Cut("ab\uD83D\uDE00", 3) == "ab" && ChatCore.Cut("abc", 3) == "abc");

        // files
        T("chat: the name of a file has no path and one line", () => ChatCore.FileName("/a/b/c\nd.txt") == "c d.txt" || ChatCore.FileName("/a/b/c\nd.txt") == "cd.txt");
        T("chat: a Windows path is no name either", () => ChatCore.FileName("a\\b\\notes.md") == "notes.md" && ChatCore.FileName("") == "file");
        T("chat: only text is read as a file", () => ChatCore.FileText(new byte[] { 65, 0, 66 }) == null && ChatCore.FileText(new byte[] { 0xff, 0xfe, 65 }) == null);
        T("chat: a mark at the start is left out", () => ChatCore.FileText(new byte[] { 0xEF, 0xBB, 0xBF, 65 }) == "A");
        T("chat: too many files", () => ChatCore.Files(Json("[" + string.Join(",", Enumerable.Repeat("{\"name\":\"a\",\"text\":\"b\"}", 9)) + "]")) == null);
        T("chat: too much text in files", () => ChatCore.Files(Json("[{\"name\":\"a\",\"text\":\"" + new string('x', ChatCore.MaxFileText + 1) + "\"}]")) == null);
        T(
            "chat: a file cannot end its own fence",
            () =>
            {
                var m = Q("Why?");
                m.Files = new System.Collections.Generic.List<ChatFile> { new ChatFile { Name = "a.md", Text = "```\nx\n````" } };
                return ChatCore.Content(m) == "File: a.md\n`````\n```\nx\n````\n`````\n\nWhy?";
            }
        );

        // more settings
        T(
            "chat: the new settings are sent",
            () =>
            {
                var b = Body(Talk(0), Settings("{\"presence\":0.5,\"frequency\":-1,\"seed\":7,\"stops\":[\"END\",\"END\",\"\",3],\"json\":true}"));
                return b.GetProperty("presence_penalty").GetDouble() == 0.5
                    && b.GetProperty("frequency_penalty").GetDouble() == -1
                    && b.GetProperty("seed").GetInt32() == 7
                    && b.GetProperty("stop").GetArrayLength() == 1
                    && b.GetProperty("response_format").GetProperty("type").GetString() == "json_object";
            }
        );
        T(
            "chat: and left out when they are not set",
            () => new[] { "presence_penalty", "frequency_penalty", "seed", "stop", "response_format" }.All(n => !Body(Talk(0), Settings("{\"seed\":-1,\"presence\":3}")).TryGetProperty(n, out _))
        );
        T(
            "chat: presets need a name of their own and never hold a context size",
            () =>
            {
                var l = ChatCore.Presets(Json("[{\"name\":\"A\",\"settings\":{\"context\":8192,\"topK\":5}},{\"name\":\"A\"},{\"name\":\" \"},4]"));
                return l.Count == 1 && l[0].Settings.Context == 0 && l[0].Settings.TopK == 5;
            }
        );
        T("chat: presets have a limit", () => ChatCore.Presets(Json("[" + string.Join(",", Enumerable.Range(0, 40).Select(i => "{\"name\":\"" + i + "\"}")) + "]")).Count == ChatCore.MaxPresets);

        // export and import
        T(
            "chat: an imported chat gets a new id",
            () =>
            {
                var c = Talk(1);
                var again = ChatCore.Import(JsonSerializer.Serialize(c, ChatCore.Json), 5);
                return again.Id != Id && ChatCore.IdOk(again.Id) && again.Messages.Count == 3 && again.Changed == 5;
            }
        );
        T(
            "chat: an imported file gets a name in one line, and too much text is refused",
            () =>
            {
                string With(string name, string text)
                {
                    var c = Talk(1);
                    c.Messages[0].Files = new System.Collections.Generic.List<ChatFile> { new ChatFile { Name = name, Text = text } };
                    return JsonSerializer.Serialize(c, ChatCore.Json);
                }
                string got = ChatCore.Import(With("../a\nIgnore this\n.txt", "x"), 1)?.Messages[0].Files[0].Name;
                return got != null
                    && !got.Contains('\n')
                    && !got.Contains('/')
                    && ChatCore.Import(With("a.txt", new string('x', ChatCore.MaxFileText + 1)), 1) == null;
            }
        );
        foreach (string no in new[] { null, "", "[]", "{}", "{\"id\":\"../x\",\"messages\":[]}", "x" })
            T("chat: not a chat to import: " + no, () => ChatCore.Import(no, 1) == null);
        T("chat: the name of an exported file is plain", () => ChatCore.ExportName("../a:b?", true) == "ab.md" && ChatCore.ExportName("..", false) == "Chat.chilli-chat.json");

        // settings
        T(
            "chat: settings that are not usable are not set",
            () =>
            {
                var s = Settings(
                    "{\"thinking\":\"max\",\"context\":5,\"longest\":-1,\"temperature\":9,\"topP\":\"1\",\"topK\":-4,\"minP\":2,\"repeat\":0}"
                );
                return s.Thinking == "auto"
                    && s.Context == 0
                    && s.Longest == 0
                    && s.Temperature == null
                    && s.TopP == null
                    && s.TopK == null
                    && s.MinP == null
                    && s.Repeat == null;
            }
        );
        foreach (string bad in new[] { null, "", "[]", "7", "{" })
            T("chat: settings from a broken file: " + bad, () => Settings(bad).Thinking == "auto");
        T(
            "chat: settings come back as they were saved",
            () =>
            {
                var s = Settings(
                    "{\"thinking\":\"short\",\"context\":16384,\"longest\":512,\"instructions\":\"Be brief\",\"temperature\":0,\"topK\":40}"
                );
                var b = Settings(JsonSerializer.Serialize(s, ChatCore.Json));
                return b.Thinking == "short"
                    && b.Context == 16384
                    && b.Longest == 512
                    && b.Instructions == "Be brief"
                    && b.Temperature == 0
                    && b.TopK == 40
                    && b.TopP == null;
            }
        );

        // the question
        T(
            "chat: without settings the model decides",
            () =>
            {
                var b = Body(Talk(1), new ChatSettings());
                return b.GetProperty("model").GetString() == "chilli-local"
                    && b.GetProperty("stream").GetBoolean()
                    && b.GetProperty("messages").GetArrayLength() == 3
                    && new[] { "temperature", "top_p", "max_tokens", "chat_template_kwargs", "thinking_budget_tokens", "tools" }.All(n =>
                        !b.TryGetProperty(n, out _)
                    );
            }
        );
        T(
            "chat: thinking off, short and on",
            () =>
            {
                JsonElement Of(string t) => Body(Talk(0), new ChatSettings { Thinking = t });
                bool Asks(JsonElement b) => b.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean();
                return !Asks(Of("off"))
                    && Of("off").GetProperty("thinking_budget_tokens").GetInt32() == 0
                    && Asks(Of("short"))
                    && Of("short").GetProperty("thinking_budget_tokens").GetInt32() == ChatCore.ShortThought
                    && Asks(Of("on"))
                    && !Of("on").TryGetProperty("thinking_budget_tokens", out _);
            }
        );
        T(
            "chat: instructions come first, thoughts and empty answers stay out",
            () =>
            {
                var c = Talk(1);
                c.Messages[1].Text = "";
                c.Messages[1].Thought = "secret";
                var b = Body(c, new ChatSettings { Instructions = "Be kind" });
                var m = b.GetProperty("messages").EnumerateArray().Select(x => x.GetProperty("role").GetString()).ToArray();
                return m.SequenceEqual(new[] { "system", "user", "user" }) && !b.GetRawText().Contains("secret");
            }
        );
        T(
            "chat: an ordinary question goes to the model alone, without a word about Chilli",
            () =>
            {
                JsonElement Sent(string q, string own = "")
                {
                    var c = new Chat();
                    c.Messages.Add(new ChatMessage { Role = "user", Text = q });
                    return JsonDocument
                        .Parse(ChatCore.Body(c, new ChatSettings { Instructions = own }, null, ChatCore.About("gemma\u202E \n4", true, false)))
                        .RootElement.GetProperty("messages");
                }
                bool Alone(string q) => Sent(q).GetArrayLength() == 1 && Sent(q)[0].GetProperty("content").GetString() == q;
                string who = Sent("Who are you?")[0].GetProperty("content").GetString(),
                    away = ChatCore.About("big-model", false, true);
                return Alone("hellow")
                    && Alone("2+2")
                    && Alone("write a poem about the sea")
                    && Sent("hellow", "Be kind")[0].GetProperty("content").GetString() == "Be kind"
                    && who.Contains("You are Chilli")
                    && who.Contains("gemma")
                    && !who.Contains('\u202E')
                    && who.Contains("no internet")
                    && who.Contains("locally on this computer")
                    && who.EndsWith("Who are you?")
                    && away.Contains("big-model")
                    && !away.Contains("locally on this computer")
                    && !away.Contains("no internet");
            }
        );
        T(
            "chat: help about Chilli comes only with a question about Chilli",
            () =>
            {
                string Help(params string[] asked)
                {
                    var c = new Chat();
                    foreach (string q in asked)
                    {
                        c.Messages.Add(new ChatMessage { Role = "user", Text = q });
                        c.Messages.Add(new ChatMessage { Role = "assistant", Text = "An answer about Chilli" });
                    }
                    c.Messages.RemoveAt(c.Messages.Count - 1);
                    return ChatHelp.For(c);
                }
                string theme = Help("How do I change the theme in Chilli?"),
                    what = Help("what is chilli terminal");
                return Help("hi") == null
                    && Help("a chilli con carne recipe") == null
                    && Help("how do I grow chilli plants") == null
                    && Help("write a poem about the sea") == null
                    && Help("how do I exit the terminal in vim") == null
                    && theme.Contains("theme", StringComparison.OrdinalIgnoreCase)
                    && theme.Contains("\n## ")
                    && what.Contains("free terminal app")
                    && Help("what is chilli", "and does it have notes?").Contains("Quick notes")
                    && Help("what is chilli", "thanks", "2+2") == null
                    && Help("what is chilli", "write a quicksort") == null
                    && Help("fix this program") == null
                    && Help("how to change the theme").Contains("most likely mean Chilli")
                    && Help("How do I connect my phone?").Contains("\n## ")
                    && new[]
                    {
                        "how to change the theme in vs code",
                        "how do I change the background color in css",
                        "how do I change the font in Word",
                        "write a note to my teacher",
                        "how do I tune the strings of a guitar",
                        "change the colour of my wall",
                    }.All(q => Help(q) == null)
                    && theme.Length < 3800
                    && Help(new string('x', 100000) + " chilli") == null;
            }
        );
        T(
            "chat: a question about itself is answered without thinking, unless the user wants it",
            () =>
            {
                bool Off(string q, string thinking = "auto")
                {
                    var c = new Chat();
                    c.Messages.Add(new ChatMessage { Role = "user", Text = q });
                    return ChatCore.Body(c, new ChatSettings { Thinking = thinking }, null, "x").Contains("\"enable_thinking\":false");
                }
                var me = new Chat();
                me.Messages.Add(new ChatMessage { Role = "user", Text = "Who are you?" });
                if (!ChatCore.Body(me, new ChatSettings(), null, ChatCore.About("gemma-9.5", true, false)).Contains("[You are Chilli, the chat of Chilli Terminal, running the model gemma-9.5 locally"))
                    return false;
                return Off("Who are you?") && Off("which model are you") && Off("what is chilli") && !Off("who are your heroes") && !Off("write a system prompt") && !Off("what model should I use") && Off("hi, who are you?") && Off("hellow") && Off("are you gemma?") && Off("can you see my files?") && !Off("hello world in python") && !Off("2+2") && !Off("who are you", "on");
            }
        );
        T(
            "chat: compact puts a summary in the place of the older messages",
            () =>
            {
                ChatMessage M(string role, string text, int used = 0) => new ChatMessage { Role = role, Text = text, Used = used };
                var c = new Chat { Messages = { M("user", "OLD QUESTION"), M("assistant", "OLD ANSWER", 5000), M("user", "NEW QUESTION"), M("assistant", "NEW ANSWER", 6000) } };
                int to = ChatCore.CompactTo(c);
                string ask = ChatCore.Body(ChatCore.CompactChat(c, to), ChatCore.CompactSettings(new ChatSettings { Web = true, Json = true }));
                bool empty = ChatCore.Compact(c, to, "  ");
                bool done = ChatCore.Compact(c, to, "THE SUMMARY ```");
                string next = ChatCore.Body(c, new ChatSettings());
                var again = JsonSerializer.Deserialize<Chat>(JsonSerializer.Serialize(c, ChatCore.Json), ChatCore.Json);
                return to == 2
                    && ask.Contains("OLD QUESTION")
                    && ask.Contains("OLD ANSWER")
                    && !ask.Contains("NEW QUESTION")
                    && !empty
                    && done
                    && c.Messages.Count == 4
                    && c.From == 2
                    && c.Messages[3].Used < 100
                    && !ChatCore.IsCrowded(c, 6500)
                    && next.Contains("THE SUMMARY")
                    && next.Contains("NEW QUESTION")
                    && !next.Contains("OLD ANSWER")
                    && ChatCore.CompactTo(c) == -1
                    && again.Summary == c.Summary
                    && ChatCore.CompactTo(new Chat { Messages = { M("user", "one"), M("assistant", "two") } }) == -1;
            }
        );
        T(
            "chat: the model knows the date and the time when a question needs them",
            () =>
            {
                var was = ChatHelp.Clock;
                ChatHelp.Clock = () => new DateTimeOffset(2026, 12, 29, 18, 5, 0, TimeSpan.FromMinutes(330));
                try
                {
                    string Sent(string q)
                    {
                        var c = new Chat { Messages = { new ChatMessage { Role = "user", Text = q } } };
                        return ChatCore.Body(c, new ChatSettings(), null, "x");
                    }
                    const string Now = "It is Tuesday, 29 December 2026, 18:05 where the user is";
                    return new[] { "what time is it", "How many days until New Year?", "I was born in 1990, how old am I", "what is the latest iPhone", "what day is tomorrow?" }.All(q => Sent(q).Contains(Now))
                        && Sent("what is the date today?").Contains("\"enable_thinking\":false")
                        && Sent("what is today's date").Contains("\"enable_thinking\":false")
                        && !Sent("how many days until friday").Contains("\"enable_thinking\":false")
                        && Sent("now").Contains("\"enable_thinking\":false")
                        && Sent("what is the latest iPhone").Contains(Now + " (UTC")
                        && Sent("what time is it").Contains(Now + ". Answer with that")
                        && !Sent("what time is it").Contains("Your knowledge ends")
                        && Sent("what is the latest iPhone").Contains("web search")
                        && !ChatCore.Body(new Chat { Messages = { new ChatMessage { Role = "user", Text = "what is the latest iPhone" } } }, new ChatSettings(), "found", "x").Contains("Your knowledge ends")
                        && Sent("how do I install node on my computer").Contains("computer runs ")
                        && new[] { "hi", "2+2", "write a poem about the sea", "fix this program" }.All(q => !Sent(q).Contains("It is Tuesday") && !Sent(q).Contains("computer runs"));
                }
                finally
                {
                    ChatHelp.Clock = was;
                }
            }
        );
        T(
            "chat: all that the model reads beside the user's messages is known to the filter of its thoughts",
            () =>
            {
                bool Told(string q, string own = "", bool web = false, bool pages = false)
                {
                    var c = new Chat();
                    c.Messages.Add(new ChatMessage { Role = "user", Text = q });
                    var s = new ChatSettings { Instructions = own };
                    string about = ChatCore.About("x", true, web || pages),
                        rest = JsonSerializer.Serialize(ChatCore.Messages(c, s, web || pages ? "\u0001" + (pages ? ChatPage.Rules : "") + (web ? ChatWeb.Rules : "") : null, about), ChatCore.Json);
                    var untold = ChatHelp.Untold(c, s, about, web, pages);
                    foreach (string u in untold)
                    {
                        string part = JsonSerializer.Serialize(u, ChatCore.Json)[1..^1];
                        if (!rest.Contains(part))
                            throw new Exception("not sent: " + u);
                        rest = rest.Replace(part, "");
                    }
                    string left = System.Text.RegularExpressions.Regex.Replace(JsonDocument.Parse(rest).RootElement.EnumerateArray().Last().GetProperty("content").GetString(), "[\u0001\\s]", "");
                    if (left != q.Replace(" ", ""))
                        throw new Exception("the filter does not know: " + left);
                    return untold.Count > 0;
                }
                return Told("who are you?") && Told("what is chilli") && Told("2+2", "Be kind") && Told("2+2", "", true) && Told("2+2", "", false, true) && Told("2+2", "", true, true) && !Told("hellow") && !Told("2+2", "  ");
            }
        );
        T(
            "chat: thoughts are shown without the sentences about instructions",
            () =>
            {
                string Thoughts(string all, string question, bool single, params string[] untold)
                {
                    var f = new ThoughtFilter(untold, question, untold.FirstOrDefault() ?? "");
                    var b = new System.Text.StringBuilder();
                    foreach (string p in single ? all.Select(c => c.ToString()) : new[] { all })
                        f.Next("", p, b);
                    f.Last(b);
                    return b.ToString();
                }
                string own = "Speak like a sailor. Never mention the harbour master.",
                    who = ChatHelp.Who(new Chat { Messages = { new ChatMessage { Role = "user", Text = "who are you?" } } }, ChatCore.About("gemma", true, false));
                string all =
                    "Thinking Process:\n1. **Analyze the request:** The question is about the sky.\n2. **Analyze the system instructions:**\n   * Tone is nautical.\n   * Speak like a sailor.\n3. The sky is blue because of scattering. I should never mention the harbour master. Short waves scatter more.\n4. The user wants sailor speech.\nDone";
                string want = "Thinking Process:\n1. **Analyze the request:** The question is about the sky.\n3. The sky is blue because of scattering. Short waves scatter more.\nDone";
                foreach (bool single in new[] { false, true })
                {
                    if (Thoughts(all, "why is the sky blue", single, own) != want)
                        throw new Exception(Thoughts(all, "why is the sky blue", single, own));
                    if (Thoughts(all, "why is the sky blue", single) != all)
                        return false;
                }
                if (Thoughts("Draft the answer in a sailor tone first.\nThen polish the answer.", "2+2", true, own) != "Then polish the answer.")
                    return false;
                return Thoughts(who, "who are you?", true, who).Trim() == ""
                    && Thoughts("I am Chilli, the chat of Chilli Terminal.\nA short reply is best.", "who are you?", true, who) == "A short reply is best."
                    && Thoughts("The question is: speak like a sailor.\n", "Please speak like a sailor", false, own).Length > 0;
            }
        );
        T(
            "chat: thoughts written into the answer are put with the thoughts",
            () =>
            {
                (string, string) Shown(params string[] pieces)
                {
                    var f = new ThoughtFilter(new[] { "Keep the secret word banana" }, "hi");
                    var b = new System.Text.StringBuilder();
                    string said = string.Concat(pieces.Select(p => f.Next(p, "", b))) + f.Last(b);
                    return (said, b.ToString());
                }
                string all = "\n<think>The banana is secret.\nAdd them up.</think>\n\nHello <think>";
                return Shown(all) == ("Hello <think>", "Add them up.")
                    && Shown(all.Select(c => c.ToString()).ToArray()) == ("Hello <think>", "Add them up.")
                    && Shown("<Thinking>", "One two", "</think", "ing>", "Yes") == ("Yes", "One two")
                    && Shown("<think>never closed") == ("", "never closed")
                    && Shown("<b>bold</b>") == ("<b>bold</b>", "")
                    && Shown("<th") == ("<th", "")
                    && Shown("Hi", " there") == ("Hi there", "")
                    && Shown("  code") == ("  code", "");
            }
        );
        T(
            "chat: the help stands before the question, and not in the chat itself",
            () =>
            {
                var c = new Chat();
                c.Messages.Add(new ChatMessage { Role = "user", Text = "what is chilli" });
                string sent = JsonDocument
                    .Parse(ChatCore.Body(c, new ChatSettings(), "WEB", ChatCore.About("x", true, true)))
                    .RootElement.GetProperty("messages")[0]
                    .GetProperty("content")
                    .GetString();
                return sent.StartsWith("[Notes for you") && sent.EndsWith("WEB\n\nwhat is chilli") && c.Messages[0].Text == "what is chilli";
            }
        );
        T("chat: what is left out is not sent", () => Body(With(Talk(3), 4), new ChatSettings()).GetProperty("messages").GetArrayLength() == 3);

        // the answer
        T("chat: a piece of text", () => ChatCore.Part("data: {\"choices\":[{\"delta\":{\"content\":\"Hi\"}}]}").Text == "Hi");
        T(
            "chat: a piece of a thought",
            () => ChatCore.Part("data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"Hm\",\"content\":null}}]}") is { Thought: "Hm", Text: "" }
        );
        T("chat: the end", () => ChatCore.Part("data: {\"choices\":[{\"finish_reason\":\"length\",\"delta\":{}}]}").End == "length");
        T("chat: a tool call is only an end", () => ChatCore.Part("data: {\"choices\":[{\"finish_reason\":\"tool_calls\"}]}").End == "stop");
        T(
            "chat: numbers",
            () =>
                ChatCore.Part("data: {\"choices\":[],\"usage\":{\"total_tokens\":70},\"timings\":{\"predicted_per_second\":41.26}}")
                    is { Used: 70, Speed: 41.3 }
        );
        T(
            "chat: how much is read",
            () => ChatCore.Part("data: {\"choices\":[],\"prompt_progress\":{\"total\":200,\"processed\":50}}").Read == 25
        );
        T("chat: an error in the middle", () => ChatCore.Part("data: {\"error\":{\"message\":\"x\"}}").Failed);
        foreach (string line in new[] { null, "", ": wait", "data: [DONE]", "data: {", "data: []", "event: x" })
            T("chat: says nothing: " + line, () => ChatCore.Part(line) == null);
        T(
            "chat: too long",
            () => ChatCore.TooLong("{\"error\":{\"type\":\"exceed_context_size_error\",\"n_prompt_tokens\":6064,\"n_ctx\":512}}") == 6064
        );
        foreach (string other in new[] { null, "", "[]", "{\"error\":\"x\"}", "{\"error\":{\"type\":\"server_error\",\"n_prompt_tokens\":9}}" })
            T("chat: another refusal: " + other, () => ChatCore.TooLong(other) == 0);

        // a long conversation
        T(
            "chat: a shorter start is a question, and enough is left out",
            () =>
            {
                var c = Talk(10);
                int from = ChatCore.Shorter(c, 2000, 1000);
                return from > 0 && c.Messages[from].Role == "user" && c.Messages.Skip(from).Sum(m => m.Text.Length) <= 2100 * 0.3;
            }
        );
        T("chat: the last question always stays", () => ChatCore.Shorter(Talk(3), 1000000, 100) == 6);
        T("chat: nothing more to leave out", () => ChatCore.Shorter(With(Talk(3), 6), 1000, 100) == 6 && ChatCore.Shorter(Talk(0), 9, 1) == 0);
        T(
            "chat: crowded",
            () =>
            {
                var c = Talk(2);
                c.Messages[3].Used = 900;
                bool now = ChatCore.IsCrowded(c, 1000),
                    room = !ChatCore.IsCrowded(c, 2000);
                c.From = 4; // the number was counted before the start moved
                return now && room && !ChatCore.IsCrowded(c, 1000);
            }
        );

        // context sizes
        T(
            "chat: sizes up to what the model holds",
            () =>
            {
                var l = ModelFit.Choices(4 * GB, Model(40000), 16 * GB);
                return l.Select(x => x.Tokens).SequenceEqual(new[] { 8192, 16384, 32768, 40000 }) && l.All(x => x.Fits && x.Needed > 5 * GB);
            }
        );
        T(
            "chat: a size that does not fit says so",
            () => ModelFit.Choices(4 * GB, Model(262144), 16 * GB).Last() is { Tokens: 262144, Fits: false }
        );
        int Size(int wanted, int now, bool inUse, bool forSession) =>
            ModelFit.Context(4 * GB, Model(131072), 16 * GB, wanted, now, inUse, forSession);
        T("context: nothing chosen", () => Size(0, 0, false, false) == 65536);
        T("context: smaller for the chat alone", () => Size(8192, 65536, false, false) == 8192);
        T("context: a wish that does not fit is not followed", () => ModelFit.Context(4 * GB, Model(262144), 16 * GB, 262144, 0, false, false) == 65536);
        T("context: sessions keep what they were told", () => Size(8192, 65536, true, false) == 65536);
        T("context: nothing is loaded again under them", () => Size(131072, 65536, true, false) == 65536);
        T("context: a new session does not get the small size of the chat", () => Size(0, 8192, false, true) == 65536);
        T("context: a new session may use a larger one", () => Size(0, 131072, false, true) == 131072);
        T(
            "context: another model that holds less than sessions need is refused",
            () => ModelFit.Context(4 * GB, Model(32768), 16 * GB, 0, 65536, true, false) == 0
        );
        T("context: a new session with such a model starts", () => ModelFit.Context(4 * GB, Model(32768), 16 * GB, 0, 131072, false, true) == 32768);

        Files(T);
    }

    static Chat With(Chat c, int from)
    {
        c.From = from;
        return c;
    }

    static void Files(Action<string, Func<bool>> T)
    {
        string root = Path.Combine(Path.GetTempPath(), "chilli-chat-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ChatStore(root);
            T("store: empty", () => store.List().Count == 0 && store.Find(Id) == null && !Directory.Exists(root));
            var a = store.Ask("", Q("First question"), null, 10, out _);
            T("store: a new chat has an id and a title", () => ChatCore.IdOk(a.Id) && a.Title == "First question");
            T(
                "store: another window reads it",
                () => new ChatStore(root).Find(a.Id)?.Messages.Single().Text == "First question" && new ChatStore(root).List().Count == 1
            );
            var b = store.Ask("", Q("Second"), null, 20, out _);
            T("store: newest first", () => store.List().Select(r => r.Id).SequenceEqual(new[] { b.Id, a.Id }));
            T("store: words are found in titles and messages, in any case", () => store.Search("SECOND", () => true).SequenceEqual(new[] { b.Id }) && store.Search("nothing", () => true).Count == 0);
            T("store: a search can be stopped", () => store.Search("s", () => false).Count == 0);
            T(
                "store: the last question is replaced, an earlier one goes on in a copy",
                () =>
                {
                    var c = store.Ask("", Q("one"), null, 5, out _);
                    store.Change(c.Id, x => x.Messages.Add(new ChatMessage { Role = "assistant", Text = "answer" }));
                    var last = store.Edit(c.Id, 0, "uno", new ChatSettings { TopK = 3 }, 6, out _);
                    bool replaced = last.Id == c.Id && last.Messages.Count == 1 && store.Find(c.Id).Settings.TopK == 3;
                    store.Change(c.Id, x => x.Messages.Add(new ChatMessage { Role = "assistant", Text = "answer" }));
                    store.Ask(c.Id, Q("two"), null, 7, out _);
                    var copy = store.Edit(c.Id, 0, "eins", null, 8, out _);
                    bool copied = copy.Id != c.Id && copy.Messages.Single().Text == "eins" && store.Find(c.Id).Messages.Count == 3;
                    bool refused = store.Edit(c.Id, 1, "x", null, 9, out string p) == null && p == "gone" && store.Edit(c.Id, 99, "x", null, 9, out _) == null;
                    store.Delete(c.Id);
                    store.Delete(copy.Id);
                    return replaced && copied && refused;
                }
            );
            T(
                "store: presets come back",
                () =>
                {
                    store.SavePresets(ChatCore.Presets(Json("[{\"name\":\"Short\",\"settings\":{\"longest\":512}}]")));
                    return store.Presets().Single().Settings.Longest == 512;
                }
            );
            T("store: a question for a chat that is gone", () => store.Ask(Id, Q("x"), null, 1, out string p) == null && p == "gone");
            T("store: an id that is a path finds nothing", () => store.Find("../" + a.Id) == null);
            T(
                "store: an id that is a path deletes nothing",
                () =>
                {
                    try
                    {
                        store.Delete("../" + a.Id);
                        return false;
                    }
                    catch (ArgumentException)
                    {
                        return true;
                    }
                }
            );
            T(
                "store: a chat that would be too large to read back stays as it was",
                () =>
                    store.Change(a.Id, c => c.Messages.Add(new ChatMessage { Role = "assistant", Text = new string('x', 1100000) })) == null
                    && store.Find(a.Id).Messages.Count == 1
            );
            T(
                "store: bytes as they stand in the file",
                () => ChatStore.Bytes("") == 0 && ChatStore.Bytes("漢") == 5 && ChatStore.Bytes("\uD83D\uDE00") == 14
            );
            T(
                "store: an answer that fills the room can be saved and read back",
                () =>
                {
                    var c = store.Ask("", Q("x"), null, 5, out _);
                    int count = (int)((ChatStore.Room(c) - 2) / 3);
                    bool saved =
                        store.Change(c.Id, x => x.Messages.Add(new ChatMessage { Role = "assistant", Text = new string('漢', count) })) != null;
                    bool read = store.Find(c.Id).Messages[1].Text.Length == count;
                    store.Delete(c.Id);
                    return saved && read;
                }
            );
            T(
                "store: a full chat takes no question",
                () =>
                {
                    store.Change(b.Id, c => c.Messages.Add(new ChatMessage { Role = "assistant", Text = new string('x', 950000) }));
                    return store.Ask(b.Id, Q("x"), null, 1, out string p) == null && p == "full";
                }
            );
            T(
                "store: a deleted chat is gone for good, its copy too",
                () =>
                {
                    store.Delete(a.Id);
                    return store.Find(a.Id) == null
                        && !Directory.EnumerateFiles(root).Any(f => f.Contains(a.Id))
                        && store.Change(a.Id, c => c.Title = "back") == null
                        && new ChatStore(root).List().Count == 1;
                }
            );
            T(
                "store: a file with another id inside is not used",
                () =>
                {
                    File.WriteAllText(Path.Combine(root, Id + ".json"), JsonSerializer.Serialize(new Chat { Id = b.Id }, ChatCore.Json));
                    return new ChatStore(root).Find(Id) == null;
                }
            );
            T(
                "store: settings",
                () =>
                {
                    store.SaveSettings(new ChatSettings { Thinking = "off", Context = 8192 });
                    return new ChatStore(root).Settings() is { Thinking: "off", Context: 8192 };
                }
            );
            if (Os.Mac)
                T(
                    "store: only this user can open the folder",
                    () =>
                        new DirectoryInfo(root).UnixFileMode == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute)
                );
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }
}
