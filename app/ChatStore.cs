using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

// The chats with the built-in model, one file each in a folder only this user can open. No window code. Every change reads the
// file, changes it and writes it under one lock, so an answer that is being written and a new title never undo each other.
sealed class ChatStore
{
    public const int MaxChats = 500;
    const int AnswerBytes = 150000, // a question is only taken when at least this much is left for its answer
        SpareBytes = 4000; // for the numbers and marks around the answer

    readonly string dir;
    readonly object gate = new object();
    Dictionary<string, ChatRow> rows; // null = not read yet

    public sealed class ChatRow
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public long Changed { get; set; }
    }

    public ChatStore(string folder)
    {
        dir = folder;
    }

    string FileOf(string id)
    {
        if (!ChatCore.IdOk(id))
            throw new ArgumentException("not the id of a chat");
        return Path.Combine(dir, id + ".json");
    }

    string SettingsFile
    {
        get { return Path.Combine(dir, "settings.json"); }
    }

    string PresetsFile
    {
        get { return Path.Combine(dir, "presets.json"); }
    }

    static ChatRow RowOf(Chat c)
    {
        return new ChatRow
        {
            Id = c.Id,
            Title = c.Title,
            Changed = c.Changed,
        };
    }

    Dictionary<string, ChatRow> Rows()
    {
        if (rows != null)
            return rows;
        var found = new Dictionary<string, ChatRow>();
        if (Directory.Exists(dir))
            foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
            {
                string id = Path.GetFileNameWithoutExtension(file);
                if (found.Count < MaxChats && ChatCore.IdOk(id) && Load(id) is Chat c)
                    found[id] = RowOf(c);
            }
        return rows = found;
    }

    Chat Load(string id)
    {
        string file = FileOf(id);
        return ChatCore.Read(SafeFile.ReadValid(file, t => ChatCore.Read(t, id) != null), id);
    }

    // newest first
    public List<ChatRow> List()
    {
        lock (gate)
            return Rows().Values.OrderByDescending(r => r.Changed).ToList();
    }

    public Chat Find(string id)
    {
        lock (gate)
            return ChatCore.IdOk(id) ? Load(id) : null;
    }

    // Adds a question. id empty = a new chat. problem: "gone", "full" (this chat), "chats" (too many)
    public Chat Ask(string id, ChatMessage question, ChatSettings settings, long now, out string problem)
    {
        lock (gate)
        {
            problem = null;
            Chat chat;
            if (string.IsNullOrEmpty(id))
            {
                if (Rows().Count >= MaxChats)
                {
                    problem = "chats";
                    return null;
                }
                chat = new Chat
                {
                    Id = Guid.NewGuid().ToString("D"),
                    Title = ChatCore.TitleOf(question.Text.Length > 0 ? question.Text : question.Files?.FirstOrDefault()?.Name),
                    Created = now,
                };
            }
            else
            {
                chat = Find(id);
                if (chat == null)
                {
                    problem = "gone";
                    return null;
                }
                if (chat.Messages.Count > ChatCore.MaxMessages - 2)
                {
                    problem = "full";
                    return null;
                }
            }
            chat.Messages.Add(question);
            chat.Settings = settings;
            chat.Changed = now;
            if (Room(chat) >= AnswerBytes && Save(chat))
                return chat;
            problem = "full";
            return null;
        }
    }

    // Asks a question again in other words. The last one is replaced. An earlier one goes on in a copy, so nothing that was
    // answered after it is lost
    public Chat Edit(string id, int at, string text, ChatSettings settings, long now, out string problem, List<string> pages = null)
    {
        lock (gate)
        {
            var chat = Find(id);
            if (chat == null || at < 0 || at >= chat.Messages.Count || chat.Messages[at].Role != "user")
            {
                problem = "gone";
                return null;
            }
            var question = new ChatMessage
            {
                Role = "user",
                Text = text,
                Files = chat.Messages[at].Files,
                Pages = pages,
            };
            bool copy = chat.Messages.Skip(at + 1).Any(m => m.Role == "user");
            if (copy && Rows().Count >= MaxChats)
            {
                problem = "chats";
                return null;
            }
            if (copy)
            {
                chat.Id = Guid.NewGuid().ToString("D");
                chat.Created = now;
            }
            chat.Messages.RemoveRange(at, chat.Messages.Count - at);
            chat.Messages.Add(question);
            // a summary tells of what came after this question too
            (chat.From, chat.Summary) = at >= chat.From ? (chat.From, chat.Summary) : chat.Summary == null ? (at, null) : (0, null);
            chat.Settings = settings;
            chat.Changed = now;
            problem = Room(chat) >= AnswerBytes && Save(chat) ? null : "full";
            return problem == null ? chat : null;
        }
    }

    // null = there are too many already, or it is too large
    public Chat Add(Chat chat)
    {
        lock (gate)
            return Rows().Count < MaxChats && Save(chat) ? chat : null;
    }

    // The ids of the chats with these words, newest first. Reads one file at a time, so an answer can be saved in between
    public List<string> Search(string words, Func<bool> goOn)
    {
        var found = new List<string>();
        foreach (var row in List())
        {
            if (!goOn())
                break;
            var chat = Find(row.Id);
            if (chat != null && ChatCore.Has(chat, words))
                found.Add(row.Id);
        }
        return found;
    }

    // null = the chat is gone or would become too large to read back; the file is as before then
    public Chat Change(string id, Action<Chat> change)
    {
        lock (gate)
        {
            var chat = Find(id);
            if (chat == null)
                return null;
            change(chat);
            return Save(chat) ? chat : null;
        }
    }

    // bytes an answer may still take in the file
    public static long Room(Chat chat)
    {
        return SafeFile.MaxRead - SpareBytes - JsonSerializer.SerializeToUtf8Bytes(chat, ChatCore.Json).Length;
    }

    // as it stands in the file: some characters take up to twelve bytes there
    public static int Bytes(string text)
    {
        return text.Length == 0 ? 0 : JsonSerializer.SerializeToUtf8Bytes(text, ChatCore.Json).Length;
    }

    bool Save(Chat chat)
    {
        string text = JsonSerializer.Serialize(chat, ChatCore.Json);
        if (Encoding.UTF8.GetByteCount(text) > SafeFile.MaxRead)
            return false;
        Os.PrivateDir(dir);
        SafeFile.WriteAtomic(FileOf(chat.Id), text);
        Rows()[chat.Id] = RowOf(chat);
        return true;
    }

    public void Delete(string id)
    {
        lock (gate)
        {
            string file = FileOf(id);
            // the copies first: a chat whose file is gone would come back from them
            foreach (string f in new[] { file + ".tmp", file + ".bak", file })
                File.Delete(f);
            Rows().Remove(id);
        }
    }

    public ChatSettings Settings()
    {
        lock (gate)
            return ChatCore.ReadSettings(SafeFile.ReadValid(SettingsFile, SafeFile.IsJsonObject));
    }

    public void SaveSettings(ChatSettings settings)
    {
        WriteOwn(SettingsFile, settings);
    }

    public List<ChatPreset> Presets()
    {
        lock (gate)
        {
            string text = SafeFile.ReadValid(PresetsFile, SafeFile.IsJsonArray);
            if (text == null)
                return new List<ChatPreset>();
            using var d = JsonDocument.Parse(text);
            return ChatCore.Presets(d.RootElement);
        }
    }

    public void SavePresets(List<ChatPreset> presets)
    {
        WriteOwn(PresetsFile, presets);
    }

    void WriteOwn(string file, object value)
    {
        lock (gate)
        {
            Os.PrivateDir(dir);
            SafeFile.WriteAtomic(file, JsonSerializer.Serialize(value, ChatCore.Json));
        }
    }
}
