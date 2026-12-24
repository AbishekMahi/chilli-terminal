// The small part of Windows Forms and WebView2 that the shared window code (../app) uses, on AppKit and WKWebView.
// The names are the Windows ones, so the shared files compile unchanged.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;

namespace System.Windows.Forms
{
    public enum FormWindowState
    {
        Normal,
        Minimized,
        Maximized,
    }

    public enum DialogResult
    {
        None,
        OK,
        Cancel,
        Yes,
        No,
    }

    public enum CloseReason
    {
        None,
        UserClosing,
        WindowsShutDown,
        TaskManagerClosing,
    }

    public sealed class FormClosingEventArgs : CancelEventArgs
    {
        public CloseReason CloseReason = CloseReason.UserClosing;
    }

    static class Application
    {
        public static string ExecutablePath => Environment.ProcessPath;
    }

    // Runs on the thread of the window, like the one of Windows.
    public sealed class Timer : IDisposable
    {
        NSTimer t;
        int ms = 100;
        public event EventHandler Tick;
        public object Tag;
        public int Interval
        {
            get { return ms; }
            set
            {
                ms = Math.Max(1, value);
                if (t != null)
                {
                    Stop();
                    Start();
                }
            }
        }
        public bool Enabled
        {
            get { return t != null; }
            set
            {
                if (value)
                    Start();
                else
                    Stop();
            }
        }

        public void Start()
        {
            if (t != null)
                return;
            t = NSTimer.CreateRepeatingTimer(ms / 1000.0, _ => Tick?.Invoke(this, EventArgs.Empty));
            NSRunLoop.Main.AddTimer(t, NSRunLoopMode.Common);
        }

        public void Stop()
        {
            t?.Invalidate();
            t = null;
        }

        public void Dispose()
        {
            Stop();
        }
    }

    public abstract class CommonDialog : IDisposable
    {
        // what RunModal answers after "Choose" or "Save"
        protected const int Chosen = 1;

        public abstract DialogResult ShowDialog(object owner);

        public void Dispose() { }
    }

    public sealed class FolderBrowserDialog : CommonDialog
    {
        public string Description,
            SelectedPath = "";
        public bool UseDescriptionForTitle,
            ShowNewFolderButton;

        public override DialogResult ShowDialog(object owner)
        {
            var p = NSOpenPanel.OpenPanel;
            p.CanChooseDirectories = true;
            p.CanChooseFiles = false;
            p.CanCreateDirectories = ShowNewFolderButton;
            p.Message = Description ?? "";
            p.Prompt = "Choose";
            if (SelectedPath.Length > 0)
                p.DirectoryUrl = NSUrl.CreateFileUrl(SelectedPath, true, null);
            if (p.RunModal() != Chosen || p.Url?.Path == null)
                return DialogResult.Cancel;
            SelectedPath = p.Url.Path;
            return DialogResult.OK;
        }
    }

    public sealed class OpenFileDialog : CommonDialog
    {
        public bool Multiselect,
            CheckFileExists;
        public string Title,
            InitialDirectory,
            Filter,
            FileName = "";
        public string[] FileNames = new string[0];

        public override DialogResult ShowDialog(object owner)
        {
            var p = NSOpenPanel.OpenPanel;
            p.CanChooseFiles = true;
            p.CanChooseDirectories = false;
            p.AllowsMultipleSelection = Multiselect;
            p.Message = Title ?? "";
            p.ShowsHiddenFiles = false;
            if (!string.IsNullOrEmpty(InitialDirectory))
                p.DirectoryUrl = NSUrl.CreateFileUrl(InitialDirectory, true, null);
            if (p.RunModal() != Chosen)
                return DialogResult.Cancel;
            FileNames = p.Urls.Select(u => u.Path).Where(x => x != null).ToArray();
            FileName = FileNames.FirstOrDefault() ?? "";
            return FileNames.Length > 0 ? DialogResult.OK : DialogResult.Cancel;
        }
    }

    public sealed class SaveFileDialog : CommonDialog
    {
        public string FileName = "",
            Title,
            Filter,
            InitialDirectory;
        public bool OverwritePrompt,
            AddExtension;

        public override DialogResult ShowDialog(object owner)
        {
            // macOS asks by itself before a file is replaced
            var p = NSSavePanel.SavePanel;
            p.NameFieldStringValue = FileName;
            p.Message = Title ?? "";
            p.CanCreateDirectories = true;
            p.ExtensionHidden = false;
            if (!string.IsNullOrEmpty(InitialDirectory))
                p.DirectoryUrl = NSUrl.CreateFileUrl(InitialDirectory, true, null);
            if (p.RunModal() != Chosen || p.Url?.Path == null)
                return DialogResult.Cancel;
            FileName = p.Url.Path;
            return DialogResult.OK;
        }
    }

    static class Clipboard
    {
        public static void SetText(string s)
        {
            var b = NSPasteboard.GeneralPasteboard;
            b.ClearContents();
            b.SetStringForType(s ?? "", NSPasteboardType.String.GetConstant());
        }

        public static string GetText()
        {
            return NSPasteboard.GeneralPasteboard.GetStringForType(NSPasteboardType.String.GetConstant()) ?? "";
        }
    }

    // One window.
    public class Form : NSObject, INSWindowDelegate
    {
        protected NSWindow win;
        bool closed;
        public event EventHandler Load,
            Activated,
            Deactivate,
            Resize;
        public event EventHandler<FormClosingEventArgs> FormClosing;
        public string Text
        {
            get { return win.Title; }
            set { win.Title = value ?? ""; }
        }
        public bool IsDisposed => closed;
        public System.Drawing.Size ClientSize
        {
            get
            {
                var f = win.ContentView.Frame;
                return new System.Drawing.Size((int)f.Width, (int)f.Height);
            }
        }
        System.Drawing.Color back;
        public System.Drawing.Color BackColor
        {
            get { return back; }
            set
            {
                back = value;
                win.BackgroundColor = NSColor.FromSrgb(value.R / 255f, value.G / 255f, value.B / 255f, 1);
            }
        }
        public bool TopMost
        {
            get { return win.Level == NSWindowLevel.Floating; }
            set { win.Level = value ? NSWindowLevel.Floating : NSWindowLevel.Normal; }
        }
        public static object ActiveForm => NSApplication.SharedApplication.Active ? NSApplication.SharedApplication.KeyWindow : null;
        public FormWindowState WindowState
        {
            get
            {
                return win.IsMiniaturized ? FormWindowState.Minimized
                    : win.IsZoomed ? FormWindowState.Maximized
                    : FormWindowState.Normal;
            }
            set
            {
                var now = WindowState;
                if (now == value)
                    return;
                if (value == FormWindowState.Minimized)
                {
                    win.Miniaturize(null);
                    return;
                }
                if (now == FormWindowState.Minimized)
                {
                    win.Deminiaturize(null);
                    return;
                }
                win.Zoom(null);
            }
        }

        public void Activate()
        {
            NSApplication.SharedApplication.Activate();
            win.MakeKeyAndOrderFront(null);
        }

        public void Show()
        {
            win.OrderFront(null);
        }

        public void Close()
        {
            win.PerformClose(null);
        }

        public bool InvokeRequired => !NSThread.IsMain;

        public IAsyncResult BeginInvoke(Delegate d, params object[] a)
        {
            if (closed)
                throw new ObjectDisposedException("window");
            var done = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                try
                {
                    d.DynamicInvoke(a);
                }
                catch (Exception e)
                {
                    MacLog.Write("window call", e.InnerException ?? e);
                }
                finally
                {
                    done.TrySetResult(null);
                }
            });
            return done.Task;
        }

        public object Invoke(Delegate d, params object[] a)
        {
            if (NSThread.IsMain)
                return d.DynamicInvoke(a);
            object r = null;
            CoreFoundation.DispatchQueue.MainQueue.DispatchSync(() =>
            {
                try
                {
                    r = d.DynamicInvoke(a);
                }
                catch (Exception e)
                {
                    MacLog.Write("window call", e.InnerException ?? e);
                }
            });
            return r;
        }

        public void RaiseLoad()
        {
            Load?.Invoke(this, EventArgs.Empty);
        }

        public bool AskClose(CloseReason why)
        {
            if (closed)
                return true;
            var e = new FormClosingEventArgs { CloseReason = why };
            FormClosing?.Invoke(this, e);
            return !e.Cancel;
        }

        [Export("windowShouldClose:")]
        public bool WindowShouldClose(NSObject s)
        {
            return AskClose(CloseReason.UserClosing);
        }

        [Export("windowWillClose:")]
        public virtual void WindowWillClose(NSNotification n)
        {
            closed = true;
        }

        [Export("windowDidBecomeKey:")]
        public void WindowDidBecomeKey(NSNotification n)
        {
            Activated?.Invoke(this, EventArgs.Empty);
        }

        [Export("windowDidResignKey:")]
        public void WindowDidResignKey(NSNotification n)
        {
            Deactivate?.Invoke(this, EventArgs.Empty);
        }

        [Export("windowDidResize:")]
        public void WindowDidResize(NSNotification n)
        {
            Resize?.Invoke(this, EventArgs.Empty);
        }

        [Export("windowDidMiniaturize:")]
        public void WindowDidMiniaturize(NSNotification n)
        {
            Resize?.Invoke(this, EventArgs.Empty);
        }

        [Export("windowWillEnterFullScreen:")]
        public void WindowWillEnterFullScreen(NSNotification n)
        {
            FullScreenBar(true);
        }

        [Export("windowDidFailToEnterFullScreen:")]
        public void WindowDidFailToEnterFullScreen(NSWindow w)
        {
            FullScreenBar(false);
            FullScreen(false);
        }

        [Export("windowDidExitFullScreen:")]
        public void WindowDidExitFullScreen(NSNotification n)
        {
            FullScreenBar(false);
        }

        protected virtual void FullScreenBar(bool on) { }

        [Export("windowDidEnterFullScreen:")]
        public void WindowDidEnterFullScreen(NSNotification n)
        {
            FullScreen(true);
        }

        [Export("windowWillExitFullScreen:")]
        public void WindowWillExitFullScreen(NSNotification n)
        {
            FullScreen(false);
        }

        protected virtual void FullScreen(bool on) { }
    }
}

namespace Microsoft.Web.WebView2.WinForms { }

namespace Microsoft.Web.WebView2.Core
{
    // A dropped file: the real path comes from macOS, never from the page.
    public sealed class CoreWebView2File
    {
        public string Path { get; set; }
    }

    public sealed class CoreWebView2WebMessageReceivedEventArgs : EventArgs
    {
        public string Source { get; set; }
        public string Text;
        public IReadOnlyList<object> AdditionalObjects { get; set; }

        public string TryGetWebMessageAsString()
        {
            return Text;
        }
    }

    public enum CoreWebView2CapturePreviewImageFormat
    {
        Png,
    }

    public sealed class CoreWebView2
    {
        public Action<string> Send;
        public Func<string, Task<string>> Script;
        public Func<Task<byte[]>> Picture;

        public Task<string> ExecuteScriptAsync(string js)
        {
            return Script(js);
        }

        public async Task CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat f, Stream to)
        {
            var b = await Picture();
            to.Write(b, 0, b.Length);
        }

        public void PostWebMessageAsString(string s)
        {
            Send(s);
        }
    }
}

// Unexpected errors of the window, without anything from a session, in logs/mac-errors.log.
static class MacLog
{
    const long MaxLog = 256 * 1024;
    static readonly object gate = new object();

    public static void Write(string where, Exception e)
    {
        try
        {
            lock (gate)
            {
                string d = Path.Combine(Profile.LocalDir, "logs"),
                    f = Path.Combine(d, "mac-errors.log");
                Directory.CreateDirectory(d);
                var fi = new FileInfo(f);
                if (fi.Exists && fi.Length > MaxLog)
                    File.Move(f, f + ".1", true);
                File.AppendAllText(
                    f,
                    DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")
                        + " "
                        + where
                        + ": "
                        + e.GetType().Name
                        + " "
                        + e.Message
                        + "\n"
                        + (e.StackTrace ?? "").Split('\n').FirstOrDefault()
                        + "\n"
                );
            }
        }
        catch { }
    }
}
