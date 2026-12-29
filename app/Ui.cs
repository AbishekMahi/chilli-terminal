using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
#if !MAC
using Microsoft.Web.WebView2.WinForms;
#endif

// The window: one web view that draws everything (title bar, panels, terminals). Sessions live in the session host (Daemon.cs);
// the window only attaches to them. This file has the start, the end and the small helpers; the other parts of the class are in
// the Ui*.cs and *Host.cs files, and in app-mac/UiMac.cs for the Mac.
partial class MainForm : Form
{
    const int TrimEveryMs = 30000;
    static readonly string CfgDir = Profile.RoamingDir;

#if !MAC
    readonly WebView2 wv = new WebView2();
#endif
    readonly string webDir;
    readonly string exePath = Application.ExecutablePath;
    readonly System.Threading.Tasks.Task<DaemonClient> connectTask;
    DaemonClient client; // null while there is no connection to the session host
    CoreWebView2 core; // null until the page can be talked to
    readonly List<Req> pending = new List<Req>(); // requests that wait until the saved tabs are back
    bool ready, // the page is loaded
        restored; // the saved tabs are back
    volatile bool closing;
    int dirtyN; // files with unsaved edits, as the page reports them
    bool quitOk; // the user agreed to lose them

    public MainForm(Req first)
    {
#if !MAC
        webDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "web"));
#else
        MakeWindow();
        webDir = Path.Combine(ResourceDir, "web");
#endif
        connectTask = System.Threading.Tasks.Task.Run(() => DaemonClient.ConnectOrStart(exePath)); // while the web view starts
#if !MAC
        Text = "Chilli";
        Size = new Size(1280, 800);
        StartPosition = FormStartPosition.CenterScreen;
        try
        {
            Icon = Icon.ExtractAssociatedIcon(exePath); // for the tray; the window's own icons come from WindowIcon.cs
        }
        catch { }
        BackColor = Color.FromArgb(10, 10, 10);
        SetTitleBarDark(true, false);
        Padding = new Padding(EdgePx); // the strip where the mouse can resize the window
        wv.Dock = DockStyle.Fill;
        wv.DefaultBackgroundColor = BackColor;
        Controls.Add(wv);
#endif
        LoadConfig();
        LoadSids();
        LoadTabAgents();
        RestoreWindow();
        PlaceTestWindow();
        pending.Add(first);
        flushTimer = new System.Threading.Timer(_ => OnUi(Flush), null, Timeout.Infinite, Timeout.Infinite);
        StartPipeServer();
        UiAgentStart();
        Load += async (s, e) => await InitAsync();
        FormClosing += BeforeClose;
        Deactivate += (s, e) => Idle(true);
        Activated += (s, e) => Idle(false);
        Resize += (s, e) =>
        {
            if (WindowState == FormWindowState.Minimized)
                Idle(true);
#if !MAC
            TellAway();
#endif
        };
        var trim = new System.Windows.Forms.Timer { Interval = TrimEveryMs };
        trim.Tick += (s, e) =>
        {
            GiveBack();
            if (ActiveForm == null)
                Program.Trim();
        };
        trim.Start();
    }

    void BeforeClose(object sender, FormClosingEventArgs e)
    {
        // unsaved edits: the page asks first (Alt+F4, taskbar, tray), but nothing holds up a shutdown of the computer
        bool forced = e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing;
        bool asks = LosesWork && !quitOk && core != null && !forced;
#if MAC
        UpdateCloseAsked(asks);
#endif
        if (asks)
        {
            e.Cancel = true;
            closing = false;
            try
            {
                if (WindowState == FormWindowState.Minimized)
                    WindowState = FormWindowState.Normal;
                if (!TestHidden)
                    Activate();
            }
            catch { } // the question is in the page either way
            AskQuit(false);
            return;
        }
        closing = true;
        NotesFinish();
        SaveWindow();
        StopWatchers();
        PreviewShutdown();
        RemoteStop("Chilli closed");
        Unpark(0);
        uiSrv?.Stop();
        UiCleanShots(true); // screenshots of the preview never outlive the window
#if !MAC
        RemoveTray();
#endif
    }

    bool LosesWork
    {
        get { return dirtyN > 0 || MachLosesWork || NotesLoseWork; }
    }

    void AskQuit(bool all)
    {
        Post("{\"t\":\"confirmQuit\"" + (all ? ",\"all\":true" : "") + ",\"mach\":" + (MachLosesWork ? "true" : "false") + ",\"notes\":" + (NotesLoseWork ? "true" : "false") + "}");
    }

    // ends every session and the window. With unsaved edits the page asks first and sends the message again with "force"
    void QuitAll(bool force)
    {
        if (LosesWork && !force)
        {
            AskQuit(true);
            return;
        }
        quitOk = true;
        closing = true;
        client?.Send('Q', 0, "");
        Close();
    }

    // ---------------- talking to the page ----------------
    void Post(string s)
    {
        if (core != null)
            core.PostWebMessageAsString(s);
    }

    void PostNow(object o)
    {
        Post(JsonSerializer.Serialize(o));
    }

    // The page reads it as JSON, never as HTML: quotes as \u0022 would only make long texts much longer
    static readonly JsonSerializerOptions PageJson = new JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // from any thread
    void PostLater(object o)
    {
        string json = JsonSerializer.Serialize(o, PageJson);
        OnUi(() => Post(json));
    }

    void PostToast(string text)
    {
        PostNow(new { t = "toast", text });
    }

    // runs on the window thread, later; nothing happens when the window is gone
    void OnUi(Action act)
    {
        try
        {
            BeginInvoke(act);
        }
        catch { }
    }

    // ---------------- fields of a message (Str: StartHost.cs) ----------------
    static int Int(JsonElement r, string key, int fallback = 0)
    {
        return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : fallback;
    }

    static bool IsTrue(JsonElement r, string key)
    {
        return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
    }

    static List<string> Strings(JsonElement r, string key)
    {
        var list = new List<string>();
        if (r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array)
            foreach (var x in v.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String)
                    list.Add(x.GetString());
        return list;
    }
}
