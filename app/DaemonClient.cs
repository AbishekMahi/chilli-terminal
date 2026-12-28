using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;

// The window's side of the pipe to the session host: finds the host or starts it, then sends and receives frames.
sealed class DaemonClient
{
    const int FirstTryMs = 400, // is one running already?
        AfterStartMs = 5000,
        ConnectMs = 300,
        RetryMs = 100;

    readonly NamedPipeClientStream pipe;
    readonly object gate = new object();

    public event Action<byte, int, byte[]> Received; // on the reader thread
    public event Action Lost;
    public readonly string HostImage; // program file of the session host, null = could not be read
    public int HostPid; // of the session host, 0 = not known (only filled in on a Mac)
    public static string LastError; // why the last connection was refused

    DaemonClient(NamedPipeClientStream p, string image)
    {
        pipe = p;
        HostImage = image;
    }

    // null = no session host, see LastError. Blocks for seconds: not for the window thread.
    public static DaemonClient ConnectOrStart(string exePath)
    {
        var client = Connect(exePath, FirstTryMs);
        if (client != null)
            return client;
        StartHost(exePath);
        return Connect(exePath, AfterStartMs);
    }

    static DaemonClient Connect(string exePath, int forMs)
    {
        long end = Environment.TickCount64 + forMs;
        while (Environment.TickCount64 < end)
        {
            var p = new NamedPipeClientStream(".", Profile.DaemonPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                p.Connect(ConnectMs);
                if (Trusted(p, exePath, out string image))
                {
                    LastError = null;
                    var client = new DaemonClient(p, image);
#if MAC
                    client.HostPid = (int)(PipeTrust.Read(p).Pid ?? 0);
#endif
                    return client;
                }
            }
            catch (TimeoutException) { } // not there yet
            catch (Exception ex)
            {
                CrashLog.Write("connect to the session host", ex);
            }
            p.Dispose();
            Thread.Sleep(RetryMs);
        }
        return null;
    }

#if MAC
    static void StartHost(string exePath)
    {
        MacNative.StartHost(exePath);
    }

    // the session host must be this program file or a host copy of the app (MacHostCopy.cs), run by this user; anything that
    // cannot be told is refused
    static bool Trusted(NamedPipeClientStream p, string exePath, out string image)
    {
        var facts = PipeTrust.Read(p);
        image = facts.Image;
        bool copy = MacHostCopy.IsCopy(image);
        string own = MacNative.PathOf(Environment.ProcessId),
            why = PipeTrust.Check(facts, WindowsIdentity.GetCurrent().User, copy ? image : own);
        // the app was moved while its sessions live: say so instead of losing the connection again and again
        string given = copy ? MacHostCopy.GivenTo(MacNative.Words((int)(facts.Pid ?? 0))) : null;
        if (why == null && given != null && !MacHostCopy.Admits(given, own))
            why = MacHostCopy.ElsewhereMessage(given);
        else if (why != null && !copy && MacHostCopy.BundleOf(image) != null && image != own)
            why = MacHostCopy.ElsewhereMessage(image);
        if (why != null)
            LastError = why;
        return why == null;
    }
#else
    static void StartHost(string exePath)
    {
        try
        {
            using (Process.Start(new ProcessStartInfo(exePath, "--daemon") { UseShellExecute = false, CreateNoWindow = true })) { }
        }
        catch { } // then no connection comes about, and the window says so
    }

    // The name of the pipe can be guessed, so another program of this user could make it first and get everything that is typed.
    // The process behind it must be Chilli: this program, or another copy of it, such as the version before an update. A process
    // that cannot be read, or that belongs to another user of this PC, is refused.
    static bool Trusted(NamedPipeClientStream p, string exePath, out string image)
    {
        var facts = PipeTrust.Read(p);
        image = facts.Image;
        if (image == null || facts.User != null && facts.User != WindowsIdentity.GetCurrent().User)
        {
            LastError = "the session pipe is held by a program of another user";
            return false;
        }
        if (string.Equals(Path.GetFullPath(image), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase))
            return true;
        try
        {
            if (FileVersionInfo.GetVersionInfo(image).ProductName == "Chilli")
                return true;
        }
        catch { } // not readable: refused
        LastError = "the session pipe is held by " + image + ", not by Chilli";
        return false;
    }
#endif

    public void Start()
    {
        var reader = new Thread(() =>
        {
            try
            {
                while (Frames.Read(pipe, out byte type, out int id, out byte[] payload))
                    Received?.Invoke(type, id, payload);
            }
            catch { } // the host is gone
            Lost?.Invoke();
        });
        reader.IsBackground = true;
        reader.Name = "daemon-read";
        reader.Start();
    }

    public void Send(char type, int id, string text)
    {
        try
        {
            Frames.Write(pipe, gate, (byte)type, id, Encoding.UTF8.GetBytes(text ?? ""));
        }
        catch { } // the reader notices that the host is gone
    }
}
