using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// The chat with the built-in model, window side: answers web/chat.js, asks the engine and saves what it writes. Rules are in
// ChatCore.cs, files in ChatStore.cs.
//   page -> {t:"localChat", op:...}   window -> chatState, chatOne, chatPart, chatEnd, chatFailed
// One answer at a time: the engine holds one model and works on one question.
partial class MainForm
{
    const int ChatPostMs = 50,
        ChatSaveMs = 5000,
        ChatShorterTries = 4,
        ChatStageSearch = -2, // the page knows these numbers (chat-core.js)
        ChatStageService = -3,
        ChatStagePage = -4,
        ChatStageWords = -5,
        ChatStageBest = -6,
        ChatStageCompact = -7,
        ChatWordsMs = 25000; // then the question itself is searched for

    sealed class ChatJob
    {
        public string Id;
        public long Run; // another number for each answer
        public bool Compact; // it writes a summary, not an answer
        public readonly CancellationTokenSource Stop = new CancellationTokenSource();

        // what the page has got so far, for a page that opens this chat in the middle. Window's thread only
        public readonly StringBuilder Text = new StringBuilder(),
            Thought = new StringBuilder();
        public int Read = -1; // percent, or one of the stages below
    }

    ChatStore chatStore;
    ChatServiceStore chatServices;
    ChatJob chatJob;
    bool chatOpen;
    long chatRuns;
    (string id, string problem) chatTrouble; // why the last answer failed, for a phone that opens the chat
    int chatEnds; // answers that ended: a chat read before one of them is out of date

    ChatStore Chats
    {
        get { return chatStore ??= new ChatStore(Path.Combine(Profile.LocalDir, "chats")); }
    }

    // Its own file beside the chats
    ChatServiceStore ChatOwn
    {
        get { return chatServices ??= new ChatServiceStore(Path.Combine(Profile.LocalDir, "chats")); }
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
            case "edit":
                text = text.Replace("\r\n", "\n").Replace("\0", "").Trim();
                var files = ChatCore.Files(r.TryGetProperty("files", out var given) ? given : default);
                bool edit = Str(r, "op") == "edit";
                // links the user saw below the field and left in
                var pages = ChatPage.Chosen(text, r.TryGetProperty("pages", out var links) && links.ValueKind == JsonValueKind.Array
                    ? links.EnumerateArray().Take(20).Where(l => l.ValueKind == JsonValueKind.String).Select(l => l.GetString())
                    : null);
                int at = r.TryGetProperty("at", out var n) && n.TryGetInt32(out int number) ? number : -1;
                if (text.Length > ChatCore.MaxMessage)
                    ChatFailed(id, "message");
                else if (files == null)
                    ChatFailed(id, "files");
                else if (edit && text.Length > 0)
                    ChatStart(id, ChatGiven(r), (store, own) => (store.Edit(id, at, text, own, ChatNow, out string problem, pages), problem));
                else if (!edit && (text.Length > 0 || files.Count > 0))
                {
                    var question = new ChatMessage
                    {
                        Role = "user",
                        Text = text,
                        Files = files.Count > 0 ? files : null,
                        Pages = pages,
                    };
                    ChatStart(id, ChatGiven(r), (store, own) => (store.Ask(id, question, own, ChatNow, out string problem), problem));
                }
                break;
            case "again":
                ChatStart(id, ChatGiven(r), (store, own) => (ChatWithoutAnswer(store.Find(id)), "gone"));
                break;
            case "compact":
                ChatStart(
                    id,
                    ChatGiven(r),
                    (store, own) =>
                    {
                        var found = store.Find(id);
                        return found == null ? (null, "gone")
                            : ChatCore.CompactTo(found) < 0 ? (null, "short")
                            : (found, null);
                    },
                    compact: true
                );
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
                if (!r.TryGetProperty("settings", out var s))
                    return;
                var settings = ChatCore.Settings(s);
                if (id.Length == 0)
                    ChatSettingsSave(settings);
                else
                    ChatWork(id, () => Chats.Change(id, c => c.Settings = ChatCore.WithoutContext(settings)));
                break;
            case "presets":
                var presets = ChatCore.Presets(r.TryGetProperty("presets", out var p) ? p : default);
                ChatWork("", () => Chats.SavePresets(presets));
                break;
            case "search":
                ChatSearch(text);
                break;
            case "attach":
                ChatAttach();
                break;
            case "read":
                ChatDropped(r);
                break;
            case "page":
                ChatAttachPage(r.TryGetProperty("session", out var beside) && beside.ValueKind == JsonValueKind.Number && beside.TryGetInt32(out int session) ? session : 0);
                break;
            case "export":
                ChatExport(id, IsTrue(r, "markdown"));
                break;
            case "import":
                ChatImport();
                break;
            case "serviceSave":
            case "serviceDelete":
            case "serviceModels":
            case "webSave":
                OnChatService(Str(r, "op"), r);
                break;
        }
    }

    // sent along: a change made just before Enter counts for this answer
    static ChatSettings ChatGiven(JsonElement r)
    {
        return ChatCore.Settings(r.TryGetProperty("settings", out var s) ? s : default);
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

    void ChatFailed(string id, string problem, string detail = "")
    {
        LocalPost(
            new
            {
                t = "chatFailed",
                id,
                problem,
                detail,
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
        var services = ChatOwn;
        var entry = ChatModel();
        bool sessions = EngineInUse;
        Task.Run(() =>
        {
            var list = new List<ChatStore.ChatRow>();
            var settings = new ChatSettings();
            var presets = new List<ChatPreset>();
            var own = new ChatServiceData();
            string problem = null;
            try
            {
                list = store.List();
                settings = store.Settings();
                presets = store.Presets();
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                problem = "disk";
            }
            try
            {
                // by itself: trouble with the chats must not hide where the text goes
                own = services.Read();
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
                        presets = JsonSerializer.SerializeToElement(presets, ChatCore.Json),
                        services = own.Services.Select(ChatServiceView),
                        web = ChatWebView(own.Web),
                        lost = services.Lost,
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

    // a chat that a phone changed, for a page that may show it
    void ChatRefresh(string id)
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
                // the page keeps what it has
            }
            LocalOnWindow(() =>
            {
                if (chat != null && ends == chatEnds)
                    ChatPost(chat, true);
            });
        });
    }

    // phone: it was changed or asked from a phone, the page did not ask for it
    void ChatPost(Chat chat, bool phone = false)
    {
        var job = chatJob?.Id == chat.Id ? chatJob : null;
        // the half answer in the file is older than the one the page gets with "live"
        if (job is { Compact: false } && chat.Messages.Count > 0 && chat.Messages[^1].Role == "assistant")
            chat.Messages.RemoveAt(chat.Messages.Count - 1);
        LocalPost(
            new
            {
                t = "chatOne",
                phone,
                chat = JsonSerializer.SerializeToElement(chat, ChatCore.Json),
                live = job == null ? null : new { text = job.Text.ToString(), thought = job.Thought.ToString(), read = job.Read },
            }
        );
    }

    // ---------------- one answer ----------------
    // phone: hears once whether the question was taken (the id, null) or why not. Trouble after that is kept in chatTrouble
    void ChatStart(
        string id,
        ChatSettings settings,
        Func<ChatStore, ChatSettings, (Chat chat, string problem)> prepare,
        Action<string, string> phone = null,
        bool compact = false
    )
    {
        void Failed(string why)
        {
            if (phone != null)
                phone(id, why);
            else
                ChatFailed(id, why);
        }
        if (chatJob != null)
        {
            Failed("busy");
            return;
        }
        bool remote = settings.Service.Length > 0;
        // a switch is under way: which model would answer is not decided yet
        if (!remote && (engineState == "loading" || engineState == "downloading"))
        {
            Failed("loading");
            return;
        }
        var entry = remote ? null : ChatModel();
        if (!remote && entry == null)
        {
            Failed("model");
            return;
        }
        var own = ChatCore.WithoutContext(PhoneLocal.Copy(settings));
        var job = chatJob = new ChatJob
        {
            Id = id,
            Run = ++chatRuns,
            Compact = compact,
            Read = compact ? ChatStageCompact : -1,
        };
        settings.Web &= !compact;
        var store = Chats;
        var services = ChatOwn;
        var library = Library;
        bool inUse = EngineInUse;
        Task.Run(async () =>
        {
            Chat chat = null;
            string problem,
                detail = "";
            try
            {
                // looked at first: without a service or a search that works the question stays in the field
                var data = remote || settings.Web ? services.Read() : null;
                var service = remote ? data.Services.FirstOrDefault(x => x.Id == settings.Service) : null;
                string missing =
                    remote && service == null ? "svcgone"
                    : settings.Web ? ChatServices.WebProblem(data.Web)
                    : null;
                (chat, problem) = missing == null ? prepare(store, own) : (null, missing);
                if (chat != null)
                {
                    LocalOnWindow(() =>
                    {
                        job.Id = chat.Id;
                        if (chatTrouble.id == chat.Id)
                            chatTrouble = default;
                        ChatPost(chat, phone != null);
                        ChatState();
                        phone?.Invoke(chat.Id, null);
                    });
                    problem = remote && compact
                        ? await ChatCompact(
                            store,
                            chat,
                            settings,
                            (small, got) => ChatRemote.Chat(service, ChatServices.Body(small, ChatCore.CompactSettings(settings), null), got, job.Stop.Token)
                        )
                        : remote
                        ? await ChatAnswer(
                            store,
                            settings.Model + " (" + service.Name + ")",
                            settings,
                            data.Web,
                            job,
                            chat,
                            0,
                            (found, got) => ChatAskService(service, settings, chat, found, got, job.Stop.Token),
                            (small, got, until) => ChatRemote.Chat(service, ChatServices.Body(small, ChatWeb.WordsSettings(settings), null), got, until)
                        )
                        : await ChatLocal(store, library, entry, inUse, settings, data?.Web, job, chat);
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
            catch (ChatServiceException e)
            {
                (problem, detail) = (e.Code, e.Detail);
            }
            catch (Exception e)
            {
                // the page must always hear that it is over
                CrashLog.Write("chat", e);
                problem = remote || settings.Web ? "svcanswer" : "disk";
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
                if (problem != null && chat != null)
                    chatTrouble = (chat.Id, problem);
                if (problem != null && phone == null)
                    ChatFailed(chat?.Id ?? id, problem, detail);
                else if (chat == null)
                    phone?.Invoke(id, problem ?? "unsure");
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
    async Task<string> ChatLocal(
        ChatStore store,
        ModelLibrary library,
        ModelEntry entry,
        bool inUse,
        ChatSettings settings,
        ChatWebChoice web,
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
        if (job.Compact)
            return await ChatCompact(
                store,
                chat,
                settings,
                (small, got) => EngineRun.Chat(now, ChatCore.Body(small, ChatCore.CompactSettings(settings)), got, stop)
            );
        return await ChatAnswer(
            store,
            entry.Label,
            settings,
            web,
            job,
            chat,
            now.Context,
            (found, got) => EngineRun.Chat(now, ChatCore.Body(chat, settings, found, ChatCore.About(entry.Label, true, found != null)), got, stop),
            (small, got, until) => EngineRun.Chat(now, ChatCore.Body(small, ChatWeb.WordsSettings(settings)), got, until)
        );
    }

    // null = done, else a short code. ask: what the search found and what to do with each part; it gives the tokens of a
    // conversation that does not fit, else 0. context 0 = not known
    async Task<string> ChatAnswer(
        ChatStore store,
        string label,
        ChatSettings settings,
        ChatWebChoice web,
        ChatJob job,
        Chat chat,
        int context,
        Func<string, Func<ChatPart, bool>, Task<int>> ask,
        Func<Chat, Func<ChatPart, bool>, CancellationToken, Task> askSmall
    )
    {
        var stop = job.Stop.Token;
        string problem = null;
        int stage = context == 0 ? ChatStageService : -1;

        int at = chat.Messages.Count;
        // the file may still hold the answer that is written again
        bool Shorten(int from)
        {
            if (store.Change(chat.Id, c => c.From = from) == null)
                return false;
            chat.From = from;
            return true;
        }
        if (ChatCore.IsCrowded(chat, context))
        {
            int used = chat.Messages.Last(m => m.Used > 0).Used;
            Shorten(ChatCore.Shorter(chat, used, context));
        }

        long room = ChatStore.Room(chat);
        var answer = new ChatMessage
        {
            Role = "assistant",
            Model = TextClean.Clean(label, ChatServices.MaxModel + ChatServices.MaxName + 3),
            End = "cut",
        };
        StringBuilder text = new StringBuilder(),
            thought = new StringBuilder();
        int sentText = 0,
            sentThought = 0,
            read = stage;
        ThoughtFilter filter = null; // set before the first question goes out
        bool heard = false;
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
                job.Read = percent;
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
            heard |= part.Text.Length + part.Thought.Length > 0;
            read = part.Read >= 0 ? part.Read : read;
            text.Append(filter.Next(part.Text, part.Thought, thought));
            if (heard)
                read = 100; // the page says that the model is thinking
            answer.Used = part.Used > 0 ? part.Used : answer.Used;
            answer.Speed = part.Speed > 0 ? part.Speed : answer.Speed;
            answer.End = part.End ?? answer.End;
            long t = Environment.TickCount64;
            if (t - posted >= ChatPostMs)
                Show();
            if (t - saved >= ChatSaveMs && heard)
            {
                Save(); // a window that ends in the middle keeps the start of the answer
                saved = t;
            }
            return true;
        }

        try
        {
            string question = settings.Web ? ChatWeb.Question(chat.Messages[^1].Text) : "";
            List<ChatFound> found = null;
            int webRoom = ChatWeb.Room(context);
            List<ChatPageText> pages = null;
            if (chat.Messages[^1].Pages is { Count: > 0 } links)
            {
                read = ChatStagePage;
                Show();
                pages = await ChatPageLoad.All(links, stop);
                var missed = pages.Where(p => p.Why != null).Select(p => new ChatMissed { Url = p.Url, Why = p.Why }).ToList();
                answer.Missed = missed.Count > 0 ? missed : null;
                read = stage;
            }
            var opened = (pages ?? new List<ChatPageText>()).Where(p => p.Why == null).ToList();
            if (question.Length > 0)
            {
                if (ChatWeb.WordsChat(chat, DateTime.Now) is { } small)
                {
                    read = ChatStageWords;
                    Show();
                    string words = await ChatWords(small, askSmall, stop);
                    question = words.Length > 0 ? words : question;
                }
                answer.Searched = question;
                read = ChatStageSearch;
                Show();
                found = await ChatRemote.Search(web, question, stop);
                var best = ChatWeb.ToOpen(found, opened.Select(p => p.Url).ToList());
                if (best.Count > 0)
                {
                    read = ChatStageBest;
                    Show();
                    ChatWeb.Fill(best, await ChatPageLoad.Best(best.Select(f => f.Url), stop));
                }
                read = stage;
            }
            var sources = opened
                .Select(p => new ChatSource { Title = p.Title, Url = p.Url, Via = p.Via })
                .Concat((found ?? new List<ChatFound>()).Select(f => new ChatSource { Title = f.Title, Url = f.Url }))
                .ToList();
            answer.Sources = sources.Count == 0 ? null : sources;
            room -= sources.Sum(s => (long)ChatStore.Bytes(s.Title) + ChatStore.Bytes(s.Url) + 60);
            if (read < -1 || found != null || pages != null)
                Show();
            // the pages stand first, so that their numbers are those below the answer
            string Beside()
            {
                int each = pages != null && found != null ? webRoom / 2 : webRoom;
                return pages == null && found == null
                    ? null
                    : string.Join(
                        "\n\n",
                        new[]
                        {
                            pages == null ? null : ChatPage.Block(pages, each, chat.Messages[^1].Text),
                            found == null ? null : ChatWeb.Block(found, each, DateTime.Now, opened.Count, chat.Messages[^1].Text + " " + question),
                        }.Where(t => t != null)
                    );
            }
            filter = new ThoughtFilter(
                ChatHelp.Untold(chat, settings, ChatCore.About(label, stage != ChatStageService, found != null || pages != null), found != null, pages != null),
                chat.Messages[^1].Text,
                settings.Instructions
            );
            for (int turn = 0; ; turn++)
            {
                int tooLong = await ask(Beside(), Got);
                if (tooLong == 0)
                    break;
                if (turn >= ChatShorterTries)
                    return "long";
                // a service does not say how much it holds: then a good part goes
                int from = context > 0 ? ChatCore.Shorter(chat, tooLong, context) : ChatCore.Shorter(chat, 1, 1);
                if (from == chat.From)
                {
                    if (found == null && pages == null || !ChatWeb.Less(ref webRoom))
                        return "long";
                }
                else if (!Shorten(from))
                    return "gone";
            }
            // the engine ends with the same word when the answer is as long as wished and when there is no room left
            if (context > 0 && answer.End == "length" && answer.Used >= context - 1)
                answer.End = "full";
        }
        finally
        {
            if (filter != null)
                text.Append(filter.Last(thought));
            if (heard)
            {
                Show();
                if (!Save() && store.Find(chat.Id) != null)
                    problem = "full";
            }
        }
        return problem;
    }

    // The older messages become a summary, written by the model that answers. null = done, else a short code. A stop or an
    // error leaves the chat as it was
    static async Task<string> ChatCompact(ChatStore store, Chat chat, ChatSettings settings, Func<Chat, Func<ChatPart, bool>, Task> ask)
    {
        int to = ChatCore.CompactTo(chat);
        var said = new StringBuilder();
        await ask(
            ChatCore.CompactChat(chat, to),
            part =>
            {
                said.Append(part.Text);
                return said.Length < ChatCore.MaxSummary;
            }
        );
        string text = ChatWeb.NoThought(said.ToString());
        bool done = false;
        store.Change(chat.Id, c => done = c.Messages.Count == chat.Messages.Count && ChatCore.Compact(c, to, text));
        return done ? null : "nosummary";
    }

    // The words to search for, written by the model that answers. "" = it did not write any; the search goes on without
    static async Task<string> ChatWords(Chat small, Func<Chat, Func<ChatPart, bool>, CancellationToken, Task> ask, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(ChatWordsMs);
        var said = new StringBuilder();
        int thoughts = 0;
        try
        {
            await ask(
                small,
                part =>
                {
                    said.Append(part.Text);
                    thoughts += part.Thought.Length; // a service may think without being asked
                    return said.Length < ChatWeb.MaxWordsAnswer && thoughts < ChatWeb.MaxWordsThought;
                },
                limit.Token
            );
        }
        catch (Exception e) when (e is EngineException || e is ChatServiceException || e is OperationCanceledException && !stop.IsCancellationRequested)
        {
            return ""; // the answer itself will say what is wrong, if it still is
        }
        return ChatWeb.WordsOf(said.ToString());
    }

    // ---------------- search, files, export and import ----------------
    int chatSearch; // the newest search; an older one stops

    void ChatSearch(string words)
    {
        words = ChatCore.Cut(words.Trim(), ChatCore.MaxTitle);
        int turn = ++chatSearch;
        if (words.Length == 0)
            return;
        var store = Chats;
        Task.Run(() =>
        {
            var ids = new List<string>();
            try
            {
                ids = store.Search(words, () => turn == Volatile.Read(ref chatSearch));
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                // the list of titles is still there
            }
            LocalOnWindow(() =>
            {
                if (turn == chatSearch)
                    LocalPost(new { t = "chatFound", ids });
            });
        });
    }

    // The user picks the files in the system's dialog. The page gets their names and texts, not where they lie
    void ChatAttach()
    {
        string[] paths;
        using (
            var dialog = new OpenFileDialog
            {
                Title = "Attach files to your message",
                CheckFileExists = true,
                Multiselect = true,
            }
        )
        {
            if (AskDialog(dialog) != DialogResult.OK)
                return;
            paths = dialog.FileNames;
        }
        Task.Run(() =>
        {
            var files = new List<ChatFile>();
            string problem = paths.Length > ChatCore.MaxFiles ? "files" : null;
            try
            {
                foreach (string path in paths.Take(ChatCore.MaxFiles))
                {
                    var info = new FileInfo(path);
                    if (info.Length > DocText.MaxBytes)
                    {
                        problem = "large";
                        continue;
                    }
                    ChatAddFile(files, path, File.ReadAllBytes(path), ref problem);
                }
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                problem = "unread";
            }
            LocalOnWindow(() =>
                LocalPost(
                    new
                    {
                        t = "chatFiles",
                        files = JsonSerializer.SerializeToElement(files, ChatCore.Json),
                        problem,
                    }
                )
            );
        });
    }

    static void ChatAddFile(List<ChatFile> files, string name, byte[] bytes, ref string problem)
    {
        string text = DocText.Read(ChatCore.FileName(name), bytes, ChatCore.MaxFileText - files.Sum(f => f.Text.Length), out string why);
        if (text == null)
            problem = why;
        else if (text.Length == 0 && bytes.Length > 0)
            problem = "files"; // no room was left for it
        else
            files.Add(new ChatFile { Name = ChatCore.FileName(name), Text = text });
    }

    // Files that were dropped on the page and are not plain text; the page has no way to read them
    void ChatDropped(JsonElement r)
    {
        var given = new List<(string name, byte[] bytes)>();
        string problem = null;
        long size = 0;
        if (r.TryGetProperty("files", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var f in list.EnumerateArray().Take(ChatCore.MaxFiles))
                if (f.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String && data.TryGetBytesFromBase64(out byte[] bytes) && (size += bytes.Length) <= DocText.MaxBytes)
                    given.Add((Str(f, "name"), bytes));
                else
                    problem = "unread";
        Task.Run(() =>
        {
            var files = new List<ChatFile>();
            foreach (var (name, bytes) in given)
                ChatAddFile(files, name, bytes, ref problem);
            LocalOnWindow(() =>
                LocalPost(
                    new
                    {
                        t = "chatFiles",
                        files = JsonSerializer.SerializeToElement(files, ChatCore.Json),
                        problem,
                    }
                )
            );
        });
    }

    // The page only asks after a click of the user (web/chat.js), like for the key of a service
    async void ChatAttachPage(int session)
    {
        ChatFile page = null;
        string problem = "nopage";
        try
        {
            page = await PvReadOpenPage(session);
        }
        catch (TimeoutException)
        {
            problem = "busypage";
        }
        catch (Exception)
        {
            // the page or its view is gone
        }
        LocalPost(
            new
            {
                t = "chatFiles",
                files = JsonSerializer.SerializeToElement(page == null ? new List<ChatFile>() : new List<ChatFile> { page }, ChatCore.Json),
                problem = page == null ? problem : null,
            }
        );
    }

    void ChatExport(string id, bool markdown)
    {
        var store = Chats;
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
                if (chat == null)
                {
                    ChatFailed(id, "gone");
                    return;
                }
                string path;
                using (
                    var dialog = new SaveFileDialog
                    {
                        Title = "Save this chat",
                        FileName = ChatCore.ExportName(chat.Title, markdown),
                        OverwritePrompt = true,
                        AddExtension = false,
                        Filter = markdown ? "Markdown|*.md|All files|*.*" : "Chilli chat|*.chilli-chat.json|All files|*.*",
                    }
                )
                {
                    if (AskDialog(dialog) != DialogResult.OK)
                        return;
                    path = dialog.FileName;
                }
                Task.Run(() =>
                {
                    try
                    {
                        File.WriteAllText(path, markdown ? ChatCore.Markdown(chat) : JsonSerializer.Serialize(chat, ChatCore.Json));
                        PostToastLater("Saved " + Path.GetFileName(path));
                    }
                    catch (Exception e) when (IsFileTrouble(e))
                    {
                        PostToastLater("Could not save the chat. Save it in another folder.");
                    }
                });
            });
        });
    }

    void PostToastLater(string text)
    {
        LocalOnWindow(() => PostToast(text));
    }

    void ChatImport()
    {
        string path;
        using (
            var dialog = new OpenFileDialog
            {
                Title = "Choose a chat that was saved with Chilli",
                Filter = "Chilli chat|*.json|All files|*.*",
                CheckFileExists = true,
            }
        )
        {
            if (AskDialog(dialog) != DialogResult.OK)
                return;
            path = dialog.FileName;
        }
        var store = Chats;
        Task.Run(() =>
        {
            Chat chat = null;
            string problem = "import";
            try
            {
                chat = ChatCore.Import(SafeFile.ReadCapped(path), ChatNow);
                if (chat != null && store.Add(chat) == null)
                    (chat, problem) = (null, "chats");
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                (chat, problem) = (null, "unread");
            }
            LocalOnWindow(() =>
            {
                if (chat == null)
                    ChatFailed("", problem);
                else
                    LocalPost(new { t = "chatAdded", id = chat.Id });
                ChatState();
            });
        });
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
                settings.Web = false; // each chat is asked for that by itself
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
