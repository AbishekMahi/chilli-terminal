using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

// The phone server. Off unless started from Chilli. Listens on 127.0.0.1 only; a link program (RemoteLink.cs) carries it to an
// https address. HTTP/1.1 with hard limits, and a WebSocket. Headers that a link adds about the visitor never give a right.
//   GET  /  /phone.js  /phone.css  /favicon.svg   the phone page (embedded in Chilli.exe, strict CSP)
//   GET  /api/ws      WebSocket: key exchange (RemoteCrypto.cs), then only encrypted messages: login or pair, list, screen,
//                     answer / reply (if allowed), forget
// Every request: Host must be 127.0.0.1:port, localhost:port or the link's host; the WebSocket also needs that Origin.
// See docs/PHONE-ANYWHERE-DESIGN.txt and docs/REMOTE-SECURITY.txt.
sealed class RemoteServer
{
    public interface IHost
    {
        Task<string> ListJson(); // [{id,title,state,...}] from the page
        Task<string> ScreenJson(int id, bool lite); // {id,lines,title,state,q} or null; lite: without the lines (the phone shows the chat)
        Task<string> ChatJson(int id, string have); // {id,ver,sid,items} | {id,same:true} | null; have = the version the phone holds
        string SaveFile(string name, byte[] data); // where it was put, or null
        Task<bool> Halt(int id); // Esc to a Claude that is working now; the page checks that right before
        Task<string> Picture(int id, string key); // one picture of the chat as a new, smaller jpeg (base64), or null

        // answers the question the phone saw (hash) with option n, or with text; the page checks again right before it
        // sends. ms: how long the answer is still good for; after that nothing may be sent any more.
        // "sent" | "typed" | "changed" | "late" | "unsure" | null (no answer in time)
        // files: paths SaveFile returned to this phone, put behind the text
        Task<string> Answer(int id, string hash, int n, string text, int ms, string[] files);

        // a plain shell, only with "Type commands in shells" on. The defaults refuse
        PhoneShell.Seen ShellSee(int id) => PhoneShell.Seen.Unknown;

        // "sent" or why not; commit runs the write only if this phone may still type
        Task<string> Shell(string device, PhoneShell.Ask ask, Func<Action, string> commit) => Task.FromResult("off");
        Task<List<string>> ShellHistory(int id) => Task.FromResult<List<string>>(null);
        Task<string> PictureSmall(int id, string key) => Picture(id, key); // for the chat; the large one on a tap

        // an older block of the chat, and one item's whole text; the position is the phone's word and is checked there
        Task<string> ChatOlderJson(int id, string sid, long before) => Task.FromResult<string>(null);
        Task<string> ChatFullJson(int id, string sid, long at, int n) => Task.FromResult<string>(null);
        // the chats with local models, only with that switch on. The defaults refuse
        Task<JsonObject> LocalRead(PhoneLocal.Ask ask) => Task.FromResult(PhoneLocal.No("off"));

        // files: paths SaveFile returned to this phone. commit runs the last step only if this phone may still do it; it gives
        // back what the step gave, or why it did not run. null = not known whether it happened
        Task<JsonObject> LocalWrite(PhoneLocal.Ask ask, string[] files, Func<Func<string>, string> commit) =>
            Task.FromResult(PhoneLocal.No("off"));
        void Changed(); // devices / connections changed (redraw Settings, sign)
        void Paired(string name); // tell the user that a phone was just paired
        void Stopped(RemoteServer s, string why); // after Stop, whoever called it
    }

    public const int MaxHead = 8192,
        MaxConnections = 16,
        MaxSockets = 4,
        MaxPerDevice = 2,
        MaxPerSecond = 10,
        MaxWsMessage = 8192;

    // tests shorten these; IdleMs is the longest silence of a connected phone (it asks every 4 s)
    internal int HeadMs = 10000,
        SendMs = 10000,
        IdleMs = 90000,
        WrongCodeMs = 500;

    // An answer names the screen it was given for (a number per connection). A screen is good for this long, counted by this
    // PC from the moment it was read: whoever carries the messages can hold them back, but not make an old answer count
    internal int ScreenMs = 15000;

    readonly IHost host;
    public readonly int Port;
    string tunnel;
    readonly bool temp;
    readonly ECDsa pcKey = PhonePcKey.Load();
    readonly string pcSpki;
    long offAt;
    readonly TcpListener listener;
    readonly CancellationTokenSource stop = new CancellationTokenSource();
    public readonly RemotePairing Pairing = new RemotePairing();
    readonly ConcurrentDictionary<WebSocket, RemoteDevice> sockets = new ConcurrentDictionary<WebSocket, RemoteDevice>();

    // the logged-in connections, to say goodbye to
    readonly ConcurrentDictionary<WebSocket, Line> lines = new ConcurrentDictionary<WebSocket, Line>();

    // open connections; paired = a phone that logged in. When all places are taken, the oldest one that has not logged in goes
    sealed class Conn
    {
        public TcpClient C;
        public volatile bool Paired;
    }

    readonly List<Conn> open = new List<Conn>();

    Conn Admit(TcpClient c)
    {
        Conn old = null,
            me = new Conn { C = c };
        lock (open)
        {
            if (open.Count >= MaxConnections)
            {
                old = open.Find(x => !x.Paired);
                if (old == null)
                    return null;
                open.Remove(old);
            }
            open.Add(me);
        }
        if (old != null)
            try
            {
                old.C.Close();
            }
            catch { }
        return me;
    }

    static readonly object auditLock = new object(),
        storeLock = new object();

    // Rights live in memory only, so "allow answers" always ends with this server. rightsLock is held while input is
    // written: once Remove / Make read-only / Stop has returned, nothing more from that phone reaches a session.
    static readonly object rightsLock = new object();
    readonly HashSet<string> answerers = new HashSet<string>();
    static readonly HashSet<string> removed = new HashSet<string>(); // stays cut off even if the device file cannot be saved

    // tempPhones: phones paired now are forgotten at the end (free address). minutes: automatic switch-off
    public RemoteServer(IHost h, int port, bool tempPhones, int minutes, bool sameAddress = false, TcpListener door = null)
    {
        host = h;
        Port = port;
        temp = tempPhones;
        pcSpki = PhoneCrypto.B64(pcKey.ExportSubjectPublicKeyInfo());
        offAt = Environment.TickCount64 + Math.Clamp(minutes, 1, 720) * 60000L;
        listener = door ?? new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true }; // no other program may share the port
        if (door == null)
            listener.Start(32);
        if (!sameAddress)
            DropPhones(); // left over from a crash
        Audit("phone access started on 127.0.0.1:" + port + ", at most " + Math.Clamp(minutes, 1, 720) + " min");
        _ = AcceptLoop();
        _ = OffTimer();
    }

    async Task OffTimer()
    {
        try
        {
            while (MsLeft > 0)
                await Task.Delay((int)Math.Min(5000, MsLeft), stop.Token);
            Stop("the time you set is over");
        }
        catch { }
    }

    internal void OffIn(int ms)
    {
        offAt = Environment.TickCount64 + ms;
    } // tests only

    public long MsLeft
    {
        get { return Math.Max(0, offAt - Environment.TickCount64); }
    } // counts while the PC sleeps

    internal static void DropPhones()
    {
        try
        {
            if (Devices().Exists(d => d.temp))
                UpdateDevices(l => l.RemoveAll(d => d.temp));
        }
        catch { }
    }

    // the address the link got; null while there is none
    // the free address outlives this run (RemoteHost.cs keeps it): its phones stay paired, without any right to answer
    public volatile bool KeepPhones;
    public TcpListener Door
    {
        get { return listener; }
    }

    public void CloseDoor()
    {
        try
        {
            listener.Stop();
        }
        catch { }
    }

    public string Tunnel
    {
        get { return Volatile.Read(ref tunnel); }
        set { Volatile.Write(ref tunnel, value); }
    }

    // what the QR code holds: the PC key's fingerprint and the one-time code, in the part no server gets
    public string PairLink(string code)
    {
        return (Tunnel != null ? "https://" + Tunnel : "http://127.0.0.1:" + Port)
            + "/#"
            + PhoneCrypto.Pin(Convert.FromBase64String(pcSpki))
            + "."
            + code;
    }

    public bool Running
    {
        get { return !stop.IsCancellationRequested; }
    }

    public List<object> Connected()
    {
        var l = new List<object>();
        foreach (var kv in sockets)
            l.Add(new { id = kv.Value.id, name = kv.Value.name });
        return l;
    }

    public bool AnyAnswering()
    {
        foreach (var kv in sockets)
            if (CanAnswer(kv.Value.id))
                return true;
        return false;
    }

    // "Type commands in shells": off at every start, gone with Stop, and only the window's page sets it
    bool shells;

    public bool ShellsOn
    {
        get
        {
            lock (rightsLock)
                return shells && Running;
        }
    }

    public void SetShells(bool on)
    {
        lock (rightsLock)
            shells = on && Running;
    }

    // the last step before a phone's keys reach a shell: nothing can take the right away while it writes
    internal string Commit(string id, int lockAt, long seenAt, Action write)
    {
        lock (rightsLock)
        {
            if (!Running || removed.Contains(id) || (NeedPass && LockNo != lockAt) || !Unlocked(id))
                return "not_allowed";
            if (!shells)
                return "off";
            if (Environment.TickCount64 - seenAt > ScreenMs)
                return "late";
            write();
            return null;
        }
    }

    // "Chats with models on this computer": off at every start, gone with Stop, and only the window's page sets it
    bool locals;
    internal int LocalMs = 5000, // a write of a phone counts for this long
        LocalWaitMs = 7000;

    public bool LocalsOn
    {
        get
        {
            lock (rightsLock)
                return locals && Running;
        }
    }

    public void SetLocals(bool on)
    {
        lock (rightsLock)
            locals = on && Running;
    }

    // the last step of a phone's change: nothing can take the right away while it runs
    internal string CommitLocal(string id, int lockAt, long askedAt, Func<string> act)
    {
        lock (rightsLock)
        {
            if (!CanAnswer(id) || !Known(id) || (NeedPass && LockNo != lockAt) || !Unlocked(id))
                return "not_allowed";
            if (!locals)
                return "off";
            if (Environment.TickCount64 - askedAt > LocalMs)
                return "late";
            return act();
        }
    }

    public bool CanAnswer(string id)
    {
        lock (rightsLock)
            return Running && id != null && answerers.Contains(id) && !removed.Contains(id);
    }

    public void SetAnswering(string id, bool on)
    {
        lock (rightsLock)
        {
            if (on && Running && Known(id))
                answerers.Add(id);
            else
                answerers.Remove(id ?? "");
        }
    }

    // ---- the password: after pairing or typing it a phone stays unlocked while connected and PauseMs after that ----
    public bool NeedPass;
    internal int PauseMs = 5 * 60000,
        PassMs = 120000,
        WrongPassMs = 1000;
    const int PassTries = 5,
        PairTries = 3;
    readonly Dictionary<string, long> unlocked = new Dictionary<string, long>();
    static readonly Dictionary<string, int> wrongPass = new Dictionary<string, int>();

    bool Unlocked(string id)
    {
        if (!NeedPass)
            return true;
        lock (unlocked)
            return unlocked.TryGetValue(id, out long until) && Environment.TickCount64 < until;
    }

    int lockNo; // goes up with every "lock all": a login that began before it does not count any more
    int LockNo
    {
        get
        {
            lock (unlocked)
                return lockNo;
        }
    }

    bool Unlock(string id, int ms, int no)
    {
        lock (unlocked)
        {
            if (no != lockNo)
                return false;
            unlocked[id] = Environment.TickCount64 + ms;
            wrongPass.Remove(id);
            return true;
        }
    }

    void Lock(string id)
    {
        lock (unlocked)
            unlocked.Remove(id);
    }

    // a new password, or "lock all": every phone has to type it again
    public void LockAll()
    {
        lock (unlocked)
        {
            lockNo++;
            unlocked.Clear();
        }
        DisconnectAll();
    }

    // asks the phone until it is right. id null = a phone that is being paired. false = too many wrong ones, or it left
    async Task<bool> AskPass(Line line, string id)
    {
        int no = LockNo;
        for (int i = 0; ; i++)
        {
            int wrong = i;
            if (id != null)
                lock (unlocked)
                    wrongPass.TryGetValue(id, out wrong); // counted over all its connections
            int left = (id == null ? PairTries : PassTries) - wrong;
            if (left <= 0)
            {
                if (id != null)
                {
                    Remove(id, this);
                    Audit("device " + id + " removed: too many wrong passwords");
                    host.Changed();
                }
                return false;
            }
            await line.Write(
                new
                {
                    t = "pass",
                    left,
                    wrong = i > 0,
                }
            );
            using (var d = await line.Read(PassMs))
            {
                if (d == null || Str(d.RootElement, "t") != "pass")
                    return false;
                string p = Str(d.RootElement, "p");
                // counted before it is checked: hanging up early or many connections at once give no extra tries
                if (id != null)
                    lock (unlocked)
                    {
                        wrongPass.TryGetValue(id, out int w);
                        if (w >= PassTries)
                            continue;
                        wrongPass[id] = w + 1;
                    }
                if (await Task.Run(() => PhonePass.Check(p)))
                {
                    if (id != null)
                        lock (unlocked)
                            wrongPass.Remove(id);
                    return id != null ? Unlock(id, 60000, no) : no == LockNo;
                }
            }
            AuditRefusal(id == null ? "pairing: wrong password" : "device " + id + ": wrong password");
            await Task.Delay(WrongPassMs, stop.Token);
        }
    }

    static bool Known(string id)
    {
        return Devices().Exists(d => d.id == id);
    }

    // cut a phone off at once, then forget it on disk. false = cut off, but the list could not be saved: then the whole
    // list is deleted (all phones pair again) rather than leaving the removed one in it
    public static bool Remove(string id, RemoteServer running)
    {
        if (id == null)
            return true;
        lock (rightsLock)
        {
            removed.Add(id);
            running?.answerers.Remove(id);
        }
        running?.DisconnectDevice(id);
        try
        {
            UpdateDevices(l => l.RemoveAll(d => d.id == id));
            return true;
        }
        catch
        {
            try
            {
                lock (storeLock)
                    RemoteStore.Wipe();
            }
            catch { }
            return false;
        }
    }

    // Phones are told why, inside the encrypted channel, so they do not take it for a bad network. Never waits long
    void Bye()
    {
        var all = lines.Values.Where(l => l.WantsBye).ToList(); // the page asks for it at login
        if (all.Count == 0)
            return;
        try
        {
            if (Task.Run(() => Task.WhenAll(all.Select(l => l.Write(new { t = "bye", why = "stopped" })))).Wait(500))
                Thread.Sleep(100); // on its way before the connection is cut
        }
        catch { }
    }

    int stopping;

    public void Stop(string why)
    {
        if (stop.IsCancellationRequested || Interlocked.Exchange(ref stopping, 1) == 1)
            return;
        // the rights go first
        lock (rightsLock)
        {
            answerers.Clear();
            shells = locals = false;
        }
        Bye();
        stop.Cancel();
        if (!KeepPhones)
            CloseDoor(); // else the port stays held: the host takes Door over, or closes it
        DisconnectAll();
        Pairing.Cancel();
        if (temp && !KeepPhones)
            DropPhones();
        Audit("phone access stopped (" + why + ")");
        host.Stopped(this, why);
    }

    public void DisconnectAll()
    {
        foreach (var ws in sockets.Keys)
            Close(ws, "disconnected");
    }

    public void DisconnectDevice(string id)
    {
        foreach (var kv in sockets)
            if (kv.Value.id == id)
                Close(kv.Key, "revoked");
    }

    static void Close(WebSocket ws, string why)
    {
        try
        {
            ws.Abort();
        }
        catch { }
    }

    // ---------------- devices (DPAPI-sealed file) ----------------
    public static List<RemoteDevice> Devices()
    {
        List<RemoteDevice> l;
        lock (storeLock)
            l = RemoteStore.Load();
        lock (rightsLock)
            l.RemoveAll(d => removed.Contains(d.id));
        return l;
    }

    public static void UpdateDevices(Action<List<RemoteDevice>> f)
    {
        lock (storeLock)
        {
            var l = RemoteStore.Load();
            f(l);
            RemoteStore.Save(l);
        }
    }

    // ---------------- audit (no codes, keys, names, addresses or typed text) ----------------
    public static string AuditPathOverride; // tests only
    public static string AuditPath
    {
        get { return AuditPathOverride ?? Path.Combine(Profile.LocalDir, "remote-audit.log"); }
    }

    public static void Audit(string line)
    {
        try
        {
            lock (auditLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AuditPath));
                var fi = new FileInfo(AuditPath);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    File.Copy(AuditPath, AuditPath + ".old", true);
                    File.WriteAllText(AuditPath, "");
                }
                File.AppendAllText(
                    AuditPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + TextClean.Clean(line, 300) + Environment.NewLine
                );
            }
        }
        catch { }
    }

    // refusals a stranger can cause: 5 a minute are written, so they cannot push the useful lines out of the log
    int refusals;
    DateTime refusalsFrom;

    void AuditRefusal(string line)
    {
        lock (auditLock)
        {
            var t = DateTime.UtcNow;
            if (Math.Abs((t - refusalsFrom).TotalSeconds) >= 60)
            {
                refusalsFrom = t;
                refusals = 0;
            }
            if (++refusals > 5)
            {
                if (refusals == 6)
                    Audit("more refusals in this minute are not listed");
                return;
            }
        }
        Audit(line);
    }

    // ---------------- HTTP ----------------
    async Task AcceptLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient c;
            Conn me = null;
            try
            {
                c = await listener.AcceptTcpClientAsync(stop.Token);
            }
            catch
            {
                if (stop.IsCancellationRequested)
                    break;
                await Task.Delay(100);
                continue;
            }
            if (!IPAddress.IsLoopback(((IPEndPoint)c.Client.RemoteEndPoint).Address) || (me = Admit(c)) == null)
            {
                try
                {
                    c.Close();
                }
                catch { }
                continue;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await Serve(me);
                }
                catch { }
                finally
                {
                    lock (open)
                        open.Remove(me);
                    try
                    {
                        c.Close();
                    }
                    catch { }
                }
            });
        }
    }

    sealed class Req
    {
        public string Method,
            Path;
        public Dictionary<string, string> H = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Rest;
    }

    static async Task<Req> ReadHead(Stream s, CancellationToken ct)
    {
        var buf = new byte[MaxHead];
        int n = 0;
        while (n < buf.Length)
        {
            int r = await s.ReadAsync(buf, n, buf.Length - n, ct);
            if (r <= 0)
                return null;
            n += r;
            int end = IndexOf(buf, n, "\r\n\r\n");
            if (end < 0)
                continue;
            var text = Encoding.ASCII.GetString(buf, 0, end).Split("\r\n");
            var first = text[0].Split(' ');
            if (first.Length != 3 || !first[2].StartsWith("HTTP/1."))
                return null;
            var q = new Req { Method = first[0], Path = first[1] };
            for (int i = 1; i < text.Length; i++)
            {
                int c = text[i].IndexOf(':');
                if (c <= 0)
                    return null;
                string k = text[i].Substring(0, c).Trim(),
                    v = text[i].Substring(c + 1).Trim();
                if (q.H.ContainsKey(k))
                {
                    if (
                        k.Equals("host", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("origin", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("content-length", StringComparison.OrdinalIgnoreCase)
                    )
                        return null;
                    q.H[k] += ", " + v;
                }
                else
                    q.H[k] = v;
            }
            if (q.H.ContainsKey("Transfer-Encoding"))
                return null; // no chunked bodies: only Content-Length counts
            q.Rest = new byte[n - end - 4];
            Buffer.BlockCopy(buf, end + 4, q.Rest, 0, q.Rest.Length);
            return q;
        }
        return null; // head larger than 8 KiB
    }

    static int IndexOf(byte[] b, int n, string pat)
    {
        var p = Encoding.ASCII.GetBytes(pat);
        for (int i = 0; i + p.Length <= n; i++)
        {
            int j = 0;
            while (j < p.Length && b[i + j] == p[j])
                j++;
            if (j == p.Length)
                return i;
        }
        return -1;
    }

    const string NoWorker =
        "self.addEventListener('install',()=>self.skipWaiting());self.addEventListener('activate',e=>e.waitUntil(self.registration.unregister().then(()=>self.clients.matchAll({type:'window'})).then(l=>l.forEach(c=>c.navigate(c.url)))));";
    const string Csp =
        "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' blob:; font-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    static async Task Send(Stream s, int code, string type, byte[] body, CancellationToken ct, string extra = "")
    {
        string reason =
            code == 200 ? "OK"
            : code == 400 ? "Bad Request"
            : code == 401 ? "Unauthorized"
            : code == 403 ? "Forbidden"
            : code == 404 ? "Not Found"
            : code == 405 ? "Method Not Allowed"
            : code == 413 ? "Payload Too Large"
            : code == 421 ? "Misdirected Request"
            : code == 429 ? "Too Many Requests"
            : "Error";
        var h =
            "HTTP/1.1 "
            + code
            + " "
            + reason
            + "\r\nContent-Type: "
            + type
            + "\r\nContent-Length: "
            + body.Length
            + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\nCross-Origin-Opener-Policy: same-origin\r\nCross-Origin-Resource-Policy: same-origin\r\nContent-Security-Policy: "
            + Csp
            + "\r\n"
            + extra
            + "Connection: close\r\n\r\n";
        var hb = Encoding.ASCII.GetBytes(h);
        await s.WriteAsync(hb, 0, hb.Length, ct);
        if (body.Length > 0)
            await s.WriteAsync(body, 0, body.Length, ct);
        await s.FlushAsync(ct);
    }

    static byte[] Resource(string name)
    {
        using (var st = typeof(RemoteServer).Assembly.GetManifestResourceStream("phone/" + name))
        {
            if (st == null)
                return null;
            var ms = new MemoryStream();
            st.CopyTo(ms);
            return ms.ToArray();
        }
    }

    async Task Serve(Conn me)
    {
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
        {
            var s = me.C.GetStream();
            cts.CancelAfter(HeadMs); // the whole request must arrive within 10 s
            var q = await ReadHead(s, cts.Token);
            using var answer = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            answer.CancelAfter(HeadMs + SendMs); // and a client that does not read its answer is dropped
            if (q == null)
            {
                await Send(s, 400, "text/plain", Encoding.ASCII.GetBytes("bad request"), answer.Token);
                return;
            }
            if (!RemoteCore.HostOk(q.H.TryGetValue("Host", out var hh) ? hh : null, Port, Tunnel))
            {
                await Send(s, 421, "text/plain", Encoding.ASCII.GetBytes("wrong host"), answer.Token);
                return;
            }
            string path = q.Path;
            int qi = path.IndexOf('?');
            if (qi >= 0)
                path = path.Substring(0, qi);
            // Another program may have had this port while Chilli was off and left a service worker (a page helper that keeps
            // answering) in the phone's browser. Its update check always comes here: hand it one that removes itself.
            if (q.Method == "GET" && q.H.TryGetValue("Service-Worker", out _))
            {
                await Send(s, 200, "text/javascript; charset=utf-8", Encoding.ASCII.GetBytes(NoWorker), answer.Token);
                return;
            }
            if (
                q.Method == "GET"
                && (
                    path == "/"
                    || path == "/phone.js"
                    || path == "/core.js"
                    || path == "/text.js"
                    || path == "/phone.css"
                    || path == "/favicon.svg"
                    || path == "/symbols.woff2"
                )
            )
            {
                string file = path == "/" ? "index.html" : path.Substring(1);
                var b = Resource(file);
                if (b == null)
                {
                    await Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("not found"), answer.Token);
                    return;
                }
                await Send(
                    s,
                    200,
                    file.EndsWith(".js") ? "text/javascript; charset=utf-8"
                        : file.EndsWith(".css") ? "text/css; charset=utf-8"
                        : file.EndsWith(".svg") ? "image/svg+xml"
                        : file.EndsWith(".woff2") ? "font/woff2"
                        : "text/html; charset=utf-8",
                    b,
                    answer.Token
                );
                return;
            }
            bool originOk = RemoteCore.OriginOk(q.H.TryGetValue("Origin", out var og) ? og : null, Port, Tunnel);
            if (
                path == "/api/ws"
                && q.Method == "GET"
                && q.H.TryGetValue("Upgrade", out var up)
                && up.Equals("websocket", StringComparison.OrdinalIgnoreCase)
            )
            {
                if (!originOk)
                {
                    await Send(s, 403, "text/plain", Encoding.ASCII.GetBytes("wrong origin"), answer.Token);
                    return;
                }
                if (
                    !q.H.TryGetValue("Sec-WebSocket-Key", out var key)
                    || key.Length > 64
                    || !q.H.TryGetValue("Sec-WebSocket-Version", out var ver)
                    || ver != "13"
                )
                {
                    await Send(s, 400, "text/plain", Encoding.ASCII.GetBytes("bad websocket request"), answer.Token);
                    return;
                }
                if (sockets.Count >= MaxSockets)
                {
                    await Send(s, 429, "text/plain", Encoding.ASCII.GetBytes("too many phones connected"), answer.Token);
                    return;
                }
                string accept = Convert.ToBase64String(
                    SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"))
                );
                var hs = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: "
                        + accept
                        + "\r\n\r\n"
                );
                await s.WriteAsync(hs, 0, hs.Length, answer.Token);
                using (
                    var ws = WebSocket.CreateFromStream(
                        s,
                        new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(30) }
                    )
                )
                    await Socket(ws, og, me);
                return;
            }
            await Send(s, 404, "text/plain", Encoding.ASCII.GetBytes("not found"), answer.Token);
        }
    }

    // ---------------- WebSocket ----------------
    // one whole message; null = closed, too large or the wrong kind
    static async Task<byte[]> Receive(WebSocket ws, WebSocketMessageType type, CancellationToken ct, int max = MaxWsMessage)
    {
        var buf = new byte[max];
        int n = 0;
        while (true)
        {
            var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf, n, buf.Length - n), ct);
            if (r.MessageType != type)
                return null;
            n += r.Count;
            if (r.EndOfMessage)
                return buf[..n];
            if (n >= buf.Length)
                return null;
        }
    }

    async Task<byte[]> Next(WebSocket ws, WebSocketMessageType type, int ms, int max = MaxWsMessage)
    {
        using (var c = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
        {
            c.CancelAfter(ms);
            return await Receive(ws, type, c.Token, max);
        }
    }

    async Task Raw(WebSocket ws, byte[] b, WebSocketMessageType type)
    {
        using (var c = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
        {
            c.CancelAfter(SendMs);
            await ws.SendAsync(new ArraySegment<byte>(b), type, true, c.Token);
        }
    }

    // the encrypted connection of one phone
    sealed class Line : IDisposable
    {
        public WebSocket Ws;
        public RemoteServer S;
        public string Transcript;
        public bool WantsBye;
        public PhoneCrypto.Half In,
            Out;

        public async Task<JsonDocument> Read(int ms, int max = MaxWsMessage)
        {
            var b = await S.Next(Ws, WebSocketMessageType.Binary, ms, max);
            return b == null ? null : JsonDocument.Parse(In.Open(b));
        }

        public Task Write(object o)
        {
            return Write(JsonSerializer.SerializeToUtf8Bytes(o));
        }

        // one message at a time: each has its number, and a goodbye can come while an answer is on its way
        readonly SemaphoreSlim turn = new SemaphoreSlim(1, 1);

        public async Task Write(byte[] json)
        {
            await turn.WaitAsync().ConfigureAwait(false);
            try
            {
                await S.Raw(Ws, Out.Seal(json), WebSocketMessageType.Binary).ConfigureAwait(false);
            }
            finally
            {
                turn.Release();
            }
        }

        public void Dispose()
        {
            In?.Dispose();
            Out?.Dispose();
        }
    }

    static string Str(JsonElement r, string k)
    {
        return r.ValueKind == JsonValueKind.Object && r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
    }

    sealed class Upload
    {
        public string Name;
        public byte[] Data;
        public int Got;
    }

    const int MaxPart = 180 * 1024; // one piece of a file (96 KB) as text; only while a file is on its way

    // the files a message names; null = one of them is not from this phone
    static string[] Pick(JsonElement r, Dictionary<string, string> files)
    {
        if (!r.TryGetProperty("files", out var f))
            return new string[0];
        if (f.ValueKind != JsonValueKind.Array || f.GetArrayLength() > PhoneFiles.MaxPerMessage)
            return null;
        var l = new List<string>();
        foreach (var x in f.EnumerateArray())
        {
            if (x.ValueKind != JsonValueKind.String || !files.TryGetValue(x.GetString(), out var p))
                return null;
            l.Add(p);
        }
        return l.ToArray();
    }

    static int Int(JsonElement r, string k)
    {
        return
            r.ValueKind == JsonValueKind.Object
            && r.TryGetProperty(k, out var v)
            && v.ValueKind == JsonValueKind.Number
            && v.TryGetInt32(out int n)
            ? n
            : 0;
    }

    async Task<Line> Exchange(WebSocket ws, string origin)
    {
        var b = await Next(ws, WebSocketMessageType.Text, HeadMs);
        if (b == null)
            return null;
        string ePhone;
        using (var d = JsonDocument.Parse(b))
        {
            if (Int(d.RootElement, "v") != PhoneCrypto.Version)
                return null;
            ePhone = Str(d.RootElement, "e");
        }
        using (var theirs = PhoneCrypto.ReadPoint(ePhone))
        using (var mine = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256))
        {
            string ePc = PhoneCrypto.WritePoint(mine),
                t = PhoneCrypto.Transcript(origin, ePhone, ePc, pcSpki);
            byte[] sig;
            lock (pcKey)
                sig = PhoneCrypto.SignPc(pcKey, t);
            var (up, down) = PhoneCrypto.Keys(mine, theirs, t);
            await Raw(
                ws,
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        e = ePc,
                        k = pcSpki,
                        sig = PhoneCrypto.B64(sig),
                    }
                ),
                WebSocketMessageType.Text
            );
            return new Line
            {
                Ws = ws,
                S = this,
                Transcript = t,
                In = new PhoneCrypto.Half(up),
                Out = new PhoneCrypto.Half(down),
            };
        }
    }

    // the first encrypted message: log in or pair. null = refused (the phone was told why)
    async Task<RemoteDevice> Enter(Line line)
    {
        using (var d = await line.Read(HeadMs))
        {
            if (d == null)
                return null;
            var r = d.RootElement;
            string t = Str(r, "t"),
                sig = Str(r, "sig");
            if (t == "login")
            {
                string id = Str(r, "id");
                var dev = id == null ? null : Devices().Find(x => x.id == id);
                if (dev != null && RemoteCore.SignatureOk(dev.key, PhoneCrypto.PhoneText(line.Transcript, id), sig))
                {
                    line.WantsBye = r.TryGetProperty("bye", out var bv) && bv.ValueKind == JsonValueKind.True;
                    if (d.RootElement.TryGetProperty("lock", out var lk) && lk.ValueKind == JsonValueKind.True)
                        Lock(id); // locked on the phone while it had no connection
                    if (Unlocked(id) || await AskPass(line, id))
                        return dev;
                    await line.Write(new { t = "refused", why = Known(id) ? "pass" : "unknown" });
                    return null;
                }
                AuditRefusal("login refused: not a paired phone");
                await line.Write(new { t = "refused", why = "unknown" });
                return null;
            }
            if (t != "pair")
                return null;
            string key = RemoteCore.CleanKey(Str(r, "key"));
            if (key == null || !RemoteCore.SignatureOk(key, PhoneCrypto.PhoneText(line.Transcript, "pair"), sig))
            {
                await line.Write(new { t = "refused", why = "bad" });
                return null;
            }
            string res = Pairing.Try(Str(r, "code"));
            if (res != "ok")
            {
                AuditRefusal("pairing refused: " + res);
                if (res == "wrong")
                    await Task.Delay(WrongCodeMs, stop.Token); // belongs to the connection: hanging up does not end it
                await line.Write(new { t = "refused", why = "code" });
                return null;
            }
            // the code is used up: with a wrong password nothing is saved and a new code is needed
            int lockAt = LockNo;
            if (NeedPass && !await AskPass(line, null))
            {
                await line.Write(new { t = "refused", why = "pass" });
                return null;
            }
            var nd = new RemoteDevice
            {
                id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(),
                name = RemoteCore.CleanName(Str(r, "name")),
                key = key,
                temp = temp,
                created = DateTime.UtcNow.ToString("o"),
            };
            bool full = false,
                saved = true;
            try
            {
                UpdateDevices(l =>
                {
                    full = l.Count >= RemoteCore.MaxDevices;
                    if (!full)
                        l.Add(nd);
                });
            }
            catch
            {
                saved = false;
            }
            if (full || !saved)
            {
                Audit("pairing refused: " + (full ? "too many phones" : "the device list could not be saved"));
                host.Changed();
                await line.Write(new { t = "refused", why = full ? "full" : "save" });
                return null;
            }
            if (NeedPass)
                Unlock(nd.id, 60000, lockAt);
            Audit("paired device " + nd.id + ", look only");
            host.Paired(nd.name);
            await line.Write(new { t = "paired", nd.id });
            return nd;
        }
    }

    // before a shell request reaches the window: the switch, a number used once, a screen seen just now
    internal static string ShellRefusal(bool on, long n, ref long last, long age, int screenMs)
    {
        if (!on)
            return "off";
        if (n <= last)
            return "replay";
        last = n;
        return age > screenMs ? "late" : null;
    }

    // the terminal's lines get a version; a phone that has them already gets "same" instead of all of them again
    internal static string SameLines(string json, string have)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || o["lines"] is not JsonArray lines)
                return json;
            string ver = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lines.ToJsonString())), 0, 8);
            if (have == ver)
            {
                o.Remove("lines");
                o["same"] = true;
            }
            o["ver"] = ver;
            return o.ToJsonString();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    async Task Socket(WebSocket ws, string origin, Conn me)
    {
        Line line = null;
        RemoteDevice dev;
        bool locked = false;
        int lockAt = LockNo;
        try
        {
            line = await Exchange(ws, origin);
            dev = line == null ? null : await Enter(line);
        }
        catch
        {
            line?.Dispose();
            return;
        }
        if (dev == null)
        {
            line?.Dispose();
            try
            {
                using (var c = new CancellationTokenSource(SendMs))
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", c.Token);
            }
            catch { }
            return;
        }
        lock (sockets)
        {
            int mine = 0;
            foreach (var x in sockets.Values)
                if (x.id == dev.id)
                    mine++;
            if (sockets.Count >= MaxSockets || mine >= MaxPerDevice)
            {
                line.Dispose();
                return;
            }
            sockets[ws] = dev;
            me.Paired = true;
        }
        try
        {
            if (!Running || !Known(dev.id))
                return; // removed or stopped while it was logging in (both close only what is in the table)
            Audit("device " + dev.id + " connected" + (CanAnswer(dev.id) ? ", may answer" : ", look only"));
            UpdateDevices(l =>
            {
                var d = l.Find(x => x.id == dev.id);
                if (d != null)
                    d.lastSeen = DateTime.UtcNow.ToString("o");
            });
            host.Changed();
            if (NeedPass && (!Unlocked(dev.id) || !Unlock(dev.id, int.MaxValue, lockAt)))
                return; // as long as it is connected
            int count = 0;
            long window = Environment.TickCount64;
            int number = 0;
            var shown = new Dictionary<int, (int id, long at)>(); // the screens this phone may still answer
            Upload up = null;
            long lastLocal = 0;
            bool sawChats = false;
            long lastShell = 0; // each request of a shell has a higher number than the one before: none counts twice
            var files = new Dictionary<string, string>(); // the file on its way, and those that arrived: key -> path. Keys mean nothing to other phones
            await line.Write(
                new
                {
                    t = "hello",
                    name = dev.name,
                    can = CanAnswer(dev.id),
                }
            );
            lines[ws] = line;
            while (ws.State == WebSocketState.Open && Running)
            {
                using (var d = await line.Read(IdleMs, up == null ? MaxWsMessage : MaxPart))
                {
                    if (d == null)
                        break;
                    // more than 10 messages in a second wait for the next one, so a phone cannot keep the window busy
                    long spent = Environment.TickCount64 - window;
                    if (spent >= 1000)
                    {
                        window = Environment.TickCount64;
                        count = 0;
                    }
                    else if (count >= MaxPerSecond)
                    {
                        await Task.Delay((int)(1000 - spent), stop.Token);
                        window = Environment.TickCount64;
                        count = 0;
                    }
                    count++;
                    if (!Known(dev.id) || Volatile.Read(ref stopping) == 1)
                        break; // removed or expired since connecting, or Stop was pressed
                    var r = d.RootElement;
                    string t = Str(r, "t");
                    if (t == "chat")
                    {
                        string have = Str(r, "have");
                        if (have != null && have.Length > 80)
                            have = null;
                        string j = await host.ChatJson(Int(r, "id"), have);
                        if (!Known(dev.id))
                            break;
                        await line.Write(
                            Encoding.UTF8.GetBytes("{\"t\":\"chat\",\"id\":" + Int(r, "id") + ",\"chat\":" + (j ?? "null") + "}")
                        );
                    }
                    else if (t == "older" || t == "full")
                    {
                        int id = Int(r, "id"),
                            n = Int(r, "i");
                        string sid = Str(r, "sid");
                        long at =
                            r.TryGetProperty(t == "older" ? "before" : "a", out var bv)
                            && bv.ValueKind == JsonValueKind.Number
                            && bv.TryGetInt64(out long v)
                                ? v
                                : -1;
                        string j = null;
                        if (Guid.TryParse(sid, out _) && at >= 0 && at < 1L << 53 && n >= 0 && n < 10000)
                            j = t == "older" ? await host.ChatOlderJson(id, sid, at) : await host.ChatFullJson(id, sid, at, n);
                        if (!Known(dev.id))
                            break;
                        await line.Write(
                            Encoding.UTF8.GetBytes(
                                "{\"t\":\"" + t + "\",\"id\":" + id + ",\"a\":" + at + ",\"i\":" + n + ",\"chat\":" + (j ?? "null") + "}"
                            )
                        );
                    }
                    else if (t == "stop")
                    {
                        Task<bool> go = null;
                        int id = Int(r, "id");
                        lock (rightsLock)
                            if (CanAnswer(dev.id))
                                go = host.Halt(id);
                        bool ok = go != null && await go;
                        Audit("device " + dev.id + " stop: " + (ok ? "sent" : "not sent"));
                        await line.Write(
                            new
                            {
                                t = "stopped",
                                id,
                                ok,
                            }
                        );
                    }
                    else if (t == "pic")
                    { // nothing in a picture can be masked: only for a phone that may answer, checked again when the picture is there
                        string key = Str(r, "key"),
                            data = null;
                        int id = Int(r, "id");
                        if (key == null || !System.Text.RegularExpressions.Regex.IsMatch(key, @"\A[rf][0-9a-f-]{1,60}\z"))
                            key = null;
                        if (key != null && CanAnswer(dev.id))
                        {
                            try
                            {
                                data =
                                    r.TryGetProperty("small", out var sv) && sv.ValueKind == JsonValueKind.True
                                        ? await host.PictureSmall(id, key)
                                        : await host.Picture(id, key);
                            }
                            catch { }
                        }
                        if (!Known(dev.id))
                            break;
                        if (!CanAnswer(dev.id))
                            data = null;
                        if (data != null)
                            Audit("device " + dev.id + " saw a picture");
                        await line.Write(
                            new
                            {
                                t = "pic",
                                id,
                                key,
                                data,
                            }
                        );
                    }
                    else if (t == "file")
                    { // a phone that may only look cannot leave anything on this PC
                        up = null;
                        string name = PhoneFiles.CleanName(Str(r, "name"));
                        int size = Int(r, "size");
                        string why =
                            !CanAnswer(dev.id) ? "not_allowed"
                            : name == null ? "kind"
                            : size < 1 || size > PhoneFiles.MaxBytes ? "size"
                            : files.Count >= 40 ? "many"
                            : null;
                        if (why != null)
                            Audit("device " + dev.id + " file refused: " + why);
                        if (why == null)
                            up = new Upload { Name = name, Data = new byte[size] };
                        await line.Write(
                            new
                            {
                                t = "file",
                                ok = why == null,
                                why,
                            }
                        );
                    }
                    else if (t == "part")
                    {
                        byte[] part = null;
                        try
                        {
                            part = Convert.FromBase64String(Str(r, "d") ?? "");
                        }
                        catch (FormatException) { }
                        if (up == null)
                            continue;
                        if (part == null || part.Length == 0 || up.Got + part.Length > up.Data.Length || !CanAnswer(dev.id))
                        {
                            up = null;
                            await line.Write(
                                new
                                {
                                    t = "file",
                                    ok = false,
                                    why = CanAnswer(dev.id) ? "broken" : "not_allowed",
                                }
                            );
                            continue;
                        }
                        Buffer.BlockCopy(part, 0, up.Data, up.Got, part.Length);
                        up.Got += part.Length;
                        if (up.Got < up.Data.Length)
                        {
                            await line.Write(new { t = "part", got = up.Got });
                            continue;
                        }
                        string path = null;
                        try
                        {
                            path = host.SaveFile(up.Name, up.Data);
                        }
                        catch { }
                        bool apple = PhoneFiles.Apple(up.Name);
                        up = null;
                        if (path == null)
                        {
                            Audit("device " + dev.id + " file: not saved");
                            await line.Write(
                                new
                                {
                                    t = "file",
                                    ok = false,
                                    why = apple ? "heic" : "save",
                                }
                            );
                            continue;
                        }
                        string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
                        files[key] = path;
                        Audit("device " + dev.id + " sent a file");
                        await line.Write(
                            new
                            {
                                t = "file",
                                ok = true,
                                key,
                            }
                        );
                    }
                    else if (t == "list" || t == "screen")
                    {
                        string nr = "";
                        long now = Environment.TickCount64;
                        if (t == "screen")
                        {
                            foreach (var x in shown.Where(x => now - x.Value.at > ScreenMs).Select(x => x.Key).ToList())
                                shown.Remove(x);
                            shown[++number] = (Int(r, "id"), now);
                            nr = ",\"s\":" + number;
                        }
                        string j =
                            t == "list"
                                ? await host.ListJson()
                                : await host.ScreenJson(
                                    Int(r, "id"),
                                    r.TryGetProperty("lite", out var lt) && lt.ValueKind == JsonValueKind.True
                                );
                        if (t == "screen" && j != null)
                            j = SameLines(j, Str(r, "have"));
                        string shell = "";
                        if (t == "screen")
                        {
                            PhoneShell.Seen s = null;
                            try
                            {
                                s = host.ShellSee(Int(r, "id"));
                            }
                            catch { }
                            bool on = ShellsOn;
                            if (s != null)
                                shell =
                                    ",\"shell\":"
                                    + JsonSerializer.Serialize(
                                        new
                                        {
                                            on,
                                            state = s.State,
                                            name = on ? s.Name : "",
                                        }
                                    );
                        }
                        if (!Known(dev.id))
                            break; // removed while the window was answering
                        await line.Write(
                            Encoding.UTF8.GetBytes(
                                "{\"t\":\""
                                    + t
                                    + "\",\"can\":"
                                    + (CanAnswer(dev.id) ? "true" : "false")
                                    + nr
                                    + shell
                                    + ",\""
                                    + t
                                    + "\":"
                                    + (j ?? "null")
                                    + "}"
                            )
                        );
                    }
                    else if (t == "answer" || t == "reply")
                    {
                        string hash = Str(r, "hash"),
                            raw = Str(r, "text");
                        string[] put = t == "reply" ? Pick(r, files) : new string[0];
                        // a file alone gets a sentence; a file this phone did not send = nothing is sent
                        string text =
                            t != "reply" || put == null ? null
                            : put.Length > 0 && string.IsNullOrWhiteSpace(raw) ? "Please look at this:"
                            : RemoteCore.CleanReply(raw);
                        int n = t == "answer" ? Int(r, "n") : 0;
                        string res = "bad";
                        Task<string> go = null;
                        int id = Int(r, "id");
                        long left =
                            shown.TryGetValue(Int(r, "s"), out var seen) && seen.id == id
                                ? ScreenMs - (Environment.TickCount64 - seen.at)
                                : 0;
                        if (hash != null && hash.Length <= 100 && (text != null || (n >= 1 && n <= 9)))
                            // the request leaves under the lock; the window's page, where Remove / Stop are clicked, checks once more
                            lock (rightsLock)
                            {
                                if (!CanAnswer(dev.id))
                                    res = "not_allowed";
                                else if (left <= 0)
                                    res = "late";
                                else
                                    go = host.Answer(id, hash, n, text, (int)left, put ?? new string[0]);
                            }
                        if (go != null)
                        {
                            res = await go ?? "changed";
                            if (res == "sent" || res == "typed")
                                foreach (var x in shown.Where(x => x.Value.id == id).Select(x => x.Key).ToList())
                                    shown.Remove(x);
                        } // used up
                        if (go != null || res == "late")
                            Audit(
                                "device "
                                    + dev.id
                                    + " "
                                    + t
                                    + ": "
                                    + (res == "sent" || res == "typed" || res == "late" || res == "unsure" ? res : "not sent")
                            );
                        await line.Write(
                            new
                            {
                                t = "done",
                                id,
                                res,
                            }
                        );
                    }
                    else if (t == "shell")
                    {
                        int id = Int(r, "id"),
                            s = Int(r, "s");
                        long n =
                            r.TryGetProperty("n", out var nv) && nv.ValueKind == JsonValueKind.Number && nv.TryGetInt64(out long l) ? l : 0;
                        var ask = new PhoneShell.Ask(
                            id,
                            Str(r, "op"),
                            Str(r, "text"),
                            Str(r, "key"),
                            Str(r, "expect"),
                            r.TryGetProperty("many", out var mv) && mv.ValueKind == JsonValueKind.True
                        );
                        long at = shown.TryGetValue(s, out var seen) && seen.id == id ? seen.at : long.MinValue / 2;
                        string res = ShellRefusal(ShellsOn, n, ref lastShell, Environment.TickCount64 - at, ScreenMs);
                        if (res == null)
                        {
                            string device = dev.id;
                            res = await host.Shell(device, ask, write => Commit(device, lockAt, at, write)) ?? "unsure";
                        }
                        // never what was typed
                        string note = "device " + dev.id + " shell " + (ask.Op == "key" ? "key: " : "command: ");
                        if (res == "sent")
                            Audit(note + "sent");
                        else
                            AuditRefusal(note + "not sent");
                        await line.Write(
                            new
                            {
                                t = "shell",
                                id,
                                n,
                                res,
                            }
                        );
                    }
                    else if (t == "history")
                    {
                        int id = Int(r, "id");
                        List<string> lines = null;
                        string res =
                            !ShellsOn ? "off"
                            : !(shown.TryGetValue(Int(r, "s"), out var seen) && seen.id == id) ? "late"
                            : null;
                        if (res == null)
                        {
                            try
                            {
                                lines = await host.ShellHistory(id);
                            }
                            catch { }
                            if (!Known(dev.id))
                                break;
                            res =
                                !ShellsOn ? "off"
                                : lines == null ? "no"
                                : "ok";
                        }
                        await line.Write(
                            new
                            {
                                t = "history",
                                id,
                                res,
                                lines = res == "ok" ? lines : null,
                            }
                        );
                    }
                    else if (t == "local")
                    {
                        var ask = PhoneLocal.Read(r);
                        long at = Environment.TickCount64;
                        string why = PhoneLocal.Refusal(ask, LocalsOn, CanAnswer(dev.id), ref lastLocal);
                        string[] put = why == null && ask.Op == "send" ? Pick(r, files) : new string[0];
                        if (put == null)
                            why = "files"; // not from this phone
                        JsonObject a = null;
                        if (why == null)
                        {
                            try
                            {
                                var go = ask.Writes
                                    ? host.LocalWrite(ask, put, act => CommitLocal(dev.id, lockAt, at, act))
                                    : host.LocalRead(ask);
                                a = await Task.WhenAny(go, Task.Delay(LocalWaitMs, stop.Token)) == go ? await go : null;
                            }
                            catch { }
                            a ??= PhoneLocal.No("unsure");
                        }
                        if (!Known(dev.id))
                            break; // removed while the window was answering
                        bool on = LocalsOn;
                        if (!on)
                            a = PhoneLocal.No("off"); // switched off in between: nothing of it leaves
                        a ??= PhoneLocal.No(why);
                        bool ok = a["ok"] is JsonValue y && y.TryGetValue(out bool b) && b;
                        // never a title or a text
                        if (ask.Writes && ok)
                            Audit("device " + dev.id + " chat " + ask.Op + ": done");
                        else if (ask.Writes)
                            AuditRefusal("device " + dev.id + " chat " + ask.Op + ": not done");
                        else if (ok && !sawChats)
                        {
                            sawChats = true;
                            Audit("device " + dev.id + " looks at the chats with local models");
                        }
                        a["t"] = "local";
                        a["op"] = ask.Op;
                        a["n"] = ask.N;
                        a["can"] = CanAnswer(dev.id);
                        a["on"] = on;
                        await line.Write(Encoding.UTF8.GetBytes(a.ToJsonString()));
                    }
                    else if (t == "lock")
                    {
                        locked = true;
                        Lock(dev.id);
                        foreach (var kv in sockets)
                            if (kv.Value.id == dev.id && kv.Key != ws)
                                Close(kv.Key, "locked");
                        break;
                    }
                    else if (t == "forget")
                    {
                        Remove(dev.id, this);
                        Audit("device " + dev.id + " removed itself");
                        break;
                    }
                }
            }
        }
        catch { }
        finally
        {
            // The time to the next password starts before the connection counts as gone. One at a time, so that of two connections
            // of a phone that end together the second one sees that it is the last.
            lock (sockets)
            {
                bool last = !sockets.Any(x => x.Key != ws && x.Value.id == dev.id);
                if (NeedPass && !locked && last && Unlocked(dev.id))
                    Unlock(dev.id, PauseMs, lockAt);
                sockets.TryRemove(ws, out _);
                lines.TryRemove(ws, out _);
            }
            line.Dispose();
            Audit("device " + dev.id + " disconnected");
            host.Changed();
        }
    }
}
