using System;
using System.Text;

// One terminal of the session host.
sealed class Session
{
    public int Id;
    public string Kind = "shell",
        Cwd = "",
        Name = "";
    public Pty Pty;
    public bool Alive = true;
    public int ExitCode;
    public bool Attached; // a window shows it, and gets its output

    // A new one for every session. The window ties what it knows (start folder, touched by the user) to it, so a session that
    // gets the number of an older one never inherits that.
    public readonly string Inst = Guid.NewGuid().ToString("N");
    public bool FromCli;

    // started by a launcher with --dangerously-skip-permissions / --add-dir: the window marks such a tab
    public bool Skip;
    public string[] Dirs;

    public int Cols = 120,
        Rows = 30;

    // held while output is stored and sent, and while the history is replayed: the window gets everything once and in order.
    // Taken before Lock, never while Lock is held.
    public readonly object Out = new object();
    public readonly object Lock = new object(); // guards the fields below
    public readonly SessionHistory History = new SessionHistory();
    public long OutTotal; // characters of output so far
    public DateTime LastOut = DateTime.UtcNow;

    // holds back what chilli-cli types while something else is being typed; the user's own typing never waits
    public readonly UiFence.SendGuard Guard = new UiFence.SendGuard(DateTime.UtcNow);

    public long OutTotalNow()
    {
        lock (Lock)
            return OutTotal;
    }

    public void AddOutput(ReadOnlySpan<byte> utf8, int chars, out bool attached)
    {
        lock (Lock)
        {
            History.Append(utf8, chars);
            OutTotal += chars;
            LastOut = DateTime.UtcNow;
            attached = Attached;
        }
    }

    public void WindowTyped(string text)
    {
        Guard.WindowInput(text, OutTotalNow, DateTime.UtcNow, () => Pty.Write(text));
    }
}
