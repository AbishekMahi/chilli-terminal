#if TESTDRIVE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;

// For tests only: a hidden test window (app/TestWindowRule.cs) takes page scripts from the folder CHILLI_TEST_DRIVE,
// <n>.js in and <n>.json out. The normal app never looks at the variable.
partial class MainForm
{
    System.Windows.Forms.Timer drive;

    void DriveStart()
    {
        string dir = TestHidden ? Environment.GetEnvironmentVariable("CHILLI_TEST_DRIVE") : null;
        if (string.IsNullOrEmpty(dir))
            return;
        // at launch it is too early: macOS ignores the first call
        BeginInvoke(new Action(() => win.OrderFrontRegardless()));
        drive = new System.Windows.Forms.Timer { Interval = 40 };
        drive.Tick += async (s, e) =>
        {
            foreach (var f in Directory.GetFiles(dir, "*.js"))
            {
                string js = File.ReadAllText(f),
                    o = Path.ChangeExtension(f, ".json"),
                    r;
                File.Delete(f);
                try
                {
                    if (js.StartsWith("SHOT "))
                    {
                        File.WriteAllBytes(js.Substring(5).Trim(), await Picture());
                        r = "true";
                    }
                    else if (js.StartsWith("SIZE "))
                    {
                        var p = js.Substring(5).Trim().Split('x');
                        win.SetContentSize(new CGSize(int.Parse(p[0]), int.Parse(p[1])));
                        r = "true";
                    }
                    // real events, as macOS would deliver them: CLICK x y [right], KEY <key code> <letters>
                    // [cmd,shift,ctrl,alt]
                    else if (js.StartsWith("CLICK "))
                    {
                        var p = js.Split(' ');
                        double x = double.Parse(p[1], CultureInfo.InvariantCulture),
                            y = double.Parse(p[2], CultureInfo.InvariantCulture);
                        bool right = p.Length > 3;
                        var at = web.ConvertPointToView(new CGPoint(x, web.IsFlipped ? y : web.Bounds.Height - y), null);
                        NSEvent M(NSEventType t) =>
                            NSEvent.MouseEvent(t, at, 0, NSProcessInfo.ProcessInfo.SystemUptime, win.WindowNumber, null, 0, 1, 1);
                        web.MouseMoved(M(NSEventType.MouseMoved));
                        await Task.Delay(30);
                        if (right)
                        {
                            web.RightMouseDown(M(NSEventType.RightMouseDown));
                            web.RightMouseUp(M(NSEventType.RightMouseUp));
                        }
                        else
                        {
                            web.MouseDown(M(NSEventType.LeftMouseDown));
                            web.MouseUp(M(NSEventType.LeftMouseUp));
                        }
                        r = "true";
                    }
                    else if (js.StartsWith("KEY "))
                    {
                        var p = js.Split(' ');
                        string ch = Regex.Unescape(p[2]),
                            m = p.Length > 3 ? p[3] : "";
                        NSEventModifierMask held = 0;
                        if (m.Contains("cmd"))
                            held |= NSEventModifierMask.CommandKeyMask;
                        if (m.Contains("shift"))
                            held |= NSEventModifierMask.ShiftKeyMask;
                        if (m.Contains("ctrl"))
                            held |= NSEventModifierMask.ControlKeyMask;
                        if (m.Contains("alt"))
                            held |= NSEventModifierMask.AlternateKeyMask;
                        NSEvent K(NSEventType t) =>
                            NSEvent.KeyEvent(
                                t,
                                CGPoint.Empty,
                                held,
                                NSProcessInfo.ProcessInfo.SystemUptime,
                                win.WindowNumber,
                                null,
                                ch,
                                ch,
                                false,
                                ushort.Parse(p[1])
                            );
                        win.MakeFirstResponder(web);
                        var d = K(NSEventType.KeyDown);
                        string by = "page";
                        // the order of macOS: the views, the menu bar, then the key itself
                        if (held.HasFlag(NSEventModifierMask.CommandKeyMask) || held.HasFlag(NSEventModifierMask.ControlKeyMask))
                        {
                            if (win.PerformKeyEquivalent(d))
                                by = "view";
                            else if (NSApplication.SharedApplication.MainMenu.PerformKeyEquivalent(d))
                                by = "menu";
                        }
                        if (by == "page")
                        {
                            web.KeyDown(d);
                            web.KeyUp(K(NSEventType.KeyUp));
                        }
                        r = JsonSerializer.Serialize(by);
                    }
                    else if (js.StartsWith("INFO"))
                        r = JsonSerializer.Serialize(
                            new
                            {
                                win.IsVisible,
                                win.IsOnActiveSpace,
                                occ = win.OcclusionState.ToString(),
                                screen = win.Screen != null,
                                frame = win.Frame.ToString(),
                                level = (long)win.Level,
                                det = MacNative.Ask(web.Handle, "_windowOcclusionDetectionEnabled"),
                            }
                        );
                    // as macOS hands over a file or a link; the question that is open; and its answer
                    else if (js.StartsWith("OPEN "))
                    {
                        using (var u = new NSUrl(js.Substring(5).Trim()))
                            NSApplication.SharedApplication.Delegate.OpenUrls(NSApplication.SharedApplication, new[] { u });
                        r = "true";
                    }
                    else if (js.StartsWith("ASKED"))
                        r = JsonSerializer.Serialize(
                            asked == null
                                ? null
                                : new
                                {
                                    title = asked.Title,
                                    text = asked.Text,
                                    yes = asked.Yes,
                                }
                        );
                    else if (js.StartsWith("REPLY "))
                    {
                        Reply(js.Substring(6).Trim() == "yes");
                        r = "true";
                    }
                    // as a click on the item in the menu bar
                    else if (js.StartsWith("MENU "))
                    {
                        Menu(js.Substring(5).Trim());
                        r = "true";
                    }
                    // the page's process, to end it as a crash would
                    else if (js.StartsWith("WEBPID"))
                        r = JsonSerializer.Serialize(WebProcs().Select(p => p.Key).FirstOrDefault());
                    // THROW timer|call|async: an error that nothing catches, on the window thread
                    else if (js.StartsWith("THROW "))
                    {
                        Fail(js.Substring(6).Trim());
                        r = "true";
                    }
                    else if (js.StartsWith("ALPHA "))
                    {
                        win.AlphaValue = float.Parse(js.Substring(6), CultureInfo.InvariantCulture);
                        r = "true";
                    }
                    else if (js.StartsWith("LEVEL "))
                    {
                        win.Level = (NSWindowLevel)long.Parse(js.Substring(6));
                        win.OrderBack(null);
                        r = "true";
                    }
                    else if (js.StartsWith("CLOSE"))
                    {
                        File.WriteAllText(o, "true");
                        win.PerformClose(null);
                        return;
                    }
                    else
                        r = (
                            await web.EvaluateJavaScriptAsync(
                                "(()=>{try{return JSON.stringify(("
                                    + js
                                    + "\n)??null)}catch(e){return JSON.stringify({error:String(e)})}})()"
                            )
                        )?.ToString() ?? "null";
                }
                catch (Exception ex)
                {
                    r = JsonSerializer.Serialize(new { error = ex.Message });
                }
                File.WriteAllText(o + ".tmp", r);
                File.Move(o + ".tmp", o, true);
            }
        };
        drive.Start();
    }

    void Fail(string how)
    {
        void Now() => throw new InvalidOperationException("test");
        if (how == "call")
            BeginInvoke(new Action(Now));
        else if (how == "async")
            BeginInvoke(
                new Action(async () =>
                {
                    await Task.Delay(1);
                    Now();
                })
            );
        else
        {
            var once = new System.Windows.Forms.Timer { Interval = 1 };
            once.Tick += (s, e) =>
            {
                once.Dispose();
                Now();
            };
            once.Start();
        }
    }
}

// For tests only: a stand-in for the default apps of macOS, in a file of the test profile. A test build has no other one,
// so it can never change which app opens what on this Mac.
sealed class TestDefaultApps : IDefaultApps
{
    readonly string file = Path.Combine(Profile.RoamingDir, "test-default-apps.json");

    System.Collections.Generic.Dictionary<string, string> All() =>
        File.Exists(file)
            ? JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, string>>(File.ReadAllText(file))
            : new System.Collections.Generic.Dictionary<string, string>();

    public string Get(string what) => All().GetValueOrDefault(what) ?? DefaultTerminal.Terminal;

    public Task<string> Set(string what, string app)
    {
        var all = All();
        all[what] = app;
        File.WriteAllText(file, JsonSerializer.Serialize(all));
        return Task.FromResult<string>(null);
    }

    public string Name(string app) => app == DefaultTerminal.Terminal ? "Terminal" : app;
}

// For tests only: with CHILLI_TEST_UPDATES=<folder> and a test profile, the releases come from that folder instead of GitHub:
// releases.json for the list, v<version>/<name> for each file. Everything after the download is the same.
sealed class MacTestFeed : System.Net.Http.HttpMessageHandler
{
    readonly string dir;

    MacTestFeed(string dir)
    {
        this.dir = dir;
    }

    public static MacTestFeed Handler()
    {
        string dir = Profile.Name.Length > 0 ? Environment.GetEnvironmentVariable("CHILLI_TEST_UPDATES") : null;
        return string.IsNullOrEmpty(dir) ? null : new MacTestFeed(dir);
    }

    protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(
        System.Net.Http.HttpRequestMessage request,
        System.Threading.CancellationToken ct
    )
    {
        var parts = request.RequestUri.AbsolutePath.Split('/');
        string file =
            request.RequestUri.AbsoluteUri == UpdateCore.ListUrl
                ? Path.Combine(dir, "releases.json")
                : Path.Combine(dir, parts[^2], parts[^1]);
        var answer = new System.Net.Http.HttpResponseMessage(
            File.Exists(file) ? System.Net.HttpStatusCode.OK : System.Net.HttpStatusCode.NotFound
        );
        if (File.Exists(file))
            answer.Content = new System.Net.Http.StreamContent(File.OpenRead(file));
        return Task.FromResult(answer);
    }
}
#endif
