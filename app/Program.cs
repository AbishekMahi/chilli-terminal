using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;

// The start of Chilli.exe on Windows (Mac: app-mac/MacProgram.cs). One program file is both the window and, with --daemon, the
// session host. The other options are in LaunchArgs.cs.
static class Program
{
    const int TidyFirstMs = 15000,
        TidyEveryMs = 30000,
        HandOverMs = 3000,
        AnyProcess = -1;

    // Claude Code sets these for the programs it starts. A shell started here must not look like part of another session.
    static readonly string[] ParentSessionVars =
    {
        "CLAUDECODE",
        "CLAUDE_PID",
        "CLAUDE_CODE_CHILD_SESSION",
        "CLAUDE_CODE_CHILD_NOTES_DIR",
        "CLAUDE_CODE_ENTRYPOINT",
        "CLAUDE_CODE_MESSAGING_SOCKET",
        "CLAUDE_CODE_MESSAGING_TOKEN",
        "CLAUDE_CODE_SESSION_ATTENDED",
        "CLAUDE_CODE_SESSION_ID",
        "CHILLI_SESSION_KEY",
        "NO_COLOR",
        "FORCE_COLOR",
    };

    [DllImport("user32")]
    static extern bool AllowSetForegroundWindow(int pid);

    [DllImport("psapi")]
    static extern bool EmptyWorkingSet(IntPtr h);

    [DllImport("kernel32")]
    static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    // gives memory that is not used back to Windows; the pages come back when they are needed
    public static void Trim()
    {
        try
        {
            using (var me = Process.GetCurrentProcess())
                EmptyWorkingSet(me.Handle);
        }
        catch { }
    }

    static void CleanEnvironment()
    {
        foreach (string name in ParentSessionVars)
            Environment.SetEnvironmentVariable(name, null);
        Environment.SetEnvironmentVariable("COLORTERM", "truecolor");
        Environment.SetEnvironmentVariable("TERM_PROGRAM", "Chilli");
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (MachineAsk.Wanted(args)) // ssh starts Chilli to ask the user for a password
        {
            Environment.ExitCode = MachineAsk.Run(args[0]);
            return;
        }
        try
        {
            // Started by something that ignores Ctrl+C (a script, a scheduled task), every shell in here would ignore it too.
            SetConsoleCtrlHandler(IntPtr.Zero, false);
        }
        catch { }
        if (Profile.Invalid)
            return; // never fall back to the names of the normal install
        if (args.Length > 0 && args[0] == LidGuard.Arg)
        {
            Environment.ExitCode = LidGuard.Start();
            return;
        }
        if (args.Length > 0 && args[0] == LidGuard.RestoreArg)
        {
            Environment.ExitCode = LidGuard.Restore();
            return;
        }
        if (Profile.Name.Length > 0)
            Environment.SetEnvironmentVariable("CHILLI_STATUS_DIR", Path.Combine(Profile.LocalDir, "status"));
        if (Array.IndexOf(args, "--daemon") >= 0)
            RunHost();
        else
            RunWindow(LaunchArgs.Parse(args));
    }

    static void LogCrashes(string who)
    {
        AppDomain.CurrentDomain.UnhandledException += (s, e) => CrashLog.Write(who, e.ExceptionObject as Exception);
    }

    static void RunHost()
    {
        using (new Mutex(true, Profile.DaemonMutex, out bool first))
        {
            if (!first)
                return;
            CleanEnvironment();
            LogCrashes("session host");
            ProgPath.LeaveStartFolder();
            using (new System.Threading.Timer(Tidy, null, TidyFirstMs, TidyEveryMs))
                new SessionDaemon().Run();
        }
    }

    static long tidied = -1;

    // the host lives for days: after it did something, garbage is collected and unused memory goes back to Windows
    static void Tidy(object state)
    {
        long worked = SessionDaemon.Worked;
        if (worked == tidied)
            return;
        tidied = worked;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        Trim();
    }

    static void RunWindow(Req req)
    {
        if (!string.IsNullOrEmpty(req.shot))
            try
            {
                req.shot = Path.GetFullPath(req.shot);
            }
            catch { }
        ProgPath.LeaveStartFolder(); // every path of the command line is complete by now
        var mutex = new Mutex(true, Profile.WindowMutex, out bool first);
        if (!first)
        {
            HandOver(req);
            return;
        }
        CleanEnvironment();
        LogCrashes("window, ended");
        RunUi(req);
        string next = NextProgram();
        mutex.Dispose(); // the new window must not find this one
        if (next != null)
            try
            {
                using (Process.Start(new ProcessStartInfo(next) { UseShellExecute = false })) { }
            }
            catch { }
    }

    // a window is open already: it does what was asked, and comes to the front
    static void HandOver(Req req)
    {
        req.raise = true;
        AllowSetForegroundWindow(AnyProcess);
        try
        {
            using (var pipe = new NamedPipeClientStream(".", Profile.OpenPipe, PipeDirection.Out))
            {
                pipe.Connect(HandOverMs);
                pipe.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(req) + "\n"));
            }
        }
        catch { } // that window is just closing
    }

    // Methods of their own, never inlined: a session host that runs Main must not load WinForms.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static string NextProgram()
    {
        return MainForm.TakeRelaunch();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RunUi(Req req)
    {
        try
        {
            SetCurrentProcessExplicitAppUserModelID("Chilli.Terminal"); // one taskbar button for all versions
        }
        catch { }
        ApplicationConfiguration.Initialize();
        CrashLog.WindowStarted();
        Application.Run(new MainForm(req));
        CrashLog.WindowEnded();
    }
}

// config.json as it is made at the first start
static class DefaultConfig
{
    public const string Text = """
{
  "shell": "auto",
  "startDir": "~",
  "startPage": true,
  "theme": "coal",
  "font": { "family": "JetBrains Mono", "size": 14, "weight": 400, "lineHeight": 1.2 },
  "cursor": { "style": "block", "blink": true },
  "scrollback": 5000,
  "copyOnSelect": false,
  "textFrom": "bottom",
  "closeOnExit": true,
  "notifyOnIdle": true,
  "idleSeconds": 4,
  "editor": "notepad.exe",
  "engine": { "gpu": false, "renderer": "webgl" },
  "ui": { "sidebar": true, "explorer": true, "sidebarWidth": 250, "explorerWidth": 250 },
  "claude": { "command": "claude", "args": "" },
  "projects": [],
  "statusChips": [],
  "quickActions": [
    { "label": "/compact", "text": "/compact\r" },
    { "label": "/clear", "text": "/clear\r" },
    { "label": "/resume", "text": "/resume\r" },
    { "label": "/cost", "text": "/cost\r" },
    { "label": "Esc", "text": "\u001b" }
  ],
  "snippets": [
    { "name": "Review my changes", "text": "Review my uncommitted changes for bugs and risks.\r" },
    { "name": "Explain this repo", "text": "Explain how this repo is organised and where to start.\r" }
  ],
  "keys": {
    "newTab": "ctrl+shift+t",
    "newClaudeTab": "ctrl+shift+l",
    "closeTab": "ctrl+shift+w",
    "nextTab": "ctrl+tab",
    "prevTab": "ctrl+shift+tab",
    "palette": "ctrl+shift+p",
    "find": "ctrl+shift+f",
    "copy": "ctrl+shift+c",
    "paste": "ctrl+shift+v",
    "richInput": "ctrl+g",
    "toggleSidebar": "ctrl+b",
    "toggleExplorer": "ctrl+shift+e",
    "zoomIn": "ctrl+=",
    "zoomOut": "ctrl+-",
    "zoomReset": "ctrl+0",
    "settings": "ctrl+,",
    "nextAsking": "ctrl+shift+j"
  }
}
""";
}
