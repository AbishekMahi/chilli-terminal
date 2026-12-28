using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;

// Localhost preview. URL allow-list (same cases as tests/test-preview.js), request-time verdicts, ring buffer
// caps and redaction.
static class PreviewTests
{
    static List<string> Allow(JsonElement c)
    {
        var raw = new List<object>();
        if (c.TryGetProperty("allow", out var a))
            foreach (var x in a.EnumerateArray())
                raw.Add(x.ValueKind == JsonValueKind.String ? x.GetString() : (object)x.ToString());
        return PreviewUrl.CleanAllow(raw);
    }

    static string Cases(string s)
    {
        return OperatingSystem.IsMacOS()
            ? System.Text.RegularExpressions.Regex.Replace(
                s,
                "file:///([A-Za-z]):/",
                m => "file:///" + m.Groups[1].Value.ToLowerInvariant() + "/"
            )
            : s;
    }

    public static void Run(string dir, Action<string, Func<bool>> T)
    {
        using (var d = JsonDocument.Parse(Cases(File.ReadAllText(Path.Combine(dir, "preview-url-cases.json")))))
            foreach (var c in d.RootElement.EnumerateArray())
            {
                string u = c.GetProperty("u").GetString();
                bool want = c.GetProperty("ok").GetBoolean();
                string wantUrl = c.TryGetProperty("url", out var wu) ? wu.GetString() : null;
                var allow = Allow(c);
                T(
                    "PreviewUrl.Check " + JsonSerializer.Serialize(u.Length > 70 ? u.Substring(0, 70) : u),
                    () =>
                    {
                        var r = PreviewUrl.Check(u, allow);
                        if (r.Ok != want)
                        {
                            Console.WriteLine("  got ok=" + r.Ok + " why=" + r.Why);
                            return false;
                        }
                        if (want && wantUrl != null && r.Url != wantUrl)
                        {
                            Console.WriteLine("  got url " + r.Url);
                            return false;
                        }
                        return want || r.Why.Length > 0;
                    }
                );
            }
        T("PreviewUrl.Check null", () => !PreviewUrl.Check(null, null).Ok);
        // the pattern of a route for the block list of WebKit on a Mac
        T("UrlFilter stars", () => PreviewWords.UrlFilter("**/api/*") == "^.*/api/[^/]*$");
        T(
            "UrlFilter signs are words",
            () => PreviewWords.UrlFilter("http://a.test/x?(1)|[2]{3}+$") == "^http://a\\.test/x.\\(1\\)\\|\\[2\\]\\{3\\}\\+\\$$"
        );
        T("UrlFilter plain ASCII only", () => PreviewWords.UrlFilter("**/caf\u00e9") == null && PreviewWords.UrlFilter("a b") == null);
        T("UrlFilter empty", () => PreviewWords.UrlFilter("") == null);
        T("UrlFilter a row of stars is one", () => PreviewWords.UrlFilter("a" + new string('*', 400)) == "^a.*$");
        T("UrlFilter four stars", () => PreviewWords.UrlFilter("**a*b*c**") != null && PreviewWords.Stars("**a*b*c**") == 4);
        T("UrlFilter too many stars", () => PreviewWords.UrlFilter("*a*b*c*d*") == null);
        T("a route that is not a stop keeps its stars", () => PreviewWords.Glob("*a*b*c*d*") != null);
        T("RuleName differs with the list", () => PreviewWords.RuleName("[1]") != PreviewWords.RuleName("[2]"));
        T("RuleName same list", () => PreviewWords.RuleName("[1]") == PreviewWords.RuleName("[1]"));
        var lan = new List<string> { "dev.test" };
        T("real click: own tab, local page", () => PreviewUrl.RealClickMay(true, false, "http://localhost:3000/", lan));
        T("real click: never on a website", () => !PreviewUrl.RealClickMay(true, true, "https://example.com/", lan));
        T("real click: not a website in a local tab", () => !PreviewUrl.RealClickMay(true, false, "https://example.com/", lan));
        T("real click: never in the tab of the user", () => !PreviewUrl.RealClickMay(false, false, "http://localhost:3000/", lan));
        T(
            "real click: not on a page that cannot be placed",
            () =>
                new[] { "about:blank", "data:text/html,x", "blob:https://example.com/1", "::" }.All(a =>
                    !PreviewUrl.RealClickMay(true, false, a, lan)
                )
        );
        T("real click: not without a page", () => !PreviewUrl.RealClickMay(true, false, "", lan));
        T(
            "PageGate: messages per second",
            () =>
            {
                var g = new PageGate(2, 100);
                return g.Let(1, 5000) && g.Let(1, 5001) && !g.Let(1, 5999) && g.Let(1, 6000);
            }
        );
        T(
            "PageGate: size per second",
            () =>
            {
                var g = new PageGate(10, 100);
                return !g.Let(101, 5000) && g.Let(100, 5000) && !g.Let(1, 5000);
            }
        );
        T(
            "ContentBudget: the oldest goes first",
            () =>
            {
                var gone = new List<int>();
                var b = new ContentBudget(100, 10);
                b.Add(60, () => gone.Add(1));
                b.Add(30, () => gone.Add(2));
                b.Add(50, () => gone.Add(3));
                b.Add(500, () => gone.Add(4));
                return string.Join(",", gone) == "1,2,3,4" && b.Used == 0;
            }
        );
        T(
            "ContentBudget: count",
            () =>
            {
                int gone = 0;
                var b = new ContentBudget(100, 2);
                for (int i = 0; i < 5; i++)
                    b.Add(1, () => gone++);
                return gone == 3 && b.Used == 2;
            }
        );
        T(
            "CleanAllow drops public IPs and junk",
            () =>
                string.Join(
                    ",",
                    PreviewUrl.CleanAllow(
                        new object[]
                        {
                            "Dev.Test",
                            "*.app.test",
                            "8.8.8.8",
                            "192.168.1.2",
                            "[fd00::2]",
                            "2001:db8::1",
                            "a b",
                            "",
                            7,
                            "*.",
                            "0x7f.1",
                            "127.0.0.1",
                        }
                    )
                ) == "dev.test,*.app.test,192.168.1.2,fd00::2,127.0.0.1"
        );

        // request-time verdicts (canonical URLs as Chromium reports them)
        var none = new List<string>();
        var dev = PreviewUrl.CleanAllow(new object[] { "dev.test", "192.168.1.5" });
        string h;
        T(
            "Request localhost module",
            () => PreviewUrl.Request("http://localhost:5173/src/main.ts?t=1", none, false, null, out h) == PreviewUrl.Verdict.Allow
        );
        T(
            "Request ws HMR on localhost",
            () => PreviewUrl.Request("ws://localhost:5173/", none, false, null, out h) == PreviewUrl.Verdict.Allow
        );
        T(
            "Request CDN blocked when the user blocks other sites",
            () => PreviewUrl.Request("https://cdn.jsdelivr.net/npm/x.js", none, false, null, out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request CDN allowed with external on",
            () => PreviewUrl.Request("https://cdn.jsdelivr.net/npm/x.js", none, true, null, out h) == PreviewUrl.Verdict.Allow
        );
        T(
            "Request LAN stays blocked with external on",
            () => PreviewUrl.Request("http://192.168.1.9/x", none, true, null, out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request metadata IP blocked with external on",
            () => PreviewUrl.Request("http://169.254.169.254/latest", none, true, null, out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request names of the own network blocked with external on",
            () =>
                new[] { "http://router/x", "http://nas.local/x", "https://build.corp/x", "http://dev.test/x", "wss://box.lan/x" }.All(u =>
                    PreviewUrl.Request(u, none, true, null, out h) == PreviewUrl.Verdict.Block
                )
        );
        T(
            "Request own pages and listed names load with external on",
            () =>
                PreviewUrl.Request("http://localhost:3000/x", none, true, null, out h) == PreviewUrl.Verdict.Allow
                && PreviewUrl.Request("http://dev.test/x", dev, true, null, out h) == PreviewUrl.Verdict.Dns
                && PreviewUrl.Request("wss://live.example.com/x", none, true, null, out h) == PreviewUrl.Verdict.Allow
        );
        T(
            "Request 0.0.0.0 blocked with external on",
            () => PreviewUrl.Request("http://0.0.0.0:3000/", none, true, null, out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request userinfo blocked with external on",
            () => PreviewUrl.Request("http://a@evil.com/", none, true, null, out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request listed name needs DNS",
            () => PreviewUrl.Request("http://dev.test/x", dev, false, null, out h) == PreviewUrl.Verdict.Dns && h == "dev.test"
        );
        T(
            "Request listed IP allowed",
            () => PreviewUrl.Request("http://192.168.1.5/x", dev, false, null, out h) == PreviewUrl.Verdict.Allow
        );
        T(
            "Request data/blob allowed",
            () =>
                PreviewUrl.Request("data:image/png;base64,AA", none, false, null, out h) == PreviewUrl.Verdict.Allow
                && PreviewUrl.Request("blob:http://localhost:1/x", none, false, null, out h) == PreviewUrl.Verdict.Allow
        );
        T("Request chrome:// blocked", () => PreviewUrl.Request("chrome://settings/", none, true, null, out h) == PreviewUrl.Verdict.Block);
        T(
            "Request file under the opened folder",
            () => PreviewUrl.Request("file:///C:/site/css/a.css", none, false, @"C:\site", out h) == PreviewUrl.Verdict.Allow
        );
        T(
            "Request file outside the opened folder",
            () => PreviewUrl.Request("file:///C:/Users/x/.ssh/id_rsa", none, false, @"C:\site", out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request file prefix trick",
            () => PreviewUrl.Request("file:///C:/site2/a.css", none, false, @"C:\site", out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request file dot-dot",
            () => PreviewUrl.Request("file:///C:/site/../secret.txt", none, false, @"C:\site", out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request file UNC",
            () => PreviewUrl.Request("file://server/share/a.css", none, false, @"C:\site", out h) == PreviewUrl.Verdict.Block
        );
        T(
            "Request file without a file page",
            () => PreviewUrl.Request("file:///C:/site/a.css", none, false, null, out h) == PreviewUrl.Verdict.Block
        );
        T(
            "AddressesOk loopback/private",
            () => PreviewUrl.AddressesOk(new[] { IPAddress.Parse("127.0.0.1"), IPAddress.Parse("::1"), IPAddress.Parse("192.168.0.3") })
        );
        T(
            "a website of an agent: only addresses of the internet",
            () =>
            {
                bool Pub(string a) => PreviewUrl.AddressesPublic(new[] { IPAddress.Parse(a) });
                foreach (var a in "93.184.216.34 2606:4700::1111 64:ff9b::5db8:d822".Split(' '))
                    if (!Pub(a))
                        return false;
                foreach (
                    var a in "127.0.0.1 10.1.2.3 192.168.1.1 169.254.169.254 100.64.0.1 0.0.0.0 224.0.0.1 198.18.0.1 255.255.255.255 ::1 :: ::ffff:127.0.0.1 fe80::1 fd00::1 fec0::1 ff02::1 64:ff9b::7f00:1 2002:7f00:1::1 ::7f00:1".Split(
                        ' '
                    )
                )
                    if (Pub(a))
                        return false;
                return !PreviewUrl.AddressesPublic(new[] { IPAddress.Parse("93.184.216.34"), IPAddress.Parse("127.0.0.1") })
                    && !PreviewUrl.AddressesPublic(new IPAddress[0]);
            }
        );
        T("AddressesOk mapped loopback", () => PreviewUrl.AddressesOk(new[] { IPAddress.Parse("::ffff:127.0.0.1") }));
        T(
            "AddressesOk refuses public (rebinding)",
            () => !PreviewUrl.AddressesOk(new[] { IPAddress.Parse("127.0.0.1"), IPAddress.Parse("93.184.216.34") })
        );
        T("AddressesOk refuses empty", () => !PreviewUrl.AddressesOk(new IPAddress[0]) && !PreviewUrl.AddressesOk(null));
        T(
            "PercentDecode utf8",
            () =>
                PreviewUrl.PercentDecode("caf%C3%A9") == "café"
                && PreviewUrl.PercentDecode("%E0%A4%A") == null
                && PreviewUrl.PercentDecode("%FF") == null
        );

        // ring buffer: capped, oldest dropped, since/limit
        var ring = new Ring<ConsoleEntry>(1000);
        for (int i = 0; i < 2500; i++)
            ring.Add(new ConsoleEntry { text = "m" + i }, (e, s) => e.seq = s);
        T("Ring caps at 1000", () => ring.Count == 1000 && ring.LastSeq == 2500);
        T(
            "Ring keeps the newest",
            () =>
            {
                var all = ring.Since(0, 0, e => e.seq);
                return all.Count == 1000 && all[0].text == "m1500" && all[999].text == "m2499";
            }
        );
        T(
            "Ring since",
            () =>
            {
                var s = ring.Since(2490, 0, e => e.seq);
                return s.Count == 10 && s[0].seq == 2491;
            }
        );
        T(
            "Ring limit gives the newest",
            () =>
            {
                var s = ring.Since(0, 5, e => e.seq);
                return s.Count == 5 && s[4].seq == 2500;
            }
        );
        T(
            "Ring clear",
            () =>
            {
                ring.Clear();
                return ring.Count == 0 && ring.Since(0, 0, e => e.seq).Count == 0;
            }
        );
        var net = new Ring<NetEntry>(500);
        for (int i = 0; i < 800; i++)
            net.Add(new NetEntry(), (e, s) => e.seq = s);
        T("Network ring caps at 500", () => net.Count == 500);

        // Which addresses the user opened
        PreviewUrlResult C(string u)
        {
            return PreviewUrl.Check(u, new List<string> { "dev.test" });
        }
        T(
            "origins: signed in, an unknown localhost port asks first",
            () =>
            {
                var o = new PreviewOrigins();
                o.Note(C("http://localhost:3000/a"));
                return o.MustAsk(C("http://localhost:9999/"), true, false) && !o.MustAsk(C("http://localhost:3000/b"), true, false);
            }
        );
        T(
            "origins: not signed in, or the user said yes: no question",
            () =>
            {
                var o = new PreviewOrigins();
                return !o.MustAsk(C("http://localhost:9999/"), false, false) && !o.MustAsk(C("http://localhost:9999/"), true, true);
            }
        );
        T(
            "origins: the question alone opens nothing up",
            () =>
            {
                var o = new PreviewOrigins();
                o.MustAsk(C("http://localhost:9999/"), true, false);
                return !o.Has(C("http://localhost:9999/"));
            }
        );
        T(
            "origins: the default port is a port, another host name is another address",
            () =>
            {
                var o = new PreviewOrigins();
                o.Note(C("http://localhost/"));
                return o.Has(C("http://localhost:80/x"))
                    && !o.Has(C("https://localhost/"))
                    && !o.Has(C("http://127.0.0.1/"))
                    && !o.Has(C("http://app.localhost/"));
            }
        );
        T(
            "origins: refused, empty and about:blank are never known",
            () =>
            {
                var o = new PreviewOrigins();
                foreach (var u in new[] { "about:blank", "", "http://example.com/" })
                {
                    o.Note(C(u));
                    if (o.Has(C(u)))
                        return false;
                }
                o.Note(null);
                return !o.Has(null);
            }
        );
        T(
            "origins: a file counts alone, not its folder",
            () =>
            {
                var o = new PreviewOrigins();
                o.Note(C("file:///C:/work/a.html"));
                return o.Has(C("file:///c:/work/A.html"))
                    && !o.Has(C("file:///C:/work/b.html"))
                    && !o.MustAsk(C("file:///C:/work/b.html"), true, false);
            }
        );
        T(
            "origins: full list forgets the oldest (asked again)",
            () =>
            {
                var o = new PreviewOrigins();
                for (int i = 0; i <= PreviewOrigins.Max; i++)
                    o.Note(C("http://localhost:" + (2000 + i) + "/"));
                return !o.Has(C("http://localhost:2000/")) && o.Has(C("http://localhost:2001/"));
            }
        );
        // redaction
        T("Header Authorization redacted", () => PreviewRedact.Header("Authorization", "Bearer abc") == "[redacted]");
        T(
            "Header Cookie redacted",
            () => PreviewRedact.Header("cookie", "sid=1") == "[redacted]" && PreviewRedact.Header("Set-Cookie", "a=b") == "[redacted]"
        );
        T(
            "Header x-api-key / custom token redacted",
            () => PreviewRedact.Header("X-Api-Key", "k") == "[redacted]" && PreviewRedact.Header("X-My-Token", "t") == "[redacted]"
        );
        T("Header content-type kept", () => PreviewRedact.Header("Content-Type", "text/html") == "text/html");
        T(
            "Url query secrets redacted",
            () =>
                PreviewRedact.Url("http://localhost:3000/cb?code=abc&state=1&access_token=xyz&page=2")
                == "http://localhost:3000/cb?code=redacted&state=1&access_token=redacted&page=2"
        );
        T(
            "Url: the ticket of a sign-in redacted",
            () => PreviewRedact.Url("https://a.example.com/SetSID?ssdc=1&sidt=ALWU2") == "https://a.example.com/SetSID?ssdc=1&sidt=redacted"
        );
        T(
            "Check: the long address of a sign-in passes, an endless one does not",
            () =>
                PreviewUrl.Check("https://a.example.com/SetSID?sidt=" + new string('a', 20000), null, true).Ok
                && !PreviewUrl.Check("https://a.example.com/SetSID?sidt=" + new string('a', 70000), null, true).Ok
        );
        T("Url userinfo and fragment removed", () => PreviewRedact.Url("http://u:p@localhost/x#id_token=abc") == "http://localhost/x");
        T("Url capped", () => PreviewRedact.Url("http://localhost/" + new string('a', 5000)).Length <= PreviewRedact.MaxUrl + 1);
        T(
            "Text redacts URLs inside console messages",
            () =>
                PreviewRedact
                    .Text(
                        "Access to fetch at 'https://example.com/api?token=SECRET123' from origin 'http://127.0.0.1:9412' has been blocked",
                        2000
                    )
                    .IndexOf("SECRET123") < 0
        );
        T(
            "Text keeps lines, drops escapes, caps",
            () =>
                PreviewRedact.Text("a\r\nb\u001b[31m", 100) == "a\nb [31m" && PreviewRedact.Text(new string('x', 9000), 2000).Length == 2001
        );
    }
}
