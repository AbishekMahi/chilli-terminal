using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The real app\RemoteServer.cs on 127.0.0.1 with a fake window: login, replay, removal, rights,
// slow / silent / many connections. Files go to a temp folder, never to the real profile.
static partial class PhoneServerTests
{
    sealed class FakeWindow : RemoteServer.IHost
    {
        public List<string> Typed = new List<string>();
        public string PairedName,
            StopWhy;
        public int Stops;
        public Func<Task> Before = () => Task.CompletedTask;

        public async Task<string> ListJson()
        {
            await Before();
            return "[{\"id\":1,\"title\":\"demo\"}]";
        }

        public Task<string> ChatJson(int id, string have)
        {
            return Task.FromResult(
                id == 1
                    ? have == "v1"
                        ? "{\"id\":1,\"same\":true}"
                        : "{\"id\":1,\"ver\":\"v1\",\"items\":[]}"
                    : null
            );
        }

        public Dictionary<string, byte[]> Saved = new Dictionary<string, byte[]>();

        public string SaveFile(string name, byte[] data)
        {
            string p = "/saved/" + (Saved.Count + 1) + name;
            Saved[p] = data;
            return p;
        }

        public string[] Files;
        public int Pics,
            Halts;

        public Task<bool> Halt(int id)
        {
            Halts++;
            return Task.FromResult(id == 1);
        }

        public Task<string> Picture(int id, string key)
        {
            Pics++;
            return Task.FromResult(id == 1 ? "cGlj" : null);
        }

        public async Task<string> ScreenJson(int id, bool lite)
        {
            await Before();
            return id is 1 or 2 ? "{\"id\":" + id + ",\"lines\":[\"hi\"]}" : null;
        }

        // like web\remote.js: only the question that is on the screen now ("h1") can be answered
        public int Ms;

        public Task<string> Answer(int id, string hash, int n, string text, int ms, string[] files)
        {
            Ms = ms;
            Files = files;
            if (id != 1 || hash != "h1")
                return Task.FromResult("changed");
            lock (Typed)
                Typed.Add(text ?? n.ToString());
            return Task.FromResult("sent");
        }

        public void Stopped(RemoteServer s, string why)
        {
            Stops++;
            StopWhy = why;
        }

        public void Changed() { }

        public void Paired(string name)
        {
            PairedName = name;
        }
    }

    static int port;
    static string Origin => "http://127.0.0.1:" + port;

    static int FreePort()
    {
        var l = new TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        int p = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    static string Raw(string req, int waitMs = 4000)
    {
        using (var c = new TcpClient("127.0.0.1", port))
        {
            c.ReceiveTimeout = waitMs;
            var s = c.GetStream();
            var b = Encoding.ASCII.GetBytes(req);
            s.Write(b, 0, b.Length);
            var ms = new MemoryStream();
            var buf = new byte[8192];
            try
            {
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    ms.Write(buf, 0, n);
            }
            catch { }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    static bool Closed()
    {
        try
        {
            using (new TcpClient("127.0.0.1", port))
                return false;
        }
        catch (SocketException)
        {
            return true;
        }
    }

    static int Status(string r)
    {
        var p = r.Split(' ');
        return p.Length > 1 && int.TryParse(p[1], out int n) ? n : 0;
    }

    static string Pub(ECDsa k)
    {
        return Convert.ToBase64String(k.ExportSubjectPublicKeyInfo());
    }

    static string Pair(RemoteServer srv, ECDsa k)
    {
        using (var p = new Phone())
        {
            var r = p.Pair(k, srv.Pairing.NewCode());
            if (Tp(r) != "paired")
                return null;
            p.Get(); /* hello: by then "last seen" is saved; a test that swaps the file must not meet it */
            return r.GetProperty("id").GetString();
        }
    }

    // the phone's half, written on its own (not shared with the server), with ways to misbehave
    sealed class Phone : IDisposable
    {
        public ClientWebSocket Ws = new ClientWebSocket();
        public string Text,
            PcKey,
            Hello;
        public byte[] LastSent,
            LastGot;
        AesGcm up,
            down;
        ulong nUp,
            nDown;

        // claim: the page address this phone believes it is on. hello: send this instead of a proper key exchange
        public Phone(string origin = null, string claim = null, string hello = null, int at = 0, string url = null)
        {
            Ws.Options.SetRequestHeader("Origin", origin ?? Origin);
            if (url != null)
                Ws.Options.SetRequestHeader("Host", new Uri(claim).Host);
            Ws.ConnectAsync(
                    new Uri(url ?? "ws://127.0.0.1:" + (at == 0 ? port : at) + "/api/ws"),
                    new CancellationTokenSource(url == null ? 5000 : 20000).Token
                )
                .Wait();
            using (var dh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256))
            {
                var q = dh.ExportParameters(false).Q;
                string e = Convert.ToBase64String(
                    new byte[] { 4 }
                        .Concat(q.X)
                        .Concat(q.Y)
                        .ToArray()
                );
                Hello = hello ?? JsonSerializer.Serialize(new { v = 2, e });
                Frame(Encoding.UTF8.GetBytes(Hello), WebSocketMessageType.Text);
                var m = Receive(5000);
                if (m == null)
                    return;
                var j = JsonDocument.Parse(m).RootElement;
                string pe = j.GetProperty("e").GetString();
                PcKey = j.GetProperty("k").GetString();
                Text = "chilli-phone-v2\n" + (claim ?? Origin) + "\n" + e + "\n" + pe + "\n" + PcKey;
                using (var pc = ECDsa.Create())
                {
                    pc.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PcKey), out _);
                    PcOk = pc.VerifyData(
                        Encoding.UTF8.GetBytes("pc\n" + Text),
                        Convert.FromBase64String(j.GetProperty("sig").GetString()),
                        HashAlgorithmName.SHA256
                    );
                }
                var raw = Convert.FromBase64String(pe);
                using (
                    var o = ECDiffieHellman.Create(
                        new ECParameters
                        {
                            Curve = ECCurve.NamedCurves.nistP256,
                            Q = new ECPoint { X = raw[1..33], Y = raw[33..] },
                        }
                    )
                )
                {
                    var z = dh.DeriveRawSecretAgreement(o.PublicKey);
                    var salt = SHA256.HashData(Encoding.UTF8.GetBytes(Text));
                    up = new AesGcm(
                        HKDF.DeriveKey(HashAlgorithmName.SHA256, z, 32, salt, Encoding.ASCII.GetBytes("chilli phone to pc")),
                        16
                    );
                    down = new AesGcm(
                        HKDF.DeriveKey(HashAlgorithmName.SHA256, z, 32, salt, Encoding.ASCII.GetBytes("chilli pc to phone")),
                        16
                    );
                }
            }
        }

        public bool PcOk;

        static byte[] Nonce(ulong n)
        {
            var b = new byte[12];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(4), n);
            return b;
        }

        public void Frame(byte[] b, WebSocketMessageType t = WebSocketMessageType.Binary)
        {
            Ws.SendAsync(b, t, true, new CancellationTokenSource(5000).Token).Wait();
        }

        byte[] Receive(int ms)
        {
            var b = new byte[65536];
            int n = 0;
            try
            {
                while (true)
                {
                    var r = Ws.ReceiveAsync(new ArraySegment<byte>(b, n, b.Length - n), new CancellationTokenSource(ms).Token).Result;
                    if (r.MessageType == WebSocketMessageType.Close)
                        return null;
                    n += r.Count;
                    if (r.EndOfMessage)
                        return b[..n];
                }
            }
            catch
            {
                return null;
            }
        }

        public byte[] Seal(object o)
        {
            var p = JsonSerializer.SerializeToUtf8Bytes(o);
            var f = new byte[p.Length + 16];
            up.Encrypt(Nonce(nUp++), p, f.AsSpan(0, p.Length), f.AsSpan(p.Length));
            return f;
        }

        public void Send(object o)
        {
            Frame(LastSent = Seal(o));
        }

        // the next message, or default (Undefined) when the connection is closed
        public JsonElement Get(int ms = 5000)
        {
            var f = LastGot = Receive(ms);
            if (f == null)
                return default;
            var p = new byte[f.Length - 16];
            down.Decrypt(Nonce(nDown++), f.AsSpan(0, p.Length), f.AsSpan(p.Length), p);
            return JsonDocument.Parse(p).RootElement;
        }

        public string Sign(ECDsa k, string who, string text = null)
        {
            return Convert.ToBase64String(
                k.SignData(Encoding.UTF8.GetBytes("phone\n" + (text ?? Text) + "\n" + who), HashAlgorithmName.SHA256)
            );
        }

        public JsonElement Pair(ECDsa k, string code, string name = "Test phone", string key = null)
        {
            Send(
                new
                {
                    t = "pair",
                    code,
                    name,
                    key = key ?? Pub(k),
                    sig = Sign(k, "pair"),
                }
            );
            return Get();
        }

        public bool Login(ECDsa k, string id)
        {
            Send(
                new
                {
                    t = "login",
                    id,
                    sig = Sign(k, id),
                }
            );
            return Tp(Get()) == "hello";
        }

        public string Ask(object o)
        {
            try
            {
                Send(o);
            }
            catch
            {
                return "closed";
            }
            var r = Get();
            return Tp(r) == "done" ? r.GetProperty("res").GetString() : Tp(r);
        }

        public int Screen(int id = 1)
        {
            Send(new { t = "screen", id });
            var r = Get();
            return Tp(r) == "screen" ? r.GetProperty("s").GetInt32() : -1;
        }

        // like the page: looks at the session first, then answers what it saw (the server takes 10 messages a second)
        public string Answer(int id = 1, int n = 1, string hash = "h1")
        {
            int s;
            try
            {
                s = Screen(id);
            }
            catch
            {
                return "closed";
            }
            return s < 0
                ? "closed"
                : Ask(
                    new
                    {
                        t = "answer",
                        id,
                        s,
                        hash,
                        n,
                    }
                );
        }

        public string Reply(string text, int id = 1)
        {
            int s = Screen(id);
            return Ask(
                new
                {
                    t = "reply",
                    id,
                    s,
                    hash = "h1",
                    text,
                }
            );
        }

        public bool Closed(int ms)
        {
            return Receive(ms) == null && Ws.State != WebSocketState.Open;
        }

        public void Dispose()
        {
            try
            {
                Ws.Abort();
            }
            catch { }
        }
    }

    static string Tp(JsonElement e)
    {
        return e.ValueKind != JsonValueKind.Object
            ? "closed"
            : e.GetProperty("t").GetString() + (e.TryGetProperty("why", out var w) ? ":" + w.GetString() : "");
    }

    // a hostile relay between phone and PC: sees and may change every WebSocket message
    sealed class Relay : IDisposable
    {
        public readonly int Port = FreePort();
        public List<byte[]> Seen = new List<byte[]>();
        public Func<bool, int, byte[], byte[][]> Change = (up, n, b) => new[] { b };
        readonly System.Net.HttpListener l = new System.Net.HttpListener();

        public Relay(string origin)
        {
            l.Prefixes.Add("http://127.0.0.1:" + Port + "/");
            l.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    var c = await l.GetContextAsync();
                    _ = Task.Run(async () =>
                    {
                        var a = (await c.AcceptWebSocketAsync(null)).WebSocket;
                        var b = new ClientWebSocket();
                        b.Options.SetRequestHeader("Origin", origin);
                        await b.ConnectAsync(new Uri("ws://127.0.0.1:" + port + "/api/ws"), default);
                        await Task.WhenAny(Pump(a, b, true), Pump(b, a, false));
                        a.Abort();
                        b.Abort();
                    });
                }
            });
        }

        async Task Pump(WebSocket f, WebSocket t, bool up)
        {
            var buf = new byte[65536];
            for (int i = 0; ; i++)
            {
                int n = 0;
                WebSocketReceiveResult r;
                do
                {
                    r = await f.ReceiveAsync(new ArraySegment<byte>(buf, n, buf.Length - n), default);
                    if (r.MessageType == WebSocketMessageType.Close)
                        return;
                    n += r.Count;
                } while (!r.EndOfMessage);
                var m = buf[..n];
                lock (Seen)
                    Seen.Add(m);
                foreach (var x in Change(up, i, m))
                    await t.SendAsync(x, r.MessageType, true, default);
            }
        }

        public void Dispose()
        {
            try
            {
                l.Abort();
            }
            catch { }
        }
    }

    static string Why(Phone p, object o)
    {
        p.Send(o);
        var r = p.Get();
        return r.ValueKind == JsonValueKind.Undefined ? "closed"
            : r.TryGetProperty("ok", out var k)
                ? k.GetBoolean() ? "ok"
                    : r.GetProperty("why").GetString()
            : "other";
    }

    static bool Until(Func<bool> f, int ms = 3000)
    {
        for (int i = 0; i < ms / 20; i++)
        {
            if (f())
                return true;
            Thread.Sleep(20);
        }
        return f();
    }

    // Only by hand: CHILLI_LIVE_LINK=quick downloads cloudflared with the real code and opens a real free address for a minute
    // or two, with the fake window behind it; CHILLI_LIVE_LINK=ssh goes through an ssh server on this PC
    // (CHILLI_SSH_CONFIG = an ssh_config with hosts "local" and "unknown", CHILLI_SSH_PORT = the port its key may open).
    static void Live(Action<string, Func<bool>> T, FakeWindow win, string dir)
    {
        string what = Environment.GetEnvironmentVariable("CHILLI_LIVE_LINK");
        if (string.IsNullOrEmpty(what))
            return;
        QuickLink.DirOverride = Path.Combine(dir, "tools");
        var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string name = null,
            down = null;
        var trouble = new List<string>();
        if (what == "quick")
        {
            var srv = new RemoteServer(win, port, true, 5);
            var l = new QuickLink(port)
            {
                Up = h =>
                {
                    srv.Tunnel = h;
                    name = h;
                },
                Down = w => down = w,
            };
            try
            {
                T(
                    "LIVE the helper is downloaded and is the expected file",
                    () =>
                    {
                        int last = 0;
                        QuickLink.Download(p => last = p, default).Wait(180000);
                        return last == 100 && QuickLink.Present;
                    }
                );
                T(
                    "LIVE a free address comes back",
                    () =>
                    {
                        l.Start();
                        return Until(() => name != null || down != null, 45000) && name != null;
                    }
                );
                var o = "https://" + name;
                string id = null;
                using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) })
                {
                    T(
                        "LIVE the page arrives with its strict headers",
                        () =>
                        {
                            for (int i = 0; i < 20; i++)
                            {
                                try
                                {
                                    var r = http.GetAsync(o + "/").Result;
                                    if ((int)r.StatusCode == 200)
                                        return r.Content.ReadAsStringAsync().Result.Contains("Connect to your computer")
                                            && r.Headers.GetValues("Content-Security-Policy").First().Contains("default-src 'none'");
                                }
                                catch { }
                                Thread.Sleep(3000);
                            }
                            return false;
                        }
                    );
                    T(
                        "LIVE the script arrives byte for byte",
                        () => http.GetByteArrayAsync(o + "/phone.js").Result.AsSpan().SequenceEqual(Embedded("phone/phone.js"))
                    );
                }
                string ws = "wss://" + name + "/api/ws";
                T(
                    "LIVE pair, look, and 60 messages in a row through the tunnel",
                    () =>
                    {
                        using (var p = new Phone(o, o, null, 0, ws))
                        {
                            var r = p.Pair(k, srv.Pairing.NewCode());
                            if (Tp(r) != "paired" || Tp(p.Get()) != "hello")
                                return false;
                            id = r.GetProperty("id").GetString();
                            var t = Environment.TickCount64;
                            for (int i = 0; i < 60; i++)
                            {
                                if (p.Ask(new { t = "list" }) != "list")
                                    return false;
                                Thread.Sleep(120);
                            }
                            Console.WriteLine("  live: " + (Environment.TickCount64 - t - 7200) / 60 + " ms per question and answer");
                            return true;
                        }
                    }
                );
                T(
                    "LIVE log in again; quiet for 40 s, still connected",
                    () =>
                    {
                        using (var p = new Phone(o, o, null, 0, ws))
                        {
                            if (!p.Login(k, id))
                                return false;
                            Thread.Sleep(40000);
                            return p.Ask(new { t = "list" }) == "list";
                        }
                    }
                );
                T(
                    "LIVE another origin is refused",
                    () =>
                    {
                        try
                        {
                            using (var p = new Phone("https://evil.example", o, null, 0, ws))
                                return false;
                        }
                        catch
                        {
                            return true;
                        }
                    }
                );
                T(
                    "LIVE stop: the address is dead",
                    () =>
                    {
                        using (var p = new Phone(o, o, null, 0, ws))
                        {
                            if (!p.Login(k, id))
                                return false;
                            l.Dispose();
                            srv.Stop("test");
                            return p.Ask(new { t = "list" }) == "closed";
                        }
                    }
                );
            }
            finally
            {
                l.Dispose();
                srv.Stop("test");
            }
        }
        else if (what == "ssh")
        {
            ServerLink.ConfigOverride = Environment.GetEnvironmentVariable("CHILLI_SSH_CONFIG");
            var srv = new RemoteServer(win, port, false, 5);
            int asked = int.Parse(Environment.GetEnvironmentVariable("CHILLI_SSH_PORT"));
            // the server end listens on this same PC, so it needs another port than Chilli's: the link's port is the far one there
            var l = new ServerLink(port, "local", "phone.example.com")
            {
                FarPort = asked,
                Up = h =>
                {
                    srv.Tunnel = h;
                    name = h;
                },
                Down = w => down = w,
                Trouble = w =>
                {
                    lock (trouble)
                        trouble.Add(w);
                },
            };
            try
            {
                T(
                    "LIVE ssh connects and forwards",
                    () =>
                    {
                        l.Start();
                        bool u = Until(() => name != null || down != null, 20000) && name != null;
                        if (!u)
                            Console.WriteLine("  live: " + down);
                        return u;
                    }
                );
                T(
                    "LIVE a phone through the server's port",
                    () =>
                    {
                        using (
                            var p = new Phone(
                                "https://phone.example.com",
                                "https://phone.example.com",
                                null,
                                0,
                                "ws://127.0.0.1:" + asked + "/api/ws"
                            )
                        )
                            return p.PcOk;
                    }
                );
                T(
                    "LIVE unknown server identity: refused with a clear text",
                    () =>
                    {
                        string d = null;
                        using (var x = new ServerLink(port, "unknown", "phone.example.com") { FarPort = asked + 1, Down = w => d = w })
                        {
                            x.Start();
                            return Until(() => d != null, 20000) && d.Contains("identity");
                        }
                    }
                );
                T(
                    "LIVE a port the key may not open: refused",
                    () =>
                    {
                        string d = null;
                        using (var x = new ServerLink(port, "local", "phone.example.com") { FarPort = asked + 1, Down = w => d = w })
                        {
                            x.Start();
                            return Until(() => d != null, 20000) && d.Contains("would not open");
                        }
                    }
                );
                T(
                    "LIVE stop closes the server's port",
                    () =>
                    {
                        l.Dispose();
                        return Until(
                            () =>
                            {
                                try
                                {
                                    using (new TcpClient("127.0.0.1", asked))
                                        return false;
                                }
                                catch (SocketException)
                                {
                                    return true;
                                }
                            },
                            8000
                        );
                    }
                );
            }
            finally
            {
                l.Dispose();
                srv.Stop("test");
                ServerLink.ConfigOverride = null;
            }
        }
        QuickLink.DirOverride = null;
    }

    static byte[] Embedded(string n)
    {
        using (var s = typeof(RemoteServer).Assembly.GetManifestResourceStream(n))
        {
            var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
    }

    public static void Run(Action<string, Func<bool>> T0)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-phone-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        RemoteStore.PathOverride = Path.Combine(dir, "devices.dat");
        PhonePcKey.PathOverride = Path.Combine(dir, "key.dat");
        RemoteServer.AuditPathOverride = Path.Combine(dir, "audit.log");
        port = FreePort();
        var win = new FakeWindow();
        var srv = new RemoteServer(win, port, false, 60) { WrongCodeMs = 300 };
        void T(string n, Func<bool> f) => T0("phone server: " + n, f);
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CHILLI_LIVE_LINK")))
        {
            srv.Stop("test");
            try
            {
                Live(T, win, dir);
            }
            finally
            {
                RemoteStore.PathOverride = PhonePcKey.PathOverride = RemoteServer.AuditPathOverride = null;
                try
                {
                    Directory.Delete(dir, true);
                }
                catch { }
            }
            return;
        }
        try
        {
            var k1 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var k2 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            string ByKey(ECDsa k) => RemoteServer.Devices().Find(d => d.key == Pub(k))?.id;
            // pairing
            T(
                "no code shown: refused",
                () =>
                {
                    using (var p = new Phone())
                        return Tp(p.Pair(k1, "x")) == "refused:code";
                }
            );
            T(
                "foreign or missing origin: no connection",
                () =>
                {
                    foreach (var o in new[] { "http://evil.example", "null" })
                        try
                        {
                            using (var p = new Phone(o))
                                return false;
                        }
                        catch { }
                    return true;
                }
            );
            T("wrong host -> 421", () => Status(Raw("GET / HTTP/1.1\r\nHost: evil.example\r\n\r\n")) == 421);
            T(
                "body or chunked -> refused",
                () =>
                    Status(Raw("POST /api/pair HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\nTransfer-Encoding: chunked\r\n\r\n"))
                        is 400
                            or 405
            );
            T(
                "the PC proves its key; the QR link holds its fingerprint and the code, only after the #",
                () =>
                {
                    string code = srv.Pairing.NewCode(),
                        l = srv.PairLink(code);
                    using (var p = new Phone())
                        return p.PcOk
                            && l == Origin + "/#" + PhoneCrypto.Url64(SHA256.HashData(Convert.FromBase64String(p.PcKey))) + "." + code;
                }
            );
            T(
                "bad key, or a key the phone does not have: refused, code kept",
                () =>
                {
                    var c = srv.Pairing.NewCode();
                    using (var p = new Phone())
                    using (var q = new Phone())
                        return Tp(p.Pair(k1, c, "x", "AAAA")) == "refused:bad"
                            && Tp(q.Pair(k1, c, "x", Pub(k2))) == "refused:bad"
                            && srv.Pairing.SecondsLeft > 0;
                }
            );
            T(
                "wrong code is answered slowly",
                () =>
                {
                    srv.Pairing.NewCode();
                    var t = Environment.TickCount64;
                    using (var p = new Phone())
                        return Tp(p.Pair(k1, "wrong")) == "refused:code" && Environment.TickCount64 - t >= 280;
                }
            );
            string id1 = null,
                id2 = null;
            T(
                "pairing works while others guess",
                () =>
                {
                    string code = srv.Pairing.NewCode();
                    var bad = Enumerable
                        .Range(0, 10)
                        .Select(i =>
                            Task.Run(() =>
                            {
                                try
                                {
                                    using (var p = new Phone())
                                        p.Pair(k2, "wrong");
                                }
                                catch { }
                            })
                        )
                        .ToArray();
                    using (var p = new Phone())
                    {
                        var r = p.Pair(k1, code);
                        Task.WaitAll(bad);
                        id1 = r.GetProperty("id").GetString();
                        return Tp(r) == "paired" && win.PairedName == "Test phone";
                    }
                }
            );
            T(
                "the code works once",
                () =>
                {
                    var c = srv.Pairing.NewCode();
                    using (var p = new Phone())
                        id2 = p.Pair(k2, c).GetProperty("id").GetString();
                    using (var q = new Phone())
                        return Tp(q.Pair(ECDsa.Create(ECCurve.NamedCurves.nistP256), c)) == "refused:code";
                }
            );
            // login
            T(
                "right key logs in",
                () =>
                {
                    using (var p = new Phone())
                        return p.Login(k1, id1);
                }
            );
            T(
                "a recorded login does not work again",
                () =>
                {
                    string sig;
                    byte[] f;
                    using (var a = new Phone())
                    {
                        sig = a.Sign(k1, id1);
                        a.Send(
                            new
                            {
                                t = "login",
                                id = id1,
                                sig,
                            }
                        );
                        f = a.LastSent;
                        if (Tp(a.Get()) != "hello")
                            return false;
                    }
                    using (var b = new Phone())
                    using (var c = new Phone())
                    {
                        b.Frame(f);
                        c.Send(
                            new
                            {
                                t = "login",
                                id = id1,
                                sig,
                            }
                        );
                        return b.Closed(3000) && Tp(c.Get()) == "refused:unknown";
                    }
                }
            );
            T(
                "a phone on another page address gets nowhere (keys differ)",
                () =>
                {
                    using (var p = new Phone(null, "https://evil.example"))
                    {
                        p.Send(
                            new
                            {
                                t = "login",
                                id = id1,
                                sig = p.Sign(k1, id1),
                            }
                        );
                        return !p.PcOk && p.Closed(3000);
                    }
                }
            );
            T(
                "another phone's key, a pairing signature, unknown id: refused",
                () =>
                {
                    foreach (
                        var f in new Func<Phone, object>[]
                        {
                            p => new
                            {
                                t = "login",
                                id = id1,
                                sig = p.Sign(k2, id1),
                            },
                            p => new
                            {
                                t = "login",
                                id = id1,
                                sig = p.Sign(k1, "pair"),
                            },
                            p => new
                            {
                                t = "login",
                                id = "nope",
                                sig = p.Sign(k1, "nope"),
                            },
                        }
                    )
                        using (var p = new Phone())
                        {
                            p.Send(f(p));
                            if (Tp(p.Get()) != "refused:unknown")
                                return false;
                        }
                    return true;
                }
            );
            T(
                "junk and asking before login: closed",
                () =>
                {
                    foreach (
                        var o in new object[]
                        {
                            new { t = "list" },
                            new
                            {
                                t = "answer",
                                id = 1,
                                hash = "h1",
                                n = 1,
                            },
                            new[] { 1 },
                            5,
                        }
                    )
                        using (var p = new Phone())
                        {
                            p.Send(o);
                            if (!p.Closed(3000))
                                return false;
                        }
                    return win.Typed.Count == 0;
                }
            );
            T(
                "broken key exchange: closed",
                () =>
                {
                    var off = new byte[65];
                    off[0] = 4;
                    off[5] = 1;
                    off[40] = 1;
                    foreach (
                        var h in new[]
                        {
                            "{}",
                            "[]",
                            "x",
                            "{\"v\":1,\"e\":\"AAAA\"}",
                            "{\"v\":2,\"e\":\"AAAA\"}",
                            "{\"v\":2,\"e\":\"" + Convert.ToBase64String(off) + "\"}",
                            "{\"v\":2,\"e\":\"" + Convert.ToBase64String(new byte[65]) + "\"}",
                            new string('a', 9000),
                        }
                    )
                        using (var p = new Phone(null, null, h))
                            if (p.PcKey != null)
                                return false;
                    return true;
                }
            );
            // the relay in between
            T(
                "relay: sees no text, name, code or question; nothing readable in what passes",
                () =>
                {
                    using (var r = new Relay(Origin))
                    using (var p = new Phone(null, null, null, r.Port))
                    {
                        string code = srv.Pairing.NewCode();
                        var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                        if (Tp(p.Pair(k, code, "Secret name")) != "paired" || Tp(p.Get()) != "hello")
                            return false;
                        p.Ask(new { t = "list" });
                        p.Ask(new { t = "screen", id = 1 });
                        string all;
                        lock (r.Seen)
                            all = string.Join("\n", r.Seen.Select(x => Encoding.Latin1.GetString(x)));
                        RemoteServer.Remove(ByKey(k), srv);
                        return r.Seen.Count >= 8
                            && !all.Contains("Secret name")
                            && !all.Contains(code)
                            && !all.Contains("demo")
                            && !all.Contains("lines")
                            && !all.Contains(Pub(k));
                    }
                }
            );
            bool Bad(Func<bool, int, byte[], byte[][]> change) // an allowed phone behind a relay that changes things: its answer must not arrive twice, late or changed
            {
                using (var r = new Relay(Origin) { Change = change })
                using (var p = new Phone(null, null, null, r.Port))
                {
                    win.Typed.Clear();
                    if (!p.Login(k1, id1))
                        return false;
                    srv.SetAnswering(id1, true);
                    try
                    {
                        int s = p.Screen();
                        p.Send(
                            new
                            {
                                t = "answer",
                                id = 1,
                                s,
                                hash = "h1",
                                n = 1,
                            }
                        );
                        p.Send(
                            new
                            {
                                t = "answer",
                                id = 1,
                                s,
                                hash = "h1",
                                n = 2,
                            }
                        );
                    }
                    catch { }
                    try
                    {
                        while (p.Get(3000).ValueKind != JsonValueKind.Undefined) { }
                    }
                    catch { }
                    srv.SetAnswering(id1, false);
                    return p.Ws.State != WebSocketState.Open;
                }
            }
            T(
                "relay: a changed answer ends the connection, nothing is sent",
                () =>
                    Bad(
                        (up, n, b) =>
                        {
                            if (up && n == 3)
                            {
                                b = (byte[])b.Clone();
                                b[3] ^= 1;
                            }
                            return new[] { b };
                        }
                    )
                    && win.Typed.Count == 0
            );
            T(
                "relay: a repeated answer counts once",
                () => Bad((up, n, b) => up && n == 3 ? new[] { b, b } : new[] { b }) && string.Join(",", win.Typed) == "1"
            );
            T(
                "relay: a dropped answer ends the connection",
                () => Bad((up, n, b) => up && n == 3 ? new byte[0][] : new[] { b }) && win.Typed.Count == 0
            );
            T(
                "relay: swapped order ends the connection",
                () =>
                {
                    byte[] h = null;
                    return Bad(
                            (up, n, b) =>
                            {
                                if (up && n == 3)
                                {
                                    h = b;
                                    return new byte[0][];
                                }
                                return up && n == 4 ? new[] { b, h } : new[] { b };
                            }
                        )
                        && win.Typed.Count == 0;
                }
            );
            // held back, not changed: only the age of the screen it was given for can tell
            bool Held(Func<Phone, Action<int>, bool> f)
            {
                int up = 0,
                    down = 0;
                using (
                    var r = new Relay(Origin)
                    {
                        Change = (u, n, b) =>
                        {
                            int ms = u ? up : down;
                            if (ms > 0)
                                Thread.Sleep(ms);
                            return new[] { b };
                        },
                    }
                )
                using (var p = new Phone(null, null, null, r.Port))
                {
                    win.Typed.Clear();
                    if (!p.Login(k1, id1))
                        return false;
                    srv.SetAnswering(id1, true);
                    srv.ScreenMs = 600;
                    try
                    {
                        return f(
                            p,
                            ms =>
                            {
                                up = Math.Max(0, ms);
                                down = Math.Max(0, -ms);
                            }
                        );
                    }
                    finally
                    {
                        srv.ScreenMs = 15000;
                        srv.SetAnswering(id1, false);
                    }
                }
            }
            T(
                "relay: an answer or a message held back is refused as too late; the next one, given in time, works",
                () =>
                    Held(
                        (p, hold) =>
                        {
                            int s = p.Screen();
                            hold(900);
                            if (
                                p.Ask(
                                    new
                                    {
                                        t = "answer",
                                        id = 1,
                                        s,
                                        hash = "h1",
                                        n = 1,
                                    }
                                ) != "late"
                            )
                                return false;
                            hold(0);
                            s = p.Screen();
                            hold(900);
                            if (
                                p.Ask(
                                    new
                                    {
                                        t = "reply",
                                        id = 1,
                                        s,
                                        hash = "h1",
                                        text = "go on",
                                    }
                                ) != "late"
                                || win.Typed.Count != 0
                            )
                                return false;
                            hold(0);
                            return p.Answer() == "sent" && win.Typed.Count == 1;
                        }
                    )
            );
            T(
                "relay: a screen held back on its way to the phone cannot be answered",
                () =>
                    Held(
                        (p, hold) =>
                        {
                            hold(-900);
                            int s = p.Screen();
                            hold(0);
                            return s > 0
                                && p.Ask(
                                    new
                                    {
                                        t = "answer",
                                        id = 1,
                                        s,
                                        hash = "h1",
                                        n = 1,
                                    }
                                ) == "late"
                                && win.Typed.Count == 0;
                        }
                    )
            );
            T(
                "a slow window does not make a screen younger",
                () =>
                    Held(
                        (p, hold) =>
                        {
                            win.Before = () => Task.Delay(900);
                            int s;
                            try
                            {
                                s = p.Screen();
                            }
                            finally
                            {
                                win.Before = () => Task.CompletedTask;
                            }
                            return s > 0
                                && p.Ask(
                                    new
                                    {
                                        t = "answer",
                                        id = 1,
                                        s,
                                        hash = "h1",
                                        n = 1,
                                    }
                                ) == "late"
                                && win.Typed.Count == 0;
                        }
                    )
            );
            T(
                "the window is told how long the answer is still good",
                () =>
                    Held(
                        (p, hold) =>
                        {
                            srv.ScreenMs = 5000;
                            int s = p.Screen();
                            Thread.Sleep(300);
                            return p.Ask(
                                    new
                                    {
                                        t = "answer",
                                        id = 1,
                                        s,
                                        hash = "h1",
                                        n = 1,
                                    }
                                ) == "sent"
                                && win.Ms > 0
                                && win.Ms <= 4750;
                        }
                    )
            );
            T(
                "no number, an invented one, another session's, another connection's, a used one: nothing is sent",
                () =>
                    Held(
                        (p, hold) =>
                        {
                            srv.ScreenMs = 15000;
                            string Ask(object s, Phone x = null) =>
                                (x ?? p).Ask(
                                    new
                                    {
                                        t = "answer",
                                        id = 1,
                                        s,
                                        hash = "h1",
                                        n = 1,
                                    }
                                );
                            if (
                                p.Ask(
                                    new
                                    {
                                        t = "answer",
                                        id = 1,
                                        hash = "h1",
                                        n = 1,
                                    }
                                ) != "late"
                            )
                                return false;
                            foreach (object o in new object[] { 1, 0, -1, 999, "1", 1.5, null })
                                if (Ask(o) != "late")
                                    return false;
                            int two = p.Screen(2);
                            if (Ask(two) != "late")
                                return false;
                            using (var q = new Phone())
                            {
                                if (!q.Login(k1, id1))
                                    return false;
                                for (int i = 0; i < 3; i++)
                                    q.Screen();
                                if (Ask(q.Screen()) != "late")
                                    return false;
                            }
                            if (win.Typed.Count != 0)
                                return false;
                            int early = p.Screen(),
                                s1 = p.Screen();
                            return Ask(s1) == "sent"
                                && Ask(s1) == "late"
                                && Ask(early) == "late"
                                && win.Typed.Count == 1
                                && p.Answer(1, 2) == "sent";
                        }
                    )
            );
            T(
                "relay: with its own key in the middle, the phone sees another PC and says nothing",
                () =>
                {
                    using (var r = new Relay(Origin))
                    {
                        r.Change = (up, n, b) =>
                        {
                            if (up || n != 0)
                                return new[] { b };
                            using (var evil = ECDsa.Create(ECCurve.NamedCurves.nistP256))
                            {
                                var j = JsonDocument.Parse(b).RootElement;
                                return new[]
                                {
                                    JsonSerializer.SerializeToUtf8Bytes(
                                        new
                                        {
                                            e = j.GetProperty("e").GetString(),
                                            k = Pub(evil),
                                            sig = Convert.ToBase64String(new byte[64]),
                                        }
                                    ),
                                };
                            }
                        };
                        using (var p = new Phone(null, null, null, r.Port))
                        using (var q = new Phone())
                            return !p.PcOk && p.PcKey != q.PcKey;
                    }
                }
            );
            // rights
            T(
                "a new phone sees but cannot answer",
                () =>
                {
                    win.Typed.Clear();
                    using (var p = new Phone())
                        return p.Login(k1, id1)
                            && p.Ask(new { t = "list" }) == "list"
                            && p.Ask(new { t = "screen", id = 1 }) == "screen"
                            && p.Answer() == "not_allowed"
                            && p.Ask(
                                new
                                {
                                    t = "reply",
                                    id = 1,
                                    hash = "h1",
                                    text = "x",
                                }
                            ) == "not_allowed"
                            && win.Typed.Count == 0;
                }
            );
            T(
                "allowed, then taken away, on the same connection; the other phone never",
                () =>
                {
                    using (var p = new Phone())
                    using (var q = new Phone())
                    {
                        if (!p.Login(k1, id1) || !q.Login(k2, id2))
                            return false;
                        srv.SetAnswering(id1, true);
                        bool a = p.Answer() == "sent" && srv.AnyAnswering(),
                            b = q.Answer(1, 2) == "not_allowed";
                        srv.SetAnswering(id1, false);
                        return a && b && p.Answer(1, 3) == "not_allowed" && string.Join(",", win.Typed) == "1";
                    }
                }
            );
            T(
                "another question, unknown session, option 0 / 10, no hash, raw keys: nothing sent",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        srv.SetAnswering(id1, true);
                        win.Typed.Clear();
                        bool r =
                            p.Answer(1, 1, "old") == "changed"
                            && p.Answer(9) == "changed"
                            && p.Answer(1, 0) == "bad"
                            && p.Answer(1, 10) == "bad"
                            && p.Answer(1, 1, null) == "bad"
                            && p.Answer(1, 1, new string('h', 101)) == "bad"
                            && p.Ask(
                                new
                                {
                                    t = "reply",
                                    id = 1,
                                    hash = "h1",
                                    text = " \r\n",
                                }
                            ) == "bad"
                            && p.Ask(
                                new
                                {
                                    t = "reply",
                                    id = 1,
                                    hash = "h1",
                                    text = new string('a', 501),
                                }
                            ) == "bad";
                        p.Send(
                            new
                            {
                                t = "input",
                                id = 1,
                                text = "x",
                            }
                        );
                        return r && p.Ask(new { t = "list" }) == "list" && win.Typed.Count == 0;
                    }
                }
            );
            T(
                "a flood is slowed down",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        var t = Environment.TickCount64;
                        int ok = 0;
                        for (int i = 0; i < 25; i++)
                            if (p.Ask(new { t = "list" }) == "list")
                                ok++;
                        return ok == 25 && Environment.TickCount64 - t >= 1500;
                    }
                }
            );
            T(
                "answers cannot be allowed for an unknown phone",
                () =>
                {
                    srv.SetAnswering("nope", true);
                    return !srv.CanAnswer("nope");
                }
            );
            // removal
            T(
                "removed while the window is answering: nothing goes out",
                () =>
                {
                    var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    string id = Pair(srv, k);
                    using (var p = new Phone())
                    {
                        if (!p.Login(k, id))
                            return false;
                        srv.SetAnswering(id, true);
                        win.Before = () =>
                        {
                            RemoteServer.Remove(id, null);
                            return Task.CompletedTask;
                        }; // null: the socket itself is not cut, only the re-check stops it
                        try
                        {
                            return p.Ask(new { t = "screen", id = 1 }) == "closed";
                        }
                        finally
                        {
                            win.Before = () => Task.CompletedTask;
                        }
                    }
                }
            );
            T(
                "removed phone: cut at once, cannot answer, cannot return",
                () =>
                {
                    var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    string id = Pair(srv, k);
                    win.Typed.Clear();
                    using (var p = new Phone())
                    {
                        if (!p.Login(k, id))
                            return false;
                        srv.SetAnswering(id, true);
                        RemoteServer.Remove(id, srv);
                        if (p.Answer() != "closed" || srv.CanAnswer(id))
                            return false;
                    }
                    using (var p = new Phone())
                        return !p.Login(k, id) && win.Typed.Count == 0;
                }
            );
            T(
                "removed phone stays out even when the list cannot be saved",
                () =>
                {
                    var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    string id = Pair(srv, k);
                    bool saved;
                    using (new FileStream(RemoteStore.PathOverride, FileMode.Open, FileAccess.Read, FileShare.Read))
                        saved = RemoteServer.Remove(id, srv);
                    using (var p = new Phone())
                        return !saved && !p.Login(k, id) && !RemoteServer.Devices().Exists(d => d.id == id);
                }
            );
            T(
                "one phone cannot take all places",
                () =>
                {
                    var l = new List<Phone>();
                    try
                    {
                        int ok = 0;
                        for (int i = 0; i < 4; i++)
                        {
                            var p = new Phone();
                            l.Add(p);
                            if (p.Login(k1, id1))
                                ok++;
                        }
                        return ok == 2;
                    }
                    finally
                    {
                        l.ForEach(p => p.Dispose());
                        Until(() => srv.Connected().Count == 0);
                    }
                }
            );
            T(
                "list busy for a moment: closed, but the phone is not told that it is unknown",
                () =>
                {
                    using (var p = new Phone())
                    using (new FileStream(RemoteStore.PathOverride, FileMode.Open, FileAccess.Read, FileShare.None))
                    using (new FileStream(RemoteStore.PathOverride + ".bak", FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        p.Send(
                            new
                            {
                                t = "login",
                                id = id1,
                                sig = p.Sign(k1, id1),
                            }
                        );
                        return p.Closed(3000);
                    }
                }
            );
            T(
                "a left-behind service worker gets one that removes itself",
                () =>
                {
                    foreach (var x in new[] { "/", "/evil.js" })
                        if (
                            !Raw("GET " + x + " HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\nService-Worker: script\r\n\r\n")
                                .Contains("registration.unregister")
                        )
                            return false;
                    return true;
                }
            );
            T(
                "Forget on the phone removes it here",
                () =>
                {
                    var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    string id = Pair(srv, k);
                    using (var p = new Phone())
                    {
                        if (!p.Login(k, id))
                            return false;
                        p.Send(new { t = "forget" });
                        return Until(() => !RemoteServer.Devices().Exists(d => d.id == id));
                    }
                }
            );
            // slow / silent / many
            T(
                "silent phone is dropped",
                () =>
                {
                    srv.IdleMs = 400;
                    try
                    {
                        using (var p = new Phone())
                            return p.Login(k1, id1) && p.Closed(3000) && Until(() => srv.Connected().Count == 0);
                    }
                    finally
                    {
                        srv.IdleMs = 90000;
                    }
                }
            );
            T(
                "phone that never logs in is dropped",
                () =>
                {
                    srv.HeadMs = 400;
                    try
                    {
                        using (var p = new Phone())
                            return p.PcOk && p.Closed(3000);
                    }
                    finally
                    {
                        srv.HeadMs = 10000;
                    }
                }
            );
            T(
                "half a request is dropped",
                () =>
                {
                    srv.HeadMs = 400;
                    try
                    {
                        var t = Environment.TickCount64;
                        Raw("GET / HTT", 5000);
                        return Environment.TickCount64 - t < 3000;
                    }
                    finally
                    {
                        srv.HeadMs = 10000;
                    }
                }
            );
            T(
                "at most 4 phones at once",
                () =>
                {
                    var l = new List<Phone>();
                    try
                    {
                        int ok = 0;
                        for (int i = 0; i < 8; i++)
                        {
                            try
                            {
                                var p = new Phone();
                                l.Add(p);
                                if (i % 2 == 0 ? p.Login(k1, id1) : p.Login(k2, id2))
                                    ok++;
                            }
                            catch { }
                        }
                        return ok == 4;
                    }
                    finally
                    {
                        l.ForEach(p => p.Dispose());
                        Until(() => srv.Connected().Count == 0);
                    }
                }
            );
            T(
                "strangers cannot fill all places: a phone that is in stays in, another one gets in",
                () =>
                {
                    var l = new List<TcpClient>();
                    Action more = () =>
                    {
                        for (int i = 0; i < 40; i++)
                            try
                            {
                                l.Add(new TcpClient("127.0.0.1", port));
                            }
                            catch { }
                    };
                    using (var p = new Phone())
                        try
                        {
                            if (!p.Login(k1, id1))
                                return false;
                            more();
                            if (p.Ask(new { t = "list" }) != "list")
                                return false;
                            using (var q = new Phone())
                            {
                                if (!q.Login(k2, id2))
                                    return false;
                                more();
                                return q.Ask(new { t = "list" }) == "list"
                                    && p.Ask(new { t = "list" }) == "list"
                                    && Status(Raw("GET / HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\n\r\n")) == 200;
                            }
                        }
                        finally
                        {
                            l.ForEach(x => x.Close());
                        }
                }
            );
            T(
                "no more than 16 connections are kept open",
                () =>
                {
                    var l = new List<TcpClient>();
                    bool Alive(TcpClient c)
                    {
                        try
                        {
                            return !(c.Client.Poll(0, SelectMode.SelectRead) && c.Client.Available == 0);
                        }
                        catch
                        {
                            return false;
                        }
                    }
                    try
                    {
                        for (int i = 0; i < 40; i++)
                            l.Add(new TcpClient("127.0.0.1", port));
                        return Until(() => l.Count(Alive) == RemoteServer.MaxConnections) && l.Skip(24).All(Alive);
                    }
                    finally
                    {
                        l.ForEach(x => x.Close());
                    }
                }
            );
            T(
                "the port cannot be shared by another program",
                () =>
                {
                    try
                    {
                        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                        s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                        s.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port));
                        s.Close();
                        return false;
                    }
                    catch (SocketException)
                    {
                        return true;
                    }
                }
            );
            T(
                "removal that cannot be saved deletes the whole list",
                () =>
                {
                    var keep = File.ReadAllBytes(RemoteStore.PathOverride);
                    var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    string id = Pair(srv, k);
                    Directory.CreateDirectory(RemoteStore.PathOverride + ".tmp");
                    bool saved = RemoteServer.Remove(id, srv);
                    Directory.Delete(RemoteStore.PathOverride + ".tmp");
                    bool gone = !File.Exists(RemoteStore.PathOverride) && RemoteStore.Load().Count == 0;
                    File.WriteAllBytes(RemoteStore.PathOverride, keep);
                    return !saved && gone;
                }
            );
            // stop + log
            T(
                "stop: cuts phones, ends answers for good",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        srv.SetAnswering(id1, true);
                        srv.Stop("test");
                        bool cut = p.Ask(new { t = "list" }) == "closed" && !srv.CanAnswer(id1);
                        srv = new RemoteServer(win, port, false, 60);
                        return cut && !srv.CanAnswer(id1) && RemoteServer.Devices().Exists(d => d.id == id1);
                    }
                }
            );
            T(
                "free address: its phones are forgotten at the end, the others stay",
                () =>
                {
                    srv.Stop("test");
                    srv = new RemoteServer(win, port, true, 60) { WrongCodeMs = 300 };
                    var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    string id = Pair(srv, k);
                    bool there = RemoteServer.Devices().Exists(d => d.id == id && d.temp);
                    srv.Stop("test");
                    bool gone = !RemoteServer.Devices().Exists(d => d.id == id) && RemoteServer.Devices().Exists(d => d.id == id1);
                    srv = new RemoteServer(win, port, false, 60) { WrongCodeMs = 300 };
                    return there && gone;
                }
            );
            T(
                "free address kept: its phones stay paired but may not answer; without it they go",
                () =>
                {
                    srv.Stop("test");
                    srv = new RemoteServer(win, port, true, 60) { WrongCodeMs = 300 };
                    var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    string id = Pair(srv, k);
                    srv.SetAnswering(id, true);
                    srv.KeepPhones = true;
                    srv.Stop("test");
                    bool kept = RemoteServer.Devices().Exists(d => d.id == id);
                    srv = new RemoteServer(win, port, true, 60, true, srv.Door) { WrongCodeMs = 300 };
                    bool again;
                    using (var p = new Phone())
                        again = p.Login(k, id) && !srv.CanAnswer(id);
                    srv.Stop("test");
                    bool gone = !RemoteServer.Devices().Exists(d => d.id == id);
                    srv = new RemoteServer(win, port, false, 60) { WrongCodeMs = 300 };
                    return kept && again && gone;
                }
            );
            T(
                "tunnel address: pages and connections only under exactly that name",
                () =>
                {
                    string G(string h) => Raw("GET / HTTP/1.1\r\nHost: " + h + "\r\n\r\n");
                    bool before = Status(G("a-b.trycloudflare.com")) == 421;
                    srv.Tunnel = "a-b.trycloudflare.com";
                    try
                    {
                        using (var p = new Phone("https://a-b.trycloudflare.com", "https://a-b.trycloudflare.com"))
                            return before
                                && p.PcOk
                                && p.Login(k1, id1)
                                && Status(G("a-b.trycloudflare.com")) == 200
                                && Status(G("c-d.trycloudflare.com")) == 421
                                && srv.PairLink("c").StartsWith("https://a-b.trycloudflare.com/#");
                    }
                    finally
                    {
                        srv.Tunnel = null;
                    }
                }
            );
            T(
                "switches itself off after the set time and says why",
                () =>
                {
                    srv.Stop("test");
                    win.StopWhy = null;
                    srv = new RemoteServer(win, port, false, 0);
                    long most = srv.MsLeft;
                    srv.OffIn(300);
                    bool off =
                        Until(() => !srv.Running && win.StopWhy != null, 8000) && win.StopWhy == "the time you set is over" && Closed();
                    srv = new RemoteServer(win, port, false, 99999) { WrongCodeMs = 300 };
                    return off && most <= 60000 && srv.MsLeft <= 720 * 60000L;
                }
            );
            // The password (PhonePass.cs) and files from a phone (PhoneFiles.cs)
            T(
                "password: weak ones refused; only salt and hash kept, sealed; damaged or missing = nobody gets in",
                () =>
                {
                    PhonePass.PathOverride = Path.Combine(dir, "pass.dat");
                    PhonePass.TestRounds = 1000;
                    if (PhonePass.IsSet || PhonePass.Check("") || PhonePass.Check(null))
                        return false;
                    foreach (
                        var w in new[]
                        {
                            null,
                            "",
                            "abc12",
                            "111111",
                            "123456",
                            "Password",
                            "abcdefg",
                            new string('x', 65),
                            "abc\u0007defg",
                        }
                    )
                        if (PhonePass.Problem(w) == null)
                        {
                            Console.WriteLine("  taken: " + w);
                            return false;
                        }
                    PhonePass.Set("blue kettle 9");
                    var raw = File.ReadAllBytes(PhonePass.PathOverride);
                    bool ok =
                        PhonePass.IsSet
                        && PhonePass.Check("blue kettle 9")
                        && !PhonePass.Check("blue kettle 8")
                        && !PhonePass.Check("Blue kettle 9")
                        && !Encoding.UTF8.GetString(raw).Contains("kettle");
                    File.WriteAllText(PhonePass.PathOverride, "junk");
                    bool shut = !PhonePass.IsSet && !PhonePass.Check("blue kettle 9");
                    File.WriteAllBytes(PhonePass.PathOverride, raw);
                    return ok && shut && PhonePass.Check("blue kettle 9");
                }
            );
            var k9 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            string id9 = null;
            // The server notices the end of a connection a little later: wait for that, then for ms more.
            void Gone(int ms)
            {
                Until(() => srv.Connected().Count == 0);
                Thread.Sleep(ms);
            }
            string LoginAsk(Phone p)
            {
                p.Send(
                    new
                    {
                        t = "login",
                        id = id9,
                        sig = p.Sign(k9, id9),
                    }
                );
                return Tp(p.Get());
            }
            string Type(Phone p, string w)
            {
                try
                {
                    p.Send(new { t = "pass", p = w });
                }
                catch
                {
                    return "closed";
                }
                return Tp(p.Get());
            }
            void Locked()
            {
                srv.NeedPass = true;
                srv.WrongPassMs = 20;
                srv.PauseMs = 60000;
            }
            T(
                "password: a stolen link alone: three tries, no phone is saved, the code is used up",
                () =>
                {
                    Locked();
                    int before = RemoteServer.Devices().Count;
                    string code = srv.Pairing.NewCode();
                    using (var p = new Phone())
                    {
                        if (
                            Tp(p.Pair(k9, code)) != "pass"
                            || Type(p, "wrong 1") != "pass"
                            || Type(p, "wrong 2") != "pass"
                            || Type(p, "wrong 3") != "refused:pass"
                        )
                            return false;
                    }
                    using (var q = new Phone())
                        return Tp(q.Pair(k9, code)) == "refused:code" && RemoteServer.Devices().Count == before;
                }
            );
            T(
                "password: nothing else is answered before it",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (Tp(p.Pair(k9, srv.Pairing.NewCode())) != "pass")
                            return false;
                        string r = p.Ask(new { t = "list" });
                        return r != "list" && ByKey(k9) == null;
                    }
                }
            );
            T(
                "password: the right one pairs; coming back soon needs no password",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (
                            Tp(p.Pair(k9, srv.Pairing.NewCode())) != "pass"
                            || Type(p, "blue kettle 9") != "paired"
                            || Tp(p.Get()) != "hello"
                        )
                            return false;
                    }
                    id9 = ByKey(k9);
                    Gone(100);
                    using (var p = new Phone())
                        return LoginAsk(p) == "hello";
                }
            );
            T(
                "password: after the pause it is asked again",
                () =>
                {
                    Gone(0); // the phone of the test before: its end would start the short pause while this one logs in
                    srv.PauseMs = 1;
                    using (var p = new Phone())
                        if (LoginAsk(p) != "hello")
                            return false;
                    Until(() => srv.Connected().Count == 0); // the pause starts when the server notices that the phone left
                    Thread.Sleep(50);
                    srv.PauseMs = 60000;
                    using (var p = new Phone())
                        return LoginAsk(p) == "pass" && Type(p, "blue kettle 9") == "hello" && p.Ask(new { t = "list" }) == "list";
                }
            );
            T(
                "password: 'lock' from the phone, and 'lock all' on the PC, cut it off and ask again",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (LoginAsk(p) != "hello")
                            return false;
                        p.Send(new { t = "lock" });
                        if (!p.Closed(3000))
                            return false;
                    }
                    Gone(100);
                    using (var p = new Phone())
                    {
                        if (LoginAsk(p) != "pass" || Type(p, "blue kettle 9") != "hello")
                            return false;
                        srv.LockAll();
                        if (!p.Closed(3000))
                            return false;
                    }
                    Gone(100);
                    using (var p = new Phone())
                        return LoginAsk(p) == "pass";
                }
            );
            T(
                "password: locked while the phone had no connection: the next login asks",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (LoginAsk(p) != "pass" || Type(p, "blue kettle 9") != "hello")
                            return false;
                    }
                    Gone(100);
                    using (var p = new Phone())
                    {
                        p.Send(
                            new
                            {
                                t = "login",
                                id = id9,
                                sig = p.Sign(k9, id9),
                                @lock = true,
                            }
                        );
                        return Tp(p.Get()) == "pass";
                    }
                }
            );
            T(
                "password: a try that began before 'lock all' does not count after it",
                () =>
                {
                    srv.LockAll();
                    using (var p = new Phone())
                    {
                        if (LoginAsk(p) != "pass")
                            return false;
                        srv.LockAll();
                        return Type(p, "blue kettle 9") != "hello";
                    }
                }
            );
            T(
                "password: five wrong tries over several connections remove the phone, however it hangs up",
                () =>
                {
                    srv.LockAll();
                    for (int i = 0; i < 5; i++)
                        using (var p = new Phone())
                        {
                            if (LoginAsk(p) != "pass")
                                return false;
                            p.Send(new { t = "pass", p = "no " + i });
                            Thread.Sleep(150);
                        }
                    using (var p = new Phone())
                    {
                        string r = LoginAsk(p);
                        return r.StartsWith("refused") && ByKey(k9) == null;
                    }
                }
            );
            T(
                "files: a phone that may only look cannot leave one",
                () =>
                {
                    srv.NeedPass = false;
                    win.Saved.Clear();
                    srv.SetAnswering(id1, false);
                    using (var p = new Phone())
                        return p.Login(k1, id1)
                            && Why(
                                p,
                                new
                                {
                                    t = "file",
                                    name = "a.png",
                                    size = 3,
                                }
                            ) == "not_allowed"
                            && win.Saved.Count == 0;
                }
            );
            T(
                "files: only known kinds, a sane size",
                () =>
                {
                    srv.SetAnswering(id1, true);
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        foreach (var n in new[] { "a.exe", "a.sh", "a.command", "a.png.bat", "a", "", ".png/", null })
                            if (
                                Why(
                                    p,
                                    new
                                    {
                                        t = "file",
                                        name = n,
                                        size = 3,
                                    }
                                ) != "kind"
                            )
                                return false;
                        return Why(
                                p,
                                new
                                {
                                    t = "file",
                                    name = "a.png",
                                    size = 0,
                                }
                            ) == "size"
                            && Why(
                                p,
                                new
                                {
                                    t = "file",
                                    name = "a.png",
                                    size = PhoneFiles.MaxBytes + 1,
                                }
                            ) == "size";
                    }
                }
            );
            string key = null;
            T(
                "files: arrives whole; more than was announced, or junk, is refused",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        var data = RandomNumberGenerator.GetBytes(150000);
                        if (
                            Why(
                                p,
                                new
                                {
                                    t = "file",
                                    name = "../../My cat.PNG",
                                    size = data.Length,
                                }
                            ) != "ok"
                        )
                            return false;
                        p.Send(new { t = "part", d = Convert.ToBase64String(data, 0, 96 * 1024) });
                        if (Tp(p.Get()) != "part")
                            return false;
                        p.Send(new { t = "part", d = Convert.ToBase64String(data, 96 * 1024, data.Length - 96 * 1024) });
                        var r = p.Get();
                        key = r.GetProperty("key").GetString();
                        var got = win.Saved.Single();
                        if (!got.Value.SequenceEqual(data) || got.Key.Contains("..") || got.Key.Contains(" "))
                            return false;
                        if (
                            Why(
                                p,
                                new
                                {
                                    t = "file",
                                    name = "b.txt",
                                    size = 3,
                                }
                            ) != "ok"
                            || Why(p, new { t = "part", d = Convert.ToBase64String(new byte[4]) }) != "broken"
                        )
                            return false;
                        if (
                            Why(
                                p,
                                new
                                {
                                    t = "file",
                                    name = "b.txt",
                                    size = 3,
                                }
                            ) != "ok"
                            || Why(p, new { t = "part", d = "***" }) != "broken"
                            || win.Saved.Count != 1
                        )
                            return false;
                        p.Screen();
                        win.Typed.Clear();
                        int s = p.Screen();
                        p.Send(
                            new
                            {
                                t = "reply",
                                id = 1,
                                s,
                                hash = "h1",
                                text = "look",
                                files = new[] { key },
                            }
                        );
                        return p.Get().GetProperty("res").GetString() == "sent" && win.Files.Single() == got.Key;
                    }
                }
            );
            T(
                "files: a name from another connection, an invented one or too many: nothing is typed",
                () =>
                {
                    win.Typed.Clear();
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        foreach (var f in new object[] { new[] { key }, new[] { "/etc/passwd" }, "x", new object[] { 1 }, new string[6] })
                        {
                            int s = p.Screen();
                            p.Send(
                                new
                                {
                                    t = "reply",
                                    id = 1,
                                    s,
                                    hash = "h1",
                                    text = "look",
                                    files = f,
                                }
                            );
                            var r = p.Get();
                            if (r.TryGetProperty("res", out var v) && v.GetString() == "sent")
                                return false;
                        }
                        return win.Typed.Count == 0;
                    }
                }
            );
            T(
                "files: the right is gone in the middle: refused",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (
                            !p.Login(k1, id1)
                            || Why(
                                p,
                                new
                                {
                                    t = "file",
                                    name = "a.txt",
                                    size = 3,
                                }
                            ) != "ok"
                        )
                            return false;
                        srv.SetAnswering(id1, false);
                        return Why(p, new { t = "part", d = Convert.ToBase64String(new byte[3]) }) == "not_allowed" && win.Saved.Count == 1;
                    }
                }
            );
            T(
                "files: big messages are taken only while a file is on its way",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        try
                        {
                            p.Send(new { t = "part", d = new string('A', 20000) });
                        }
                        catch { }
                        return p.Closed(3000);
                    }
                }
            );
            T(
                "files on disk: own private folder, clean name, old ones go, a full folder refuses",
                () =>
                {
                    PhoneFiles.TestDir = Path.Combine(dir, "pf");
                    try
                    {
                        string a = PhoneFiles.Save("..\\..\\x y\u202e;$(id).png", new byte[] { 1 });
                        if (
                            a == null
                            || Path.GetDirectoryName(a) != PhoneFiles.TestDir
                            || !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(a), @"^[0-9a-f]{8}-[A-Za-z0-9_-]+\.png$")
                        )
                            return false;
                        string b = PhoneFiles.Save("n.txt", new byte[] { 1 });
                        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-8));
                        PhoneFiles.Clean();
                        if (File.Exists(a) || !File.Exists(b))
                            return false;
                        using (var f = File.Create(Path.Combine(PhoneFiles.TestDir, "big.bin")))
                            f.SetLength(PhoneFiles.MaxAll);
                        return PhoneFiles.Save("n.txt", new byte[] { 1 }) == null && PhoneFiles.Save("n.txt", new byte[0]) == null;
                    }
                    finally
                    {
                        PhoneFiles.TestDir = null;
                    }
                }
            );
            T(
                "picture and stop: a phone that may only look gets neither, and the window is not even asked",
                () =>
                {
                    srv.SetAnswering(id1, false);
                    win.Pics = win.Halts = 0;
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        p.Send(
                            new
                            {
                                t = "pic",
                                id = 1,
                                key = "r12345678-0",
                            }
                        );
                        var a = p.Get();
                        p.Send(new { t = "stop", id = 1 });
                        var b = p.Get();
                        return Tp(a) == "pic"
                            && a.GetProperty("data").ValueKind == JsonValueKind.Null
                            && Tp(b) == "stopped"
                            && !b.GetProperty("ok").GetBoolean()
                            && win.Pics == 0
                            && win.Halts == 0;
                    }
                }
            );
            T(
                "picture and stop: a phone that may answer gets them; a key that is a path is never passed on",
                () =>
                {
                    srv.SetAnswering(id1, true);
                    win.Pics = win.Halts = 0;
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        foreach (var k in new object[] { "/etc/passwd", "r../../x", "rab\n", "", null, 5 })
                        {
                            p.Send(
                                new
                                {
                                    t = "pic",
                                    id = 1,
                                    key = k,
                                }
                            );
                            if (p.Get().GetProperty("data").ValueKind != JsonValueKind.Null)
                                return false;
                        }
                        if (win.Pics != 0)
                            return false;
                        p.Send(
                            new
                            {
                                t = "pic",
                                id = 1,
                                key = "r12345678-0",
                            }
                        );
                        if (p.Get().GetProperty("data").GetString() != "cGlj")
                            return false;
                        p.Send(
                            new
                            {
                                t = "pic",
                                id = 7,
                                key = "r12345678-0",
                            }
                        );
                        if (p.Get().GetProperty("data").ValueKind != JsonValueKind.Null)
                            return false;
                        p.Send(new { t = "stop", id = 1 });
                        bool y = p.Get().GetProperty("ok").GetBoolean();
                        p.Send(new { t = "stop", id = 7 });
                        return y && !p.Get().GetProperty("ok").GetBoolean();
                    }
                }
            );
            T(
                "chat pictures: out of the record or a file Claude named; nothing the phone or the user names",
                () =>
                {
                    string pic = Path.Combine(dir, "my shot.png"),
                        other = Path.Combine(dir, "other.png"),
                        txt = Path.Combine(dir, "x.txt");
                    foreach (var x in new[] { pic, other, txt })
                        File.WriteAllBytes(x, new byte[] { 9 });
                    string J(string s) => JsonSerializer.Serialize(s);
                    string id = "11111111-2222-4333-8444-555555555555",
                        f = Path.Combine(dir, "pics.jsonl"),
                        named = "Saved `" + pic + "` and `" + txt + "` and `" + Path.Combine(dir, "none.png") + "`";
                    File.WriteAllText(
                        f,
                        "{\"type\":\"user\",\"uuid\":\""
                            + id
                            + "\",\"message\":{\"content\":[{\"type\":\"image\",\"source\":{\"data\":\"AQ==\"}},{\"type\":\"tool_result\",\"content\":[{\"type\":\"image\",\"source\":{\"data\":\"Ag==\"}}]},{\"type\":\"text\",\"text\":"
                            + J("see `" + other + "`")
                            + "}]}}\n{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":"
                            + J(named)
                            + "}]}}\n"
                    );
                    var l = PhoneChat.Read(f);
                    var p = l.Where(i => i.k == "pic").ToList();
                    if (p.Count != 3 || JsonSerializer.Serialize(l).Contains("AQ==") || p[2].x != "my shot.png" || p[2].p.Contains("shot"))
                        return false;
                    bool one = PhoneChat.Picture(f, p[0].p, out _)[0] == 1 && PhoneChat.Picture(f, p[1].p, out _)[0] == 2,
                        two = PhoneChat.Picture(f, p[2].p, out string got) == null && got == pic;
                    foreach (var k in new[] { "r" + id + "-9", "f" + new string('0', 32), "r", null, pic, p[0].p + "\n" })
                        if (PhoneChat.Picture(f, k, out string no) != null || no != null)
                            return false;
                    return one && two;
                }
            );
            T(
                "an iPhone photo is never saved as it is",
                () =>
                    PhoneFiles.Apple("a.HEIC")
                    && PhoneFiles.CleanName("IMG 1.HEIC") == "IMG-1.heic"
                    && PhoneFiles.Save("a.heic", new byte[] { 1 }) == null
            );
            T(
                "chat: the phone gets it, or a word that nothing changed; unknown session = nothing",
                () =>
                {
                    using (var p = new Phone())
                    {
                        if (!p.Login(k1, id1))
                            return false;
                        p.Send(new { t = "chat", id = 1 });
                        var a = p.Get().GetProperty("chat");
                        p.Send(
                            new
                            {
                                t = "chat",
                                id = 1,
                                have = "v1",
                            }
                        );
                        var b = p.Get().GetProperty("chat");
                        p.Send(new { t = "chat", id = 7 });
                        return a.GetProperty("ver").GetString() == "v1"
                            && b.GetProperty("same").GetBoolean()
                            && p.Get().GetProperty("chat").ValueKind == JsonValueKind.Null;
                    }
                }
            );
            T(
                "chat record: words and one line a step; no results, thoughts, helpers or notices",
                () =>
                {
                    string L(string type, string content, string more = "") =>
                        "{\"type\":\"" + type + "\"" + more + ",\"message\":{\"content\":" + content + "}}\n";
                    string rec =
                        L("user", "\"fix it\"")
                        + L("user", "\"<command-name>/clear</command-name>\"")
                        + L("user", "\"hidden\"", ",\"isMeta\":true")
                        + L(
                            "assistant",
                            "[{\"type\":\"thinking\",\"thinking\":\"SECRET1\"},{\"type\":\"text\",\"text\":\"On it\"},{\"type\":\"tool_use\",\"name\":\"Read\",\"input\":{\"file_path\":\"/a/b/c.js\"}}]"
                        )
                        + L("user", "[{\"type\":\"tool_result\",\"content\":\"SECRET2\"}]")
                        + L("assistant", "[{\"type\":\"text\",\"text\":\"SECRET3\"}]", ",\"isSidechain\":true")
                        + "{broken \"message\"\n"
                        + L("user", "[{\"type\":\"image\",\"source\":{\"data\":\"SECRET4\"}},{\"type\":\"text\",\"text\":\"see\"}]")
                        + L("assistant", "[{\"type\":\"tool_use\",\"name\":7,\"input\":[]}]");
                    var l = PhoneChat.Parse(rec);
                    string all = JsonSerializer.Serialize(l);
                    if (all.Contains("SECRET") || all.Contains("hidden") || all.Contains("command-name"))
                    {
                        Console.WriteLine(all);
                        return false;
                    }
                    string f = Path.Combine(dir, "rec.jsonl");
                    File.WriteAllText(
                        f,
                        string.Concat(
                            Enumerable.Repeat(L("assistant", "[{\"type\":\"text\",\"text\":\"" + new string('a', 9000) + "\"}]"), 300)
                        ) + "{\"type\":\"assistant\",\"message\":{\"content\":\"half a li"
                    );
                    var big = PhoneChat.Read(f);
                    return string.Join("|", l.Select(i => i.k + ":" + i.x)) == "me:fix it|ai:On it|step:c.js|note:Picture sent|me:see|step:"
                        && big.Count == PhoneChat.Most
                        && big.All(i => i.x.Length < PhoneChat.MaxText + 60)
                        && PhoneChat.Parse("").Count == 0;
                }
            );
            T(
                "the PC's key: kept over restarts, sealed, a damaged file gives a new one",
                () =>
                {
                    string Now()
                    {
                        using (var k = PhonePcKey.Load())
                            return Pub(k);
                    }
                    string a = Now();
                    bool same = Now() == a,
                        sealedFile =
                            !Encoding
                                .Latin1.GetString(File.ReadAllBytes(PhonePcKey.PathOverride))
                                .Contains("\u002a\u0086\u0048\u00ce\u003d");
                    var keep = File.ReadAllBytes(PhonePcKey.PathOverride);
                    File.WriteAllText(PhonePcKey.PathOverride, "junk");
                    bool fresh = Now() != a;
                    File.WriteAllBytes(PhonePcKey.PathOverride, keep);
                    return same && sealedFile && fresh && Now() == a;
                }
            );
            // links
            T(
                "free address: only an answer from this PC counts, never Cloudflare's own error pages",
                () => PhoneReach.Mine(421) && PhoneReach.Mine(200) && !new[] { 530, 502, 404, 403, 429, 301, 0 }.Any(PhoneReach.Mine)
            );
            T(
                "free address: only a real quick-tunnel name is taken from the helper's text",
                () =>
                    QuickLink.HostIn("INF |  https://calm-red-fox-9.trycloudflare.com   |") == "calm-red-fox-9.trycloudflare.com"
                    && QuickLink.HostIn("https://api.trycloudflare.com/tunnel") == null
                    && QuickLink.HostIn("https://a-b.trycloudflare.com.evil.example") == null
                    && QuickLink.HostIn("http://a-b.trycloudflare.com") == null
                    && QuickLink.HostIn(null) == null
            );
            T(
                "free address: a changed helper file is never started",
                () =>
                {
                    QuickLink.DirOverride = Path.Combine(dir, "tools");
                    Directory.CreateDirectory(QuickLink.DirOverride);
                    try
                    {
                        File.WriteAllText(QuickLink.Exe, "MZ");
                        bool a = false,
                            b = false;
                        try
                        {
                            new QuickLink(port).Start();
                        }
                        catch (InvalidDataException)
                        {
                            a = true;
                        }
                        using (var f = File.Create(QuickLink.Exe))
                            f.SetLength(QuickLink.Size);
                        try
                        {
                            new QuickLink(port).Start();
                        }
                        catch (InvalidDataException)
                        {
                            b = true;
                        }
                        return a && b;
                    }
                    finally
                    {
                        QuickLink.DirOverride = null;
                    }
                }
            );
            T(
                "own server: ssh gets fixed arguments; a login that looks like an option is refused",
                () =>
                {
                    var a = ServerLink.Args(47821, "me@example.com", null);
                    bool bad = true;
                    foreach (var x in new[] { "-oProxyCommand=calc", "a b", "me@-x", "me@h;calc", "me@h\n", "", null })
                        try
                        {
                            new ServerLink(1, x, "h");
                            bad = false;
                        }
                        catch (ArgumentException) { }
                    return bad
                        && a[^2] == "--"
                        && a[^1] == "me@example.com"
                        && a.Contains("127.0.0.1:47821:127.0.0.1:47821")
                        && a.Contains("StrictHostKeyChecking=yes")
                        && a.Contains("ForwardAgent=no")
                        && a.Contains("BatchMode=yes");
                }
            );
            T(
                "log: no names, keys or codes; strangers cannot flood it",
                () =>
                {
                    int Lines() => File.ReadAllLines(RemoteServer.AuditPath).Count(x => x.Contains("refused"));
                    int before = Lines();
                    for (int i = 0; i < 20; i++)
                        using (var p = new Phone())
                            p.Pair(k1, "not-a-code");
                    string log = File.ReadAllText(RemoteServer.AuditPath);
                    return Lines() - before <= 6
                        && !log.Contains("Test phone")
                        && !log.Contains(Convert.ToBase64String(k1.ExportSubjectPublicKeyInfo()))
                        && !log.Contains("not-a-code")
                        && !log.Contains("trycloudflare")
                        && log.Contains("paired device");
                }
            );
        }
        finally
        {
            srv.Stop("test over");
            RemoteStore.PathOverride = null;
            PhonePcKey.PathOverride = null;
            RemoteServer.AuditPathOverride = null;
            for (int i = 0; i < 10; i++)
                try
                {
                    Directory.Delete(dir, true);
                    break;
                }
                catch
                {
                    Thread.Sleep(300);
                }
        }
    }
}
