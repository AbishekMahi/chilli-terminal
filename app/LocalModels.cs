using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Models that run on this computer (Ollama, LM Studio, llama.cpp): reads what these programs answer, decides whether an agent
// can work with a model, and builds the variables that point one session at it. No network and no window code; asking the
// programs is in LocalProbe.cs, the window side in LocalHost.cs. Tested in tests/cs/LocalModelTests.cs.

sealed class LocalModel
{
    public string Name; // what the server wants to be asked for
    public string Key; // the lasting name, when a loaded copy has another one (LM Studio)
    public string Label;
    public long Size;
    public bool? Tools; // null = the server does not say
    public int Context; // tokens in use now, 0 = not known
    public int MaxContext;
    public bool Loaded;
}

// What one local session was started with. Saved per session, so a restart uses the same model or nothing.
sealed class LocalStart
{
    public string Agent { get; set; }
    public string Server { get; set; }
    public int Port { get; set; }
    public string Model { get; set; }
    public int Context { get; set; }

    public LocalStart Copy()
    {
        return (LocalStart)MemberwiseClone();
    }
}

enum LocalRoute
{
    NotLocal,
    Start,
    Check,
    Refuse,
}

static class LocalModels
{
    public const string Ollama = "ollama",
        LmStudio = "lmstudio",
        LlamaCpp = "llamacpp",
        BuiltIn = "chilli"; // the engine of Chilli itself (EngineRun.cs)
    public const int MaxModels = 200,
        MaxNameLength = 128;

    // LM Studio names 25k as the least an agent needs, Ollama recommends 64k
    public const int MinContext = 25000;

    // told to the agent when the server does not say: low, so that it shortens the conversation early
    const int AssumedContext = 32000;
    const int MaxOutputTokens = 8192;

    // the agents ask for a token; this one only fills the field, so that no saved login is used
    const string DummyToken = "chilli-local";
    const string OpenCodeProvider = "chilli-local";

    // The built-in engine asks for a key. A session reads it from this file, so that it is on no command line
    public static string KeyFile;
    const string KeyVariable = "CHILLI_ENGINE_KEY";

    // ---------------- answers of the servers ----------------
    static JsonElement? Parse(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json ?? "");
            return d.RootElement.ValueKind == JsonValueKind.Object ? d.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static JsonElement Field(JsonElement o, string name)
    {
        return o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) ? v : default;
    }

    static string Text(JsonElement o, string name)
    {
        var v = Field(o, name);
        return v.ValueKind == JsonValueKind.String ? Read(v) : "";
    }

    static string Read(JsonElement text)
    {
        try
        {
            return text.GetString();
        }
        catch (InvalidOperationException)
        {
            return ""; // half of a surrogate pair: not a text
        }
    }

    static long Number(JsonElement o, string name)
    {
        var v = Field(o, name);
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) && n > 0 ? n : 0;
    }

    static int Tokens(JsonElement o, string name)
    {
        return (int)Math.Min(Number(o, name), int.MaxValue);
    }

    static bool? Flag(JsonElement o, string name)
    {
        var v = Field(o, name);
        return v.ValueKind == JsonValueKind.True ? true
            : v.ValueKind == JsonValueKind.False ? false
            : null;
    }

    static IEnumerable<JsonElement> Items(JsonElement? o, string name)
    {
        var v = o == null ? default : Field(o.Value, name);
        return v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Take(MaxModels) : Enumerable.Empty<JsonElement>();
    }

    static string ShortLabel(string text)
    {
        return TextClean.Clean(text ?? "", MaxNameLength).Trim();
    }

    public static bool IsOllama(string versionJson)
    {
        var o = Parse(versionJson);
        return o != null && Text(o.Value, "version").Length > 0;
    }

    // /api/tags. Models that run on somebody else's computer are left out. null = not an answer of Ollama
    public static List<LocalModel> OllamaTags(string json)
    {
        var o = Parse(json);
        if (o == null || Field(o.Value, "models").ValueKind != JsonValueKind.Array)
            return null;
        var models = new List<LocalModel>();
        foreach (var m in Items(o, "models"))
        {
            string name = Text(m, "name");
            if (name.Length == 0)
                name = Text(m, "model");
            if (name.Length == 0 || IsCloud(m, name))
                continue;
            var model = new LocalModel
            {
                Name = name,
                Key = name,
                Label = ShortLabel(name),
                Size = Number(m, "size"),
            };
            if (Capabilities(m, model))
                models.Add(model);
        }
        return models;
    }

    static bool IsCloud(JsonElement m, string name)
    {
        return Text(m, "remote_host").Length > 0
            || Text(m, "remote_model").Length > 0
            || name.EndsWith("cloud", StringComparison.OrdinalIgnoreCase);
    }

    // false = the model cannot write text at all (embeddings, pictures)
    static bool Capabilities(JsonElement o, LocalModel model)
    {
        var list = Field(o, "capabilities");
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            return true;
        var names = list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(Read).ToList();
        model.Tools = names.Contains("tools");
        return names.Contains("completion") || model.Tools == true;
    }

    // /api/show of one model. false = leave this model out
    public static bool OllamaShow(LocalModel model, string json)
    {
        var o = Parse(json);
        if (o == null)
            return true;
        if (IsCloud(o.Value, model.Name))
            return false;
        var info = Field(o.Value, "model_info");
        string family = Text(info, "general.architecture");
        if (family.Length > 0)
            model.MaxContext = Tokens(info, family + ".context_length");
        if (model.Context == 0)
            model.Context = Tokens(o.Value, "serving_context_length");
        return Capabilities(o.Value, model);
    }

    // /api/ps: the loaded models with the context they really have
    public static void OllamaLoaded(List<LocalModel> models, string json)
    {
        foreach (var m in Items(Parse(json), "models"))
        {
            var model = Find(models, Text(m, "name"));
            if (model == null)
                continue;
            model.Loaded = true;
            model.Context = Tokens(m, "context_length");
        }
    }

    // /api/v1/models. null = not an answer of LM Studio
    public static List<LocalModel> LmStudioModels(string json)
    {
        var o = Parse(json);
        if (o == null || Field(o.Value, "models").ValueKind != JsonValueKind.Array)
            return null;
        var models = new List<LocalModel>();
        foreach (var m in Items(o, "models"))
        {
            string key = Text(m, "key");
            if (key.Length == 0 || Text(m, "type") != "llm")
                continue;
            var loaded = Items(m, "loaded_instances").FirstOrDefault();
            string id = Text(loaded, "id");
            models.Add(
                new LocalModel
                {
                    Name = id.Length > 0 ? id : key,
                    Key = key,
                    Label = ShortLabel(Text(m, "display_name").Length > 0 ? Text(m, "display_name") : key),
                    Size = Number(m, "size_bytes"),
                    Tools = Flag(Field(m, "capabilities"), "trained_for_tool_use"),
                    Context = Tokens(Field(loaded, "config"), "context_length"),
                    MaxContext = Tokens(m, "max_context_length"),
                    Loaded = id.Length > 0,
                }
            );
        }
        return models;
    }

    // /v1/models. null = not an answer of llama.cpp (many programs speak this format; it names itself in "owned_by")
    public static List<LocalModel> LlamaModels(string json)
    {
        var o = Parse(json);
        if (o == null || !Items(o, "data").Any(m => Text(m, "owned_by") == "llamacpp"))
            return null;
        var models = new List<LocalModel>();
        foreach (var m in Items(o, "data"))
        {
            string name = Text(m, "id"),
                state = Text(Field(m, "status"), "value");
            if (name.Length == 0 || state == "downloading" || state == "incomplete")
                continue;
            var meta = Field(m, "meta");
            models.Add(
                new LocalModel
                {
                    Name = name,
                    Key = name,
                    Label = ShortLabel(LooksLikePath(name) ? name.Substring(name.LastIndexOfAny(new[] { '\\', '/' }) + 1) : name),
                    Size = Number(meta, "size"),
                    Context = Tokens(m, "context_length"),
                    MaxContext = Tokens(meta, "n_ctx_train"),
                    Loaded = state.Length == 0 || state == "loaded",
                }
            );
        }
        return models;
    }

    static bool LooksLikePath(string name)
    {
        return name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase);
    }

    // /props of a server with one model. A missing "supports tools" is no "no": llama.cpp has a general way to call tools
    public static void LlamaProps(LocalModel model, string json)
    {
        var o = Parse(json);
        if (o == null)
            return;
        var caps = Field(o.Value, "chat_template_caps");
        if (Flag(caps, "supports_tools") == true || Flag(caps, "supports_tool_calls") == true)
            model.Tools = true;
        if (model.Context == 0)
            model.Context = Tokens(Field(o.Value, "default_generation_settings"), "n_ctx");
    }

    public static LocalModel Find(List<LocalModel> models, string name)
    {
        return models?.FirstOrDefault(m => m.Name == name) ?? models?.FirstOrDefault(m => m.Key == name);
    }

    // ---------------- can this agent use this model? ----------------
    static readonly Regex SafeName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9 ._:/@+()-]*\z");

    // Codex gets the name as a word of its command line
    static readonly Regex PlainName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._:/-]*\z");

    // Claude Code takes these words for one of its own models
    static readonly HashSet<string> ClaudeAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "default",
        "best",
        "inherit",
        "opus",
        "sonnet",
        "haiku",
        "fable",
        "opusplan",
    };

    public static bool NameOk(string name)
    {
        return name != null && name.Length <= MaxNameLength && SafeName.IsMatch(name);
    }

    public static int DefaultPort(string server)
    {
        return server == Ollama ? 11434
            : server == LmStudio ? 1234
            : server == BuiltIn ? 1 // the real port is known once the engine runs
            : 9931;
    }

    // why this agent cannot start with this model, as a short code (the page has the sentences), or null
    public static string Problem(string agent, string server, int port, string model, bool? tools)
    {
        if (server != Ollama && server != LmStudio && server != LlamaCpp && server != BuiltIn || port < 1 || port > 65535)
            return "server";
        if (!NameOk(model))
            return "name";
        if (tools == false)
            return "tools";
        switch (agent)
        {
            case "opencode":
                return null;
            case "codex":
                return server == LlamaCpp || server == BuiltIn ? "codexServer"
                    : port != DefaultPort(server) ? "codexPort"
                    : !PlainName.IsMatch(model) ? "codexName"
                    : null;
            case "claude":
                return ClaudeAliases.Contains(model) || model.Contains("claude", StringComparison.OrdinalIgnoreCase) ? "claudeName" : null;
            default:
                return "agent";
        }
    }

    public static string ContextProblem(int context)
    {
        return context <= 0 ? "unknown"
            : context < MinContext ? "context"
            : null;
    }

    // ---------------- which starts are local ----------------
    static readonly Regex ResumeOnly = new Regex(@"^(--resume [0-9A-Fa-f-]{36})?\z");

    // What to do with a "new" message of the page. "local" is a one-time ticket for the first start and true after that. A
    // session with a saved record stays local, whatever the message says. Anything unclear is refused, never started without.
    public static LocalRoute Route(JsonElement message, bool ticketOk, bool hasRecord, bool fromApp)
    {
        var local = Field(message, "local");
        bool asked = local.ValueKind != JsonValueKind.Undefined && local.ValueKind != JsonValueKind.Null,
            restart = Flag(message, "restart") == true;
        if (!asked && !(restart && hasRecord))
            return LocalRoute.NotLocal;
        bool extras =
            Text(message, "cmd").Length > 0
            || Text(message, "typed").Length > 0
            || Field(message, "lopts").ValueKind != JsonValueKind.Undefined
            || !ResumeOnly.IsMatch(Text(message, "args"));
        if (!fromApp || extras)
            return LocalRoute.Refuse;
        if (local.ValueKind == JsonValueKind.String && ticketOk)
            return LocalRoute.Start;
        return hasRecord ? LocalRoute.Check : LocalRoute.Refuse;
    }

    // a command the user set for Claude Code that switches its questions off
    public static bool SkipsQuestions(string command)
    {
        return Regex.IsMatch(command ?? "", "skip-permissions|bypassPermissions", RegexOptions.IgnoreCase);
    }

    // ---------------- saved records ----------------
    public static Dictionary<int, LocalStart> ReadRecords(string json)
    {
        var records = new Dictionary<int, LocalStart>();
        var o = Parse(json);
        if (o == null)
            return records;
        foreach (var p in o.Value.EnumerateObject())
        {
            var s = new LocalStart
            {
                Agent = Text(p.Value, "Agent"),
                Server = Text(p.Value, "Server"),
                Port = Tokens(p.Value, "Port"),
                Model = Text(p.Value, "Model"),
                Context = Tokens(p.Value, "Context"),
            };
            if (int.TryParse(p.Name, out int id) && id > 0 && Problem(s.Agent, s.Server, s.Port, s.Model, null) == null)
                records[id] = s;
        }
        return records;
    }

    public static string WriteRecords(Dictionary<int, LocalStart> records)
    {
        return JsonSerializer.Serialize(records.ToDictionary(r => r.Key.ToString(), r => r.Value));
    }

    // ---------------- variables and command of one session ----------------
    public const string ClaudeOptions = " --permission-mode default";
    public const string OpenCodeTooOld = "This OpenCode is too old for local models in Chilli. Update OpenCode, then start again.";

    // Logins, other providers and other addresses: removed, so nothing saved elsewhere can reach the local program or lead away
    static readonly string[] ClaudeRemoved =
    {
        "ANTHROPIC_API_KEY",
        "ANTHROPIC_CUSTOM_HEADERS",
        "CLAUDE_CODE_OAUTH_TOKEN",
        "CLAUDE_CODE_USE_BEDROCK",
        "CLAUDE_CODE_USE_VERTEX",
        "CLAUDE_CODE_USE_FOUNDRY",
        "CLAUDE_CODE_USE_ANTHROPIC_AWS",
        "CLAUDE_CODE_USE_ANTHROPIC_GOOGLE_CLOUD",
        "CLAUDE_CODE_USE_MANTLE",
        "CLAUDE_CODE_USE_GATEWAY",
    };
    static readonly string[] OpenCodeRemoved = { "OPENCODE_PERMISSION" };
    static readonly string[] CodexRemoved = { "CODEX_OSS_BASE_URL", "CODEX_OSS_PORT", "OPENAI_API_KEY", "CODEX_API_KEY" };

    public static string[] Removed(LocalStart s)
    {
        return s.Agent == "claude" ? ClaudeRemoved
            : s.Agent == "opencode" ? OpenCodeRemoved
            : CodexRemoved;
    }

    static string Number(int n)
    {
        return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static Dictionary<string, string> Variables(LocalStart s)
    {
        if (Problem(s.Agent, s.Server, s.Port, s.Model, null) != null)
            throw new ArgumentException("not a local start");
        string address = "http://127.0.0.1:" + Number(s.Port);
        int context = s.Context > 0 ? s.Context : AssumedContext,
            output = Math.Min(context / 4, MaxOutputTokens);
        if (s.Agent == "opencode")
            return new Dictionary<string, string>
            {
                ["OPENCODE_CONFIG_CONTENT"] = OpenCodeConfig(address, s.Model, context, output, s.Server == BuiltIn),
            };
        if (s.Agent == "codex")
            return new Dictionary<string, string>();
        // The token always goes with the address: with the address alone Claude Code would send the saved claude.ai login to it
        var v = new Dictionary<string, string>
        {
            ["ANTHROPIC_BASE_URL"] = address,
            ["ANTHROPIC_AUTH_TOKEN"] = DummyToken,
            ["CLAUDE_CODE_MAX_CONTEXT_TOKENS"] = Number(context),
            ["CLAUDE_CODE_MAX_OUTPUT_TOKENS"] = Number(output),
            ["CLAUDE_CODE_PROVIDER_MANAGED_BY_HOST"] = "1", // the user's settings files cannot point it elsewhere
            ["CLAUDE_CODE_ATTRIBUTION_HEADER"] = "0", // the start of the prompt stays the same, so servers can reuse it
            ["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1",
            ["ENABLE_CLAUDEAI_MCP_SERVERS"] = "false",
        };
        foreach (
            var name in new[]
            {
                "ANTHROPIC_MODEL",
                "ANTHROPIC_DEFAULT_MODEL",
                "ANTHROPIC_DEFAULT_OPUS_MODEL",
                "ANTHROPIC_DEFAULT_SONNET_MODEL",
                "ANTHROPIC_DEFAULT_HAIKU_MODEL",
                "ANTHROPIC_DEFAULT_FABLE_MODEL",
                "CLAUDE_CODE_SUBAGENT_MODEL",
            }
        )
            v[name] = s.Model;
        return v;
    }

    // OpenCode 2. Only this provider may be used, and it asks before it edits or runs something (its own default is not to ask)
    static string OpenCodeConfig(string address, string model, int context, int output, bool key)
    {
        object Rule(string action, string resource, string effect)
        {
            return new
            {
                action,
                resource,
                effect,
            };
        }
        return JsonSerializer.Serialize(
            new
            {
                model = OpenCodeProvider + "/" + model,
                providers = new Dictionary<string, object>
                {
                    [OpenCodeProvider] = new
                    {
                        name = "On this computer",
                        package = "@opencode/ai/providers/openai-compatible",
                        settings = key
                            ? (object)new { baseURL = address + "/v1", apiKey = "{env:" + KeyVariable + "}" }
                            : new { baseURL = address + "/v1" },
                        models = new Dictionary<string, object>
                        {
                            [model] = new
                            {
                                name = model,
                                limit = new { context, output },
                                capabilities = new { tools = true },
                            },
                        },
                    },
                },
                policies = new[] { Rule("provider.use", "*", "deny"), Rule("provider.use", OpenCodeProvider, "allow") },
                permissions = new[] { Rule("edit", "*", "ask"), Rule("shell", "*", "ask") },
            }
        );
    }

    // A proxy set for the whole computer must not see what goes to this computer itself
    const string Loopback = "127.0.0.1,localhost";

    public static string PowerShellVariables(LocalStart s)
    {
        var text = new StringBuilder();
        foreach (var name in Removed(s))
            text.Append("$env:" + name + "=$null; ");
        foreach (var v in Variables(s))
            text.Append("$env:" + v.Key + "=" + AgentStart.Q(v.Value) + "; ");
        if (s.Server == BuiltIn)
            text.Append(
                "$env:"
                    + KeyOf(s)
                    + "=(Get-Content -LiteralPath "
                    + AgentStart.Q(KeyFile)
                    + " -Raw).Trim(); "
                    + "if(-not $env:"
                    + KeyOf(s)
                    + "){$env:"
                    + KeyOf(s)
                    + "="
                    + AgentStart.Q(DummyToken)
                    + "}; "
            );
        return text + "$env:NO_PROXY=(@($env:NO_PROXY,'" + Loopback + "')|Where-Object{$_}) -join ','; ";
    }

    // Set after the user's own start files have run, because those may set the same names
    public static string ShellVariables(LocalStart s, bool fish)
    {
        var text = new StringBuilder();
        foreach (var name in Removed(s))
            text.Append((fish ? "set -e " : "unset ") + name + "; ");
        foreach (var v in Variables(s))
            text.Append((fish ? "set -gx " + v.Key + " " : "export " + v.Key + "=") + Os.ShQuote(v.Value) + "; ");
        if (s.Server == BuiltIn)
            text.Append(
                fish
                    ? "set -gx "
                        + KeyOf(s)
                        + " (cat "
                        + Os.ShQuote(KeyFile)
                        + "); test -n \"$"
                        + KeyOf(s)
                        + "\"; or set -gx "
                        + KeyOf(s)
                        + " "
                        + DummyToken
                        + "; "
                    : "export "
                        + KeyOf(s)
                        + "=\"$(cat "
                        + Os.ShQuote(KeyFile)
                        + ")\"; [ -n \"$"
                        + KeyOf(s)
                        + "\" ] || export "
                        + KeyOf(s)
                        + "="
                        + DummyToken
                        + "; "
            );
        foreach (var name in new[] { "NO_PROXY", "no_proxy" })
            text.Append(
                fish
                    ? "set -gx " + name + " (string join , -- $" + name + " " + Loopback + "); "
                    : "export " + name + "=\"${" + name + ":+$" + name + ",}" + Loopback + "\"; "
            );
        return text.ToString();
    }

    // the variable that carries the key of the built-in engine to this agent
    static string KeyOf(LocalStart s)
    {
        if (string.IsNullOrEmpty(KeyFile))
            throw new InvalidOperationException("no key file");
        return s.Agent == "claude" ? "ANTHROPIC_AUTH_TOKEN" : KeyVariable;
    }

    static string CodexCommand(LocalStart s)
    {
        return "codex --oss --local-provider " + s.Server + " -m " + s.Model + " --ask-for-approval on-request --sandbox workspace-write";
    }

    // the first command of an OpenCode or Codex session (Claude Code is built with its other options in BuildCommand)
    public static string PowerShellCommand(LocalStart s)
    {
        if (s.Agent == "codex")
            return CodexCommand(s);
        return "$chilliVersion=(opencode --version 2>$null | Out-String).Trim().Split()[-1]\n"
            + "if($chilliVersion -match '^v?[01]\\.'){Write-Host "
            + AgentStart.Q(OpenCodeTooOld)
            + " -ForegroundColor Yellow}else{opencode --standalone}";
    }

    public static string ShellCommand(LocalStart s, bool fish)
    {
        if (s.Agent == "codex")
            return CodexCommand(s);
        string say = "echo " + Os.ShQuote(OpenCodeTooOld),
            version = "opencode --version 2>/dev/null | tail -n 1";
        return fish
            ? "if " + version + " | string match -qr '(^|\\s)v?[01]\\.'; " + say + "; else; opencode --standalone; end"
            : "if " + version + " | grep -Eq '(^|[[:space:]])v?[01][.]'; then " + say + "; else opencode --standalone; fi";
    }
}

// A checked start waits here for the page to open its session: used once, for a short time. The page never sends the details
// themselves, so a message with invented ones starts nothing.
sealed class LocalTickets
{
    const long LifetimeMs = 60000;
    const int MaxWaiting = 8;
    readonly Dictionary<string, (LocalStart start, long until)> waiting = new Dictionary<string, (LocalStart, long)>();

    public string Add(LocalStart start, long now)
    {
        foreach (var old in waiting.Where(w => w.Value.until < now).Select(w => w.Key).ToList())
            waiting.Remove(old);
        if (waiting.Count >= MaxWaiting)
            waiting.Clear();
        string ticket = Guid.NewGuid().ToString("N");
        waiting[ticket] = (start, now + LifetimeMs);
        return ticket;
    }

    public LocalStart Take(string ticket, long now)
    {
        return ticket != null && waiting.Remove(ticket, out var w) && w.until >= now ? w.start : null;
    }
}
