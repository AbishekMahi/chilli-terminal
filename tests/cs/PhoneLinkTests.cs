using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

// The ways a phone can reach this computer: what Tailscale and cloudflared print, which cases are refused, and that a program
// is really gone after Stop. Runs without the real programs; the outputs follow the formats in their source code.
static class PhoneLinkTests
{
    const string Host = "my-pc.tail1234.ts.net";
    const string Status =
        "{\"Version\":\"1.106.7-t0123456789\",\"BackendState\":\"Running\",\"AuthURL\":\"\",\"TailscaleIPs\":[\"100.101.102.103\",\"fd7a:115c:a1e0::1\"],"
        + "\"Self\":{\"ID\":\"n1\",\"HostName\":\"My PC\",\"DNSName\":\"my-pc.tail1234.ts.net.\",\"TailscaleIPs\":[\"100.101.102.103\",\"fd7a:115c:a1e0::1\"],\"Online\":true},"
        + "\"CurrentTailnet\":{\"Name\":\"me@example.com\",\"MagicDNSSuffix\":\"tail1234.ts.net\",\"MagicDNSEnabled\":true},\"Peer\":null}";
    const string Serving443 =
        "{\"TCP\":{\"443\":{\"HTTPS\":true}},\"Web\":{\"my-pc.tail1234.ts.net:443\":{\"Handlers\":{\"/\":{\"Proxy\":\"http://127.0.0.1:3000\"}}}}}";

    static string StatusWith(string from, string to)
    {
        if (!Status.Contains(from))
            throw new ArgumentException(from);
        return Status.Replace(from, to);
    }

    static string StepOf(string json)
    {
        return Tailscale.Read(json).Step;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        StatusTests(T);
        PortTests(T);
        PageTests(T);
        CloudflareTests(T);
        TokenTests(T);
        string dir = Path.Combine(Path.GetTempPath(), "chilli-link-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            ProgramTests(T, dir);
        }
        finally
        {
            Tailscale.ExeOverride = null;
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException) { } // a program that was just ended can hold its file for a moment
        }
    }

    static void StatusTests(Action<string, Func<bool>> T)
    {
        T(
            "tailscale: ready with the name and the address of this computer",
            () =>
            {
                var s = Tailscale.Read(Status);
                return s.Step == Tailscale.Ready && s.Host == Host && s.Ip == "100.101.102.103";
            }
        );
        T(
            "tailscale: every state that is not ready names its own next step",
            () =>
                StepOf(StatusWith("Running", "NeedsLogin")) == Tailscale.SignIn
                && StepOf(StatusWith("Running", "NeedsMachineAuth")) == Tailscale.Approve
                && StepOf(StatusWith("Running", "Stopped")) == Tailscale.Off
                && StepOf(StatusWith("Running", "Starting")) == Tailscale.Starting
                && StepOf(StatusWith("Running", "NoState")) == Tailscale.Starting
                && StepOf(StatusWith("Running", "SomethingNew")) == Tailscale.Unclear
                && StepOf(null) == Tailscale.NotRunning
                && StepOf("") == Tailscale.NotRunning
        );
        T(
            "tailscale: versions before 1.52 are refused",
            () =>
                StepOf(StatusWith("1.106.7-t", "1.50.1-t")) == Tailscale.Old
                && StepOf(StatusWith("1.106.7-t0123456789", "1.52.0")) == Tailscale.Ready
                && StepOf(StatusWith("1.106.7-t0123456789", "2.0")) == Tailscale.Ready
                && StepOf(StatusWith("1.106.7-t0123456789", "junk")) == Tailscale.Old
        );
        T(
            "tailscale: only a plain ts.net name and an address of Tailscale's own range count",
            () =>
                new[] { "", "my-pc.example.com.", "a b.tail1234.ts.net.", "x.ts.net.evil.example.", "https://x.ts.net/a" }.All(n =>
                    StepOf(StatusWith("my-pc.tail1234.ts.net.", n)) == Tailscale.NoName
                )
                && new[] { "192.168.1.5", "100.128.0.1", "100.63.0.1", "junk" }.All(ip =>
                    StepOf(StatusWith("100.101.102.103", ip)) == Tailscale.NoName
                )
        );
        T(
            "tailscale: broken or unexpected answers are never ready",
            () =>
                new[] { "{", "[]", "null", "7", "\"Running\"", "{}", "{\"BackendState\":7}" }.All(j => StepOf(j) == Tailscale.Unclear)
                && StepOf("{\"BackendState\":\"Running\",\"Version\":\"1.90.0\"}") == Tailscale.NoName
                && StepOf("{\"BackendState\":\"Running\",\"Version\":\"1.90.0\",\"Self\":null}") == Tailscale.NoName
        );
        T(
            "tailscale: every step has a sentence for the user",
            () =>
            {
                var steps = new[]
                {
                    Tailscale.Missing,
                    Tailscale.NotRunning,
                    Tailscale.SignIn,
                    Tailscale.Approve,
                    Tailscale.Off,
                    Tailscale.Starting,
                    Tailscale.Old,
                    Tailscale.NoName,
                    Tailscale.Taken,
                    Tailscale.Unclear,
                };
                return steps.Select(Tailscale.Say).Distinct().Count() == steps.Length;
            }
        );
    }

    static void PortTests(Action<string, Func<bool>> T)
    {
        T(
            "tailscale: a port nobody uses is free",
            () =>
                !Tailscale.PortTaken("null\n", 443)
                && !Tailscale.PortTaken("{}", 443)
                && !Tailscale.PortTaken(Serving443.Replace("443", "8443"), 443)
                && !Tailscale.PortTaken("{\"TCP\":null,\"Foreground\":null}", 443)
                && !Tailscale.PortTaken("{\"Services\":{\"svc:web\":{\"TCP\":{\"443\":{\"HTTPS\":true}}}}}", 443)
        );
        T(
            "tailscale: the user's own entry is never replaced: saved, running in the foreground, or only its Funnel switch",
            () =>
                Tailscale.PortTaken(Serving443, 443)
                && Tailscale.PortTaken("{\"TCP\":{\"443\":{\"TCPForward\":\"127.0.0.1:22\"}}}", 443)
                && Tailscale.PortTaken("{\"Foreground\":{\"a1b2\":" + Serving443 + "}}", 443)
                && Tailscale.PortTaken("{\"AllowFunnel\":{\"" + Host + ":443\":true}}", 443)
        );
        T(
            "tailscale: an answer that cannot be read counts as taken",
            () =>
                new[] { null, "", "{", "[]", "7", "{\"TCP\":[]}", "{\"Foreground\":{\"a\":7}}", "No serve config" }.All(j =>
                    Tailscale.PortTaken(j, 443)
                )
        );
        T(
            "tailscale: fixed arguments, to this computer only, and nothing that would stay behind",
            () =>
                string.Join(" ", TailscaleLink.Args(47821, false)) == "serve --https=443 http://127.0.0.1:47821"
                && string.Join(" ", TailscaleLink.Args(47821, true)) == "funnel --https=443 http://127.0.0.1:47821"
        );
        T(
            "public name: the first plain address of the answer; no name yet is not the same as no answer",
            () =>
                PublicDns.FirstAddress(
                    "{\"Status\":0,\"Answer\":[{\"name\":\"a\",\"type\":5,\"data\":\"b.ts.net.\"},{\"name\":\"b\",\"type\":1,\"data\":\"203.0.113.7\"}]}"
                ) == "203.0.113.7"
                && PublicDns.FirstAddress("{\"Status\":3}") == ""
                && PublicDns.FirstAddress("{\"Status\":0,\"Answer\":[{\"type\":1,\"data\":\"evil.example\"}]}") == ""
                && PublicDns.FirstAddress("<html>") == null
        );
    }

    static void PageTests(Action<string, Func<bool>> T)
    {
        T(
            "tailscale: only a page of login.tailscale.com is offered to the user",
            () =>
                Tailscale.ApprovePage("         https://login.tailscale.com/f/funnel?node=nABC123")
                    == "https://login.tailscale.com/f/funnel?node=nABC123"
                && new[]
                {
                    null,
                    "",
                    "Funnel is not enabled on your tailnet.",
                    "http://login.tailscale.com/f/funnel",
                    "https://login.tailscale.com.evil.example/f",
                    "https://login.tailscale.com@evil.example/f",
                    "https://login.tailscale.com:8443/f",
                    "https://evil.example/?https://login.tailscale.com/f",
                }.All(l => Tailscale.ApprovePage(l) == null)
        );
        T(
            "host and origin: exactly the address of this link, whatever it is",
            () =>
                RemoteCore.HostOk(Host, 47821, Host)
                && RemoteCore.HostOk(Host + ":443", 47821, Host)
                && RemoteCore.OriginOk("https://" + Host, 47821, Host)
                && new[] { "other.tail1234.ts.net", "my-pc", Host + ":8443", Host + ".evil.example", "100.101.102.103", "x" + Host }.All(
                    h => !RemoteCore.HostOk(h, 47821, Host) && !RemoteCore.OriginOk("https://" + h, 47821, Host)
                )
                && !RemoteCore.OriginOk("http://" + Host, 47821, Host)
        );
        T(
            "the names Tailscale adds to a request are not read anywhere in the server",
            () =>
                typeof(RemoteServer).Assembly.GetManifestResourceNames().Length > 0
                && !Strings(typeof(RemoteServer)).Any(s => s.StartsWith("Tailscale-", StringComparison.OrdinalIgnoreCase))
        );
    }

    // the constant texts a class and its nested classes (the async methods) use
    static string[] Strings(Type type)
    {
        const System.Reflection.BindingFlags all = (System.Reflection.BindingFlags)62; // public, private, static, instance, declared here
        const byte loadString = 0x72;
        return type.GetNestedTypes(all)
            .Append(type)
            .SelectMany(t => t.GetMethods(all).Cast<System.Reflection.MethodBase>().Concat(t.GetConstructors(all)))
            .SelectMany(m =>
            {
                var code = m.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
                return Enumerable
                    .Range(0, Math.Max(0, code.Length - 4))
                    .Where(i => code[i] == loadString && code[i + 4] == 0x70)
                    .Select(i =>
                    {
                        try
                        {
                            return m.Module.ResolveString(BitConverter.ToInt32(code, i + 1));
                        }
                        catch (ArgumentException)
                        {
                            return ""; // these bytes were not an instruction
                        }
                    });
            })
            .ToArray();
    }

    static void CloudflareTests(Action<string, Func<bool>> T)
    {
        T(
            "free address: http2 first, the helper's own choice as the second try",
            () =>
                string.Join(" ", QuickLink.Args(47821, true)) == "--protocol http2 --url http://127.0.0.1:47821"
                && string.Join(" ", QuickLink.Args(47821, false)) == "--protocol auto --url http://127.0.0.1:47821"
        );
        T(
            "cloudflared: connected and lost are told apart",
            () =>
                CloudflareLink.IsRegistered(
                    "2026-12-23T20:32:35Z INF Registered tunnel connection connIndex=0 connection=0 event=0 ip=198.41.200.23 location=bom08 protocol=http2"
                )
                && !CloudflareLink.IsRegistered("INF Requesting new quick Tunnel on trycloudflare.com...")
                && CloudflareLink.IsLost("ERR Connection terminated error=\"connection with edge closed\" connIndex=0")
                && CloudflareLink.IsLost("INF Retrying connection in up to 2s connIndex=0")
                && !CloudflareLink.IsLost("INF Registered tunnel connection connIndex=0")
        );
        T(
            "own tunnel: the hint names the address and the port to type at Cloudflare",
            () =>
                TunnelLink.Hint("phone.example.com", 47821).Contains("phone.example.com")
                && TunnelLink.Hint("p.example.com", 47821).Contains("http://localhost:47821")
        );
        T(
            "own tunnel: without a token nothing is started",
            () => new[] { null, "", "eyJ" }.All(t => ProblemOf(() => new TunnelLink(47821, "phone.example.com", t).Start()) != null)
        );
    }

    static string ProblemOf(Action start)
    {
        try
        {
            start();
            return null;
        }
        catch (LinkProblem p)
        {
            return p.Message;
        }
    }

    static string Token(
        string account = "abc123",
        string tunnel = "6ff42ae2-765d-4adf-8112-31c55c1551ef",
        string secret = "c2VjcmV0c2VjcmV0"
    )
    {
        return Convert.ToBase64String(
            Encoding.ASCII.GetBytes("{\"a\":\"" + account + "\",\"t\":\"" + tunnel + "\",\"s\":\"" + secret + "\"}")
        );
    }

    static void TokenTests(Action<string, Func<bool>> T)
    {
        string token = Token();
        T(
            "tunnel token: found alone or inside the command Cloudflare shows",
            () =>
                TunnelToken.In(token) == token
                && TunnelToken.In("  cloudflared.exe service install " + token + "\r\n") == token
                && TunnelToken.In("docker run cloudflare/cloudflared:latest tunnel --no-autoupdate run --token " + token) == token
        );
        T(
            "tunnel token: anything else is refused",
            () =>
                new[] { null, "", "eyJ", "hello", token.Substring(0, token.Length / 2), token + "\"&calc", new string('e', 9000) }.All(x =>
                    TunnelToken.In(x) == null || x.Contains('"')
                )
                && TunnelToken.In(Token(tunnel: "not-a-tunnel-id-but-long-enough-to-look-like")) == null
                && TunnelToken.In(Token(secret: "")) == null
        );
        T(
            "tunnel token: sealed on disk, gone after Forget, a damaged file is no token",
            () =>
            {
                string file = Path.Combine(Path.GetTempPath(), "chilli-token-" + Guid.NewGuid().ToString("N"));
                TunnelToken.PathOverride = file;
                try
                {
                    if (TunnelToken.IsSet || TunnelToken.Load() != null)
                        return false;
                    TunnelToken.Set(token);
                    bool kept = TunnelToken.IsSet && TunnelToken.Load() == token;
                    bool sealedFile = !Encoding.Latin1.GetString(File.ReadAllBytes(file)).Contains(token.Substring(0, 20));
                    File.WriteAllText(file, token);
                    bool damaged = TunnelToken.Load() == null;
                    TunnelToken.Forget();
                    return kept && sealedFile && damaged && !TunnelToken.IsSet;
                }
                finally
                {
                    File.Delete(file);
                    TunnelToken.PathOverride = null;
                }
            }
        );
    }

    // ---- a small script plays Tailscale: it prints what the files say and notes that it was asked to serve ----
    static void Play(string dir, string status, string serve, string answer, bool stays = true)
    {
        File.WriteAllText(Path.Combine(dir, "status.json"), status);
        File.WriteAllText(Path.Combine(dir, "serve.json"), serve);
        File.WriteAllText(Path.Combine(dir, "answer.txt"), answer);
        File.Delete(Path.Combine(dir, "served"));
        string script = Path.Combine(dir, Os.Mac ? "tailscale" : "tailscale.cmd");
        File.WriteAllText(
            script,
            Os.Mac
                ? "#!/bin/sh\ncd \"$(dirname \"$0\")\"\n[ \"$1\" = status ] && exec cat status.json\n[ \"$2\" = status ] && exec cat serve.json\necho yes >served\ncat answer.txt\n"
                    + (stays ? "exec sleep 30\n" : "exit 1\n")
                : "@echo off\r\ncd /d \"%~dp0\"\r\nif \"%1\"==\"status\" (type status.json& exit /b 0)\r\nif \"%2\"==\"status\" (type serve.json& exit /b 0)\r\necho yes>served\r\ntype answer.txt\r\n"
                    + (stays ? "\"%SystemRoot%\\System32\\ping.exe\" -n 30 127.0.0.1 >nul\r\n" : "exit /b 1\r\n")
        );
#if MAC
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
#endif
        Tailscale.ExeOverride = script;
    }

    static bool Until(Func<bool> done, int ms = 8000)
    {
        var end = Environment.TickCount64 + ms;
        while (!done())
        {
            if (Environment.TickCount64 > end)
                return false;
            Thread.Sleep(20);
        }
        return true;
    }

    static void ProgramTests(Action<string, Func<bool>> T, string dir)
    {
        bool Served() => File.Exists(Path.Combine(dir, "served"));
        T(
            "tailscale: when it is not ready or the port is in use, nothing is started and the user is told why",
            () =>
            {
                Play(dir, Status, Serving443, "");
                string busy = ProblemOf(() => new TailscaleLink(47821, true).Start());
                Play(dir, StatusWith("Running", "Stopped"), "{}", "");
                string off = ProblemOf(() => new TailscaleLink(47821, false).Start());
                return busy == Tailscale.Say(Tailscale.Taken) && off == Tailscale.Say(Tailscale.Off) && !Served();
            }
        );
        T(
            "tailscale: a missing permission becomes one link; Stop ends the program",
            () =>
            {
                Play(
                    dir,
                    Status,
                    "null",
                    "\nFunnel is not enabled on your tailnet.\nTo enable, visit:\n\n         https://login.tailscale.com/f/funnel?node=n1\n\n"
                );
                string page = null,
                    down = null;
                var link = new TailscaleLink(47821, true) { Open = u => page = u, Down = w => down = w };
                link.Start();
                bool asked = Until(() => page != null) && page == "https://login.tailscale.com/f/funnel?node=n1" && Served();
                bool running = !link.Gone(0);
                link.Dispose();
                return asked && running && link.Gone(5000) && down == null;
            }
        );
        T(
            "tailscale: if the port was taken in between, Tailscale refuses and the user is told",
            () =>
            {
                Play(dir, Status, "null", "error: listener already exists for port 443\n", false);
                string down = null;
                using var link = new TailscaleLink(47821, false) { Down = w => down = w };
                link.Start();
                return Until(() => down != null) && down == Tailscale.Say(Tailscale.Taken);
            }
        );
        T(
            "after Stop: a leftover entry for this port is noticed, the user's other entries are not",
            () =>
            {
                Play(dir, Status, Serving443.Replace("3000", "47821"), "");
                bool left = Tailscale.StillServes(47821);
                Play(dir, Status, Serving443, "");
                return left && !Tailscale.StillServes(47821);
            }
        );
    }
}
