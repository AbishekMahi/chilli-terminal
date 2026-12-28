using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The chat with the built-in model, window side: answers web/chat.js, asks the engine and saves what it writes. Rules are in
// ChatCore.cs, files in ChatStore.cs.
//   page -> {t:"localChat", op:...}   window -> chatState, chatOne, chatPart, chatEnd, chatFailed
// One answer at a time: the engine holds one model and works on one question.
partial class MainForm
{
    const int ChatPostMs = 50,
        ChatSaveMs = 5000,
        ChatShorterTries = 4;

    sealed class ChatJob
    {
        public string Id;
        public readonly CancellationTokenSource Stop = new CancellationTokenSource();

        // what the page has got so far, for a page that opens this chat in the middle. Window's thread only
        public readonly StringBuilder Text = new StringBuilder(),
            Thought = new StringBuilder();
    }

    ChatStore chatStore;
    ChatJob chatJob;
    bool chatOpen;
    int chatEnds; // answers that ended: a chat read before one of them is out of date

    ChatStore Chats
    {
        get { return chatStore ??= new ChatStore(Path.Combine(Profile.LocalDir, "chats")); }
    }

    // The size chosen in the settings of the chat, 0 = none. For the engine when no session has a say
    int ChatContext()
    {
        try
        {
            return Chats.Settings().Context;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return 0;
        }
    }

    void OnChat(JsonElement r)
    {
        if (!uiMsgFromApp)
            return;
        string id = Str(r, "id"),
            text = Str(r, "text");
        if (id.Length > 0 && !ChatCore.IdOk(id))
            return;
        switch (Str(r, "op"))
        {
            case "list":
                chatOpen = true;
                ChatState();
                break;
            case "closed":
                chatOpen = false;
                break;
            case "open":
                ChatShow(id);
                break;
            case "send":
                text = text.Replace("\r\n", "\n").Replace("\0", "").Trim();
                if (text.Length > ChatCore.MaxMessage)
                    ChatFailed(id, "message");
                else if (text.Length > 0)
                    ChatStart(id, r, store => (store.Ask(id, text, ChatNow, out string problem), problem));
                break;
            case "again":
                ChatStart(id, r, store => (ChatWithoutAnswer(store.Find(id)), "gone"));
                break;
            case "stop":
                chatJob?.Stop.Cancel();
                break;
            case "rename":
                ChatWork(id, () => Chats.Change(id, c => c.Title = ChatCore.TitleOf(text)));
                break;
            case "delete":
                if (id.Length == 0)
                    return;
                if (chatJob?.Id == id)
                    chatJob.Stop.Cancel(); // it writes only into a chat that is still there
                ChatWork(id, () => Chats.Delete(id));
                break;
            case "settings":
                if (r.TryGetProperty("settings", out var s))
                    ChatSettingsSave(ChatCore.Settings(s));
                break;
        }
    }

    static long ChatNow
    {
        get { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
    }

    // Only in memory: the old answer stays in the file until the first part of the new one is there
    static Chat ChatWithoutAnswer(Chat chat)
    {
        if (chat == null)
            return null;
        while (chat.Messages.Count > 0 && chat.Messages[^1].Role == "assistant")
            chat.Messages.RemoveAt(chat.Messages.Count - 1);
        chat.From = Math.Min(chat.From, Math.Max(0, chat.Messages.Count - 1));
        return chat.Messages.Count > 0 ? chat : null;
    }

    static bool IsFileTrouble(Exception e)
    {
        return e is IOException || e is UnauthorizedAccessException;
    }

    // Work on the files beside the window's thread, then the new list
    void ChatWork(string id, Action work)
    {
        _ = Chats; // made on the window's thread
        Task.Run(() =>
        {
            string problem = null;
            try
            {
                work();
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                problem = "disk";
            }
            LocalOnWindow(() =>
            {
                if (problem != null)
                    ChatFailed(id, problem);
                ChatState();
            });
        });
    }

    void ChatFailed(string id, string problem)
    {
        LocalPost(
            new
            {
                t = "chatFailed",
                id,
                problem,
            }
        );
    }

    // ---------------- what the page shows ----------------
    // The model that answers: the one the engine holds or held last, else the only one there is
    ModelEntry ChatModel()
    {
        var entry = Library.Find(engine?.Model);
        if (entry != null)
            return entry;
        var all = Library.Entries;
        return all.Count == 1 ? all[0] : null;
    }

    void ChatState()
    {
        if (!chatOpen)
            return;
        var store = Chats;
        var entry = ChatModel();
        bool sessions = EngineInUse;
        Task.Run(() =>
        {
            var list = new List<ChatStore.ChatRow>();
            var settings = new ChatSettings();
            string problem = null;
            try
            {
                list = store.List();
                settings = store.Settings();
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                problem = "disk";
            }
            var (info, missing) = entry == null ? (null, false) : ModelRead(entry.Path);
            long memory = TotalMemory;
            var sizes = info == null ? new List<ContextChoice>() : ModelFit.Choices(entry.Size, info, memory);
            LocalOnWindow(() =>
                LocalPost(
                    new
                    {
                        t = "chatState",
                        problem,
                        chats = list.Select(c => new
                        {
                            id = c.Id,
                            title = c.Title,
                            changed = c.Changed,
                        }),
                        busy = chatJob?.Id,
                        model = entry == null
                            ? null
                            : new
                            {
                                id = entry.Id,
                                label = entry.Label,
                                missing,
                                thinks = info?.Thinks,
                                auto = info == null ? 0 : ModelFit.Judge(entry.Size, info, memory).Context,
                                context = engine != null && engine.Model == entry.Id && EngineRun.Alive(engine) ? engine.Context : 0,
                                shared = sessions,
                                sizes = sizes.Select(s => new
                                {
                                    tokens = s.Tokens,
                                    bytes = s.Needed,
                                    fits = s.Fits,
                                }),
                            },
                        settings = JsonSerializer.SerializeToElement(settings, ChatCore.Json),
                    }
                )
            );
        });
    }

    void ChatShow(string id)
    {
        var store = Chats;
        int ends = chatEnds;
        Task.Run(() =>
        {
            Chat chat = null;
            try
            {
                chat = store.Find(id);
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                // the same as a chat that is gone
            }
            LocalOnWindow(() =>
            {
                if (ends != chatEnds)
                    ChatShow(id);
                else if (chat == null)
                    ChatFailed(id, "gone");
                else
                    ChatPost(chat);
            });
        });
    }

    void ChatPost(Chat chat)
    {
        var job = chatJob?.Id == chat.Id ? chatJob : null;
        // the half answer in the file is older than the one the page gets with "live"
        if (job != null && chat.Messages.Count > 0 && chat.Messages[^1].Role == "assistant")
            chat.Messages.RemoveAt(chat.Messages.Count - 1);
        LocalPost(
            new
            {
                t = "chatOne",
                chat = JsonSerializer.SerializeToElement(chat, ChatCore.Json),
                live = job == null ? null : new { text = job.Text.ToString(), thought = job.Thought.ToString() },
            }
        );
    }

    // ---------------- one answer ----------------
    void ChatStart(string id, JsonElement r, Func<ChatStore, (Chat chat, string problem)> prepare)
    {
        if (chatJob != null)
        {
            ChatFailed(id, "busy");
            return;
        }
        // a switch is under way: which model would answer is not decided yet
        if (engineState == "loading" || engineState == "downloading")
        {
            ChatFailed(id, "loading");
            return;
        }
        var entry = ChatModel();
        if (entry == null)
        {
            ChatFailed(id, "model");
            return;
        }
        // sent along: a change made just before Enter counts for this answer
        var settings = ChatCore.Settings(r.TryGetProperty("settings", out var s) ? s : default);
        var job = chatJob = new ChatJob { Id = id };
        var store = Chats;
        var library = Library;
        bool inUse = EngineInUse;
        Task.Run(async () =>
        {
            Chat chat = null;
            string problem;
            try
            {
                (chat, problem) = prepare(store);
                if (chat != null)
                {
                    LocalOnWindow(() =>
                    {
                        job.Id = chat.Id;
                        ChatPost(chat);
                        ChatState();
                    });
                    problem = await ChatAnswer(store, library, entry, inUse, settings, job, chat);
                }
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                problem = "disk";
            }
            catch (OperationCanceledException)
            {
                problem = null; // the user stopped it; what was written is saved
            }
            catch (EngineException e)
            {
                problem = e.Code;
            }
            finally
            {
                // whatever happened, the next question must be possible
                LocalOnWindow(() =>
                {
                    chatJob = null;
                    chatEnds++;
                });
            }
            Chat after = null;
            try
            {
                after = chat == null ? null : store.Find(chat.Id);
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                problem = "disk";
            }
            LocalOnWindow(() =>
            {
                if (problem != null)
                    ChatFailed(chat?.Id ?? id, problem);
                LocalPost(
                    new
                    {
                        t = "chatEnd",
                        id = chat?.Id ?? id,
                        chat = after == null ? (JsonElement?)null : JsonSerializer.SerializeToElement(after, ChatCore.Json),
                    }
                );
                job.Stop.Dispose();
                ChatState();
            });
        });
    }

    // null = done, else a short code. Runs beside the window's thread
    async Task<string> ChatAnswer(
        ChatStore store,
        ModelLibrary library,
        ModelEntry entry,
        bool inUse,
        ChatSettings settings,
        ChatJob job,
        Chat chat
    )
    {
        var stop = job.Stop.Token;
        string problem = await EngineUse(library, entry, inUse, false, settings.Context, stop);
        if (problem != null)
            return problem;
        var now = EngineNow();
        if (now == null)
            return "engine";
        if (now.Model != entry.Id)
            return "loading"; // a session that started just now changed it

        int at = chat.Messages.Count;
        // the file may still hold the answer that is written again
        bool Shorten(int from)
        {
            if (store.Change(chat.Id, c => c.From = from) == null)
                return false;
            chat.From = from;
            return true;
        }
        if (ChatCore.IsCrowded(chat, now.Context))
        {
            int used = chat.Messages.Last(m => m.Used > 0).Used;
            Shorten(ChatCore.Shorter(chat, used, now.Context));
        }

        long room = ChatStore.Room(chat);
        var answer = new ChatMessage
        {
            Role = "assistant",
            Model = entry.Label,
            End = "cut",
        };
        StringBuilder text = new StringBuilder(),
            thought = new StringBuilder();
        int sentText = 0,
            sentThought = 0,
            read = -1;
        long posted = 0,
            saved = Environment.TickCount64;

        bool Save()
        {
            answer.Text = text.ToString();
            answer.Thought = thought.Length > 0 ? thought.ToString() : null;
            return store.Change(
                    chat.Id,
                    c =>
                    {
                        int keep = Math.Min(at, c.Messages.Count); // an older copy of the file can hold fewer
                        c.Messages.RemoveRange(keep, c.Messages.Count - keep);
                        c.Messages.Add(answer);
                        c.Changed = ChatNow;
                    }
                ) != null;
        }
        void Show()
        {
            string moreText = text.ToString(sentText, text.Length - sentText),
                moreThought = thought.ToString(sentThought, thought.Length - sentThought);
            sentText = text.Length;
            sentThought = thought.Length;
            int percent = read;
            string id = chat.Id;
            posted = Environment.TickCount64;
            LocalOnWindow(() =>
            {
                job.Text.Append(moreText);
                job.Thought.Append(moreThought);
                if (chatOpen)
                    LocalPost(
                        new
                        {
                            t = "chatPart",
                            id,
                            text = moreText,
                            thought = moreThought,
                            read = percent,
                        }
                    );
            });
        }
        // true = go on
        bool Got(ChatPart part)
        {
            room -= ChatStore.Bytes(part.Text) + ChatStore.Bytes(part.Thought);
            if (room < 0)
            {
                answer.End = "limit";
                return false;
            }
            text.Append(part.Text);
            thought.Append(part.Thought);
            read = part.Read >= 0 ? part.Read : read;
            answer.Used = part.Used > 0 ? part.Used : answer.Used;
            answer.Speed = part.Speed > 0 ? part.Speed : answer.Speed;
            answer.End = part.End ?? answer.End;
            long t = Environment.TickCount64;
            if (t - posted >= ChatPostMs)
                Show();
            if (t - saved >= ChatSaveMs && text.Length + thought.Length > 0)
            {
                Save(); // a window that ends in the middle keeps the start of the answer
                saved = t;
            }
            return true;
        }

        try
        {
            for (int turn = 0; ; turn++)
            {
                int tooLong = await EngineRun.Chat(now, ChatCore.Body(chat, settings), Got, stop);
                if (tooLong == 0)
                    break;
                int from = ChatCore.Shorter(chat, tooLong, now.Context);
                if (from == chat.From || turn >= ChatShorterTries)
                    return "long";
                if (!Shorten(from))
                    return "gone";
            }
            // the engine ends with the same word when the answer is as long as wished and when there is no room left
            if (answer.End == "length" && answer.Used >= now.Context - 1)
                answer.End = "full";
        }
        finally
        {
            if (text.Length + thought.Length > 0)
            {
                Show();
                if (!Save() && store.Find(chat.Id) != null)
                    problem = "full";
            }
        }
        return problem;
    }

    // ---------------- settings ----------------
    void ChatSettingsSave(ChatSettings settings)
    {
        var store = Chats;
        var entry = ChatModel();
        var library = Library;
        bool inUse = EngineInUse,
            runs = engine != null && entry != null && engine.Model == entry.Id;
        Task.Run(async () =>
        {
            string problem = null;
            try
            {
                bool resize = store.Settings().Context != settings.Context;
                store.SaveSettings(settings);
                // an engine that runs gets the new size now, so that the next question does not wait for it
                if (resize && runs && EngineRun.Alive(EngineNow()))
                    problem = await EngineUse(library, entry, inUse, false, settings.Context, CancellationToken.None);
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                problem = "disk";
            }
            LocalOnWindow(() =>
            {
                if (problem != null)
                    ChatFailed("", problem);
                ChatState();
            });
        });
    }
}
