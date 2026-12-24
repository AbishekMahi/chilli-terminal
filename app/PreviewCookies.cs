using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Sign-ins for the preview, from a cookies file the user exported and picked (docs/BROWSER-DESIGN.txt, section 8). It
// reads cookies.txt (Netscape) and JSON, as browser extensions export them.
// A cookie that is not well formed is dropped and counted, never repaired. No message made here contains a name, a
// value or a line of the file.
sealed class CookieItem
{
    // Domain is lowercase, without the leading dot
    public string Name = "",
        Value = "",
        Domain = "",
        Path = "/";
    public bool HostOnly,
        Secure,
        HttpOnly;

    // one of the constants of SameSiteRule
    public int SameSite;

    // UTC; null = until the browser closes
    public DateTime? Expires;
}

static class SameSiteRule
{
    public const int NotGiven = 0,
        Lax = 1,
        Strict = 2,
        None = 3;
}

sealed class CookieFileResult
{
    public bool Ok;
    public string Why = "";
    public List<CookieItem> Items = new List<CookieItem>();
    public int Bad,
        Expired;
}

// One row of the "which sites?" list, without cookie names or values. ok = the preview may open it.
sealed class CookieSite
{
    public string host = "";
    public int count;
    public bool ok;
}

static class CookieFile
{
    public const int MaxBytes = 2 * 1024 * 1024,
        MaxCookies = 5000,
        MaxPair = 4096,
        MaxPath = 1024;
    const int MaxDays = 400,
        MaxHostName = 253;
    const string HttpOnlyMark = "#HttpOnly_";
    static readonly Regex HostRx = new Regex("^[a-z0-9_-]+(\\.[a-z0-9_-]+)*\\z", RegexOptions.CultureInvariant);
    static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    static CookieFileResult Bad(string why)
    {
        return new CookieFileResult { Why = why };
    }

    public static CookieFileResult Parse(byte[] data, DateTime nowUtc)
    {
        if (data == null || data.Length == 0)
            return Bad("The file is empty.");
        if (data.Length > MaxBytes)
            return Bad("The file is too big (the limit is 2 MB).");
        string text;
        try
        {
            int bom = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
            text = new UTF8Encoding(false, true).GetString(data, bom, data.Length - bom);
        }
        catch
        {
            return Bad("This is not a text file.");
        }
        if (text.IndexOf('\0') >= 0)
            return Bad("This is not a text file.");
        int i = 0;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t' || text[i] == '\r' || text[i] == '\n'))
            i++;
        if (i == text.Length)
            return Bad("The file is empty.");
        var res = new CookieFileResult();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        string why = text[i] == '[' || text[i] == '{' ? Json(text, res, seen, nowUtc) : Netscape(text, res, seen, nowUtc);
        if (why != null)
            return Bad(why);
        if (res.Items.Count == 0 && res.Expired == 0)
            return Bad(
                res.Bad > 0
                    ? "No usable cookies found. Export the file again as cookies.txt or JSON."
                    : "There are no cookies in this file."
            );
        res.Ok = true;
        return res;
    }

    // False = too many cookies.
    static bool Add(CookieFileResult res, Dictionary<string, int> seen, CookieItem c, DateTime now)
    {
        if (c == null)
        {
            res.Bad++;
            return true;
        }
        if (c.Expires.HasValue && c.Expires.Value <= now)
        {
            res.Expired++;
            return true;
        }
        if (c.Expires.HasValue && c.Expires.Value > now.AddDays(MaxDays))
            c.Expires = now.AddDays(MaxDays); // the limit of the engine itself
        string key = c.Domain + "\n" + (c.HostOnly ? "h" : "d") + "\n" + c.Path + "\n" + c.Name;
        // the last one wins, as in a browser
        if (seen.TryGetValue(key, out int at))
        {
            res.Items[at] = c;
            return true;
        }
        if (res.Items.Count >= MaxCookies)
            return false;
        seen[key] = res.Items.Count;
        res.Items.Add(c);
        return true;
    }

    const string TooMany = "The file has too many cookies (the limit is 5000). Export only the site you need.";

    static string Netscape(string text, CookieFileResult res, Dictionary<string, int> seen, DateTime now)
    {
        int lines = 0;
        foreach (var raw in text.Split('\n'))
        {
            string l = raw.EndsWith("\r") ? raw.Substring(0, raw.Length - 1) : raw;
            if (l.Trim().Length == 0)
                continue;
            bool http = false;
            if (l.StartsWith(HttpOnlyMark, StringComparison.Ordinal))
            {
                http = true;
                l = l.Substring(HttpOnlyMark.Length);
            }
            else if (l[0] == '#')
                continue;
            if (++lines > MaxCookies * 4)
                return TooMany;
            var f = l.Split('\t');
            CookieItem c = null;
            if (f.Length == 7 && Flag(f[1], out bool sub) && Flag(f[3], out bool sec) && Regex.IsMatch(f[4], "^[0-9]{1,18}\\z"))
            {
                bool dot = f[0].StartsWith(".");
                long exp = long.Parse(f[4], CultureInfo.InvariantCulture);
                c = Make(
                    f[5],
                    f[6],
                    dot ? f[0].Substring(1) : f[0],
                    f[2],
                    !(sub || dot),
                    sec,
                    http,
                    SameSiteRule.NotGiven,
                    exp == 0 ? (double?)null : exp
                );
            }
            if (!Add(res, seen, c, now))
                return TooMany;
        }
        return null;
    }

    static bool Flag(string s, out bool v)
    {
        v = s == "TRUE";
        return v || s == "FALSE";
    }

    static string Json(string text, CookieFileResult res, Dictionary<string, int> seen, DateTime now)
    {
        JsonDocument d;
        try
        {
            d = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch
        {
            return "The file is not valid JSON. Export it again.";
        }
        using (d)
        {
            var a = d.RootElement;
            if (a.ValueKind == JsonValueKind.Object && !a.TryGetProperty("cookies", out a))
                return "There is no list of cookies in this file.";
            if (a.ValueKind != JsonValueKind.Array)
                return "There is no list of cookies in this file.";
            int n = 0;
            foreach (var e in a.EnumerateArray())
            {
                if (++n > MaxCookies * 4)
                    return TooMany;
                CookieItem c = null;
                try
                {
                    c = One(e);
                }
                catch { }
                if (!Add(res, seen, c, now))
                    return TooMany;
            }
        }
        return null;
    }

    static CookieItem One(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object)
            return null;
        if (
            !Str(e, "name", null, out string name)
            || !Str(e, "value", null, out string value)
            || !Str(e, "domain", null, out string dom)
            || !Str(e, "path", "/", out string path)
        )
            return null;
        if (name == null || value == null || dom == null)
            return null;
        if (
            !Bool(e, "secure", out bool sec, out _)
            || !Bool(e, "httpOnly", out bool http, out _)
            || !Bool(e, "hostOnly", out bool host, out bool hasHost)
            || !Bool(e, "session", out bool ses, out _)
        )
            return null;
        if (!Str(e, "sameSite", "", out string ss))
            return null;
        int same;
        switch (ss.ToLowerInvariant())
        {
            case "":
            case "unspecified":
                same = SameSiteRule.NotGiven;
                break;
            case "lax":
                same = SameSiteRule.Lax;
                break;
            case "strict":
                same = SameSiteRule.Strict;
                break;
            case "none":
            case "no_restriction":
                same = SameSiteRule.None;
                break;
            default:
                return null;
        }
        double? exp = null;
        foreach (var k in new[] { "expirationDate", "expires" })
            if (e.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null)
            {
                if (v.ValueKind != JsonValueKind.Number)
                    return null;
                exp = v.GetDouble();
                break;
            }
        if (ses || exp == -1)
            exp = null; // -1 also means: until the browser closes
        bool dot = dom.StartsWith(".");
        return Make(name, value, dot ? dom.Substring(1) : dom, path, hasHost ? host : !dot, sec, http, same, exp);
    }

    // a missing or null field gives the default; a field of another type makes the cookie invalid
    static bool Str(JsonElement e, string k, string def, out string v)
    {
        v = def;
        if (!e.TryGetProperty(k, out var x) || x.ValueKind == JsonValueKind.Null)
            return true;
        if (x.ValueKind != JsonValueKind.String)
            return false;
        v = x.GetString();
        return true;
    }

    static bool Bool(JsonElement e, string k, out bool v, out bool has)
    {
        v = false;
        has = false;
        if (!e.TryGetProperty(k, out var x) || x.ValueKind == JsonValueKind.Null)
            return true;
        has = true;
        v = x.ValueKind == JsonValueKind.True;
        return v || x.ValueKind == JsonValueKind.False;
    }

    static CookieItem Make(
        string name,
        string value,
        string domain,
        string path,
        bool hostOnly,
        bool secure,
        bool httpOnly,
        int same,
        double? exp
    )
    {
        if (name.Length == 0 || name.Length + value.Length > MaxPair)
            return null;
        foreach (char c in name)
            if (c < 0x21 || c > 0x7e || c == ';' || c == '=' || c == ',')
                return null;
        foreach (char c in value)
            if (c < 0x20 || c > 0x7e || c == ';')
                return null;
        if (value.Length > 0 && (value[0] == ' ' || value[value.Length - 1] == ' '))
            return null;
        if (path.Length == 0 || path.Length > MaxPath || path[0] != '/')
            return null;
        foreach (char c in path)
            if (c < 0x21 || c > 0x7e || c == ';')
                return null;
        string h = CleanHost(domain);
        if (h == null)
            return null;
        DateTime? when = null;
        if (exp.HasValue)
        {
            double x = exp.Value;
            if (double.IsNaN(x) || double.IsInfinity(x))
                return null;
            when =
                x <= 0 ? Epoch
                : x > 32503680000d ? new DateTime(3000, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                : Epoch.AddSeconds(x);
        }
        return new CookieItem
        {
            Name = name,
            Value = value,
            Domain = h,
            HostOnly = hostOnly,
            Path = path,
            Secure = secure,
            HttpOnly = httpOnly,
            SameSite = same,
            Expires = when,
        };
    }

    // a plain host name, a canonical IPv4 address or [::1]; everything else (ports, @, escapes, other scripts) -> null
    static string CleanHost(string d)
    {
        if (d.Length == 0 || d.Length > MaxHostName)
            return null;
        foreach (char c in d)
            if (c < 0x21 || c > 0x7e)
                return null;
        string h = d.ToLowerInvariant();
        if (h == "[::1]" || h == "::1")
            return "::1";
        if (!HostRx.IsMatch(h))
            return null;
        string last = h.Substring(h.LastIndexOf('.') + 1);
        bool numeric = Regex.IsMatch(last, "^(0x[0-9a-f]*|[0-9]+)\\z");
        return numeric && PreviewUrl.Ipv4(h) == null ? null : h;
    }

    static string Bracket(string h)
    {
        return h.Contains(':') ? "[" + h + "]" : h;
    }

    static bool Opens(string host, List<string> allow)
    {
        return PreviewUrl.Check("http://" + Bracket(host) + "/", allow).Ok;
    }

    // Where a cookie may go: pairs of the site shown to the user and the domain for the engine (a leading dot
    // includes its subdomains). Only hosts the preview may open. A cookie for a whole domain is narrowed to the exact
    // hosts on the list, unless a "*." entry covers the domain and the domain itself may be opened. Empty = ignored.
    public static List<KeyValuePair<string, string>> Targets(CookieItem c, List<string> allow)
    {
        var o = new List<KeyValuePair<string, string>>();
        if (c == null)
            return o;
        allow = allow ?? new List<string>();
        string h = c.Domain;
        bool ip = h.Contains(':') || PreviewUrl.Ipv4(h) != null;
        if (!c.HostOnly && !ip && h != "localhost")
        {
            bool subs = PreviewUrl.HostClass(h) == "loopback";
            foreach (var e in allow)
                if (e.StartsWith("*.") && ("." + h).EndsWith(e.Substring(1), StringComparison.Ordinal))
                    subs = true;
            if (subs && Opens(h, allow))
            {
                o.Add(new KeyValuePair<string, string>(h, "." + h));
                return o;
            }
            // a cookie of dev.test with app.dev.test on the list: only for app.dev.test
            foreach (var e in allow)
                if (
                    !e.StartsWith("*.")
                    && !e.Contains(':')
                    && PreviewUrl.Ipv4(e) == null
                    && e.EndsWith("." + h, StringComparison.Ordinal)
                    && Opens(e, allow)
                )
                    o.Add(new KeyValuePair<string, string>(e, e));
        }
        if (Opens(h, allow))
            o.Insert(0, new KeyValuePair<string, string>(h, h));
        return o;
    }

    // The list the user chooses from: sites the preview may open first, then the ignored ones.
    public static List<CookieSite> Sites(List<CookieItem> items, List<string> allow, int max, out int more)
    {
        var map = new Dictionary<string, CookieSite>(StringComparer.Ordinal);
        foreach (var c in items)
        {
            var t = Targets(c, allow);
            if (t.Count == 0)
                Count(map, c.Domain, false);
            else
                foreach (var x in t)
                    Count(map, x.Key, true);
        }
        var l = new List<CookieSite>(map.Values);
        l.Sort((a, b) => a.ok != b.ok ? (a.ok ? -1 : 1) : string.CompareOrdinal(a.host, b.host));
        more = Math.Max(0, l.Count - max);
        if (more > 0)
            l.RemoveRange(max, more);
        return l;
    }

    static void Count(Dictionary<string, CookieSite> map, string host, bool ok)
    {
        string k = (ok ? "1" : "0") + host;
        if (!map.TryGetValue(k, out var s))
            map[k] = s = new CookieSite { host = host, ok = ok };
        s.count++;
    }
}
