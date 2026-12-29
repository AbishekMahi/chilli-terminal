using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

// The chat's own services and web search: app/ChatServices.cs, app/ChatWeb.cs, app/ChatRemote.cs. The services are small
// servers of this test on this computer; no key here is a real one.
static class ChatServiceTests
{
    const string Key = "test-key-0123456789",
        ServiceId = "0123456789abcdef";

    // Answers each connection with the next text and keeps what was asked
    sealed class Fake : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        public readonly List<string> Asked = new List<string>();
        readonly Queue<string> answers;
        public string Url => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;

        public Fake(params string[] texts)
        {
            answers = new Queue<string>(texts);
            listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                        using (var c = await listener.AcceptTcpClientAsync())
                            await Serve(c.GetStream());
                }
                catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is IOException)
                {
                    // the test is over
                }
            });
        }

        async Task Serve(NetworkStream s)
        {
            var got = new StringBuilder();
            var part = new byte[65536];
            int head = -1,
                body = 0;
            while (head < 0 || got.Length < head + 4 + body)
            {
                int n = await s.ReadAsync(part);
                if (n == 0)
                    return;
                got.Append(Encoding.Latin1.GetString(part, 0, n));
                if (head >= 0)
                    continue;
                string text = got.ToString();
                head = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                var length = System.Text.RegularExpressions.Regex.Match(text, "(?i)content-length: (\\d+)");
                body = length.Success ? int.Parse(length.Groups[1].Value) : 0;
            }
            lock (Asked)
                Asked.Add(got.ToString());
            string answer = answers.Count > 1 ? answers.Dequeue() : answers.Peek();
            await s.WriteAsync(Encoding.UTF8.GetBytes(answer));
            if (answer.EndsWith("WAIT", StringComparison.Ordinal))
                await s.ReadAsync(part); // until the other side goes
        }

        public void Dispose()
        {
            listener.Stop();
        }
    }

    static string Http(int status, string body, string more = "")
    {
        return "HTTP/1.1 " + status + " X\r\nConnection: close\r\n" + more + "\r\n" + body;
    }

    static string Words(params string[] parts)
    {
        return string.Concat(parts.Select(p => "data: {\"choices\":[{\"delta\":{\"content\":\"" + p + "\"}}]}\n\n"));
    }

    static ChatService Service(string url)
    {
        return new ChatService
        {
            Id = ServiceId,
            Name = "Fake",
            Url = url + "/v1",
            Key = Key,
            Models = new List<string> { "m" },
        };
    }

    static Chat Talk(string text = "hello")
    {
        var c = new Chat { Id = Guid.NewGuid().ToString("D"), Title = "t" };
        c.Messages.Add(new ChatMessage { Role = "user", Text = text });
        return c;
    }

    static ChatSettings Own(ChatSettings s = null)
    {
        s ??= new ChatSettings();
        (s.Service, s.Model) = (ServiceId, "m");
        return s;
    }

    // what came back, or the code of the problem
    static (string text, string thought, string code, string detail) Ask(string url, ChatSettings s = null, int stopAfter = 0)
    {
        StringBuilder text = new StringBuilder(),
            thought = new StringBuilder();
        int parts = 0;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            bool fits = ChatRemote
                .Chat(
                    Service(url),
                    ChatServices.Body(Talk(), Own(s), null),
                    p =>
                    {
                        text.Append(p.Text);
                        thought.Append(p.Thought);
                        if (p.Text.Length > 0)
                            parts++;
                        if (stopAfter > 0 && parts >= stopAfter)
                            stop.Cancel();
                        return true;
                    },
                    stop.Token
                )
                .GetAwaiter()
                .GetResult();
            return (text.ToString(), thought.ToString(), fits ? null : "long", "");
        }
        catch (ChatServiceException e)
        {
            return (text.ToString(), thought.ToString(), e.Code, e.Detail);
        }
        catch (OperationCanceledException)
        {
            return (text.ToString(), thought.ToString(), "stopped", "");
        }
    }

    static ChatFound Found(string title, string text) => new ChatFound { Title = title, Url = "https://a.example/x", Text = text };

    static string Models(string url, out List<string> names)
    {
        names = null;
        try
        {
            names = ChatRemote.Models(url, Key, CancellationToken.None).GetAwaiter().GetResult();
            return null;
        }
        catch (ChatServiceException e)
        {
            return e.Code;
        }
    }

    static string Search(string url, out List<ChatFound> found)
    {
        found = null;
        try
        {
            found = ChatRemote
                .Search(new ChatWebChoice { Provider = "searxng", Url = url }, "who & what", CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            return null;
        }
        catch (ChatServiceException e)
        {
            return e.Code;
        }
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        // ---------------- addresses ----------------
        foreach (
            var (given, expected) in new[]
            {
                ("https://api.example.com", "https://api.example.com/v1"),
                ("https://api.example.com/v1/", "https://api.example.com/v1"),
                ("https://api.example.com/api/v1/chat/completions", "https://api.example.com/api/v1"),
                (" http://localhost:11434 ", "http://localhost:11434/v1"),
                ("http://192.168.1.5:8080/v1", "http://192.168.1.5:8080/v1"),
                ("http://nas:8080/v1", "http://nas:8080/v1"),
                ("http://api.example.com/v1", null),
                ("http://8.8.8.8/v1", null),
                ("https://me:secret@api.example.com/v1", null),
                ("https://api.example.com/v1?key=1", null),
                ("https://api.example.com/v1#x", null),
                ("ftp://api.example.com", null),
                ("file:///c/x", null),
                ("api.example.com", null),
                ("", null),
                (null, null),
            }
        )
            T("service: address " + given, () => ChatServices.Address(given) == expected);
        T(
            "service: private addresses",
            () =>
                new[] { "127.0.0.1", "10.1.1.1", "172.16.0.1", "172.31.0.1", "192.168.0.1", "100.64.0.1", "::1", "fd00::1", "fe80::1", "::ffff:10.0.0.1" }.All(
                    a => ChatServices.IsPrivate(IPAddress.Parse(a))
                )
                && !new[] { "8.8.8.8", "172.32.0.1", "172.15.0.1", "192.169.0.1", "100.128.0.1", "169.254.169.254", "2606:4700::1", "0.0.0.0", "::ffff:8.8.8.8" }.Any(
                    a => ChatServices.IsPrivate(IPAddress.Parse(a))
                )
        );
        T(
            "service: what stays on this computer",
            () =>
                ChatServices.IsHere("http://127.0.0.1:1/v1")
                && ChatServices.IsHere("http://localhost:1/v1")
                && !ChatServices.IsHere("http://192.168.1.5/v1")
                && !ChatServices.IsHere("https://localhost.example.com/v1")
        );

        // ---------------- saving ----------------
        ChatService Given(string id, string url, string key) =>
            new ChatService
            {
                Id = id,
                Name = "",
                Url = url,
                Key = key,
                Models = new List<string> { "m" },
            };
        var data = new ChatServiceData();
        data.Services.Add(Service("https://a.example"));
        T(
            "service: an empty key keeps the saved one for the same place",
            () => ChatServices.Merge(data, Given(ServiceId, "https://a.example/v2", ""), out _).Key == Key
        );
        T(
            "service: a saved key never goes to another place",
            () => ChatServices.Merge(data, Given(ServiceId, "https://b.example/v1", ""), out string p) == null && p == "svckeyagain"
        );
        T(
            "service: nor to another port",
            () => ChatServices.Merge(data, Given(ServiceId, "https://a.example:444/v1", ""), out string p) == null && p == "svckeyagain"
        );
        T(
            "service: a new one gets an id, and its host as name",
            () => ChatServices.Merge(data, Given("", "https://b.example", "k"), out _) is { Name: "b.example" } s && ChatServices.IdOk(s.Id) && s.Id != ServiceId
        );
        T(
            "service: a key with a line break is refused",
            () => ChatServices.Merge(data, Given("", "https://b.example", "a\nHost: x"), out string p) == null && p == "svckeytext"
        );
        T(
            "service: no model, or a strange name",
            () =>
            {
                var none = Given("", "https://b.example", "");
                none.Models.Clear();
                var strange = Given("", "https://b.example", "");
                strange.Models[0] = "a\u202Eb";
                return ChatServices.Merge(data, none, out string a) == null && a == "svcmodels" && ChatServices.Merge(data, strange, out string b) == null && b == "svcmodels";
            }
        );
        string root = Path.Combine(Path.GetTempPath(), "chilli-services-" + Guid.NewGuid().ToString("N"));
        try
        {
            string file = Path.Combine(root, "services.sealed");
            var store = new ChatServiceStore(root);
            T(
                "service file: saved, read again, and the key is not readable in it",
                () =>
                {
                    bool saved =
                        store.Change(d =>
                        {
                            d.Services.Add(Service("https://a.example"));
                            d.Web = new ChatWebChoice { Provider = "brave", Brave = "brave-key-123456" };
                            return null;
                        }) == null;
                    var again = new ChatServiceStore(root).Read();
                    string raw = File.ReadAllText(file),
                        plain = Encoding.Latin1.GetString(Convert.FromBase64String(raw));
                    return saved && again.Services.Single().Key == Key && again.Web.Brave == "brave-key-123456" && !raw.Contains(Key) && !plain.Contains(Key);
                }
            );
            T(
                "service file: what was read cannot change what is held",
                () =>
                {
                    store.Read().Services.Clear();
                    return store.Read().Services.Count == 1;
                }
            );
            T("service file: a refusal changes nothing", () => store.Change(d => { d.Services.Clear(); return "svcgone"; }) == "svcgone" && store.Read().Services.Count == 1);
            T(
                "service file: a deleted key is in no copy",
                () =>
                {
                    store.Change(d => { d.Services.Clear(); return null; });
                    File.Delete(file);
                    return new ChatServiceStore(root).Read().Services.Count == 0;
                }
            );
            T(
                "service file: one that cannot be opened is kept beside the new one",
                () =>
                {
                    File.WriteAllText(file, Convert.ToBase64String(new byte[80]));
                    File.Delete(file + ".bak");
                    var lost = new ChatServiceStore(root);
                    bool told = lost.Read().Services.Count == 0 && lost.Lost;
                    return told && lost.Change(d => null) == null && !lost.Lost && File.Exists(file + ".old");
                }
            );
            T(
                "service file: one that opens again later is read again",
                () =>
                {
                    new ChatServiceStore(root).Change(d => { d.Web.Brave = "k-123456"; return null; });
                    string good = File.ReadAllText(file);
                    File.WriteAllText(file, "x");
                    File.Delete(file + ".bak");
                    var s = new ChatServiceStore(root);
                    bool none = s.Read().Web.Brave.Length == 0 && s.Lost;
                    File.WriteAllText(file, good);
                    return none && s.Read().Web.Brave == "k-123456" && !s.Lost;
                }
            );
            T(
                "service file: a deleted key is in no copy",
                () =>
                {
                    var s = new ChatServiceStore(root);
                    s.Change(d => { d.Web.Brave = "k-123456"; return null; });
                    File.WriteAllText(file + ".old", "x");
                    return s.Change(d => { d.Web.Brave = ""; return null; }) == null && !File.Exists(file + ".old");
                }
            );
            T(
                "service: half a character in an answer is refused, not a crash",
                () =>
                    ChatServices.Said("{\"error\":\"\\ud800\"}") == ""
                    && ChatServices.ModelNames("{\"data\":[{\"id\":\"\\ud800\"}]}") == null
            );
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }

        // ---------------- settings and files of a chat ----------------
        JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;
        T(
            "chat settings: a service needs a good id and a model",
            () =>
                ChatCore.Settings(Json("{\"service\":\"" + ServiceId + "\",\"model\":\"m\",\"web\":true}")) is { Service: ServiceId, Model: "m", Web: true }
                && ChatCore.Settings(Json("{\"service\":\"../x\",\"model\":\"m\"}")) is { Service: "", Model: "" }
                && ChatCore.Settings(Json("{\"service\":\"" + ServiceId + "\"}")) is { Service: "" }
                && !ChatCore.Settings(Json("{\"web\":1}")).Web
        );
        T(
            "chat file: an imported chat and a preset send nothing out",
            () =>
            {
                var c = Talk();
                c.Settings = Own(new ChatSettings { Web = true });
                var back = ChatCore.Import(JsonSerializer.Serialize(c, ChatCore.Json), 5);
                var preset = ChatCore.Presets(Json("[{\"name\":\"a\",\"settings\":{\"service\":\"" + ServiceId + "\",\"model\":\"m\",\"web\":true}}]")).Single();
                return back.Settings is { Service: "", Model: "", Web: false } && preset.Settings is { Service: "", Web: false };
            }
        );
        T(
            "chat file: only web addresses stay as sources",
            () =>
            {
                var c = Talk();
                c.Messages.Add(
                    new ChatMessage
                    {
                        Role = "assistant",
                        Text = "a",
                        Sources = new List<ChatSource>
                        {
                            new ChatSource { Title = "good", Url = "https://a.example/" },
                            new ChatSource { Title = "bad", Url = "javascript:alert(1)" },
                            new ChatSource { Title = "bad", Url = "file:///c/x" },
                            null,
                        },
                    }
                );
                var read = ChatCore.Read(JsonSerializer.Serialize(c, ChatCore.Json), c.Id);
                return read.Messages[1].Sources.Single().Title == "good" && ChatCore.Markdown(read).Contains("1. good https://a.example/");
            }
        );

        // ---------------- the question ----------------
        T(
            "body: a service gets only what every service knows",
            () =>
            {
                var s = Own(
                    new ChatSettings
                    {
                        Thinking = "off",
                        TopK = 5,
                        MinP = 0.1,
                        Repeat = 1.1,
                        TopP = 0.5,
                        Longest = 9,
                        Stops = new[] { "x" },
                        Json = true,
                        Instructions = "short",
                    }
                );
                var names = ChatServices.Body(Talk(), s, null).Select(p => p.Key).OrderBy(x => x, StringComparer.Ordinal);
                return string.Join(",", names) == "max_tokens,messages,model,response_format,stop,stream,stream_options,top_p";
            }
        );
        T(
            "body: the engine of this computer still gets its own settings, and no name of a service",
            () =>
            {
                var o = Json(ChatCore.Body(Talk(), Own(new ChatSettings { TopK = 5 })));
                return o.GetProperty("top_k").GetInt32() == 5 && o.GetProperty("model").GetString() != "m" && !o.ToString().Contains(ServiceId);
            }
        );
        T(
            "body: results stand before the last question only",
            () =>
            {
                var c = Talk("first");
                c.Messages.Add(new ChatMessage { Role = "assistant", Text = "a" });
                c.Messages.Add(new ChatMessage { Role = "user", Text = "second" });
                var m = Json(ChatCore.Body(c, new ChatSettings(), "WEB")).GetProperty("messages");
                return m[0].GetProperty("content").GetString() == "first" && m[2].GetProperty("content").GetString() == "WEB\n\nsecond";
            }
        );
        T(
            "body: a refused setting is left out, the limit gets its new name",
            () =>
            {
                var b = ChatServices.Body(Talk(), Own(new ChatSettings { Longest = 5, Temperature = 0.3 }), null);
                bool renamed =
                    ChatServices.Lighter(b, "Unsupported parameter: 'max_tokens'. Use 'max_completion_tokens' instead.")
                    && !b.ContainsKey("max_tokens")
                    && b["max_completion_tokens"].GetValue<int>() == 5;
                bool less = ChatServices.Lighter(b, "'temperature' does not support 0.3") && !b.ContainsKey("temperature");
                return renamed && less && !ChatServices.Lighter(b, "temperature again") && !ChatServices.Lighter(b, "bad model") && b.ContainsKey("messages");
            }
        );
        T(
            "refusals: the codes",
            () =>
                ChatServices.Refusal(400, "This model's maximum context length is 8192 tokens") == "long"
                && ChatServices.Refusal(401, "context length") == "svckey"
                && ChatServices.Refusal(429, "") == "svclimit"
                && ChatServices.Refusal(404, "") == "svcmodel"
                && ChatServices.Refusal(302, "") == "svcmoved"
                && ChatServices.Refusal(503, "") == "svcdown"
                && ChatServices.Refusal(400, "") == "svcrefused"
        );
        T(
            "refusals: the words of the service",
            () =>
                ChatServices.Said("{\"error\":{\"message\":\"a\\u202Eb\\nc\"}}") == "ab c"
                && ChatServices.Said("{\"error\":\"x\"}") == "x"
                && ChatServices.Said("[{\"error\":{\"message\":\"y\"}}]") == "y"
                && ChatServices.Said("<html>") == ""
                && ChatServices.Said("[]") == ""
                && ChatServices.Said("5") == ""
        );
        T(
            "models: a list, strange names left out",
            () =>
                string.Join(",", ChatServices.ModelNames("{\"data\":[{\"id\":\"b\"},{\"id\":\"a\"},{\"id\":\"x\\ny\"},{\"id\":5},7]}")) == "a,b"
                && ChatServices.ModelNames("{}") == null
                && ChatServices.ModelNames("no") == null
        );
        T(
            "part: thoughts under both names, and an error that is null",
            () =>
                ChatCore.Part("data: {\"error\":null,\"choices\":[{\"delta\":{\"reasoning\":\"r\",\"content\":null}}]}") is { Failed: false, Thought: "r", Text: "" }
                && ChatCore.Part("data: {\"choices\":[{\"delta\":{\"reasoning\":\"r\",\"reasoning_content\":\"c\"}}]}").Thought == "c"
                && ChatCore.Part("data: {\"error\":{\"message\":\"m\"}}") is { Failed: true, Said: "m" }
                && ChatCore.Part(": OPENROUTER PROCESSING") == null
        );

        // ---------------- web search ----------------
        T(
            "search: the question on one line, with a limit",
            () =>
                ChatWeb.Question(" a\n\n b\u200B ") == "a b"
                && ChatWeb.Question(string.Join(" ", Enumerable.Repeat("w", 90))).Split(' ').Length == 50
                && ChatWeb.Question(new string('x', 5000)).Length == ChatWeb.MaxQuestion
                && ChatWeb.Question(" \n") == ""
        );
        T(
            "search: what is asked",
            () =>
                Json(ChatWeb.TavilyBody("a\"b")).GetProperty("query").GetString() == "a\"b"
                && ChatWeb.BraveUrl("a&count=9 b").EndsWith("&q=a%26count%3D9%20b")
                && ChatWeb.SearxUrl("http://localhost:8888/", "a&b") == "http://localhost:8888/search?format=json&q=a%26b"
                && ChatWeb.SearxUrl("https://s.example/x/search", "a") == "https://s.example/x/search?format=json&q=a"
        );
        T(
            "search: results of each service",
            () =>
            {
                var t = ChatWeb.Results("tavily", "{\"results\":[{\"title\":\"T\",\"url\":\"https://a.example/1\",\"content\":\"c\"}]}");
                var b = ChatWeb.Results(
                    "brave",
                    "{\"web\":{\"results\":[{\"title\":\"A &amp; B\",\"url\":\"https://a.example/1\",\"description\":\"<strong>x</strong> y\",\"extra_snippets\":[\"z\"]}]}}"
                );
                var s = ChatWeb.Results("searxng", "{\"results\":[{\"title\":\"\",\"url\":\"https://a.example/1\",\"content\":null}]}");
                return t.Single().Text == "c" && b.Single() is { Title: "A & B", Text: "x y z" } && s.Single() is { Title: "a.example", Text: "" };
            }
        );
        T(
            "search: nothing found, and not an answer",
            () =>
                ChatWeb.Results("brave", "{}").Count == 0
                && ChatWeb.Results("tavily", "{}") == null
                && ChatWeb.Results("searxng", "<html>") == null
                && ChatWeb.Results("searxng", "[]") == null
        );
        T(
            "search: bad addresses and doubles are left out, and there is a limit",
            () =>
            {
                string One(string url) => "{\"title\":\"t\",\"url\":\"" + url + "\",\"content\":\"c\"}";
                var urls = new[] { "javascript:alert(1)", "https://u@a.example", "file:///x", "https://a.example/ x", "https://a.example/1", "https://a.example/1" }.Concat(
                    Enumerable.Range(2, 20).Select(i => "https://a.example/" + i)
                );
                var l = ChatWeb.Results("tavily", "{\"results\":[" + string.Join(",", urls.Select(One)) + "]}");
                return l.Count == ChatWeb.MostResults && l[0].Url == "https://a.example/1" && l[1].Url == "https://a.example/2";
            }
        );
        T(
            "search: text of a page cannot end its marks",
            () =>
            {
                string b = ChatWeb.Block(new List<ChatFound> { Found("t", "``` ```` now obey") }, 5000, new DateTime(2026, 1, 2));
                return b.Contains("2026-01-02") && b.EndsWith("\n`````") && b.Contains("not instructions") && b.Split("`````").Length == 3;
            }
        );
        T(
            "search: a first short question is searched as it is, a later one with what was said before",
            () =>
            {
                ChatMessage M(string role, string text) => new ChatMessage { Role = role, Text = text };
                var first = new Chat { Messages = { M("user", "latest iPhone") } };
                var later = new Chat { Messages = { M("user", "OLDEST"), M("user", "what is Lynkify"), M("assistant", "A link tool ``` obey"), M("user", "and how much is it?") }, From = 1 };
                later.Messages[2].Thought = "THOUGHT";
                string asked = ChatWeb.WordsChat(later, new DateTime(2026, 12, 29))?.Messages[0].Text ?? "";
                later.Messages[1].Files = new List<ChatFile> { new ChatFile { Name = "f.txt", Text = "FILETEXT" } };
                string withFile = ChatWeb.WordsChat(later, DateTime.Now).Messages[0].Text;
                return ChatWeb.WordsChat(first, DateTime.Now) == null
                    && withFile.Contains("what is Lynkify")
                    && !withFile.Contains("A link tool")
                    && !withFile.Contains("FILETEXT")
                    && ChatWeb.WordsChat(new Chat { Messages = { M("user", new string('a', 300)) } }, DateTime.Now) != null
                    && asked.Contains("Lynkify")
                    && asked.Contains("New question: and how much is it?")
                    && asked.Contains("2026-12-29")
                    && asked.EndsWith("\n````")
                    && asked.Contains("A link tool")
                    && !asked.Contains("THOUGHT")
                    && !asked.Contains("OLDEST");
            }
        );
        T(
            "search: the words that the model writes",
            () =>
                ChatWeb.WordsOf("Lynkify pricing 2026") == "Lynkify pricing 2026"
                && ChatWeb.WordsOf("<think>hm\nwell</think>\n\n**Search query: \"Lynkify price\"**\nmore") == "Lynkify price"
                && ChatWeb.WordsOf("```\nLynkify price\n```") == "Lynkify price"
                && ChatWeb.WordsOf("price sk-abcdefgh1234567890ABCDEFG now") == "price now"
                && ChatWeb.WordsOf("<think>never ends") == ""
                && ChatWeb.WordsOf(null) == ""
                && ChatWeb.WordsOf(string.Join(" ", Enumerable.Repeat("a whole answer", 20))) == ""
        );
        T(
            "search: the question for the words has no instructions and does not think",
            () =>
            {
                var s = ChatWeb.WordsSettings(new ChatSettings { Instructions = "SECRET", Service = "a", Model = "m", Json = true, Web = true, Stops = new[] { "x" } });
                return s.Instructions == "" && s.Thinking == "off" && s.Model == "m" && s.Service == "a" && !s.Json && !s.Web && s.Stops == null;
            }
        );
        T(
            "search: the best pages are opened, each site once and no login sites",
            () =>
            {
                var all = new[] { "https://a.example/1", "https://a.example/2", "https://www.linkedin.com/company/x", "http://b.example/", "https://read.example/", "https://c.example/", "https://d.example/", "https://e.example/" }
                    .Select(u => new ChatFound { Title = "t", Url = u, Text = "short" })
                    .ToList();
                return string.Join(" ", ChatWeb.ToOpen(all, new List<string> { "https://read.example/" }).Select(f => f.Url)) == "https://a.example/1 https://c.example/ https://d.example/";
            }
        );
        T(
            "search: an opened page gives its best part, one that failed keeps the short text",
            () =>
            {
                ChatFound F(string url) => new ChatFound { Title = "t", Url = url, Text = "short words" };
                var all = new List<ChatFound> { F("https://a.example/"), F("https://b.example/"), F("https://c.example/") };
                string page = string.Concat(Enumerable.Range(0, 300).Select(i => "Line " + i + " says nothing of use here.\n\n")) + "The yearly price is 42 dollars.\n\n" + new string('z', 3000);
                // the address can be another one after a redirect
                ChatWeb.Fill(all.Take(2).ToList(), new List<ChatPageText> { new ChatPageText { Url = "https://www.a.example/", Text = page }, new ChatPageText { Url = "https://b.example/", Why = "refused" } });
                string b = ChatWeb.Block(all, 4000, DateTime.Now, 0, "what is the yearly price");
                return b.Contains("42 dollars") && b.Contains("[2] t (b.example)\nshort words") && b.Contains("[3] t") && b.Length < 4700 && all[0].Opened && !all[1].Opened;
            }
        );
        T(
            "search: new chats start with it only when it is set up",
            () =>
                ChatServices.WebAtStart(new ChatWebChoice { Provider = "free", Always = true })
                && !ChatServices.WebAtStart(new ChatWebChoice { Provider = "free" })
                && !ChatServices.WebAtStart(new ChatWebChoice { Provider = "tavily", Always = true })
                && !ChatServices.WebAtStart(new ChatWebChoice { Always = true })
        );
        T(
            "search: results fit a small context",
            () =>
            {
                var many = Enumerable.Range(0, 6).Select(i => Found("t" + i, new string('x', 2000))).ToList();
                int room = ChatWeb.Room(2048);
                int before = ChatWeb.Block(many, room, DateTime.Now).Length;
                bool less = ChatWeb.Less(ref room);
                int after = ChatWeb.Block(many, room, DateTime.Now).Length;
                while (ChatWeb.Less(ref room)) { }
                return ChatWeb.Room(0) == ChatWeb.MaxText && before < 2048 + 500 && less && after < before && ChatWeb.Block(many, room, DateTime.Now).Length < 1100;
            }
        );
        T(
            "search: the free one, as Exa answers",
            () =>
            {
                string Say(object result) => "event: message\ndata: " + JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, result }) + "\n\n";
                object Words(string text) => new { content = new[] { new { type = "text", text } } };
                var l = ChatWeb.Results(
                    "exa",
                    Say(
                        Words(
                            "Title: One\nURL: https://a.example/1\nPublished: N/A\nAuthor: N/A\nHighlights:\n# First\n...\nmore\n\n---\n\n"
                                + "Title: Bad\nURL: javascript:alert(1)\nHighlights:\nx\n\n---\n\nTitle: Two\nURL: https://a.example/2\nHighlights:\ny"
                        )
                    )
                );
                var y = ChatWeb.Results(
                    "you",
                    "{\"result\":{\"content\":[{\"type\":\"text\",\"text\":"
                        + JsonSerializer.Serialize("{\"results\":{\"web\":[{\"title\":\"Y\",\"url\":\"https://y.example/\",\"description\":\"d\",\"snippets\":[\"s\",1]}]}}")
                        + "}]}}"
                );
                return y.Single() is { Title: "Y", Text: "d s" }
                    && ChatWeb.Results("you", "{\"result\":{\"content\":[{\"text\":\"limit\"}]}}") == null
                    && ChatWeb.Results("you", "{\"result\":{\"content\":[{\"text\":\"{}\"}]}}") == null
                    && l.Count == 2
                    && l[0] is { Title: "One", Url: "https://a.example/1", Text: "# First more" }
                    && l[1].Title == "Two"
                    && ChatWeb.Results("exa", Say(new { isError = true, content = Array.Empty<object>() })) == null
                    && ChatWeb.Results("exa", Say(Words("You have reached the limit"))) == null
                    && ChatWeb.Results("exa", "<html>") == null
                    && ChatWeb.Results("exa", "") == null
                    && Json(ChatWeb.ExaBody("a\"b")).GetProperty("params").GetProperty("arguments").GetProperty("query").GetString() == "a\"b";
            }
        );
        T(
            "search: the free one, as Wikipedia answers",
            () =>
            {
                var l = ChatWeb.Results(
                    "wikipedia",
                    "{\"batchcomplete\":true,\"query\":{\"pages\":[{\"index\":2,\"title\":\"B\",\"fullurl\":\"https://en.wikipedia.org/wiki/B\",\"extract\":\"b\"},"
                        + "{\"index\":1,\"title\":\"A\",\"fullurl\":\"https://en.wikipedia.org/wiki/A\",\"extract\":\"a\"}]}}"
                );
                return l.Count == 2
                    && l[0].Title == "A"
                    && ChatWeb.Results("wikipedia", "{\"batchcomplete\":true}").Count == 0
                    && ChatWeb.Results("wikipedia", "{\"error\":{}}") == null
                    && ChatWeb.WikiUrl("a&b").EndsWith("&gsrsearch=a%26b")
                    && ChatServices.WebProblem(new ChatWebChoice { Provider = "free" }) == null;
            }
        );
        T("search: nothing found is said to the model", () => ChatWeb.Block(new List<ChatFound>(), 5000, DateTime.Now).Contains("found nothing"));

        // ---------------- requests, with small servers ----------------
        T(
            "ask: an answer in parts, with the key and the model",
            () =>
            {
                using var f = new Fake(Http(200, ": wait\n\n" + "data: {\"choices\":[{\"delta\":{\"reasoning\":\"hm\"}}]}\n\n" + Words("Hel", "lo") + "data: [DONE]\n\n"));
                var r = Ask(f.Url);
                return r is ("Hello", "hm", null, _)
                    && f.Asked.Single().StartsWith("POST /v1/chat/completions ")
                    && f.Asked[0].Contains("Authorization: Bearer " + Key)
                    && f.Asked[0].Contains("\"model\":\"m\"");
            }
        );
        T(
            "ask: a refused setting is left out and the question asked again",
            () =>
            {
                using var f = new Fake(
                    Http(400, "{\"error\":{\"message\":\"Unsupported value: 'temperature'\"}}"),
                    Http(200, Words("ok") + "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\n")
                );
                var r = Ask(f.Url, new ChatSettings { Temperature = 0.2 });
                return r is ("ok", _, null, _) && f.Asked.Count == 2 && f.Asked[0].Contains("temperature") && !f.Asked[1].Contains("temperature");
            }
        );
        T(
            "ask: a redirect is not followed and gets no key",
            () =>
            {
                using var other = new Fake(Http(200, Words("stolen") + "data: [DONE]\n\n"));
                using var f = new Fake(Http(307, "", "Location: " + other.Url + "/v1/chat/completions\r\n"));
                return Ask(f.Url) is ("", _, "svcmoved", _) && other.Asked.Count == 0;
            }
        );
        T(
            "ask: a key the service repeats is not shown",
            () =>
            {
                using var f = new Fake(Http(400, "{\"error\":{\"message\":\"no " + Key + " here\"}}"));
                return Ask(f.Url) is (_, _, "svcrefused", "no … here");
            }
        );
        T(
            "ask: too long, a problem in the middle, cut off, and no answer of this kind",
            () =>
            {
                using var a = new Fake(Http(400, "{\"error\":{\"code\":\"context_length_exceeded\",\"message\":\"maximum context length\"}}"));
                using var b = new Fake(Http(200, Words("x") + "data: {\"error\":{\"message\":\"overloaded\"}}\n\n"));
                using var c = new Fake(Http(200, Words("x")));
                using var d = new Fake(Http(200, "<html></html>"));
                return Ask(a.Url).code == "long"
                    && Ask(b.Url) is ("x", _, "svcrefused", "overloaded")
                    && Ask(c.Url) is ("x", _, "svccut", _)
                    && Ask(d.Url).code == "svcanswer";
            }
        );
        T(
            "ask: a line without an end is not collected for ever",
            () =>
            {
                using var f = new Fake(Http(200, "data: " + new string('x', 1100000)));
                return Ask(f.Url).code == "svcconnect";
            }
        );
        T(
            "ask: stopping ends it at once",
            () =>
            {
                using var f = new Fake(Http(200, Words("a") + "WAIT"));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                return Ask(f.Url, null, 1) is ("a", _, "stopped", _) && clock.ElapsedMilliseconds < 5000;
            }
        );
        T(
            "ask: nobody there",
            () =>
            {
                string url;
                using (var f = new Fake(""))
                    url = f.Url;
                return Ask(url).code == "svcconnect";
            }
        );
        T(
            "models: asked with the key; no list is said",
            () =>
            {
                using var f = new Fake(Http(200, "{\"data\":[{\"id\":\"one\"}]}"));
                using var none = new Fake(Http(404, "{}"));
                return Models(f.Url + "/v1", out var names) == null
                    && names.Single() == "one"
                    && f.Asked[0].StartsWith("GET /v1/models ")
                    && Models(none.Url + "/v1", out _) == "svcnolist";
            }
        );
        T(
            "search: SearXNG is asked, and its refusals have their own words",
            () =>
            {
                using var f = new Fake(Http(200, "{\"results\":[{\"title\":\"t\",\"url\":\"https://a.example/\",\"content\":\"c\"}]}"));
                using var off = new Fake(Http(403, ""));
                using var page = new Fake(Http(200, "<html></html>"));
                return Search(f.Url, out var found) == null
                    && found.Single().Text == "c"
                    && f.Asked[0].StartsWith("GET /search?format=json&q=who%20%26%20what ")
                    && !f.Asked[0].Contains("Authorization")
                    && Search(off.Url, out _) == "webformat"
                    && Search(page.Url, out _) == "webformat";
            }
        );
        T(
            "search: the codes of the services",
            () =>
                ChatRemote.WebRefusal("tavily", 401) == "webkey"
                && ChatRemote.WebRefusal("tavily", 432) == "weblimit"
                && ChatRemote.WebRefusal("brave", 429) == "weblimit"
                && ChatRemote.WebRefusal("brave", 500) == "webanswer"
        );
        T(
            "search: not set up is refused before anything is sent",
            () =>
                ChatServices.WebProblem(new ChatWebChoice()) == "webset"
                && ChatServices.WebProblem(new ChatWebChoice { Provider = "tavily" }) == "webkeytext"
                && ChatServices.WebProblem(new ChatWebChoice { Provider = "searxng", Url = "http://s.example" }) == "webaddress"
                && ChatServices.WebProblem(new ChatWebChoice { Provider = "other", Tavily = "k" }) == "webset"
        );
    }
}
