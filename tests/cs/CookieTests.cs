using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

// Cookie files the user imports (app\PreviewCookies.cs): both formats, hostile files, which hosts may get what.
static class CookieTests
{
    static readonly DateTime Now = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    static CookieFileResult P(string s)
    {
        return CookieFile.Parse(Encoding.UTF8.GetBytes(s), Now);
    }

    static string L(
        string dom,
        string sub = "FALSE",
        string path = "/",
        string sec = "FALSE",
        string exp = "1900000000",
        string name = "sid",
        string val = "v1"
    )
    {
        return string.Join("\t", dom, sub, path, sec, exp, name, val) + "\n";
    }

    static List<string> A(params object[] h)
    {
        return PreviewUrl.CleanAllow(h);
    }

    static string To(string dom, bool hostOnly, params object[] allow)
    {
        return string.Join(
            " ",
            CookieFile.Targets(new CookieItem { Domain = dom, HostOnly = hostOnly }, A(allow)).Select(x => x.Key + ">" + x.Value)
        );
    }

    public static void Run(string dir, Action<string, Func<bool>> T)
    {
        const string H = "# Netscape HTTP Cookie File\r\n";
        T(
            "cookies.txt: one cookie",
            () =>
            {
                var r = P(H + L("localhost").Replace("\n", "\r\n"));
                var c = r.Items.Single();
                return r.Ok
                    && r.Bad == 0
                    && c.Domain == "localhost"
                    && c.HostOnly
                    && c.Name == "sid"
                    && c.Value == "v1"
                    && !c.HttpOnly
                    && !c.Secure
                    && c.Expires > Now;
            }
        );
        T(
            "cookies.txt: #HttpOnly_, secure, dot domain, session",
            () =>
            {
                var c = P(H + "#HttpOnly_" + L(".Dev.Test", "TRUE", "/a", "TRUE", "0")).Items.Single();
                return c.HttpOnly && c.Secure && !c.HostOnly && c.Domain == "dev.test" && c.Path == "/a" && c.Expires == null;
            }
        );
        T("cookies.txt: UTF-8 BOM and comments", () => P("\uFEFF" + H + "# x\n\n" + L("localhost")).Items.Count == 1);
        T("cookies.txt: empty value kept", () => P(L("localhost", val: "")).Items.Single().Value == "");
        T(
            "expired cookies are counted, not kept",
            () =>
            {
                var r = P(L("localhost", exp: "1000") + L("localhost", name: "b"));
                return r.Items.Count == 1 && r.Expired == 1;
            }
        );
        T("far future is cut to 400 days", () => P(L("localhost", exp: "999999999999999999")).Items.Single().Expires == Now.AddDays(400));
        T(
            "same cookie twice: the last wins",
            () =>
            {
                var r = P(L("localhost") + L("localhost", val: "v2"));
                return r.Items.Single().Value == "v2";
            }
        );
        foreach (
            var bad in new Dictionary<string, string>
            {
                { "six fields", "localhost\tFALSE\t/\tFALSE\t0\tsid\n" },
                { "eight fields", L("localhost", val: "a\tb") },
                { "spaces instead of tabs", "localhost FALSE / FALSE 0 sid v\n" },
                { "flag not TRUE/FALSE", L("localhost", "yes") },
                { "negative expiry", L("localhost", exp: "-5") },
                { "expiry overflow", L("localhost", exp: "99999999999999999999999") },
                { "expiry text", L("localhost", exp: "1e9") },
                { "empty name", L("localhost", name: "") },
                { "= in name", L("localhost", name: "a=b") },
                { "; in name", L("localhost", name: "a;b") },
                { "; in value", L("localhost", val: "a; Domain=evil.com") },
                { "CR in value", L("localhost", val: "a\rSet-Cookie: x=y") },
                { "control character", L("localhost", val: "a\u0001") },
                { "non-ASCII value", L("localhost", val: "\u00e9") },
                { "bidi name", L("localhost", name: "a\u202Eb") },
                { "too long", L("localhost", val: new string('x', 5000)) },
                { "path without slash", L("localhost", path: "a") },
                { "path with ;", L("localhost", path: "/;x") },
                { "empty domain", L("") },
                { "domain with port", L("localhost:80") },
                { "domain with @", L("localhost@evil.com") },
                { "domain with slash", L("localhost/x") },
                { "domain with escape", L("localhost%2eevil.com") },
                { "odd IPv4", L("127.1") },
                { "number IPv4", L("2130706433") },
                { "hex IPv4", L("0x7f.0.0.1") },
                { "two dots", L("..dev.test") },
                { "trailing dot", L("localhost.") },
                { "homograph domain", L("loc\u0430lhost") },
            }
        )
            T(
                "cookies.txt dropped: " + bad.Key,
                () =>
                {
                    var r = P(bad.Value + L("localhost", name: "good"));
                    return r.Ok && r.Bad >= 1 && r.Items.Count == 1 && r.Items[0].Name == "good";
                }
            );

        T(
            "JSON: extension export",
            () =>
            {
                var c = P(
                    "[{\"domain\":\".dev.test\",\"expirationDate\":1900000000.5,\"hostOnly\":false,\"httpOnly\":true,\"name\":\"a\",\"path\":\"/\",\"sameSite\":\"no_restriction\",\"secure\":true,\"session\":false,\"storeId\":\"0\",\"value\":\"x\"}]"
                )
                    .Items.Single();
                return c.HttpOnly && c.Secure && !c.HostOnly && c.SameSite == 3 && c.Domain == "dev.test";
            }
        );
        T(
            "JSON: {cookies:[...]} with expires -1",
            () =>
            {
                var c = P(
                    "{\"cookies\":[{\"name\":\"a\",\"value\":\"b\",\"domain\":\"localhost\",\"path\":\"/\",\"expires\":-1,\"httpOnly\":false,\"secure\":false,\"sameSite\":\"Lax\"}],\"origins\":[]}"
                )
                    .Items.Single();
                return c.Expires == null && c.SameSite == 1 && c.HostOnly;
            }
        );
        T("JSON: IPv6 localhost", () => P("[{\"name\":\"a\",\"value\":\"b\",\"domain\":\"[::1]\"}]").Items.Single().Domain == "::1");
        const string G = "{\"name\":\"good\",\"value\":\"b\",\"domain\":\"localhost\"}";
        foreach (
            var bad in new[]
            {
                "5",
                "null",
                "[]",
                "{}",
                "{\"name\":\"a\",\"value\":5,\"domain\":\"localhost\"}",
                "{\"name\":\"a\",\"domain\":\"localhost\"}",
                "{\"name\":\"a\",\"value\":\"b\"}",
                "{\"name\":[\"a\"],\"value\":\"b\",\"domain\":\"localhost\"}",
                "{\"name\":\"a\",\"value\":\"b\",\"domain\":\"localhost\",\"secure\":\"yes\"}",
                "{\"name\":\"a\",\"value\":\"b\",\"domain\":\"localhost\",\"sameSite\":\"weird\"}",
                "{\"name\":\"a\",\"value\":\"b\",\"domain\":\"localhost\",\"expirationDate\":\"soon\"}",
                "{\"name\":\"a\",\"value\":\"b\\r\\nSet-Cookie: x=y\",\"domain\":\"localhost\"}",
                "{\"name\":\"a\",\"value\":\"b\",\"domain\":\"http://localhost/\"}",
                "{\"name\":\"a\",\"value\":\"\\u0000\",\"domain\":\"localhost\"}",
            }
        )
            T(
                "JSON dropped: " + bad,
                () =>
                {
                    var r = P("[" + bad + "," + G + "]");
                    return r.Ok && r.Bad == 1 && r.Items.Single().Name == "good";
                }
            );
        T(
            "JSON: huge expiry number",
            () =>
                P("[{\"name\":\"a\",\"value\":\"b\",\"domain\":\"localhost\",\"expirationDate\":1e300}]").Items.Single().Expires
                == Now.AddDays(400)
        );

        foreach (
            var whole in new Dictionary<string, string>
            {
                { "empty", "" },
                { "blank", " \r\n\t" },
                { "broken JSON", "[{\"name\":\"SECRETVALUE" },
                { "JSON object without cookies", "{\"a\":1}" },
                { "cookies is not a list", "{\"cookies\":{}}" },
                { "deep nesting", new string('[', 5000) },
                { "HTML", "<html>SECRETVALUE</html>" },
                { "NUL", "a\0b" },
            }
        )
            T(
                "file refused without quoting it: " + whole.Key,
                () =>
                {
                    var r = P(whole.Value);
                    return !r.Ok && r.Why.Length > 5 && !r.Why.Contains("SECRET") && r.Items.Count == 0;
                }
            );
        T("file refused: null", () => !CookieFile.Parse(null, Now).Ok);
        T("file refused: not UTF-8", () => !CookieFile.Parse(new byte[] { 0x5b, 0xff, 0xfe, 0x80 }, Now).Ok);
        T("file refused: over 2 MB", () => !CookieFile.Parse(new byte[CookieFile.MaxBytes + 1], Now).Ok);
        T(
            "file refused: over 5000 cookies, none kept",
            () =>
            {
                var sb = new StringBuilder();
                for (int i = 0; i < 5001; i++)
                    sb.Append(L("localhost", name: "n" + i));
                var r = P(sb.ToString());
                return !r.Ok && r.Items.Count == 0;
            }
        );
        T(
            "5000 cookies are fine",
            () =>
            {
                var sb = new StringBuilder();
                for (int i = 0; i < 5000; i++)
                    sb.Append(L("localhost", name: "n" + i));
                return P(sb.ToString()).Items.Count == 5000;
            }
        );

        T("target: localhost", () => To("localhost", true) == "localhost>localhost" && To("localhost", false) == "localhost>localhost");
        T(
            "target: loopback addresses",
            () =>
                To("127.0.0.1", false) == "127.0.0.1>127.0.0.1"
                && To("::1", true) == "::1>::1"
                && To("app.localhost", false) == "app.localhost>.app.localhost"
        );
        T(
            "target: other sites get nothing",
            () =>
                To("example.com", false) == ""
                && To("localhost.evil.com", true) == ""
                && To("192.168.1.5", true) == ""
                && To("8.8.8.8", true, "8.8.8.8") == ""
                && To("com", false) == ""
        );
        T(
            "target: listed host only, also for a domain cookie",
            () => To("dev.test", true, "dev.test") == "dev.test>dev.test" && To("dev.test", false, "dev.test") == "dev.test>dev.test"
        );
        T(
            "target: parent domain cookie is narrowed to the listed host",
            () => To("dev.test", false, "app.dev.test") == "app.dev.test>app.dev.test" && To("dev.test", true, "app.dev.test") == ""
        );
        T("target: no suffix tricks", () => To("dev.test", false, "evildev.test") == "" && To("1.5", false, "192.168.1.5") == "");
        T(
            "target: wildcard entry allows the domain cookie",
            () =>
                To("dev.test", false, "*.dev.test") == ""
                && To("dev.test", false, "*.dev.test", "dev.test") == "dev.test>.dev.test"
                && To("a.dev.test", false, "*.dev.test") == "a.dev.test>.a.dev.test"
                && To("dev.test", true, "*.dev.test") == ""
        );
        T(
            "site list: allowed first, counts, no names or values",
            () =>
            {
                var r = P(L("example.com") + L("localhost") + L("localhost", name: "b"));
                var s = CookieFile.Sites(r.Items, A(), 200, out int more);
                return more == 0 && s.Count == 2 && s[0].ok && s[0].host == "localhost" && s[0].count == 2 && !s[1].ok;
            }
        );
        T(
            "site list: cut at max",
            () =>
            {
                var sb = new StringBuilder(L("localhost"));
                for (int i = 0; i < 300; i++)
                    sb.Append(L("s" + i + ".com"));
                var s = CookieFile.Sites(P(sb.ToString()).Items, A(), 200, out int more);
                return s.Count == 200 && more == 101 && s[0].host == "localhost";
            }
        );
    }
}
