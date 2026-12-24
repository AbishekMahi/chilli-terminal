using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// The replaceable part of phone access: a program that makes 127.0.0.1:<port> reachable under an https address by an outgoing
// connection. It is not trusted: everything that matters is encrypted end to end (RemoteCrypto.cs).
// Here: what all links share, and the user's own server over ssh. Others: PhoneCloudflare.cs, PhoneTailscale.cs.
abstract class PhoneLink : IDisposable
{
    const int MaxLine = 2000;
    const int JobKillOnClose = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    const int JobExtendedLimits = 9; // JobObjectExtendedLimitInformation

    public Action<string> Up = host => { }; // reachable under https://<host>/
    public Action<string> Down = why => { }; // final: the link will not come back by itself
    public Action<string> Trouble = why => { }; // not reachable now and why, still trying ("" = fine again)
    public Action<string> Open = url => { }; // a page the user has to visit before it can go on ("" = done)
    Process program;
    IntPtr job;
    volatile bool ended;
    public bool Ended
    {
        get { return ended; }
    }

    // has the program itself ended? waits at most ms
    public bool Gone(int ms)
    {
        try
        {
            var p = program;
            return p == null || p.WaitForExit(ms);
        }
        catch
        {
            return true;
        }
    }

    protected abstract ProcessStartInfo Command();
    protected abstract void Line(string s); // one line the program printed (never logged)
    protected abstract void Exited(int code);

    // may take seconds: never on the window's thread. Throws LinkProblem with a sentence for the user
    public abstract void Start();

    protected void Run()
    {
        var info = Command();
#if MAC
        info = EndsWithWindow(info);
#endif
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardError = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardInput = true;
        info.WorkingDirectory = Os.Neutral;
        lock (this)
        {
            if (ended)
                return;
            var p = Process.Start(info);
            program = p;
#if !MAC
            TieToWindow(p);
            p.StandardInput.Close();
#endif
            p.EnableRaisingEvents = true;
            p.Exited += (s, e) =>
            {
                int code = -1;
                try
                {
                    code = p.ExitCode;
                }
                catch { } // the code is only a hint
                if (Current(p))
                    Exited(code);
            };
            DataReceivedEventHandler read = (s, e) =>
            {
                if (e.Data != null && Current(p))
                    Line(e.Data.Length > MaxLine ? e.Data.Substring(0, MaxLine) : e.Data);
            };
            p.OutputDataReceived += read;
            p.ErrorDataReceived += read;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
    }

    // a program that was replaced by Rerun has no say any more
    bool Current(Process p)
    {
        return !ended && program == p;
    }

    // ends the program and starts it again with what Command says now
    protected void Rerun()
    {
        lock (this)
        {
            if (ended)
                return;
            var old = program;
            program = null;
            EndProgram(old, false);
        }
        Run();
    }

#if MAC
    // A small shell stands between: it ends the program when its input closes, which macOS does when this window ends or crashes
    static ProcessStartInfo EndsWithWindow(ProcessStartInfo info)
    {
        var shell = new ProcessStartInfo("/bin/sh");
        foreach (
            var a in new[]
            {
                "-c",
                "exec 3<&0; \"$@\" </dev/null 3<&- & p=$!; (cat <&3 >/dev/null; kill $p 2>/dev/null) >/dev/null 2>&1 & w=$!; exec 3<&-; wait $p; c=$?; kill $w 2>/dev/null; exit $c",
                "chilli-link",
                info.FileName,
            }
        )
            shell.ArgumentList.Add(a);
        foreach (var a in info.ArgumentList)
            shell.ArgumentList.Add(a);
        shell.Environment.Clear();
        foreach (var kv in info.Environment)
            shell.Environment[kv.Key] = kv.Value;
        return shell;
    }
#else
    // the program ends with this window, also when the window crashes
    void TieToWindow(Process p)
    {
        try
        {
            if (job == IntPtr.Zero)
            {
                var made = Native.CreateJobObjectW(IntPtr.Zero, null);
                var limits = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION { LimitFlags = JobKillOnClose };
                if (!Native.SetInformationJobObject(made, JobExtendedLimits, ref limits, Marshal.SizeOf(limits)))
                {
                    Native.CloseHandle(made);
                    throw new InvalidOperationException("no job");
                }
                job = made;
            }
            if (!Native.AssignProcessToJobObject(job, p.Handle))
                throw new InvalidOperationException("not in the job");
        }
        catch
        {
            try
            {
                p.Kill();
            }
            catch { } // it has ended already
            throw new InvalidOperationException("the helper program could not be tied to this window");
        }
    }
#endif

    void EndProgram(Process p, bool last)
    {
#if MAC
        try
        {
            p?.StandardInput.Close();
        }
        catch { } // it has ended already
#else
        if (job == IntPtr.Zero)
            return;
        Native.TerminateJobObject(job, 0);
        if (!last)
            return;
        Native.CloseHandle(job);
        job = IntPtr.Zero;
#endif
    }

    public virtual void Dispose()
    {
        lock (this)
        {
            if (ended)
                return;
            ended = true;
            EndProgram(program, true);
        }
    }
}

// why a link cannot start, in a sentence for the user
sealed class LinkProblem : Exception
{
    public LinkProblem(string message)
        : base(message) { }
}

// Does https://<host>/ arrive at this computer? Asked without looking the name up here: a name that is asked for before it
// exists is remembered as missing for a while.
static class PhoneReach
{
    // The server does not know its public name yet and says 421: that answer can only come from here. 200: it knows it already
    public const int NotYetNamed = 421;

    public static bool Mine(int status)
    {
        return status == NotYetNamed || status == 200;
    }

    // connectTo: where the connection goes, a name or an IP address. The certificate must still be the one of host. 0 = no answer
    public static async Task<int> Status(string host, string connectTo, int timeoutMs)
    {
        try
        {
            using var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false,
                ConnectCallback = async (_, cancel) =>
                {
                    var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(connectTo, 443, cancel);
                        return new NetworkStream(socket, true);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                },
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
            using var answer = await client.GetAsync("https://" + host + "/favicon.svg", HttpCompletionOption.ResponseHeadersRead);
            return (int)answer.StatusCode;
        }
        catch
        {
            return 0; // not reachable yet: the caller asks again
        }
    }
}

// Own server: ssh -N -R, with the keys and settings the user's ssh already has. The user's server answers https and passes
// it on to its own 127.0.0.1:<port>.
sealed class ServerLink : PhoneLink
{
    public static readonly Regex TargetRe = new Regex(@"^(?:[A-Za-z0-9_][A-Za-z0-9._-]{0,63}@)?[A-Za-z0-9][A-Za-z0-9._-]{0,252}\z");
    public static string SshOverride,
        ConfigOverride; // tests only
    internal int FarPort; // tests: "server" and window on one PC cannot share a port
    readonly int port;
    readonly string target,
        host;
    int tries;
    bool up,
        unknownHost,
        refused,
        portBusy;

    public ServerLink(int p, string sshTarget, string httpsHost)
    {
        if (!TargetRe.IsMatch(sshTarget ?? ""))
            throw new ArgumentException("target");
        port = p;
        target = sshTarget;
        host = httpsHost;
    }

    public static List<string> Args(int port, string target, string config, int far = 0)
    {
        var a = new List<string>();
        void Option(string v)
        {
            a.Add("-o");
            a.Add(v);
        }
        if (config != null)
        {
            a.Add("-F");
            a.Add(config);
        }
        a.Add("-v");
        a.Add("-N");
        a.Add("-T");
        Option("BatchMode=yes");
        Option("StrictHostKeyChecking=yes");
        Option("ExitOnForwardFailure=yes");
        Option("ForwardAgent=no");
        Option("ForwardX11=no");
        Option("PermitLocalCommand=no");
        Option("ControlMaster=no");
        Option("ControlPath=none");
        Option("ServerAliveInterval=15");
        Option("ServerAliveCountMax=3");
        Option("ConnectTimeout=15");
        a.Add("-R");
        a.Add("127.0.0.1:" + (far == 0 ? port : far) + ":127.0.0.1:" + port);
        a.Add("--");
        a.Add(target);
        return a;
    }

    protected override ProcessStartInfo Command()
    {
        var si = new ProcessStartInfo(
            SshOverride ?? (Os.Mac ? "/usr/bin/ssh" : Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe"))
        );
        foreach (var a in Args(port, target, ConfigOverride, FarPort))
            si.ArgumentList.Add(a);
        return si;
    }

    public override void Start()
    {
        Run();
    }

    protected override void Line(string s)
    {
        if (s.Contains("Host key verification failed"))
            unknownHost = true;
        else if (s.Contains("Permission denied"))
            refused = true;
        else if (s.Contains("remote port forwarding failed"))
            portBusy = true;
        else if (s.Contains("remote forward success"))
        {
            tries = 0;
            Trouble("");
            if (!up)
            {
                up = true;
                Up(host);
            }
        }
    }

    protected override void Exited(int code)
    {
        if (unknownHost)
        {
            Down("This server's identity is not known yet, or it changed. Connect to it once with ssh in a session and check it.");
            return;
        }
        if (refused)
        {
            Down("The server refused the login. Your ssh key for it must work without asking for a password.");
            return;
        }
        if (!up)
        {
            Down(portBusy ? "The server would not open port " + port + " for this PC." : "Could not reach the server with ssh.");
            return;
        }
        portBusy = false;
        Trouble("Connection to your server lost. Trying again…");
        int ms = Math.Min(60000, 2000 << Math.Min(tries++, 5));
        _ = Task.Run(async () =>
        {
            await Task.Delay(ms);
            if (!Ended)
                try
                {
                    Run();
                }
                catch
                {
                    Down("ssh could not be started again.");
                }
        });
    }
}
