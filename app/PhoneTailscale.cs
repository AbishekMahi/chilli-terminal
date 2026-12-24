using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Phone access through the user's own Tailscale: "serve" (only their devices) or "funnel" (a public address that stays).
// Chilli never installs it, signs in or changes settings of the account. The entry is made with the command in the foreground,
// so Tailscale itself removes it when that program ends, also after a crash of this window, and nothing is saved in the user's
// own serve settings. The names of people that Tailscale adds to requests (Tailscale-User-*) are never used as permission.
static class Tailscale
{
    public const int HttpsPort = 443;
    const int StatusMs = 8000,
        MaxOutput = 512 * 1024;
    static readonly Version Oldest = new Version(1, 52); // the serve and funnel commands changed there

    public static string ExeOverride; // tests only

    // what stands between this computer and an address, as one word for the page
    public const string Missing = "missing",
        NotRunning = "notrunning",
        SignIn = "signin",
        Approve = "approve",
        Off = "off",
        Starting = "starting",
        Old = "old",
        NoName = "noname",
        Taken = "taken",
        Unclear = "unclear",
        Ready = "ready";

    public sealed class State
    {
        public string Step,
            Host,
            Ip;
    }

    // only looks for the file, runs nothing
    public static string Find()
    {
        if (ExeOverride != null)
            return ExeOverride;
        string usual = Os.Mac
            ? "/Applications/Tailscale.app/Contents/MacOS/Tailscale"
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");
        return File.Exists(usual) ? usual : ProgPath.Find("tailscale");
    }

    public static ProcessStartInfo Command(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe);
        foreach (var a in args)
            info.ArgumentList.Add(a);
        info.Environment["TAILSCALE_BE_CLI"] = "1"; // the Mac app is window and command in one file
        return info;
    }

    // is an address possible now, and if not, why
    public static State Look()
    {
        string exe = Find();
        if (exe == null)
            return new State { Step = Missing };
        var state = Read(Output(exe, "status", "--json", "--peers=false"));
        if (state.Step == Ready && PortTaken(Output(exe, "serve", "status", "--json"), HttpsPort))
            state.Step = Taken;
        return state;
    }

    // what "tailscale status --json" says
    public static State Read(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new State { Step = NotRunning }; // it prints its reason elsewhere when its service cannot be reached
        try
        {
            using var d = JsonDocument.Parse(json);
            var root = d.RootElement;
            string step = Text(root, "BackendState") switch
            {
                "Running" => Ready,
                "NeedsLogin" => SignIn,
                "NeedsMachineAuth" => Approve,
                "Stopped" => Off,
                "Starting" or "NoState" => Starting,
                _ => Unclear,
            };
            if (step != Ready)
                return new State { Step = step };
            if (!NewEnough(Text(root, "Version")))
                return new State { Step = Old };
            string host = null,
                ip = null;
            if (root.TryGetProperty("Self", out var self) && self.ValueKind == JsonValueKind.Object)
            {
                host = CleanHost(Text(self, "DNSName"));
                ip = FirstIp(self);
            }
            return host == null || ip == null
                ? new State { Step = NoName }
                : new State
                {
                    Step = Ready,
                    Host = host,
                    Ip = ip,
                };
        }
        catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException)
        {
            return new State { Step = Unclear };
        }
    }

    static string Text(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    static bool NewEnough(string version)
    {
        var parts = (version ?? "").Split('.', '-');
        return parts.Length > 1
            && int.TryParse(parts[0], out int major)
            && int.TryParse(parts[1], out int minor)
            && major >= 0
            && minor >= 0
            && new Version(major, minor) >= Oldest;
    }

    // Only names under ts.net have the https certificate a phone's browser accepts
    static string CleanHost(string dnsName)
    {
        string host = RemoteCore.CleanTunnelHost((dnsName ?? "").TrimEnd('.'));
        return host != null && host.EndsWith(".ts.net", StringComparison.Ordinal) ? host : null;
    }

    static string FirstIp(JsonElement self)
    {
        if (!self.TryGetProperty("TailscaleIPs", out var list) || list.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var one in list.EnumerateArray())
            if (one.ValueKind == JsonValueKind.String && IPAddress.TryParse(one.GetString(), out var ip) && IsTailscaleIp(ip))
                return ip.ToString();
        return null;
    }

    // 100.64.0.0/10, the range Tailscale gives its devices
    static bool IsTailscaleIp(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var b = ip.GetAddressBytes();
        return b[0] == 100 && (b[1] & 0xC0) == 64;
    }

    // Does the user (or another program) already use this port in "tailscale serve status --json"? A switched on Funnel without
    // an entry counts too: it would make a private entry public. What cannot be read counts as taken.
    public static bool PortTaken(string json, int port)
    {
        if (string.IsNullOrWhiteSpace(json))
            return true;
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.ValueKind != JsonValueKind.Null && Uses(d.RootElement, port, true);
        }
        catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException)
        {
            return true;
        }
    }

    // after Stop: does Tailscale still pass something on to this port of ours? It never should
    public static bool StillServes(int port)
    {
        string exe = Find();
        string json = exe == null ? null : Output(exe, "serve", "status", "--json");
        return json != null && json.Contains("\"http://127.0.0.1:" + port + "\"") && PortTaken(json, HttpsPort);
    }

    static bool Uses(JsonElement config, int port, bool withForeground)
    {
        if (config.ValueKind != JsonValueKind.Object)
            return true;
        if (HasKey(config, "TCP", key => key == port.ToString()))
            return true;
        bool onPort(string key) => key.EndsWith(":" + port, StringComparison.Ordinal);
        if (HasKey(config, "Web", onPort) || HasKey(config, "AllowFunnel", onPort))
            return true;
        // what runs in the foreground, one entry for each command
        if (withForeground && config.TryGetProperty("Foreground", out var sessions) && sessions.ValueKind != JsonValueKind.Null)
            foreach (var session in sessions.EnumerateObject())
                if (Uses(session.Value, port, false))
                    return true;
        return false;
    }

    static bool HasKey(JsonElement config, string part, Func<string, bool> match)
    {
        if (!config.TryGetProperty(part, out var map) || map.ValueKind == JsonValueKind.Null)
            return false;
        foreach (var entry in map.EnumerateObject())
            if (match(entry.Name))
                return true;
        return false;
    }

    // the page where the user allows https or Funnel for their account, if this line of the command holds it
    public static string ApprovePage(string line)
    {
        foreach (var word in (line ?? "").Split(' ', '\t'))
            if (
                word.StartsWith("https://login.tailscale.com/", StringComparison.Ordinal)
                && ExternalUrl.Safe(word) is string url
                && Uri.TryCreate(url, UriKind.Absolute, out var u)
                && u.Host == "login.tailscale.com"
                && u.IsDefaultPort
            )
                return url;
        return null;
    }

    // a sentence for the user, one for each step
    public static string Say(string step)
    {
        return step switch
        {
            Missing => "Tailscale is not installed on this computer.",
            NotRunning => "Tailscale does not answer. Open the Tailscale app and try again.",
            SignIn => "Tailscale is not signed in. Open the Tailscale app and sign in.",
            Approve => "This computer still has to be approved in your Tailscale account.",
            Off => "Tailscale is switched off. Connect it in the Tailscale app.",
            Starting => "Tailscale is still starting. Try again in a moment.",
            Old => "This Tailscale is too old. Update it and try again.",
            NoName => "Tailscale has no name for this computer. Switch on MagicDNS in your Tailscale account.",
            Taken => "Tailscale already uses port 443 of this computer for something else. Chilli leaves that as it is.",
            _ => "Tailscale gave an answer Chilli does not understand. Update Tailscale and try again.",
        };
    }

    // what one short command printed; null when it failed, took too long or printed too much
    static string Output(string exe, params string[] args)
    {
        var info = Command(exe, args);
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.StandardOutputEncoding = Encoding.UTF8;
        info.WorkingDirectory = Os.Neutral;
        try
        {
            using var p = Process.Start(info);
            p.StandardInput.Close();
            p.ErrorDataReceived += (s, e) => { };
            p.BeginErrorReadLine();
            var read = Task.Run(() => ReadUpTo(p.StandardOutput, MaxOutput));
            if (read.Wait(StatusMs) && read.Result != null && p.WaitForExit(1000))
                return p.ExitCode == 0 ? read.Result : null;
            p.Kill(true);
            return null;
        }
        catch
        {
            return null; // it could not run: the caller treats that as "does not answer"
        }
    }

    static string ReadUpTo(TextReader reader, int max)
    {
        var text = new StringBuilder();
        var part = new char[8192];
        for (int n; (n = reader.Read(part, 0, part.Length)) > 0; )
        {
            if (text.Length + n > max)
                return null;
            text.Append(part, 0, n);
        }
        return text.ToString();
    }
}

sealed class TailscaleLink : PhoneLink
{
    const int CertificateMs = 40000,
        PollMs = 1000,
        DnsPollMs = 10000,
        SlowMs = 5000,
        DeadMs = 20 * 60000,
        MaxRetryMs = 60000;
    readonly int port;
    readonly bool open;
    string exe,
        ip;
    volatile string host;
    volatile bool listed,
        wasUp,
        taken,
        shieldsUp,
        asked;
    int tries;

    // open: Funnel, everybody who knows the address reaches the page. Else only the user's own devices
    public TailscaleLink(int port, bool open)
    {
        this.port = port;
        this.open = open;
    }

    // no --bg: the entry then lives exactly as long as this program, and Tailscale refuses it on a port that is in use
    public static string[] Args(int port, bool open)
    {
        return new[] { open ? "funnel" : "serve", "--https=" + Tailscale.HttpsPort, "http://127.0.0.1:" + port };
    }

    protected override ProcessStartInfo Command()
    {
        return Tailscale.Command(exe, Args(port, open));
    }

    public override void Start()
    {
        Trouble("Asking Tailscale…");
        var state = Tailscale.Look();
        if (state.Step != Tailscale.Ready)
            throw new LinkProblem(Tailscale.Say(state.Step));
        if (host != null && host != state.Host)
        {
            Down("The name of this computer in Tailscale changed. Connect again.");
            return;
        }
        exe = Tailscale.Find();
        ip = state.Ip;
        host = state.Host;
        listed = taken = shieldsUp = asked = false;
        Run();
    }

    protected override void Line(string s)
    {
        string page = Tailscale.ApprovePage(s);
        if (page != null)
        {
            asked = true;
            Trouble("One step is left: allow this in your Tailscale account. Chilli goes on by itself after that.");
            Open(page);
        }
        else if (s.Contains("listener already exists"))
            taken = true;
        else if (s.Contains("shields-up"))
            shieldsUp = true;
        else if (!listed && s.TrimEnd() == "https://" + host + "/")
        {
            listed = true;
            Open("");
            _ = Task.Run(UntilReachable);
        }
    }

    async Task UntilReachable()
    {
        var clock = Stopwatch.StartNew();
        if (!wasUp)
            Trouble("Tailscale prepares the address. The first time it also gets a certificate…");
        // This first visit makes Tailscale fetch the certificate, so the phone does not have to wait for it. Not every system lets
        // a computer reach itself this way, so it goes on after a while.
        while (!Ended && listed && clock.ElapsedMilliseconds < CertificateMs)
        {
            int left = (int)Math.Max(PollMs, CertificateMs - clock.ElapsedMilliseconds);
            if (PhoneReach.Mine(await PhoneReach.Status(host, ip, left)))
                break;
            await Task.Delay(PollMs);
        }
        if (open && !wasUp && !await UntilPublic())
            return;
        if (Ended || !listed)
            return;
        tries = 0;
        Trouble("");
        if (wasUp)
            return;
        wasUp = true;
        Up(host);
    }

    // a new public name can take up to 10 minutes, says Tailscale. false = it did not come
    async Task<bool> UntilPublic()
    {
        const int enoughSilence = 3;
        var clock = Stopwatch.StartNew();
        int silent = 0;
        bool told = false;
        while (!Ended && listed)
        {
            var found = await PublicDns.Find(host);
            silent = found == null ? silent + 1 : 0;
            if (silent >= enoughSilence)
                return true; // this network does not let the question through: nothing speaks against the address
            if (found is { Length: > 0 } && PhoneReach.Mine(await PhoneReach.Status(host, found, SlowMs)))
                return true;
            if (clock.ElapsedMilliseconds > DeadMs)
            {
                Down("The public address did not appear on the internet. Try again later.");
                return false;
            }
            if (!told && clock.ElapsedMilliseconds > SlowMs)
            {
                told = true;
                Trouble("Tailscale publishes your address. The first time this can take 10 minutes; later it is ready at once.");
            }
            // asked too often too early, the answer "no such name" would only be remembered longer
            await Task.Delay(found is { Length: > 0 } ? PollMs : DnsPollMs);
        }
        return false;
    }

    protected override void Exited(int code)
    {
        listed = false;
        if (!wasUp)
        {
            Down(Reason());
            return;
        }
        Trouble("Tailscale stopped passing your phone on. Trying again…");
        int ms = Math.Min(MaxRetryMs, 2000 << Math.Min(tries++, 5));
        _ = Task.Run(async () =>
        {
            await Task.Delay(ms);
            if (Ended)
                return;
            try
            {
                Start();
            }
            catch (LinkProblem)
            {
                Exited(-1); // switched off or restarting: that can pass
            }
            catch
            {
                Down("Tailscale could not be started again.");
            }
        });
    }

    string Reason()
    {
        return taken ? Tailscale.Say(Tailscale.Taken)
            : shieldsUp ? "Tailscale blocks incoming connections on this computer. Allow them in the Tailscale app first."
            : asked ? "Allow this in your Tailscale account first, then connect again."
            : "Tailscale did not accept this. To see why, run this in a session: tailscale " + string.Join(" ", Args(port, open));
    }
}

// The address of a public name as the internet sees it. This computer itself would answer with the private Tailscale address.
static class PublicDns
{
    const int TimeoutMs = 6000,
        TypeA = 1;

    // "" = there is no such name yet, null = nobody could be asked
    public static async Task<string> Find(string host)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(TimeoutMs), MaxResponseContentBufferSize = 64 * 1024 };
            using var question = new HttpRequestMessage(
                HttpMethod.Get,
                "https://cloudflare-dns.com/dns-query?type=A&name=" + Uri.EscapeDataString(host)
            );
            question.Headers.Accept.ParseAdd("application/dns-json");
            using var answer = await client.SendAsync(question);
            return answer.IsSuccessStatusCode ? FirstAddress(await answer.Content.ReadAsStringAsync()) : null;
        }
        catch
        {
            return null;
        }
    }

    public static string FirstAddress(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            if (!d.RootElement.TryGetProperty("Answer", out var list))
                return "";
            foreach (var one in list.EnumerateArray())
                if (
                    one.GetProperty("type").GetInt32() == TypeA
                    && IPAddress.TryParse(one.GetProperty("data").GetString(), out var ip)
                    && ip.AddressFamily == AddressFamily.InterNetwork
                )
                    return ip.ToString();
            return "";
        }
        catch
        {
            return null;
        }
    }
}
