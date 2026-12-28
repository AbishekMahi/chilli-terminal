using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// What the preview keeps for its debug panel and for agents: capped lists of console and network entries, the page as
// a text outline, and the removal of secrets. No bodies are ever stored.

// Keeps the newest entries. Every entry gets a growing number, so a reader can ask for what is new.
sealed class Ring<T>
    where T : class
{
    readonly T[] buf;
    int head,
        count;
    long seq;

    public Ring(int cap)
    {
        buf = new T[Math.Max(1, cap)];
    }

    public int Capacity => buf.Length;
    public int Count
    {
        get
        {
            lock (buf)
                return count;
        }
    }
    public long LastSeq
    {
        get
        {
            lock (buf)
                return seq;
        }
    }

    public long Add(T item, Action<T, long> setSeq)
    {
        lock (buf)
        {
            seq++;
            setSeq?.Invoke(item, seq);
            buf[(head + count) % buf.Length] = item;
            if (count < buf.Length)
                count++;
            else
                head = (head + 1) % buf.Length;
            return seq;
        }
    }

    // Entries after since, oldest first; the newest ones when there are more than limit.
    public List<T> Since(long since, int limit, Func<T, long> getSeq) => Since(since, limit, getSeq, _ => true);

    // Filtered before the limit, so hidden entries never use up the page of a reader.
    public List<T> Since(long since, int limit, Func<T, long> getSeq, Func<T, bool> keep)
    {
        var all = new List<T>();
        lock (buf)
            for (int i = 0; i < count; i++)
            {
                var x = buf[(head + i) % buf.Length];
                if (getSeq(x) > since && keep(x))
                    all.Add(x);
            }
        if (limit > 0 && all.Count > limit)
            all = all.GetRange(all.Count - limit, limit);
        return all;
    }

    public void Clear()
    {
        lock (buf)
        {
            Array.Clear(buf, 0, buf.Length);
            head = 0;
            count = 0;
        }
    }
}

// The accessibility tree of the page as an indented outline "role: name". No script runs in the page.
static class PreviewAx
{
    const int MaxNodes = 200000,
        MaxIndent = 40,
        MaxName = 500;

    // refs gets the numbers of the elements that can be used (app/PreviewInput.cs); they stand as [e12] behind the name.
    // from: only this element and what is in it. depth: so many steps down. notes: what to write behind an element.
    public static string Outline(
        string json,
        int max,
        ICollection<int> refs = null,
        int from = 0,
        int depth = 0,
        IReadOnlyDictionary<int, string> notes = null
    )
    {
        var sb = new StringBuilder();
        using (var d = JsonDocument.Parse(json))
        {
            if (!d.RootElement.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array)
                return "";
            var byId = new Dictionary<string, JsonElement>();
            string root = null;
            foreach (var n in nodes.EnumerateArray())
            {
                string id = n.TryGetProperty("nodeId", out var iv) ? iv.ToString() : null;
                if (id == null)
                    continue;
                byId[id] = n;
                if (root == null && (from > 0 ? Element(n) == from : !n.TryGetProperty("parentId", out _)))
                    root = id;
            }
            if (root == null)
                return "";
            var stack = new Stack<KeyValuePair<string, int>>();
            stack.Push(new KeyValuePair<string, int>(root, 0));
            int guard = 0;
            while (stack.Count > 0 && sb.Length < max && guard++ < MaxNodes)
            {
                var top = stack.Pop();
                if (!byId.TryGetValue(top.Key, out var n))
                    continue;
                bool ignored = n.TryGetProperty("ignored", out var ig) && ig.ValueKind == JsonValueKind.True;
                string role = Val(n, "role"),
                    name = Val(n, "name");
                int at = top.Value;
                if (depth > 0 && at > depth)
                    continue;
                // InlineTextBox repeats its StaticText; wrappers and empty text count only when they have a name
                bool show =
                    !ignored
                    && role != "InlineTextBox"
                    && !((role == "none" || role == "generic" || role == "StaticText") && name.Length == 0);
                if (show)
                {
                    sb.Append(' ', Math.Min(at, MaxIndent) * 2).Append("- ").Append(role.Length > 0 ? role : "node");
                    if (name.Length > 0)
                        sb.Append(": ").Append(PreviewRedact.Cap(name, MaxName).Replace("[e", "[ e")); // no made-up numbers
                    int el = Element(n);
                    if (refs != null && PreviewInput.Usable(role) && el > 0)
                    {
                        refs.Add(el);
                        sb.Append(" [e").Append(el).Append(']');
                    }
                    sb.Append(State(n, role));
                    if (notes != null && notes.TryGetValue(el, out string note))
                        sb.Append(' ').Append(note);
                    sb.Append('\n');
                    at++;
                }
                if (n.TryGetProperty("childIds", out var kids) && kids.ValueKind == JsonValueKind.Array)
                    for (int i = kids.GetArrayLength() - 1; i >= 0; i--)
                        stack.Push(new KeyValuePair<string, int>(kids[i].ToString(), at));
            }
        }
        if (sb.Length > max)
        {
            sb.Length = max;
            sb.Append("\n[cut at " + max + " characters]");
        }
        return sb.ToString();
    }

    static int Element(JsonElement n)
    {
        return n.TryGetProperty("backendDOMNodeId", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int id) ? id : 0;
    }

    // What is typed or chosen, as the page shows it: a password is dots here too.
    static string State(JsonElement n, string role)
    {
        if (!PreviewInput.Usable(role))
            return "";
        var b = new StringBuilder();
        string value = Val(n, "value");
        if (value.Length > 0 && value != Val(n, "name"))
            b.Append(" = \"").Append(PreviewRedact.Cap(value, MaxName).Replace("[e", "[ e").Replace('\n', ' ')).Append('"');
        foreach (string k in new[] { "checked", "pressed", "selected", "expanded", "disabled", "required", "invalid" })
        {
            string v = Property(n, k);
            if (v == "true" || v == "mixed")
                b.Append(v == "mixed" ? " (partly " : " (").Append(k).Append(')');
            else if (k == "checked" && v == "false")
                b.Append(" (not checked)");
        }
        return b.ToString();
    }

    public static string Property(JsonElement n, string k)
    {
        if (n.TryGetProperty("properties", out var all) && all.ValueKind == JsonValueKind.Array)
            foreach (var p in all.EnumerateArray())
                if (p.TryGetProperty("name", out var name) && name.ValueEquals(k))
                    return Val(p, "value");
        return "";
    }

    public sealed class Node
    {
        public string Role = "",
            Name = "",
            Value = "",
            Checked = "";
        public int Id;
    }

    // Every element of the page that has a role, for looking one up by its words.
    public static List<Node> Nodes(string json)
    {
        var all = new List<Node>();
        using (var d = JsonDocument.Parse(json))
            if (d.RootElement.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
                foreach (var n in nodes.EnumerateArray())
                    if (!(n.TryGetProperty("ignored", out var ig) && ig.ValueKind == JsonValueKind.True) && Element(n) > 0)
                        all.Add(
                            new Node
                            {
                                Id = Element(n),
                                Role = Val(n, "role"),
                                Name = Val(n, "name").Trim(),
                                Value = Val(n, "value"),
                                Checked = Property(n, "checked"),
                            }
                        );
        return all;
    }

    // The elements with this name: exactly these words first, else the ones that hold them. role "" = one that can be used,
    // and when there is none, any.
    public static List<Node> Named(List<Node> all, string role, string name)
    {
        var kind = all.FindAll(x =>
            role.Length > 0 ? x.Role.Equals(role, StringComparison.OrdinalIgnoreCase) : PreviewInput.Usable(x.Role)
        );
        foreach (var list in role.Length > 0 ? new[] { kind } : new[] { kind, all.FindAll(x => x.Role != "InlineTextBox") })
        {
            var hit = list.FindAll(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (hit.Count == 0)
                hit = list.FindAll(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (hit.Count > 0)
                return hit;
        }
        return new List<Node>();
    }

    static string Val(JsonElement n, string k)
    {
        if (n.TryGetProperty(k, out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty("value", out var v))
            return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
        return "";
    }
}

// agentOk = Claude may read this entry, set when it is created. It is internal so that it is never sent anywhere, and
// false by default: an entry nobody judged stays hidden.
sealed class ConsoleEntry
{
    public long seq;
    public string time = "",
        level = "",
        text = "",
        source = "",
        url = "";
    public int line;
    internal bool agentOk;
}

sealed class NetEntry
{
    public long seq;
    public string time = "",
        method = "",
        url = "",
        type = "",
        error = "",
        mime = "";
    public int status;
    public long ms;
    public bool blocked;
    internal bool agentOk;
    internal string id = "", // what the web view calls it; only an incognito tab of an agent keeps the rest
        asked = "",
        answered = "",
        posted = "";

    public NetEntry Copy()
    {
        return (NetEntry)MemberwiseClone();
    }
}

// How much a page may tell the program in one second. A page can post as fast as it likes; what is over it is dropped.
sealed class PageGate
{
    readonly int messages,
        chars;
    long since;
    int count;
    long size;

    public PageGate(int messagesPerSecond, int charsPerSecond)
    {
        messages = messagesPerSecond;
        chars = charsPerSecond;
    }

    public bool Let(int length, long nowMs)
    {
        if (nowMs - since >= 1000)
        {
            since = nowMs;
            count = 0;
            size = 0;
        }
        if (count >= messages || size + length > chars)
            return false;
        count++;
        size += length;
        return true;
    }
}

// One limit for everything that is kept of the content of requests. The oldest goes first.
sealed class ContentBudget
{
    readonly long most;
    readonly int items;
    readonly Queue<(long Size, Action Drop)> kept = new Queue<(long, Action)>();
    public long Used { get; private set; }

    public ContentBudget(long mostChars, int mostItems)
    {
        most = mostChars;
        items = mostItems;
    }

    public void Add(long size, Action drop)
    {
        kept.Enqueue((size, drop));
        Used += size;
        while (kept.Count > 0 && (Used > most || kept.Count > items))
        {
            var x = kept.Dequeue();
            Used -= x.Size;
            x.Drop();
        }
    }

    public void Clear()
    {
        kept.Clear();
        Used = 0;
    }
}

static class PreviewRedact
{
    public const int MaxText = 2000,
        MaxUrl = 600;
    static readonly Regex SecretName = new Regex(
        "(auth|token|ticket|secret|passw|pwd|session|sid|cookie|sig|signature|key|code|credential|jwt|bearer)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );
    static readonly string[] SecretHeaders =
    {
        "authorization",
        "proxy-authorization",
        "cookie",
        "set-cookie",
        "x-api-key",
        "x-auth-token",
        "x-csrf-token",
        "x-xsrf-token",
    };

    // Secret headers keep their name only.
    public static string Header(string name, string value)
    {
        string n = (name ?? "").Trim().ToLowerInvariant();
        if (Array.IndexOf(SecretHeaders, n) >= 0 || SecretName.IsMatch(n))
            return "[redacted]";
        return Cap(value ?? "", 300);
    }

    // Query values with a secret-looking name are replaced, the user name and password are removed, the fragment is
    // dropped (it often carries sign-in tokens), and long URLs are cut.
    public static string Url(string url)
    {
        if (string.IsNullOrEmpty(url))
            return "";
        string u = url;
        int hash = u.IndexOf('#');
        if (hash >= 0)
            u = u.Substring(0, hash);
        int s = u.IndexOf("://");
        if (s > 0)
        {
            int a = s + 3,
                e = u.IndexOfAny(new[] { '/', '?' }, a);
            string auth = e < 0 ? u.Substring(a) : u.Substring(a, e - a);
            int at = auth.LastIndexOf('@');
            if (at >= 0)
                u = u.Substring(0, a) + auth.Substring(at + 1) + (e < 0 ? "" : u.Substring(e));
        }
        if (u.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return Cap(u, 60);
        int q = u.IndexOf('?');
        if (q >= 0)
        {
            var parts = u.Substring(q + 1).Split('&');
            for (int i = 0; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                string name = eq < 0 ? parts[i] : parts[i].Substring(0, eq);
                if (eq >= 0 && SecretName.IsMatch(Uri.UnescapeDataString(name)))
                    parts[i] = name + "=redacted";
            }
            u = u.Substring(0, q + 1) + string.Join("&", parts);
        }
        return Cap(u, MaxUrl);
    }

    static readonly Regex UrlInText = new Regex(
        "\\b(?:https?|wss?)://[^\\s'\"<>`]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    // Like Cap, but line breaks stay, and URLs inside the text are cleaned like network URLs.
    public static string Text(string s, int max)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        if (s.Length > max * 2)
            s = s.Substring(0, max * 2);
        s = UrlInText.Replace(s, m => Url(m.Value));
        var lines = s.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
            lines[i] = TextClean.Clean(lines[i], max + 1);
        string j = string.Join("\n", lines);
        return j.Length > max ? j.Substring(0, max) + "…" : j;
    }

    public static string Cap(string s, int max)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        s = TextClean.Clean(s.Length > max * 2 ? s.Substring(0, max * 2) : s, max + 1);
        return s.Length > max ? s.Substring(0, max) + "…" : s;
    }
}
