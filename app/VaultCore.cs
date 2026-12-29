using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

// Project keys: saved API keys that an agent can use by name. Rules only, no file, no network, no window code.
//   call   Chilli sends the request itself, only to the address saved with the key. The agent gets the answer, not the key
//   run    a command gets the keys as environment variables. Only for keys the user marked for it
// Everything unknown is a refusal.
sealed class VaultKey
{
    public string Id { get; set; }
    public string Name { get; set; } // as an environment variable
    public string Value { get; set; }

    // "coolify", "posthog" or "other": an older version opens the file only with these. Kind has them all (VaultServices.cs)
    public string Service { get; set; } = "other";
    string kind = "";
    public string Kind
    {
        get => string.IsNullOrEmpty(kind) ? Service : kind;
        set => kind = value;
    }
    public string Url { get; set; } = ""; // where "call" may send it, "" = nowhere
    public string Header { get; set; } = ""; // "" = Authorization: Bearer
    public string Folder { get; set; } = ""; // "" = every project
    public bool Run { get; set; } // commands may get the value
    public string User { get; set; } = ""; // with it, Value is a password: Authorization: Basic
    public string Test { get; set; } = ""; // a path that only reads, "" = the one of the service
    public string State { get; set; } = ""; // what the service last said about the key (VaultServices.State)

    public void SetKind(string id)
    {
        Kind = id;
        Service = VaultCore.Services.Contains(id) ? id : VaultServices.Other;
    }

    public VaultKey With(string value)
    {
        var k = (VaultKey)MemberwiseClone();
        k.Value = value;
        return k;
    }
}

// The user's "always" for one key in one project
sealed class VaultGrant
{
    public string Key { get; set; }
    public string Folder { get; set; }
    public string Use { get; set; } // "read", "all" (reads and changes) or "run"
}

sealed class VaultData
{
    public List<VaultKey> Keys { get; set; } = new List<VaultKey>();
    public List<VaultGrant> Grants { get; set; } = new List<VaultGrant>();
    public bool Free { get; set; } // the owner turned the questions off for every key; an older version drops it and asks again
}

static class VaultCore
{
    public const int MaxKeys = 100,
        MaxName = 64,
        MaxValue = 8192,
        MaxBody = 64 * 1024,
        MaxPath = 4000,
        MaxGrants = 500;

    static readonly Regex NameRe = new Regex("^[A-Za-z_][A-Za-z0-9_]{0,63}\\z"),
        HeaderRe = new Regex("^[A-Za-z][A-Za-z0-9-]{0,63}\\z"),
        IdRe = new Regex("^[0-9a-f]{16}\\z"),
        Words = new Regex("[A-Z]?[a-z]+|[A-Z]+(?![a-z])"), // "deployApp" are two
        PostHogQuery = new Regex("^/api/(projects|environments)/[A-Za-z0-9@_-]+/query/?\\z"),
        // startAt=1767000000000 is a time, not an order to start something
        TimeName = new Regex("^(start|end|stop|create|created|update|updated)[_-]?(at|date|time|timestamp)\\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        TimeValue = new Regex("^[0-9]{4}[0-9TZ:.+ -]{0,36}\\z", RegexOptions.CultureInvariant);

    public static readonly string[] Services = { "coolify", "posthog", "other" };

    // names that change how programs start or where they look for others
    static readonly string[] Reserved =
    {
        "PATH",
        "PATHEXT",
        "HOME",
        "USER",
        "SHELL",
        "COMSPEC",
        "IFS",
        "ENV",
        "BASH_ENV",
        "ZDOTDIR",
        "NODE_OPTIONS",
        "PYTHONSTARTUP",
        "PYTHONPATH",
        "PERL5OPT",
        "RUBYOPT",
        "JAVA_TOOL_OPTIONS",
        "SYSTEMROOT",
        "WINDIR",
        "USERPROFILE",
        "APPDATA",
        "LOCALAPPDATA",
        "PSMODULEPATH",
    };

    static readonly string[] Methods = { "GET", "HEAD", "POST", "PUT", "PATCH", "DELETE" };

    // words in an address that say it does something, also for a method that should only look
    static readonly HashSet<string> Doing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "deploy",
        "start",
        "stop",
        "restart",
        "enable",
        "disable",
        "delete",
        "remove",
        "cancel",
        "execute",
        "trigger",
        "run",
        "validate",
        "reset",
        "revoke",
        "rotate",
        "send",
        "logout",
        "create",
        "add",
        "update",
        "edit",
        "set",
        "clear",
        "purge",
        "destroy",
        "drop",
        "kill",
        "terminate",
        "reboot",
        "redeploy",
        "rollback",
        "publish",
        "archive",
        "approve",
        "accept",
        "invite",
        "pause",
        "resume",
        "sync",
        "import",
        "method", // "?_method=DELETE"
        "close",
        "open",
        "merge",
        "apply",
        "upgrade",
        "downgrade",
        "scale",
        "post",
        "kick",
        "ban",
        "unsubscribe",
        "subscribe",
        "install",
        "uninstall",
        "activate",
        "deactivate",
        "suspend",
        "grant",
        "assign",
        "transfer",
        "move",
        "copy",
        "rename",
        "restore",
        "refresh",
        "regenerate",
        "retry",
        "replay",
        "flush",
        "lock",
        "unlock",
        "submit",
        "pay",
        "refund",
        "charge",
        "void",
        "capture",
        "confirm",
        "unpublish",
        "abort",
        "release",
        "sendmessage",
    };

    public static bool IdOk(string id)
    {
        return id != null && IdRe.IsMatch(id);
    }

    public static bool NameOk(string name)
    {
        return name != null
            && NameRe.IsMatch(name)
            && !Reserved.Contains(name, StringComparer.OrdinalIgnoreCase)
            && !name.StartsWith("LD_", StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith("DYLD_", StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith("CHILLI_", StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase);
    }

    // null = fine, else a short code for the page
    public static string Problem(VaultKey k)
    {
        if (!NameOk(k.Name))
            return "name";
        if (string.IsNullOrEmpty(k.Value) || k.Value.Length > MaxValue || k.Value.Any(c => char.IsControl(c) && c != '\n' && c != '\r' && c != '\t'))
            return "value";
        if (!Services.Contains(k.Service))
            return "service";
        if (k.Url.Length > 0 && Address(k.Url) == null)
            return "url";
        if (k.Header.Length > 0 && !HeaderOk(k.Header))
            return "header";
        if (k.Folder.Length > 0 && !SafePath.IsLocalDrivePath(k.Folder))
            return "folder";
        // a line break would end the header it is sent in
        if (k.Url.Length > 0 && k.Value.Any(c => c < ' ' || c > '~'))
            return "value";
        if (k.User.Length > 200 || k.User.Any(c => c < ' ' || c > '~' || c == ':'))
            return "user";
        if (k.Url.Length == 0 && !k.Run)
            return "use";
        return null;
    }

    // For new and changed keys only: a file from before stays readable
    public static string NewProblem(VaultKey k)
    {
        if (!VaultServices.Known(k.Kind))
            return "service";
        if (k.Url.Length > 0 && !UsualAddress(k.Url))
            return "url";
        if (
            k.Header.Length > 0
            && (
                k.User.Length > 0
                || k.Header.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)
                || new[] { "TE", "Trailer", "Expect", "Referer", "Origin", "User-Agent", "Accept" }.Contains(k.Header, StringComparer.OrdinalIgnoreCase)
            )
        )
            return "header";
        if (k.Test.Length > 0 && (Target(k.Url, k.Test) == null || Changes(k.Kind, "GET", k.Test)))
            return "test";
        return null;
    }

    static bool HeaderOk(string h)
    {
        string[] no = { "Host", "Content-Length", "Content-Type", "Transfer-Encoding", "Connection", "Cookie", "Upgrade" };
        return HeaderRe.IsMatch(h) && !no.Contains(h, StringComparer.OrdinalIgnoreCase);
    }

    // null = not an address Chilli sends a key to
    public static Uri Address(string url)
    {
        return url != null
            && url.Length <= 500
            && Uri.TryCreate(url, UriKind.Absolute, out var u)
            && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            && u.Host.Length > 0
            && u.UserInfo.Length == 0
            && u.Query.Length == 0
            && u.Fragment.Length == 0
            ? u
            : null;
    }

    // Written the usual way, so that the page and this program see the same server in it. .NET also takes https:\\x and more
    static readonly Regex Usual = new Regex(@"^https?://([A-Za-z0-9.-]+|\[[0-9A-Fa-f:.]+\])(:[0-9]{1,5})?(/[^\\\s]*)?\z", RegexOptions.IgnoreCase);

    public static bool UsualAddress(string url)
    {
        return Address(url) != null && Usual.IsMatch(url);
    }

    // The full address of a call: always below the saved one. null = refused
    public static Uri Target(string url, string path)
    {
        var root = Address(url);
        if (root == null || !UsualAddress(url) || string.IsNullOrEmpty(path) || path.Length > MaxPath || path[0] != '/' || path.StartsWith("//"))
            return null;
        if (path.Any(c => c <= ' ' || c > '~' || c == '\\' || c == '#'))
            return null;
        string plain = path.Split('?')[0];
        // also when it is written another way: %2e%2e, or %2f between two names
        if (plain.Contains('%') && Regex.IsMatch(plain, "%(2e|2f|5c|25|00)", RegexOptions.IgnoreCase))
            return null;
        if (plain.Split('/').Any(p => p == ".." || p == "."))
            return null;
        string start = root.GetLeftPart(UriPartial.Path).TrimEnd('/');
        if (!Uri.TryCreate(start + path, UriKind.Absolute, out var u))
            return null;
        return u.Scheme == root.Scheme && u.Host == root.Host && u.Port == root.Port && u.AbsoluteUri.StartsWith(start + "/", StringComparison.Ordinal)
            ? u
            : null;
    }

    public static string Method(string m)
    {
        m = (m ?? "").ToUpperInvariant();
        return Methods.Contains(m) ? m : null;
    }

    // Whether a call can change something. Coolify, for example, deploys and restarts with a GET
    public static bool Changes(string service, string method, string path)
    {
        string plain = (path ?? "").Split('?')[0];
        if (service == "posthog" && method == "POST" && PostHogQuery.IsMatch(plain))
            return false; // a question to the database, which this address cannot change
        if (method != "GET" && method != "HEAD")
            return true;
        string[] parts = (path ?? "").Split('?', 2);
        return Does(parts[0]) || parts.Length > 1 && parts[1].Split('&').Any(p => !IsTime(p) && Does(p));
    }

    static bool Does(string text)
    {
        return Words.Matches(Uri.UnescapeDataString(text)).Any(w => Doing.Contains(w.Value));
    }

    static bool IsTime(string pair)
    {
        string[] both = pair.Split('=', 2);
        return both.Length == 2 && TimeName.IsMatch(both[0]) && TimeValue.IsMatch(Uri.UnescapeDataString(both[1]));
    }

    // The same for a call to its full address: a key of PostHog may be saved with /api in its address, or under another name
    public static bool Changes(VaultKey k, string method, string path, Uri target)
    {
        bool postHog =
            k.Kind == "posthog" || target.Scheme == Uri.UriSchemeHttps && target.Host.EndsWith(".posthog.com", StringComparison.OrdinalIgnoreCase);
        return !(postHog && method == "POST" && PostHogQuery.IsMatch(target.AbsolutePath)) && Changes(k.Kind, method, path);
    }

    // The keys a session may know of, the nearest folder first; one name only once. folder null = unknown = none
    public static List<VaultKey> For(IEnumerable<VaultKey> keys, string folder)
    {
        if (string.IsNullOrEmpty(folder))
            return new List<VaultKey>();
        return keys.Where(k => k.Folder.Length == 0 || UiAgentCore.Inside(folder, k.Folder))
            .OrderByDescending(k => k.Folder.Length)
            .GroupBy(k => k.Name, Os.Mac ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(k => k.Name, StringComparer.Ordinal)
            .ToList();
    }

    // The project an "always" is about: the folder of the key, else the one the session started in
    public static string Project(VaultKey k, string folder)
    {
        return k.Folder.Length > 0 ? k.Folder : folder;
    }

    public static bool Allowed(VaultData d, VaultKey k, string folder, string use)
    {
        return !string.IsNullOrEmpty(folder)
            && d.Grants.Any(g => g.Key == k.Id && g.Use == use && string.Equals(g.Folder, Project(k, folder), Os.Names));
    }

    // is it still the key the user was asked about?
    public static bool Same(VaultKey a, VaultKey b)
    {
        return a.Id == b.Id && a.Name == b.Name && a.Url == b.Url && a.Header == b.Header && a.User == b.User && a.Folder == b.Folder && a.Run == b.Run;
    }

    // Adds a key or changes one. An empty value keeps the saved one. null = done, else what is wrong
    public static string Put(VaultData d, VaultKey k)
    {
        var old = d.Keys.FirstOrDefault(x => x.Id == k.Id);
        if (old == null && k.Id != null)
            return "gone";
        if (string.IsNullOrEmpty(k.Value) && old != null)
            k.Value = old.Value;
        if (old != null && old.Url == k.Url && k.Test.Length == 0)
            k.Test = old.Test;
        string problem = Problem(k) ?? (old != null && Same(old, k) ? null : NewProblem(k));
        if (problem != null)
            return problem;
        bool same = old != null && old.Value == k.Value && old.Url == k.Url && old.Header == k.Header && old.User == k.User;
        k.State = same ? old.State : "";
        if (d.Keys.Any(x => x != old && string.Equals(x.Name, k.Name, Os.Names) && string.Equals(x.Folder, k.Folder, Os.Names)))
            return "exists";
        if (old == null)
        {
            if (d.Keys.Count >= MaxKeys)
                return "many";
            k.Id = VaultStore.NewId();
            d.Keys.Add(k);
            return null;
        }
        // an "always" was for the old address
        if (!Same(old, k))
            d.Grants.RemoveAll(g => g.Key == k.Id);
        else if (old.Value != k.Value)
            d.Grants.RemoveAll(g => g.Key == k.Id && g.Use == "all"); // the new key may have more rights than the one that was allowed
        d.Keys[d.Keys.IndexOf(old)] = k;
        return null;
    }

    // null = not the file of the keys
    public static VaultData Read(byte[] json)
    {
        try
        {
            var d = JsonSerializer.Deserialize<VaultData>(json);
            if (d?.Keys == null || d.Grants == null || d.Keys.Count > MaxKeys)
                return null;
            return d.Keys.Any(k => k == null || !IdOk(k.Id) || k.Url == null || k.Header == null || k.Folder == null || k.User == null || k.Test == null || k.State == null || Problem(k) != null)
                || d.Grants.Any(g => g?.Key == null || g.Folder == null)
                ? null
                : d;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A key out of a .env file: for commands, and with the address when its name leaves no doubt
    public static VaultKey FromEnv(string name, string value, string folder)
    {
        var service = value.All(c => c >= ' ' && c <= '~') ? VaultServices.Exactly(name) : null;
        var k = new VaultKey
        {
            Name = name,
            Value = value,
            Url = service?.Url ?? "",
            Header = service?.Header ?? "",
            Folder = folder,
            Run = true,
        };
        k.SetKind(VaultServices.Guess(name, "").Id);
        return k;
    }

    // NAME=value lines of a .env file. Lines it cannot read are left out
    public static List<KeyValuePair<string, string>> Env(string text)
    {
        var list = new List<KeyValuePair<string, string>>();
        foreach (string raw in (text ?? "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("export ", StringComparison.Ordinal))
                line = line.Substring(7).TrimStart();
            int at = line.IndexOf('=');
            if (at <= 0 || line[0] == '#' || list.Count >= MaxKeys)
                continue;
            string name = line.Substring(0, at).Trim(),
                value = line.Substring(at + 1).Trim();
            if (value.Length > 1 && (value[0] == '"' || value[0] == '\'') && value.IndexOf(value[0], 1) is int end && end > 0)
            {
                bool wide = value[0] == '"';
                value = value.Substring(1, end - 1);
                if (wide)
                    value = value.Replace("\\n", "\n");
            }
            else if (value.IndexOf(" #", StringComparison.Ordinal) is int note && note >= 0)
                value = value.Substring(0, note).TrimEnd();
            if (NameOk(name) && value.Length > 0 && value.Length <= MaxValue && !list.Any(x => x.Key == name))
                list.Add(new KeyValuePair<string, string>(name, value));
        }
        return list;
    }
}
