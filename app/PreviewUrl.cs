using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

// Which addresses the preview may open and load. The app checks every navigation, new window and network request
// here.
// The same rules as web/preview-url.js, tested with the same cases (tests/preview-url-cases.json). Strict on the raw
// text and never "cleaned", because a cleaned URL points somewhere else. See docs/BROWSER-DESIGN.txt.

// The addresses the user opened in this run. Cookies ignore ports, so a signed-in preview must not go to a port that
// only an agent or a link named.
sealed class PreviewOrigins
{
    readonly List<string> known = new List<string>();
    public const int Max = 500;

    static string Key(PreviewUrlResult r)
    {
        return r == null || !r.Ok ? null
            : r.Kind == "file" ? "file:" + (Os.Mac ? r.Path : r.Path.ToLowerInvariant())
            : r.Host + "|" + r.Port;
    }

    public void Note(PreviewUrlResult r)
    {
        string k = Key(r);
        if (k == null || known.Contains(k))
            return;
        known.Add(k);
        if (known.Count > Max)
            known.RemoveAt(0);
    }

    public bool Has(PreviewUrlResult r)
    {
        string k = Key(r);
        return k != null && known.Contains(k);
    }

    // yes = the user typed this address or answered the question about it
    public bool MustAsk(PreviewUrlResult r, bool signedIn, bool yes)
    {
        return signedIn && !yes && r != null && r.Ok && r.Kind == "http" && r.Cls == "loopback" && !Has(r);
    }
}

sealed class PreviewUrlResult
{
    public bool Ok;
    public string Why = "";
    public string Kind = ""; // "http" | "file"
    public string Url = "",
        Host = "",
        Cls = "",
        Path = "";
    public int Port;
    public bool Listed;
}

static class PreviewUrl
{
    // Sign-in pages pass whole tickets on in the address: Google's have several thousand characters.
    const int Max = 65536,
        MaxHostName = 253,
        MaxPort = 65535;

    // the length of "C:\"
    const int DriveRoot = 3;
    static readonly string[] FileExts = { ".html", ".htm", ".svg" };
    static readonly Regex SchemeRx = new Regex("^([A-Za-z][A-Za-z0-9+.-]*):", RegexOptions.CultureInvariant);
    static readonly Regex HostChars = new Regex("^[a-z0-9_.-]+$", RegexOptions.CultureInvariant);
    static readonly Regex NumTail = new Regex("^(0[xX][0-9a-fA-F]*|[0-9]+)$", RegexOptions.CultureInvariant);
    static readonly Regex Part = new Regex("^(0|[1-9][0-9]{0,2})$", RegexOptions.CultureInvariant);
    static readonly Regex Hex6 = new Regex("^[0-9a-f:]+$", RegexOptions.CultureInvariant);
    static readonly Regex Label = new Regex("^[a-z0-9_-]+(\\.[a-z0-9_-]+)*$", RegexOptions.CultureInvariant);
    static readonly Regex PortRx = new Regex("^[1-9][0-9]{0,4}$", RegexOptions.CultureInvariant);

    public static int[] Ipv4(string h)
    {
        var p = h.Split('.');
        if (p.Length != 4)
            return null;
        var o = new int[4];
        for (int i = 0; i < 4; i++)
        {
            if (!Part.IsMatch(p[i]))
                return null;
            int n = int.Parse(p[i]);
            if (n > 255)
                return null;
            o[i] = n;
        }
        return o;
    }

    static bool NumericTail(string h)
    {
        int d = h.LastIndexOf('.');
        return NumTail.IsMatch(d < 0 ? h : h.Substring(d + 1));
    }

    // "loopback" | "unspecified" | "private" | "public" | "name". h is lowercase, IPv6 without brackets.
    public static string HostClass(string h)
    {
        if (h == "localhost" || h.EndsWith(".localhost", StringComparison.Ordinal))
            return "loopback";
        if (h.Contains(':'))
        {
            if (h == "::1")
                return "loopback";
            if (h == "::")
                return "unspecified";
            if (Regex.IsMatch(h, "^f[cd][0-9a-f]{0,2}:") || Regex.IsMatch(h, "^fe[89ab][0-9a-f]?:"))
                return "private";
            return "public";
        }
        var v = Ipv4(h);
        if (v == null)
            return "name";
        if (v[0] == 127)
            return "loopback";
        if (v[0] == 0)
            return "unspecified";
        if (
            v[0] == 10
            || (v[0] == 172 && v[1] >= 16 && v[1] <= 31)
            || (v[0] == 192 && v[1] == 168)
            || (v[0] == 169 && v[1] == 254)
            || (v[0] == 100 && v[1] >= 64 && v[1] <= 127)
        )
            return "private";
        return "public";
    }

    // The setting preview.allowHosts: a name, "*.suffix" or a local IP address. Public addresses and junk are
    // dropped.
    public static List<string> CleanAllow(IEnumerable<object> list)
    {
        var o = new List<string>();
        if (list == null)
            return o;
        foreach (var x in list)
        {
            if (!(x is string entry))
                continue;
            string e = entry.Trim().ToLowerInvariant();
            if (e.StartsWith("[") && e.EndsWith("]"))
                e = e.Substring(1, e.Length - 2);
            if (e.Length == 0 || e.Length > MaxHostName)
                continue;
            if (e.Contains(':'))
            {
                if (Hex6.IsMatch(e) && HostClass(e) != "public")
                    o.Add(e);
                continue;
            }
            string w = e.StartsWith("*.") ? e.Substring(2) : e;
            if (!Label.IsMatch(w))
                continue;
            if (NumericTail(w))
            {
                if (e != w || Ipv4(w) == null || HostClass(w) == "public")
                    continue;
            }
            o.Add(e);
        }
        return o;
    }

    public static bool Listed(string h, List<string> allow)
    {
        foreach (var e in allow)
        {
            if (e == h)
                return true;
            if (e.StartsWith("*.") && h.EndsWith(e.Substring(1), StringComparison.Ordinal) && h.Length > e.Length - 1)
                return true;
        }
        return false;
    }

    static PreviewUrlResult Bad(string why)
    {
        return new PreviewUrlResult { Ok = false, Why = why };
    }

    // Ends of names that home and office networks use for their own computers.
    static readonly string[] OwnNames =
    {
        ".local",
        ".lan",
        ".home",
        ".internal",
        ".intranet",
        ".corp",
        ".home.arpa",
        ".test",
        ".localhost",
    };

    // A site of the internet. A name without a dot is a computer of the own network.
    static bool IsSite(string host)
    {
        string cls = HostClass(host);
        if (host.Contains(':') || cls != "public" && cls != "name" || !host.Contains('.'))
            return false;
        foreach (var e in OwnNames)
            if (host.EndsWith(e, StringComparison.Ordinal))
                return false;
        return true;
    }

    // allow: the result of CleanAllow. web: the preview shows a website, which the user opened. Then only sites are allowed and
    // nothing of this computer or its network.
    public static PreviewUrlResult Check(string raw, List<string> allow, bool web = false)
    {
        if (string.IsNullOrEmpty(raw))
            return Bad("empty");
        if (raw.Length > Max)
            return Bad("too long");
        foreach (char c in raw)
            if (c < 0x21 || c > 0x7e)
                return Bad("spaces, control or non-ASCII characters");
        allow = allow ?? new List<string>();
        var m = SchemeRx.Match(raw);
        if (!m.Success)
            return Bad("no scheme");
        string scheme = m.Groups[1].Value.ToLowerInvariant();
        if (scheme == "file" && !web)
            return CheckFile(raw.Substring(m.Length));
        if (scheme != "http" && scheme != "https")
            return Bad("scheme " + scheme + ": not allowed");
        string rest = raw.Substring(m.Length);
        if (rest.Contains('\\'))
            return Bad("backslash");
        if (!rest.StartsWith("//"))
            return Bad("missing //");
        rest = rest.Substring(2);
        int end = rest.IndexOfAny(new[] { '/', '?', '#' });
        string auth = end < 0 ? rest : rest.Substring(0, end),
            tail = end < 0 ? "/" : rest.Substring(end);
        if (tail[0] != '/')
            tail = "/" + tail;
        if (auth.Contains('@'))
            return Bad("user name or password in the URL");
        if (auth.Contains('%'))
            return Bad("escaped characters in the host");
        string host,
            port = "";
        if (auth.StartsWith("["))
        {
            int c = auth.IndexOf(']');
            if (c < 0)
                return Bad("bad IPv6 address");
            host = auth.Substring(1, c - 1).ToLowerInvariant();
            string after = auth.Substring(c + 1);
            if (after.Length > 0)
            {
                if (after[0] != ':')
                    return Bad("bad host");
                port = after.Substring(1);
                if (port.Length == 0)
                    return Bad("empty port");
            }
            if (host != "::1" && !Hex6.IsMatch(host))
                return Bad("bad IPv6 address");
            if (host.Contains('.') || host.StartsWith("::ffff"))
                return Bad("non-canonical IP address");
        }
        else
        {
            int c = auth.IndexOf(':');
            host = (c < 0 ? auth : auth.Substring(0, c)).ToLowerInvariant();
            if (c >= 0)
            {
                port = auth.Substring(c + 1);
                if (port.Length == 0)
                    return Bad("empty port");
            }
            if (host.Length == 0)
                return Bad("empty host");
            if (!HostChars.IsMatch(host))
                return Bad("bad characters in the host");
            if (host.EndsWith("."))
                return Bad("trailing dot");
            if (host.StartsWith(".") || host.Contains(".."))
                return Bad("empty label");
            if (NumericTail(host) && Ipv4(host) == null)
                return Bad("non-canonical IP address");
        }
        if (port.Length > 0 && (!PortRx.IsMatch(port) || int.Parse(port) > MaxPort))
            return Bad("bad port");
        string cls = HostClass(host);
        bool listed = !web && Listed(host, allow);
        if (web)
        {
            if (!IsSite(host))
                return Bad("a website cannot open addresses of this computer or its network");
            cls = "web";
        }
        else if (cls != "loopback" && !listed)
        {
            if (cls == "private")
                return Bad("LAN address (add it to preview.allowHosts to allow it)");
            if (cls == "unspecified")
                return Bad("0.0.0.0 is not a real address");
            return Bad("not a local address: open it in your browser");
        }
        string hb = host.Contains(':') ? "[" + host + "]" : host;
        return new PreviewUrlResult
        {
            Ok = true,
            Kind = "http",
            Url = scheme + "://" + hb + (port.Length > 0 ? ":" + port : "") + tail,
            Host = host,
            Port = port.Length > 0 ? int.Parse(port) : (scheme == "https" ? 443 : 80),
            Cls = listed && cls != "loopback" ? "listed" : cls,
            Listed = listed,
        };
    }

    static PreviewUrlResult CheckFile(string rest)
    {
        if (rest.Contains('\\'))
            return Bad("backslash");
        if (!rest.StartsWith("///"))
            return Bad(Os.Say("only local files (file:///C:/...)", "only files on this Mac (file:///...)"));
        string p = rest.Substring(Os.Mac ? 2 : 3);
        int q = p.IndexOfAny(new[] { '?', '#' });
        if (q >= 0)
            p = p.Substring(0, q);
        string d = PercentDecode(p);
        if (d == null)
            return Bad("bad escape");
        foreach (char c in d)
            if (c < 0x20 || c == 0x7f)
                return Bad("control characters");
        if (!Os.Mac)
            d = d.Replace('/', '\\');
        if (!Regex.IsMatch(d, Os.Mac ? "^/[^/]" : "^[A-Za-z]:\\\\"))
            return Bad("only local drive files");
        if (!SafePath.IsPlainFilePath(d))
            return Bad("not a plain local file path");
        string low = d.ToLowerInvariant();
        bool extOk = false;
        foreach (var x in FileExts)
            if (low.EndsWith(x))
                extOk = true;
        if (!extOk)
            return Bad("only .html, .htm and .svg files");
        return new PreviewUrlResult
        {
            Ok = true,
            Kind = "file",
            Url = (Os.Mac ? "file://" : "file:///") + p,
            Cls = "file",
            Path = d,
        };
    }

    // Like decodeURIComponent: a bad escape or invalid UTF-8 gives null.
    public static string PercentDecode(string s)
    {
        var bytes = new List<byte>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '%')
            {
                if (i + 2 >= s.Length || !Uri.IsHexDigit(s[i + 1]) || !Uri.IsHexDigit(s[i + 2]))
                    return null;
                bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                i += 2;
            }
            else
                foreach (var b in Encoding.UTF8.GetBytes(c.ToString()))
                    bytes.Add(b);
        }
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes.ToArray());
        }
        catch
        {
            return null;
        }
    }

    // ---- Every request a page makes ----
    // Dns = a name from allowHosts: allowed only when it resolves to local addresses (AddressesOk).
    public enum Verdict
    {
        Allow,
        Block,
        Dns,
    }

    public static Verdict Request(string url, List<string> allow, bool allowExternal, string fileRoot, out string host, bool web = false)
    {
        host = "";
        if (string.IsNullOrEmpty(url))
            return Verdict.Block;
        if (
            url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
            || url == "about:blank"
        )
            return Verdict.Allow;
        if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return web ? Verdict.Block : FileRequest(url, fileRoot);
        string u = AsHttp(url);
        if (u == null)
            return Verdict.Block;
        if (web)
            return Check(u, null, true).Ok ? Verdict.Allow : Verdict.Block;
        var r = Check(u, allow);
        if (r.Ok)
        {
            host = r.Host;
            return r.Cls == "listed" && HostClass(r.Host) == "name" ? Verdict.Dns : Verdict.Allow;
        }
        if (!allowExternal)
            return Verdict.Block;
        // "Allow external resources": public hosts only; the local network and odd forms stay blocked
        var ext = Check(u, new List<string> { HostOf(u) });
        if (!ext.Ok)
            return Verdict.Block;
        string cls = HostClass(ext.Host);
        return cls == "public" || cls == "name" ? Verdict.Allow : Verdict.Block;
    }

    // ws and wss as http and https; null for every other scheme.
    static string AsHttp(string url)
    {
        if (url.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
            return "http://" + url.Substring(5);
        if (url.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            return "https://" + url.Substring(6);
        bool web =
            url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        return web ? url : null;
    }

    // A file page may load files from its own folder and below, nothing else.
    static Verdict FileRequest(string url, string fileRoot)
    {
        if (string.IsNullOrEmpty(fileRoot) || !url.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            return Verdict.Block;
        string p = url.Substring(Os.Mac ? 7 : 8);
        int q = p.IndexOfAny(new[] { '?', '#' });
        if (q >= 0)
            p = p.Substring(0, q);
        string d = PercentDecode(p);
        if (d == null)
            return Verdict.Block;
        if (!Os.Mac)
            d = d.Replace('/', '\\');
        if (!SafePath.IsPlainFilePath(d))
            return Verdict.Block;
        try
        {
            d = System.IO.Path.GetFullPath(d);
        }
        catch
        {
            return Verdict.Block;
        }
        if (Os.Mac)
        {
            string top = fileRoot.TrimEnd('/') + "/";
            return d.StartsWith(top, StringComparison.Ordinal) && !(top == "/" && d.IndexOf('/', 1) >= 0) ? Verdict.Allow : Verdict.Block;
        }
        string root = fileRoot.EndsWith("\\") ? fileRoot : fileRoot + "\\";
        if (!d.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return Verdict.Block;
        // a page at the root of a drive gets the files next to it, not the whole drive
        if (root.Length <= DriveRoot && d.IndexOf('\\', root.Length) >= 0)
            return Verdict.Block;
        return Verdict.Allow;
    }

    static string HostOf(string u)
    {
        int s = u.IndexOf("//");
        if (s < 0)
            return "";
        string a = u.Substring(s + 2);
        int e = a.IndexOfAny(new[] { '/', '?', '#' });
        if (e >= 0)
            a = a.Substring(0, e);
        if (a.Contains('@'))
            return "";
        if (a.StartsWith("["))
        {
            int c = a.IndexOf(']');
            return c > 0 ? a.Substring(1, c - 1).ToLowerInvariant() : "";
        }
        int k = a.IndexOf(':');
        return (k < 0 ? a : a.Substring(0, k)).ToLowerInvariant();
    }

    // ---- What Claude may open or read ----
    // Less than the user: web pages of this computer only, and files only from a folder the user opened a page from
    // in this run. Checked on preview.open and again on every read, because an allowed page can move the preview
    // elsewhere.
    // ownerDirs: full folder paths, kept in memory only.
    public static PreviewUrlResult AgentCheck(string raw, List<string> allow, IEnumerable<string> ownerDirs)
    {
        var r = Check(raw, allow);
        if (!r.Ok)
            return r;
        if (r.Kind == "http")
            return r.Cls == "loopback" ? r : Bad("Claude may open only localhost pages (LAN and allowHosts pages: the owner opens them)");
        return AgentFileOk(r.Path, ownerDirs)
            ? r
            : Bad("Claude may open a local file only from a folder you opened in the preview yourself in this Chilli run");
    }

    // A website and nothing of this PC or its network: for agents that may use the whole browser.
    public static bool IsWebsite(string raw, List<string> allow)
    {
        return !Check(raw, allow).Ok && Check(raw, null, true).Ok;
    }

    // While Claude may read the page on top, that page must not pull in a host that only the user may open: it would
    // show up in the screenshot or the text. True = block this request. Everything Check refuses is blocked anyway.
    public static bool AgentSubBlocked(string url, List<string> allow)
    {
        if (string.IsNullOrEmpty(url))
            return false;
        string u = AsHttp(url);
        if (u == null)
            return false;
        var r = Check(u, allow);
        return r.Ok && r.Cls != "loopback";
    }

    public static bool AgentFileOk(string path, IEnumerable<string> ownerDirs)
    {
        if (string.IsNullOrEmpty(path) || ownerDirs == null || !SafePath.IsPlainFilePath(path))
            return false;
        string d;
        try
        {
            d = System.IO.Path.GetFullPath(path);
        }
        catch
        {
            return false;
        }
        foreach (var dir in ownerDirs)
        {
            if (string.IsNullOrEmpty(dir))
                continue;
            string root = dir.EndsWith("\\") ? dir : dir + "\\";
            if (!d.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                continue;
            if (root.Length <= DriveRoot && d.IndexOf('\\', root.Length) >= 0)
                continue;
            return true;
        }
        return false;
    }

    // While agents use a website, its name must stand for the internet: a name of the internet can point at this PC or its network.
    public static bool AddressesPublic(IPAddress[] addrs)
    {
        if (addrs == null || addrs.Length == 0)
            return false;
        foreach (var a in addrs)
            if (!IsPublic(a))
                return false;
        return true;
    }

    static readonly byte[] Nat64 = { 0, 0x64, 0xff, 0x9b, 0, 0, 0, 0, 0, 0, 0, 0 };

    static bool IsPublic(IPAddress a)
    {
        var b = a.GetAddressBytes();
        if (b.Length == 16)
        {
            bool nat = true,
                old = true; // ::a.b.c.d, which also covers :: and ::1
            for (int i = 0; i < 12; i++)
            {
                nat &= b[i] == Nat64[i];
                old &= b[i] == 0;
            }
            if (a.IsIPv4MappedToIPv6 || nat || old)
                return IsPublic(new IPAddress(new[] { b[12], b[13], b[14], b[15] }));
            if (b[0] == 0x20 && b[1] == 2) // 6to4
                return IsPublic(new IPAddress(new[] { b[2], b[3], b[4], b[5] }));
            return (b[0] & 0xe0) == 0x20; // 2000::/3 is all of the internet
        }
        return HostClass(a.ToString()) == "public" && b[0] < 224 && !(b[0] == 198 && (b[1] & 0xfe) == 18);
    }

    // A name from allowHosts may resolve to loopback and private addresses only, so it cannot be turned to the
    // internet.
    public static bool AddressesOk(IPAddress[] addrs)
    {
        if (addrs == null || addrs.Length == 0)
            return false;
        foreach (var a in addrs)
        {
            var x = a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;
            string cls = HostClass(
                x.AddressFamily == AddressFamily.InterNetworkV6 ? x.ToString().Split('%')[0].ToLowerInvariant() : x.ToString()
            );
            if (cls != "loopback" && cls != "private")
                return false;
        }
        return true;
    }
}
