using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

// The chats with local models on a phone: app\PhoneLocal.cs by itself, then the real server with real chat files and a pretend window
static partial class PhoneServerTests
{
    sealed class ChatWindow : RemoteServer.IHost
    {
        public ChatStore Store;
        public string Folder;
        public int Reads,
            Writes;
        public Action BeforeCommit = () => { },
            AfterRead = () => { };
        public bool Hangs;
        public ChatSettings Used;

        public Task<string> ListJson() => Task.FromResult("[]");

        public Task<string> ScreenJson(int id, bool lite) => Task.FromResult("null");

        public Task<string> ChatJson(int id, string have) => Task.FromResult("null");

        public string SaveFile(string name, byte[] data)
        {
            string path = Path.Combine(Folder, "0123abcd-" + name);
            File.WriteAllBytes(path, data);
            return path;
        }

        public Task<bool> Halt(int id) => Task.FromResult(false);

        public Task<string> Picture(int id, string key) => Task.FromResult<string>(null);

        public Task<string> Answer(int id, string hash, int n, string text, int ms, string[] files) => Task.FromResult("changed");

        public void Changed() { }

        public void Paired(string name) { }

        public void Stopped(RemoteServer s, string why) { }

        public Task<JsonObject> LocalRead(PhoneLocal.Ask ask)
        {
            Reads++;
            if (Hangs)
                return new TaskCompletionSource<JsonObject>().Task;
            var chat = ask.Op == "list" ? null : Store.Find(ask.Id);
            var o =
                ask.Op == "list" ? PhoneLocal.List(Store.List(), null, new ModelEntry[0], null, false, new ChatServiceData())
                : chat == null ? PhoneLocal.No("gone")
                : PhoneLocal.Open(chat, new PhoneLocal.Look(), null, ask.Have, ask.Before);
            AfterRead();
            return Task.FromResult(o);
        }

        public Task<JsonObject> LocalWrite(PhoneLocal.Ask ask, string[] paths, Func<Func<string>, string> commit)
        {
            Writes++;
            var files = PhoneLocal.Files(paths, out string bad);
            if (files == null)
                return Task.FromResult(PhoneLocal.No(bad));
            BeforeCommit();
            Chat made = null;
            string why = commit(() =>
            {
                if (ask.Op != "send")
                    return Store.Change(ask.Id, c => c.Title = ask.Text) == null ? "gone" : null;
                var question = new ChatMessage
                {
                    Role = "user",
                    Text = ask.Text,
                    Files = files,
                };
                Used = PhoneLocal.For(null, new ChatSettings { Context = 4096, Instructions = "secret words" }, ask.Web);
                made = Store.Ask(ask.Id, question, ChatCore.WithoutContext(PhoneLocal.Copy(Used)), 5, out string problem);
                return problem;
            });
            return Task.FromResult(why == null ? PhoneLocal.Yes(made?.Id ?? ask.Id) : PhoneLocal.No(why));
        }
    }

    const string SomeChat = "11111111-2222-3333-4444-555555555555";

    static PhoneLocal.Ask Asked(object o)
    {
        return PhoneLocal.Read(JsonSerializer.SerializeToElement(o));
    }

    static Chat Long(int messages, string text = "t")
    {
        var c = new Chat { Id = SomeChat, Title = "A title" };
        for (int i = 0; i < messages; i++)
            c.Messages.Add(new ChatMessage { Role = i % 2 == 0 ? "user" : "assistant", Text = text + i });
        return c;
    }

    public static void RunLocal(Action<string, Func<bool>> T0)
    {
        void T(string n, Func<bool> f) => T0("phone chats: " + n, f);
        LocalRules(T);
        string dir = Path.Combine(Path.GetTempPath(), "chilli-phone-local-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        RemoteStore.PathOverride = Path.Combine(dir, "devices.dat");
        PhonePcKey.PathOverride = Path.Combine(dir, "key.dat");
        RemoteServer.AuditPathOverride = Path.Combine(dir, "audit.log");
        port = FreePort();
        var win = new ChatWindow { Folder = dir, Store = new ChatStore(Path.Combine(dir, "chats")) };
        var srv = new RemoteServer(win, port, false, 60);
        try
        {
            LocalServer(T, win, srv);
        }
        finally
        {
            srv.Stop("test over");
            RemoteStore.PathOverride = PhonePcKey.PathOverride = RemoteServer.AuditPathOverride = null;
            try
            {
                Directory.Delete(dir, true);
            }
            catch { }
        }
    }

    static void LocalRules(Action<string, Func<bool>> T)
    {
        string Refused(object o, bool on = true, bool can = true)
        {
            long last = 0;
            return PhoneLocal.Refusal(Asked(o), on, can, ref last);
        }
        T("switched off: nothing", () => Refused(new { op = "list", n = 1 }, on: false) == "off" && Refused(new { op = "send", n = 1, id = "", text = "x" }, on: false) == "off");
        T(
            "a phone that may only look changes nothing",
            () =>
                new[] { "send", "edit", "again", "compact", "stop", "rename", "delete", "set", "model" }.All(op =>
                    Refused(new { op, n = 1, id = SomeChat, text = "x", web = true, name = "m" }, can: false) == "not_allowed"
                )
                && Refused(new { op = "list", n = 1 }, can: false) == null
        );
        T(
            "unknown words and wrong ids are refused",
            () =>
                Refused(new { op = "export", n = 1, id = SomeChat }) == "unknown"
                && Refused(new { n = 1 }) == "unknown"
                && Refused(new[] { 1 }) == "unknown"
                && new[] { "full", "live", "edit", "again", "compact", "stop", "rename", "delete" }.All(op => Refused(new { op, n = 1, id = "", text = "x" }) == "gone")
                && Refused(new { op = "open", n = 1, id = "../settings" }) == "gone"
                && Refused(new { op = "send", n = 1, text = "no id at all" }) == "gone"
                && Refused(new { op = "send", n = 1, id = 7, text = "x" }) == "gone"
        );
        T(
            "unknown values are refused",
            () =>
                Refused(new { op = "set", n = 1, id = "" }) == "unknown"
                && Refused(new { op = "set", n = 1, id = "", thinking = "much" }) == "unknown"
                && Refused(new { op = "set", n = 1, id = "", web = "yes" }) == "unknown"
                && Refused(new { op = "set", n = 1, id = "", thinking = "short" }) == null
                && Refused(new { op = "model", n = 1, id = "", service = "", name = "" }) == "model"
                && Refused(new { op = "model", n = 1, id = "", service = "x y", name = "m" }) == "model"
        );
        T(
            "answer length and creativity: only what a chat can have",
            () =>
            {
                string Set(string more) => PhoneLocal.Read(JsonDocument.Parse("{\"op\":\"set\",\"n\":1,\"id\":\"\"," + more + "}").RootElement).Bad;
                var s = new ChatSettings { Thinking = "on", Longest = 512, Temperature = 0.7 };
                Asked(new { op = "set", id = "", longest = 2048 }).Choose(s);
                bool one = s.Longest == 2048 && s.Temperature == 0.7 && s.Thinking == "on";
                Asked(new { op = "set", id = "", temperature = (double?)null }).Choose(s);
                return one
                    && s.Temperature == null
                    && s.Longest == 2048
                    && new[] { "\"longest\":0", "\"longest\":8192", "\"temperature\":null", "\"temperature\":0.2", "\"temperature\":2" }.All(x => Set(x) == null)
                    && new[]
                    {
                        "\"longest\":-1",
                        "\"longest\":1.5",
                        "\"longest\":\"8\"",
                        "\"longest\":null",
                        "\"longest\":99999999",
                        "\"temperature\":2.1",
                        "\"temperature\":-0.1",
                        "\"temperature\":1e999",
                        "\"temperature\":\"hot\"",
                    }.All(x => Set(x) == "unknown")
                    && Asked(new { op = "send", id = "", text = "x", longest = -5 }) is { Bad: null, Chooses: false };
            }
        );
        T(
            "how full the context is, and what is chosen",
            () =>
            {
                var c = Long(6);
                c.Messages[1].Used = 900;
                c.Messages[3].Used = 1200;
                var look = new PhoneLocal.Look { Context = 8192, Settings = new ChatSettings { Longest = 512, Temperature = 0.2 } };
                JsonObject Open() => PhoneLocal.Open(c, look, null, "", -1);
                var o = Open();
                c.From = 4;
                var later = Open();
                look.Settings.Service = "s1";
                return (int)o["used"] == 1200
                    && (int)o["context"] == 8192
                    && (int)o["longest"] == 512
                    && (double)o["temperature"] == 0.2
                    && (int)later["used"] == 0
                    && (int)Open()["context"] == 0;
            }
        );
        T(
            "compact: offered only when it helps, and the summary goes along, not too long",
            () =>
            {
                var c = Long(4);
                JsonObject Open() => PhoneLocal.Open(c, new PhoneLocal.Look(), null, "", -1);
                bool can = (bool)Open()["compact"] && Open()["summary"] == null;
                string before = (string)Open()["ver"];
                c.From = 2;
                c.Summary = new string('s', ChatCore.MaxSummary + 50);
                var o = Open();
                return can && !(bool)o["compact"] && ((string)o["summary"]).Length == ChatCore.MaxSummary && (string)o["ver"] != before && !(bool)PhoneLocal.Open(Long(2), new PhoneLocal.Look(), null, "", -1)["compact"];
            }
        );
        T(
            "while a chat is made shorter, its last answer stays",
            () =>
            {
                var o = PhoneLocal.Open(Long(4), new PhoneLocal.Look(), new PhoneLocal.Live { Compact = true, Read = -7 }, "", -1);
                return o["items"].AsArray().Count == 4 && (int)o["total"] == 4 && (bool)o["live"]["compact"];
            }
        );
        T(
            "too long, or empty",
            () =>
                Refused(new { op = "send", n = 1, id = "", text = new string('x', ChatCore.MaxMessage + 1) }) == "message"
                && Refused(new { op = "send", n = 1, id = "", text = " \n" }) == "message"
                && Refused(new { op = "rename", n = 1, id = SomeChat, text = "" }) == "message"
                && Refused(new { op = "send", n = 1, id = "", text = "", files = new[] { "k" } }) == null
        );
        T(
            "a number counts once, and only for changes",
            () =>
            {
                long last = 0;
                string Try(string op, long n) => PhoneLocal.Refusal(Asked(new { op, n, id = SomeChat, text = "x" }), true, true, ref last);
                return Try("send", 5) == null
                    && Try("send", 5) == "late"
                    && Try("send", 4) == "late"
                    && Try("open", 1) == null
                    && Try("open", 9) == null
                    && Try("send", 6) == null
                    && Try("send", 0) == "late";
            }
        );
        T(
            "thirty messages at a time",
            () =>
            {
                var c = Long(75);
                (int first, int count, int at) Of(int before)
                {
                    var o = PhoneLocal.Open(c, new PhoneLocal.Look(), null, "", before);
                    var items = o["items"].AsArray();
                    return ((int)o["first"], items.Count, items.Count == 0 ? -1 : (int)items[0]["at"]);
                }
                return Of(-1) == (45, 30, 45) && Of(45) == (15, 30, 15) && Of(15) == (0, 15, 0) && Of(0) == (0, 0, -1) && Of(9999) == (45, 30, 45);
            }
        );
        T(
            "a long text is shortened, never inside a character, and comes whole when asked for",
            () =>
            {
                var c = Long(1);
                c.Messages[0].Text = new string('a', PhoneLocal.MaxText - 1) + "\U0001F336 end";
                c.Messages.Add(new ChatMessage { Role = "assistant", Text = "b", Thought = new string('t', PhoneLocal.MaxThought + 5) });
                var items = PhoneLocal.Open(c, new PhoneLocal.Look(), null, "", -1)["items"].AsArray();
                return ((string)items[0]["text"]).Length == PhoneLocal.MaxText - 1
                    && (bool)items[0]["cut"]
                    && !(bool)items[1]["cut"]
                    && ((string)items[1]["thought"]).Length == PhoneLocal.MaxThought
                    && (string)PhoneLocal.Full(c, 0)["text"] == c.Messages[0].Text
                    && (string)PhoneLocal.Full(c, 2)["why"] == "gone"
                    && (string)PhoneLocal.Full(c, -1)["why"] == "gone";
            }
        );
        T(
            "the same version is not sent again, a change is",
            () =>
            {
                var c = Long(4);
                string Ver(PhoneLocal.Live live = null) => (string)PhoneLocal.Open(c, new PhoneLocal.Look(), live, "", -1)["ver"];
                string v = Ver();
                bool same = (bool?)PhoneLocal.Open(c, new PhoneLocal.Look(), null, v, -1)["same"] == true;
                string live = Ver(new PhoneLocal.Live { Run = 1 }),
                    next = Ver(new PhoneLocal.Live { Run = 2 });
                c.Messages[3].Text += "!";
                return same && Ver() != v && live != v && next != live;
            }
        );
        T(
            "while an answer is written, the half one of the file is left out",
            () =>
            {
                var o = PhoneLocal.Open(Long(4), new PhoneLocal.Look(), new PhoneLocal.Live { Text = "now" }, "", -1);
                return o["items"].AsArray().Count == 3 && (int)o["total"] == 3 && (string)o["live"]["text"] == "now";
            }
        );
        T(
            "an answer that failed says why, also when nothing else changed",
            () =>
            {
                var bad = new PhoneLocal.Look { Error = "engine" };
                var o = PhoneLocal.Open(Long(1), bad, null, "", -1);
                var same = PhoneLocal.Open(Long(1), bad, null, (string)o["ver"], -1);
                var well = PhoneLocal.Open(Long(1), new PhoneLocal.Look(), null, (string)o["ver"], -1);
                return (string)o["error"] == "engine" && (bool)same["same"] && (string)same["error"] == "engine" && well["same"] == null && well["error"] == null && well.ContainsKey("error");
            }
        );
        T(
            "the same version still carries the answer that is written",
            () =>
            {
                var live = new PhoneLocal.Live { Text = "Hel", Run = 3 };
                string ver = (string)PhoneLocal.Open(Long(1), new PhoneLocal.Look(), live, "", -1)["ver"];
                live.Text = "Hello";
                var same = PhoneLocal.Open(Long(1), new PhoneLocal.Look(), live, ver, -1);
                return (bool)same["same"] && (string)same["live"]["text"] == "Hello";
            }
        );
        T(
            "a new chat shows what it would begin with",
            () =>
            {
                var o = PhoneLocal.Open(new Chat { Title = "New chat" }, new PhoneLocal.Look { Settings = new ChatSettings { Web = true }, LocalModel = "a" }, null, "", -1);
                return PhoneLocal.Read(JsonSerializer.SerializeToElement(new { op = "open", id = "" })).Bad == null
                    && (string)o["id"] == ""
                    && (bool)o["web"]
                    && o["items"].AsArray().Count == 0
                    && (string)o["model"]["name"] == "a"
                    && (string)o["model"]["service"] == "";
            }
        );
        T(
            "only the new part of an answer",
            () =>
            {
                var live = new PhoneLocal.Live
                {
                    Text = "Hello there",
                    Thought = "Hm",
                    Read = 40,
                };
                var o = PhoneLocal.More(live, 5, 2);
                return (string)o["text"] == " there"
                    && (string)o["thought"] == ""
                    && (int)o["read"] == 40
                    && PhoneLocal.More(live, 12, 0) == null
                    && PhoneLocal.More(live, 0, 3) == null
                    && PhoneLocal.More(null, 0, 0) == null
                    && Asked(new { op = "live", id = SomeChat, n = 1, text = -4, thought = 2 }) is { HasText: 0, HasThought: 2 };
            }
        );
        T(
            "no key, no address and no instructions",
            () =>
            {
                var own = new ChatServiceData();
                own.Services.Add(
                    new ChatService
                    {
                        Id = "s1",
                        Name = "Mine",
                        Url = "https://hidden.example/v1",
                        Key = "sk-hidden",
                        Models = { "m" },
                    }
                );
                own.Web = new ChatWebChoice { Provider = "tavily", Tavily = "tvly-hidden" };
                string list = PhoneLocal
                    .List(new ChatStore.ChatRow[0], "", new[] { new ModelEntry { Id = "a", Label = "A", Path = "/hidden/a.gguf" } }, "a", false, own)
                    .ToJsonString();
                var look = new PhoneLocal.Look { Settings = new ChatSettings { Instructions = "hidden words" } };
                var open = PhoneLocal.Open(Long(1), look, null, "", -1);
                return !list.Contains("hidden") && list.Contains("Mine") && list.Contains("\"now\":true") && !open.ToJsonString().Contains("hidden") && (bool)open["instructions"];
            }
        );
        T(
            "the settings of a chat go with its question, and the original stays",
            () =>
            {
                var chat = Long(1);
                chat.Settings = new ChatSettings { Instructions = "Be kind", Web = true };
                var s = PhoneLocal.For(chat, new ChatSettings { Context = 8192 }, null);
                var off = PhoneLocal.For(chat, new ChatSettings(), false);
                return s.Instructions == "Be kind" && s.Web && s.Context == 8192 && !off.Web && chat.Settings.Web && chat.Settings.Context == 0;
            }
        );
        T(
            "files become text, or a reason",
            () =>
            {
                string dir = Path.Combine(Path.GetTempPath(), "chilli-pl-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(dir);
                try
                {
                    string Put(string name, byte[] data)
                    {
                        File.WriteAllBytes(Path.Combine(dir, name), data);
                        return Path.Combine(dir, name);
                    }
                    string good = Put("0123abcd-notes.txt", Encoding.UTF8.GetBytes("one\r\ntwo"));
                    string Why(params string[] paths) => PhoneLocal.Files(paths, out string why) == null ? why : "read";
                    var got = PhoneLocal.Files(new[] { good }, out string fine);
                    string big = Put("c.txt", Encoding.ASCII.GetBytes(new string('x', ChatCore.MaxFileText + 1)));
                    return got.Count == 1
                        && fine == null
                        && got[0].Name == "notes.txt"
                        && got[0].Text == "one\ntwo"
                        && Why(good, Put("a.png", new byte[] { 1, 0, 2 })) == "nottext"
                        && Why(Put("old.doc", new byte[] { 0xd0, 0xcf, 0x11, 0xe0, 0, 0 })) == "olddoc"
                        && Why(Put("d.docx", Encoding.ASCII.GetBytes("PK\u0003\u0004 not really"))) == "broken"
                        && Why(Put("e.txt", Encoding.ASCII.GetBytes(" \n "))) == "notext"
                        && Why(Put("f.txt", new byte[PhoneFiles.MaxBytes + 1])) == "large"
                        && PhoneLocal.Files(new[] { big }, out _)[0].Text.Length <= ChatCore.MaxFileText
                        && Why(big, good) == "files"
                        && Why(Path.Combine(dir, "missing.txt")) == "files"
                        && PhoneLocal.Files(new string[0], out _).Count == 0;
                }
                finally
                {
                    Directory.Delete(dir, true);
                }
            }
        );
    }

    static void LocalServer(Action<string, Func<bool>> T, ChatWindow win, RemoteServer srv)
    {
        var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string id = Pair(srv, k);
        long number = 0;
        JsonElement Ask(Phone p, Dictionary<string, object> o)
        {
            o["t"] = "local";
            if (!o.ContainsKey("n"))
                o["n"] = ++number;
            p.Send(o);
            return p.Get(8000);
        }
        string Why(JsonElement e) =>
            e.ValueKind != JsonValueKind.Object || e.GetProperty("t").GetString() != "local" ? "closed"
            : e.GetProperty("ok").GetBoolean() ? "ok"
            : e.GetProperty("why").GetString();
        JsonElement Send(Phone p, string text, params string[] files) =>
            Ask(p, new Dictionary<string, object> { ["op"] = "send", ["id"] = "", ["text"] = text, ["files"] = files });
        JsonElement List(Phone p) => Ask(p, new Dictionary<string, object> { ["op"] = "list" });
        T(
            "server: off at the start, and nothing reaches the window",
            () =>
            {
                srv.SetAnswering(id, true);
                using var p = new Phone();
                bool off = p.Login(k, id) && Why(List(p)) == "off" && Why(Send(p, "x")) == "off";
                srv.SetAnswering(id, false);
                return off && !srv.LocalsOn && win.Reads + win.Writes == 0;
            }
        );
        T(
            "server: a phone that may only look reads, but does not write",
            () =>
            {
                srv.SetLocals(true);
                using var p = new Phone();
                if (!p.Login(k, id))
                    return false;
                var list = List(p);
                return Why(list) == "ok" && !list.GetProperty("can").GetBoolean() && list.GetProperty("on").GetBoolean() && Why(Send(p, "x")) == "not_allowed" && win.Writes == 0;
            }
        );
        T(
            "server: a question with a file arrives once, with the settings of the desktop",
            () =>
            {
                srv.SetAnswering(id, true);
                using var p = new Phone();
                if (!p.Login(k, id))
                    return false;
                var data = Encoding.UTF8.GetBytes("inside");
                p.Send(
                    new
                    {
                        t = "file",
                        name = "a.txt",
                        size = data.Length,
                    }
                );
                p.Get();
                p.Send(new { t = "part", d = Convert.ToBase64String(data) });
                string key = p.Get().GetProperty("key").GetString();
                var sent = Send(p, "What is in it?", key);
                string chat = sent.GetProperty("id").GetString();
                var again = Ask(p, new Dictionary<string, object> { ["op"] = "send", ["id"] = "", ["text"] = "What is in it?", ["n"] = number });
                var open = Ask(p, new Dictionary<string, object> { ["op"] = "open", ["id"] = chat });
                var saved = win.Store.Find(chat);
                return Why(sent) == "ok"
                    && sent.GetProperty("n").GetInt64() == number - 1
                    && Why(again) == "late"
                    && win.Store.List().Count == 1
                    && saved.Messages[0].Files[0].Name == "a.txt"
                    && saved.Messages[0].Files[0].Text == "inside"
                    && saved.Settings.Instructions == "secret words"
                    && saved.Settings.Context == 0
                    && win.Used.Context == 4096
                    && open.GetProperty("items")[0].GetProperty("text").GetString() == "What is in it?"
                    && !open.GetRawText().Contains("inside");
            }
        );
        T(
            "server: a file of nobody, or one that is not text, sends nothing",
            () =>
            {
                using var p = new Phone();
                if (!p.Login(k, id))
                    return false;
                int before = win.Store.List().Count;
                bool foreign = Why(Send(p, "x", "abcdef")) == "files";
                p.Send(
                    new
                    {
                        t = "file",
                        name = "a.png",
                        size = 3,
                    }
                );
                p.Get();
                p.Send(new { t = "part", d = Convert.ToBase64String(new byte[] { 1, 0, 2 }) });
                string key = p.Get().GetProperty("key").GetString();
                return foreign && Why(Send(p, "x", key)) == "nottext" && win.Store.List().Count == before;
            }
        );
        T(
            "server: a right or the switch taken away in the last moment stops the change",
            () =>
            {
                int before = win.Store.List().Count;
                string Try(Action change)
                {
                    srv.SetAnswering(id, true);
                    srv.SetLocals(true);
                    win.BeforeCommit = change;
                    using var p = new Phone();
                    try
                    {
                        return p.Login(k, id) ? Why(Send(p, "x")) : "login";
                    }
                    finally
                    {
                        win.BeforeCommit = () => { };
                    }
                }
                bool right = Try(() => srv.SetAnswering(id, false)) == "not_allowed",
                    off = Try(() => srv.SetLocals(false)) == "off";
                srv.LocalMs = 100;
                bool late = Try(() => Thread.Sleep(300)) == "late";
                srv.LocalMs = 5000;
                return right && off && late && win.Store.List().Count == before;
            }
        );
        T(
            "server: switched off while a chat is read: nothing of it leaves",
            () =>
            {
                srv.SetLocals(true);
                win.AfterRead = () => srv.SetLocals(false);
                using var p = new Phone();
                var got = p.Login(k, id) ? List(p) : default;
                win.AfterRead = () => { };
                srv.SetLocals(true);
                return Why(got) == "off" && !got.TryGetProperty("chats", out _);
            }
        );
        T(
            "server: a window that does not answer is not waited for",
            () =>
            {
                win.Hangs = true;
                srv.LocalWaitMs = 200;
                using var p = new Phone();
                string why = p.Login(k, id) ? Why(List(p)) : "login";
                win.Hangs = false;
                srv.LocalWaitMs = 7000;
                return why == "unsure" && Why(List(p)) == "ok";
            }
        );
        T(
            "server: the log has no words of a chat",
            () =>
            {
                string log = File.ReadAllText(RemoteServer.AuditPath);
                return log.Contains("chat send: done") && log.Contains("looks at the chats") && !log.Contains("What is in it") && !log.Contains("a.txt");
            }
        );
        T(
            "server: Lock now on one page of a phone also ends what its other page has begun",
            () =>
            {
                srv.SetAnswering(id, true);
                int before = win.Store.List().Count;
                using var p = new Phone();
                using var q = new Phone();
                if (!p.Login(k, id) || !q.Login(k, id))
                    return false;
                win.BeforeCommit = () =>
                {
                    q.Send(new { t = "lock" });
                    Thread.Sleep(500);
                };
                string why = Why(Send(p, "x"));
                win.BeforeCommit = () => { };
                return why != "" && win.Store.List().Count == before;
            }
        );
        T(
            "server: a removed phone changes nothing",
            () =>
            {
                srv.SetAnswering(id, true);
                int before = win.Store.List().Count;
                win.BeforeCommit = () => RemoteServer.Remove(id, srv);
                using var p = new Phone();
                string why = p.Login(k, id) ? Why(Send(p, "x")) : "login";
                win.BeforeCommit = () => { };
                using var q = new Phone();
                return why == "closed" && win.Store.List().Count == before && !q.Login(k, id);
            }
        );
        T(
            "server: Stop ends it",
            () =>
            {
                srv.SetLocals(true);
                srv.Stop("test");
                bool gone = !srv.LocalsOn;
                srv.SetLocals(true);
                return gone && !srv.LocalsOn && srv.CommitLocal(id, 0, Environment.TickCount64, () => null) == "not_allowed";
            }
        );
    }
}
