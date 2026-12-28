using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

// Typing into plain shells from a phone (app/PhoneShell.cs): every refusal, the history file and its secrets.
static class PhoneShellTests
{
    static MemInfo.P P(int id, int parent, string name)
    {
        return new MemInfo.P
        {
            Id = id,
            Parent = parent,
            Name = name,
        };
    }

    // a Mac: groups[pid] = (its group, the group in front of the terminal); a missing pid cannot be read
    static PhoneShell.Seen Mac(List<MemInfo.P> all, Dictionary<int, (int, int)> groups, string line = null)
    {
        return PhoneShell.Look(10, all, id => groups.TryGetValue(id, out var g) ? g : null, _ => line);
    }

    static PhoneShell.Seen Win(List<MemInfo.P> all, string line = null)
    {
        return PhoneShell.Look(10, all, null, _ => line);
    }

    static PhoneShell.Ask Run1(string text, string expect = "", bool many = false)
    {
        return new PhoneShell.Ask(1, "run", text, null, expect, many);
    }

    static PhoneShell.Ask Key(string key, string expect = "")
    {
        return new PhoneShell.Ask(1, "key", null, key, expect, false);
    }

    sealed class World
    {
        public List<string> Written = new List<string>();
        public PhoneShell.Seen Seen = new PhoneShell.Seen("prompt", "zsh"),
            Later; // what runs by the time of the write
        public bool Mine = true;
        public bool? Draft = false;
        public string Refused; // what the server's last step says
        public int Cleared,
            Looks;
        public PhoneShellGate Gate = new PhoneShellGate(() => 0);

        public string Send(PhoneShell.Ask a, string device = "d")
        {
            Looks = 0;
            return Gate.Send(
                new PhoneShellGate.Env
                {
                    Mine = _ => Mine,
                    See = _ => ++Looks > 1 && Later != null ? Later : Seen,
                    Draft = _ => Task.FromResult(Draft),
                    OnWindow = step => Task.FromResult(step()),
                    Commit = write =>
                    {
                        if (Refused == null)
                            write();
                        return Refused;
                    },
                    Write = (_, data) => Written.Add(data),
                    Cleared = _ => Cleared++,
                },
                device,
                a
            ).Result;
        }
    }

    static bool Refuses(Action<World> set, PhoneShell.Ask a, string why)
    {
        var w = new World();
        set(w);
        return w.Send(a) == why && w.Written.Count == 0;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        Chat(T);
        var zsh = P(10, 1, "zsh.exe");
        var atPrompt = new Dictionary<int, (int, int)> { [10] = (10, 10) };
        var running = new Dictionary<int, (int, int)> { [10] = (10, 20), [20] = (20, 20) };
        T("shell look: at its prompt", () => Mac(new() { zsh }, atPrompt) == new PhoneShell.Seen("prompt", "zsh"));
        T(
            "shell look: a program in front is named",
            () => Mac(new() { zsh, P(20, 10, "python3.exe") }, running, "python3") == new PhoneShell.Seen("program", "python3")
        );
        T(
            "shell look: a program of another user is named by the number of its group",
            () => Mac(new() { zsh, P(20, 10, "sudo.exe") }, new() { [10] = (10, 20) }) == new PhoneShell.Seen("program", "sudo")
        );
        T(
            "shell look: a background program leaves the prompt",
            () => Mac(new() { zsh, P(20, 10, "sleep.exe") }, atPrompt).State == "prompt"
        );
        foreach (var agent in new[] { "claude.exe", "codex.exe", "opencode.exe", "gemini.exe", "aider.exe" })
            T("shell look: " + agent + " is an agent", () => Mac(new() { zsh, P(20, 10, agent) }, running).State == "agent");
        T(
            "shell look: an agent in the background counts too",
            () => Mac(new() { zsh, P(20, 10, "claude.exe") }, atPrompt).State == "agent"
        );
        T("shell look: an agent that replaced the shell", () => Mac(new() { P(10, 1, "claude.exe") }, atPrompt).State == "agent");
        T(
            "shell look: node running Claude",
            () => Mac(new() { zsh, P(20, 10, "node.exe") }, running, "\"node\" \"/x/@anthropic-ai/claude-code/cli.js\"").State == "agent"
        );
        T(
            "shell look: python running aider",
            () => Mac(new() { zsh, P(20, 10, "python3.12.exe") }, running, "python3.12 -m aider").State == "agent"
        );
        T("shell look: a node that cannot be read refuses", () => Mac(new() { zsh, P(20, 10, "node.exe") }, running).State == "unknown");
        T("shell look: the shell is gone", () => Mac(new() { P(11, 1, "zsh.exe") }, atPrompt).State == "ended");
        T("shell look: nothing listed", () => PhoneShell.Look(0, new(), null, _ => null).State == "unknown");
        T("shell look: the terminal cannot be asked", () => Mac(new() { zsh }, new()).State == "unknown");
        T("shell look: no group in front", () => Mac(new() { zsh }, new() { [10] = (10, 0) }).State == "unknown");
        T("shell look: a group in front that is not in the session", () => Mac(new() { zsh }, running).State == "unknown");
        T("shell look: a root that is no shell is a program", () => Mac(new() { P(10, 1, "vim.exe") }, atPrompt).State == "program");
        var ps = P(10, 1, "pwsh.exe");
        T("shell look Windows: prompt", () => Win(new() { ps, P(11, 10, "conhost.exe") }) == new PhoneShell.Seen("prompt", "pwsh"));
        T("shell look Windows: one program", () => Win(new() { ps, P(20, 10, "ping.exe") }) == new PhoneShell.Seen("program", "ping"));
        T(
            "shell look Windows: two children cannot be told apart",
            () => Win(new() { ps, P(20, 10, "ping.exe"), P(21, 10, "notepad.exe") }).State == "unknown"
        );
        T("shell look Windows: claude.exe", () => Win(new() { ps, P(20, 10, "claude.exe") }).State == "agent");

        T("shell text: one line gets its Enter", () => PhoneShell.Data(Run1("ls -la"), out _) == "ls -la\r");
        T("shell text: a tab is a space", () => PhoneShell.Data(Run1("a\tb"), out _) == "a b\r");
        foreach (
            var bad in new[]
            {
                "a\u0003",
                "a\u001b[A",
                "a\0",
                "a\u007f",
                "a\u009b",
                "a\u202eb",
                "a\u200bb",
                "a\ud800",
                "a\u2028b",
                "",
                "  \n ",
                new string('a', 1001),
                string.Join("\n", Enumerable.Repeat("x", 21)),
                null,
            }
        )
            T(
                "shell text refused: " + JsonSerializer.Serialize(bad ?? "null").PadRight(3)[..Math.Min(24, (bad ?? "null").Length + 2)],
                () => PhoneShell.Data(Run1(bad, "", true), out string why) == null && why == "bad"
            );
        T("shell text: several lines need the confirmation", () => PhoneShell.Data(Run1("a\nb"), out string why) == null && why == "many");
        T("shell text: confirmed lines", () => PhoneShell.Data(Run1("a\r\nb\n", "", true), out _) == "a\rb\r");
        foreach (var k in new[] { "enter", "esc", "tab", "up", "down", "left", "right", "ctrl-c", "ctrl-d", "ctrl-l", "ctrl-r" })
            T("shell key " + k, () => PhoneShell.Data(Key(k), out _) == PhoneShell.Key(k) && PhoneShell.Key(k) != null);
        foreach (var k in new[] { null, "", "ctrl-z", "\u0003", "\u001b]0;x\u0007", "f1" })
            T("shell key refused " + JsonSerializer.Serialize(k), () => PhoneShell.Data(Key(k), out string why) == null && why == "bad");
        T("shell: an unknown kind", () => PhoneShell.Data(new PhoneShell.Ask(1, "raw", "x", null, "", false), out _) == null);
        T("shell: no word about what the phone saw", () => PhoneShell.Data(Run1("x", null), out _) == null);

        T(
            "shell gate: sends once, exactly the line",
            () =>
            {
                var w = new World();
                return w.Send(Run1("ls")) == "sent" && w.Written.SequenceEqual(new[] { "ls\r" }) && w.Cleared == 1;
            }
        );
        T("shell gate: not a session of this window", () => Refuses(w => w.Mine = false, Run1("ls"), "session"));
        T("shell gate: ended", () => Refuses(w => w.Seen = PhoneShell.Seen.Ended, Run1("ls"), "session"));
        T("shell gate: cannot tell", () => Refuses(w => w.Seen = PhoneShell.Seen.Unknown, Run1("ls"), "unknown"));
        T("shell gate: an agent", () => Refuses(w => w.Seen = new("agent", ""), Run1("ls"), "agent"));
        T("shell gate: no key to an agent either", () => Refuses(w => w.Seen = new("agent", ""), Key("enter"), "agent"));
        T("shell gate: a program the phone did not see", () => Refuses(w => w.Seen = new("program", "ssh"), Run1("ls"), "changed"));
        T("shell gate: the program it saw has ended", () => Refuses(_ => { }, Run1("yes", "apt"), "changed"));
        T("shell gate: an answer to the program it saw", () => new World { Seen = new("program", "apt") }.Send(Run1("y", "apt")) == "sent");
        T("shell gate: a program starts before the write", () => Refuses(w => w.Later = new("program", "vim"), Run1("ls"), "changed"));
        T("shell gate: an agent starts before the write", () => Refuses(w => w.Later = new("agent", ""), Run1("ls"), "agent"));
        T("shell gate: the switch goes off before the write", () => Refuses(w => w.Refused = "off", Run1("ls"), "off"));
        T("shell gate: the screen gets old before the write", () => Refuses(w => w.Refused = "late", Key("enter"), "late"));
        T("shell gate: the window does not know the tab", () => Refuses(w => w.Draft = null, Run1("ls"), "session"));
        T("shell gate: text typed on the computer", () => Refuses(w => w.Draft = true, Run1("ls"), "draft"));
        T("shell gate: Ctrl+C still goes then", () => new World { Draft = true }.Send(Key("ctrl-c")) == "sent");
        T(
            "shell gate: after the phone's Tab or Up no command is glued on until Enter or Ctrl+C",
            () =>
                new[] { "tab", "up", "down", "ctrl-r" }.All(k =>
                {
                    var w = new World();
                    return w.Send(Key(k)) == "sent"
                        && w.Send(Run1("ls")) == "draft"
                        && w.Send(Key("ctrl-c")) == "sent"
                        && w.Send(Run1("ls")) == "sent";
                })
        );
        T(
            "shell gate: too many commands",
            () =>
            {
                var w = new World();
                return Enumerable.Range(0, 20).All(_ => w.Send(Run1("ls")) == "sent")
                    && w.Send(Run1("ls")) == "fast"
                    && w.Written.Count == 20
                    && w.Send(Run1("ls"), "other") == "sent";
            }
        );

        long last = 0;
        T("shell request: switch off", () => RemoteServer.ShellRefusal(false, 1, ref last, 0, 100) == "off");
        T("shell request: fresh", () => RemoteServer.ShellRefusal(true, 5, ref last, 0, 100) == null);
        T("shell request: repeated", () => RemoteServer.ShellRefusal(true, 5, ref last, 0, 100) == "replay");
        T("shell request: older", () => RemoteServer.ShellRefusal(true, 4, ref last, 0, 100) == "replay");
        T("shell request: an old screen", () => RemoteServer.ShellRefusal(true, 6, ref last, 101, 100) == "late");

        T(
            "terminal lines: the same ones are not sent twice",
            () =>
            {
                string a = RemoteServer.SameLines("{\"id\":1,\"lines\":[\"a\"]}", null);
                string ver = JsonDocument.Parse(a).RootElement.GetProperty("ver").GetString();
                string b = RemoteServer.SameLines("{\"id\":1,\"lines\":[\"a\"]}", ver);
                return a.Contains("\"lines\"")
                    && !b.Contains("\"lines\"")
                    && b.Contains("\"same\":true")
                    && RemoteServer.SameLines("{\"id\":1,\"lines\":[\"b\"]}", ver).Contains("\"lines\"")
                    && RemoteServer.SameLines("null", ver) == "null";
            }
        );

        History(T);
        Server(T);
#if MAC
        T("shell look: this Mac tells a process's group", () => PhoneShell.Group(Environment.ProcessId) is { pgid: > 0 });
#endif

        T(
            "chat: a plan is shown in full",
            () =>
            {
                var l = PhoneChat.Parse(Tool("ExitPlanMode", new { plan = "1. Read\n2. Fix" }));
                return l.Count == 1 && l[0].k == "ai" && l[0].x.Contains("2. Fix") && l[0].x.Contains("Plan");
            }
        );
        T(
            "chat: a question and its choices are shown",
            () =>
            {
                var l = PhoneChat.Parse(
                    Tool(
                        "AskUserQuestion",
                        new
                        {
                            questions = new[]
                            {
                                new { question = "Which one?", options = new[] { new { label = "Red", description = "warm" } } },
                            },
                        }
                    )
                );
                return l.Count == 1 && l[0].x.Contains("Which one?") && l[0].x.Contains("- Red: warm");
            }
        );
        T("chat: another tool stays one line", () => PhoneChat.Parse(Tool("Bash", new { command = "ls" }))[0].k == "step");

        T(
            "keep awake for the phone: mains power only, off by default",
            () =>
            {
                var r = new KeepAwakeRule();
                bool off = !r.Decide(0, true).hold;
                r.Phone = true;
                return off && r.Decide(0, true) == (true, "phone") && !r.Decide(0, false).hold;
            }
        );
    }

    // the last step on the computer, and what Stop takes away (a real server on a free port, its files in a temp folder)
    static string Line(string type, string text, string id)
    {
        return JsonSerializer.Serialize(
                new
                {
                    type,
                    uuid = id,
                    message = new { content = text },
                }
            ) + "\n";
    }

    static string Queue(string op, string words)
    {
        return JsonSerializer.Serialize(
                new
                {
                    type = "queue-operation",
                    operation = op,
                    content = words,
                }
            ) + "\n";
    }

    static string Queued(object prompt, object origin, string mode = "prompt", string from = null)
    {
        return JsonSerializer.Serialize(
                new
                {
                    type = "attachment",
                    uuid = "aaaaaaaa-0000",
                    attachment = new
                    {
                        type = "queued_command",
                        prompt,
                        source_uuid = from,
                        commandMode = mode,
                        origin,
                    },
                }
            ) + "\n";
    }

    static string Words(List<PhoneChat.Item> l)
    {
        return string.Join("|", l.Select(i => i.k + ":" + i.x + (i.w == true ? "(waits)" : "")));
    }

    // messages sent while Claude works, and reading the conversation block by block. All lines are made up
    static void Chat(Action<string, Func<bool>> T)
    {
        var human = new { kind = "human" };
        string sent = Queue("enqueue", "one more thing");
        T("chat: a message that waits is the user's, marked", () => Words(PhoneChat.Parse(sent)) == "me:one more thing(waits)");
        T(
            "chat: pasted words are the user's, without their tag",
            () =>
                Words(PhoneChat.Parse(Queued("<pasted_content id=\"a1\">\nfirst\nsecond\n</pasted_content>", human))) == "me:first\nsecond"
                && Words(PhoneChat.Parse(Queued("look: <pasted_content id=\"a1\"><b> x</pasted_content>", human))) == "me:look: <b> x"
                && PhoneChat.Parse(Queued("<pasted_content id=\"a1\"></pasted_content>", human)).Count == 0
                && PhoneChat.Parse(Queued("<task-notification>x</task-notification>", human)).Count == 0
        );
        T("chat: removed from the queue, it no longer waits", () => PhoneChat.Parse(sent + Queue("remove", "one more thing")).Count == 0);
        T("chat: an unknown queue word leaves nothing waiting", () => PhoneChat.Parse(sent + Queue("somethingNew", null)).Count == 0);
        T(
            "chat: delivered once, also with a user line of it",
            () =>
                Words(
                    PhoneChat.Parse(
                        sent
                            + Queue("remove", "one more thing")
                            + Queued("one more thing", human, from: "bbbbbbbb-0000")
                            + Line("user", "one more thing", "bbbbbbbb-0000")
                    )
                ) == "me:one more thing"
        );
        T(
            "chat: what another session or a task queued is never the user's",
            () =>
                PhoneChat.Parse(Queued("do this", new { kind = "peer" })).Count == 0
                && PhoneChat.Parse(Queued("do this", human, "task-notification")).Count == 0
        );
        T("chat: without an origin, as typed text", () => Words(PhoneChat.Parse(Queued("hello", null))) == "me:hello");
        T(
            "chat: a queued message with a picture",
            () =>
                Words(PhoneChat.Parse(Queued(new object[] { new { type = "text", text = "look" }, new { type = "image" } }, human)))
                == "me:look|pic:Picture you sent"
        );

        string file = Path.Combine(Path.GetTempPath(), "chilli-chat-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            var text = new StringBuilder();
            for (int n = 0; n < 200; n++)
                text.Append(Line("user", "message " + n, "cccccccc-" + n.ToString("x4")));
            File.WriteAllText(file, text.ToString());
            var all = new List<string>();
            var newest = PhoneChat.Before(file);
            File.AppendAllText(file, Line("user", "written later", "dddddddd-0000"));
            long at = newest.From;
            all.AddRange(newest.Items.Select(i => i.x));
            for (int n = 0; n < 20 && at > 0; n++)
            {
                var b = PhoneChat.Before(file, at);
                all.InsertRange(0, b.Items.Select(i => i.x));
                at = b.From;
            }
            T(
                "blocks: joined without a gap or a double, also while the record grows",
                () => all.SequenceEqual(Enumerable.Range(0, 200).Select(n => "message " + n))
            );
            T(
                "blocks: a wrong position is refused",
                () =>
                    PhoneChat.Before(file, 3) == null
                    && PhoneChat.Before(file, long.MaxValue - 1) == null
                    && PhoneChat.Before(file, -5) == null
            );
            T("blocks: one item's whole text", () => PhoneChat.Full(file, newest.Items[0].a.Value, 0).x == newest.Items[0].x);
            T("blocks: no item at a wrong place", () => PhoneChat.Full(file, 3, 0) == null && PhoneChat.Full(file, 0, 9) == null);
            string small = Line("user", "before the long one", "eeeeeeee-0000");
            File.WriteAllText(
                file,
                small + Line("user", new string('a', 17 * 1024 * 1024), "eeeeeeee-0001") + Line("user", "after it", "eeeeeeee-0002")
            );
            T(
                "blocks: a line longer than a block is left out, what is before it is reached",
                () =>
                {
                    var b = PhoneChat.Before(file);
                    for (int n = 0; n < 5 && b.From > 0 && !b.Items.Exists(i => i.x == "before the long one"); n++)
                        b = PhoneChat.Before(file, b.From);
                    return b.Items.Exists(i => i.x == "before the long one");
                }
            );
        }
        finally
        {
            File.Delete(file);
        }
    }

    static void Server(Action<string, Func<bool>> T)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string store = RemoteStore.PathOverride,
            key = PhonePcKey.PathOverride,
            log = RemoteServer.AuditPathOverride;
        RemoteStore.PathOverride = Path.Combine(dir, "devices.dat");
        PhonePcKey.PathOverride = Path.Combine(dir, "pc.dat");
        RemoteServer.AuditPathOverride = Path.Combine(dir, "audit.log");
        try
        {
            var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            l.Start();
            int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            var srv = new RemoteServer(new NoWindow(), port, false, 60);
            int writes = 0;
            string Commit(long age = 0) => srv.Commit("d", 0, Environment.TickCount64 - age, () => writes++);
            T("shell switch: off at the start", () => !srv.ShellsOn && Commit() == "off" && writes == 0);
            T("shell switch: on", () => Set(srv, true) && Commit() == null && writes == 1);
            T("shell switch: an old screen", () => Commit(20000) == "late" && writes == 1);
            T("shell switch: off works at once", () => !Set(srv, false) && Commit() == "off" && writes == 1);
            T(
                "shell switch: Stop takes it away and it cannot come back",
                () =>
                {
                    Set(srv, true);
                    srv.Stop("test");
                    return !srv.ShellsOn && !Set(srv, true) && Commit() == "not_allowed" && writes == 1;
                }
            );
        }
        finally
        {
            RemoteStore.PathOverride = store;
            PhonePcKey.PathOverride = key;
            RemoteServer.AuditPathOverride = log;
            Directory.Delete(dir, true);
        }
    }

    static bool Set(RemoteServer s, bool on)
    {
        s.SetShells(on);
        return s.ShellsOn;
    }

    sealed class NoWindow : RemoteServer.IHost
    {
        public Task<string> ListJson() => Task.FromResult("[]");

        public Task<string> ScreenJson(int id, bool lite) => Task.FromResult("null");

        public Task<string> ChatJson(int id, string have) => Task.FromResult("null");

        public string SaveFile(string name, byte[] data) => null;

        public Task<bool> Halt(int id) => Task.FromResult(false);

        public Task<string> Picture(int id, string key) => Task.FromResult<string>(null);

        public Task<string> Answer(int id, string hash, int n, string text, int ms, string[] files) => Task.FromResult("changed");

        public void Changed() { }

        public void Paired(string name) { }

        public void Stopped(RemoteServer s, string why) { }
    }

    static string Tool(string name, object input)
    {
        return JsonSerializer.Serialize(
                new
                {
                    type = "assistant",
                    uuid = "0123456789abcdef",
                    message = new
                    {
                        content = new object[]
                        {
                            new
                            {
                                type = "tool_use",
                                name,
                                input,
                            },
                        },
                    },
                }
            ) + "\n";
    }

    static void History(Action<string, Func<bool>> T)
    {
        byte[] B(string s) => Encoding.UTF8.GetBytes(s);
        List<string> H(string shell, string s) => PhoneHistory.Parse(shell, B(s));
        T(
            "history zsh: newest first, times taken off",
            () => H("zsh", ": 1700000000:0;ls\n: 1700000001:2;git status\n").SequenceEqual(new[] { "git status", "ls" })
        );
        T("history zsh: a command over two lines", () => H("zsh", "for x in a\\\ndone\n").SequenceEqual(new[] { "for x in a\ndone" }));
        T(
            "history zsh: its own way to write bytes",
            () =>
                PhoneHistory.Parse("zsh", new byte[] { 0x65, 0xc3, 0x83, 0x89, 0x0a })[0] == "e\u0429"
                || PhoneHistory.Parse("zsh", new byte[] { 0x65, 0xc3, 0x83, 0x89, 0x0a })[0] == "e\u00e9"
        );
        T("history bash: time lines", () => H("bash", "#1700000000\nls\nls\n").SequenceEqual(new[] { "ls" }));
        T("history fish", () => H("fish", "- cmd: ls\n  when: 1\n- cmd: echo a\\\\b\n").SequenceEqual(new[] { "echo a\\b", "ls" }));
        T("history PowerShell", () => H("pwsh", "Get-Item `\n -Path x\ndir\n").SequenceEqual(new[] { "dir", "Get-Item \n -Path x" }));
        foreach (
            var secret in new[]
            {
                "export GITHUB_TOKEN=abc",
                "export API_KEY=abc",
                "set -x OPENAI_KEY abc",
                "$env:MY_PWD = 'x'",
                "mysql -u root -phunter2",
                "docker login -u me -p hunter2",
                "sshpass -p hunter2 ssh a@b",
                "redis-cli -h db -a Hunter2xyz ping",
                "ConvertTo-SecureString \"Hunter2!\" -AsPlainText -Force",
                "7z a -pHunter2xyz x.7z dir",
                "curl -u me:hunter2 https://x.example",
                "curl -H 'Authorization: Basic abc' https://x.example",
                "git clone https://me:hunter2@example.com/r.git",
                "echo hunter2 | sudo -S ls",
                "echo ghp_0123456789abcdef",
                "aws configure set aws_access_key_id AKIAABCDEFGHIJKLMNOP",
                "use 9f8a7b6c5d4e3f2a1b0c9d8e7f",
                "echo passwd123 | openssl passwd -stdin",
            }
        )
            T("history hides: " + secret, () => H("bash", secret + "\n").Count == 0);
        foreach (
            var plain in new[]
            {
                "ls -la",
                "git log --oneline -20",
                "cd ~/Desktop/chilli-terminal && dotnet build",
                "npm run test -- --watch",
            }
        )
            T("history keeps: " + plain, () => H("bash", plain + "\n").SequenceEqual(new[] { plain }));
        T("history: a secret on any line hides the whole entry", () => H("zsh", "echo a\\\nTOKEN=1\n").Count == 0);
        T("history: control characters and long lines go", () => H("bash", "a\u001b[31m\n" + new string('a', 501) + "\n").Count == 0);
        T("history: at most 200", () => H("bash", string.Concat(Enumerable.Range(0, 300).Select(i => "c " + i + "\n"))).Count == 200);

        string root = Path.Combine(Path.GetTempPath(), "chilli-hist-" + Guid.NewGuid().ToString("N")),
            home = Path.Combine(root, "home"),
            away = Path.Combine(root, "away");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(away);
        try
        {
            File.WriteAllText(Path.Combine(away, "x"), "outside\n");
            T("history file: none there", () => PhoneHistory.Read("bash", home, false).Count == 0);
            File.WriteAllText(
                Path.Combine(home, ".bash_history"),
                string.Concat(Enumerable.Repeat("old line of the file\n", 20000)) + "newest\n"
            );
            T("history file: only its end is read", () => PhoneHistory.Read("bash", home, false)[0] == "newest");
            T(
                "history file: an unknown shell reads nothing",
                () => PhoneHistory.Read("cmd", home, false).Count == 0 && PhoneHistory.Read(null, home, false).Count == 0
            );
            T(
                "history file: no home",
                () => PhoneHistory.Read("bash", "", false).Count == 0 && PhoneHistory.Read("bash", "relative", false).Count == 0
            );
            if (!OperatingSystem.IsWindows())
            {
                File.CreateSymbolicLink(Path.Combine(home, ".zsh_history"), Path.Combine(away, "x"));
                T("history file: a link is not followed", () => PhoneHistory.Read("zsh", home, false).Count == 0);
                Directory.CreateDirectory(Path.Combine(away, "share", "fish"));
                File.WriteAllText(Path.Combine(away, "share", "fish", "fish_history"), "- cmd: outside\n");
                Directory.CreateSymbolicLink(Path.Combine(home, ".local"), away);
                T("history file: nor a linked folder", () => PhoneHistory.Read("fish", home, false).Count == 0);
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
