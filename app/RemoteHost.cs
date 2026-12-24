using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Phone access: connects the server (RemoteServer.cs), the link that makes it reachable (RemoteLink.cs and the Phone*.cs links)
// and the page (web/remote.js, web/remote-page.js). Starts only after a click in Settings > Phone and ends with this window.
//   page -> {t:"remote", op:"state"|"look"|"start"|"stop"|"pair"|"unpair"|"revoke"|"allow"|"disconnect"|"reply", ...}
//   host -> {t:"remote", op:"state", ...}, {op:"paired", name}, {op:"ask", what:"list"|"screen"|"answer", rid, id, ...}
partial class MainForm : RemoteServer.IHost
{
    RemoteServer remote;
    PhoneLink remoteLink;
    string remoteCode,
        remoteNote = "",
        remoteMode = "",
        remoteWhy = "",
        remoteOpen = "", // a page of Tailscale the user has to visit first
        tailscaleStep = "",
        tailscaleHost;
    bool tailscaleHere,
        tailscaleKnown;
    int remoteFetch = -1;
    CancellationTokenSource remoteFetchStop;
    readonly ConcurrentDictionary<int, TaskCompletionSource<string>> remoteAsks =
        new ConcurrentDictionary<int, TaskCompletionSource<string>>();
    int remoteRid;

    void OnRemote(JsonElement r)
    {
        string op = r.TryGetProperty("op", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : "";
        string S(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        int N(string k, int def)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : def;
        }
        switch (op)
        {
            case "reply":
            {
                if (remoteAsks.TryRemove(N("rid", 0), out var tcs))
                    tcs.TrySetResult(r.TryGetProperty("data", out var dv) ? dv.GetRawText() : "null");
                return;
            }
            case "setPass":
            {
                string p = S("p"),
                    bad = PhonePass.Problem(p);
                bool ok = false;
                if (bad == null)
                    try
                    {
                        PhonePass.Set(p);
                        ok = true;
                    }
                    catch
                    {
                        bad = "The password could not be saved.";
                    }
                if (ok)
                {
                    remote?.Pairing.Cancel();
                    remoteCode = null;
                    remote?.LockAll();
                    RemoteServer.Audit("password for phones changed");
                }
                PostLater(
                    new
                    {
                        t = "remote",
                        op = "passSet",
                        ok,
                        why = bad,
                    }
                );
                break;
            }
            case "lockAll":
                remote?.LockAll();
                RemoteServer.Audit("all phones locked");
                break;
            case "chatRead":
                RemoteChatRead(N("id", 0), N("q", 0), S("cwd"), S("ttl"), S("stamp"));
                return;
            case "start":
                RemoteStart(
                    S("mode"),
                    N("port", 47821),
                    S("host"),
                    S("ssh"),
                    N("minutes", 120),
                    r.TryGetProperty("fetch", out var fv) && fv.ValueKind == JsonValueKind.True
                );
                break;
            case "stop":
                RemoteStop("stopped in Chilli");
                break;
            case "look":
                RemoteLook(r.TryGetProperty("run", out var rv) && rv.ValueKind == JsonValueKind.True);
                return;
            case "setToken":
                RemoteSetToken(S("token"));
                break;
            case "forgetToken":
                if (remote == null)
                    TunnelToken.Forget();
                break;
            case "newAddress":
                if (remote == null)
                {
                    Unpark(0);
                    RemoteServer.Audit("the kept address was given up");
                }
                break;
            case "pair":
                if (remote != null && remote.Running && (remote.Tunnel != null || remoteMode == "local"))
                    remoteCode = remote.Pairing.NewCode();
                break;
            case "unpair":
                remote?.Pairing.Cancel();
                remoteCode = null;
                break;
            case "revoke":
            {
                string id = S("id");
                if (!RemoteServer.Remove(id, remote))
                    RemoteToast(
                        "This phone is cut off, but the list of phones could not be saved. Other phones may have to pair again. Check this list after you restart Chilli."
                    );
                RemoteServer.Audit("device " + id + " removed");
                break;
            }
            case "allow":
            {
                string id = S("id");
                bool on = r.TryGetProperty("on", out var ov) && ov.ValueKind == JsonValueKind.True;
                remote?.SetAnswering(id, on);
                RemoteServer.Audit("device " + id + (on && remote != null && remote.CanAnswer(id) ? " may now answer" : " may only look"));
                break;
            }
            case "disconnect":
                remote?.DisconnectAll();
                RemoteServer.Audit("all phones disconnected");
                break;
        }
        PostRemoteState();
    }

    // Is Tailscale here? run = the user chose it: then its program is also asked whether it is ready
    void RemoteLook(bool run)
    {
        if (run)
        {
            tailscaleStep = "looking";
            PostRemoteState();
        }
        _ = Task.Run(() =>
        {
            bool here = false;
            Tailscale.State state = null;
            try
            {
                here = Tailscale.Find() != null;
                if (run)
                    state = Tailscale.Look();
            }
            catch
            {
                state = run ? new Tailscale.State { Step = Tailscale.Unclear } : null;
            }
            RemoteUi(() =>
            {
                tailscaleHere = here;
                tailscaleKnown = true;
                if (state != null)
                {
                    tailscaleStep = state.Step;
                    tailscaleHost = state.Host;
                }
                PostRemoteState();
            });
        });
    }

    void RemoteSetToken(string pasted)
    {
        string token = TunnelToken.In(pasted);
        if (token == null)
        {
            RemoteToast("This is not a tunnel token. Copy the whole command from your Cloudflare dashboard.");
            return;
        }
        try
        {
            TunnelToken.Set(token);
            RemoteServer.Audit("tunnel token saved");
        }
        catch
        {
            RemoteToast("The token could not be saved.");
        }
    }

    // on the window's thread; dropped when the window is closing
    void RemoteUi(Action action)
    {
        try
        {
            BeginInvoke(action);
        }
        catch { } // the window is gone
    }

    void RemoteToast(string t)
    {
        PostLater(new { t = "toast", text = t });
    }

    // why it could not start or ended by itself: also stays readable in Settings > Phone until the next start
    void RemoteFail(string t)
    {
        remoteWhy = t;
        RemoteToast(t);
        PostRemoteState();
    }

    // mode: "tail" = Tailscale, own devices only; "funnel" = Tailscale, public address; "quick" = free Cloudflare address;
    // "tunnel" = own Cloudflare tunnel; "server" = own https address (+ ssh); "local" = this computer only (tests)
    async void RemoteStart(string mode, int port, string hostName, string ssh, int minutes, bool fetch)
    {
        if (remote != null || remoteFetchStop != null)
            return;
        remoteWhy = remoteOpen = "";
        if (!PhonePass.IsSet)
        {
            RemoteFail("Choose a password for phones first.");
            return;
        }
        if (port < 1024 || port > 65535)
        {
            RemoteFail("Pick a port between 1024 and 65535.");
            return;
        }
        string name = null;
        ssh = (ssh ?? "").Trim();
        if (mode == "server" || mode == "tunnel")
        {
            name = RemoteCore.CleanTunnelHost(hostName);
            if (name == null)
            {
                RemoteFail("Type your address like phone.example.com, without https://, port or path.");
                return;
            }
            if (mode == "server" && ssh.Length > 0 && !ServerLink.TargetRe.IsMatch(ssh))
            {
                RemoteFail("The ssh login must look like name@server or be a name from your ssh settings.");
                return;
            }
        }
        if (mode == "quick" || mode == "tunnel")
        {
            if (!QuickLink.Present)
            {
                if (!fetch)
                    return; // the page asks first
                using (var c = new CancellationTokenSource())
                {
                    remoteFetchStop = c;
                    remoteFetch = 0;
                    PostRemoteState();
                    try
                    {
                        await QuickLink.Download(
                            p =>
                            {
                                remoteFetch = p;
                                if (p % 5 == 0)
                                    PostRemoteState();
                            },
                            c.Token
                        );
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        RemoteServer.Audit("helper download failed: " + ex.GetType().Name);
                        RemoteFail("The helper could not be downloaded or was not the expected file. Nothing was started.");
                        return;
                    }
                    finally
                    {
                        remoteFetchStop = null;
                        remoteFetch = -1;
                        PostRemoteState();
                    }
                }
                RemoteServer.Audit("helper downloaded and checked");
            }
        }
        else if (mode != "local" && mode != "server" && mode != "tail" && mode != "funnel")
            return;
        // the address of last time is still there: the server takes over its door, so the port is never free in between
        var old = Unpark(port);
        var kept = mode == "quick" && old != null && !old.Link.Ended && !old.Link.Gone(0) ? old.Link : null;
        if (old != null && kept == null)
            Forget(old.Link);
        RemoteServer srv;
        try
        {
            srv = new RemoteServer(this, port, mode == "quick", minutes, kept != null, old?.Door) { NeedPass = true };
        }
        catch (System.Net.Sockets.SocketException)
        {
            Drop(old);
            RemoteFail("Port " + port + " is used by another program. Pick another port under Time and port.");
            return;
        }
        catch (Exception ex)
        {
            Drop(old);
            RemoteServer.Audit("not started: " + ex.GetType().Name);
            RemoteFail("Phone access could not start. Chilli could not read or save its own key file.");
            return;
        }
        remote = srv;
        remoteMode = mode;
        remoteNote = "";
        _ = Task.Run(() => PhoneFiles.Clean());
        if (mode == "local" || mode == "server" && ssh.Length == 0)
        {
            srv.Tunnel = name;
            PostRemoteState();
            return;
        }
        RemoteConnect(srv, mode, port, name, ssh, kept);
    }

    void RemoteConnect(RemoteServer srv, string mode, int port, string name, string ssh, QuickLink kept)
    {
        PhoneLink link = kept ?? NewLink(mode, port, name, ssh);
        remoteLink = link;
        void Ui(Action a)
        {
            RemoteUi(() =>
            {
                if (remote == srv && remoteLink == link)
                    a();
            });
        }
        link.Up = h =>
            Ui(() =>
            {
                srv.KeepPhones = mode == "quick";
                srv.Tunnel = h;
                remoteNote = remoteOpen = "";
                RemoteServer.Audit(mode == "tail" ? "reachable from the user's own Tailscale devices" : "reachable from the internet");
                PostRemoteState();
            });
        link.Trouble = t =>
            Ui(() =>
            {
                remoteNote = t;
                PostRemoteState();
            });
        link.Open = url =>
            Ui(() =>
            {
                remoteOpen = url;
                PostRemoteState();
            });
        link.Down = why =>
            Ui(() =>
            {
                // the kept address is gone after all: a new one, and the phones of the old one go
                if (kept != null && srv.Tunnel == null)
                {
                    link.Dispose();
                    RemoteServer.DropPhones();
                    RemoteConnect(srv, mode, port, name, ssh, null);
                    return;
                }
                RemoteFail("Phone access stopped. " + why);
                RemoteStop("the link ended");
            });
        PostRemoteState();
        if (kept != null)
        {
            kept.Again();
            return;
        }
        // checking and starting the helper takes a moment: not on the window's thread
        _ = Task.Run(() =>
        {
            try
            {
                link.Start();
            }
            catch (Exception ex)
            {
                link.Dispose();
                RemoteServer.Audit("link not started: " + ex.GetType().Name);
                Ui(() =>
                {
                    RemoteFail(ex is LinkProblem ? ex.Message : CannotStart(mode));
                    if (ex is LinkProblem && link is TailscaleLink)
                        RemoteLook(true); // the page then shows the next step
                    RemoteStop("the link did not start");
                });
            }
        });
    }

    static PhoneLink NewLink(string mode, int port, string name, string ssh)
    {
        return mode switch
        {
            "quick" => new QuickLink(port),
            "tunnel" => new TunnelLink(port, name, TunnelToken.Load()),
            "server" => new ServerLink(port, ssh, name),
            _ => new TailscaleLink(port, mode == "funnel"),
        };
    }

    static string CannotStart(string mode)
    {
        return mode switch
        {
            "quick" or "tunnel" => "Cloudflare's helper could not be started.",
            "server" => Os.Say("ssh could not be started. Windows' OpenSSH Client may be missing.", "ssh could not be started."),
            _ => "Tailscale could not be started.",
        };
    }

    // Tailscale removes the entry when its command ends. If it ever does not, the user has to know
    void RemoteCheckTailscaleGone(int port)
    {
        const int settleMs = 2000;
        _ = Task.Run(async () =>
        {
            await Task.Delay(settleMs);
            if (remote == null && Tailscale.StillServes(port))
                RemoteToast("Tailscale still shows the address of your phone page. Restart Tailscale to remove it.");
        });
    }

    void RemoteStop(string why)
    {
        try
        {
            remoteFetchStop?.Cancel();
        }
        catch { }
        remote?.Stop(why); // calls Stopped below
    }

    void RemoteServer.IHost.Stopped(RemoteServer s, string why)
    {
        // the link goes first and on this thread; the rest belongs to the window's thread
        if (remote == s)
        {
            var l = Interlocked.Exchange(ref remoteLink, null);
            if (
                l != null
                && !((why == "stopped in Chilli" || why == "the time you set is over") && s.KeepPhones && l is QuickLink q && Park(q, s))
            )
            {
                l.Dispose();
                if (l is TailscaleLink && why != "Chilli closed")
                    RemoteCheckTailscaleGone(s.Port);
                if (s.KeepPhones)
                {
                    RemoteServer.DropPhones();
                    if (why != "Chilli closed")
                        l.Gone(1500);
                    s.CloseDoor();
                }
            }
            else if (l == null && s.KeepPhones)
                s.CloseDoor();
        }
        try
        {
            BeginInvoke(
                new Action(() =>
                {
                    if (remote == s)
                    {
                        remote = null;
                        remoteCode = null;
                        remoteNote = "";
                        if (why == "the time you set is over")
                            RemoteFail("Phone access was switched off: the time you set is over.");
                    }
                    PostRemoteState();
                })
            );
        }
        catch { }
    }

    // ---------------- the kept address ----------------
    // Cloudflare can need minutes to switch a new free address on, so Stop only shuts the door: the helper stays, and this holds
    // the port, so that no other program can ever answer behind the address. Every caller is hung up on at once.
    sealed class Parked
    {
        public QuickLink Link;
        public int Port;
        public System.Net.Sockets.TcpListener Door;
        public CancellationTokenSource Shut = new CancellationTokenSource();
    }

    Parked parked;
    readonly object parkLock = new object();

    bool Park(QuickLink l, RemoteServer s)
    {
        Parked p;
        lock (parkLock)
        {
            if (l.Ended || l.Gone(0) || parked != null)
                return false;
            p = parked = new Parked
            {
                Link = l,
                Port = s.Port,
                Door = s.Door,
            };
        }
        void Dead()
        {
            bool mine;
            lock (parkLock)
            {
                mine = parked == p;
                if (mine)
                    parked = null;
            }
            if (mine)
            {
                p.Shut.Cancel();
                Drop(p);
                try
                {
                    BeginInvoke(new Action(PostRemoteState));
                }
                catch { }
            }
        }
        l.Trouble = _ => { };
        l.Up = _ => { };
        l.Down = _ => Dead();
        if (l.Gone(0))
            Dead();
        _ = Task.Run(async () =>
        {
            while (!p.Shut.IsCancellationRequested)
                try
                {
                    using (var c = await p.Door.AcceptTcpClientAsync(p.Shut.Token)) { }
                }
                catch (OperationCanceledException) { }
                catch
                {
                    try
                    {
                        await Task.Delay(100, p.Shut.Token);
                    }
                    catch { }
                }
        });
        return true;
    }

    // hands over what was kept for this port, its door still open; for another port it ends
    Parked Unpark(int port)
    {
        Parked p;
        lock (parkLock)
        {
            p = parked;
            parked = null;
        }
        if (p == null)
            return null;
        p.Shut.Cancel();
        if (port == p.Port)
            return p;
        Drop(p);
        return null;
    }

    static void Forget(QuickLink l)
    {
        l.Dispose();
        RemoteServer.DropPhones();
    }

    // first the helper, then the port
    static void Drop(Parked p)
    {
        if (p == null)
            return;
        Forget(p.Link);
        p.Link.Gone(1500);
        try
        {
            p.Door.Stop();
        }
        catch { }
    }

    void PostRemoteState()
    {
        var srv = remote;
        bool on = srv != null && srv.Running;
        if (remoteCode != null && (!on || srv.Pairing.SecondsLeft == 0))
            remoteCode = null;
        string code = remoteCode;
        List<RemoteDevice> devs;
        try
        {
            devs = RemoteServer.Devices();
        }
        catch
        {
            devs = new List<RemoteDevice>();
        }
        var list = new List<object>();
        foreach (var d in devs)
            list.Add(
                new
                {
                    d.id,
                    d.name,
                    can = on && srv.CanAnswer(d.id),
                    d.lastSeen,
                }
            );
        PostLater(
            new
            {
                t = "remote",
                op = "state",
                on,
                mode = on ? remoteMode : "",
                port = on ? srv.Port : 0,
                host = on ? srv.Tunnel : null,
                note = on ? remoteNote : remoteWhy,
                left = on ? (int)(srv.MsLeft / 1000) : 0,
                helper = CloudflareLink.Present,
                token = TunnelToken.IsSet,
                open = remoteOpen,
                tail = new
                {
                    known = tailscaleKnown,
                    here = tailscaleHere,
                    step = tailscaleStep,
                    host = tailscaleHost,
                    text = tailscaleStep == "" || tailscaleStep == "looking" || tailscaleStep == Tailscale.Ready
                        ? ""
                        : Tailscale.Say(tailscaleStep),
                },
                kept = parked != null,
                pass = PhonePass.IsSet,
                fetch = remoteFetch,
                link = on && code != null ? srv.PairLink(code) : null,
                codeLeft = on && code != null ? srv.Pairing.SecondsLeft : 0,
                devices = list,
                connected = on ? srv.Connected() : new List<object>(),
                answering = on && srv.AnyAnswering(),
            }
        );
    }

    // ---------------- RemoteServer.IHost ----------------
    Task<string> Ask(
        string what,
        int id,
        string hash = null,
        int n = 0,
        string text = null,
        int good = int.MaxValue,
        bool lite = false,
        string have = null,
        string[] files = null
    )
    {
        int rid = Interlocked.Increment(ref remoteRid);
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        remoteAsks[rid] = tcs;
        int ms = what == "answer" ? 8000 : 4000;
        // until: the page does nothing any more once this side has given up
        PostLater(
            new
            {
                t = "remote",
                op = "ask",
                what,
                rid,
                id,
                hash,
                n,
                text,
                lite,
                have,
                files,
                until = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Math.Min(ms - 500, good),
            }
        );
        _ = Task.Delay(ms)
            .ContinueWith(_ =>
            {
                if (remoteAsks.TryRemove(rid, out var x))
                    x.TrySetResult(null);
            });
        return tcs.Task;
    }

    Task<string> RemoteServer.IHost.ListJson()
    {
        return Ask("list", 0);
    }

    Task<string> RemoteServer.IHost.ScreenJson(int id, bool lite)
    {
        return MachineIds.Is(id) ? Task.FromResult<string>(null) : Ask("screen", id, lite: lite);
    } // a tab on another machine is never shown on or answered from the phone

    Task<string> RemoteServer.IHost.ChatJson(int id, string have)
    {
        return MachineIds.Is(id) || !sessPid.ContainsKey(id) ? Task.FromResult<string>(null) : Ask("chat", id, have: have);
    }

    string RemoteServer.IHost.SaveFile(string name, byte[] data)
    {
        if (PhoneFiles.Apple(name))
        {
            data = Jpeg(ImgFromBase64(Convert.ToBase64String(data), 2000));
            name = System.IO.Path.ChangeExtension(name, ".jpg");
        }
        return PhoneFiles.Save(name, data);
    }

    static byte[] Jpeg(string url)
    {
        int i = url == null ? -1 : url.IndexOf(',');
        return i < 0 ? null : Convert.FromBase64String(url.Substring(i + 1));
    }

    // which record a session's chat was last read from: a picture comes only out of that one, or from a file Claude named in it
    readonly ConcurrentDictionary<int, string> remoteRec = new ConcurrentDictionary<int, string>();

    async Task<bool> RemoteServer.IHost.Halt(int id)
    {
        return !MachineIds.Is(id) && sessPid.ContainsKey(id) && await Ask("halt", id) == "\"sent\"";
    }

    Task<string> RemoteServer.IHost.Picture(int id, string key)
    {
        if (MachineIds.Is(id) || !sessPid.ContainsKey(id) || !remoteRec.TryGetValue(id, out var file))
            return Task.FromResult<string>(null);
        return Task.Run(() =>
        {
            var b = PhoneChat.Picture(file, key, out string path);
            foreach (int max in new[] { 1600, 1000 })
            { // always drawn anew, so only a real picture leaves the PC, without the place it was taken at
                string s =
                    b != null ? ImgFromBase64(Convert.ToBase64String(b), max)
                    : path != null ? ImgFromFile(path, max)
                    : null;
                if (s == null)
                    return null;
                s = s.Substring(s.IndexOf(',') + 1);
                if (s.Length <= 1200000)
                    return s;
            }
            return null;
        });
    }

    // the page asks for the record of a session, hides keys and passwords in it and answers the phone
    void RemoteChatRead(int id, int q, string cwd, string title, string stamp)
    {
        if (remote == null || id <= 0 || MachineIds.Is(id))
            return;
        Task.Run(() =>
        {
            string sid = null,
                now = null;
            List<PhoneChat.Item> items = null;
            try
            {
                string f = RecordOf(id, cwd ?? "", title ?? "");
                if (f == null)
                    remoteRec.TryRemove(id, out _);
                else
                {
                    remoteRec[id] = f;
                    var fi = new System.IO.FileInfo(f);
                    now = f.GetHashCode() + ":" + fi.Length + ":" + fi.LastWriteTimeUtc.Ticks;
                    if (now == stamp)
                    {
                        PostLater(
                            new
                            {
                                t = "remote",
                                op = "chatItems",
                                q,
                                same = true,
                            }
                        );
                        return;
                    }
                    items = PhoneChat.Read(f);
                    sid = System.IO.Path.GetFileNameWithoutExtension(f);
                    if (!Guid.TryParse(sid, out _))
                        sid = null;
                }
            }
            catch
            {
                items = null;
            }
            PostLater(
                new
                {
                    t = "remote",
                    op = "chatItems",
                    q,
                    sid,
                    stamp = now,
                    items,
                }
            );
        });
    }

    async Task<string> RemoteServer.IHost.Answer(int id, string hash, int n, string text, int ms, string[] files)
    {
        if (MachineIds.Is(id) || !sessPid.ContainsKey(id))
            return null; // only sessions of this PC the window has
        string j = await Ask("answer", id, hash, n, text, ms, files: files);
        return j == "\"sent\"" ? "sent"
            : j == "\"late\"" ? "late"
            : j == "\"typed\"" ? "typed"
            : j == null ? "unsure"
            : "changed"; // null = the window did not answer in time: it may have been typed already, so the phone never sends it again by itself
    }

    void RemoteServer.IHost.Changed()
    {
        PostRemoteState();
    }

    void RemoteServer.IHost.Paired(string name)
    {
        remoteCode = null;
        PostLater(
            new
            {
                t = "remote",
                op = "paired",
                name,
            }
        );
    }
}
