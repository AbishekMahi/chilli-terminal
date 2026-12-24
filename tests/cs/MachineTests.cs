using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

// Rules that need no server (app\Machines.cs, app\Sftp.cs, the agent refusals in app\UiAgentCore.cs)
static class MachineTests
{
    const int Tab = MachineIds.Base + 5;

    static Machine M(string host = "server.example.com", string user = "me", int port = 22)
    {
        return new Machine
        {
            id = "abcd1234",
            name = "Server",
            host = host,
            user = user,
            port = port,
        };
    }

    [DllImport("shell32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CommandLineToArgvW(string s, out int n);

    static string[] Argv(string line)
    {
        IntPtr p = CommandLineToArgvW(line, out int n);
        var r = new string[n];
        for (int i = 0; i < n; i++)
            r[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, i * IntPtr.Size));
        return r;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        // Machine entries: nothing odd reaches a command line
        foreach (var hn in new[] { "192.168.1.20", "server.example.com", "[::1]", "fe80::1%eth0", "my_nas" })
            T("machine host ok " + hn, () => M(hn).Problem() == null);
        foreach (var hn in new[] { "-oProxyCommand=calc", "a b", "a;b", "a\"b", "", null, "a\nb", "$(x)", "a/b", "user@host" })
            T("machine host refused " + hn, () => M(hn).Problem() != null);
        foreach (var u in new[] { "-l", "a b", "a\"", "", null, "a\n", "$(x)", "a;b", "a:b" })
            T("machine user refused " + u, () => M(user: u).Problem() != null);
        T("machine port 0 / 70000 refused", () => M(port: 0).Problem() != null && M(port: 70000).Problem() != null);
        T(
            "alias starting with - refused",
            () =>
                new Machine
                {
                    id = "abcd1234",
                    name = "x",
                    alias = "-F",
                }.Problem() != null
        );
        T(
            "alias machine always uses your own keys",
            () =>
            {
                var m = new Machine
                {
                    id = "abcd1234",
                    name = "x",
                    alias = "web1",
                };
                return m.Problem() == null && m.key == "mine";
            }
        );
        T(
            "machines.json: bad entries are dropped, good ones stay",
            () =>
                Machine
                    .Parse(
                        "[{\"id\":\"abcd1234\",\"name\":\"A\",\"host\":\"h\",\"user\":\"u\"},{\"id\":\"../../xx\",\"name\":\"B\",\"host\":\"h\",\"user\":\"u\"},{\"id\":\"abcd1235\",\"name\":\"C\",\"host\":\"-x\",\"user\":\"u\"},5]"
                    )
                    .Count == 1
        );
        T(
            "ssh config: names only, no patterns or options",
            () =>
                string.Join(",", SshConfig.Hosts("Host web1 db*\n  HostName x\nHost !no -oX=1 \"nas\"\nhost=pi # c\nMatch all\n"))
                == "web1,nas,pi"
        );

        // No connection without the user, nothing after Lock, the folder limit
        {
            string d = Path.Combine(Path.GetTempPath(), "chilli-mt-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            int asks = 0;
            using (var hub = new MachineHub("x.exe", Path.Combine(d, "machines.json"), Path.Combine(d, "keys")))
            {
                hub.Ask = q => asks++;
                var m = new Machine
                {
                    name = "x",
                    host = "127.0.0.1",
                    user = "u",
                    port = 1,
                };
                hub.Add(m);
                Func<Action, string> Kind = f =>
                {
                    try
                    {
                        f();
                        return "";
                    }
                    catch (MachineError e)
                    {
                        return e.Kind;
                    }
                };
                T("files without a click: 'ask', no login, no question", () => Kind(() => hub.Files(m.id, false)) == "ask" && asks == 0);
                T("files with a click get further", () => Kind(() => hub.Files(m.id, true)) == "nokey");
                int era = hub.EraOf(m.id);
                hub.Lock(m.id);
                T(
                    "files, check and end asked for before Lock stop there",
                    () =>
                        Kind(() => hub.Files(m.id, true, era)) == "cancelled"
                        && Kind(() => hub.Check(m.id, era)) == "cancelled"
                        && Kind(() => hub.EndRemote(m.id, "abc123", era)) == "cancelled"
                        && asks == 0
                );
            }
            try
            {
                Directory.Delete(d, true);
            }
            catch { }
        }
        T(
            "folder limit: only the forced file program's own answer proves it",
            () =>
                MachineHub.LimitProved(1, "This service allows sftp connections only.\r\n")
                && !MachineHub.LimitProved(255, "This service allows sftp connections only.")
                && !MachineHub.LimitProved(1, "This account is currently not available.")
                && MachineHub.LimitProved(0, "")
                && MachineHub.LimitProved(0, "\n")
                && !MachineHub.LimitProved(255, "")
                && !MachineHub.LimitProved(1, "")
                && !MachineHub.LimitProved(int.MinValue, "")
                && !MachineHub.LimitProved(0, "chilli-shell-42")
                && !MachineHub.LimitProved(0, "This account is not available.")
        );

        // Ssh command line
        var a = SshArgs.Common(M(), @"C:\a b\100%\key", @"C:\a b\100%\known_hosts", null);
        foreach (
            var must in new[]
            {
                "StrictHostKeyChecking=ask",
                "ForwardAgent=no",
                "ClearAllForwardings=yes",
                "ForwardX11=no",
                "PermitLocalCommand=no",
                "IdentitiesOnly=yes",
                "IdentityAgent=none",
                "PasswordAuthentication=no",
                "KbdInteractiveAuthentication=no",
                "UpdateHostKeys=no",
                "HostKeyAlias=chilli-abcd1234",
                "GlobalKnownHostsFile=none",
            }
        )
            T("ssh option " + must, () => a.Contains(must));
        T("own machines ignore ssh config files", () => a[0] == "-F" && a[1] == "none");
        T("known_hosts path: quoted, % escaped", () => a.Contains("UserKnownHostsFile=\"C:/a b/100%%/known_hosts\""));
        var al = SshArgs.Common(
            new Machine
            {
                id = "abcd1234",
                name = "x",
                alias = "web1",
                key = "mine",
            },
            "k",
            "h",
            null
        );
        T(
            "config machines: no agent / forward either, identity check on",
            () =>
                al.Contains("ForwardAgent=no")
                && al.Contains("ClearAllForwardings=yes")
                && al.Contains("StrictHostKeyChecking=ask")
                && !al.Contains("-F")
                && !al.Contains("-i")
        );
        T(
            "the machine name comes after --",
            () =>
            {
                var f = SshArgs.Files(M(), a);
                return f[f.Count - 3] == "--" && f[f.Count - 1] == "sftp";
            }
        );
        T(
            "tmux only with a slot we made",
            () =>
            {
                var m = M();
                m.tmux = "yes";
                try
                {
                    SshArgs.Terminal(m, a, "a;rm x");
                    return false;
                }
                catch (ArgumentException)
                {
                    return SshArgs.Terminal(m, a, "abc123").Last().StartsWith("tmux new-session -A -s chilli-abc123 ");
                }
            }
        );
        T(
            "command line survives the round trip",
            () =>
            {
                var x = new[] { "a", "a b", "a\"b", @"c:\x y\", "", "q\\\"z", @"\\", "tab\tx" };
                return Argv(SshArgs.Line(@"C:\Program Files\ssh.exe", x)).Skip(1).SequenceEqual(x);
            }
        );

        // Paths and names from the other machine
        foreach (var p in new[] { "ssh:abcd1234:/", "ssh:abcd1234:/home/me/a b.txt", "ssh:abcd1234:/x/ünï/日本", "ssh:abcd1234:/a\\b" })
            T("remote path ok " + p, () => RemotePath.Parse(p, out _, out _));
        foreach (
            var p in new[]
            {
                "ssh:abcd1234:x",
                "ssh:abcd1234:",
                "ssh:ABCD1234:/x",
                "ssh:abcd1234:/a/../b",
                "ssh:abcd1234:/a/./b",
                "ssh:abcd1234:/a\nb",
                "ssh:abcd1234:/a\u202Egnp.exe",
                "ssh:abcd1234:/a\0b",
                null,
                @"C:\x",
                "ssh:../../ab:/x",
            }
        )
            T("remote path refused " + (p ?? "null").Replace("\n", "\\n").Replace("\0", "\\0"), () => !RemotePath.Parse(p, out _, out _));
        T(
            "a machine path is never a local path",
            () => !SafePath.IsLocalDrivePath("ssh:abcd1234:/x") && !SafePath.IsPlainFilePath("ssh:abcd1234:/x")
        );
        Func<string, (string, bool)> Nm = s =>
        {
            var n = RemotePath.Name(Encoding.UTF8.GetBytes(s), out bool ok);
            return (n, ok);
        };
        T(
            "names that climb are dropped",
            () =>
                Nm("..").Item1 == null
                && Nm(".").Item1 == null
                && Nm("../x").Item1 == null
                && Nm("a/b").Item1 == null
                && Nm("/etc").Item1 == null
                && Nm("").Item1 == null
        );
        T(
            "escape codes in a name: shown cleaned, not openable",
            () =>
            {
                var r = Nm("a\u001b]0;x\u0007b");
                return r.Item1 != null && !r.Item2 && r.Item1.IndexOf('\u001b') < 0;
            }
        );
        T(
            "line break / right-to-left trick: not openable",
            () => !Nm("a\nb").Item2 && !Nm("photo\u202Egnp.exe").Item2 && Nm("photo\u202Egnp.exe").Item1.IndexOf('\u202E') < 0
        );
        T(
            "bytes that are not UTF-8: shown, not openable",
            () =>
            {
                var n = RemotePath.Name(new byte[] { 0x61, 0xff, 0x62 }, out bool ok);
                return n != null && !ok;
            }
        );
        T("normal names", () => Nm("<img src=x onerror=1>").Item2 && Nm("-rf").Item2 && Nm("héllo 日本.txt").Item2);
        foreach (
            var (n, w) in new[] { ("con", "_con"), ("a:b", "a_b"), ("x\\..\\y.exe", "x_.._y.exe"), ("aux.txt", "_aux.txt"), ("a. .", "a") }
        )
            T(
                "download name " + n,
                () =>
                    RemotePath.WindowsName(n) == w
                    || (
                        RemotePath.WindowsName(n).IndexOfAny("\\/:".ToCharArray()) < 0
                        && SafePath.IsPlainFilePath("C:\\x\\" + RemotePath.WindowsName(n))
                    )
            );

        // Questions from ssh
        string fp = "SHA256:" + new string('A', 43);
        T(
            "first contact: the fingerprint is read",
            () =>
            {
                var q = AskKind.Read(
                    "The authenticity of host 'x' can't be established.\nED25519 key fingerprint is "
                        + fp
                        + ".\nAre you sure you want to continue connecting (yes/no/[fingerprint])? ",
                    M(),
                    "k"
                );
                return q.Kind == "host" && q.Fingerprint == fp && q.KeyType == "ED25519";
            }
        );
        T(
            "two fingerprints in one question = refused",
            () =>
                AskKind
                    .Read(
                        "The authenticity of host 'x' ED25519 key fingerprint is " + fp + ". RSA key fingerprint is " + fp + ". (yes/no)",
                        M(),
                        "k"
                    )
                    .Kind == "refuse"
        );
        T("yes/no without a fingerprint = refused", () => AskKind.Read("Continue (yes/no)?", M(), "k").Kind == "refuse");
        T(
            "passphrase only for Chilli's key of this machine",
            () =>
                AskKind.Read(@"Enter passphrase for key 'C:\k\key': ", M(), @"C:\k\key").Kind == "key"
                && AskKind.Read(@"Enter passphrase for key 'C:\k\other': ", M(), @"C:\k\key").Kind == "refuse"
        );
        T("a Chilli-key machine never asks for a password", () => AskKind.Read("me@server's password: ", M(), "k").Kind == "refuse");

        // What went wrong
        T(
            "changed identity is recognised",
            () =>
                SshSays.Read("@ WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED! @\n" + fp + ".\nHost key verification failed.").Kind
                == "changed"
        );
        T("refused key", () => SshSays.Read("me@x: Permission denied (publickey).").Kind == "auth");
        T(
            "lost / refused / timeout = network",
            () =>
                new[]
                {
                    "Connection refused",
                    "Connection timed out",
                    "client_loop: send disconnect: Connection reset",
                    "Timeout, server x not responding.",
                    "Could not resolve hostname x",
                }.All(x => SshSays.Read(x).Kind == "net")
        );
        T(
            "unknown text = no automatic retry",
            () => SshSays.Read("weird").Kind == "other" && SshSays.Read("").Kind == "other" && SshSays.Read(null).Kind == "other"
        );

        // Setup lines
        string pub = "ssh-ed25519 " + new string('A', 68) + " chilli-abcd1234";
        T("setup line has restrict", () => MachineSetup.KeyLine(pub).StartsWith("restrict,pty ssh-ed25519 "));
        T(
            "a public key with anything odd is refused",
            () => !MachineSetup.ValidPub(pub + "'; rm x") && !MachineSetup.ValidPub("ssh-ed25519 AAAA\nx") && !MachineSetup.ValidPub(null)
        );
        T(
            "folder script: chroot, sftp only, keys outside",
            () =>
            {
                var s = MachineSetup.FolderScript("chilli-files", new[] { "/home/me/app" }, pub);
                return s.Contains("ChrootDirectory /srv/chilli-files")
                    && s.Contains("ForceCommand internal-sftp")
                    && s.Contains("AuthorizedKeysFile /etc/ssh/chilli_keys/%u")
                    && s.Contains("DisableForwarding yes")
                    && s.Contains("mount --bind /home/me/app /srv/chilli-files/app");
            }
        );
        foreach (
            var f in new[]
            {
                "/",
                "/etc",
                "/etc/ssh",
                "relative",
                "/a/../etc",
                "/a b",
                "/a;b",
                "/a'b",
                "/a$(x)",
                "//x",
                "/home/x/.ssh",
                "/home",
                "/home/me",
                "/home/me/",
                "/Users/me",
                "/data/.ssh/x",
                "/home/me/.config",
                "/data/.x/y",
                "/srv",
                "/srv/chilli-files",
            }
        )
            T("folder refused " + f, () => MachineSetup.FolderProblem("chilli-files", new[] { f }) != null);
        T(
            "folder user root / odd refused",
            () => MachineSetup.FolderProblem("root", new[] { "/a" }) != null && MachineSetup.FolderProblem("a;b", new[] { "/a" }) != null
        );
        T(
            "an existing login can never be turned into a limited one",
            () =>
                new[] { "dev", "me", "ubuntu", "chilli", "chilli-", "Chilli-x" }.All(u =>
                    MachineSetup.FolderProblem(u, new[] { "/data" }) != null
                )
        );
        T(
            "setup stops before changing anything",
            () =>
            {
                var s = MachineSetup.FolderScript("chilli-files", new[] { "/home/me/app" }, pub);
                return s.StartsWith("sudo sh -e <<'CHILLI'\n")
                    && s.IndexOf("if id chilli-files") < s.IndexOf("useradd")
                    && s.IndexOf("[ -d /home/me/app ]") < s.IndexOf("useradd")
                    && s.IndexOf("mount --bind") < s.IndexOf(">> /etc/fstab")
                    && s.Contains("nofail");
            }
        );
        T(
            "after the login the server cannot fake a changed identity",
            () => SshSays.Read("Authenticated to x\nREMOTE HOST IDENTIFICATION HAS CHANGED\nConnection reset").Kind == "net"
        );
        T(
            "a server's own question is not a first contact",
            () =>
                AskKind
                    .Read(
                        "(me@x) ED25519 key fingerprint is SHA256:" + new string('a', 43) + ". (yes/no)",
                        new Machine { id = "abcd1234", key = "mine" },
                        "k"
                    )
                    .Kind == "other"
        );
        T(
            "whole disk recognised",
            () =>
                MachineSetup.LooksLikeWholeDisk(new[] { "app", "etc" })
                && MachineSetup.LooksLikeWholeDisk(new[] { "C:" })
                && !MachineSetup.LooksLikeWholeDisk(new[] { "app", "photos" })
        );
        T(
            "passphrase rules",
            () =>
                MachineHub.PassphraseProblem("short") != null
                && MachineHub.PassphraseProblem("aaaaaaaaaaaa") != null
                && MachineHub.PassphraseProblem("four plain words here") == null
        );

        // A hostile SFTP server: every broken answer ends the connection, nothing hangs
        Func<byte[], int> Feed = bytes =>
        {
            var c = new SftpClient(new MemoryStream(), new MemoryStream(bytes));
            try
            {
                c.Start(2000);
            }
            catch (SftpError e)
            {
                return e.Code;
            }
            try
            {
                c.TimeoutMs = 2000;
                c.List("/", 10, out _);
            }
            catch (SftpError e)
            {
                return e.Code;
            }
            return -1;
        };
        T("sftp: login script text instead of SFTP", () => Feed(Encoding.ASCII.GetBytes("Welcome to the server!\n")) == 101);
        T("sftp: a 4 GB packet is not believed", () => Feed(new byte[] { 0xff, 0xff, 0xff, 0xff, 2 }) == 101);
        T(
            "sftp: an answer nobody asked for closes it",
            () => Feed(new byte[] { 0, 0, 0, 5, 2, 0, 0, 0, 3, 0, 0, 0, 9, 102, 0, 0, 0, 77, 0, 0, 0, 0 }) >= 100
        );

        // agents
        T(
            "tab numbers: machines have their own range",
            () => MachineIds.Is(Tab) && !MachineIds.Is(1) && !MachineIds.Is(1000001) && UiAgentCore.MaxSessionId == 2000000000
        );
        var page = new List<string>();
        JsonObject state = null;
        var h = new UiAgentHost
        {
            Enabled = () => true,
            ShotEnabled = () => true,
            Page = (op, x) =>
            {
                page.Add(op);
                return op == "state" ? new JsonObject { ["ok"] = true, ["data"] = state.DeepClone() }.ToJsonString()
                    : op == "sessions" ? "{\"ok\":true,\"data\":{\"ids\":[1," + Tab + "]}}"
                    : "{\"ok\":true,\"data\":{}}";
            },
            EnrichState = d => d,
            Fence = x =>
            {
                page.Add("fence");
                return "{\"ok\":true,\"data\":{}}";
            },
            Processes = x => x["known"].ToJsonString(),
            Screenshot = x =>
            {
                page.Add("shot");
                return "{\"ok\":true}";
            },
            TypeOn = () => true,
            AnswerOn = () => true,
            ReadOn = () => true,
        };
        int shown = 0;
        h.MachineShown = () => shown > 0;
        Func<string, string> Send = line =>
        {
            page.Clear();
            var s = new UiAgentServer(h);
            return s.Handle(line, 0);
        };
        foreach (
            var op in new[]
            {
                "\"op\":\"focus\",\"session\":#",
                "\"op\":\"close-pane\",\"session\":#",
                "\"op\":\"rename\",\"session\":#,\"name\":\"x\"",
                "\"op\":\"group\",\"session\":#,\"group\":\"x\"",
                "\"op\":\"split\",\"session\":#,\"side\":\"right\",\"kind\":\"shell\"",
                "\"op\":\"move\",\"session\":1,\"target\":#,\"edge\":\"left\"",
                "\"op\":\"processes\",\"session\":#",
                "\"op\":\"fence\",\"sessions\":[1,#]",
                "\"op\":\"type\",\"session\":#,\"text\":\"ls\",\"enter\":true",
                "\"op\":\"read\",\"session\":#",
                "\"op\":\"answer\",\"session\":#,\"option\":1",
                "\"op\":\"prompt\",\"session\":#",
                "\"op\":\"wait\",\"session\":#",
                "\"op\":\"watch\",\"sessions\":[#]",
            }
        )
            T(
                "agent refused on a machine tab: " + op.Substring(5, 12),
                () =>
                {
                    string r = Send("{" + op.Replace("#", Tab.ToString()) + "}");
                    return !r.Contains("\"ok\":true") && page.Count == 0;
                }
            );
        T(
            "agent open-file on a machine path refused",
            () => !Send("{\"op\":\"open-file\",\"path\":\"ssh:abcd1234:/etc/passwd\"}").Contains("\"ok\":true") && page.Count == 0
        );
        T("agent processes: machine tabs left out", () => Send("{\"op\":\"processes\"}") == "[1]");
        T(
            "agent screenshot refused while a machine tab is open",
            () =>
            {
                shown = 1;
                string r = Send("{\"op\":\"screenshot\"}");
                shown = 0;
                return r.Contains("refused") && page.Count == 0;
            }
        );
        state =
            JsonNode.Parse(
                "{\"tabs\":[{\"id\":1,\"name\":\"a\"},{\"id\":"
                    + Tab
                    + ",\"name\":\"secret-box\"}],\"activeTab\":"
                    + Tab
                    + ",\"groups\":[{\"name\":\"g\",\"tabIds\":[1,"
                    + Tab
                    + "]},{\"name\":\"prod\",\"tabIds\":["
                    + Tab
                    + "]}],\"views\":[{\"tree\":{\"c\":[1,"
                    + Tab
                    + "]}}],\"panels\":{\"viewer\":{\"active\":1,\"tabs\":[{\"kind\":\"file\",\"name\":\"a.txt\",\"path\":\"C:\\\\a.txt\"},{\"kind\":\"file\",\"name\":\"remote-secret.txt\"}]}}}"
            ) as JsonObject;
        T(
            "agent state: no trace of machine tabs or files",
            () =>
            {
                string r = Send("{\"op\":\"state\"}");
                return r.Contains("\"ok\":true")
                    && !r.Contains(Tab.ToString())
                    && !r.Contains("secret")
                    && !r.Contains("prod")
                    && r.Contains("a.txt");
            }
        );
    }
}
