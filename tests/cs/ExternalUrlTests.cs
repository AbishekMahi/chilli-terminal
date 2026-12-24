using System;

// Which addresses may be handed to the default browser, and how they are written (app\ExternalUrl.cs).
static class ExternalUrlTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        T("browser address: plain https kept", () => ExternalUrl.Safe("https://example.com/a?b=1#c") == "https://example.com/a?b=1#c");
        T("browser address: http kept, uppercase scheme ok", () => ExternalUrl.Safe("HTTP://localhost:3000/") == "HTTP://localhost:3000/");
        T("browser address: double quote percent-encoded", () => ExternalUrl.Safe("https://e.com/a\"b") == "https://e.com/a%22b");
        T(
            "browser address: quote break-out attempt neutralised",
            () =>
            {
                var s = ExternalUrl.Safe("https://e.com/\"--incognito\"x");
                return s != null && s.IndexOf('"') < 0;
            }
        );
        T(
            "browser address: < > ` { } | ^ encoded",
            () => ExternalUrl.Safe("https://e.com/<a>`{}|^") == "https://e.com/%3Ca%3E%60%7B%7D%7C%5E"
        );
        foreach (
            var u in new[]
            {
                "https://e.com/a b",
                "https://e.com/a\tb",
                "https://e.com/a\r\nb",
                "https://e.com/\u0000",
                "https://e.com/\u007f",
                "https://e.com/\u00e9",
                "https://e.com\\..\\x",
                "https://e.com/\u202e",
            }
        )
            T(
                "browser address: refuses spaces / controls / non-ASCII / backslash: "
                    + u.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t"),
                () => ExternalUrl.Safe(u) == null
            );
        foreach (
            var u in new[]
            {
                "file:///C:/Windows/system32/calc.exe",
                "javascript:alert(1)",
                "ms-settings:",
                "C:\\x.exe",
                "\\\\server\\share",
                "//e.com",
                "mailto:a@b.c",
                "data:text/html,x",
                "ftp://e.com",
            }
        )
            T("browser address: refuses non-http(s) scheme: " + u, () => ExternalUrl.Safe(u) == null);
        T(
            "browser address: mailto only when the caller allows it",
            () =>
                ExternalUrl.Safe("mailto:a@b.c", true) == "mailto:a@b.c"
                && ExternalUrl.Safe("mailto:", true) == null
                && ExternalUrl.Safe("mailto:a\"@b", true) == "mailto:a%22@b"
        );
        T("browser address: refuses user info", () => ExternalUrl.Safe("https://bank.com@evil.com/") == null);
        T("browser address: refuses empty host", () => ExternalUrl.Safe("https:///x") == null && ExternalUrl.Safe("http://") == null);
        T(
            "browser address: refuses too long",
            () =>
                ExternalUrl.Safe("https://e.com/" + new string('a', 5000)) == null
                && ExternalUrl.Safe(null) == null
                && ExternalUrl.Safe("") == null
        );
    }
}
