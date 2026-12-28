using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using AppKit;
using Foundation;

// Chilli as the default terminal of this Mac, and what macOS then hands over. Nothing is run or connected, and no default
// is changed, without a yes in a window of macOS itself, which neither the page nor an agent can click. Rules: MacHanded.cs.
partial class MainForm
{
    const int MaxHandedRuns = 8;
    const long EscapeKey = 53;
    readonly Questions questions = new Questions();
    readonly System.Collections.Generic.Dictionary<string, Func<int, string>> handedRuns = new(); // token -> command, used once
    Question asked; // the one on the screen
    DefaultTerminal defaults;
    bool changingDefault;

    // a file that a terminal would run, or a link with an address scheme
    internal void TakeHanded(NSUrl url)
    {
        if (url.IsFileUrl)
        {
            var file = HandedFile.Look(url.Path);
            if (file != null)
                AskFile(file);
            return;
        }
        var ssh = SshLink.Parse(url.AbsoluteString);
        if (ssh == null)
        {
            Refused("A link was not opened. Chilli takes only ssh://user@computer:port, with no password, path or options.");
            return;
        }
        Ask(
            new Question(
                "ssh " + ssh,
                "Connect to another computer?",
                "An app or a web page asks Chilli to connect with ssh.\n\n"
                    + (ssh.User == null ? "" : "User: " + ssh.User + "\n")
                    + "Computer: "
                    + ssh.Host
                    + (ssh.Port == 0 ? "" : "\nPort: " + ssh.Port)
                    + "\n\nConnect only if you know this computer.",
                "Connect",
                () => RunHanded(_ => MacShell.Direct("/usr/bin/ssh", ssh.Arguments()), ssh.Host, Home)
            )
        );
    }

    void AskFile(HandedFile file)
    {
        string key = "file " + file.Path;
        if (file.Kind == HandedKind.Downloaded)
            Ask(
                new Question(
                    key,
                    "This file came from the internet",
                    file.Path
                        + "\n\nChilli does not run downloaded files, so that the check of macOS is not skipped. Read it first. If you trust it, run it yourself in a session.",
                    "Show in Finder",
                    () => ShowFile(file.Path)
                )
            );
        else if (file.Kind == HandedKind.NotMarked)
            Ask(
                new Question(
                    key,
                    "This file cannot be run",
                    file.Path + "\n\nIt is not marked as a program. To allow that, run chmod +x on it.",
                    "Show in Finder",
                    () => ShowFile(file.Path)
                )
            );
        else
            Ask(
                new Question(
                    key,
                    "Run this file?",
                    file.Path + "\n\nIt runs with your rights, in a new session in its folder. Run it only if you know what it does.",
                    "Run",
                    () =>
                    {
                        if (HandedFile.Look(file.Given) != file)
                        {
                            PostToast("Not run: the file changed while Chilli was asking.");
                            return;
                        }
                        RunHanded(
                            id => MacShell.Command(ResolveShell(), Os.ShQuote(file.Path), SessionVars(id)),
                            Path.GetFileName(file.Path),
                            Path.GetDirectoryName(file.Path)
                        );
                    }
                )
            );
    }

    // The page opens the session and asks for it with this token; the command itself stays here, and works once.
    void RunHanded(Func<int, string> command, string name, string folder)
    {
        if (handedRuns.Count >= MaxHandedRuns)
            handedRuns.Clear();
        string token = Guid.NewGuid().ToString("N");
        handedRuns[token] = command;
        PostNow(
            new
            {
                t = "newTab",
                kind = "shell",
                cwd = folder,
                name = TextClean.Clean(name, 80),
                args = "",
                handed = token,
            }
        );
    }

    partial void HandedCommand(JsonElement r, int id, ref string command)
    {
        if (handedRuns.Remove(Str(r, "handed"), out var run))
            command = run(id);
    }

    // a page that sends links without end must not fill the window with messages either
    void Refused(string text)
    {
        if (questions.MayWarn(Environment.TickCount64))
            PostToast(text);
    }

    void Ask(Question question)
    {
        if (!questions.Add(question, Environment.TickCount64))
        {
            Refused("Too many requests to run or connect: the newest one was ignored.");
            return;
        }
        NextQuestion();
    }

    partial void SessionsRestored()
    {
        NextQuestion();
    }

    void NextQuestion()
    {
        if (asked != null || !restored || questions.First == null)
            return;
        asked = questions.First;
        if (TestHidden)
            return; // a test reads it and answers (MacTest.cs); without one it stays unanswered, which runs nothing
        Reveal();
        var alert = new NSAlert
        {
            MessageText = asked.Title,
            InformativeText = asked.Text,
            AlertStyle = NSAlertStyle.Warning,
        };
        // the first button is the one that Return presses
        var cancel = alert.AddButton("Cancel");
        alert.AddButton(asked.Yes);
        var escape = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, e =>
        {
            if (e.Window != alert.Window || e.KeyCode != EscapeKey)
                return e;
            cancel.PerformClick(null);
            return null;
        });
        alert.BeginSheet(win, answer =>
        {
            NSEvent.RemoveMonitor(escape);
            alert.Dispose();
            Reply((long)answer == (long)NSAlertButtonReturn.Second);
        });
    }

    void Reply(bool yes)
    {
        var question = asked;
        if (question == null)
            return;
        asked = null;
        questions.Done();
        if (yes)
            question.Go();
        // later: the sheet of this one is still closing
        BeginInvoke(new Action(NextQuestion));
    }

    // ---------------- Settings > System > Default terminal ----------------
    // Only the installed app with its own data: a copy under another profile would not be the one that macOS starts.
    DefaultTerminal Defaults()
    {
        if (defaults != null)
            return defaults;
        IDefaultApps apps;
#if TESTDRIVE
        apps = new TestDefaultApps();
#else
        if (Profile.Name.Length > 0 || TestHidden)
            return null;
        apps = new MacDefaultApps();
#endif
        return defaults = new DefaultTerminal(
            apps,
            NSBundle.MainBundle.BundleIdentifier,
            Path.Combine(Profile.RoamingDir, "default-terminal.json")
        );
    }

    partial void OnDefaultTerminal(JsonElement r)
    {
        if (!uiMsgFromApp)
            return;
        var d = Defaults();
        string what = Str(r, "do");
        if (d == null || what is not ("make" or "back"))
        {
            PostDefault(null);
            return;
        }
        bool make = what == "make";
        Ask(
            new Question(
                "default " + what,
                make ? "Make Chilli the default terminal?" : "Stop using Chilli as the default terminal?",
                make
                    ? "Script files (.command, .tool), programs without a file ending and ssh links then open in Chilli. It asks before it runs or connects."
                    : "They open again in the app that had them before (" + d.BackName() + ").",
                make ? "Make default" : "Go back",
                () => ChangeDefault(make),
                OwnClick: true
            )
        );
    }

    async void ChangeDefault(bool make)
    {
        if (changingDefault)
            return;
        changingDefault = true;
        string error;
        try
        {
            // macOS may ask the user itself before it answers
            error = make ? await Defaults().Make() : await Defaults().Back();
        }
        catch (Exception e)
        {
            MacLog.Write("default terminal", e);
            error = e.Message;
        }
        changingDefault = false;
        PostDefault(error);
    }

    void PostDefault(string error)
    {
        var d = Defaults();
        PostLater(
            new
            {
                t = "defTerm",
                state = d?.State() ?? "unavailable",
                before = d?.BackName(),
                error = error == null ? null : TextClean.Clean(error, 200),
            }
        );
    }
}

#if !TESTDRIVE
// NSWorkspace, macOS 12 and later: URLForApplicationToOpenContentType, URLForApplicationToOpenURL,
// setDefaultApplicationAtURL:toOpenContentType: and setDefaultApplicationAtURL:toOpenURLsWithScheme:
sealed class MacDefaultApps : IDefaultApps
{
    public string Get(string what)
    {
        NSUrl app;
        if (what == DefaultTerminal.Ssh)
        {
            using (var url = new NSUrl("ssh://example.invalid"))
                app = NSWorkspace.SharedWorkspace.UrlForApplication(url);
        }
        else
            app = NSWorkspace.SharedWorkspace.GetUrlForApplicationToOpenContentType(Type(what));
        return app == null ? null : NSBundle.FromUrl(app)?.BundleIdentifier;
    }

    public async Task<string> Set(string what, string app)
    {
        var url = NSWorkspace.SharedWorkspace.UrlForApplication(app);
        if (url == null)
            return "The app " + app + " is not on this Mac any more.";
        try
        {
            if (what == DefaultTerminal.Ssh)
                await NSWorkspace.SharedWorkspace.SetDefaultApplicationToOpenUrlsAsync(url, "ssh");
            else
                await NSWorkspace.SharedWorkspace.SetDefaultApplicationToOpenContentTypeAsync(url, Type(what));
            return null;
        }
        catch (NSErrorException e)
        {
            return e.Error.LocalizedDescription;
        }
    }

    public string Name(string app)
    {
        var url = NSWorkspace.SharedWorkspace.UrlForApplication(app);
        return url == null ? app : Path.GetFileNameWithoutExtension(url.Path);
    }

    static UniformTypeIdentifiers.UTType Type(string id) => UniformTypeIdentifiers.UTType.CreateFromIdentifier(id);
}
#endif
