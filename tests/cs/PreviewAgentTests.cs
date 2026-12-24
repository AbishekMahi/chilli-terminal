using System;
using System.Collections.Generic;
using System.IO;

// What an agent may open and read in the preview, and which files a page from disk may load (app\PreviewUrl.cs).
static class PreviewAgentTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string site = "C:\\featL5\\feat-site",
            other = "C:\\featL5\\feat-other"; // pure path checks: nothing is created on disk
        string F(string p) => "file:///" + p.Replace('\\', '/');
        var none = new List<string>();
        var owner = new List<string> { site };
        T(
            "agent preview: localhost http allowed",
            () =>
                PreviewUrl.AgentCheck("http://localhost:5173/", none, none).Ok
                && PreviewUrl.AgentCheck("http://127.0.0.1:8080/x", none, none).Ok
                && PreviewUrl.AgentCheck("http://[::1]:3000/", none, none).Ok
        );
        T(
            "agent preview: LAN address refused even when listed in allowHosts",
            () =>
            {
                var allow = PreviewUrl.CleanAllow(new object[] { "192.168.1.5", "devbox.lan" });
                return PreviewUrl.Check("http://192.168.1.5/", allow).Ok
                    && !PreviewUrl.AgentCheck("http://192.168.1.5/", allow, none).Ok
                    && !PreviewUrl.AgentCheck("http://devbox.lan/", allow, none).Ok;
            }
        );
        T("agent preview: public internet refused", () => !PreviewUrl.AgentCheck("https://example.com/", none, none).Ok);
        // Inside a page Claude reads, LAN / allowHosts frames and subresources are blocked
        T(
            "agent preview: listed LAN IP and allowHosts name blocked as subframe/subresource (http, https, ws, wss)",
            () =>
            {
                var allow = PreviewUrl.CleanAllow(new object[] { "192.168.1.5", "devbox.lan", "*.corp" });
                return PreviewUrl.AgentSubBlocked("http://192.168.1.5/", allow)
                    && PreviewUrl.AgentSubBlocked("https://devbox.lan:8443/api", allow)
                    && PreviewUrl.AgentSubBlocked("ws://192.168.1.5:9000/live", allow)
                    && PreviewUrl.AgentSubBlocked("wss://build.corp/x", allow)
                    && PreviewUrl.AgentSubBlocked("HTTP://DEVBOX.LAN/", allow);
            }
        );
        T(
            "agent preview: loopback subresources stay allowed",
            () =>
                !PreviewUrl.AgentSubBlocked("http://localhost:5173/app.js", none)
                && !PreviewUrl.AgentSubBlocked("http://127.0.0.1:8080/api", none)
                && !PreviewUrl.AgentSubBlocked("ws://[::1]:3000/hmr", none)
                && !PreviewUrl.AgentSubBlocked("http://localhost:5173/", PreviewUrl.CleanAllow(new object[] { "devbox.lan" }))
        );
        T(
            "agent preview: non-http and unlisted URLs are left to the user's rules (not this check)",
            () =>
                !PreviewUrl.AgentSubBlocked("data:text/plain,x", none)
                && !PreviewUrl.AgentSubBlocked("blob:http://localhost/1", none)
                && !PreviewUrl.AgentSubBlocked("file:///C:/site/a.png", none)
                && !PreviewUrl.AgentSubBlocked("https://cdn.example.com/x.js", none)
                && !PreviewUrl.AgentSubBlocked("", none)
                && !PreviewUrl.AgentSubBlocked(null, none)
        );
        T(
            "agent preview: a file with no user folder refused",
            () => !PreviewUrl.AgentCheck(F(Path.Combine(site, "index.html")), none, none).Ok
        );
        T(
            "agent preview: a file in the user's folder allowed",
            () => PreviewUrl.AgentCheck(F(Path.Combine(site, "index.html")), none, owner).Ok
        );
        T(
            "agent preview: a file in a subfolder of the user's folder allowed",
            () => PreviewUrl.AgentCheck(F(Path.Combine(site, "sub", "b.html")), none, owner).Ok
        );
        T(
            "agent preview: a file in another folder refused",
            () => !PreviewUrl.AgentCheck(F(Path.Combine(other, "x.html")), none, owner).Ok
        );
        T(
            "agent preview: a sibling folder with the same prefix refused",
            () => !PreviewUrl.AgentCheck(F(site + "-evil\\x.html"), none, owner).Ok
        );
        T(
            "agent preview: .. escape refused",
            () =>
                !PreviewUrl.AgentCheck(F(Path.Combine(site, "..", "feat-other", "x.html")), none, owner).Ok
                && !PreviewUrl.AgentFileOk(site + "\\..\\feat-other\\x.html", owner)
        );
        T(
            "agent preview: percent-encoded .. escape refused",
            () => !PreviewUrl.AgentCheck(F(site) + "/%2e%2e/feat-other/x.html", none, owner).Ok
        );
        T(
            "agent preview: drive-root user page: only files next to it",
            () =>
            {
                var root = new List<string> { "C:\\" };
                return PreviewUrl.AgentFileOk("C:\\page.html", root) && !PreviewUrl.AgentFileOk("C:\\Users\\me\\secret.html", root);
            }
        );
        T("agent preview: case-insensitive folder match", () => PreviewUrl.AgentFileOk(site.ToUpperInvariant() + "\\a.html", owner));
        T(
            "agent preview: non-html file still refused by the normal rules",
            () => !PreviewUrl.AgentCheck(F(Path.Combine(site, "a.txt")), none, owner).Ok
        );
        T(
            "agent preview: UNC / device paths refused",
            () =>
                !PreviewUrl.AgentFileOk("\\\\server\\share\\a.html", new List<string> { "\\\\server\\share" })
                && !PreviewUrl.AgentFileOk("C:\\site\\con.html", new List<string> { "C:\\site" })
        );
        T("agent preview: null user list refused", () => !PreviewUrl.AgentFileOk(Path.Combine(site, "a.html"), null));
        FilePages(T);
    }

    static void FilePages(Action<string, Func<bool>> T)
    {
        // A file page at a drive root may load files next to it, not the rest of the drive
        var none = new List<string>();
        string h;
        T(
            "drive-root page: sibling file allowed",
            () => PreviewUrl.Request("file:///C:/style.css", none, false, "C:\\", out h) == PreviewUrl.Verdict.Allow
        );
        T(
            "drive-root page: file in a subfolder refused",
            () => PreviewUrl.Request("file:///C:/Users/me/secret.txt", none, false, "C:\\", out h) == PreviewUrl.Verdict.Block
        );
        T(
            "normal folder page: subfolder still allowed",
            () => PreviewUrl.Request("file:///C:/site/img/a.png", none, false, "C:\\site", out h) == PreviewUrl.Verdict.Allow
        );
    }
}
