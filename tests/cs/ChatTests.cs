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
            var a = store.Ask("", "First question", 10, out _);
            T("store: a new chat has an id and a title", () => ChatCore.IdOk(a.Id) && a.Title == "First question");
            T(
                "store: another window reads it",
                () => new ChatStore(root).Find(a.Id)?.Messages.Single().Text == "First question" && new ChatStore(root).List().Count == 1
            );
            var b = store.Ask("", "Second", 20, out _);
            T("store: newest first", () => store.List().Select(r => r.Id).SequenceEqual(new[] { b.Id, a.Id }));
            T("store: a question for a chat that is gone", () => store.Ask(Id, "x", 1, out string p) == null && p == "gone");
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
                    var c = store.Ask("", "x", 5, out _);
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
                    return store.Ask(b.Id, "x", 1, out string p) == null && p == "full";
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
