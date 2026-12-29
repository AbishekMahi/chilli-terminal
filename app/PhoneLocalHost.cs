using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

// The chats with local models on a paired phone, window side: the same chats, the same engine and the same way to an answer as on
// the desktop. The rules are in PhoneLocal.cs. commit runs the last step only if this phone may still do it (RemoteServer.cs).
partial class MainForm
{
    const int LocalWindowMs = 4000, // the window has to answer in this time
        LocalModelMs = 3000, // a model that loads longer than this is reported as loading
        LocalFilesMs = 3000; // the server takes a question for 5 seconds: after that the files are read for nothing

    int phoneReading; // 1 = files of a phone are being read; another question with files is refused until then

    bool? phoneNewWeb; // null = as on the computer. the globe for new chats, chosen on a phone; ends with phone access. Window's thread only

    sealed class PhoneLocalSeen
    {
        public ChatStore Store;
        public ChatServiceStore Own;
        public ModelLibrary Library;
        public string Busy,
            Model;
        public bool Loading;
        public int Ends,
            Context;
        public PhoneLocal.Live Live;
        public string Error;
        public bool? NewWeb;
    }

    // null = the window did not answer in time
    Task<T> OnWindowSoon<T>(Func<T> step)
        where T : class
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        long until = Environment.TickCount64 + LocalWindowMs;
        RemoteUi(() =>
        {
            try
            {
                // given up already: then nothing may happen any more
                done.TrySetResult(Environment.TickCount64 < until ? step() : null);
            }
            catch (Exception e)
            {
                CrashLog.Write("phone chat", e);
                done.TrySetResult(null);
            }
        });
        _ = Task.Delay(LocalWindowMs).ContinueWith(_ => done.TrySetResult(null));
        return done.Task;
    }

    Task<PhoneLocalSeen> PhoneLocalLook(string id)
    {
        return OnWindowSoon(() =>
        {
            var job = chatJob;
            string model = ChatModel()?.Id;
            return new PhoneLocalSeen
            {
                Store = Chats,
                Own = ChatOwn,
                Library = Library,
                Busy = job?.Id,
                Model = model,
                Context = engine != null && engine.Model == model && EngineRun.Alive(engine) ? engine.Context : 0,
                Loading = engineState == "loading" || engineState == "downloading",
                Ends = chatEnds,
                Live =
                    job == null || id.Length == 0 || job.Id != id
                        ? null
                        : new PhoneLocal.Live
                        {
                            Text = job.Text.ToString(),
                            Thought = job.Thought.ToString(),
                            Read = job.Read,
                            Run = job.Run,
                            Compact = job.Compact,
                        },
                Error = chatTrouble.id == id && id.Length > 0 ? chatTrouble.problem : null,
                NewWeb = phoneNewWeb,
            };
        });
    }

    async Task<JsonObject> RemoteServer.IHost.LocalRead(PhoneLocal.Ask ask)
    {
        var seen = await PhoneLocalLook(ask.Id);
        if (seen == null)
            return null;
        try
        {
            return await Task.Run(() => PhoneLocalRead(ask, seen));
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            return PhoneLocal.No("disk");
        }
    }

    async Task<JsonObject> PhoneLocalRead(PhoneLocal.Ask ask, PhoneLocalSeen seen)
    {
        if (ask.Op == "live")
        {
            var o = PhoneLocal.Yes(ask.Id);
            o["live"] = PhoneLocal.More(seen.Live, ask.HasText, ask.HasThought);
            o["context"] = seen.Context; // the first question starts the model: its size is known only after that
            return o;
        }
        if (ask.Op == "list")
        {
            var rows = seen.Store.List();
            if (ask.Words.Length > 0)
            {
                long until = Environment.TickCount64 + LocalWindowMs;
                var ids = seen.Store.Search(ask.Words, () => Environment.TickCount64 < until).ToHashSet();
                rows = rows.Where(r => ids.Contains(r.Id)).ToList();
            }
            return PhoneLocal.List(rows, seen.Busy, seen.Library.Entries, seen.Model, seen.Loading, seen.Own.Read());
        }
        if (ask.Id.Length == 0)
        {
            // what a new chat would begin with
            var defaults = PhoneLocal.For(null, seen.Store.Settings(), seen.NewWeb ?? ChatServices.WebAtStart(seen.Own.Read().Web));
            return PhoneLocal.Open(new Chat { Title = "New chat" }, new PhoneLocal.Look { Settings = defaults, LocalModel = seen.Model }, null, ask.Have, -1);
        }
        var chat = seen.Store.Find(ask.Id);
        if (chat == null)
            return PhoneLocal.No("gone");
        if (ask.Op == "full")
            return PhoneLocal.Full(chat, ask.At);
        // an answer that ended while the file was read is in the file now
        for (int i = 0; i < 3; i++)
        {
            var now = await PhoneLocalLook(ask.Id);
            if (now == null)
                return null;
            bool settled = now.Ends == seen.Ends && now.Live?.Run == seen.Live?.Run;
            seen = now;
            if (settled)
                break;
            chat = seen.Store.Find(ask.Id);
            if (chat == null)
                return PhoneLocal.No("gone");
        }
        var look = new PhoneLocal.Look
        {
            Settings = chat.Settings ?? seen.Store.Settings(),
            LocalModel = seen.Model,
            Context = seen.Context,
            Error = seen.Live == null ? seen.Error : null,
        };
        return PhoneLocal.Open(chat, look, seen.Live, ask.Have, ask.Before);
    }

    async Task<JsonObject> RemoteServer.IHost.LocalWrite(PhoneLocal.Ask ask, string[] files, Func<Func<string>, string> commit)
    {
        var seen = await PhoneLocalLook(ask.Id);
        if (seen == null)
            return null;
        try
        {
            return await Task.Run(() => PhoneLocalWrite(ask, files, commit, seen));
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            return PhoneLocal.No("disk");
        }
    }

    Task<JsonObject> PhoneLocalWrite(PhoneLocal.Ask ask, string[] files, Func<Func<string>, string> commit, PhoneLocalSeen seen)
    {
        var store = seen.Store;
        switch (ask.Op)
        {
            case "send":
            case "edit":
            case "again":
            case "compact":
                return PhoneLocalStart(ask, files, commit, store, seen.Own);
            case "stop":
                return PhoneLocalOnWindow(
                    ask.Id,
                    commit,
                    () =>
                    {
                        if (chatJob?.Id == ask.Id)
                            chatJob.Stop.Cancel();
                        return null; // it may have ended a moment ago: that is what was wanted
                    }
                );
            case "rename":
                return PhoneLocalSaved(ask.Id, commit(() => PhoneLocalChange(store, ask.Id, c => c.Title = ChatCore.TitleOf(ask.Text))));
            case "delete":
                return PhoneLocalDelete(ask.Id, commit, store);
            case "set":
                return PhoneLocalSet(ask, commit, seen);
            case "model":
                return PhoneLocalModel(ask, commit, seen);
            default:
                return Task.FromResult(PhoneLocal.No("unknown"));
        }
    }

    static string PhoneLocalChange(ChatStore store, string id, Action<Chat> change)
    {
        if (store.Find(id) == null)
            return "gone";
        return store.Change(id, change) == null ? "full" : null;
    }

    // the desktop draws the change too
    Task<JsonObject> PhoneLocalSaved(string id, string why)
    {
        if (why != null)
            return Task.FromResult(PhoneLocal.No(why));
        LocalOnWindow(() =>
        {
            ChatState();
            if (chatOpen && id.Length > 0)
                ChatRefresh(id);
        });
        return Task.FromResult(PhoneLocal.Yes(id.Length > 0 ? id : null));
    }

    async Task<JsonObject> PhoneLocalOnWindow(string id, Func<Func<string>, string> commit, Func<string> act)
    {
        string why = await OnWindowSoon(() => commit(act) ?? "");
        return why == null ? null
            : why.Length > 0 ? PhoneLocal.No(why)
            : PhoneLocal.Yes(id.Length > 0 ? id : null);
    }

    async Task<JsonObject> PhoneLocalDelete(string id, Func<Func<string>, string> commit, ChatStore store)
    {
        if (store.Find(id) == null)
            return PhoneLocal.No("gone");
        var stopped = await PhoneLocalOnWindow(
            id,
            commit,
            () =>
            {
                if (chatJob?.Id == id)
                    chatJob.Stop.Cancel(); // it writes only into a chat that is still there
                return null;
            }
        );
        if (stopped == null || stopped["why"] != null)
            return stopped;
        string why = commit(() =>
        {
            store.Delete(id);
            return null;
        });
        if (why != null)
            return PhoneLocal.No(why);
        LocalOnWindow(ChatState);
        return PhoneLocal.Yes(id);
    }

    async Task<JsonObject> PhoneLocalSet(PhoneLocal.Ask ask, Func<Func<string>, string> commit, PhoneLocalSeen seen)
    {
        if (ask.Web == true && ChatServices.WebProblem(seen.Own.Read().Web) is string missing)
            return PhoneLocal.No(missing);
        if (ask.Id.Length > 0)
            return await PhoneLocalSaved(
                ask.Id,
                commit(() =>
                    PhoneLocalChange(
                        seen.Store,
                        ask.Id,
                        c =>
                        {
                            c.Settings = ChatCore.WithoutContext(PhoneLocal.For(c, seen.Store.Settings(), null));
                            ask.Choose(c.Settings);
                            c.Settings.Web = ask.Web ?? c.Settings.Web;
                        }
                    )
                )
            );
        // the desktop asks for the web in each chat by itself, so for new chats it is kept only here
        var kept = await PhoneLocalOnWindow(
            "",
            commit,
            () =>
            {
                phoneNewWeb = ask.Web ?? phoneNewWeb;
                return null;
            }
        );
        if (kept == null || kept["why"] != null || !ask.Chooses)
            return kept;
        return await PhoneLocalSaved("", commit(() => PhoneLocalDefaults(seen.Store, ask.Choose)));
    }

    static string PhoneLocalDefaults(ChatStore store, Action<ChatSettings> change)
    {
        var s = store.Settings();
        change(s);
        s.Web = false;
        store.SaveSettings(s);
        return null;
    }

    async Task<JsonObject> PhoneLocalModel(PhoneLocal.Ask ask, Func<Func<string>, string> commit, PhoneLocalSeen seen)
    {
        if (ask.Id.Length > 0 && seen.Store.Find(ask.Id) == null)
            return PhoneLocal.No("gone");
        Task<string> loading = null;
        if (ask.Service.Length > 0)
        {
            var service = seen.Own.Read().Services.FirstOrDefault(s => s.Id == ask.Service);
            if (service == null || !service.Models.Contains(ask.Name))
                return PhoneLocal.No("svcgone");
        }
        else
        {
            var started = await PhoneLocalOnWindow(
                ask.Id,
                commit,
                () =>
                {
                    var entry = Library.Entries.FirstOrDefault(m => m.Id == ask.Name);
                    if (entry == null)
                        return "model";
                    if (engineState == "loading" || engineState == "downloading")
                        return "loading";
                    if (ChatModel()?.Id == entry.Id)
                        return null; // the next question loads it
                    if (chatJob != null)
                        return "busy";
                    if (EngineInUse || EngineHanded)
                        return "inuse"; // a phone does not take the model away from a session
                    var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    loading = done.Task;
                    ModelUse(entry.Id, problem => done.TrySetResult(problem));
                    return null;
                }
            );
            if (started == null || started["why"] != null)
                return started;
        }
        void Choose(ChatSettings s)
        {
            (s.Service, s.Model) = ask.Service.Length > 0 ? (ask.Service, ask.Name) : ("", "");
        }
        string why = commit(() =>
            ask.Id.Length == 0
                ? PhoneLocalDefaults(seen.Store, Choose)
                : PhoneLocalChange(
                    seen.Store,
                    ask.Id,
                    c =>
                    {
                        c.Settings = ChatCore.WithoutContext(PhoneLocal.For(c, seen.Store.Settings(), null));
                        Choose(c.Settings);
                    }
                )
        );
        var saved = await PhoneLocalSaved(ask.Id, why);
        if (loading == null || why != null)
            return saved;
        if (await Task.WhenAny(loading, Task.Delay(LocalModelMs)) != loading)
        {
            saved["loading"] = true; // "list" says when it is over
            return saved;
        }
        return await loading is string failed ? PhoneLocal.No(failed) : saved;
    }

    // A PDF may take longer to read than a phone waits; then nothing is sent and the phone hears why
    async Task<(List<ChatFile> files, string why)> PhoneLocalFiles(string[] paths)
    {
        if (paths.Length == 0)
            return (new List<ChatFile>(), null);
        if (Interlocked.Exchange(ref phoneReading, 1) == 1)
            return (null, "slow");
        var reading = Task.Run(() =>
        {
            try
            {
                var files = PhoneLocal.Files(paths, out string why);
                return (files, why);
            }
            finally
            {
                Volatile.Write(ref phoneReading, 0);
            }
        });
        return await Task.WhenAny(reading, Task.Delay(LocalFilesMs)) == reading ? await reading : (null, "slow");
    }

    async Task<JsonObject> PhoneLocalStart(PhoneLocal.Ask ask, string[] paths, Func<Func<string>, string> commit, ChatStore store, ChatServiceStore services)
    {
        var (files, bad) = await PhoneLocalFiles(paths);
        if (files == null)
            return PhoneLocal.No(bad);
        var chat = ask.Id.Length > 0 ? store.Find(ask.Id) : null;
        if (chat == null && ask.Id.Length > 0)
            return PhoneLocal.No("gone");
        var defaults = store.Settings();
        bool atStart = chat == null && ChatServices.WebAtStart(services.Read().Web);
        var links = ChatPage.Links(ask.Text);
        var question = new ChatMessage
        {
            Role = "user",
            Text = ask.Text,
            Files = files.Count > 0 ? files : null,
            Pages = links.Count > 0 ? links : null, // the phone says so before it sends
        };
        var done = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        // the question is written, or an old answer taken away, only if the phone may still do it at that moment
        (Chat, string) Prepare(ChatStore s, ChatSettings own)
        {
            Chat made = null;
            string problem = null;
            string refused = commit(() =>
            {
                made =
                    ask.Op == "send" ? s.Ask(ask.Id, question, own, ChatNow, out problem)
                    : ask.Op == "compact" ? PhoneLocalLong(s.Find(ask.Id), out problem)
                    : ask.Op == "edit" ? s.Edit(ask.Id, ask.At, ask.Text, own, ChatNow, out problem, question.Pages)
                    : ChatWithoutAnswer(s.Find(ask.Id));
                return made == null ? problem ?? "gone" : null;
            });
            return refused == null ? (made, null) : (null, refused);
        }
        RemoteUi(() =>
            ChatStart(
                ask.Id,
                PhoneLocal.For(chat, defaults, ask.Web ?? (chat == null ? phoneNewWeb ?? atStart : null)),
                Prepare,
                (id, problem) => done.TrySetResult(problem == null ? PhoneLocal.Yes(id) : PhoneLocal.No(problem)),
                compact: ask.Op == "compact"
            )
        );
        return await Task.WhenAny(done.Task, Task.Delay(LocalWindowMs)) == done.Task ? await done.Task : null;
    }

    // null = there is nothing to make shorter
    static Chat PhoneLocalLong(Chat chat, out string problem)
    {
        problem = chat == null ? "gone" : "short";
        return chat != null && ChatCore.CompactTo(chat) >= 0 ? chat : null;
    }
}
