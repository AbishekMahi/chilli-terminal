using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// The user's own AI services and web search for the chat: what is saved, which addresses are allowed, and what a service is asked.
// These keys are the chat's own; the project keys (VaultCore.cs) are something else. Requests: ChatRemote.cs.
sealed class ChatService
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Url { get; set; } // as ChatServices.Address gives it, without a slash at the end
    public string Key { get; set; } = ""; // "" = the service wants none
    public List<string> Models { get; set; } = new List<string>();
}

sealed class ChatWebChoice
{
    public string Provider { get; set; } = ""; // "free", "tavily", "brave", "searxng", "" = not set up
    public string Tavily { get; set; } = "";
    public string Brave { get; set; } = "";
    public string Url { get; set; } = ""; // of SearXNG
    public bool Always { get; set; } // new chats start with the globe on
}

sealed class ChatServiceData
{
    public List<ChatService> Services { get; set; } = new List<ChatService>();
    public ChatWebChoice Web { get; set; } = new ChatWebChoice();
}

// A short code for the page, and what the service itself said, already cleaned
sealed class ChatServiceException : Exception
{
    public readonly string Code,
        Detail;

    public ChatServiceException(string code, string detail = "")
        : base(code)
    {
        Code = code;
        Detail = detail;
    }
}

static class ChatServices
{
    public const int MaxServices = 20,
        MaxModels = 30, // of one service, in the menu
        MaxModel = 200, // characters
        MaxName = 40,
        MaxKey = 4096,
        MaxUrl = 500;
    public static readonly string[] Providers = { "free", "tavily", "brave", "searxng" };
    static readonly Regex IdRe = new Regex("^[0-9a-f]{16}\\z");
    static readonly string[] HomeNames = { ".localhost", ".local", ".lan", ".internal", ".home.arpa" };

    // optional parts of a question; a service that does not know one gets the question without it
    static readonly string[] Optional =
    {
        "stream_options",
        "temperature",
        "top_p",
        "presence_penalty",
        "frequency_penalty",
        "seed",
        "stop",
        "response_format",
        "max_tokens",
        "max_completion_tokens",
    };

    public static string NewId()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
    }

    public static bool IdOk(string id)
    {
        return id != null && IdRe.IsMatch(id);
    }

    // It goes into a request and back to the page: one plain line
    public static bool ModelOk(string name)
    {
        return !string.IsNullOrWhiteSpace(name) && name.Length <= MaxModel && name == name.Trim() && TextClean.Clean(name, MaxModel) == name;
    }

    public static bool KeyOk(string key)
    {
        return key != null && key.Length <= MaxKey && key.All(c => c > ' ' && c <= '~');
    }

    // ---------------- addresses ----------------
    // An address text may be sent to: https, or http to this computer and the network at home. null = refused
    public static Uri Plain(string url)
    {
        url = (url ?? "").Trim();
        if (url.Length > MaxUrl || !Uri.TryCreate(url, UriKind.Absolute, out var u))
            return null;
        if (u.Host.Length == 0 || u.UserInfo.Length > 0 || u.Query.Length > 0 || u.Fragment.Length > 0 || url.Contains('\\'))
            return null;
        if (u.Scheme == Uri.UriSchemeHttps)
            return u;
        return u.Scheme == Uri.UriSchemeHttp && IsHome(u) ? u : null;
    }

    // As services write it in their manuals: with /v1, without it, or with the whole path of the chat. null = refused
    public static string Address(string url)
    {
        const string Whole = "/chat/completions";
        var u = Plain(url);
        if (u == null)
            return null;
        string text = u.GetLeftPart(UriPartial.Path).TrimEnd('/');
        if (text.EndsWith(Whole, StringComparison.OrdinalIgnoreCase))
            return text.Substring(0, text.Length - Whole.Length);
        return u.AbsolutePath == "/" ? text + "/v1" : text;
    }

    // By its name only. A name is checked again when it is connected (ChatRemote.cs)
    static bool IsHome(Uri u)
    {
        string host = u.DnsSafeHost.TrimEnd('.');
        if (IPAddress.TryParse(host, out var ip))
            return IsPrivate(ip);
        return !host.Contains('.') || HomeNames.Any(n => host.EndsWith(n, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip))
            return true;
        byte[] b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return ip.IsIPv6LinkLocal || (b[0] & 0xfe) == 0xfc;
        // the last one is used by private networks such as Tailscale
        return b[0] == 10 || b[0] == 172 && (b[1] & 0xf0) == 16 || b[0] == 192 && b[1] == 168 || b[0] == 100 && (b[1] & 0xc0) == 64;
    }

    // Whether text sent there stays on this computer
    public static bool IsHere(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsLoopback;
    }

    public static bool SamePlace(string a, string b)
    {
        return Uri.TryCreate(a, UriKind.Absolute, out var x)
            && Uri.TryCreate(b, UriKind.Absolute, out var y)
            && x.GetLeftPart(UriPartial.Authority) == y.GetLeftPart(UriPartial.Authority);
    }

    // ---------------- saving ----------------
    // given: what the page sent. An empty key means the saved one, but only for the same place: a changed address never gets it.
    // null = not usable; problem says why
    public static ChatService Merge(ChatServiceData data, ChatService given, out string problem)
    {
        var old = data.Services.FirstOrDefault(s => s.Id == given.Id);
        string url = Address(given.Url);
        problem =
            url == null ? "svcaddress"
            : !KeyOk(given.Key) ? "svckeytext"
            : given.Models.Count == 0 || given.Models.Count > MaxModels || !given.Models.All(ModelOk) ? "svcmodels"
            : old == null && data.Services.Count >= MaxServices ? "svcmany"
            : given.Key.Length == 0 && old != null && old.Key.Length > 0 && !SamePlace(old.Url, url) ? "svckeyagain"
            : null;
        if (problem != null)
            return null;
        string name = TextClean.Clean(given.Name, MaxName).Trim();
        return new ChatService
        {
            Id = old?.Id ?? NewId(),
            Name = name.Length > 0 ? name : TextClean.Clean(new Uri(url).Host, MaxName),
            Url = url,
            Key = given.Key.Length > 0 || old == null ? given.Key : old.Key,
            Models = given.Models.Distinct().ToList(),
        };
    }

    // Does a new chat begin with the search on?
    public static bool WebAtStart(ChatWebChoice w)
    {
        return w.Always && WebProblem(w) == null;
    }

    // null = fine
    public static string WebProblem(ChatWebChoice w)
    {
        return w.Provider switch
        {
            "free" => null,
            "tavily" => w.Tavily.Length > 0 && KeyOk(w.Tavily) ? null : "webkeytext",
            "brave" => w.Brave.Length > 0 && KeyOk(w.Brave) ? null : "webkeytext",
            "searxng" => Plain(w.Url) != null ? null : "webaddress",
            _ => "webset",
        };
    }

    public static ChatServiceData Read(byte[] json)
    {
        try
        {
            var d = JsonSerializer.Deserialize<ChatServiceData>(json);
            if (d?.Services == null || d.Web?.Provider == null || d.Web.Tavily == null || d.Web.Brave == null || d.Web.Url == null)
                return null;
            bool ok =
                d.Services.Count <= MaxServices
                && d.Services.All(s =>
                    s != null
                    && IdOk(s.Id)
                    && s.Name != null
                    && s.Url != null
                    && Address(s.Url) == s.Url
                    && KeyOk(s.Key)
                    && s.Models != null
                    && s.Models.Count <= MaxModels
                    && s.Models.All(ModelOk)
                );
            return ok ? d : null;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException) // the second: half a character
        {
            return null;
        }
    }

    // ---------------- the question ----------------
    // Only what every such service knows. The settings of the engine alone (Top K, Min P, repeat penalty, thinking) stay here
    public static JsonObject Body(Chat chat, ChatSettings s, string web, string about = null)
    {
        var o = new JsonObject
        {
            ["model"] = s.Model,
            ["messages"] = JsonSerializer.SerializeToNode(ChatCore.Messages(chat, s, web, about)),
            ["stream"] = true,
            ["stream_options"] = new JsonObject { ["include_usage"] = true },
        };
        if (s.Longest > 0)
            o["max_tokens"] = s.Longest;
        if (s.Temperature != null)
            o["temperature"] = s.Temperature;
        if (s.TopP != null)
            o["top_p"] = s.TopP;
        if (s.Presence != null)
            o["presence_penalty"] = s.Presence;
        if (s.Frequency != null)
            o["frequency_penalty"] = s.Frequency;
        if (s.Seed != null)
            o["seed"] = s.Seed;
        if (s.Stops != null)
            o["stop"] = JsonSerializer.SerializeToNode(s.Stops);
        if (s.Json)
            o["response_format"] = new JsonObject { ["type"] = "json_object" };
        return o;
    }

    // The service refused a setting and named it: true = the question is changed and can be asked again
    public static bool Lighter(JsonObject body, string refusal)
    {
        // newer models want the same limit under another name
        if (body.ContainsKey("max_tokens") && refusal.Contains("max_completion_tokens", StringComparison.Ordinal))
        {
            body["max_completion_tokens"] = body["max_tokens"].DeepClone();
            body.Remove("max_tokens");
            return true;
        }
        foreach (string name in Optional)
            if (body.ContainsKey(name) && Regex.IsMatch(refusal, "(?<![a-z_])" + name + "(?![a-z_])"))
                return body.Remove(name);
        return false;
    }

    // What the service wrote about a refusal: { error: { message } }, { error: "..." }, { message } or { detail }
    public static string Said(string text)
    {
        try
        {
            using var d = JsonDocument.Parse(text ?? "");
            return Said(d.RootElement);
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException) // the second: half a character
        {
            return "";
        }
    }

    public static string Said(JsonElement o)
    {
        if (o.ValueKind == JsonValueKind.Array && o.GetArrayLength() > 0)
            o = o[0];
        foreach (string name in new[] { "error", "message", "detail" })
            if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.String)
                    return TextClean.Clean(v.GetString(), 1000).Trim();
                if (v.ValueKind == JsonValueKind.Object)
                    return Said(v);
            }
        return "";
    }

    // code of a refusal; "long" = the conversation does not fit
    public static string Refusal(int status, string said)
    {
        if (
            (status == 400 || status == 413 || status == 422)
            && Regex.IsMatch(
                said,
                "context.?(length|window|size)|maximum context|too many (input )?tokens|(prompt|input) is too long|reduce the length",
                RegexOptions.IgnoreCase
            )
        )
            return "long";
        return status switch
        {
            401 or 403 => "svckey",
            402 or 429 => "svclimit",
            404 => "svcmodel",
            >= 300 and < 400 => "svcmoved",
            >= 500 => "svcdown",
            _ => "svcrefused",
        };
    }

    // The answer of /models. Names that are not plain text are left out
    public static List<string> ModelNames(string json)
    {
        const int Most = 1000;
        try
        {
            using var d = JsonDocument.Parse(json ?? "");
            var o = d.RootElement;
            if (o.ValueKind == JsonValueKind.Object && !o.TryGetProperty("data", out o) || o.ValueKind != JsonValueKind.Array)
                return null;
            return o.EnumerateArray()
                .Where(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                .Select(m => m.GetProperty("id").GetString())
                .Where(ModelOk)
                .Distinct()
                .Take(Most)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException) // the second: half a character
        {
            return null;
        }
    }
}

// The services and their keys in one sealed file beside the chats (LauncherSeal.cs says for whom it is sealed)
sealed class ChatServiceStore
{
    const string Entropy = "Chilli.chat-services.v1";
    readonly string file;
    readonly object gate = new object();
    ChatServiceData data;

    public ChatServiceStore(string folder)
    {
        file = Path.Combine(folder, "services.sealed");
    }

    // There is a file that cannot be opened, for example from another account
    public bool Lost { get; private set; }

    public ChatServiceData Read()
    {
        lock (gate)
        {
            if (data == null)
            {
                data = Open(SafeFile.ReadValid(file, t => Open(t) != null));
                Lost = data == null && File.Exists(file);
                if (Lost)
                    return new ChatServiceData(); // not remembered: perhaps another program only had it open for a moment
                data ??= new ChatServiceData();
            }
            // a copy: nobody changes what is held here
            return JsonSerializer.Deserialize<ChatServiceData>(JsonSerializer.SerializeToUtf8Bytes(data));
        }
    }

    static int Secrets(ChatServiceData d)
    {
        return d.Services.Count(s => s.Key.Length > 0) + (d.Web.Tavily.Length > 0 ? 1 : 0) + (d.Web.Brave.Length > 0 ? 1 : 0);
    }

    static ChatServiceData Open(string text)
    {
        try
        {
            byte[] plain = string.IsNullOrEmpty(text) ? null : LauncherSeal.Unlock(Convert.FromBase64String(text), Entropy);
            return plain == null ? null : ChatServices.Read(plain);
        }
        catch (Exception e) when (e is FormatException || e is CryptographicException)
        {
            return null;
        }
    }

    // change gives a short code to refuse. The answer is that code, or null when it is saved
    public string Change(Func<ChatServiceData, string> change)
    {
        lock (gate)
        {
            var d = Read();
            int before = Secrets(d);
            string problem = change(d);
            if (problem != null)
                return problem;
            byte[] bytes = LauncherSeal.Lock(JsonSerializer.SerializeToUtf8Bytes(d), Entropy);
            string text = bytes == null ? null : Convert.ToBase64String(bytes);
            if (text == null || text.Length > SafeFile.MaxRead)
                return "svcsave";
            Os.PrivateDir(Path.GetDirectoryName(file));
            if (Lost)
                File.Move(file, file + ".old", true); // perhaps it opens again one day
            SafeFile.WriteAtomic(file, text);
            SafeFile.WriteAtomic(file, text); // the copy of the version before would keep a deleted key
            data = d;
            Lost = false;
            if (Secrets(d) < before)
                File.Delete(file + ".old"); // what the user deletes is gone everywhere
            return null;
        }
    }
}
