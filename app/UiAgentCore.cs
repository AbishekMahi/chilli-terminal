using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Lets agents control the window over a pipe, without window code (that is app/UiAgent.cs). See docs/UI-AGENT-API.txt.
//   pipe    only for this user; a client that runs as another user is dropped without an answer
//   lines   JSON, one request and one response per line, several per connection
//   switch  hello and fence always work, everything else only while the user's switch is on
//   log     one line per call: operation, session ids, lengths, drive letter, result; never names, paths or content
static class UiAgentCore
{
    public const int MaxLine = 256 * 1024,
        LineMs = 5000,
        PageMs = 4000;
    public const int ControlPerMinute = 30,
        CreatePerHour = 20,
        NotesPerHour = 60,
        PicturesPerHour = 30,
        ReadPerMinute = 240,
        FencePerSecond = 30,
        RequestsPerSecond = 60,
        MaxFenceIds = 200,
        MaxName = 120,
        MaxGroup = 64;
    public const int ConnectionMs = 30000,
        MaxRequestsPerConnection = 500,
        WriteMs = 5000;
    public static string PipeName => UiFence.PipeName(Profile.Name);

    // Window tabs count up from 1, chilli-cli sessions from 1,000,000 (CliHost.CliIdBase), so the limit is far above that.
    public const int MaxSessionId = 2000000000;

    public static readonly string[] Codes =
    {
        "disabled",
        "bad_request",
        "no_such_session",
        "no_such_group",
        "refused",
        "rate_limited",
        "window_busy",
        "internal",
        "policy",
    };
    public static readonly string[] Always = { "hello", "fence" };
    public static readonly string[] Reads = { "state", "processes", "settings", "actions", "system" };
    public static readonly string[] Controls =
    {
        "split",
        "focus",
        "move",
        "close-pane",
        "rename",
        "rename-group",
        "group",
        "open-file",
        "panel",
        "screenshot",
        "set",
        "action",
        "note",
        "background",
    };

    public static bool Known(string op)
    {
        return Array.IndexOf(Always, op) >= 0 || Array.IndexOf(Reads, op) >= 0 || Array.IndexOf(Controls, op) >= 0 || UiDrive.Is(op);
    }

    public static string Ok(object data)
    {
        return JsonSerializer.Serialize(new { ok = true, data });
    }

    public static string Fail(string code, string message)
    {
        if (Array.IndexOf(Codes, code) < 0)
            code = "internal";
        return JsonSerializer.Serialize(
            new
            {
                ok = false,
                error = code,
                message = message ?? "",
            }
        );
    }

    public static bool ValidId(JsonElement v, out int id)
    {
        id = 0;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out id) && id > 0 && id <= MaxSessionId;
    }

    // ---- Checks a request before anything reaches the page ----
    // Returns null when it is valid, else what is wrong. args gets only the known keys, checked.
    public static string Validate(string op, JsonElement r, out JsonObject args, out List<int> idsOut, out string auditExtra)
    {
        var a = new JsonObject();
        var ids = new List<int>();
        auditExtra = "";
        args = a;
        idsOut = ids;
        string why = null;
        bool Has(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null;
        }
        string Str(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        bool NeedId(string k)
        {
            if (!r.TryGetProperty(k, out var v) || !ValidId(v, out int x))
            {
                why = why ?? ("\"" + k + "\" must be a session id (a positive number)");
                return false;
            }
            a[k] = x;
            ids.Add(x);
            return true;
        }
        string Name(string k, int max, bool allowEmpty)
        {
            string s = Str(k);
            if (s == null)
            {
                why = why ?? ("\"" + k + "\" must be text");
                return null;
            }
            s = TextClean.Clean(s, max + 1).Trim();
            if (s.Length > max)
            {
                why = why ?? ("\"" + k + "\" is longer than " + max + " characters");
                return null;
            }
            if (!allowEmpty && s.Length == 0)
            {
                why = why ?? ("\"" + k + "\" is empty");
                return null;
            }
            return s;
        }
        switch (op)
        {
            case "hello":
            case "state":
            case "settings":
            case "actions":
            case "system":
                break;
            case "set": // web/uiagent-control.js checks the name and the value again
            {
                string k = Str("key");
                if (!Word(k))
                {
                    why = "\"key\" must be the name of a setting (op settings lists them)";
                    break;
                }
                a["key"] = k;
                auditExtra = " key=" + k;
                if (!r.TryGetProperty("value", out var vv))
                {
                    why = "\"value\" is required (null = back to the default)";
                    break;
                }
                if (vv.ValueKind == JsonValueKind.Null)
                    a["value"] = null;
                else if (vv.ValueKind == JsonValueKind.True || vv.ValueKind == JsonValueKind.False)
                    a["value"] = vv.GetBoolean();
                else if (vv.ValueKind == JsonValueKind.Number && vv.TryGetDouble(out double dv) && Math.Abs(dv) <= 1e9)
                    a["value"] = dv;
                else if (vv.ValueKind == JsonValueKind.String && vv.GetString().Length <= 100)
                    a["value"] = TextClean.Clean(vv.GetString(), 100);
                else
                    why = "\"value\" must be text (at most 100 characters), a number, true, false or null";
                break;
            }
            case "action":
            {
                string n = Str("name");
                if (!Word(n))
                {
                    why = "\"name\" must be the name of an action (op actions lists them)";
                    break;
                }
                a["name"] = n;
                auditExtra = " name=" + n;
                if (Has("arg"))
                {
                    string g = Str("arg");
                    if (!Word(g))
                    {
                        why = "\"arg\" must be one plain word";
                        break;
                    }
                    a["arg"] = g;
                }
                break;
            }
            case "background":
            {
                string p = Str("path");
                if (p == null || p.Length > 2048 || !SafePath.IsPlainFilePath(p))
                {
                    why = "\"path\" must be the full path of a picture on a local drive";
                    break;
                }
                a["path"] = p;
                auditExtra = " path=" + Drive(p);
                break;
            }
            case "note":
            {
                // the words themselves never get into the log
                string note = Str("text"),
                    color = Str("color") ?? "",
                    into = (Str("group") ?? "").Trim();
                if (string.IsNullOrWhiteSpace(note) || note.Length > NoteStore.MaxAdded)
                    why = "\"text\" must be 1 to " + NoteStore.MaxAdded + " characters";
                else if (!NoteStore.ColorOk(color))
                    why = "\"color\" must be pink, green, blue or plain; leave it out for yellow";
                else if (!NoteStore.GroupOk(into) || TextClean.Clean(into, NoteStore.MaxGroup) != into)
                    why = "\"group\" must be a name of at most " + NoteStore.MaxGroup + " characters";
                a["group"] = into;
                a["text"] = note;
                a["color"] = color;
                auditExtra = " len=" + (note ?? "").Length;
                break;
            }
            case "fence":
                if (Has("sessions"))
                {
                    if (
                        !r.TryGetProperty("sessions", out var sv)
                        || sv.ValueKind != JsonValueKind.Array
                        || sv.GetArrayLength() > MaxFenceIds
                    )
                    {
                        why = "\"sessions\" must be a list of at most " + MaxFenceIds + " session ids";
                        break;
                    }
                    var arr = new JsonArray();
                    foreach (var x in sv.EnumerateArray())
                    {
                        if (!ValidId(x, out int n))
                        {
                            why = "\"sessions\" must hold session ids";
                            break;
                        }
                        arr.Add(n);
                        ids.Add(n);
                    }
                    a["sessions"] = arr;
                }
                break;
            case "split":
            {
                NeedId("session");
                string side = Str("side"),
                    kind = Str("kind");
                if (side != "right" && side != "down")
                    why = why ?? "\"side\" must be right or down";
                if (kind != "claude" && kind != "shell")
                    why = why ?? "\"kind\" must be claude or shell (required: the window never asks)";
                a["side"] = side;
                a["kind"] = kind;
                if (Has("cwd"))
                {
                    string cwd = Str("cwd");
                    if (cwd == null || cwd.Length > 1024 || !SafePath.IsLocalDrivePath(cwd))
                        why = why ?? "\"cwd\" must be a folder on a local drive (C:\\...)";
                    else if (!FixedDrive(cwd))
                        why = why ?? "\"cwd\" must be on a fixed local disk (not a network, removable or virtual drive)";
                    else if (!Directory.Exists(cwd))
                        why = why ?? "\"cwd\" does not exist";
                    else
                    {
                        a["cwd"] = Path.GetFullPath(cwd); // no ".." left when the page compares folders
                        auditExtra = " cwd=" + Drive(cwd);
                    }
                }
                break;
            }
            case "focus":
            case "close-pane":
                NeedId("session");
                break;
            case "move":
            {
                NeedId("session");
                bool t = Has("target"),
                    ix = Has("index"),
                    g = r.TryGetProperty("group", out _);
                if ((t ? 1 : 0) + (ix ? 1 : 0) + (g ? 1 : 0) != 1)
                {
                    why = why ?? "move takes exactly one of: target + edge, index, group";
                    break;
                }
                if (t)
                {
                    NeedId("target");
                    string e = Str("edge");
                    if (e != "left" && e != "right" && e != "top" && e != "bottom")
                        why = why ?? "\"edge\" must be left, right, top or bottom";
                    a["edge"] = e;
                }
                else if (ix)
                {
                    if (
                        !r.TryGetProperty("index", out var iv)
                        || iv.ValueKind != JsonValueKind.Number
                        || !iv.TryGetInt32(out int n)
                        || n < 0
                        || n > 10000
                    )
                        why = why ?? "\"index\" must be a number from 0";
                    else
                        a["index"] = n;
                }
                else
                    GroupArg(r, a, ref why, ref auditExtra);
                break;
            }
            case "rename":
            {
                NeedId("session");
                string n = Name("name", MaxName, true);
                if (n != null)
                {
                    a["name"] = n;
                    auditExtra = " len=" + n.Length;
                }
                break;
            }
            case "rename-group":
            {
                string o = Name("group", MaxGroup, false),
                    n = Name("name", MaxGroup, false);
                if (o != null && n != null)
                {
                    a["group"] = o;
                    a["name"] = n;
                    auditExtra = " len=" + o.Length + "," + n.Length;
                }
                break;
            }
            case "group":
                NeedId("session");
                if (!r.TryGetProperty("group", out _))
                {
                    why = why ?? "\"group\" is required (a name, or null to remove)";
                    break;
                }
                GroupArg(r, a, ref why, ref auditExtra);
                break;
            case "open-file":
            {
                string p = Str("path");
                if (p == null || p.Length > 2048 || !SafePath.IsPlainFilePath(p))
                {
                    why = "\"path\" must be a full path on a local drive (C:\\...)";
                    break;
                }
                if (!File.Exists(p) && !Directory.Exists(p))
                {
                    why = "\"path\" does not exist";
                    break;
                }
                a["path"] = p;
                a["dir"] = Directory.Exists(p);
                auditExtra = " path=" + Drive(p);
                if (Has("line"))
                {
                    if (
                        !r.TryGetProperty("line", out var lv)
                        || lv.ValueKind != JsonValueKind.Number
                        || !lv.TryGetInt32(out int ln)
                        || ln < 1
                        || ln > 10000000
                    )
                        why = "\"line\" must be a positive number";
                    else
                        a["line"] = ln;
                }
                string m = Str("mode") ?? "viewer";
                if (m != "viewer" && m != "editor")
                    why = why ?? "\"mode\" must be viewer or editor";
                a["mode"] = m;
                break;
            }
            case "panel":
            {
                string n = Str("name");
                if (n != "explorer" && n != "viewer" && n != "activity" && n != "help")
                    why = "\"name\" must be explorer, viewer, activity or help";
                if (!r.TryGetProperty("open", out var ov) || (ov.ValueKind != JsonValueKind.True && ov.ValueKind != JsonValueKind.False))
                    why = why ?? "\"open\" must be true or false";
                else
                    a["open"] = ov.GetBoolean();
                a["name"] = n;
                break;
            }
            case "processes":
                if (Has("session"))
                    NeedId("session");
                break;
            case "screenshot":
                a["fullPage"] = r.TryGetProperty("fullPage", out var fp) && fp.ValueKind == JsonValueKind.True;
                break;
            case "type":
            case "prompt":
            case "answer":
            case "read":
            case "wait":
            case "new":
            case "watch":
            case "watcher-info":
            case "watcher-done":
            case "tasks":
            case "task-add":
            case "task-set":
            case UiSuggest.Launcher:
            case UiSuggest.WatcherForm:
                why = UiDrive.Validate(op, r, a, ids, ref auditExtra);
                break;
            default:
                why = "unknown op";
                break;
        }
        return why;
    }

    // The name of a setting or an action: letters, digits, dot and dash.
    public static bool Word(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 60)
            return false;
        foreach (char c in s)
            if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '-'))
                return false;
        return true;
    }

    static void GroupArg(JsonElement r, JsonObject a, ref string why, ref string auditExtra)
    {
        r.TryGetProperty("group", out var gv);
        if (gv.ValueKind == JsonValueKind.Null)
        {
            a["group"] = null;
            auditExtra = " group=none";
            return;
        }
        if (gv.ValueKind != JsonValueKind.String)
        {
            why = why ?? "\"group\" must be a name or null";
            return;
        }
        string g = TextClean.Clean(gv.GetString(), MaxGroup + 1).Trim();
        if (g.Length == 0 || g.Length > MaxGroup)
        {
            why = why ?? "\"group\" must be 1 to " + MaxGroup + " characters (null removes)";
            return;
        }
        a["group"] = g;
        auditExtra = " len=" + g.Length;
    }

    // Is p the folder root or inside it? ".." is resolved and whole names are compared. False when it cannot be read.
    public static bool Inside(string p, string root)
    {
        try
        {
            if (string.IsNullOrEmpty(p) || string.IsNullOrEmpty(root))
                return false;
            string a = Path.GetFullPath(p).TrimEnd('\\', '/'),
                b = Path.GetFullPath(root).TrimEnd('\\', '/');
            return string.Equals(a, b, Os.Names) || a.StartsWith(b + Os.Sep, Os.Names);
        }
        catch
        {
            return false;
        }
    }

    // True when no folder between root and p is a link (junction, symbolic link, mount point), so p cannot lead somewhere
    // else. False when it cannot be read.
    public static bool NoLinkBelow(string p, string root)
    {
        try
        {
            string a = Path.GetFullPath(p).TrimEnd('\\', '/'),
                b = Path.GetFullPath(root).TrimEnd('\\', '/');
            for (string cur = a; cur != null && cur.Length > b.Length; cur = Path.GetDirectoryName(cur))
                if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0)
                    return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Opening a path on a server can send the user's sign-in there, so the drive and every link on the way are looked at first.
    // On a Mac FixedDrive follows the links of a folder, so only the file itself is left to look at.
    public static bool OnThisDisk(string file)
    {
        string folder = Path.GetDirectoryName(file);
        return !string.IsNullOrEmpty(folder) && FixedDrive(folder) && NoLinkBelow(file, Os.Mac ? folder : Path.GetPathRoot(file));
    }

    // Network drives, USB sticks, RAM disks and unknown drives are refused.
    public static bool FixedDrive(string p)
    {
#if MAC
        // Not a server, and nothing below /Volumes (USB sticks, disk images, shared folders).
        string f = SafePath.IsLocalDrivePath(p) ? MacNative.Final(p, out _) : null;
        return !string.IsNullOrEmpty(f) && !f.StartsWith("/Volumes/", StringComparison.OrdinalIgnoreCase);
#else
        try
        {
            string root = Path.GetPathRoot(p);
            return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch
        {
            return false;
        }
#endif
    }

    // What the log says about a path: the drive letter and the word "file", never the path.
    public static string Drive(string p)
    {
        return p != null && p.Length >= 2 && p[1] == ':' && char.IsLetter(p[0]) ? char.ToUpperInvariant(p[0]) + ":file" : "file";
    }

    // Null when the client runs as this user, else the reason to refuse it.
    public static string ClientCheck(SecurityIdentifier client, SecurityIdentifier me)
    {
        if (client == null)
            return "the client process's user could not be read";
        if (me == null || !client.Equals(me))
            return "the client runs as another " + Os.Say("Windows", "Mac") + " user";
        return null;
    }

    // status: 0 a line, 1 closed, 2 nothing came in time, 3 too long, 4 only a part came in time.
    // A last line without "\n" before the end counts as a line.
    public static string ReadLine(Stream s, int max, int ms, out int status)
    {
        return new LineReader(s).Read(max, ms, out status);
    }
}

// Reads lines from a stream with a limit on length and time. Bytes after a line stay for the next call.
sealed class LineReader
{
    readonly Stream s;
    readonly byte[] chunk = new byte[8192];
    byte[] rest = new byte[0];

    public LineReader(Stream s)
    {
        this.s = s;
    }

    public string Read(int max, int ms, out int status)
    {
        status = 0;
        var buf = new MemoryStream();
        var deadline = DateTime.UtcNow.AddMilliseconds(ms);
        byte[] data = rest;
        rest = new byte[0];
        while (true)
        {
            int nl = Array.IndexOf(data, (byte)'\n');
            if (nl >= 0)
            {
                buf.Write(data, 0, nl);
                rest = new byte[data.Length - nl - 1];
                Array.Copy(data, nl + 1, rest, 0, rest.Length);
                if (buf.Length > max)
                {
                    status = 3;
                    return null;
                }
                break;
            }
            buf.Write(data, 0, data.Length);
            if (buf.Length > max)
            {
                status = 3;
                return null;
            }
            var t = s.ReadAsync(chunk, 0, chunk.Length);
            int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0 || !t.Wait(left))
            {
                status = buf.Length == 0 ? 2 : 4;
                return null;
            }
            int n = t.Result;
            if (n <= 0)
            {
                if (buf.Length == 0)
                {
                    status = 1;
                    return null;
                }
                break;
            }
            data = new byte[n];
            Array.Copy(chunk, data, n);
        }
        string line = Encoding.UTF8.GetString(buf.ToArray());
        return line.EndsWith("\r") ? line.Substring(0, line.Length - 1) : line;
    }
}

// Allows at most max events in any period of the given length.
sealed class RateLimiter
{
    readonly Queue<DateTime> q = new Queue<DateTime>();
    readonly int max;
    readonly TimeSpan per;
    readonly object gate = new object();

    public RateLimiter(int max, TimeSpan per)
    {
        this.max = max;
        this.per = per;
    }

    public bool Full(DateTime now)
    {
        lock (gate)
            return q.Count(t => now - t < per) >= max;
    }

    public bool Take(DateTime now)
    {
        lock (gate)
        {
            while (q.Count > 0 && now - q.Peek() >= per)
                q.Dequeue();
            if (q.Count >= max)
                return false;
            q.Enqueue(now);
            return true;
        }
    }
}

// Keeps the log short: the same line within 10 seconds is counted, and unimportant lines are limited, so that a client
// cannot push the important ones out.
sealed class AuditGate
{
    const int RepeatSeconds = 10;
    readonly object gate = new object();
    string last;
    int repeats;
    DateTime lastAt;
    readonly RateLimiter noise = new RateLimiter(120, TimeSpan.FromMinutes(1));
    int dropped;

    // A client can cause refusals as often as it likes, so a control operation is important only when it succeeded.
    public static bool Important(string line)
    {
        string[] w = line.Split(' ');
        string op = w[0];
        if (Array.IndexOf(UiAgentCore.Controls, op) >= 0 || UiDrive.Is(op))
            return Array.IndexOf(w, "ok") > 0;
        return line.Contains("switch") || op == "pipe" || op == "connect" || op == "new-session";
    }

    public List<string> Take(string line, DateTime now)
    {
        var outL = new List<string>();
        lock (gate)
        {
            if (line == last && (now - lastAt).TotalSeconds < RepeatSeconds)
            {
                repeats++;
                lastAt = now;
                return outL;
            }
            if (repeats > 0)
            {
                if (noise.Take(now))
                    outL.Add("(previous line repeated " + repeats + " more times)");
                else
                    dropped++;
                repeats = 0;
            }
            last = line;
            lastAt = now;
            if (!Important(line) && !noise.Take(now))
            {
                dropped++;
                return outL;
            }
            if (dropped > 0)
            {
                outL.Add("(" + dropped + " refused / read / fence lines not written: over 120 a minute)");
                dropped = 0;
            }
            outL.Add(line);
        }
        return outL;
    }
}

// What the server needs from the window. The defaults refuse; tests pass a page of their own.
sealed class UiAgentHost
{
    public Func<bool> Enabled = () => false;
    public Func<bool> MachineShown = () => false; // a tab of another machine is on the screen
    public Func<bool> ShotEnabled = () => false; // the separate switch for screenshots
    public Func<bool> SystemOn = () => false; // the separate switch for the computer's numbers
    public Func<string> System = () => UiAgentCore.Fail("internal", "not available");
    public Func<string> AppVersion = () => "0";

    // Asks the page. Null when it did not answer within PageMs.
    public Func<string, JsonObject, string> Page = (op, a) => null;

    public Func<JsonObject, string> Fence = a => UiAgentCore.Fail("internal", "not available");
    public Func<JsonObject, string> Processes = a => UiAgentCore.Fail("internal", "not available");
    public Func<JsonObject, string> Screenshot = a => UiAgentCore.Fail("internal", "not available");
    public Func<JsonNode, JsonNode> EnrichState = n => n;

    public Func<string, string> SetBackground = path => UiAgentCore.Fail("internal", "not available"); // app/UiStyle.cs
    public Func<string, string, string, int, string> AddNote = (text, color, group, caller) => UiAgentCore.Fail("internal", "not available"); // app/NotesHost.cs
    public Func<JsonElement, int, long, string> Keys = (r, pid, start) => UiAgentCore.Fail("internal", "not available"); // project keys (app/VaultAgent.cs)

    // The folder the window started a session in, not what its terminal says later. Null when unknown.
    public Func<int, string> StartCwd = id => null;
    public Action<int> Nap = ms => Thread.Sleep(ms);
    public Func<int, List<WatchRecord.Call>> Record = id => null; // the open tool calls in the session's Claude record; null when unknown

    // An agent created this session: nothing may be typed into it until the user touched it.
    public Action<int> AgentCreated = id => { };
    public Action<string> Audit = s => { };
    public Action<bool> Blocked = b => { }; // true when another program has the pipe name, false when it is free again
    public Func<DateTime> Now = () => DateTime.UtcNow;

    // For typing, answering and reading (app/UiDriveCore.cs). The switches are read again for every call.
    public Func<bool> TypeOn = () => false,
        AnswerOn = () => false,
        ReadOn = () => false;
    public Func<int, int> CallerSession = pid => 0; // the session that a client process runs in; 0 when it cannot be traced
    public Func<int, long> Received = id => -1; // how many output frames the window got for the session (FenceGate)
    public Func<int, bool> IsLocal = id => false; // runs with a local model
    public Func<int, bool> IsMade = id => true; // made by an agent and not yet touched by the user
    public delegate bool CreatorFn(int id, out int creator);
    public CreatorFn Creator = (int id, out int c) =>
    {
        c = -1;
        return false;
    };
    public Action<int, int> SetCreator = (id, c) => { };
    public Func<int> MadeLive = () => int.MaxValue;
    public Action<int, string, int> QueueMessage = (id, m, creator) => { }; // creator is noted as the driver before each attempt to type
    public Action<string> Toast = s => { };
    public Func<string, (string top, string print)> Tree = cwd => (null, null); // the state of the git work folder (app/WorkTree.cs); null when unknown
    public Func<int, bool> ClaudeLive = id => false; // Claude runs under that session's shell now
    public Func<int, bool> ClaudeAlone = id => false; // and it is the only program that the shell runs
    public Func<bool> GraphOk = () => true; // the list of who drives whom was loaded and saved without an error
    public Func<int, long> PidStart = pid => 0; // start time of a process, because process ids are used again

    public WatcherHub Hub = null;
    public Func<Watcher, string, string> SaveSummary = (w, s) => null;
    public Action<Watcher, int, string, string, string, string> Escalate = (w, s, hash, tool, cat, command) => { }; // command: the masked command or path of the question
}

// Typing, answering and reading are in app/UiDriveCore.cs.
sealed partial class UiAgentServer
{
    readonly UiAgentHost h;
    readonly string pipeName;
    readonly RateLimiter control = new RateLimiter(UiAgentCore.ControlPerMinute, TimeSpan.FromMinutes(1));
    readonly RateLimiter pictures = new RateLimiter(UiAgentCore.PicturesPerHour, TimeSpan.FromHours(1));
    readonly RateLimiter notes = new RateLimiter(UiAgentCore.NotesPerHour, TimeSpan.FromHours(1));
    readonly RateLimiter create = new RateLimiter(UiAgentCore.CreatePerHour, TimeSpan.FromHours(1));
    readonly RateLimiter reads = new RateLimiter(UiAgentCore.ReadPerMinute, TimeSpan.FromMinutes(1));
    readonly RateLimiter fences = new RateLimiter(UiAgentCore.FencePerSecond, TimeSpan.FromSeconds(1));
    readonly RateLimiter all = new RateLimiter(UiAgentCore.RequestsPerSecond, TimeSpan.FromSeconds(1));
    volatile bool stop;
    int live;
    public string FailedReason; // set while another program has the pipe name

    public UiAgentServer(UiAgentHost host, string name = null)
    {
        h = host;
        pipeName = name ?? UiAgentCore.PipeName;
    }

    // ---- One request line, one response line ----
    public string Handle(string line)
    {
        return Handle(line, 0);
    }

    // callerPid: the process of the client, 0 when unknown.
    public string Handle(string line, int callerPid, long callerStart = 0)
    {
        string op = "?";
        string res = HandleInner(line, callerPid, callerStart, ref op, out List<int> ids, out string extra);
        string code = res.StartsWith("{\"ok\":true") ? "ok" : Code(res);
        if ((op == "hello" || op == "keys-result") && code == "ok")
            return res; // harmless and frequent
        // The session host asks this before every write: logged only when a session waits for an answer, or on failure.
        if (op == "fence" && code == "ok" && !res.Contains("\"asking\":true"))
            return res;
        if (op == "fence" && code == "ok")
            code = "ok asking";
        var cw = curW;
        curW = null;
        if (cw != null && h.Hub != null && op != "watch" && op != "watcher-info")
            h.Hub.Note(cw, TextClean.Clean(op, 20) + (ids.Count > 0 ? " s=" + ids[0] : "") + " " + code);
        h.Audit(
            TextClean.Clean(op, 20).Replace(' ', '_')
                + (ids.Count > 0 ? " s=" + string.Join(",", ids.GetRange(0, Math.Min(ids.Count, 20))) + (ids.Count > 20 ? ",..." : "") : "")
                + extra
                + " "
                + code
                + NewId(res)
        );
        return res;
    }

    static string Code(string res)
    {
        try
        {
            using (var d = JsonDocument.Parse(res))
                return d.RootElement.GetProperty("error").GetString();
        }
        catch
        {
            return "internal";
        }
    }

    static string NewId(string res)
    {
        try
        {
            using (var d = JsonDocument.Parse(res))
                if (
                    d.RootElement.TryGetProperty("data", out var dv)
                    && dv.ValueKind == JsonValueKind.Object
                    && dv.TryGetProperty("newSession", out var n)
                    && n.ValueKind == JsonValueKind.Number
                )
                    return " new=" + n.GetInt32();
        }
        catch { }
        return "";
    }

    string HandleInner(string line, int callerPid, long callerStart, ref string op, out List<int> ids, out string extra)
    {
        ids = new List<int>();
        extra = "";
        if (!all.Take(h.Now()))
        {
            op = "any";
            return UiAgentCore.Fail("rate_limited", "at most " + UiAgentCore.RequestsPerSecond + " requests per second");
        }
        if (line == null)
            return UiAgentCore.Fail("bad_request", "the request is not one line of at most 256 KB sent within 5 s");
        JsonElement r;
        try
        {
            using (var d = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 16 }))
                r = d.RootElement.Clone();
        }
        catch
        {
            return UiAgentCore.Fail("bad_request", "not JSON");
        }
        if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("op", out var ov) || ov.ValueKind != JsonValueKind.String)
            return UiAgentCore.Fail("bad_request", "a request is {\"op\":\"<name>\", ...}");
        op = ov.GetString();
        // the switch for the window is not asked: every use of a key has the user's own yes (app/VaultAgent.cs)
        if (op == "keys")
        {
            op = "keys-" + VaultAgent.What(r);
            try
            {
                return h.Keys(r, callerPid, callerStart);
            }
            catch
            {
                return UiAgentCore.Fail("internal", "the request with keys failed");
            }
        }
        if (!UiAgentCore.Known(op))
        {
            op = "unknown";
            return UiAgentCore.Fail("bad_request", "unknown op");
        }
        if (op == "hello")
            return UiAgentCore.Ok(
                new
                {
                    version = 1,
                    enabled = h.Enabled(),
                    screenshot = h.ShotEnabled(),
                    app = "Chilli",
                    appVersion = h.AppVersion(),
                }
            );
        bool gated = op != "fence";
        var now = h.Now();
        if (!gated && !fences.Take(now))
            return UiAgentCore.Fail("rate_limited", "at most " + UiAgentCore.FencePerSecond + " fence calls per second");
        if (gated && !h.Enabled())
            return UiAgentCore.Fail("disabled", "disabled: switch on 'Let an agent control the window' in Settings");
        string why;
        JsonObject a;
        try
        {
            why = UiAgentCore.Validate(op, r, out a, out ids, out extra);
        }
        catch
        {
            ids = new List<int>();
            extra = "";
            return UiAgentCore.Fail("bad_request", "the request could not be read (bad text or numbers)");
        }
        if (why != null)
            return UiAgentCore.Fail("bad_request", why);
        // Agents have no access to other machines: the id of such a tab anywhere in a request is refused, for fence too.
        if (MachineIds.Any(ids) || MachineIds.Holds(a))
            return UiAgentCore.Fail("refused", "refused: that tab is on another machine; agents have no access to machines");
        if (UiDrive.Is(op))
        {
            try
            {
                return HandleDrive(op, a, callerPid, callerStart, ref extra);
            }
            catch (Exception ex)
            {
                return UiAgentCore.Fail("internal", TextClean.Clean(ex.Message, 200));
            }
        }
        if (Array.IndexOf(UiAgentCore.Reads, op) >= 0 && !reads.Take(now))
            return UiAgentCore.Fail("rate_limited", "at most " + UiAgentCore.ReadPerMinute + " reads per minute");
        if (Array.IndexOf(UiAgentCore.Controls, op) >= 0)
        {
            if (!control.Take(now))
                return UiAgentCore.Fail("rate_limited", "at most " + UiAgentCore.ControlPerMinute + " control ops per minute");
            if (op == "background" && !pictures.Take(now))
                return UiAgentCore.Fail("rate_limited", "at most " + UiAgentCore.PicturesPerHour + " background pictures per hour");
            if (op == "note" && !notes.Take(now))
                return UiAgentCore.Fail("rate_limited", "at most " + UiAgentCore.NotesPerHour + " notes per hour");
            if (op == "split" && !create.Take(now))
                return UiAgentCore.Fail("rate_limited", "at most " + UiAgentCore.CreatePerHour + " new sessions per hour");
        }
        try
        {
            if (op == "fence")
                return h.Fence(a);
            if (op == "processes")
            {
                // The page knows which sessions exist, the window adds their processes.
                string known = h.Page("sessions", new JsonObject());
                if (known == null)
                    return Busy();
                using (var kd = JsonDocument.Parse(known))
                {
                    if (!kd.RootElement.TryGetProperty("ok", out var kok) || kok.ValueKind != JsonValueKind.True)
                        return Pass(known);
                    var list = new JsonArray();
                    foreach (var x in kd.RootElement.GetProperty("data").GetProperty("ids").EnumerateArray())
                        if (!MachineIds.Is(x.GetInt32()))
                            list.Add(x.GetInt32());
                    if (a.ContainsKey("session"))
                    {
                        bool found = false;
                        foreach (var x in list)
                            if (x.GetValue<int>() == a["session"].GetValue<int>())
                                found = true;
                        if (!found)
                            return UiAgentCore.Fail("no_such_session", "no session " + a["session"]);
                    }
                    a["known"] = list;
                }
                return h.Processes(a);
            }
            if (op == "split")
            {
                if (callerPid > 0 && h.IsLocal(h.CallerSession(callerPid)))
                    return UiAgentCore.Fail("refused", "refused: a session with a local model cannot start other sessions");
                // The new session starts in the start folder of the other one or inside it. What a terminal printed later
                // does not count, because a program can change that.
                int src = a["session"].GetValue<int>();
                string start = h.StartCwd(src);
                if (string.IsNullOrEmpty(start) || !SafePath.IsLocalDrivePath(start))
                    return UiAgentCore.Fail("refused", "the window does not know the folder that session started in");
                string want = a.ContainsKey("cwd") ? a["cwd"].GetValue<string>() : start;
                if (!UiAgentCore.Inside(want, start))
                    return UiAgentCore.Fail("refused", "cwd must be the session's own start folder or a folder inside it");
                if (!UiAgentCore.NoLinkBelow(want, start))
                    return UiAgentCore.Fail("refused", "the folder is reached through a link (junction / symbolic link): not allowed");
                if (!UiAgentCore.FixedDrive(want) || !Directory.Exists(want))
                    return UiAgentCore.Fail("refused", "the folder is not on a fixed local disk or does not exist");
                a["cwd"] = Path.GetFullPath(want);
                a["deadline"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + UiAgentCore.PageMs - 300; // the page refuses a split that comes too late
                string sr = h.Page(op, a);
                if (sr == null)
                    return Busy();
                string pr = Pass(sr);
                try
                {
                    var nn = JsonNode.Parse(pr);
                    if (nn?["data"]?["newSession"] is JsonValue nv && nv.TryGetValue(out int nid) && nid > 0)
                        h.AgentCreated(nid);
                }
                catch { }
                return pr;
            }
            if (op == "note")
                return callerPid > 0 && h.CallerSession(callerPid) is int from && from > 0
                    ? h.AddNote(a["text"].GetValue<string>(), a["color"].GetValue<string>(), a["group"].GetValue<string>(), from)
                    : UiAgentCore.Fail("refused", "refused: only a program inside a Chilli session can add a note");
            if (op == "background")
                return callerPid > 0 && h.CallerSession(callerPid) is int owner && owner > 0
                    ? h.SetBackground(a["path"].GetValue<string>())
                    : UiAgentCore.Fail("refused", "refused: only a program inside a Chilli session can set the background");
            if (op == "system")
                return h.SystemOn()
                    ? h.System()
                    : UiAgentCore.Fail("disabled", "disabled: switch on 'Let an agent see system usage' in Settings > System");
            if (op == "screenshot")
            {
                // A picture shows terminal text, chat and files, so it has its own switch.
                if (!h.ShotEnabled())
                    return UiAgentCore.Fail(
                        "disabled",
                        "disabled: screenshots need their own switch 'Let an agent see the window' in Settings (agent.uiScreenshot)"
                    );
                if (h.MachineShown())
                    return UiAgentCore.Fail("refused", "refused: a tab of another machine is open; agents get no picture of it");
                string chk = h.Page("check", new JsonObject());
                if (chk == null)
                    return Busy();
                string p = Pass(chk);
                if (!p.StartsWith("{\"ok\":true"))
                    return p;
                return h.Screenshot(a);
            }
            // the file belongs to the session that opens it, not to the one on the screen
            if (op == "open-file")
                a["by"] = callerPid > 0 ? h.CallerSession(callerPid) : 0;
            string reply = h.Page(op, a);
            if (reply == null)
                return Busy();
            if (op == "state")
                return EnrichState(reply);
            return Pass(reply);
        }
        catch (Exception ex)
        {
            return UiAgentCore.Fail("internal", TextClean.Clean(ex.Message, 200));
        }
    }

    static string Busy()
    {
        return UiAgentCore.Fail("window_busy", "the window did not answer within 4 s");
    }

    // The page's reply with only the known fields; an unknown code becomes "internal".
    internal static string Pass(string reply)
    {
        try
        {
            var n = JsonNode.Parse(reply) as JsonObject;
            if (n == null)
                return UiAgentCore.Fail("internal", "bad page reply");
            if (n["ok"] is JsonValue okv && okv.TryGetValue(out bool ok) && ok)
                return JsonSerializer.Serialize(new JsonObject { ["ok"] = true, ["data"] = n["data"]?.DeepClone() ?? new JsonObject() });
            string code = n["error"] is JsonValue ev && ev.TryGetValue(out string c) ? c : "internal";
            string msg = n["message"] is JsonValue mv && mv.TryGetValue(out string m) ? m : "";
            return UiAgentCore.Fail(code, TextClean.Clean(msg, 300));
        }
        catch
        {
            return UiAgentCore.Fail("internal", "bad page reply");
        }
    }

    string EnrichState(string reply)
    {
        string p = Pass(reply);
        if (!p.StartsWith("{\"ok\":true"))
            return p;
        var n = JsonNode.Parse(p) as JsonObject;
        MachineIds.Strip(n["data"]); // agents are not told about tabs of other machines
        n["data"] = h.EnrichState(n["data"]);
        return n.ToJsonString();
    }

    // ---- The pipe ----
    public void Start()
    {
        new Thread(Listen) { IsBackground = true, Name = "ui-agent" }.Start();
    }

    public void Stop()
    {
        stop = true;
    }

    const int MaxConnections = 5; // at most two of them can be long waits
    const int MaxCreateFailures = 20;
    readonly SemaphoreSlim slots = new SemaphoreSlim(MaxConnections);

    NamedPipeServerStream Create()
    {
        var ps = new PipeSecurity();
        ps.AddAccessRule(
            new PipeAccessRule(
                WindowsIdentity.GetCurrent().User,
                PipeAccessRights.FullControl,
                System.Security.AccessControl.AccessControlType.Allow
            )
        );
        // No client from the network, not even with the user's own name and password.
        ps.AddAccessRule(
            new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl,
                System.Security.AccessControl.AccessControlType.Deny
            )
        );
        // While none of our pipes exists, creating one fails when another process already has the name.
        var opts = PipeOptions.Asynchronous | (Volatile.Read(ref live) == 0 ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        var s = NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            MaxConnections + 1,
            PipeTransmissionMode.Byte,
            opts,
            0,
            0,
            ps
        );
        Interlocked.Increment(ref live);
        return s;
    }

    void Listen()
    {
        int failures = 0;
        while (!stop)
        {
            slots.Wait();
            NamedPipeServerStream srv = null;
            try
            {
                bool wasFirst = Volatile.Read(ref live) == 0;
                try
                {
                    srv = Create();
                }
                catch (Exception ex)
                {
                    slots.Release();
                    if (wasFirst && (ex is UnauthorizedAccessException || ex is IOException))
                    {
                        // Another program has the name: say so once, and look again until it is free.
                        if (FailedReason == null)
                        {
                            FailedReason = "the pipe name is already in use by another process";
                            h.Audit("pipe refused name-in-use");
                            try
                            {
                                h.Blocked(true);
                            }
                            catch { }
                        }
                        for (int i = 0; i < 25 && !stop; i++)
                            Thread.Sleep(200);
                        continue;
                    }
                    if (++failures > MaxCreateFailures)
                    {
                        FailedReason = "could not create the pipe";
                        h.Audit("pipe failed");
                        return;
                    }
                    Thread.Sleep(200);
                    continue;
                }
                failures = 0;
                if (FailedReason != null)
                {
                    FailedReason = null;
                    h.Audit("pipe free again");
                    try
                    {
                        h.Blocked(false);
                    }
                    catch { }
                }
                srv.WaitForConnection();
                var conn = srv;
                new Thread(() => Serve(conn)) { IsBackground = true, Name = "ui-agent-conn" }.Start();
                srv = null; // Serve owns it now and gives the slot back
            }
            catch
            {
                if (srv != null)
                {
                    try
                    {
                        srv.Dispose();
                    }
                    catch { }
                    Interlocked.Decrement(ref live);
                    slots.Release();
                }
                Thread.Sleep(200);
            }
        }
    }

    void Serve(NamedPipeServerStream s)
    {
        try
        {
            string why = UiAgentCore.ClientCheck(UiAgentClient.UserOf(s), WindowsIdentity.GetCurrent().User);
            if (why != null)
            {
                h.Audit("connect refused client-user");
                return;
            }
            int cpid = UiAgentClient.PidOf(s);
            long cstart = 0;
            try
            {
                cstart = cpid > 0 ? h.PidStart(cpid) : 0;
            }
            catch { }
            var rd = new LineReader(s);
            var end = DateTime.UtcNow.AddMilliseconds(UiAgentCore.ConnectionMs);
            int n = 0;
            while (!stop && s.IsConnected && DateTime.UtcNow < end && n++ < UiAgentCore.MaxRequestsPerConnection)
            {
                int left = (int)Math.Max(1, Math.Min(UiAgentCore.LineMs, (end - DateTime.UtcNow).TotalMilliseconds));
                string line = rd.Read(UiAgentCore.MaxLine, left, out int st);
                if (st == 1 || st == 2)
                    break; // closed or idle
                if (line == null)
                {
                    // Too long or too slow: answer once, then close.
                    Write(s, UiAgentCore.Fail("bad_request", "the request is not one line of at most 256 KB sent within 5 s"));
                    h.Audit("? bad_request");
                    break;
                }
                if (line.Trim().Length == 0)
                    continue;
                Write(s, Handle(line, cpid, cstart));
            }
        }
        catch { }
        finally
        {
            // Closing drops bytes that the client did not read yet: give it up to a second.
            Task.Run(() =>
                {
                    try
                    {
                        s.WaitForPipeDrain();
                    }
                    catch { }
                })
                .Wait(1000);
            try
            {
                s.Dispose();
            }
            catch { }
            Interlocked.Decrement(ref live);
            slots.Release();
        }
    }

    // A client that never reads cannot hold the thread: after WriteMs the connection is dropped.
    static void Write(Stream s, string line)
    {
        var b = Encoding.UTF8.GetBytes(line + "\n");
        var t = s.WriteAsync(b, 0, b.Length);
        if (!t.Wait(UiAgentCore.WriteMs))
            throw new IOException("the client does not read");
        s.Flush();
    }
}

// Which process and which user are at the other end of a server pipe.
static class UiAgentClient
{
#if MAC
    public static int PidOf(NamedPipeServerStream s)
    {
        try
        {
            return MacNative.chilli_peer((int)s.SafePipeHandle.DangerousGetHandle(), out int pid, out _) == 0 ? pid : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static SecurityIdentifier UserOf(NamedPipeServerStream s)
    {
        try
        {
            return MacNative.chilli_peer((int)s.SafePipeHandle.DangerousGetHandle(), out _, out int uid) == 0
                ? new SecurityIdentifier(uid)
                : null;
        }
        catch
        {
            return null;
        }
    }
#else
    [DllImport("kernel32", SetLastError = true)]
    static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("advapi32", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("kernel32")]
    static extern bool CloseHandle(IntPtr h);

    public static int PidOf(NamedPipeServerStream s)
    {
        try
        {
            return GetNamedPipeClientProcessId(s.SafePipeHandle, out uint pid) ? (int)pid : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static SecurityIdentifier UserOf(NamedPipeServerStream s)
    {
        try
        {
            if (!GetNamedPipeClientProcessId(s.SafePipeHandle, out uint pid) || pid == 0)
                return null;
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero)
                return null;
            try
            {
                if (!OpenProcessToken(h, 0x0008, out IntPtr tok))
                    return null;
                try
                {
                    using (var id = new WindowsIdentity(tok))
                        return id.User;
                }
                finally
                {
                    CloseHandle(tok);
                }
            }
            finally
            {
                CloseHandle(h);
            }
        }
        catch
        {
            return null;
        }
    }
#endif
}

// Sets CHILLI_SESSION_ID and CHILLI_TAB_ID in every session the window starts. They go in front of the shell command, so
// this also works with an older session host.
static class SessionEnv
{
    public static string Id(int id)
    {
        return Math.Max(0, id).ToString(CultureInfo.InvariantCulture);
    }

    public static string PowerShell(int id)
    {
        string n = Id(id);
        return "$env:CHILLI_SESSION_ID='" + n + "';$env:CHILLI_TAB_ID='" + n + "'; ";
    }

    public static string Cmd(int id)
    {
        string n = Id(id);
        return "set \"CHILLI_SESSION_ID=" + n + "\"&& set \"CHILLI_TAB_ID=" + n + "\"";
    }

    // The form of a launcher with a command (web/launchers.js). Any other custom command stays as it is.
    static readonly Regex LauncherCmd = new Regex(@"^powershell\.exe -NoLogo -NoExit -EncodedCommand ([A-Za-z0-9+/]+={0,2})$");

    // prefix: more PowerShell text in front, for the current PATH. id 0 sets no session variables.
    public static string WrapCustom(string custom, int id, string prefix = "")
    {
        var m = LauncherCmd.Match(custom ?? "");
        if (!m.Success)
            return custom;
        try
        {
            string script = Encoding.Unicode.GetString(Convert.FromBase64String(m.Groups[1].Value));
            return "powershell.exe -NoLogo -NoExit -EncodedCommand "
                + Convert.ToBase64String(Encoding.Unicode.GetBytes((id > 0 ? PowerShell(id) : "") + prefix + script));
        }
        catch
        {
            return custom;
        }
    }
}

// What the page last said about each session: its kind and whether it waits for an answer. The pipe threads read it without
// asking the window thread. Old facts do not count as known: all entries become unknown when the session host is lost or
// the page reloads, and one entry when its session printed more than StaleMs after the page's last report.
sealed class AskCache
{
    public const long StaleMs = 3000;

    public struct E
    {
        public string Kind;
        public bool Asking,
            Known;
        public long At;
    }

    readonly ConcurrentDictionary<int, E> m = new ConcurrentDictionary<int, E>();
    public Func<long> Now = () => Environment.TickCount64;
    public Func<int, long> LastOutput = id => 0; // tick of the session's last output, 0 when there was none

    public void Set(int id, string kind, bool asking, bool known)
    {
        if (id > 0)
            m[id] = new E
            {
                Kind = kind == "claude" ? "claude" : "shell",
                Asking = asking,
                Known = known,
                At = Now(),
            };
    }

    public void Remove(int id)
    {
        m.TryRemove(id, out _);
    }

    public void Clear()
    {
        m.Clear();
    }

    public void MarkAllUnknown()
    {
        foreach (var k in m.Keys)
            if (m.TryGetValue(k, out var e))
            {
                e.Known = false;
                m[k] = e;
            }
    }

    public int Count => m.Count;

    // For the ids in the request, or for all sessions when it names none.
    public List<(int id, string kind, bool known, bool asking)> Look(JsonObject a)
    {
        var ids = new List<int>();
        if (a != null && a["sessions"] is JsonArray arr)
            foreach (var x in arr)
                ids.Add(x.GetValue<int>());
        else
        {
            ids.AddRange(m.Keys);
            ids.Sort();
        }
        var list = new List<(int id, string kind, bool known, bool asking)>();
        foreach (int id in ids)
        {
            if (!m.TryGetValue(id, out var e))
            {
                list.Add((id, null, false, false));
                continue;
            }
            long last = LastOutput(id);
            bool stale = last > 0 && last - e.At > StaleMs;
            list.Add((id, e.Kind, e.Known && !stale, e.Asking));
        }
        return list;
    }

    public string Answer(JsonObject a)
    {
        var list = new List<object>();
        foreach (var (id, kind, known, asking) in Look(a))
            list.Add(
                new
                {
                    id,
                    kind,
                    known,
                    asking,
                }
            );
        return UiAgentCore.Ok(new { sessions = list });
    }
}

// Decides what is known about a session, by counting output frames, never by the clock. The page answers with the number
// of frames it has read. A session is known only when the page says so, the host is connected, the session is not waiting
// to be attached again, and that number equals the received count both before the page was asked and after it answered.
// Everything else is not known; a cached "asking" still wins.
sealed class FenceGate
{
    readonly ConcurrentDictionary<int, long> recv = new ConcurrentDictionary<int, long>();
    readonly ConcurrentDictionary<int, byte> waiting = new ConcurrentDictionary<int, byte>(); // sessions not attached again yet
    volatile bool hostOk;

    public void HostUp()
    {
        hostOk = true;
    }

    public void HostLost(IEnumerable<int> sessions)
    {
        hostOk = false;
        if (sessions != null)
            foreach (var k in sessions)
                waiting[k] = 0;
        foreach (var k in recv.Keys)
            waiting[k] = 0;
    }

    public void FrameIn(char type, int id)
    {
        if (type == 'O' || type == 'Y')
            recv.AddOrUpdate(id, 1, (k, v) => v + 1);
        else if (type == 'Z' || type == 'N')
            waiting.TryRemove(id, out _); // its history was sent, or it started on the new host
    }

    public long Received(int id)
    {
        return recv.TryGetValue(id, out long v) ? v : 0;
    }

    public bool Awaiting(int id)
    {
        return waiting.ContainsKey(id);
    }

    public string Fence(JsonObject a, AskCache cache, Func<JsonObject, string> page, Func<int, bool> agentMade = null)
    {
        try
        {
            var cached = new Dictionary<int, (string kind, bool asking)>();
            foreach (var s in cache.Look(a))
                cached[s.id] = (s.kind, s.asking);
            var ids = new List<int>(cached.Keys);
            if (a != null && a["sessions"] is JsonArray arr)
            {
                ids.Clear();
                foreach (var x in arr)
                    ids.Add(x.GetValue<int>());
            }
            var before = new Dictionary<int, long>();
            foreach (var k in ids)
                before[k] = Received(k);
            string reply = null;
            try
            {
                reply = page(a);
            }
            catch { }
            var fresh = new Dictionary<int, JsonObject>();
            if (reply != null)
                try
                {
                    var r = JsonNode.Parse(reply) as JsonObject;
                    if (
                        r != null
                        && r["ok"] is JsonValue okv
                        && okv.TryGetValue(out bool ok)
                        && ok
                        && r["data"]?["sessions"] is JsonArray fs
                    )
                        foreach (var n in fs)
                            if (n is JsonObject o && o["id"] is JsonValue iv && iv.TryGetValue(out int id))
                                fresh[id] = o;
                }
                catch
                {
                    fresh.Clear();
                }
            bool host = hostOk;
            if (!(a != null && a["sessions"] is JsonArray))
            {
                foreach (var k in fresh.Keys)
                    if (!ids.Contains(k))
                        ids.Add(k);
                ids.Sort();
            }
            var outL = new JsonArray();
            foreach (int id in ids)
            {
                cached.TryGetValue(id, out var c);
                bool known = false,
                    asking = c.asking;
                string kind = c.kind,
                    reason = "";
                if (fresh.TryGetValue(id, out var n))
                {
                    reason = n["reason"] is JsonValue rv && rv.TryGetValue(out string rs) ? TextClean.Clean(rs, 80) : "";
                    bool pk = n["known"] is JsonValue kv && kv.TryGetValue(out bool k0) && k0;
                    bool pa = n["asking"] is JsonValue av && av.TryGetValue(out bool a0) && a0;
                    long echo = n["seq"] is JsonValue sv && sv.TryGetValue(out long q) ? q : -1;
                    string pkind = n["kind"] is JsonValue kd && kd.TryGetValue(out string ks) ? ks : null;
                    known = pk && host && !Awaiting(id) && before.TryGetValue(id, out long b0) && echo == b0 && Received(id) == b0;
                    asking = pa || (!known && c.asking);
                    kind =
                        pkind == "claude" ? "claude"
                        : pkind == "shell" ? "shell"
                        : kind;
                }
                if (!fresh.ContainsKey(id))
                    reason = reply == null ? "the window did not answer in time" : "unknown session";
                if (agentMade != null && agentMade(id))
                {
                    asking = true;
                    reason = "new session not yet seen by the owner";
                }
                var o = new JsonObject
                {
                    ["id"] = id,
                    ["kind"] = kind,
                    ["known"] = known,
                    ["asking"] = asking,
                    ["reason"] = reason,
                };
                if (known && n != null && n["busy"] is JsonValue bv && bv.TryGetValue(out bool busy))
                    o["busy"] = busy;
                outL.Add(o);
            }
            return new JsonObject
            {
                ["ok"] = true,
                ["data"] = new JsonObject { ["sessions"] = outL },
            }.ToJsonString();
        }
        catch
        {
            return UiAgentCore.Fail("internal", "fence failed");
        }
    }
}

// Which sessions an agent created and in which folder each session started. The window keeps this on disk, so a reload or
// a restart does not lose it.
//   made   created by an agent; ends only when the user clicks into the session (Touch) or it closes (Close)
//   seen   the user clicked into it, so a session from chilli-cli is not blocked again at every start
//   start  the folder the session started in
// Ids are used again, so each entry belongs to one instance of a session (the host's random "inst"). seen is dropped
// unless the instance is proven the same; start is dropped when it is proven another one.
sealed class AgentSessions
{
    readonly object g = new object();
    readonly HashSet<int> made = new HashSet<int>(),
        seen = new HashSet<int>();
    readonly Dictionary<int, string> start = new Dictionary<int, string>();
    readonly Dictionary<int, string> cur = new Dictionary<int, string>(),
        seenInst = new Dictionary<int, string>(),
        startInst = new Dictionary<int, string>();

    static string Get(Dictionary<int, string> d, int id)
    {
        return d.TryGetValue(id, out string v) ? v : null;
    }

    public bool IsMade(int id)
    {
        lock (g)
            return made.Contains(id);
    }

    public List<int> MadeIds()
    {
        lock (g)
        {
            var l = new List<int>(made);
            l.Sort();
            return l;
        }
    }

    public bool IsSeen(int id)
    {
        lock (g)
            return seen.Contains(id);
    }

    public void SetInst(int id, string inst)
    {
        if (id <= 0)
            return;
        lock (g)
        {
            if (string.IsNullOrEmpty(inst))
                cur.Remove(id);
            else
                cur[id] = inst;
        }
    }

    public bool Mark(int id)
    {
        if (id <= 0)
            return false;
        lock (g)
        {
            made.Add(id);
            seen.Remove(id);
            seenInst.Remove(id);
        }
        return true;
    }

    public bool Touch(int id)
    {
        if (id <= 0)
            return false;
        lock (g)
        {
            seen.Add(id);
            string ci = Get(cur, id);
            if (ci != null)
                seenInst[id] = ci;
            else
                seenInst.Remove(id);
            return made.Remove(id);
        }
    }

    public void Close(int id)
    {
        lock (g)
        {
            made.Remove(id);
            seen.Remove(id);
            start.Remove(id);
            seenInst.Remove(id);
            startInst.Remove(id);
        }
    }

    public string StartOf(int id)
    {
        lock (g)
            return Get(start, id);
    }

    public void SetStart(int id, string cwd)
    {
        if (id > 0 && SafePath.IsLocalDrivePath(cwd))
            lock (g)
                PutStart(id, cwd);
    }

    // A new session with this id, not a restart: nothing that the user did to an older one counts.
    public bool NewStart(int id, string cwd)
    {
        if (id <= 0)
            return false;
        lock (g)
        {
            seen.Remove(id);
            seenInst.Remove(id);
            if (!SafePath.IsLocalDrivePath(cwd))
            {
                start.Remove(id);
                startInst.Remove(id);
                return true;
            }
            PutStart(id, cwd);
            return true;
        }
    }

    // The window starts this session again, in the folder recorded for it: the record goes on with the new instance, which
    // the next list of the host names.
    public void Restarted(int id, string cwd)
    {
        lock (g)
            if (cwd != null && Get(start, id) == cwd)
            {
                startInst.Remove(id);
                cur.Remove(id);
            }
    }

    // The caller holds the lock.
    void PutStart(int id, string cwd)
    {
        start[id] = cwd;
        string inst = Get(cur, id);
        if (inst != null)
            startInst[id] = inst;
        else
            startInst.Remove(id);
    }

    // Records the folder only when there is none yet.
    public bool FirstStart(int id, string cwd)
    {
        if (id <= 0 || !SafePath.IsLocalDrivePath(cwd))
            return false;
        lock (g)
        {
            if (start.ContainsKey(id))
                return false;
            start[id] = cwd;
            return true;
        }
    }

    // Drops what is neither running nor in the saved tabs. Returns the running chilli-cli sessions that are blocked now
    // because the user has not seen them. inst: the instance per running session, missing with an older host.
    public List<int> Prune(ISet<int> live, ISet<int> saved, ISet<int> fromCli, out bool changed)
    {
        return Prune(live, saved, fromCli, null, out changed);
    }

    public List<int> Prune(ISet<int> live, ISet<int> saved, ISet<int> fromCli, IDictionary<int, string> inst, out bool changed)
    {
        var fenced = new List<int>();
        changed = false;
        lock (g)
        {
            if (inst != null)
            {
                cur.Clear();
                foreach (var kv in inst)
                    if (live.Contains(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                        cur[kv.Key] = kv.Value;
            }
            foreach (int k in new List<int>(seen))
            {
                string ci = Get(cur, k),
                    si = Get(seenInst, k);
                if (live.Contains(k) && (ci == null || si == null || ci != si))
                {
                    seen.Remove(k);
                    seenInst.Remove(k);
                    changed = true;
                }
            }
            foreach (int k in new List<int>(start.Keys))
            {
                if (!live.Contains(k))
                    continue;
                string ci = Get(cur, k),
                    st = Get(startInst, k);
                if (ci != null && st != null && ci != st)
                {
                    start.Remove(k);
                    startInst.Remove(k);
                    changed = true;
                }
                else if (ci != null && st == null)
                {
                    startInst[k] = ci;
                    changed = true;
                }
            }
            bool Gone(int k) => !live.Contains(k) && !saved.Contains(k);
            foreach (var k in new List<int>(start.Keys))
                if (Gone(k))
                {
                    start.Remove(k);
                    startInst.Remove(k);
                    changed = true;
                }
            changed |= made.RemoveWhere(Gone) > 0;
            foreach (var k in new List<int>(seen))
                if (Gone(k))
                {
                    seen.Remove(k);
                    seenInst.Remove(k);
                    changed = true;
                }
            foreach (int k in fromCli)
                if (live.Contains(k) && !seen.Contains(k) && made.Add(k))
                {
                    fenced.Add(k);
                    changed = true;
                }
        }
        return fenced;
    }

    static SortedDictionary<string, string> Ser(Dictionary<int, string> d)
    {
        var o = new SortedDictionary<string, string>();
        foreach (var kv in d)
            o[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
        return o;
    }

    public string Save()
    {
        lock (g)
        {
            var m = new List<int>(made);
            m.Sort();
            var s = new List<int>(seen);
            s.Sort();
            return JsonSerializer.Serialize(
                new
                {
                    made = m,
                    seen = s,
                    start = Ser(start),
                    seenInst = Ser(seenInst),
                    startInst = Ser(startInst),
                }
            );
        }
    }

    static void LoadMap(JsonElement r, string key, Action<int, string> put)
    {
        if (r.TryGetProperty(key, out var s) && s.ValueKind == JsonValueKind.Object)
            foreach (var p in s.EnumerateObject())
                if (int.TryParse(p.Name, out int id) && id > 0 && p.Value.ValueKind == JsonValueKind.String)
                    put(id, p.Value.GetString());
    }

    public void Load(string json)
    {
        if (json == null)
            return;
        using (var d = JsonDocument.Parse(json))
        {
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
                return;
            lock (g)
            {
                if (r.TryGetProperty("made", out var m) && m.ValueKind == JsonValueKind.Array)
                    foreach (var x in m.EnumerateArray())
                        if (x.TryGetInt32(out int id) && id > 0)
                            made.Add(id);
                if (r.TryGetProperty("seen", out var sn) && sn.ValueKind == JsonValueKind.Array)
                    foreach (var x in sn.EnumerateArray())
                        if (x.TryGetInt32(out int id) && id > 0)
                            seen.Add(id);
                LoadMap(r, "seenInst", (id, v) => seenInst[id] = v);
                LoadMap(r, "startInst", (id, v) => startInst[id] = v);
            }
            LoadMap(
                r,
                "start",
                (id, v) =>
                {
                    if (SafePath.IsLocalDrivePath(v))
                        lock (g)
                            start[id] = v;
                }
            );
        }
    }
}

// The processes below a session's shell: names only, never command lines.
static class UiProcTree
{
    public struct P
    {
        public int Id,
            Parent;
        public string Name;
    }

    public static object Tree(int root, List<P> all, int cap = 200)
    {
        var byId = new Dictionary<int, P>();
        foreach (var p in all)
            byId[p.Id] = p;
        if (!byId.TryGetValue(root, out var rp))
            return null;
        var kids = new Dictionary<int, List<P>>();
        foreach (var p in all)
        {
            if (p.Id == p.Parent || p.Id == root)
                continue;
            if (!kids.TryGetValue(p.Parent, out var l))
                kids[p.Parent] = l = new List<P>();
            l.Add(p);
        }
        var outL = new List<object>();
        var seen = new HashSet<int> { root };
        var q = new Queue<int>();
        q.Enqueue(root);
        while (q.Count > 0 && outL.Count < cap)
        {
            int cur = q.Dequeue();
            if (!kids.TryGetValue(cur, out var l))
                continue;
            foreach (var c in l)
            {
                if (!seen.Add(c.Id) || outL.Count >= cap)
                    continue;
                outL.Add(
                    new
                    {
                        pid = c.Id,
                        name = Img(c.Name),
                        parentPid = c.Parent,
                    }
                );
                q.Enqueue(c.Id);
            }
        }
        return new
        {
            pid = root,
            name = Img(rp.Name),
            children = outL,
        };
    }

    static string Img(string n)
    {
        return TextClean.Clean(Path.GetFileName(n ?? ""), 80);
    }
}
