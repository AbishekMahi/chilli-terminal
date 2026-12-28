using System;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

// One request of chilli-cli on a pipe of Chilli: the session host's or the window's. Before anything is written the server is
// checked: this user, and exactly the Chilli.exe that belongs to this chilli-cli (PipeTrust).
static class PipeCall
{
    const int ReadBytes = 65536;

    public enum Fail
    {
        None,
        Missing,
        Busy,
        NotMine,
        Untrusted,
        Io,
        Timeout,
        TooLarge,
        Empty,
    }

    // listing the pipe folder never connects to a pipe (File.Exists on a pipe would use up a waiting instance)
    public static bool Exists(string name)
    {
        if (Os.Mac)
            return File.Exists(name); // the path of a socket
        try
        {
            foreach (var f in Directory.EnumerateFiles(@"\\.\pipe\"))
                if (string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        catch { }
        return false;
    }

    // On a Mac the socket of a program that has ended stays as a file, and nothing answers at it.
    static bool LeftBehind(string path)
    {
        using (var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            try
            {
                socket.Connect(new UnixDomainSocketEndPoint(path));
                return false;
            }
            catch (SocketException ex)
            {
                return ex.SocketErrorCode == SocketError.ConnectionRefused;
            }
    }

    // oneLine: the answer ends at the first line break (the window may keep the pipe open), else when the pipe closes.
    // maxBytes: a longer answer is refused (TooLarge). replyMs covers writing the request and reading the answer.
    public static string Exchange(
        string pipe,
        string request,
        int connectMs,
        int replyMs,
        int maxBytes,
        bool oneLine,
        out Fail why,
        out string detail
    )
    {
        why = Fail.None;
        detail = null;
        if (!Exists(pipe))
        {
            why = Fail.Missing;
            return null;
        }
        // asynchronous: closing it then ends a read that still waits
        using (var p = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous))
        {
            try
            {
                p.Connect(connectMs);
            }
            catch (TimeoutException)
            {
                why = Os.Mac && LeftBehind(pipe) ? Fail.Missing : Fail.Busy;
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                why = Fail.NotMine;
                detail = "the pipe does not belong to your " + Os.Say("Windows", "Mac") + " user";
                return null;
            }
            catch (IOException ex)
            {
                why = Fail.Io;
                detail = ex.Message;
                return null;
            }
            string bad;
            try
            {
                bad = PipeTrust.CheckAny(PipeTrust.Read(p), WindowsIdentity.GetCurrent().User, PipeTrust.AppExes(AppContext.BaseDirectory));
            }
            catch (Exception ex)
            {
                bad = "could not check the serving process: " + ex.Message;
            }
            if (bad != null)
            {
                why = Fail.Untrusted;
                detail = bad;
                return null;
            }
            var answer = new MemoryStream();
            bool tooLarge = false;
            var exchange = Task.Run(() =>
            {
                p.Write(Encoding.UTF8.GetBytes(request + "\n"));
                p.Flush();
                var part = new byte[ReadBytes];
                int got;
                while ((got = p.Read(part, 0, part.Length)) > 0)
                {
                    int lineEnd = oneLine ? Array.IndexOf(part, (byte)'\n', 0, got) : -1;
                    answer.Write(part, 0, lineEnd >= 0 ? lineEnd : got);
                    if (answer.Length > maxBytes)
                    {
                        tooLarge = true;
                        return;
                    }
                    if (lineEnd >= 0)
                        return;
                }
            });
            bool done;
            try
            {
                done = exchange.Wait(replyMs);
            }
            catch (AggregateException ex)
            {
                why = Fail.Io;
                detail = ex.InnerException?.Message;
                return null;
            }
            if (!done)
            {
                why = Fail.Timeout;
                return null;
            }
            if (tooLarge)
            {
                why = Fail.TooLarge;
                return null;
            }
            string text = Encoding.UTF8.GetString(answer.ToArray()).Trim();
            if (text.Length == 0)
            {
                why = Fail.Empty;
                return null;
            }
            return text;
        }
    }
}
