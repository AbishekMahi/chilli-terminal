using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Phone access through Cloudflare: the free address (no account, a new random name at every start) and the user's own tunnel
// (their name, their account). Both run cloudflared in one fixed version, downloaded after a click and checked before every start.
abstract class CloudflareLink : PhoneLink
{
    public const string Version = "2026.12.2";
#if MAC
    // the Mac program comes in a package: the package is checked, then the program inside it, and that one again at every start
    static readonly bool Arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
    static readonly string PackSha256 = Arm
        ? "9a01239dc2fbdb1af4b7ea7230db612069ae2e6a2ca4466ee70e18b04b7156e3"
        : "f64432dc7b116f78f70853900cc2bb2fd8bc2d9b38acd704b23dcdce2cacfa97";
    static readonly long PackSize = Arm ? 20120113 : 22082726;
    public static readonly string Sha256 = Arm
        ? "fc141a98e7ea45a691b9c5b72fde614b1e5f17bf4ae3e499084a8da6d6595082"
        : "9baf2bba0c2d8e7cf4e78e7a452cd69a045d4c02d4b46e2267d2bb8e5230bbe7";
    public static readonly long Size = Arm ? 39933952 : 42939504;
    public static readonly string Url =
        "https://github.com/cloudflare/cloudflared/releases/download/"
        + Version
        + "/cloudflared-darwin-"
        + (Arm ? "arm64" : "amd64")
        + ".tgz";
#else
    public const string Sha256 = "6957105acaf646bd45a85f651057bde93738a7124dc41d6324f8abfe530a7264";
    public const long Size = 56006800;
    public const string Url = "https://github.com/cloudflare/cloudflared/releases/download/" + Version + "/cloudflared-windows-amd64.exe";
    const long PackSize = Size;
#endif
    public static string DirOverride; // tests only
    static string Dir
    {
        get { return DirOverride ?? Path.Combine(Profile.LocalDir, "tools"); }
    }
    public static string Exe
    {
        get { return Path.Combine(Dir, "cloudflared-" + Version + (Os.Mac ? "" : ".exe")); }
    }
    public static bool Present
    {
        get
        {
            try
            {
                return new FileInfo(Exe).Length == Size;
            }
            catch
            {
                return false;
            }
        }
    }
    FileStream hold;
    protected readonly int Port;

    protected CloudflareLink(int port)
    {
        Port = port;
    }

    static FileStream OpenChecked(string file)
    {
        // Held open without sharing: on Windows what was checked is what runs. A Mac does not lock files, but there only a program
        // of the same user could swap it.
        var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (f.Length != Size || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(f), Convert.FromHexString(Sha256)))
                throw new InvalidDataException("The downloaded helper is not the expected file.");
            return f;
        }
        catch
        {
            f.Dispose();
            throw;
        }
    }

    // only after the user's click. progress: percent
    public static async Task Download(Action<int> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        string tmp = Exe + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
        try
        {
            using (
                var h = new HttpClient(
                    new HttpClientHandler
                    {
                        AllowAutoRedirect = true,
                        MaxAutomaticRedirections = 5,
                        UseCookies = false,
                    }
                )
                {
                    Timeout = Timeout.InfiniteTimeSpan,
                }
            )
            using (var r = await h.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                r.EnsureSuccessStatusCode();
                using (var s = await r.Content.ReadAsStreamAsync(ct))
                using (var f = new FileStream(tmp, FileMode.CreateNew))
                {
                    var b = new byte[81920];
                    long n = 0;
                    int last = -1,
                        k;
                    while ((k = await s.ReadAsync(b, ct)) > 0)
                    {
                        n += k;
                        if (n > PackSize)
                            throw new InvalidDataException("too long");
                        await f.WriteAsync(b.AsMemory(0, k), ct);
                        int pc = (int)(n * 100 / PackSize);
                        if (pc != last)
                            progress(last = pc);
                    }
                }
            }
#if MAC
            Unpack(tmp);
#endif
            OpenChecked(tmp).Dispose();
            File.Move(tmp, Exe, true);
        }
        finally
        {
            try
            {
                File.Delete(tmp);
            }
            catch { } // a leftover in Chilli's own folder; the next download uses another name
        }
    }

#if MAC
    static void Unpack(string file)
    {
        var all = File.ReadAllBytes(file);
        if (all.Length != PackSize || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(all), Convert.FromHexString(PackSha256)))
            throw new InvalidDataException("The downloaded helper is not the expected file.");
        File.Delete(file);
        using (var z = new System.IO.Compression.GZipStream(new MemoryStream(all), System.IO.Compression.CompressionMode.Decompress))
        using (var t = new System.Formats.Tar.TarReader(z))
        {
            var e = t.GetNextEntry();
            if (e == null || e.Name != "cloudflared" || e.DataStream == null || e.Length != Size)
                throw new InvalidDataException("The downloaded helper is not the expected file.");
            using (
                var f = new FileStream(
                    file,
                    new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    }
                )
            )
                e.DataStream.CopyTo(f);
        }
    }
#endif

    // what the helper is started with, without its variables from the environment of this window
    protected static ProcessStartInfo Helper(params string[] args)
    {
        string settings = Path.Combine(Dir, "quick.yml");
        File.WriteAllText(settings, ""); // never the user's own cloudflared settings
        var info = new ProcessStartInfo(Exe);
        foreach (var a in new[] { "tunnel", "--config", settings, "--no-autoupdate", "--metrics", "127.0.0.1:0" })
            info.ArgumentList.Add(a);
        foreach (var a in args)
            info.ArgumentList.Add(a);
        foreach (var name in new List<string>(info.Environment.Keys))
            if (name.StartsWith("TUNNEL_", StringComparison.OrdinalIgnoreCase))
                info.Environment.Remove(name);
        return info;
    }

    public override void Start()
    {
        hold = OpenChecked(Exe);
        Run();
        if (Ended)
            hold.Dispose();
    }

    public static bool IsRegistered(string line)
    {
        return line.Contains("Registered tunnel connection");
    }

    public static bool IsLost(string line)
    {
        return line.Contains("Lost connection with the edge")
            || line.Contains("Connection terminated")
            || line.Contains("Retrying connection in up to");
    }

    // ---- the connection dropped: cloudflared tries again by itself, this only tells the user and notices when it is back ----
    const int AskMs = 6000,
        BackMs = 3000;
    int watching;

    protected void WatchUntilBack(Func<Task<int>> ask)
    {
        if (Interlocked.Exchange(ref watching, 1) == 1)
            return;
        _ = Task.Run(async () =>
        {
            bool told = false;
            while (!Ended && !PhoneReach.Mine(await ask()))
            {
                if (!told)
                    Trouble("The connection to Cloudflare was lost. Trying again…");
                told = true;
                await Task.Delay(BackMs);
            }
            Interlocked.Exchange(ref watching, 0);
            if (told && !Ended)
                Trouble("");
        });
    }

    protected static Task<int> Ask(string host, string door)
    {
        return PhoneReach.Status(host, door, AskMs);
    }

    public override void Dispose()
    {
        base.Dispose();
        hold?.Dispose();
    }
}

// Free address: Cloudflare quick tunnel, no account. A new random name at every start of the helper.
sealed class QuickLink : CloudflareLink
{
    static readonly Regex Name = new Regex(@"https://([a-z0-9]+(?:-[a-z0-9]+)+\.trycloudflare\.com)(?![a-z0-9.-])");

    // Every free address is answered here. Asking this name instead of the new one avoids the wait for its DNS entry
    const string Door = "trycloudflare.com";
    const int QuietMs = 5000, // no sign of life from the helper: say why
        Http2Ms = 20000, // from its first line; then the network probably blocks this way
        GiveUpMs = 45000,
        NoLineMs = 90000,
        PollMs = 500,
        SlowPollMs = 3000,
        SlowMs = 25000,
        DeadMs = 20 * 60000,
        SpreadMs = 2000; // the address works at one place of Cloudflare; the phone may ask another one

    public const string Slow =
        "Cloudflare is slow to switch your address on. This can take 5 minutes. Leave it on: the code appears by itself, and a new start begins the wait again.";

    volatile string host;
    volatile bool registered,
        wasUp;
    volatile bool http2 = true;
    long firstLineAt;

    public QuickLink(int port)
        : base(port) { }

    // Measured with an empty page: over http2 a new address works 3 to 6 s after the helper is connected, over quic (its own
    // choice) after 32 to 47 s.
    public static string[] Args(int port, bool http2)
    {
        return new[] { "--protocol", http2 ? "http2" : "auto", "--url", "http://127.0.0.1:" + port };
    }

    protected override ProcessStartInfo Command()
    {
        return Helper(Args(Port, http2));
    }

    public override void Start()
    {
        Trouble("Asking Cloudflare for an address…");
        base.Start();
        if (!Ended)
            _ = WatchStart();
    }

    async Task WatchStart()
    {
        var clock = Stopwatch.StartNew();
        bool told = false;
        while (!Ended && !registered)
        {
            await Task.Delay(PollMs);
            long first = Interlocked.Read(ref firstLineAt);
            if (first == 0)
            {
                if (clock.ElapsedMilliseconds > NoLineMs)
                    break;
                if (!told && clock.ElapsedMilliseconds > QuietMs)
                {
                    told = true;
                    Trouble("Starting Cloudflare's helper. The first time this can take longer, while the computer checks the file…");
                }
                continue;
            }
            long since = Environment.TickCount64 - first;
            if (http2 && since > Http2Ms)
            {
                http2 = false;
                host = null;
                Interlocked.Exchange(ref firstLineAt, 0);
                clock.Restart();
                Trouble("This network does not let the fast way through. Trying another one…");
                try
                {
                    Rerun();
                }
                catch
                {
                    break;
                }
            }
            else if (!http2 && since > GiveUpMs)
                break;
        }
        if (!Ended && !registered)
            Down("No free address came back. Cloudflare may be busy or blocked on this network. Try again later.");
    }

    public static string HostIn(string line)
    {
        var m = Name.Match(line ?? "");
        return m.Success && m.Groups[1].Value != "api.trycloudflare.com" ? m.Groups[1].Value : null;
    }

    protected override void Line(string s)
    {
        Interlocked.CompareExchange(ref firstLineAt, Environment.TickCount64, 0);
        if (host == null)
            host = HostIn(s);
        if (host == null)
            return;
        if (!registered && IsRegistered(s))
        {
            registered = true;
            string h = host;
            _ = Task.Run(() => UntilReachable(h));
        }
        else if (wasUp && IsLost(s))
        {
            string h = host;
            WatchUntilBack(() => Ask(h, Door));
        }
    }

    // "Registered" is not "reachable": Cloudflare hands an address out before it passes it on. The same address is kept however
    // long that takes, because a new one would start at zero.
    async Task UntilReachable(string h)
    {
        Trouble("Cloudflare is switching your address on. Often seconds, at times some minutes. Leave it on: a new start begins the wait again.");
        var clock = Stopwatch.StartNew();
        bool told = false;
        while (!Ended && !PhoneReach.Mine(await Ask(h, Door)))
        {
            if (clock.ElapsedMilliseconds > DeadMs)
            {
                Down("Cloudflare's free addresses do not work right now. Your phone is fine. Try again later, or choose another way.");
                return;
            }
            if (!told && clock.ElapsedMilliseconds > SlowMs)
            {
                told = true;
                Trouble(Slow);
            }
            await Task.Delay(told ? SlowPollMs : PollMs);
        }
        await Task.Delay(SpreadMs);
        if (Ended)
            return;
        wasUp = true;
        Up(h);
    }

    // the kept address again: is it still alive? (Up in about a second, or Down)
    public void Again()
    {
        const int limitMs = 12000;
        string h = host;
        _ = Task.Run(async () =>
        {
            var clock = Stopwatch.StartNew();
            while (!Ended && clock.ElapsedMilliseconds < limitMs)
            {
                if (PhoneReach.Mine(await Ask(h, Door)))
                {
                    if (!Ended)
                        Up(h);
                    return;
                }
                await Task.Delay(PollMs);
            }
            if (!Ended)
                Down("");
        });
    }

    protected override void Exited(int code)
    {
        Down(
            wasUp
                ? "The connection to the free address ended."
                : "The free address could not be made. Check the internet connection and try again."
        );
    }
}

// The user's own Cloudflare tunnel: made in their Cloudflare account, which also says that its name leads to this port. The
// address stays the same.
sealed class TunnelLink : CloudflareLink
{
    const int PollMs = 500,
        SlowPollMs = 4000,
        HintMs = 15000;
    readonly string host,
        token;
    bool registered;
    volatile bool wasUp,
        badToken;

    public TunnelLink(int port, string host, string token)
        : base(port)
    {
        this.host = host;
        this.token = token;
    }

    protected override ProcessStartInfo Command()
    {
        var info = Helper("run");
        info.Environment["TUNNEL_TOKEN"] = token; // not an argument: every program can read those
        return info;
    }

    public override void Start()
    {
        if (!TunnelToken.IsToken(token))
            throw new LinkProblem("Paste the token of your Cloudflare tunnel first.");
        Trouble("Connecting your Cloudflare tunnel…");
        base.Start();
    }

    protected override void Line(string s)
    {
        if (s.Contains("Invalid tunnel secret") || s.Contains("token is not valid") || s.Contains("Tunnel not found"))
            badToken = true;
        else if (wasUp && IsLost(s))
            WatchUntilBack(() => Ask(host, host)); // it holds four connections: one lost does not mean unreachable
        else if (!registered && IsRegistered(s))
        {
            registered = true;
            _ = Task.Run(UntilReachable);
        }
    }

    async Task UntilReachable()
    {
        var clock = Stopwatch.StartNew();
        bool told = false;
        // only 421 counts: another site under this name could answer 200
        while (!Ended && await Ask(host, host) != PhoneReach.NotYetNamed)
        {
            if (!told && clock.ElapsedMilliseconds > HintMs)
            {
                told = true;
                Trouble(Hint(host, Port));
            }
            await Task.Delay(told ? SlowPollMs : PollMs);
        }
        if (Ended)
            return;
        wasUp = true;
        Up(host);
    }

    public static string Hint(string host, int port)
    {
        return "The tunnel is connected, but "
            + host
            + " does not lead to this computer yet. In your Cloudflare dashboard, give the tunnel this name with the service http://localhost:"
            + port
            + ".";
    }

    protected override void Exited(int code)
    {
        Down(
            badToken ? "Cloudflare did not accept the token. Copy it again from your Cloudflare dashboard."
            : wasUp ? "The connection of your Cloudflare tunnel ended."
            : "Your Cloudflare tunnel could not be connected. Check the internet connection and the token."
        );
    }
}

// The token of the user's own tunnel. Whoever has it can answer under their name, so it is sealed for this account like the
// list of phones, and the page only learns whether there is one.
static class TunnelToken
{
    public static string PathOverride; // tests only
    const int MaxFile = 16 * 1024,
        MaxPaste = 8192;
    static readonly Regex Shape = new Regex(@"(?<![A-Za-z0-9+/_=-])eyJ[A-Za-z0-9+/_-]{40,2000}={0,2}(?![A-Za-z0-9+/_=-])");
    static readonly object gate = new object();
    static string FilePath
    {
        get { return PathOverride ?? Path.Combine(Profile.RoamingDir, "remote-tunnel.dat"); }
    }

    // the token in what was pasted: alone, or inside the command Cloudflare shows. null = there is none
    public static string In(string pasted)
    {
        if (pasted == null || pasted.Length > MaxPaste)
            return null;
        foreach (Match m in Shape.Matches(pasted))
            if (IsToken(m.Value))
                return m.Value;
        return null;
    }

    // base64 of {"a": account, "t": tunnel, "s": secret}
    public static bool IsToken(string token)
    {
        try
        {
            string b64 = (token ?? "").Replace('-', '+').Replace('_', '/').TrimEnd('=');
            using var d = JsonDocument.Parse(Convert.FromBase64String(b64.PadRight((b64.Length + 3) / 4 * 4, '=')));
            string Part(string k) => d.RootElement.GetProperty(k).GetString() ?? "";
            return Part("a").Length > 0 && Part("s").Length > 0 && Guid.TryParse(Part("t"), out _);
        }
        catch
        {
            return false;
        }
    }

    public static void Set(string token)
    {
        if (!IsToken(token))
            throw new ArgumentException("token");
        var data = WorkspaceStore.Protect(Encoding.ASCII.GetBytes(token));
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllBytes(FilePath + ".tmp", data);
            File.Move(FilePath + ".tmp", FilePath, true);
        }
    }

    public static void Forget()
    {
        lock (gate)
            File.Delete(FilePath);
    }

    public static bool IsSet
    {
        get { return File.Exists(FilePath); }
    }

    // null = none, or it cannot be read
    public static string Load()
    {
        try
        {
            lock (gate)
            {
                if (!File.Exists(FilePath) || new FileInfo(FilePath).Length > MaxFile)
                    return null;
                string token = Encoding.ASCII.GetString(WorkspaceStore.Unprotect(File.ReadAllBytes(FilePath)));
                return IsToken(token) ? token : null;
            }
        }
        catch
        {
            return null;
        }
    }
}
