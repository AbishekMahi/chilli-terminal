using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

// What a test may reach of the session host, which it runs here without its pipes and without a window.
sealed partial class SessionDaemon
{
    public void TestWindow(Stream window)
    {
        client = window;
        hasClient = window != null;
    }

    public Session TestSession(int id, string command)
    {
        var s = new Session
        {
            Id = id,
            Attached = true,
            Cwd = Path.GetTempPath(),
        };
        lock (sessions)
            sessions[id] = s;
        StartPty(s, command);
        return s;
    }

    public void TestFrame(char type, int id, string text) => Handle(type, id, Encoding.UTF8.GetBytes(text));

    public void TestCli(NamedPipeServerStream pipe) => CliConnection(pipe);

    public static NamedPipeServerStream TestCliPipe(string name) =>
        new NamedPipeServerStream(name, PipeDirection.InOut, 64, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    public int TestWaiting => Volatile.Read(ref waiting);
}

// The session host with real terminals: what a window gets and in which order, and the "wait" calls of chilli-cli.
static class SessionHostTests
{
    const int PatienceMs = 8000;

    // the window's end of the pipe: what the host sends, one frame per write
    sealed class Window : Stream
    {
        readonly StringBuilder kinds = new StringBuilder(),
            output = new StringBuilder();
        public Action OnFirstHistory;
        long afterHistory; // characters of live output since the last replay

        public override void Write(byte[] b, int offset, int count)
        {
            char type = (char)b[offset];
            Action first = null;
            lock (kinds)
            {
                kinds.Append(type);
                if (type == 'O')
                {
                    string text = Encoding.UTF8.GetString(b, offset + 9, count - 9);
                    output.Append(text);
                    afterHistory += text.Length;
                }
                if (type == 'Z')
                    afterHistory = 0;
                if (type == 'Y')
                    (first, OnFirstHistory) = (OnFirstHistory, null);
            }
            first?.Invoke();
        }

        public string Kinds
        {
            get
            {
                lock (kinds)
                    return kinds.ToString();
            }
        }
        // what the page has drawn since it was asked last
        public long Drawn()
        {
            lock (kinds)
            {
                long n = afterHistory;
                afterHistory = 0;
                return n;
            }
        }

        public bool Saw(string text)
        {
            lock (kinds)
                return output.ToString().Contains(text, StringComparison.Ordinal);
        }

        public override void Flush() { }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get; set; }

        public override int Read(byte[] b, int o, int c) => 0;

        public override long Seek(long o, SeekOrigin f) => 0;

        public override void SetLength(long v) { }
    }

    static bool Until(Func<bool> met)
    {
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < PatienceMs; Thread.Sleep(20))
            if (met())
                return true;
        return met();
    }

    // waits for a line, then prints far more than may be on its way to a page, then a mark
    static string Flood =>
#if MAC
        "[\"/bin/sh\",\"-c\",\"read x; head -c 1500000 /dev/zero | tr '\\\\0' a; echo; echo END-OF-FLOOD; sleep 30\"]";
#else
        "cmd.exe /v:off /c \"set /p x= & (for /l %i in (1,1,9000) do @echo aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa)& echo END-OF-FLOOD& ping -n 30 127.0.0.1 >nul\"";
#endif

    static string Echo =>
#if MAC
        "[\"/bin/cat\"]";
#else
        "cmd.exe /k";
#endif

    static string Quiet =>
#if MAC
        "[\"/bin/sleep\",\"60\"]";
#else
        "cmd.exe /c ping -n 60 127.0.0.1 >nul";
#endif

    static string Short =>
#if MAC
        "[\"/bin/sh\",\"-c\",\"echo FIRST\"]";
#else
        "cmd.exe /c echo FIRST";
#endif

    static void With(string command, Action<SessionDaemon, Session, Window> test)
    {
        var host = new SessionDaemon();
        var window = new Window();
        host.TestWindow(window);
        var s = host.TestSession(1, command);
        try
        {
            test(host, s, window);
        }
        finally
        {
            s.Pty.Dispose();
        }
    }

    // a page that was loaded again never confirms what went to the one before it
    static bool ReadingGoesOn()
    {
        bool good = false;
        With(
            Flood,
            (host, s, window) =>
            {
                s.WindowTyped("go\r");
                if (!Until(() => s.Pty.Inflight > 400000))
                    return;
                Thread.Sleep(300);
                if (window.Saw("END-OF-FLOOD"))
                    return;
                host.TestFrame('A', 1, "120,30");
                // the new page confirms what it gets, as the real one does, and nothing else
                good = Until(() =>
                {
                    long now = window.Drawn();
                    if (now > 0)
                        host.TestFrame('C', 1, now.ToString());
                    return window.Saw("END-OF-FLOOD");
                });
            }
        );
        return good;
    }

    static bool LateConfirmations()
    {
        bool good = false;
        With(
            Quiet,
            (host, s, window) =>
            {
                host.TestFrame('C', 1, "1000000");
                good = s.Pty.Inflight == 0;
            }
        );
        return good;
    }

    static bool OutputWaitsForTheHistory()
    {
        bool good = false;
        With(
            Echo,
            (host, s, window) =>
            {
                for (int i = 0; i < 4; i++)
                    s.AddOutput(Encoding.UTF8.GetBytes(new string('h', 50000)), 50000, out _);
                Thread.Sleep(300); // what the program prints at its start is through
                window.OnFirstHistory = () =>
                {
                    s.Pty.Write("LIVE\r");
                    Thread.Sleep(700);
                };
                int before = window.Kinds.Length;
                host.TestFrame('A', 1, "120,30");
                Until(() => window.Saw("LIVE"));
                string got = window.Kinds.Substring(before);
                int from = got.IndexOf('Y'),
                    end = got.IndexOf('Z');
                good = window.Saw("LIVE") && from >= 0 && end > from && !got.Substring(from, end - from).Contains('O');
            }
        );
        return good;
    }

    // output and the end of a program that is over before anyone could listen
    static bool NothingIsMissed()
    {
        var p = new Pty(7, Short, Path.GetTempPath(), 80, 24);
        try
        {
            Thread.Sleep(600);
            var seen = new StringBuilder();
            int code = -99;
            p.HasOutput += x =>
            {
                lock (seen)
                    seen.Append(x.Take());
            };
            p.Exited += (x, c) => code = c;
            p.Start();
            return Until(() =>
            {
                lock (seen)
                    return code == 0 && (seen + p.Take()).Contains("FIRST");
            });
        }
        finally
        {
            p.Dispose();
        }
    }

#if !MAC
    // what lets a background command with a key through: its parent may be gone, its session is still known
    static bool GroupKnowsItsPrograms()
    {
        var p = new Pty(8, "cmd.exe /d /c \"cmd.exe /d /c start /b ping.exe -n 20 127.0.0.1 & ping.exe -n 20 127.0.0.1\"", Path.GetTempPath(), 80, 24);
        try
        {
            p.Start();
            return Until(() => System.Diagnostics.Process.GetProcessesByName("ping").Count(x => SessionGroup.Has(p.ProcessId, x.Id)) >= 2)
                && SessionGroup.Has(p.ProcessId, p.ProcessId)
                && !SessionGroup.Has(p.ProcessId, Environment.ProcessId)
                && !SessionGroup.Has(Environment.ProcessId, Environment.ProcessId);
        }
        finally
        {
            p.Dispose();
        }
    }
#endif

    static (NamedPipeClientStream caller, Thread served) Call(SessionDaemon host, string request)
    {
        string name = Path.Combine(Path.GetTempPath(), "w" + Guid.NewGuid().ToString("N").Substring(0, 8));
#if !MAC
        name = Path.GetFileName(name);
#endif
        var server = SessionDaemon.TestCliPipe(name);
        var served = new Thread(() =>
        {
            server.WaitForConnection();
            host.TestCli(server);
        })
        {
            IsBackground = true,
        };
        served.Start();
        var caller = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        caller.Connect(PatienceMs);
        caller.Write(Encoding.UTF8.GetBytes(request + "\n"));
        caller.Flush();
        return (caller, served);
    }

    static string Answer(NamedPipeClientStream caller)
    {
        var read = new StreamReader(caller, new UTF8Encoding(false)).ReadLineAsync();
        return read.Wait(PatienceMs) ? read.Result ?? "" : "";
    }

    static void Waits(Action<string, Func<bool>> T)
    {
        const string wait = "{\"op\":\"wait\",\"id\":1,\"match\":\"NEVER\",\"timeout\":3600}";
        With(
            Quiet,
            (host, s, window) =>
            {
                var callers = new List<NamedPipeClientStream>();
                bool apart = true;
                for (int i = 0; i < 8; i++)
                {
                    var (caller, served) = Call(host, wait);
                    callers.Add(caller);
                    apart &= served.Join(PatienceMs); // the thread that accepts calls is free again
                }
                T("wait: a waiting call does not hold the thread that takes the next one", () => apart && host.TestWaiting == 8);
                var (more, _) = Call(host, wait);
                string refused = Answer(more);
                T("wait: one more than the limit is refused with a clear message", () => refused.Contains("\"error\":\"busy\""));
                var (other, _) = Call(host, "{\"op\":\"status\"}");
                T("wait: other calls still get an answer", () => Answer(other).Contains("\"ok\":true"));
                foreach (var caller in callers)
                    caller.Dispose();
                T("wait: a caller that is gone frees its place", () => Until(() => host.TestWaiting == 0));
                more.Dispose();
                other.Dispose();
            }
        );
    }

    static bool Reloads()
    {
        var limit = new ReloadLimit();
        return limit.Allow(0)
            && limit.Allow(1000)
            && limit.Allow(2000)
            && !limit.Allow(3000)
            && !limit.Allow(59000)
            && limit.Allow(61000);
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T("attach: what a page before did not confirm does not stop the reading", ReadingGoesOn);
        T("attach: a late confirmation never counts below zero", LateConfirmations);
        T("attach: live output comes after the history, not in between", OutputWaitsForTheHistory);
        T("terminal: output and an end before anyone listens are not lost", NothingIsMissed);
#if !MAC
        T("host: a program whose parent has ended is still known to its session", GroupKnowsItsPrograms);
#endif
        Waits(T);
        T("page: loaded again at most three times a minute", Reloads);
    }
}
