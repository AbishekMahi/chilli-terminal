using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// "Also with the lid closed": while an agent works, closing the lid does not put the computer to sleep. No request of a
// program can do that, only a setting of the system. So a second Chilli process ("--lid-guard") changes it and puts it back
// when the window says so, ends, crashes, or is silent for a minute. After a power cut the next start of Chilli puts it back.
//   Mac      pmset disablesleep, which needs an administrator once: LidSetup adds a rule for exactly these commands
//   Windows  the lid action of the active power plan; no administrator
interface ILidSetting
{
    // null = changed, "" = it was like this before and is not ours, else why not
    string Change();
    bool Restore();
}

static class LidGuard
{
    public const string Arg = "--lid-guard",
        RestoreArg = "--lid-restore"; // for the uninstaller: only puts the setting back
    public const int SilentMs = 60000;

    // Runs until the window stops writing. The answer in the first line: "ok" or "no"
    public static int Run(Stream orders, TextWriter say, ILidSetting lid, int silentMs = SilentMs, CancellationToken ended = default)
    {
        string why = lid.Change();
        if (why == null || why == "")
        {
            say.WriteLine("ok");
            say.Flush();
            var one = new byte[64];
            try
            {
                while (true)
                {
                    var read = orders.ReadAsync(one, 0, one.Length);
                    if (!read.Wait(silentMs, ended) || read.Result <= 0)
                        break;
                }
            }
            catch (Exception e) when (e is AggregateException || e is IOException || e is OperationCanceledException) { }
            return why == null && !lid.Restore() ? 1 : 0;
        }
        say.WriteLine("no");
        say.Flush();
        return 1;
    }

    public static int Start()
    {
        using var ended = new CancellationTokenSource();
        // logging out or shutting down ends this process too: put the setting back first
        using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => End(c, ended));
        using var hup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, c => End(c, ended));
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => End(c, ended));
        using var orders = Console.OpenStandardInput();
        using var say = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        return Run(orders, say, new LidSetting(Profile.LocalDir), SilentMs, ended.Token);
    }

    static void End(PosixSignalContext c, CancellationTokenSource ended)
    {
        c.Cancel = true;
        ended.Cancel();
    }

    public static int Restore()
    {
        return new LidSetting(Profile.LocalDir).Restore() ? 0 : 1;
    }
}

// The window's side of the guard
sealed class LidHold
{
    const int StartMs = 15000,
        EndMs = 20000; // two commands of the system, each with its own limit
    Process guard;

    public bool Held
    {
        get { return guard != null && !guard.HasExited; }
    }

    // Called again and again while it is on: that is the sign of life. Returns the real state
    public bool Set(bool on)
    {
        try
        {
            if (on && Held)
            {
                guard.StandardInput.Write("+");
                guard.StandardInput.Flush();
                return true;
            }
            if (on)
                return Start();
            End();
        }
        catch (Exception e) when (e is IOException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception)
        {
            End();
        }
        return false;
    }

    bool Start()
    {
        End();
        var start = new ProcessStartInfo(Environment.ProcessPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        start.ArgumentList.Add(LidGuard.Arg);
        guard = Process.Start(start);
        var said = guard.StandardOutput.ReadLineAsync();
        if (said.Wait(StartMs) && said.Result == "ok")
            return true;
        End();
        return false;
    }

    // closing its input is the order to put the setting back
    void End()
    {
        var g = guard;
        guard = null;
        if (g == null)
            return;
        try
        {
            g.StandardInput.Close();
            g.WaitForExit(EndMs);
        }
        catch (Exception e) when (e is IOException || e is InvalidOperationException) { }
        g.Dispose();
    }
}

// The setting of the system, with a note of what it was before. The note is written before the change.
sealed class LidSetting : ILidSetting
{
    readonly string note;

    public LidSetting(string folder)
    {
        note = Path.Combine(folder, "lid-before.json");
    }

    // A guard that was killed left its change behind
    public bool Left => File.Exists(note);

    void Write(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(note));
        SafeFile.WriteAtomic(note, text);
    }

    void Forget()
    {
        File.Delete(note);
        File.Delete(note + ".bak");
    }

#if MAC
    public string Change()
    {
        if (!Left)
        {
            bool? off = MacPower.SleepIsOff();
            if (off == null)
                return "read";
            if (off == true)
                return ""; // another program or the user did that
            Write("{}");
        }
        if (MacPower.Set(true))
            return null;
        Restore();
        return "refused";
    }

    public bool Restore()
    {
        if (!Left)
            return true;
        // also when the change itself failed: then there is nothing to put back. Unknown counts as not done
        if (!MacPower.Set(false) && MacPower.SleepIsOff() != false)
            return false;
        Forget();
        return true;
    }
#else
    public sealed class Before
    {
        public Guid Plan { get; set; }
        public uint Plugged { get; set; }
        public uint Battery { get; set; }
    }

    public string Change()
    {
        if (Left && !Restore())
            return "before";
        var now = LidPlan.Read();
        if (now == null)
            return "read";
        if (now.Plugged == LidPlan.Nothing && now.Battery == LidPlan.Nothing)
            return "";
        Write(JsonSerializer.Serialize(now));
        if (LidPlan.Write(now.Plan, LidPlan.Nothing, LidPlan.Nothing))
            return null;
        Restore();
        return "refused";
    }

    public bool Restore()
    {
        if (!Left)
            return true;
        Before was;
        try
        {
            was = JsonSerializer.Deserialize<Before>(File.ReadAllText(note));
        }
        catch (JsonException)
        {
            was = null;
        }
        if (was == null || was.Plugged > LidPlan.Highest || was.Battery > LidPlan.Highest)
        {
            // unreadable: "sleep" is what Windows does by default
            var now = LidPlan.Read();
            if (now == null)
                return false;
            was = new Before
            {
                Plan = now.Plan,
                Plugged = LidPlan.Sleep,
                Battery = LidPlan.Sleep,
            };
        }
        if (!LidPlan.Write(was.Plan, was.Plugged, was.Battery))
            return false;
        Forget();
        return true;
    }
#endif
}

#if MAC
static class MacPower
{
    // one for each user of this Mac
    static readonly string Rule = "/etc/sudoers.d/chilli-lid-" + MacNative.getuid();
    const string Pmset = "/usr/bin/pmset",
        Sudo = "/usr/bin/sudo";
    const int CommandMs = 8000,
        PasswordMs = 180000;

    public static bool Ready => File.Exists(Rule);

    public static bool Set(bool off)
    {
        return Run(Sudo, CommandMs, out _, "-n", Pmset, "-a", "disablesleep", off ? "1" : "0") == 0;
    }

    // null = unknown
    public static bool? SleepIsOff()
    {
        if (Run(Pmset, CommandMs, out string text, "-g") != 0 || text.Length == 0)
            return null;
        return System.Text.RegularExpressions.Regex.IsMatch(text, @"SleepDisabled\s+1");
    }

    // The user may run these three commands without a password and nothing else. The number of the user, not the name: a name
    // could hold signs that mean something there
    public static string RuleText(int uid)
    {
        return "#" + uid + " ALL=(root) NOPASSWD: " + Pmset + " -a disablesleep 1, " + Pmset + " -a disablesleep 0, /bin/rm -f " + Rule;
    }

    // sudo skips files with a dot in the name, so a wrong rule never counts
    public static string SetupScript(int uid)
    {
        string fresh = Rule + ".new";
        return "umask 337; /bin/mkdir -p -m 755 /etc/sudoers.d && /bin/rm -f "
            + fresh
            + " && /bin/echo '"
            + RuleText(uid)
            + "' > "
            + fresh
            + " && /usr/sbin/visudo -cqf "
            + fresh
            + " && /bin/mv -f "
            + fresh
            + " "
            + Rule;
    }

    // macOS itself asks for the password; Chilli never sees it
    public static bool Setup()
    {
        string ask =
            "do shell script \""
            + SetupScript(MacNative.getuid())
            + "\" with prompt \"Chilli wants to keep this Mac awake with the lid closed while an agent works.\" with administrator privileges";
        return Run("/usr/bin/osascript", PasswordMs, out _, "-e", ask) == 0 && Ready;
    }

    public static bool Remove()
    {
        return !Ready || Run(Sudo, CommandMs, out _, "-n", "/bin/rm", "-f", Rule) == 0;
    }

    static int Run(string program, int ms, out string text, params string[] args)
    {
        text = "";
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string a in args)
            start.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(start);
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(ms))
            {
                p.Kill();
                return -1;
            }
            text = output.Wait(1000) ? output.Result : "";
            return p.ExitCode;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
        {
            return -1;
        }
    }
}
#else
static class LidPlan
{
    public const uint Nothing = 0,
        Sleep = 1,
        Highest = 3;
    static Guid buttons = new Guid("4f971e89-eebd-4455-a8de-9e59040e7347"),
        lid = new Guid("5ca83367-6e45-459f-a27b-476b1d01c936");

    [DllImport("powrprof")]
    static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr plan);

    [DllImport("powrprof")]
    static extern uint PowerSetActiveScheme(IntPtr root, ref Guid plan);

    [DllImport("powrprof")]
    static extern uint PowerReadACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);

    [DllImport("powrprof")]
    static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);

    [DllImport("powrprof")]
    static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);

    [DllImport("powrprof")]
    static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);

    [DllImport("kernel32")]
    static extern IntPtr LocalFree(IntPtr memory);

    static Guid? Active()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr p) != 0 || p == IntPtr.Zero)
            return null;
        try
        {
            return Marshal.PtrToStructure<Guid>(p);
        }
        finally
        {
            LocalFree(p);
        }
    }

    public static LidSetting.Before Read()
    {
        if (!(Active() is Guid plan))
            return null;
        return
            PowerReadACValueIndex(IntPtr.Zero, ref plan, ref buttons, ref lid, out uint plugged) == 0
            && PowerReadDCValueIndex(IntPtr.Zero, ref plan, ref buttons, ref lid, out uint battery) == 0
            ? new LidSetting.Before
            {
                Plan = plan,
                Plugged = plugged,
                Battery = battery,
            }
            : null;
    }

    public static bool Write(Guid plan, uint plugged, uint battery)
    {
        bool done =
            PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref buttons, ref lid, plugged) == 0
            & PowerWriteDCValueIndex(IntPtr.Zero, ref plan, ref buttons, ref lid, battery) == 0;
        // Windows takes the new values when the plan is chosen again; a plan the user left meanwhile stays unchosen
        return done && (Active() != plan || PowerSetActiveScheme(IntPtr.Zero, ref plan) == 0);
    }
}
#endif
