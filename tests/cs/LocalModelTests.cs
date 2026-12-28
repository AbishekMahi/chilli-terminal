using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

// Local models: app/LocalModels.cs and app/LocalProbe.cs, asked against tests/fake-model-server.js
static class LocalModelTests
{
    const string Address = "http://127.0.0.1:11434";

    sealed class Fake : IDisposable
    {
        readonly Process process;
        public readonly int Port;

        public Fake(string kind, params string[] more)
        {
            string dir = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(dir, "tests", "fake-model-server.js")))
                dir = Path.GetDirectoryName(dir) ?? throw new FileNotFoundException("fake-model-server.js");
            var info = new ProcessStartInfo(ProgPath.Find("node") ?? throw new FileNotFoundException("node"))
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            foreach (var a in new[] { Path.Combine(dir, "tests", "fake-model-server.js"), kind }.Concat(more))
                info.ArgumentList.Add(a);
            process = Process.Start(info);
            Port = int.Parse(process.StandardOutput.ReadLine());
        }

        public LocalServer Look()
        {
            return LocalProbe.Look(Port, CancellationToken.None).GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(3000))
                process.Kill();
            process.Dispose();
        }
    }

    static LocalStart Start(string agent, string server = "ollama", int port = 11434, string model = "qwen3.5:9b", int context = 65536)
    {
        return new LocalStart
        {
            Agent = agent,
            Server = server,
            Port = port,
            Model = model,
            Context = context,
        };
    }

    static string Check(LocalStart start, bool load = true)
    {
        return LocalProbe.Check(start, load, CancellationToken.None).GetAwaiter().GetResult();
    }

    static LocalRoute Route(string message, bool ticket = false, bool record = false, bool fromApp = true)
    {
        using var d = JsonDocument.Parse(message);
        return LocalModels.Route(d.RootElement, ticket, record, fromApp);
    }

    static string Run(string program, params string[] arguments)
    {
        var info = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in arguments)
            info.ArgumentList.Add(a);
        // what a user could have set before
        info.Environment["ANTHROPIC_API_KEY"] = "real-key";
        info.Environment["CLAUDE_CODE_USE_BEDROCK"] = "1";
        info.Environment["NO_PROXY"] = "intern.example";
        using var p = Process.Start(info);
        string text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text;
    }

    static string Shell(string script)
    {
        return Os.Mac
            ? Run("/bin/zsh", "-f", "-c", script)
            : Run(
                Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                "-NoProfile",
                "-EncodedCommand",
                Convert.ToBase64String(Encoding.Unicode.GetBytes(script))
            );
    }

    static string Variables(LocalStart s)
    {
        return Os.Mac ? LocalModels.ShellVariables(s, false) : LocalModels.PowerShellVariables(s);
    }

    static string PrintVariables(params string[] names)
    {
        return string.Join(
            ";",
            names.Select(n => Os.Mac ? "echo \"" + n + "=[$" + n + "]\"" : "[Console]::WriteLine('" + n + "=['+$env:" + n + "+']')")
        );
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        Servers(T);
        Rules(T);
        Starts(T);
        Texts(T);
    }

    static void Servers(Action<string, Func<bool>> T)
    {
        using (var fake = new Fake("ollama"))
        {
            var s = fake.Look();
            LocalModel M(string name)
            {
                return LocalModels.Find(s.Models, name);
            }
            T("ollama: recognised by its answer", () => s.State == "ok" && s.Kind == "ollama");
            T(
                "ollama: cloud and embedding models are left out",
                () => string.Join(",", s.Models.Select(m => m.Name)) == "qwen3.5:9b,gemma4:e4b,tiny-chat:1b"
            );
            T("ollama: context it will be served with", () => M("qwen3.5:9b").Context == 65536 && M("qwen3.5:9b").MaxContext == 262144);
            T("ollama: the largest context is not taken for the one in use", () => M("gemma4:e4b").Context == 0);
            T("ollama: tools", () => M("gemma4:e4b").Tools == true && M("tiny-chat:1b").Tools == false);
            T("check: a model without tools", () => Check(Start("opencode", port: fake.Port, model: "tiny-chat:1b")) == "tools");
            T("check: a model that is not there", () => Check(Start("opencode", port: fake.Port, model: "gone:1b")) == "gone");
            T("check: another program than before", () => Check(Start("opencode", "lmstudio", fake.Port)) == "down");
            var small = Start("opencode", port: fake.Port, model: "gemma4:e4b", context: 0);
            T("check: a restart loads nothing", () => Check(small, false) == null && small.Context == 0);
            T("check: loading tells the real context", () => Check(small) == null && small.Context == 4096);
        }
        using (var fake = new Fake("lmstudio"))
        {
            var s = fake.Look();
            T("lm studio: recognised", () => s.Kind == "lmstudio" && s.Models.Count == 2);
            T(
                "lm studio: context only of a loaded model",
                () => s.Models[0].Context == 4096 && s.Models[1].Context == 0 && s.Models[1].MaxContext == 131072
            );
        }
        using (var fake = new Fake("llamacpp"))
        {
            var m = fake.Look().Models.Single();
            T("llama.cpp: a path shows as a file name", () => m.Label == "my-model-Q4_K_M.gguf" && !LocalModels.NameOk(m.Name));
            T("llama.cpp: context and tools", () => m.Context == 32768 && m.Tools == true && m.Size == 2000000000);
        }
        using (var fake = new Fake("hostile"))
        {
            var s = fake.Look();
            T(
                "hostile names: listed, never startable",
                () => s.State == "ok" && s.Models.Count >= 6 && s.Models.All(m => !LocalModels.NameOk(m.Name))
            );
            T("hostile names: labels are short and plain", () => s.Models.All(m => m.Label.Length <= 128 && !m.Label.Any(char.IsControl)));
        }
        using (var fake = new Fake("key"))
            T("a server that asks for a key", () => fake.Look().State == "key");
        using (var fake = new Fake("website"))
            T("some other program", () => fake.Look().State == "other");
        using (var fake = new Fake("broken"))
            T("half an answer", () => fake.Look().State == "other");
        using (var target = new Fake("ollama"))
        using (var fake = new Fake("redirect", "0", target.Port.ToString()))
            T("a redirect is not followed", () => fake.Look().State == "other");
        foreach (var kind in new[] { "silent", "endless" })
            using (var fake = new Fake(kind))
                T(
                    kind + " server: given up after a moment",
                    () =>
                    {
                        var clock = Stopwatch.StartNew();
                        return fake.Look().Kind == null && clock.ElapsedMilliseconds < 6000;
                    }
                );
        T("nothing there", () => LocalProbe.FindAll(new[] { 1 }, CancellationToken.None).GetAwaiter().GetResult().Count == 0);
    }

    static void Rules(Action<string, Func<bool>> T)
    {
        string P(string agent, string server, int port, string model, bool? tools = null)
        {
            return LocalModels.Problem(agent, server, port, model, tools);
        }
        T(
            "names: the usual ones",
            () => new[] { "qwen3.5:9b", "google/gemma-4", "hf.co/a/b:Q4", "My model (4 bit)" }.All(LocalModels.NameOk)
        );
        T(
            "names: refused",
            () =>
                new[]
                {
                    "",
                    null,
                    " a",
                    "-m",
                    "a'b",
                    "a\"b",
                    "a$b",
                    "a`b",
                    "a;b",
                    "a|b",
                    "a&b",
                    "a%b",
                    "a\\b",
                    "a\n",
                    new string('a', 129),
                }.All(n => !LocalModels.NameOk(n))
        );
        T(
            "claude: names it would take for its own models",
            () => P("claude", "ollama", 1, "opus") == "claudeName" && P("claude", "ollama", 1, "x/Claude-like") == "claudeName"
        );
        T("codex: not with llama.cpp", () => P("codex", "llamacpp", 9931, "m") == "codexServer");
        T(
            "codex: only on the usual port",
            () => P("codex", "ollama", 11435, "m") == "codexPort" && P("codex", "ollama", 11434, "m") == null
        );
        T("codex: one plain word", () => P("codex", "ollama", 11434, "a b") == "codexName");
        T("no tools", () => P("opencode", "ollama", 1, "m", false) == "tools" && P("opencode", "ollama", 1, "m") == null);
        T(
            "unknown agent, server or port",
            () =>
                P("aider", "ollama", 1, "m") == "agent"
                && P("claude", "x", 1, "m") == "server"
                && P("claude", "ollama", 70000, "m") == "server"
        );
        T(
            "context limits",
            () =>
                LocalModels.ContextProblem(0) == "unknown"
                && LocalModels.ContextProblem(24999) == "context"
                && LocalModels.ContextProblem(25000) == null
        );
        T(
            "a claude command that skips questions",
            () =>
                LocalModels.SkipsQuestions("claude --dangerously-skip-permissions")
                && LocalModels.SkipsQuestions("claude --permission-mode bypassPermissions")
                && !LocalModels.SkipsQuestions("claude")
        );
    }

    static void Starts(Action<string, Func<bool>> T)
    {
        const string Id = "11111111-2222-3333-4444-555555555555";
        T("route: a usual session", () => Route("{}") == LocalRoute.NotLocal && Route("{\"local\":null}") == LocalRoute.NotLocal);
        T("route: a new session with an old number is not local", () => Route("{}", record: true) == LocalRoute.NotLocal);
        T("route: a ticket starts", () => Route("{\"local\":\"t\"}", ticket: true) == LocalRoute.Start);
        T("route: an invented ticket is refused", () => Route("{\"local\":\"t\"}") == LocalRoute.Refuse);
        T("route: details instead of a ticket are refused", () => Route("{\"local\":{\"model\":\"m\"}}") == LocalRoute.Refuse);
        T("route: never from another page", () => Route("{\"local\":\"t\"}", ticket: true, fromApp: false) == LocalRoute.Refuse);
        T("route: a restart is checked", () => Route("{\"local\":true,\"restart\":true}", record: true) == LocalRoute.Check);
        T(
            "route: a restart stays local when the page forgot it",
            () => Route("{\"restart\":true,\"args\":\"--resume " + Id + "\"}", record: true) == LocalRoute.Check
        );
        T("route: a restart without a record starts nothing", () => Route("{\"local\":true,\"restart\":true}") == LocalRoute.Refuse);
        foreach (
            var extra in new[]
            {
                "\"cmd\":\"calc\"",
                "\"typed\":\"claude\"",
                "\"lopts\":{}",
                "\"args\":\"--dangerously-skip-permissions\"",
                "\"args\":\"--model opus\"",
                "\"args\":\"--resume " + Id + " --model opus\"",
            }
        )
            T("route: refused with " + extra, () => Route("{\"local\":\"t\"," + extra + "}", true, true) == LocalRoute.Refuse);

        var tickets = new LocalTickets();
        string first = tickets.Add(Start("claude"), 0);
        T("ticket: once", () => tickets.Take(first, 1000)?.Agent == "claude" && tickets.Take(first, 1000) == null);
        string late = tickets.Add(Start("claude"), 0);
        T("ticket: not after a minute", () => tickets.Take(late, 60001) == null && tickets.Take(null, 0) == null);

        T(
            "records: written and read",
            () =>
            {
                var r = LocalModels.ReadRecords(LocalModels.WriteRecords(new Dictionary<int, LocalStart> { [7] = Start("codex") }));
                return r.Count == 1 && r[7].Agent == "codex" && r[7].Model == "qwen3.5:9b" && r[7].Port == 11434 && r[7].Context == 65536;
            }
        );
        T(
            "records: changed ones are dropped",
            () =>
                LocalModels
                    .ReadRecords(
                        "{\"1\":{\"Agent\":\"claude\",\"Server\":\"ollama\",\"Port\":1,\"Model\":\"a';calc\"},\"x\":{},\"2\":5,"
                            + "\"3\":{\"Agent\":\"calc\",\"Server\":\"ollama\",\"Port\":1,\"Model\":\"a\"}}"
                    )
                    .Count == 0
                && LocalModels.ReadRecords("[]").Count == 0
                && LocalModels.ReadRecords(null).Count == 0
        );
    }

    static void Texts(Action<string, Func<bool>> T)
    {
        var claude = LocalModels.Variables(Start("claude"));
        T(
            "claude: the token always goes with the address",
            () => claude["ANTHROPIC_BASE_URL"] == Address && claude["ANTHROPIC_AUTH_TOKEN"].Length > 0
        );
        T(
            "claude: every model name is the local one",
            () =>
                claude.Where(v => v.Key.EndsWith("MODEL", StringComparison.Ordinal)).All(v => v.Value == "qwen3.5:9b")
                && claude.Count(v => v.Key.EndsWith("MODEL", StringComparison.Ordinal)) == 7
        );
        T(
            "claude: real context, a quarter for the answer",
            () => claude["CLAUDE_CODE_MAX_CONTEXT_TOKENS"] == "65536" && claude["CLAUDE_CODE_MAX_OUTPUT_TOKENS"] == "8192"
        );
        T(
            "claude: unknown context is taken as small",
            () => LocalModels.Variables(Start("claude", context: 0))["CLAUDE_CODE_MAX_CONTEXT_TOKENS"] == "32000"
        );
        T(
            "claude: saved logins and other providers are removed",
            () =>
                new[] { "ANTHROPIC_API_KEY", "CLAUDE_CODE_OAUTH_TOKEN", "ANTHROPIC_CUSTOM_HEADERS", "CLAUDE_CODE_USE_BEDROCK" }.All(n =>
                    LocalModels.Removed(Start("claude")).Contains(n)
                )
        );
        T(
            "variables are not made for a refused name",
            () =>
            {
                try
                {
                    LocalModels.Variables(Start("claude", model: "a'b"));
                    return false;
                }
                catch (ArgumentException)
                {
                    return true;
                }
            }
        );

        var config = JsonDocument.Parse(LocalModels.Variables(Start("opencode", model: "a/b c"))["OPENCODE_CONFIG_CONTENT"]).RootElement;
        T("opencode: model", () => config.GetProperty("model").GetString() == "chilli-local/a/b c");
        T(
            "opencode: address and limits",
            () =>
            {
                var p = config.GetProperty("providers").GetProperty("chilli-local");
                return p.GetProperty("settings").GetProperty("baseURL").GetString() == Address + "/v1"
                    && p.GetProperty("models").GetProperty("a/b c").GetProperty("limit").GetProperty("context").GetInt32() == 65536;
            }
        );
        T(
            "opencode: no other provider, and it asks first",
            () =>
                config.GetProperty("policies")[0].GetRawText() == "{\"action\":\"provider.use\",\"resource\":\"*\",\"effect\":\"deny\"}"
                && config.GetProperty("permissions").EnumerateArray().All(x => x.GetProperty("effect").GetString() == "ask")
        );
        T(
            "codex: a named model, never without questions",
            () =>
                LocalModels.PowerShellCommand(Start("codex"))
                == "codex --oss --local-provider ollama -m qwen3.5:9b --ask-for-approval on-request --sandbox workspace-write"
        );

        T(
            "in the shell: set, removed and added to the proxy list",
            () =>
            {
                string said = Shell(
                    Variables(Start("claude", model: "My model (4 bit)"))
                        + PrintVariables(
                            "ANTHROPIC_BASE_URL",
                            "ANTHROPIC_AUTH_TOKEN",
                            "ANTHROPIC_MODEL",
                            "ANTHROPIC_API_KEY",
                            "CLAUDE_CODE_USE_BEDROCK",
                            "NO_PROXY"
                        )
                );
                return new[]
                {
                    "ANTHROPIC_BASE_URL=[" + Address + "]",
                    "ANTHROPIC_AUTH_TOKEN=[chilli-local]",
                    "ANTHROPIC_MODEL=[My model (4 bit)]",
                    "ANTHROPIC_API_KEY=[]",
                    "CLAUDE_CODE_USE_BEDROCK=[]",
                    "NO_PROXY=[intern.example,127.0.0.1,localhost]",
                }.All(said.Contains);
            }
        );
        T(
            "in the shell: the built-in engine's key, and never an empty one",
            () =>
            {
                string before = LocalModels.KeyFile,
                    file = Path.Combine(Path.GetTempPath(), "chilli key's " + Guid.NewGuid().ToString("N"));
                string Said()
                {
                    return Shell(Variables(Start("claude", LocalModels.BuiltIn)) + PrintVariables("ANTHROPIC_AUTH_TOKEN"));
                }
                try
                {
                    LocalModels.KeyFile = file;
                    bool gone = Said().Contains("ANTHROPIC_AUTH_TOKEN=[chilli-local]");
                    File.WriteAllText(file, "");
                    bool empty = Said().Contains("ANTHROPIC_AUTH_TOKEN=[chilli-local]");
                    File.WriteAllText(file, "abc123");
                    return gone && empty && Said().Contains("ANTHROPIC_AUTH_TOKEN=[abc123]");
                }
                finally
                {
                    LocalModels.KeyFile = before;
                    File.Delete(file);
                }
            }
        );
        T(
            "in the shell: the OpenCode settings arrive as they are",
            () =>
                Shell(Variables(Start("opencode")) + PrintVariables("OPENCODE_CONFIG_CONTENT"))
                    .Contains("[" + LocalModels.Variables(Start("opencode"))["OPENCODE_CONFIG_CONTENT"] + "]")
        );
        foreach (
            var (version, starts) in new[]
            {
                ("2.0.3", true),
                ("opencode v2.1.0", true),
                ("1.19.3", false),
                ("v1.2.0", false),
                ("0.9.1", false),
            }
        )
            T(
                "opencode " + version + (starts ? " starts" : " is too old"),
                () =>
                {
                    string fake = Os.Mac
                            ? "opencode(){ if [ \"$1\" = --version ]; then echo '" + version + "'; else echo \"ran $*\"; fi; }; "
                            : "function opencode{if($args[0] -eq '--version'){'" + version + "'}else{\"ran $args\"}}; ",
                        said = Shell(
                            fake
                                + (
                                    Os.Mac
                                        ? LocalModels.ShellCommand(Start("opencode"), false)
                                        : LocalModels.PowerShellCommand(Start("opencode"))
                                )
                        );
                    return starts ? said.Contains("ran --standalone") : !said.Contains("ran ");
                }
            );
    }
}
