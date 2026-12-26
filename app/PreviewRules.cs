using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

// Rules of the preview that both systems share and that need no web view: what a failed page is called, when it is tried
// again, which hidden preview is put to sleep, and which preview a program may use.

// The words of the page for a page that did not open (web/preview.js FAILS).
static class PreviewFail
{
    public const string Down = "down", // nothing answers at the address
        Slow = "slow", // it answers the call and then says nothing
        Broken = "broken", // it answers, but not with a page
        Certificate = "cert",
        Name = "name",
        Missing = "missing", // a file that is not there
        Stopped = "stopped",
        Crashed = "crashed",
        Other = "other";

    // status: a name of CoreWebView2WebErrorStatus
    public static string FromWindows(string status, bool file)
    {
        if (file)
            return Missing;
        status = status ?? "";
        if (status.StartsWith("Certificate", StringComparison.Ordinal) || status.StartsWith("ClientCertificate", StringComparison.Ordinal))
            return Certificate;
        switch (status)
        {
            case "Unknown": // what WebView2 really says when nothing listens on the port; PvLoaded asks the port to be sure
            case "CannotConnect":
            case "ServerUnreachable":
            case "Disconnected":
                return Down;
            case "Timeout":
                return Slow;
            case "ConnectionAborted":
            case "ConnectionReset":
            case "ErrorHttpInvalidServerResponse":
            case "RedirectFailed":
                return Broken;
            case "HostNameNotResolved":
                return Name;
            case "OperationCanceled":
                return Stopped;
            default:
                return Other;
        }
    }

    // code: an NSURLError
    public static string FromMac(long code, bool file)
    {
        if (file)
            return Missing;
        switch (code)
        {
            case -1004: // cannot connect to host
            case -1009: // not connected
                return Down;
            case -1001: // timed out
                return Slow;
            case -1003: // cannot find host
            case -1006: // DNS lookup failed
                return Name;
            case -1005: // connection lost
            case -1007: // too many redirects
            case -1011: // bad server response
            case -1017: // cannot parse response
                return Broken;
            case -999:
                return Stopped;
        }
        return code <= -1200 && code >= -1206 ? Certificate : Other;
    }

    public static string ForAgent(string kind)
    {
        switch (kind)
        {
            case Down:
                return "nothing answers at this address (is the dev server running?)";
            case Slow:
                return "the server took too long to answer";
            case Broken:
                return "the server closed the connection or did not send a web page";
            case Certificate:
                return "the certificate is not trusted; the owner can trust it in the preview";
            case Name:
                return "the host name was not found";
            case Missing:
                return "the file could not be opened";
            case Crashed:
                return "the page crashed; reload it";
            case Stopped:
                return "loading was stopped";
            default:
                return "the page did not load";
        }
    }

    // Trying again helps only when the server may come up by itself.
    public static bool Retries(string kind)
    {
        return kind == Down || kind == Slow || kind == Broken;
    }
}

// Is the server of a failed page up again?
static class PreviewProbe
{
    public const int FirstMs = 1000,
        LaterMs = 3000,
        FastTries = 60,
        MaxReloads = 5, // for a server that takes the call and still gives no page
        ConnectMs = 800;

    public static int Delay(int tries)
    {
        return tries < FastTries ? FirstMs : LaterMs;
    }

    // Only this computer is asked: a page of the network is loaded again by the user.
    public static bool May(PreviewUrlResult r)
    {
        return r != null && r.Ok && r.Kind == "http" && r.Cls == "loopback" && r.Port > 0;
    }

    public static async Task<bool> Answers(string host, int port)
    {
        // "app.localhost" is this computer too, but the name service often does not know it
        if (host.EndsWith(".localhost", StringComparison.Ordinal))
            host = "localhost";
        try
        {
            using (var limit = new CancellationTokenSource(ConnectMs))
            using (var c = new TcpClient())
            {
                await c.ConnectAsync(host, port, limit.Token);
                return true;
            }
        }
        catch
        {
            return false;
        }
    }
}

// A hidden preview costs the memory of its page. Which ones give it back? The address stays and opens again when it is shown.
static class PreviewSleep
{
    public const int MaxAwake = 3;
    public const long HiddenMs = 30 * 60 * 1000;

    public sealed class Item
    {
        public int Id;
        public long HiddenAt; // when it was last seen
        public bool Hidden,
            Busy, // an agent uses it, or it is just starting
            LosesSignin, // sign-ins that are nowhere else
            Stays; // incognito: it would start empty, so only a long time without use ends it
    }

    // Too many: the ones hidden longest go first. One that would lose imported sign-ins stays, whatever the number.
    public static List<int> TooMany(List<Item> awake)
    {
        var may = awake.FindAll(x => x.Hidden && !x.Busy && !x.LosesSignin && !x.Stays);
        may.Sort((a, b) => a.HiddenAt.CompareTo(b.HiddenAt));
        int n = Math.Max(0, Math.Min(may.Count, awake.Count - MaxAwake));
        return may.GetRange(0, n).ConvertAll(x => x.Id);
    }

    public static bool LongHidden(Item x, long now)
    {
        return x.Hidden && !x.Busy && !x.LosesSignin && now - x.HiddenAt >= HiddenMs;
    }
}

// What the user allowed agents to do in the previews that are not signed in. A yes is for one session and ends with it, or for
// every session until the user takes it back (Always). What was chosen in a session itself comes first.
sealed class PreviewYes
{
    readonly Dictionary<int, bool> act = new Dictionary<int, bool>(); // by session, true = also click and type
    readonly HashSet<int> no = new HashSet<int>();
    readonly HashSet<int> web = new HashSet<int>(); // the whole browser: websites too, and the tabs
    public bool Start; // config.json lets agents look from the start
    public bool Always; // the whole browser in every session

    public bool Sees(int session)
    {
        return act.ContainsKey(session) || (Start || Always) && !no.Contains(session);
    }

    public bool Acts(int session)
    {
        return act.TryGetValue(session, out bool a) ? a : Always && !no.Contains(session);
    }

    public bool Web(int session)
    {
        return act.ContainsKey(session) ? web.Contains(session) : Always && !no.Contains(session);
    }

    // websites: only together with looking and acting
    public void Set(int session, bool see, bool mayAct, bool websites = false)
    {
        act.Remove(session);
        no.Remove(session);
        web.Remove(session);
        if (see && mayAct && websites)
            web.Add(session);
        if (see)
            act[session] = mayAct;
        else
            no.Add(session);
    }

    public void Forget(int session)
    {
        web.Remove(session);
        act.Remove(session);
        no.Remove(session);
    }
}

// A choice that outlives the window: agents may use the whole browser in every session (preview-agent.json), or passwords are
// saved (preview-passwords.json). Anything unreadable is a no.
static class PreviewAlways
{
    public static bool Read(string file)
    {
        try
        {
            using (var d = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file)))
                return d.RootElement.TryGetProperty("always", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.True;
        }
        catch
        {
            return false;
        }
    }

    public static bool Write(string file, bool on)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
            SafeFile.WriteAtomic(file, on ? "{\"always\":true}" : "{\"always\":false}");
            return true;
        }
        catch
        {
            return false;
        }
    }
}

// Which session's preview a call is about. A program in a session gets the preview of that session and no other one.
static class PreviewTarget
{
    const string Outside =
        "refused: only a program that runs in the session can use its preview. Run it there, with the variables that Chilli gave the session.";

    // caller: the session the program runs in, 0 when unknown. asked: the session in the call, 0 when there is none.
    // shown: the session whose preview is on the screen, 0 for none. 0 = refused, and why says so.
    // acts: it clicks or types, so an unknown program has to name the session.
    // keyed: does this session have a key? A program that shows it is known as a caller; an unknown one gets nothing there.
    public static int Pick(int caller, int asked, int shown, bool acts, Func<int, bool> exists, Func<int, bool> keyed, out string why)
    {
        why = "";
        if (caller > 0)
        {
            if (asked == 0 || asked == caller)
                return caller;
            why = "refused: a program in a session can use only the preview of its own session";
            return 0;
        }
        if (asked > 0)
        {
            if (!exists(asked))
                why = "no such session";
            else if (keyed(asked))
                why = Outside;
            else
                return asked;
            return 0;
        }
        if (shown > 0 && !acts)
        {
            if (!keyed(shown))
                return shown;
            why = Outside;
            return 0;
        }
        why = "say which session (\"session\": its number)";
        return 0;
    }
}
