using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// "My machines" without window code or connections: the saved entries, the ssh command lines, paths on other machines, what
// ssh says, and the setup text for the other side. Design and risks are in docs/MACHINES-DESIGN.txt.

// The tabs of other machines have a number range of their own, so everything that an agent, the phone page or the session host
// can reach refuses them by the number alone.
static class MachineIds
{
    public const int Base = 1900000000; // tabs of the window count from 1, those of chilli-cli from 1,000,000
    const int Max = 2000000000; // see UiAgentCore.MaxSessionId

    public static bool Is(int id)
    {
        return id >= Base;
    }

    public static bool Any(IEnumerable<int> ids)
    {
        foreach (int i in ids)
            if (Is(i))
                return true;
        return false;
    }

    static bool Mach(JsonNode n)
    {
        return n is JsonValue v && v.TryGetValue(out JsonElement _)
            ? long.TryParse(n.ToJsonString(), out long x) && x >= Base && x <= Max
            : n is JsonValue w && w.TryGetValue(out int i) && Is(i);
    }

    // Is the number of such a tab anywhere inside n?
    public static bool Holds(JsonNode n)
    {
        if (n is JsonObject o)
        {
            foreach (var kv in o)
                if (Holds(kv.Value))
                    return true;
            return false;
        }
        if (n is JsonArray a)
        {
            foreach (var x in a)
                if (Holds(x))
                    return true;
            return false;
        }
        return Mach(n);
    }

    // Takes everything about other machines out of the state that agents get.
    public static void Strip(JsonNode data)
    {
        if (!(data is JsonObject d))
            return;
        void Drop(JsonArray a, Func<JsonNode, bool> bad)
        {
            if (a != null)
                for (int i = a.Count - 1; i >= 0; i--)
                    if (bad(a[i]))
                        a.RemoveAt(i);
        }
        Drop(d["tabs"] as JsonArray, Holds);
        Drop(d["views"] as JsonArray, Holds);
        if (d["groups"] is JsonArray gs)
        {
            foreach (var g in gs)
                Drop((g as JsonObject)?["tabIds"] as JsonArray, Mach);
            Drop(gs, g => (g as JsonObject)?["tabIds"] is JsonArray t && t.Count == 0);
        }
        if (Mach(d["activeTab"]))
            d["activeTab"] = null;
        if (d["panels"] is JsonObject p && p["viewer"] is JsonObject vw && vw["tabs"] is JsonArray vt)
        {
            // The page leaves out the path of a file that is not on this PC.
            int before = vt.Count;
            Drop(
                vt,
                x =>
                    x is JsonObject o
                    && o["kind"] is JsonValue k
                    && k.TryGetValue(out string ks)
                    && (ks == "file" && o["path"] == null || ks == "panel")
            );
            if (vt.Count != before)
                vw["active"] = -1;
        }
    }
}

// One saved machine. Never holds a secret.
sealed class Machine
{
    public string id { get; set; }
    public string name { get; set; }
    public string host { get; set; }
    public int port { get; set; } = 22;
    public string user { get; set; }
    public string alias { get; set; } // a "Host" of the user's ssh config, instead of host, port and user
    public string key { get; set; } = "chilli"; // "chilli": a key made here; "mine": the keys that ssh already uses
    public string access { get; set; } = "full"; // "full", or "folders": only files, and the other side enforces it
    public string tmux { get; set; } = ""; // "yes", "no", or "" when unknown
    public string system { get; set; } = ""; // what "uname -s" said, only for show

    const int MaxMachines = 100;

    static readonly Regex IdRe = new Regex(@"^[a-z0-9]{8}\z"),
        HostRe = new Regex(@"^[A-Za-z0-9_\[:][A-Za-z0-9._:%\]-]{0,252}\z"),
        UserRe = new Regex(@"^[A-Za-z0-9_][A-Za-z0-9._@+-]{0,63}\z"),
        AliasRe = new Regex(@"^[A-Za-z0-9_][A-Za-z0-9._@+-]{0,127}\z");

    public static bool ValidId(string s)
    {
        return s != null && IdRe.IsMatch(s);
    }

    public static bool ValidAlias(string s)
    {
        return s != null && AliasRe.IsMatch(s);
    }

    public static string NewId()
    {
        const string abc = "abcdefghijklmnopqrstuvwxyz0123456789";
        var sb = new StringBuilder();
        for (int i = 0; i < 8; i++)
            sb.Append(abc[RandomNumberGenerator.GetInt32(abc.Length)]);
        return sb.ToString();
    }

    // What to tell the user, or null when the entry is good. Every value that gets into a command line is checked here.
    public string Problem()
    {
        if (!ValidId(id))
            return "This machine entry is damaged.";
        name = TextClean.Clean(name, 60).Trim();
        if (name.Length == 0)
            return "Give the machine a name.";
        if (key != "chilli" && key != "mine")
            return "Pick a key.";
        if (access != "full" && access != "folders")
            return "Pick what Chilli may reach.";
        if (!string.IsNullOrEmpty(alias))
        {
            if (!ValidAlias(alias))
                return "That entry of your ssh config has a name Chilli cannot use.";
            host = null;
            user = null;
            port = 22;
            key = "mine";
            return null;
        }
        alias = null;
        if (host == null || !HostRe.IsMatch(host))
            return "The address must be a name or an IP address, like 192.168.1.20 or server.example.com.";
        if (user == null || !UserRe.IsMatch(user))
            return "The user name may only hold letters, numbers and . _ - @ +";
        if (port < 1 || port > 65535)
            return "The port must be 1 to 65535.";
        return null;
    }

    public string Address => alias ?? user + "@" + host + (port == 22 ? "" : ":" + port);

    // The name in known_hosts, so the identity belongs to this entry and not to the address.
    public string HostAlias => "chilli-" + id;

    public static List<Machine> Parse(string json)
    {
        var res = new List<Machine>();
        var seen = new HashSet<string>();
        if (json == null)
            return res;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (res.Count >= MaxMachines)
                    break;
                Machine m;
                try
                {
                    m = JsonSerializer.Deserialize<Machine>(e.GetRawText());
                }
                catch
                {
                    continue;
                }
                if (m == null || m.Problem() != null || !seen.Add(m.id))
                    continue;
                if (m.tmux != "yes" && m.tmux != "no")
                    m.tmux = "";
                m.system = TextClean.Clean(m.system, 40);
                res.Add(m);
            }
        }
        catch { }
        return res;
    }
}

// The "Host" names of an ssh config, for the picker. Patterns and odd names are left out.
static class SshConfig
{
    const int MaxHosts = 200;

    public static List<string> Hosts(string text)
    {
        var res = new List<string>();
        if (text == null)
            return res;
        foreach (var raw in text.Split('\n'))
        {
            var m = Regex.Match(raw.Trim(), @"^Host[\s=]+(.+)\z", RegexOptions.IgnoreCase);
            if (!m.Success)
                continue;
            foreach (var part in m.Groups[1].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string h = part.Trim('"');
                if (h.StartsWith("#"))
                    break;
                if (Machine.ValidAlias(h) && !res.Contains(h) && res.Count < MaxHosts)
                    res.Add(h);
            }
        }
        return res;
    }
}

// The only place that builds ssh command lines.
static class SshArgs
{
    // ssh expands % in file options, splits UserKnownHostsFile at spaces and reads backslashes as escapes.
    static string FileOpt(string p)
    {
        return "\"" + p.Replace('\\', '/').Replace("%", "%%") + "\"";
    }

    // Everything before the name of the machine. configFile is only for tests; else ssh reads the config of the user.
    public static List<string> Common(Machine m, string keyFile, string knownHosts, string configFile)
    {
        var a = new List<string>();
        void O(string v)
        {
            a.Add("-o");
            a.Add(v);
        }
        if (m.alias == null)
        {
            a.Add("-F");
            a.Add("none");
        }
        else if (configFile != null)
        {
            a.Add("-F");
            a.Add(configFile);
        }
        O("StrictHostKeyChecking=ask");
        O("UserKnownHostsFile=" + FileOpt(knownHosts));
        O("GlobalKnownHostsFile=none");
        O("HostKeyAlias=" + m.HostAlias);
        O("CheckHostIP=no");
        O("HashKnownHosts=no");
        O("UpdateHostKeys=no");
        O("VerifyHostKeyDNS=no");
        O("NoHostAuthenticationForLocalhost=no");
        O("ForwardAgent=no");
        O("ForwardX11=no");
        O("ForwardX11Trusted=no");
        O("ClearAllForwardings=yes");
        O("Tunnel=no");
        O("PermitLocalCommand=no");
        O("EscapeChar=none");
        O("ControlMaster=no");
        O("ControlPath=none");
        O("GSSAPIAuthentication=no");
        O("GSSAPIDelegateCredentials=no");
        O("ConnectTimeout=15");
        O("ConnectionAttempts=1");
        O("ServerAliveInterval=10");
        O("ServerAliveCountMax=3");
        O("NumberOfPasswordPrompts=3");
        O("LogLevel=VERBOSE");
        if (m.key == "chilli")
        {
            // Exactly one key, no key agent, and nothing that the server could ask the user to type.
            O("IdentityFile=" + FileOpt(keyFile)); // -i would check the path before it expands "%%"
            O("IdentitiesOnly=yes");
            O("IdentityAgent=none");
            O("PreferredAuthentications=publickey");
            O("PasswordAuthentication=no");
            O("KbdInteractiveAuthentication=no");
        }
        if (m.alias == null)
        {
            a.Add("-p");
            a.Add(m.port.ToString(CultureInfo.InvariantCulture));
            a.Add("-l");
            a.Add(m.user);
        }
        return a;
    }

    static string Target(Machine m)
    {
        return m.alias ?? m.host.Trim('[', ']');
    }

    public static List<string> Files(Machine m, List<string> common)
    {
        return new List<string>(common) { "-T", "-s", "--", Target(m), "sftp" };
    }

    public static List<string> Run(Machine m, List<string> common, string command)
    {
        return new List<string>(common) { "-T", "--", Target(m), command };
    }

    // slot is the end of the tmux session's name. The tmux options are set for this one session only.
    public static List<string> Terminal(Machine m, List<string> common, string slot)
    {
        var a = new List<string>(common) { "-tt", "--", Target(m) };
        if (m.tmux == "yes")
        {
            if (!ValidSlot(slot))
                throw new ArgumentException("slot");
            a.Add("tmux new-session -A -s chilli-" + slot + " \\; set status off \\; set mouse on");
        }
        return a;
    }

    public static bool ValidSlot(string s)
    {
        return s != null && Regex.IsMatch(s, @"^[a-z0-9]{6}\z");
    }

    public static string NewSlot()
    {
        return Machine.NewId().Substring(0, 6);
    }

    // Makes one Windows command line, with the quoting rules of CommandLineToArgvW.
    public static string Line(string exe, IEnumerable<string> args)
    {
#if MAC
        return MacShell.Direct(exe, args); // a list, nothing to quote
#else
        var sb = new StringBuilder();
        sb.Append('"').Append(exe).Append('"');
        foreach (var s in args)
        {
            sb.Append(' ');
            if (s.Length > 0 && s.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
            {
                sb.Append(s);
                continue;
            }
            sb.Append('"');
            int slashes = 0;
            foreach (char c in s)
            {
                if (c == '\\')
                {
                    slashes++;
                    continue;
                }
                if (c == '"')
                {
                    sb.Append('\\', slashes * 2 + 1).Append('"');
                    slashes = 0;
                    continue;
                }
                sb.Append('\\', slashes).Append(c);
                slashes = 0;
            }
            sb.Append('\\', slashes * 2).Append('"');
        }
        return sb.ToString();
#endif
    }
}

// "ssh:<machine>:/path" stands for a file on another machine, in the explorer and the viewer.
static class RemotePath
{
    const int MaxNameBytes = 1024;
    public const int MaxLen = 4096;

    public static string Make(string mid, string path)
    {
        return "ssh:" + mid + ":" + path;
    }

    // Only full paths without control or invisible characters and without "." or ".." parts.
    public static bool Parse(string s, out string mid, out string path)
    {
        mid = path = null;
        if (s == null || s.Length < 14 || s.Length > MaxLen || !s.StartsWith("ssh:", StringComparison.Ordinal) || s[12] != ':')
            return false;
        string id = s.Substring(4, 8),
            p = s.Substring(13);
        if (!Machine.ValidId(id) || p[0] != '/' || !Clean(p))
            return false;
        if (p.Length > 1)
        {
            p = p.TrimEnd('/');
            if (p.Length == 0)
                p = "/";
        }
        foreach (var part in p.Split('/'))
            if (part == "." || part == "..")
                return false;
        mid = id;
        path = p;
        return true;
    }

    public static string Join(string dir, string name)
    {
        return dir == "/" ? "/" + name : dir + "/" + name;
    }

    public static string Leaf(string p)
    {
        int i = p.LastIndexOf('/');
        return i < 0 ? p : p.Substring(i + 1);
    }

    public static string Dir(string p)
    {
        int i = p.LastIndexOf('/');
        return i <= 0 ? "/" : p.Substring(0, i);
    }

    static bool Clean(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < 0x20 || (c >= 0x7f && c <= 0x9f) || c == '\uFFFD' || TextClean.IsInvisible(c))
                return false;
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]) || c == '\uDB40' && s[i + 1] <= '\uDC7F')
                    return false;
                i++;
            }
            else if (char.IsLowSurrogate(c))
                return false;
        }
        return true;
    }

    static readonly UTF8Encoding Strict = new UTF8Encoding(false, true);

    // Reads a name that the other machine sent. Null when it could lead out of the folder. When it is not usable it is shown
    // cleaned and cannot be opened.
    public static string Name(byte[] raw, out bool usable)
    {
        usable = false;
        string s;
        if (raw == null || raw.Length == 0 || raw.Length > MaxNameBytes)
            return null;
        try
        {
            s = Strict.GetString(raw);
            usable = Clean(s);
        }
        catch
        {
            s = Encoding.UTF8.GetString(raw);
        }
        if (s == "." || s == ".." || s.IndexOf('/') >= 0 || s.IndexOf('\0') >= 0)
            return null;
        if (usable)
            return s;
        s = TextClean.Clean(s, 200).Trim();
        return s.Length == 0 ? "(unreadable name)" : s;
    }

    // The name for a file of another machine when it is saved on this PC.
    public static string WindowsName(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in TextClean.Clean(name, 150))
            sb.Append("<>:\"/\\|?*".IndexOf(c) >= 0 ? '_' : c);
        string s = sb.ToString().Trim().TrimEnd('.', ' ');
        if (s.Length == 0)
            s = "file";
        return SafePath.IsPlainFilePath((Os.Mac ? "/x/" : "C:\\x\\") + s) ? s : "_" + s;
    }
}

// What the end of an ssh run means, from what ssh printed. The other side can add lines to that, for example a login banner, so
// this only picks the message and whether to try again. It never loosens a check.
static class SshSays
{
    public sealed class Verdict
    {
        public string Kind; // changed, unknown-host, auth, net, other
        public string Text;
        public string Fingerprint;
    }

    public static bool LoggedIn(string log)
    {
        return log != null && Regex.IsMatch(log, @"^Authenticated to ", RegexOptions.Multiline);
    }

    public static Verdict Read(string log)
    {
        log = log ?? "";
        bool inside = LoggedIn(log); // after the login these words come from the server and prove nothing
        if (
            !inside
            && (
                log.Contains("REMOTE HOST IDENTIFICATION HAS CHANGED") || log.Contains("has changed and you have requested strict checking")
            )
        )
        {
            var f = Regex.Match(log, @"\bSHA256:[A-Za-z0-9+/]{43}\b");
            return new Verdict
            {
                Kind = "changed",
                Fingerprint = f.Success ? f.Value : "",
                Text = "This machine shows a different identity than before. Chilli stopped before logging in.",
            };
        }
        if (!inside && log.Contains("Host key verification failed"))
            return new Verdict { Kind = "unknown-host", Text = "Not connected: the machine's identity was not confirmed." };
        if (Regex.IsMatch(log, @"UNPROTECTED PRIVATE KEY|bad permissions", RegexOptions.IgnoreCase))
            return new Verdict
            {
                Kind = "auth",
                Text =
                    "ssh refused your key file because other users of this PC can read it. Remove their access in the file's Properties > Security, then try again.",
            };
        if (Regex.IsMatch(log, @"Permission denied|Too many authentication failures|No supported authentication|no mutual signature"))
            return new Verdict
            {
                Kind = "auth",
                Text = "The machine did not accept the key. Check that the line Chilli showed was added there, for the right user.",
            };
        if (log.Contains("incorrect passphrase"))
            return new Verdict { Kind = "auth", Text = "Wrong passphrase." };
        if (Regex.IsMatch(log, "Could not resolve hostname", RegexOptions.IgnoreCase))
            return new Verdict { Kind = "net", Text = "The address was not found. Check the name and your network." };
        if (log.Contains("Connection refused"))
            return new Verdict { Kind = "net", Text = "The machine answered, but no SSH server is running on that port." };
        if (
            Regex.IsMatch(
                log,
                @"timed out|Timeout, server|No route to host|Network is unreachable|Unknown error|Connection reset|Connection closed|closed by remote|client_loop|Broken pipe|kex_exchange_identification|Connection to .* aborted",
                RegexOptions.IgnoreCase
            )
        )
            return new Verdict
            {
                Kind = "net",
                Text = inside ? "The connection was lost." : "The machine did not answer. Is it on, and on this network?",
            };
        return new Verdict { Kind = "other", Text = "ssh stopped without a clear reason." };
    }
}

// Reads a question of ssh (SSH_ASKPASS). For a machine with a key of Chilli an unknown question is refused.
static class AskKind
{
    public sealed class Q
    {
        public string Kind; // host, key, other, refuse
        public string Fingerprint;
        public string KeyType;
        public string Text;
    }

    public static Q Read(string prompt, Machine m, string keyFile)
    {
        prompt = prompt ?? "";
        // Only ssh itself can start a question like this. The questions of a server begin with "(user@host)".
        if (prompt.StartsWith("The authenticity of host ", StringComparison.Ordinal))
        {
            var f = Regex.Matches(prompt, @"\b([A-Z0-9-]{2,20}) key fingerprint is (SHA256:[A-Za-z0-9+/]{43})(?![A-Za-z0-9+/])");
            return f.Count == 1
                ? new Q
                {
                    Kind = "host",
                    KeyType = f[0].Groups[1].Value,
                    Fingerprint = f[0].Groups[2].Value,
                }
                : new Q { Kind = "refuse" };
        }
        var k = Regex.Match(prompt, @"^Enter passphrase for key '(.+)': ?\z");
        if (k.Success && m.key == "chilli" && Same(k.Groups[1].Value, keyFile))
            return new Q { Kind = "key" };
        if (m.key == "chilli")
            return new Q { Kind = "refuse" };
        return new Q { Kind = "other", Text = TextClean.Clean(prompt, 300).Trim() };
    }

    const int SshPathBytes = 100; // ssh cuts a longer path in its question

    static bool Same(string a, string b)
    {
        a = a.Replace('/', '\\');
        b = b.Replace('/', '\\');
        byte[] whole = Encoding.UTF8.GetBytes(b);
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
            || whole.Length > SshPathBytes
                && string.Equals(a, Encoding.UTF8.GetString(whole, 0, SshPathBytes), StringComparison.OrdinalIgnoreCase);
    }
}

// The text that the user copies to the other machine.
static class MachineSetup
{
    const int MaxFolders = 8;

    static readonly Regex PubRe = new Regex(@"^ssh-ed25519 [A-Za-z0-9+/=]{40,120} chilli-[a-z0-9]{8}\z");

    public static bool ValidPub(string pub)
    {
        return pub != null && PubRe.IsMatch(pub);
    }

    public static string KeyLine(string pub)
    {
        if (!ValidPub(pub))
            throw new ArgumentException("pub");
        return "restrict,pty " + pub;
    }

    public static string AddCommand(string pub)
    {
        return "umask 077; mkdir -p ~/.ssh && printf '\\n%s\\n' '" + KeyLine(pub) + "' >> ~/.ssh/authorized_keys";
    }

    public static string RemoveCommand(Machine m)
    {
        return m.access == "folders"
            ? "sudo sed -i '/chilli-" + m.id + "$/d' /etc/ssh/chilli_keys/" + (m.user ?? "chilli-files")
            : "sed -i '/chilli-" + m.id + "$/d' ~/.ssh/authorized_keys";
    }

    static readonly Regex FolderRe = new Regex(@"^/[A-Za-z0-9._/@+-]{1,200}\z"),
        LinuxUserRe = new Regex(@"^chilli-[a-z0-9][a-z0-9-]{0,20}\z");

    public static string FolderProblem(string user, IList<string> folders)
    {
        if (user == null || !LinuxUserRe.IsMatch(user))
            return "The user for this must be a new one whose name starts with chilli-, like chilli-files. Your own login stays as it is.";
        if (folders == null || folders.Count == 0)
            return "Give at least one folder on the other machine.";
        if (folders.Count > MaxFolders)
            return "At most 8 folders.";
        var leaves = new HashSet<string>();
        foreach (var f in folders)
        {
            if (!FolderRe.IsMatch(f) || f.Contains("//") || f.TrimEnd('/').Length == 0 || f.Split('/').Any(x => x.StartsWith(".")))
                return "Folders must be full Linux paths with plain letters, like /home/me/project, and no part may start with a dot (such folders can hold login files).";
            if (Regex.IsMatch(f, @"^/(etc|proc|sys|dev|boot|root|bin|sbin|usr|lib|lib64|run)(/|$)"))
                return f + " is a system folder. Pick a project or data folder.";
            if (Regex.IsMatch(f, @"^/(home|Users|var/home)(/[^/]+)?/*\z"))
                return f + " is a whole home folder: it holds the files that give a full login. Pick a folder inside it.";
            if (Regex.IsMatch(f, @"(^|/)\.ssh(/|\z)"))
                return "A .ssh folder gives a full login. Pick another folder.";
            if (Regex.IsMatch(f, @"^/srv(/chilli-[^/]*)?(/|\z)") && Regex.IsMatch(f, @"^/srv/*\z|^/srv/chilli-"))
                return f + " is used by this setup itself. Pick another folder.";
            if (LooksLikeWholeDisk(new[] { RemotePath.Leaf(f.TrimEnd('/')) }))
                return "A folder called "
                    + RemotePath.Leaf(f.TrimEnd('/'))
                    + " looks like a system folder to Chilli's check. Pick the folder above it.";
            if (!leaves.Add(RemotePath.Leaf(f.TrimEnd('/'))))
                return "Two folders have the same last name; pick others.";
        }
        return null;
    }

    // For Linux with OpenSSH 8.2 or newer. An admin of that machine runs it once.
    public static string FolderScript(string user, IList<string> folders, string pub)
    {
        if (FolderProblem(user, folders) != null)
            throw new ArgumentException("folders");
        if (!ValidPub(pub))
            throw new ArgumentException("pub");
        string root = "/srv/" + user,
            conf = "/etc/ssh/sshd_config.d/10-" + user + ".conf";
        var lines = new List<string>();
        // Runs as root and stops at the first problem. The checks come before anything is changed.
        lines.Add("sudo sh -e <<'CHILLI'");
        lines.Add("PATH=$PATH:/usr/sbin:/sbin; no() { echo \"STOPPED: $1\"; exit 1; }");
        lines.Add("# 1. checks");
        lines.Add(
            "if id "
                + user
                + " >/dev/null 2>&1; then no 'the user "
                + user
                + " exists already. Remove this machine in Chilli and add it again with another new name, like "
                + user
                + "2'; fi"
        );
        lines.Add(
            "if [ -n \"$(ls -A "
                + root
                + " 2>/dev/null)\" ] || grep -q ' "
                + root
                + "/' /etc/fstab; then no 'an earlier setup left folders in "
                + root
                + " or lines in /etc/fstab. Use another new name, like "
                + user
                + "2'; fi"
        );
        lines.Add("command -v setfacl >/dev/null || no 'please install the package acl first'");
        foreach (var f0 in folders)
        {
            string f = f0.TrimEnd('/');
            lines.Add("[ -d " + f + " ] || no '" + f + " is not a folder on this machine'");
            lines.Add(
                "[ \"$(readlink -f " + f + ")\" = " + f + " ] || no '" + f + " goes through a link. Give the real path: ls -ld shows it'"
            );
            lines.Add(
                "getent passwd | awk -F: -v f="
                    + f
                    + "/ '$7 !~ /(nologin|false|sync|shutdown|halt)$/ && length($6) > 1 && index($6 \"/\", f) == 1 { x = 1 } END { exit x }' || no '"
                    + f
                    + " is or holds the home of a login. Pick a folder inside it'"
            );
            lines.Add(
                "[ -z \"$(find " + f + " -name .ssh | head -n 1)\" ] || no '" + f + " holds a .ssh folder, which gives a full login'"
            );
        }
        lines.Add("# 2. a user that cannot log in to a terminal");
        lines.Add("useradd --no-create-home --home-dir / --shell \"$(command -v nologin || echo /bin/false)\" " + user);
        lines.Add("usermod -p '*' " + user);
        lines.Add("# 3. an empty folder owned by root; only the chosen folders appear in it");
        lines.Add("mkdir -p " + root + " /etc/ssh/chilli_keys /etc/ssh/sshd_config.d");
        lines.Add("chown root:root /srv " + root + " /etc/ssh/chilli_keys");
        lines.Add("chmod 755 /srv " + root + " /etc/ssh/chilli_keys");
        foreach (var f0 in folders)
        {
            string f = f0.TrimEnd('/'),
                at = root + "/" + RemotePath.Leaf(f);
            lines.Add("mkdir -p " + at);
            lines.Add("setfacl -R -m \"u:" + user + ":rwX,d:u:" + user + ":rwX,d:u:$(stat -c %U " + f + "):rwX\" " + f);
            lines.Add("mount --bind " + f + " " + at);
            lines.Add("echo '" + f + " " + at + " none bind,nofail 0 0' >> /etc/fstab");
        }
        lines.Add("# 4. the key, kept where this user cannot change it");
        lines.Add("echo 'restrict " + pub + "' > /etc/ssh/chilli_keys/" + user);
        lines.Add("chmod 644 /etc/ssh/chilli_keys/" + user);
        lines.Add("# 5. the rule the SSH server enforces");
        lines.Add("cat > " + conf + " <<'END'");
        lines.Add("Match User " + user);
        foreach (
            var o in new[]
            {
                "ChrootDirectory " + root,
                "ForceCommand internal-sftp",
                "AuthorizedKeysFile /etc/ssh/chilli_keys/%u",
                "AuthenticationMethods publickey",
                "DisableForwarding yes",
                "PermitTTY no",
                "PermitTunnel no",
                "PermitUserRC no",
            }
        )
            lines.Add("  " + o);
        lines.Add("Match all");
        lines.Add("END");
        lines.Add("# 6. does the SSH server read that rule? Only then load it");
        lines.Add(
            "sshd -t && sshd -T -C user="
                + user
                + ",host=localhost,addr=127.0.0.1 | grep -qi '^chrootdirectory "
                + root
                + "$' || { rm -f "
                + conf
                + "; no 'the SSH server does not take the rule; it was removed again'; }"
        );
        lines.Add("systemctl reload ssh 2>/dev/null || systemctl reload sshd");
        lines.Add("echo 'Done. Go back to Chilli and press Connect.'");
        lines.Add("CHILLI");
        return string.Join("\n", lines) + "\n";
    }

    static readonly HashSet<string> SystemNames = new HashSet<string>
    {
        "etc",
        "proc",
        "usr",
        "bin",
        "sbin",
        "var",
        "root",
        "dev",
        "sys",
        "boot",
        "lib",
        "windows",
        "users",
        "program files",
        "system",
        "library",
        ".ssh",
        ".bashrc",
        ".profile",
        ".bash_history",
    };

    // The top folder of a login that should see only some folders. Names of a whole disk mean that it is not limited.
    public static bool LooksLikeWholeDisk(IEnumerable<string> names)
    {
        foreach (var n in names)
        {
            string s = n.TrimEnd('/', '\\').ToLowerInvariant();
            if (Regex.IsMatch(s, @"^[a-z]:\z") || SystemNames.Contains(s))
                return true;
        }
        return false;
    }
}
