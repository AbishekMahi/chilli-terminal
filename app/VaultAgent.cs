using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

// What an agent may do with project keys (chilli-cli keys): the checks of one request, without window code.
//   list    names and addresses, never a value
//   call    Chilli sends the request, the agent gets the answer
//   run     the values, for chilli-cli itself, which starts one command with them
//   setup   a new key, prepared: the user sees it, opens the settings and pastes the key there. Nothing is saved here
//   result  the answer to a call or run that had to wait
// A request that needs the user's click gets a ticket at once and asks for its result, so no pipe is held while they think.
// The ticket belongs to the process that asked. When that process stops asking, a late click starts nothing.
sealed class VaultAgent
{
    public const int AskSeconds = 100, // below the two minutes a coding agent gives a command
        LostSeconds = 10,
        KeepSeconds = 60,
        NoSeconds = 300,
        QuestionsPerWindow = 12,
        WindowMinutes = 10,
        UsesPerMinute = 60,
        MaxTickets = 20,
        MaxNames = 20,
        MaxCommand = 8000,
        SetupsPerWindow = 3,
        MaxNote = 300;

    sealed class Ticket
    {
        public string Id,
            Answer,
            No; // what a "no" is remembered for
        public int Pid,
            Session;
        public long Start;
        public DateTime Made,
            Polled;
        public bool Asking;
        public List<VaultGrant> Always;
        public Func<Task<string>> Work;
    }

    readonly UiAgentHost h;
    readonly VaultStore store;
    readonly object gate = new object();
    readonly List<Ticket> tickets = new List<Ticket>();
    (string Id, string No) setup;
    readonly Dictionary<string, DateTime> refused = new Dictionary<string, DateTime>();
    readonly RateLimiter questions = new RateLimiter(QuestionsPerWindow, TimeSpan.FromMinutes(WindowMinutes)),
        setups = new RateLimiter(SetupsPerWindow, TimeSpan.FromMinutes(WindowMinutes)),
        uses = new RateLimiter(UsesPerMinute, TimeSpan.FromMinutes(1));

    // is this process the chilli-cli that belongs to this window? Only it gets values, because it hides them in the output
    public Func<int, bool> IsCli = pid => false;
    public Func<VaultKey, Uri, string, string, VaultMask, Task<VaultCall.Answer>> Send = VaultCall.Send;

    public VaultAgent(UiAgentHost host, VaultStore keys)
    {
        h = host;
        store = keys;
    }

    static string No(string why) => UiAgentCore.Fail("refused", "refused: " + why);

    static string Bad(string why) => UiAgentCore.Fail("bad_request", why);

    // Why this session gets no keys, null = it may ask
    string Refuse(int session)
    {
        if (session <= 0)
            return "keys work only from inside a Chilli session; this program could not be traced to one";
        if (MachineIds.Is(session))
            return "keys stay on this computer";
        if (h.IsLocal(session))
            return "a session with a local model gets no keys";
        if (h.IsMade(session))
            return "a session started by an agent that the owner has not opened yet gets no keys";
        if (h.Hub == null || h.Hub.ForCaller(session) != null || h.Hub.WasWatcher(session))
            return "a watcher gets no keys";
        if (h.Hub.Steered(session))
            return "a watcher steers this session, so it gets no keys";
        return null;
    }

    int Session(int pid, long start)
    {
        try
        {
            // the start time shows that this is still the process that connected
            return pid > 0 && start != 0 && h.PidStart(pid) == start ? h.CallerSession(pid) : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static string What(JsonElement r)
    {
        string what = Text(r, "what");
        return Array.IndexOf(new[] { "list", "call", "run", "setup", "result" }, what) >= 0 ? what : "unknown";
    }

    static string Text(JsonElement r, string name)
    {
        return r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    }

    static List<string> Texts(JsonElement r, string name, int most)
    {
        return
            r.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.Array
            && v.GetArrayLength() <= most
            && v.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String)
            ? v.EnumerateArray().Select(x => x.GetString()).ToList()
            : null;
    }

    public string Handle(JsonElement r, int pid, long start)
    {
        int session = Session(pid, start);
        string why = Refuse(session);
        if (why != null)
            return No(why);
        string what = What(r);
        if (what == "result")
            return Result(Text(r, "ticket"), pid, start);
        string folder = h.StartCwd(session);
        if (string.IsNullOrEmpty(folder) || !SafePath.IsLocalDrivePath(folder))
            return No("the window does not know the folder this session started in");
        var data = store.Read();
        if (data == null)
            return UiAgentCore.Fail("internal", "the saved keys cannot be opened; the owner sees why in Settings > API keys");
        var keys = VaultCore.For(data.Keys, folder);
        if (what == "list")
            return UiAgentCore.Ok(
                new
                {
                    keys = keys.Select(k => new
                    {
                        name = k.Name,
                        service = k.Service,
                        address = k.Url,
                        call = k.Url.Length > 0,
                        run = k.Run,
                    }),
                }
            );
        if (!uses.Take(h.Now()))
            return UiAgentCore.Fail("rate_limited", "at most " + UsesPerMinute + " uses of keys a minute");
        return what == "call" ? Call(r, pid, start, session, folder, data, keys)
            : what == "run" ? Run(r, pid, start, session, folder, data, keys)
            : what == "setup" ? Setup(r, session, folder, data, keys)
            : Bad("keys needs list, call, run or setup");
    }

    // Where a key goes decides who gets it, so the user sees the server twice: in this question and above the fields of the form
    string Setup(JsonElement r, int session, string folder, VaultData data, List<VaultKey> keys)
    {
        var k = new VaultKey
        {
            Name = Text(r, "name"),
            Value = "x", // only for the check; the real one comes from the user
            Url = Text(r, "url"),
            Header = Text(r, "header"),
            Folder = folder,
            Run = r.TryGetProperty("run", out var run) && run.ValueKind == JsonValueKind.True,
        };
        // the form shows the header only for this service, and nothing may be set that the user does not see
        k.Service = k.Header.Length > 0 ? "other" : VaultCore.Guess(k.Name);
        string problem = VaultCore.Problem(k);
        if (problem != null)
            return Bad(
                problem == "name" ? "the name needs letters, digits and _, and cannot be one that the system uses"
                : problem == "url" ? "the address starts with https:// or http:// and has no user name, ? or #"
                : problem == "header" ? "this header name cannot be used"
                : problem == "use" ? "give the address of the service (--url), or --run for a key that only commands use"
                : "this key cannot be set up"
            );
        // letters of another alphabet can look like a known address
        if (k.Url.Any(c => c <= ' ' || c > '~') || new Uri(k.Url.Length > 0 ? k.Url : "http://x").IdnHost.Contains("xn--", StringComparison.OrdinalIgnoreCase))
            return Bad("the address can have only plain letters");
        if (keys.Any(x => string.Equals(x.Name, k.Name, StringComparison.OrdinalIgnoreCase)))
            return No("there is already a key with this name for this project. Only the owner changes it, in Settings > API keys");
        if (data.Keys.Count >= VaultCore.MaxKeys)
            return No("there are already " + VaultCore.MaxKeys + " keys");
        string no = session + " setup",
            id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        lock (gate)
        {
            Tidy();
            if (refused.ContainsKey(no))
                return No("the owner chose Not now a few minutes ago. Ask them in your answer instead of trying again");
        }
        if (setups.Full(h.Now()))
            return UiAgentCore.Fail("rate_limited", "at most " + SetupsPerWindow + " key setups in " + WindowMinutes + " minutes");
        bool shown = Show(
            new JsonObject
            {
                ["id"] = id,
                ["use"] = "setup",
                ["names"] = new JsonArray(k.Name),
                ["service"] = k.Service,
                ["folder"] = folder,
                ["address"] = k.Url,
                ["header"] = k.Header,
                ["run"] = k.Run,
                ["note"] = TextClean.Clean(Text(r, "note"), MaxNote),
                ["always"] = false,
            },
            session
        );
        if (!shown)
            return UiAgentCore.Fail("window_busy", CannotAsk);
        setups.Take(h.Now());
        lock (gate)
            setup = (id, no);
        h.Audit("keys setup shown s=" + session);
        return UiAgentCore.Ok(new { state = "done", shown = true });
    }

    // The user's "Not now" for the last setup that was shown
    public void NotNow(string id)
    {
        lock (gate)
            if (id.Length > 0 && id == setup.Id)
                refused[setup.No] = h.Now().AddSeconds(NoSeconds);
    }

    const string CannotAsk = "the window cannot ask the owner now: something else is open, or they are typing";

    bool Show(JsonObject question, int session)
    {
        question["by"] = session;
        question["seconds"] = AskSeconds;
        question["deadline"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + UiAgentCore.PageMs - 300;
        try
        {
            string reply = h.Page("keys-ask", question);
            return reply != null && UiAgentServer.Pass(reply).StartsWith("{\"ok\":true", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    const string Unknown = "no key with that name for this project (chilli-cli keys list shows them; the owner adds keys in Settings > API keys)";

    string Call(JsonElement r, int pid, long start, int session, string folder, VaultData data, List<VaultKey> keys)
    {
        var key = keys.FirstOrDefault(k => k.Name == Text(r, "name"));
        if (key == null)
            return No(Unknown);
        if (key.Url.Length == 0)
            return No("this key has no address, so only a command can use it (chilli-cli keys run)");
        string method = VaultCore.Method(Text(r, "method")),
            path = Text(r, "path"),
            body = Text(r, "body");
        if (method == null)
            return Bad("the method must be GET, HEAD, POST, PUT, PATCH or DELETE");
        var target = VaultCore.Target(key.Url, path);
        if (target == null)
            return No("the path must start with / and stay below the saved address");
        if (body.Length > VaultCore.MaxBody)
            return Bad("the body is longer than " + VaultCore.MaxBody / 1024 + " KB");
        if (body.Length > 0 && (method == "GET" || method == "HEAD"))
            return Bad("a " + method + " request has no body");
        bool changes = VaultCore.Changes(key.Service, method, path);
        async Task<string> Work()
        {
            var now = Still(key);
            if (now == null)
                return No("the key was changed or deleted in the meantime");
            var a = await Send(now, target, method, body, new VaultMask(Masked(now)))
                .ConfigureAwait(false);
            if (a.Problem != null)
                return UiAgentCore.Fail("internal", a.Problem == "timeout" ? "the service did not answer in time" : "the service cannot be reached");
            return UiAgentCore.Ok(
                new
                {
                    state = "done",
                    status = a.Status,
                    type = a.Type,
                    text = a.Text,
                    cut = a.Cut,
                }
            );
        }
        var ticket = New(pid, start, Work);
        if (!changes && VaultCore.Allowed(data, key, folder, "read"))
            return Go(ticket);
        ticket.No = session + " " + key.Id + (changes ? " change" : " read");
        if (!changes)
            ticket.Always = new List<VaultGrant> { Grant(key, folder, "read") };
        return Ask(
            ticket,
            session,
            new JsonObject
            {
                ["use"] = changes ? "change" : "read",
                ["names"] = new JsonArray(key.Name),
                ["folder"] = VaultCore.Project(key, folder),
                ["method"] = method,
                ["address"] = target.AbsoluteUri,
                ["body"] = body,
            }
        );
    }

    string Run(JsonElement r, int pid, long start, int session, string folder, VaultData data, List<VaultKey> keys)
    {
        if (!IsCli(pid))
            return No("only Chilli's own chilli-cli can start a command with keys");
        var names = Texts(r, "names", MaxNames);
        var command = Texts(r, "command", 500);
        // only Chilli's own chilli-cli gets here, so this is what it really starts
        string file = Text(r, "file"),
            place = Text(r, "in");
        if (file.Length == 0 || place.Length == 0 || file.Length + place.Length > MaxCommand)
            return Bad("run needs the program file and the folder it starts in");
        if (names == null || names.Count == 0 || command == null || command.Count == 0 || command.Sum(c => c.Length + 1) > MaxCommand)
            return Bad("run needs the names of at most " + MaxNames + " keys and a command of at most " + MaxCommand + " characters");
        var used = names.Distinct().Select(n => keys.FirstOrDefault(k => k.Name == n)).ToList();
        if (used.Contains(null))
            return No(Unknown);
        if (used.Any(k => !k.Run))
            return No("the owner has not allowed commands to use this key (Settings > API keys)");
        Task<string> Work()
        {
            var values = new Dictionary<string, string>();
            foreach (var k in used)
            {
                var now = Still(k);
                if (now == null)
                    return Task.FromResult(No("a key was changed or deleted in the meantime"));
                values[now.Name] = now.Value;
            }
            return Task.FromResult(UiAgentCore.Ok(new { state = "done", values }));
        }
        var ticket = New(pid, start, Work);
        if (used.All(k => VaultCore.Allowed(data, k, folder, "run")))
            return Go(ticket);
        ticket.No = session + " " + string.Join(",", used.Select(k => k.Id)) + " run";
        ticket.Always = used.Select(k => Grant(k, folder, "run")).ToList();
        return Ask(
            ticket,
            session,
            new JsonObject
            {
                ["use"] = "run",
                ["names"] = new JsonArray(used.Select(k => (JsonNode)k.Name).ToArray()),
                ["folder"] = used.Select(k => VaultCore.Project(k, folder)).OrderBy(f => f.Length).First(),
                ["command"] = new JsonArray(command.Select(c => (JsonNode)c).ToArray()),
                ["file"] = file,
                ["in"] = place,
            }
        );
    }

    static VaultGrant Grant(VaultKey k, string folder, string use)
    {
        return new VaultGrant
        {
            Key = k.Id,
            Folder = VaultCore.Project(k, folder),
            Use = use,
        };
    }

    // A service can answer with another key that is saved here, for example Coolify with the variables of an app
    IEnumerable<KeyValuePair<string, string>> Masked(VaultKey used)
    {
        var others = store.Read()?.Keys.Where(k => k.Id != used.Id) ?? Enumerable.Empty<VaultKey>();
        return new[] { used }.Concat(others).Select(k => KeyValuePair.Create(k.Name, k.Value));
    }

    VaultKey Still(VaultKey asked)
    {
        return store.Read()?.Keys.FirstOrDefault(k => VaultCore.Same(k, asked));
    }

    // ---- Tickets ----
    Ticket New(int pid, long start, Func<Task<string>> work)
    {
        return new Ticket
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
            Pid = pid,
            Start = start,
            Made = h.Now(),
            Polled = h.Now(),
            Work = work,
        };
    }

    void Tidy()
    {
        var now = h.Now();
        tickets.RemoveAll(t => (now - t.Made).TotalSeconds > AskSeconds + KeepSeconds || (now - t.Polled).TotalSeconds > KeepSeconds);
        foreach (string k in refused.Where(x => now >= x.Value).Select(x => x.Key).ToList())
            refused.Remove(k);
    }

    // still a question that a click may answer
    bool Open(Ticket t)
    {
        var now = h.Now();
        return t.Asking && (now - t.Made).TotalSeconds <= AskSeconds && (now - t.Polled).TotalSeconds <= LostSeconds;
    }

    static string Waits(Ticket t, string state) => UiAgentCore.Ok(new { state, ticket = t.Id });

    string Go(Ticket t)
    {
        lock (gate)
        {
            Tidy();
            if (tickets.Count >= MaxTickets)
                return UiAgentCore.Fail("rate_limited", "too many requests with keys at once");
            tickets.Add(t);
        }
        Start(t);
        return Waits(t, "working");
    }

    void Start(Ticket t)
    {
        Task.Run(async () =>
        {
            string answer;
            try
            {
                answer = await t.Work().ConfigureAwait(false);
            }
            catch
            {
                answer = UiAgentCore.Fail("internal", "the request with this key failed");
            }
            lock (gate)
                t.Answer = answer;
        });
    }

    string Ask(Ticket t, int session, JsonObject question)
    {
        lock (gate)
        {
            Tidy();
            if (refused.ContainsKey(t.No))
                return No("the owner said no to this a few minutes ago. Ask them in your answer instead of trying again");
            if (questions.Full(h.Now()))
                return UiAgentCore.Fail("rate_limited", "at most " + QuestionsPerWindow + " questions in " + WindowMinutes + " minutes");
            if (tickets.Any(Open))
                return UiAgentCore.Fail("window_busy", "another question about a key is on the screen");
            if (tickets.Count >= MaxTickets)
                return UiAgentCore.Fail("rate_limited", "too many requests with keys at once");
            t.Asking = true;
            tickets.Add(t);
        }
        t.Session = session;
        question["id"] = t.Id;
        question["always"] = t.Always != null;
        if (Show(question, session))
        {
            questions.Take(h.Now());
            h.Audit("keys asked the owner s=" + session);
            return Waits(t, "asking");
        }
        lock (gate)
            tickets.Remove(t);
        return UiAgentCore.Fail("window_busy", CannotAsk);
    }

    string Result(string id, int pid, long start)
    {
        lock (gate)
        {
            Tidy();
            var t = tickets.FirstOrDefault(x => x.Id == id && x.Pid == pid && x.Start == start);
            if (t == null)
                return No("there is no such request");
            if (t.Answer != null)
            {
                tickets.Remove(t); // handed out once
                return t.Answer;
            }
            if (t.Asking && !Open(t))
            {
                tickets.Remove(t);
                return No("the owner did not answer. Tell them what you need the key for, then try again");
            }
            t.Polled = h.Now();
            return Waits(t, t.Asking ? "asking" : "working");
        }
    }

    // The user's click, checked by the window. null = done, else why it did not count
    public string Decide(string id, string decision)
    {
        Ticket t;
        lock (gate)
        {
            t = tickets.FirstOrDefault(x => x.Id == id && x.Asking);
            if (t == null || !Open(t))
                return "The program is no longer waiting for this. Nothing was sent.";
            if (decision != "once" && !(decision == "always" && t.Always != null))
            {
                t.Asking = false;
                t.Answer = No("the owner said no");
                refused[t.No] = h.Now().AddSeconds(NoSeconds);
                h.Audit("keys refused (owner)");
                return null;
            }
        }
        // a watcher may have taken over the session while the question was open
        string stopped = Refuse(t.Session);
        if (stopped != null)
        {
            lock (gate)
            {
                t.Asking = false;
                t.Answer = No(stopped);
            }
            return "Nothing was sent: " + stopped + ".";
        }
        bool saved =
            decision != "always"
            || store.Change(d =>
            {
                foreach (var g in t.Always)
                    if (!d.Grants.Any(x => x.Key == g.Key && x.Use == g.Use && string.Equals(x.Folder, g.Folder, Os.Names)))
                        d.Grants.Add(g);
                return true;
            });
        lock (gate)
        {
            if (!t.Asking)
                return null; // a second click
            t.Asking = false;
            t.Polled = h.Now();
        }
        h.Audit("keys allowed (owner) " + (decision == "always" && saved ? "always" : "once"));
        Start(t);
        return saved ? null : "Allowed this time. The choice for this project could not be saved.";
    }
}
