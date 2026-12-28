using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using AppKit;
using Foundation;
using ObjCRuntime;

// Chilli Terminal for macOS, with the same command line as on Windows (app/Program.cs):
//   Chilli             the window
//   Chilli --daemon    the session host, started by the window, without a Dock icon
//   Chilli --cli ...   chilli-cli (Contents/Resources/bin/chilli-cli runs this)
static class Program
{
    const int HostTrimFirstMs = 15000,
        HostTrimEveryMs = 60000,
        HandOverMs = 3000;

    public static void Trim()
    {
        GC.Collect(1, GCCollectionMode.Optimized, false);
    }

    static readonly string[] AgentVariables =
    {
        "CLAUDECODE",
        "CLAUDE_PID",
        "CLAUDE_EFFORT",
        "CLAUDE_CODE_ENTRYPOINT",
        "CLAUDE_CODE_SESSION_ATTENDED",
        "CLAUDE_CODE_SESSION_ID",
        "CLAUDE_CODE_SSE_PORT",
        "CHILLI_SESSION_KEY",
        "TERM_SESSION_ID",
        "TERM_PROGRAM_VERSION",
    };
    static readonly string[] AgentVariableStarts = { "CLAUDE_CODE_CHILD", "CLAUDE_CODE_MESSAGING", "ITERM" };

    // Shells started here must look like top-level sessions, not like children of the agent Chilli was started from.
    static void CleanEnvironment()
    {
        foreach (string k in Environment.GetEnvironmentVariables().Keys.Cast<string>().ToList())
            if (AgentVariables.Contains(k) || AgentVariableStarts.Any(s => k.StartsWith(s, StringComparison.Ordinal)))
                Environment.SetEnvironmentVariable(k, null);
        Environment.SetEnvironmentVariable("COLORTERM", "truecolor");
        Environment.SetEnvironmentVariable("TERM_PROGRAM", "Chilli");
    }

    // One of its kind: a lock on a file, which macOS gives back when the program ends, however it ends. Null = there
    // is one already.
    static FileStream Only(string name)
    {
        string dir = Path.Combine(Profile.LocalDir, "run");
        Os.PrivateDir(dir);
        try
        {
            return new FileStream(Path.Combine(dir, name + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    // The folder chilli-cli was called in: relative paths and "keys run" mean that one
    static void CliFolder()
    {
        const string Var = "CHILLI_CLI_DIR";
        string dir = Environment.GetEnvironmentVariable(Var);
        Environment.SetEnvironmentVariable(Var, null);
        try
        {
            if (!string.IsNullOrEmpty(dir))
                Environment.CurrentDirectory = dir;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
    }

    static int Main(string[] args)
    {
        if (MachineAsk.Wanted(args))
            return MachineAsk.Run(args[0]);
        // the window trusts only this very program, so chilli-cli is a part of it
        if (args.Length > 0 && args[0] == "--cli")
        {
            CliFolder();
            return Cli.Main(args.Skip(1).ToArray());
        }
        if (Profile.Invalid)
            return 2;
        if (args.Length > 0 && args[0] == LidGuard.Arg)
            return LidGuard.Start();
        if (args.Length > 0 && args[0] == LidGuard.RestoreArg)
            return LidGuard.Restore();
        if (Profile.Name.Length > 0)
            Environment.SetEnvironmentVariable("CHILLI_STATUS_DIR", Path.Combine(Profile.LocalDir, "status"));
        MacShell.HookDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "shell"));
        if (Array.IndexOf(args, "--daemon") >= 0)
        {
            // first of all: a host copy serves only the window that started it, and only while that one is still there
            string own = MacNative.PathOf(Environment.ProcessId);
            if (own == null)
                return 2;
            if (MacHostCopy.InCopyFolder(own))
            {
                MacHostCopy.WindowExe = MacHostCopy.WindowFrom(args, own, MacNative.PathOf(MacNative.getppid()));
                if (MacHostCopy.WindowExe == null)
                    return 2;
            }
            var one = Only("host");
            if (one == null)
                return 0;
            CleanEnvironment();
            AppDomain.CurrentDomain.UnhandledException += (s, e) => CrashLog.Write("session host", e.ExceptionObject as Exception);
            ProgPath.LeaveStartFolder();
            var trim = new System.Threading.Timer(
                _ => GC.Collect(2, GCCollectionMode.Forced, true, true),
                null,
                HostTrimFirstMs,
                HostTrimEveryMs
            );
            new SessionDaemon().Run();
            GC.KeepAlive(trim);
            GC.KeepAlive(one);
            return 0;
        }
        var req = LaunchArgs.Parse(args.Where(a => !a.StartsWith("-psn_", StringComparison.Ordinal)).ToArray());
        if (!string.IsNullOrEmpty(req.shot))
            try
            {
                req.shot = Path.GetFullPath(req.shot);
            }
            catch { }
        ProgPath.LeaveStartFolder();
        var lck = Only("window");
        // the window is open already: give it the request
        if (lck == null)
        {
            req.raise = true;
            try
            {
                using (var c = new NamedPipeClientStream(".", Profile.OpenPipe, PipeDirection.Out))
                {
                    c.Connect(HandOverMs);
                    var b = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(req) + "\n");
                    c.Write(b, 0, b.Length);
                }
            }
            catch
            {
                return 1;
            }
            return 0;
        }
        CleanEnvironment();
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            MacLog.Write("stopped", e.ExceptionObject as Exception ?? new Exception("unknown"));
        CrashLog.WindowStarted();
        NSApplication.Init();
        var app = NSApplication.SharedApplication;
        app.Delegate = new AppDelegate(req);
        app.ActivationPolicy = AppDelegate.Hidden ? NSApplicationActivationPolicy.Prohibited : NSApplicationActivationPolicy.Regular;
        app.Run();
        GC.KeepAlive(lck);
        return 0;
    }
}

sealed class AppDelegate : NSApplicationDelegate
{
    internal static readonly bool Hidden = TestWindowRule.Hidden(
        Profile.Name,
        Profile.RoamingDir,
        Environment.GetEnvironmentVariable("CHILLI_TEST_VISIBLE"),
        Environment.GetEnvironmentVariable("CHILLI_TEST_HIDDEN")
    );
    readonly Req first;
    readonly List<Req> waiting = new List<Req>(); // handed over before the window was there
    FinderService service;
    readonly List<NSUrl> early = new List<NSUrl>(); // files and links that need a question, before the window was there
    MainForm f;
    bool asked;

    public AppDelegate(Req r)
    {
        first = r;
    }

    public override void WillTerminate(NSNotification n)
    {
        CrashLog.WindowEnded();
        MacUpdate.Finish(MainForm.TakeRelaunch() != null);
    }

    public override void WillFinishLaunching(NSNotification n)
    {
        NSWindow.AllowsAutomaticWindowTabbing = false;
        // a held key repeats instead of opening the accents, and macOS does not change what is typed
        foreach (
            var k in new[]
            {
                "ApplePressAndHoldEnabled",
                "WebContinuousSpellCheckingEnabled",
                "WebGrammarCheckingEnabled",
                "WebAutomaticSpellingCorrectionEnabled",
                "WebAutomaticQuoteSubstitutionEnabled",
                "WebAutomaticDashSubstitutionEnabled",
                "WebAutomaticTextReplacementEnabled",
                "NSAutomaticTextCompletionEnabled",
            }
        )
            NSUserDefaults.StandardUserDefaults.SetBool(false, k);
        NSApplication.SharedApplication.MainMenu = MacMenu.Make();
    }

    public override void DidFinishLaunching(NSNotification n)
    {
        f = MainForm.Current = new MainForm(first);
        f.Open();
        System.Threading.Tasks.Task.Run(() => MacUpdate.Tidy(MacHostCopy.BundleOf(MacNative.PathOf(Environment.ProcessId))));
        // "Open with Chilli" on folders in Finder (NSServices in Info.plist)
        NSApplication.SharedApplication.ServicesProvider = service = new FinderService(this);
        foreach (var r in waiting)
            f.TakeFromMac(r);
        waiting.Clear();
        foreach (var u in early)
            f.TakeHanded(u);
        early.Clear();
    }

    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication a)
    {
        return true;
    }

    public override bool ApplicationShouldHandleReopen(NSApplication a, bool visible)
    {
        f?.Activate();
        return false;
    }

    public override bool SupportsSecureRestorableState(NSApplication a)
    {
        return true;
    }

    public override NSApplicationTerminateReply ApplicationShouldTerminate(NSApplication a)
    {
        if (f == null || f.IsDisposed || asked)
            return NSApplicationTerminateReply.Now;
        if (!f.Quitting())
            return NSApplicationTerminateReply.Cancel;
        asked = true;
        // sessions stay in the session host
        return NSApplicationTerminateReply.Now;
    }

    // Folders and files dropped on the Dock icon or opened with Chilli: a folder starts a session there, a file opens
    // in the viewer. A file that a terminal would run, and an ssh link, are asked about first (MacDefault.cs).
    public override void OpenUrls(NSApplication a, NSUrl[] urls)
    {
        var plain = new List<string>();
        foreach (var u in urls)
            if (u.IsFileUrl && HandedFile.Look(u.Path) == null)
                plain.Add(u.Path);
            else if (f != null)
                f.TakeHanded(u);
            else if (early.Count < Questions.MaxWaiting)
                early.Add(u);
        Hand(LaunchArgs.Handed(plain, false));
        if (f == null && early.Count > 0)
            first.raise = true;
    }

    // Before the window is there, the first folder joins the start itself, so no other shell opens beside it.
    internal void Hand(List<Req> requests)
    {
        foreach (var r in requests)
            if (f != null)
                f.TakeFromMac(r);
            else if (r.cwd != null && first.cwd != null)
                waiting.Add(r);
            else
            {
                first.raise = true;
                first.cwd ??= r.cwd;
                first.files.AddRange(r.files);
            }
    }

    public override NSMenu ApplicationDockMenu(NSApplication a)
    {
        var m = new NSMenu();
        m.AddItem(MacMenu.Item("New Session", "newTab", ""));
        m.AddItem(MacMenu.Item("New Claude Session", "newClaudeTab", ""));
        return m;
    }
}

// The Finder service: macOS calls it with the selected folders, also right after it started Chilli for this.
sealed class FinderService : NSObject
{
    readonly AppDelegate app;

    public FinderService(AppDelegate a)
    {
        app = a;
    }

    [Export("openWithChilli:userData:error:")]
    public void OpenWithChilli(NSPasteboard board, NSString userData, IntPtr error)
    {
        var urls = board.ReadObjectsForClasses(
            new[] { new Class(typeof(NSUrl)) },
            NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), new NSString("NSPasteboardURLReadingFileURLsOnlyKey"))
        );
        if (urls != null)
            app.Hand(LaunchArgs.Handed(urls.OfType<NSUrl>().Select(u => u.FilePathUrl?.Path), true));
    }
}

static class MacMenu
{
    const NSEventModifierMask Cmd = NSEventModifierMask.CommandKeyMask,
        Shift = NSEventModifierMask.ShiftKeyMask,
        Alt = NSEventModifierMask.AlternateKeyMask,
        Ctrl = NSEventModifierMask.ControlKeyMask;

    // The page sees every key first and runs it; the menu shows the usual keys and is used with the mouse.
    public static NSMenuItem Item(string title, string action, string key, NSEventModifierMask mod = Cmd)
    {
        return new NSMenuItem(title, key, (s, e) => MainForm.Menu(action)) { KeyEquivalentModifierMask = mod };
    }

    static NSMenuItem Sys(string title, string sel, string key, NSEventModifierMask mod = Cmd)
    {
        return new NSMenuItem(title, new Selector(sel), key) { KeyEquivalentModifierMask = mod };
    }

    static NSMenu Sub(NSMenu bar, string title, params NSMenuItem[] items)
    {
        var m = new NSMenu(title);
        foreach (var i in items)
            m.AddItem(i ?? NSMenuItem.SeparatorItem);
        bar.AddItem(new NSMenuItem { Submenu = m, Title = title });
        return m;
    }

    public static NSMenu Make()
    {
        var bar = new NSMenu();
        var services = new NSMenu("Services");
        var app = NSApplication.SharedApplication;
        Sub(
            bar,
            "Chilli Terminal",
            Sys("About Chilli Terminal", "orderFrontStandardAboutPanel:", ""),
            null,
            Item("Settings…", "settings", ","),
            null,
            new NSMenuItem("Services") { Submenu = services },
            null,
            Sys("Hide Chilli Terminal", "hide:", "h"),
            Sys("Hide Others", "hideOtherApplications:", "h", Cmd | Alt),
            Sys("Show All", "unhideAllApplications:", ""),
            null,
            Item("Quit and End All Sessions", "quitAll", "q", Cmd | Alt),
            Sys("Quit Chilli Terminal", "terminate:", "q")
        );
        app.ServicesMenu = services;
        Sub(
            bar,
            "Shell",
            Item("New Session", "newTab", "t"),
            Item("New Claude Session", "newClaudeTab", "L", Cmd | Shift),
            null,
            Item("Split Right", "splitRight", "d"),
            Item("Split Down", "splitDown", "D", Cmd | Shift),
            null,
            Item("Close Session", "closeTab", "w")
        );
        Sub(
            bar,
            "Edit",
            Item("Copy", "copy", "c"),
            Item("Paste", "paste", "v"),
            Sys("Select All", "selectAll:", "a"),
            null,
            Item("Find…", "find", "f"),
            Item("Write a Longer Message", "richInput", "g"),
            Item("Speak a Message", "voice", "")
        );
        Sub(
            bar,
            "View",
            Item("Command Palette…", "palette", "P", Cmd | Shift),
            Item("Open File…", "quickOpen", "p"),
            null,
            Item("Sidebar", "toggleSidebar", "b"),
            Item("Explorer", "toggleExplorer", "E", Cmd | Shift),
            Item("Quick Notes", "notes", "N", Cmd | Shift),
            null,
            Item("Zoom In", "zoomIn", "="),
            Item("Zoom Out", "zoomOut", "-"),
            Item("Actual Size", "zoomReset", "0"),
            null,
            Item("Zen Mode", "zen", "\\"),
            Sys("Enter Full Screen", "toggleFullScreen:", "f", Cmd | Ctrl)
        );
        app.WindowsMenu = Sub(
            bar,
            "Window",
            Sys("Minimize", "performMiniaturize:", "m"),
            Sys("Zoom", "performZoom:", ""),
            null,
            Item("Next Session", "nextTab", "\t", Ctrl),
            Item("Previous Session", "prevTab", "\t", Ctrl | Shift),
            Item("Next That Needs You", "nextAsking", "J", Cmd | Shift),
            null,
            Sys("Bring All to Front", "arrangeInFront:", "")
        );
        app.HelpMenu = Sub(bar, "Help", Item("Chilli Help", "help", "?"));
        return bar;
    }
}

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
  "editor": "",
  "engine": { "renderer": "webgl" },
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
  "keys": {}
}
""";
}
