using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Against the throwaway WSL server on 127.0.0.1:22922 (scripts\test-machines-server.sh). Real ssh.exe, real sshd.
//   SafeTests.exe machines chilli-ssh-test
static class MachineLiveTests
{
    static string distro;
    static int n,
        fail;

    static void T(string name, Func<bool> f)
    {
        n++;
        bool ok;
        string x = "";
        var w = Stopwatch.StartNew();
        try
        {
            ok = f();
        }
        catch (Exception e)
        {
            ok = false;
            x = " threw " + e.Message;
        }
        if (!ok)
            fail++;
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + name + x + "  [" + w.ElapsedMilliseconds + " ms]");
    }

    static string Sh(string cmd)
    { // as root inside the throwaway distro
        var i = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
        };
        foreach (var a in new[] { "-d", distro, "-u", "root", "--", "sh" })
            i.ArgumentList.Add(a);
        using (var p = Process.Start(i))
        {
            var b = new UTF8Encoding(false).GetBytes(cmd + "\n");
            p.StandardInput.BaseStream.Write(b, 0, b.Length);
            p.StandardInput.Close();
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return o.Trim();
        }
    }

    static bool Until(Func<bool> f, int ms)
    {
        var w = Stopwatch.StartNew();
        while (w.ElapsedMilliseconds < ms)
        {
            if (f())
                return true;
            Thread.Sleep(50);
        }
        return f();
    }

    static long Ms(Action a)
    {
        var w = Stopwatch.StartNew();
        a();
        return w.ElapsedMilliseconds;
    }

    static string Kind(Action a)
    {
        try
        {
            a();
            return "";
        }
        catch (MachineError e)
        {
            return e.Kind;
        }
        catch (SftpError e)
        {
            return "sftp" + e.Code;
        }
    }

    public static int Run(string d)
    {
        if (d != "chilli-ssh-test")
        {
            Console.WriteLine("only the throwaway distro");
            return 2;
        }
        distro = d;
        const string Pass = "four plain words here";
        string tmp = Path.Combine(Path.GetTempPath(), "chilli mach 100% " + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(tmp);
        Sh(
            "umount /srv/chilli-box/project 2>/dev/null; userdel chilli-box 2>/dev/null; id filesonly >/dev/null 2>&1 || { useradd -M -s /sbin/nologin -d / filesonly; echo 'filesonly:*' | chpasswd -e; }; rm -f /etc/ssh/chilli_keys/*; rm -rf /home/dev/withssh /srv/chilli-box /home/dev/t /srv/box /home/dev/project /etc/ssh/sshd_config.d/*; pkill -u dev tmux; chgrp dev /usr/bin/tmux; chmod 750 /usr/bin/tmux; : > /home/dev/.ssh/authorized_keys; pkill -HUP -o sshd"
        );
        var asked = new List<string>();
        string host = "trust",
            key = Pass;
        MachineHub h = null;
        Func<MachineHub> New = () =>
        {
            var x = new MachineHub(Environment.ProcessPath, Path.Combine(tmp, "machines.json"), Path.Combine(tmp, "keys"));
            x.Ask = q =>
            {
                lock (asked)
                    asked.Add(q.Kind + (q.Retry ? "!" : "") + ":" + q.Fingerprint);
                x.Answer(
                    q.Rid,
                    q.Kind == "host" ? host
                        : q.Kind == "key" ? key
                        : null
                );
            };
            return x;
        };
        h = New();
        Func<string> Asked = () =>
        {
            lock (asked)
            {
                string s = string.Join(",", asked.Select(a => a.Split(':')[0]));
                asked.Clear();
                return s;
            }
        };
        try
        {
            var m = new Machine
            {
                name = "Test box",
                host = "127.0.0.1",
                port = 22922,
                user = "dev",
            };
            T("add a machine", () => h.Add(m) == null && File.Exists(Path.Combine(tmp, "machines.json")));
            T(
                "online / offline",
                () => MachineHub.Online(m, 2000) == true && MachineHub.Online(new Machine { host = "127.0.0.1", port = 1 }, 1500) == false
            );
            T("no key yet = says so, no connection", () => Kind(() => h.Files(m.id)) == "nokey");
            T(
                "make a key (passphrase over the private pipe)",
                () =>
                {
                    h.MakeKey(m.id, Pass);
                    return h.HasKey(m.id) && h.Unlocked(m.id);
                }
            );
            T(
                "the key file is encrypted and the list holds no secret",
                () =>
                {
                    using (
                        var p = Process.Start(
                            new ProcessStartInfo("ssh-keygen", "-y -P \"\" -f \"" + h.KeyFile(m.id) + "\"")
                            {
                                UseShellExecute = false,
                                RedirectStandardError = true,
                                RedirectStandardOutput = true,
                            }
                        )
                    )
                    {
                        p.WaitForExit();
                        return p.ExitCode != 0 && !File.ReadAllText(Path.Combine(tmp, "machines.json")).Contains(Pass);
                    }
                }
            );
            T(
                "only you, admins and the system can read the key",
                () =>
                {
                    var sec = System.IO.FileSystemAclExtensions.GetAccessControl(new FileInfo(h.KeyFile(m.id)));
                    var ok = new[] { "S-1-5-18", "S-1-5-32-544", System.Security.Principal.WindowsIdentity.GetCurrent().User.Value };
                    foreach (
                        System.Security.AccessControl.FileSystemAccessRule r in sec.GetAccessRules(
                            true,
                            true,
                            typeof(System.Security.Principal.SecurityIdentifier)
                        )
                    )
                        if (!ok.Contains(r.IdentityReference.Value))
                            return false;
                    return true;
                }
            );

            // First contact, wrong key
            host = "no";
            T(
                "first contact: not trusted = no connection, nothing remembered",
                () =>
                    (Kind(() => h.Files(m.id)) is string k && (k == "unknown-host" || k == "cancelled"))
                    && Asked() == "host"
                    && !h.Trusted(m.id)
            );
            host = "trust";
            T("wrong key (line not added there yet)", () => Kind(() => h.Files(m.id)) == "auth");
            T(
                "the fingerprint shown is the server's real one",
                () =>
                {
                    string real = Sh("ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub").Split(' ')[1];
                    return h.Trusted(m.id) && lastFp(asked) == real;
                }
            );
            Asked();
            Sh("cat > /tmp/k <<'E'\n" + MachineSetup.AddCommand(h.Pub(m.id)) + "\nE\nsu - dev -s /bin/sh /tmp/k");
            T(
                "the line to add works; connects without asking again",
                () =>
                {
                    var c = h.Files(m.id);
                    return !c.Dead && Asked() == "";
                }
            );
            T(
                "a wrong passphrase is asked again, then works",
                () =>
                {
                    h.Lock(m.id);
                    int i = 0;
                    var a0 = h.Ask;
                    h.Ask = q =>
                    {
                        lock (asked)
                            asked.Add(q.Kind + (q.Retry ? "!" : "") + ":");
                        h.Answer(q.Rid, i++ == 0 ? "wrong pass phrase" : Pass);
                    };
                    h.Files(m.id);
                    h.Ask = a0;
                    return Asked() == "key,key!";
                }
            );
            T(
                "Lock forgets the passphrase and ends the connection",
                () =>
                {
                    var c = h.Files(m.id);
                    h.Lock(m.id);
                    return c.Dead && !h.Unlocked(m.id);
                }
            );
            T(
                "a cancelled question = not connected",
                () =>
                {
                    var a0 = h.Ask;
                    h.Ask = q => h.Answer(q.Rid, null);
                    string k = Kind(() => h.Files(m.id));
                    h.Ask = a0;
                    return k == "cancelled";
                }
            );
            T(
                "a stranger's program with a made-up ticket gets nothing",
                () =>
                {
                    h.Files(m.id);
                    var p = System.IO.Directory.GetFiles(@"\\.\pipe\").Select(Path.GetFileName).First(x => x.StartsWith("Chilli.ask."));
                    var i = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, RedirectStandardOutput = true };
                    i.ArgumentList.Add("Enter passphrase for key '" + h.KeyFile(m.id) + "': ");
                    i.Environment["CHILLI_ASK"] = p + "|" + new string('A', 48);
                    using (var q = Process.Start(i))
                    {
                        string o = q.StandardOutput.ReadToEnd();
                        q.WaitForExit();
                        return q.ExitCode == 1 && o == "";
                    }
                }
            );

            T(
                "no click while locked: 'ask', no question; with a click it connects",
                () =>
                {
                    h.Lock(m.id);
                    Asked();
                    bool a = Kind(() => h.Files(m.id, false)) == "ask" && Asked() == "";
                    var c = h.Files(m.id);
                    return a && ReferenceEquals(h.Files(m.id, false), c);
                }
            );
            T(
                "Lock while a second request waits: it asks nothing afterwards and nothing is remembered",
                () =>
                {
                    h.Lock(m.id);
                    int qs = 0,
                        first = 0;
                    var a0 = h.Ask;
                    h.Ask = q =>
                    {
                        if (Interlocked.Increment(ref qs) == 1)
                            first = q.Rid;
                        else
                            h.Answer(q.Rid, Pass);
                    };
                    var t1 = Task.Run(() => Kind(() => h.Files(m.id)));
                    if (!Until(() => qs == 1, 8000))
                        return false;
                    int era = h.EraOf(m.id);
                    var t2 = Task.Run(() => Kind(() => h.Files(m.id, true, era)));
                    Thread.Sleep(300);
                    h.Lock(m.id);
                    Task.WaitAll(new Task[] { t1, t2 }, 15000);
                    Thread.Sleep(500);
                    h.Ask = a0;
                    return qs == 1 && t1.Result != "" && t2.Result == "cancelled" && !h.Unlocked(m.id);
                }
            );

            // files
            Sh(
                "su - dev -s /bin/bash <<'E'\nmkdir -p ~/t/big ~/t/evil ~/t/dir; cd ~/t; for i in $(seq 5000); do : > big/file-$i.txt; done; printf 'one\\ntwo\\n' > a.txt; printf 'one\\r\\ntwo\\r\\n' > crlf.txt; ln -s /etc/passwd link; ln -s a.txt alink; head -c 1000000 /dev/zero | tr '\\0' 'x' > 1mb.txt; head -c 60000000 /dev/urandom > 60mb.bin; chmod 640 a.txt\ncd evil; : > \"$(printf 'esc\\033]0;pwned\\007.txt')\"; : > \"$(printf 'new\\nline')\"; : > \"$(printf 'photo\\342\\200\\256gnp.exe')\"; : > \"$(printf 'bad\\377byte')\"; : > '-rf'; : > '<img src=x onerror=alert(1)>'; : > 'back\\..\\slash.txt'; : > 'con'; : > ' spaces '\nE"
            );
            string H = "/home/dev/t";
            h.Lock(m.id);
            long cold = Ms(() => MachineFiles.List(h.Files(m.id), H, out _));
            var c0 = h.Files(m.id);
            var small = Enumerable
                .Range(0, 20)
                .Select(i0 => Ms(() => MachineFiles.List(h.Files(m.id), H, out bool _)))
                .OrderBy(x => x)
                .ToList();
            int cnt = 0;
            long big = Ms(() => cnt = MachineFiles.List(c0, H + "/big", out bool _).Count);
            var open1 = Enumerable
                .Range(0, 20)
                .Select(_ => Ms(() => MachineFiles.Read(c0, "x", H + "/a.txt", false, false)))
                .OrderBy(x => x)
                .ToList();
            long mb = Ms(() => MachineFiles.Read(c0, "x", H + "/1mb.txt", false, false));
            Console.WriteLine(
                "SPEED first folder incl. login "
                    + cold
                    + " ms; folder "
                    + small[10]
                    + " ms (worst "
                    + small[19]
                    + "); 5000 files "
                    + big
                    + " ms; open small file "
                    + open1[10]
                    + " ms (worst "
                    + open1[19]
                    + "); open 1 MB "
                    + mb
                    + " ms"
            );
            T("5000-file folder complete", () => cnt == 5000);
            var ev = MachineFiles.List(c0, H + "/evil", out _);
            T(
                "hostile names: all shown, tricky ones cannot be opened, no control characters",
                () =>
                    ev.Count == 9
                    && ev.Count(x => x.x) == 4
                    && !ev.Any(x => x.n.Any(ch => ch < 32 || ch == '\u202E'))
                    && ev.Any(x => x.n == "back\\..\\slash.txt" && !x.x)
            );
            T(
                "folder link is followed, file link reads its target",
                () => MachineFiles.Read(c0, "x", H + "/alink", false, false).text == "one\ntwo\n"
            );
            string save(string f, string text, string hash, bool force = false)
            {
                return MachineFiles.Write(c0, H + "/" + f, text, "utf8", "\n", hash, force, out _);
            }
            var o1 = MachineFiles.Read(c0, "x", H + "/a.txt", false, true);
            T(
                "edit and save keeps mode and owner",
                () =>
                    o1.editable
                    && save("a.txt", "new\n", o1.hash) == null
                    && Sh("cat /home/dev/t/a.txt; stat -c '%a %U' /home/dev/t/a.txt") == "new\n640 dev"
            );
            T(
                "a file that changed meanwhile is not overwritten",
                () => save("a.txt", "mine\n", o1.hash) == "CHANGED" && Sh("cat /home/dev/t/a.txt") == "new"
            );
            T(
                "a deleted file is reported",
                () => save("gone.txt", "x", o1.hash) == "DELETED" && Sh("ls /home/dev/t/gone.txt 2>&1 | grep -c 'No such'") == "1"
            );
            T("overwrite only when chosen", () => save("a.txt", "mine\n", o1.hash, true) == null && Sh("cat /home/dev/t/a.txt") == "mine");
            T(
                "saving through a link writes the target, keeps the link",
                () =>
                {
                    var l = MachineFiles.Read(c0, "x", H + "/alink", false, true);
                    return save("alink", "via link\n", l.hash) == null
                        && Sh("cat /home/dev/t/a.txt; readlink /home/dev/t/alink") == "via link\na.txt";
                }
            );
            T(
                "a file you may not write: clear message, untouched",
                () =>
                {
                    var l = MachineFiles.Read(c0, "x", "/etc/passwd", false, true);
                    string e = MachineFiles.Write(c0, "/etc/passwd", "x", "utf8", "\n", l.hash, false, out _);
                    return e != null && e.Contains("permission") && Sh("grep -c root: /etc/passwd") != "0";
                }
            );
            T("no leftovers after saving", () => Sh("ls -A /home/dev/t | grep -c chilli-") == "0");
            string up = Path.Combine(tmp, "up.bin");
            File.WriteAllBytes(up, Enumerable.Range(0, 60000000).Select(i => (byte)(i * 31 >> 3)).ToArray());
            long tu = 0,
                td = 0;
            T(
                "upload 60 MB",
                () =>
                {
                    tu = Ms(() =>
                    {
                        using (var s = File.OpenRead(up))
                            if (!c0.Upload(s, H + "/up.bin", false, null, null))
                                throw new Exception("taken");
                    });
                    return Sh("sha256sum < /home/dev/t/up.bin")
                        .StartsWith(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(up))).ToLower());
                }
            );
            T(
                "upload onto an existing name needs a yes",
                () =>
                {
                    using (var s = File.OpenRead(up))
                        return !c0.Upload(s, H + "/a.txt", false, null, null) && Sh("cat /home/dev/t/a.txt") == "via link";
                }
            );
            string dn = Path.Combine(tmp, "down.bin");
            T(
                "download 60 MB, marked as from the internet",
                () =>
                {
                    td = Ms(() => MachineFiles.Download(c0, H + "/60mb.bin", dn, null, null));
                    return Sh("sha256sum < /home/dev/t/60mb.bin")
                            .StartsWith(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dn))).ToLower())
                        && File.ReadAllText(dn + ":Zone.Identifier").Contains("ZoneId=3");
                }
            );
            Console.WriteLine("SPEED upload " + 60000 / Math.Max(1, tu) + " MB/s, download " + 60000 / Math.Max(1, td) + " MB/s");
            T(
                "stop a download: nothing left behind",
                () =>
                {
                    try
                    {
                        MachineFiles.Download(c0, H + "/60mb.bin", dn + "2", null, () => true);
                        return false;
                    }
                    catch (SftpError)
                    {
                        return Directory.GetFiles(tmp, "down.bin2*").Length == 0;
                    }
                }
            );
            T(
                "a file far bigger than the machine said: stopped, nothing left behind",
                () =>
                {
                    long s0 = MachineFiles.DownloadSlack;
                    MachineFiles.DownloadSlack = 100000;
                    try
                    {
                        MachineFiles.Download(c0, H + "/60mb.bin", dn + "3", null, null, 1000);
                        return false;
                    }
                    catch (SftpError e)
                    {
                        return e.Message.Contains("much more") && Directory.GetFiles(tmp, "down.bin3*").Length == 0;
                    }
                    finally
                    {
                        MachineFiles.DownloadSlack = s0;
                    }
                }
            );
            T("the connection still works after that", () => MachineFiles.Read(c0, "x", H + "/alink", false, false).text == "via link\n");
            T(
                "lost file connection: noticed, next use reconnects",
                () =>
                {
                    Sh("pkill -u dev sshd-session; pkill -u dev sshd");
                    return Until(() => c0.Dead, 5000) && MachineFiles.List(h.Files(m.id), H, out _).Count > 3;
                }
            );
            T(
                "idle file connection closes itself",
                () =>
                {
                    h.IdleMinutes = 0;
                    var c = h.Files(m.id);
                    c.LastUse = DateTime.UtcNow.AddMinutes(-1);
                    typeof(MachineHub)
                        .GetMethod("IdleCheck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        .Invoke(h, null);
                    h.IdleMinutes = 10;
                    return c.Dead;
                }
            );

            // terminals
            var outp = new StringBuilder();
            var states = new List<string>();
            int tab = MachineIds.Base + 1;
            h.Output = (id, s) =>
            {
                lock (outp)
                    outp.Append(s);
                h.Ack(id, s.Length);
            };
            h.StateIs = (id, s, t) =>
            {
                lock (states)
                    states.Add(s);
            };
            Func<string, int, bool> See = (s, ms) =>
                Until(
                    () =>
                    {
                        lock (outp)
                            return outp.ToString().Contains(s);
                    },
                    ms
                );
            Func<string, int, bool> St = (s, ms) =>
                Until(
                    () =>
                    {
                        lock (states)
                            return states.Count > 0 && states[states.Count - 1] == s;
                    },
                    ms
                );
            Action Clr = () =>
            {
                lock (outp)
                    outp.Clear();
            };
            T(
                "Check finds tmux and the system",
                () =>
                {
                    var r = h.Check(m.id);
                    return r.Tmux == "yes" && r.System == "Linux" && m.tmux == "yes";
                }
            );
            T(
                "terminal connects",
                () =>
                {
                    h.Open(tab, m.id, "abc123", 100, 30);
                    return St("connected", 10000);
                }
            );
            T(
                "typing works",
                () =>
                {
                    h.Input(tab, "X=kept; echo $((6*7))-done\r");
                    return See("42-done", 5000);
                }
            );
            T(
                "connection lost: reconnects by itself into the same tmux work",
                () =>
                {
                    Clr();
                    Sh("pkill -u dev sshd-session; pkill -u dev sshd");
                    if (
                        !Until(
                            () =>
                            {
                                lock (states)
                                    return states.Contains("waiting");
                            },
                            5000
                        ) || !St("connected", 15000)
                    )
                        return false;
                    h.Input(tab, "echo $X-$((7*7))\r");
                    return See("kept-49", 5000);
                }
            );
            T(
                "no answer at all (frozen server): noticed and reconnected",
                () =>
                {
                    lock (states)
                        states.Clear();
                    Sh("pkill -STOP -u dev sshd-session; pkill -STOP -u dev sshd");
                    bool w = Until(
                        () =>
                        {
                            lock (states)
                                return states.Contains("waiting");
                        },
                        50000
                    );
                    Sh("pkill -KILL -u dev sshd-session; pkill -KILL -u dev sshd");
                    return w && St("connected", 40000);
                }
            );
            T(
                "a reconnect while locked never asks by surprise",
                () =>
                {
                    Asked();
                    h.Lock(m.id);
                    return St("stopped", 5000) && Asked() == "";
                }
            );
            T(
                "Enter connects again",
                () =>
                {
                    h.Open(tab, m.id, "abc123", 100, 30);
                    return St("connected", 10000);
                }
            );
            T(
                "close the tab: the work stays there, can be listed and ended",
                () =>
                {
                    h.Close(tab);
                    Thread.Sleep(500);
                    if (!h.Check(m.id).Running.Contains("abc123"))
                        return false;
                    h.EndRemote(m.id, "abc123");
                    return h.Check(m.id).Running.Count == 0;
                }
            );
            T(
                "exit = ended, not reconnected",
                () =>
                {
                    m.tmux = "no";
                    Clr();
                    h.Open(tab, m.id, "abc124", 100, 30);
                    if (!St("connected", 10000))
                        return false;
                    Thread.Sleep(500);
                    h.Input(tab, "exit 3\r");
                    return St("ended", 5000) && h.SessionCount == 0;
                }
            );
            T(
                "without tmux: reconnects, but as a new shell (and says it loses work)",
                () =>
                {
                    Clr();
                    h.Open(tab, m.id, "abc125", 100, 30);
                    if (!St("connected", 10000) || !h.LosesWork)
                        return false;
                    h.Input(tab, "Y=lost\r");
                    Thread.Sleep(500);
                    lock (states)
                        states.Clear();
                    Sh("pkill -u dev sshd-session; pkill -u dev sshd");
                    if (
                        !Until(
                            () =>
                            {
                                lock (states)
                                    return states.Contains("waiting");
                            },
                            5000
                        ) || !St("connected", 15000)
                    )
                        return false;
                    Clr();
                    h.Input(tab, "echo [$Y]$((5*5))\r");
                    return See("[]25", 5000);
                }
            );
            T("no tunnels with this key", () => Sh("cat /home/dev/.ssh/authorized_keys").StartsWith("restrict,pty "));
            h.Close(tab);

            // A changed identity
            Sh(
                "cp /etc/ssh/ssh_host_ed25519_key /tmp/hk; cp /etc/ssh/ssh_host_ed25519_key.pub /tmp/hk.pub; rm /etc/ssh/ssh_host_ed25519_key*; ssh-keygen -q -t ed25519 -N '' -f /etc/ssh/ssh_host_ed25519_key; pkill -HUP -o sshd"
            );
            Thread.Sleep(800);
            h.Lock(m.id);
            Asked();
            T(
                "changed identity: files blocked, no question, no passphrase asked",
                () =>
                {
                    string k = Kind(() => h.Files(m.id));
                    return k == "changed" && Asked() == "";
                }
            );
            T(
                "changed identity: terminal blocked, no retry",
                () =>
                {
                    lock (states)
                        states.Clear();
                    h.Open(tab, m.id, "abc126", 80, 24);
                    return St("blocked", 8000) && !St("waiting", 2500);
                }
            );
            h.Close(tab);
            T(
                "only after 'forget' it is a first contact again",
                () =>
                {
                    h.ForgetIdentity(m.id);
                    bool ok = !h.Files(m.id).Dead;
                    return ok && Asked() == "host,key";
                }
            );
            Sh("cp /tmp/hk /etc/ssh/ssh_host_ed25519_key; cp /tmp/hk.pub /etc/ssh/ssh_host_ed25519_key.pub; pkill -HUP -o sshd");
            Thread.Sleep(800);

            T(
                "another KIND of host key only (ecdsa) = changed identity, never a first contact",
                () =>
                {
                    h.Files(m.id);
                    h.Lock(m.id);
                    Asked();
                    Sh("echo 'HostKey /etc/ssh/ssh_host_ecdsa_key' > /etc/ssh/sshd_config.d/00-k.conf; pkill -HUP -o sshd");
                    Thread.Sleep(800);
                    string k = Kind(() => h.Files(m.id));
                    Sh("rm /etc/ssh/sshd_config.d/00-k.conf; pkill -HUP -o sshd");
                    Thread.Sleep(800);
                    return k == "changed" && Asked() == "";
                }
            );
            T(
                "Lock while a connection is being made: nothing stays open",
                () =>
                {
                    h.ForgetIdentity(m.id);
                    h.Files(m.id);
                    for (int i = 0; i < 6; i++)
                    {
                        h.Lock(m.id);
                        var a0 = h.Ask;
                        h.Ask = q => h.Answer(q.Rid, Pass);
                        var tk = Task.Run(() => Kind(() => h.Files(m.id)));
                        Thread.Sleep(250 + i * 130);
                        h.Lock(m.id);
                        tk.Wait(20000);
                        h.Ask = a0;
                        if (h.Connected(m.id))
                            return false;
                    }
                    Asked();
                    return true;
                }
            );

            // Only these folders
            var f1 = new Machine
            {
                name = "Limited",
                host = "127.0.0.1",
                port = 22922,
                user = "filesonly",
                access = "folders",
            };
            h.Add(f1);
            h.MakeKey(f1.id, Pass);
            Sh(
                "mkdir -p /srv/box /home/dev/project/sub; echo hi > /home/dev/project/ok.txt; ln -s /etc/passwd /home/dev/project/escape; ln -s ../../../../etc /home/dev/project/up; chown -R filesonly /home/dev/project; chmod 755 /home/dev"
            );
            Sh(
                "echo 'restrict "
                    + h.Pub(f1.id)
                    + "' > /etc/ssh/chilli_keys/filesonly; printf 'Match User filesonly\\n AuthorizedKeysFile /etc/ssh/chilli_keys/%%u\\nMatch all\\n' > /etc/ssh/sshd_config.d/10-filesonly.conf; usermod -s /bin/sh filesonly; pkill -HUP -o sshd"
            );
            Thread.Sleep(800);
            T("limit promised but not set up on the server (shell works) = refused", () => Kind(() => h.Files(f1.id)) == "limit");
            Sh(
                "printf 'Match User filesonly\\n AuthorizedKeysFile /etc/ssh/chilli_keys/%%u\\n ForceCommand internal-sftp\\nMatch all\\n' > /etc/ssh/sshd_config.d/10-filesonly.conf; pkill -HUP -o sshd"
            );
            Thread.Sleep(800);
            T("files only but the whole disk visible = refused", () => Kind(() => h.Files(f1.id)) == "limit");
            Sh(
                "chown -R dev /home/dev/project; userdel filesonly; rm /etc/ssh/sshd_config.d/10-filesonly.conf /etc/ssh/chilli_keys/filesonly"
            );
            f1.user = "chilli-box";
            Func<string, string> Setup = folder =>
                Sh(
                    "apk add --no-cache acl util-linux >/dev/null 2>&1\n"
                        + MachineSetup
                            .FolderScript(f1.user, new[] { folder }, h.Pub(f1.id))
                            .Replace("sudo sh", "sh")
                            .Replace("systemctl reload ssh 2>/dev/null || systemctl reload sshd", "pkill -HUP -o sshd")
                );
            Func<string> State = () =>
                Sh("cat /etc/fstab /etc/passwd /etc/shadow | md5sum; ls /srv /etc/ssh/sshd_config.d /etc/ssh/chilli_keys");
            string before = State();
            T(
                "setup: a folder that does not exist stops it, nothing changed",
                () => Setup("/home/dev/nothere").Contains("STOPPED") && State() == before
            );
            T(
                "setup: a folder with a .ssh inside stops it, nothing changed",
                () =>
                {
                    Sh("mkdir -p /home/dev/withssh/x/.ssh");
                    return Setup("/home/dev/withssh").Contains("STOPPED") && State() == before;
                }
            );
            T(
                "setup: a folder behind a link stops it, nothing changed",
                () =>
                {
                    Sh("ln -sfn /home/dev /home/dev/share; ln -sfn /etc /home/dev/share2");
                    bool ok =
                        Setup("/home/dev/share").Contains("goes through a link")
                        && Setup("/home/dev/share2").Contains("goes through a link")
                        && Setup("/home/dev/share/project").Contains("goes through a link")
                        && State() == before;
                    Sh("rm /home/dev/share /home/dev/share2");
                    return ok;
                }
            );
            T(
                "setup: the home of a login elsewhere stops it",
                () =>
                {
                    Sh("mkdir -p /data/people/ann /data/ok; useradd -M -d /data/people/ann -s /bin/sh ann");
                    string x = State();
                    bool ok =
                        Setup("/data/people/ann").Contains("home of a login")
                        && Setup("/data/people").Contains("home of a login")
                        && State() == x;
                    Sh("userdel ann; rm -rf /data");
                    return ok;
                }
            );
            T(
                "setup: leftovers of an earlier setup stop it",
                () =>
                {
                    Sh("mkdir -p /srv/chilli-box/old");
                    string x = State();
                    bool ok = Setup("/home/dev/project").Contains("earlier setup") && State() == x;
                    Sh("rm -rf /srv/chilli-box");
                    return ok;
                }
            );
            T(
                "setup: an existing user stops it, nothing changed",
                () =>
                {
                    Sh("useradd -M chilli-box");
                    string x = State();
                    bool ok = Setup("/home/dev/project").Contains("exists already") && State() == x;
                    Sh("userdel chilli-box");
                    return ok;
                }
            );
            T(
                "setup runs to the end",
                () =>
                {
                    string o = Setup("/home/dev/project");
                    if (!o.Contains("Done."))
                        Console.WriteLine(o);
                    return o.Contains("Done.");
                }
            );
            Thread.Sleep(800);
            SftpClient fc = null;
            T(
                "Chilli's own setup lines give a working limit",
                () =>
                {
                    fc = h.Files(f1.id);
                    return MachineFiles.List(fc, "/", out _).Count == 1
                        && MachineFiles.Read(fc, "x", "/project/ok.txt", false, true).text == "hi\n";
                }
            );
            T(
                "Check of a limited machine makes a new connection",
                () =>
                {
                    var old = h.Files(f1.id);
                    bool ok = h.Check(f1.id).Limit == "ok" && old.Dead;
                    fc = h.Files(f1.id);
                    return ok && !ReferenceEquals(old, fc) && !fc.Dead;
                }
            );
            T(
                "editing inside works",
                () =>
                {
                    var l = MachineFiles.Read(fc, "x", "/project/ok.txt", false, true);
                    string e = MachineFiles.Write(fc, "/project/ok.txt", "edited\n", "utf8", "\n", l.hash, false, out _);
                    if (e != null)
                        throw new Exception(e);
                    return Sh("cat /home/dev/project/ok.txt") == "edited";
                }
            );
            foreach (
                var p in new[]
                {
                    "/../../etc/passwd",
                    "/project/../../../etc/passwd",
                    "/etc/passwd",
                    "/project/escape",
                    "/project/up/passwd",
                    "/../home/dev/t/a.txt",
                    "/proc/self/environ",
                }
            )
                T(
                    "the server blocks " + p,
                    () =>
                    {
                        try
                        {
                            fc.ReadAll(p, 100);
                            return false;
                        }
                        catch (SftpError e)
                        {
                            return e.Code == 2 || e.Code == 3;
                        }
                    }
                );
            T(
                "a login that only shows a banner and refuses = the limit is not proved",
                () =>
                {
                    string cf = "/etc/ssh/sshd_config.d/00-banner.conf";
                    Sh(
                        "printf 'Authenticated to 127.0.0.1\\n' > /tmp/banner; printf 'Banner /tmp/banner\\nMatch User chilli-box\\n ForceCommand /bin/false\\nMatch all\\n' > "
                            + cf
                            + "; pkill -HUP -o sshd"
                    );
                    Thread.Sleep(800);
                    string k = Kind(() => h.Check(f1.id));
                    Sh("rm " + cf + "; pkill -HUP -o sshd");
                    Thread.Sleep(800);
                    if (k != "limit")
                        throw new Exception("kind " + k);
                    return h.Check(f1.id).Limit == "ok";
                }
            );
            T(
                "no terminal for a limited machine",
                () =>
                {
                    try
                    {
                        h.Open(tab, f1.id, "abc127", 80, 24);
                        return false;
                    }
                    catch (MachineError e)
                    {
                        return e.Kind == "limit";
                    }
                }
            );

            // Ssh config machines, remove, restart
            string cfgKey = Path.Combine(tmp, "own");
            using (
                var p = Process.Start(
                    new ProcessStartInfo("ssh-keygen", "-q -t ed25519 -N \"\" -f \"" + cfgKey + "\"") { UseShellExecute = false }
                )
            )
                p.WaitForExit();
            Sh("echo '" + File.ReadAllText(cfgKey + ".pub").Trim() + "' >> /home/notmux/.ssh/authorized_keys");
            h.ConfigFile = Path.Combine(tmp, "cfg");
            File.WriteAllText(
                h.ConfigFile,
                "Host labbox\n HostName 127.0.0.1\n Port 22922\n User notmux\n IdentityFile \""
                    + cfgKey.Replace('\\', '/').Replace("%", "%%")
                    + "\"\n ForwardAgent yes\n"
            );
            var cm = new Machine { name = "From config", alias = "labbox" };
            Asked();
            h.Add(cm);
            T(
                "own key readable by others: said in plain words",
                () =>
                {
                    try
                    {
                        h.Check(cm.id);
                        return true;
                    }
                    catch (MachineError e)
                    {
                        return e.Message.Contains("other users");
                    }
                }
            );
            Asked();
            var acl = new System.Security.AccessControl.FileSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(
                new System.Security.AccessControl.FileSystemAccessRule(
                    System.Security.Principal.WindowsIdentity.GetCurrent().User,
                    System.Security.AccessControl.FileSystemRights.FullControl,
                    System.Security.AccessControl.AccessControlType.Allow
                )
            );
            System.IO.FileSystemAclExtensions.SetAccessControl(new FileInfo(cfgKey), acl);
            T(
                "machine from the ssh config, its own key, no tmux there",
                () =>
                {
                    var r = h.Check(cm.id);
                    return r.Tmux == "no" && Asked() == "";
                }
            );
            T(
                "remove: key, identity and folder are gone",
                () =>
                {
                    string k = h.KeyFile(m.id),
                        l = MachineSetup.RemoveCommand(m);
                    h.Remove(m.id);
                    Sh("cat > /tmp/k <<'E'\n" + l + "\nE\nsu - dev -s /bin/sh /tmp/k");
                    return !File.Exists(k)
                        && !Directory.Exists(Path.GetDirectoryName(k))
                        && h.Get(m.id) == null
                        && !Sh("cat /home/dev/.ssh/authorized_keys").Contains(m.id);
                }
            );
            T(
                "a new window knows the list but no passphrase",
                () =>
                {
                    using (var h2 = New())
                        return h2.All().Count == 2 && !h2.Unlocked(f1.id);
                }
            );
            h.Dispose();
            T(
                "closing ends every ssh it started",
                () =>
                    Until(
                        () =>
                            Process
                                .GetProcessesByName("ssh")
                                .Count(p =>
                                {
                                    try
                                    {
                                        return p.StartTime > Process.GetCurrentProcess().StartTime;
                                    }
                                    catch
                                    {
                                        return false;
                                    }
                                }) == 0,
                        4000
                    )
            );
            T("no log files left", () => Directory.GetFiles(tmp, "*.log", SearchOption.AllDirectories).Length == 0);
        }
        finally
        {
            try
            {
                h.Dispose();
            }
            catch { }
            Thread.Sleep(500);
            try
            {
                Directory.Delete(tmp, true);
            }
            catch { }
            Sh("umount /srv/chilli-box/project 2>/dev/null; sed -i '/srv.chilli-box/d' /etc/fstab; rm -rf /home/dev/t");
        }
        Console.WriteLine(fail == 0 ? "ALL PASS (" + n + ")" : fail + " of " + n + " FAILED");
        return fail == 0 ? 0 : 1;
    }

    static string lastFp(List<string> a)
    {
        lock (a)
            return a.LastOrDefault(x => x.StartsWith("host:"))?.Substring(5);
    }
}
