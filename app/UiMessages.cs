using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// Messages from the page. The first letter says what follows: J a command as JSON (Control), the others terminal traffic.
partial class MainForm
{
    void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string message;
        try
        {
            message = e.TryGetWebMessageAsString();
        }
        catch
        {
            return; // not text
        }
        if (string.IsNullOrEmpty(message))
            return;
        try
        {
            char kind = message[0];
            if (kind == 'J')
            {
                // the switches for agents are only taken from Chilli's own page
                uiMsgFromApp = (e.Source ?? "").StartsWith("https://app.term/", StringComparison.Ordinal);
                Control(JsonSerializer.Deserialize<JsonElement>(message.AsSpan(1)));
                return;
            }
            int lineEnd = message.IndexOf('\n');
            if (lineEnd < 0)
                return;
            string idText = message.Substring(1, lineEnd - 1),
                body = message.Substring(lineEnd + 1);
            if (MachFrame(kind, idText, body, e))
                return; // a tab on another machine never reaches the session host
            if (client != null)
                TerminalFrame(kind, int.Parse(idText), body, e);
        }
        catch { } // a message that makes no sense is dropped
    }

    void TerminalFrame(char kind, int id, string body, CoreWebView2WebMessageReceivedEventArgs e)
    {
        switch (kind)
        {
            case 'I':
                awake.Typed(id, Environment.TickCount64);
                client.Send('I', id, body);
                break;
            case 'A':
                client.Send('C', id, body);
                break;
            case 'R':
                client.Send('R', id, body);
                break;
            case 'D': // files dropped on the terminal: their paths are typed, like other terminals do
                client.Send('I', id, DroppedPaths(e));
                break;
        }
    }

    static string DroppedPaths(CoreWebView2WebMessageReceivedEventArgs e)
    {
        var paths = new StringBuilder();
        if (e.AdditionalObjects != null)
            foreach (var o in e.AdditionalObjects)
                if (o is CoreWebView2File file)
                    paths.Append(Q(file.Path)).Append(' ');
        return paths.ToString();
    }

    void Control(JsonElement r)
    {
        string t = r.GetProperty("t").GetString();
        string S(string key) => Str(r, key);
        int N(string key, int fallback = 0) => Int(r, key, fallback);
        if (t == "mach")
        {
            OnMachineMsg(r);
            return;
        }
        if ((t == "ls" || t == "read" || t == "write") && MachRoute(t, S("path"), r))
            return;
        if (
            (
                t == "new"
                || t == "attach"
                || t == "close"
                || t == "meta"
                || t == "usage"
                || t == "chat"
                || t == "activity"
                || t == "sfiles"
                || t == "sfPic"
                || t == "sfOpen"
                || t == "queueWho"
                || t == "queueSend"
            ) && MachineIds.Is(N("id", 0))
        )
            return; // a machine tab is not a session of the host
        if ((t == "git" || t == "search") && (S("cwd") + S("root")).StartsWith("ssh:", StringComparison.Ordinal))
            return; // a folder on another machine: git and the file search of this computer never see it
        switch (t)
        {
            // sessions
            case "new":
                NewSession(r);
                break;
            case "attach":
                client?.Send('A', N("id"), N("cols", 120) + "," + N("rows", 30));
                break;
            case "close":
                CloseSession(N("id"));
                SchedSessionGone(N("id"));
                break;
            case "meta":
                client?.Send('M', N("id"), r.GetRawText());
                break;
            case "savetabs":
                SaveTabs(r);
                break;
            case "kinds":
                FindAgents(r);
                break;
            case "local":
                OnLocal(r);
                break;
            case "models":
                OnModels(r);
                break;
            case "localChat":
                OnChat(r);
                break;
            case "vault":
                OnVault(r);
                break;
            case "notes":
                OnNotes(r);
                break;
            case "start":
                OnStart(r);
                break;
            case "lseal":
                LauncherSealReq(r);
                break;

            // the window
            case "quitAll":
                QuitAll(IsTrue(r, "force"));
                break;
            case "quit":
                if (IsTrue(r, "force"))
                    quitOk = true;
                Close();
                break;
            case "dirty":
                dirtyN = Math.Max(0, N("n"));
                break;
            case "drag":
                DragWindow();
                break;
            case "min":
                WindowState = FormWindowState.Minimized;
                break;
            case "maxToggle":
                ToggleMax();
                break;
            case "top":
                if (!TestHidden)
                    TopMost = IsTrue(r, "on");
                break;
            case "title":
                Text = TextClean.Clean(S("text"), 300);
                break;
            case "theme":
                SetTheme(S("bg"), r.TryGetProperty("dark", out var dark) && dark.GetBoolean(), IsTrue(r, "system"));
                break;
            case "wallPick":
                PickWallpaper();
                break;
            case "wallLoad":
                SendWallpaper();
                break;
            case "wallBack":
                WallpaperBack();
                break;
            case "wallDrop":
                DropWallpaper();
                break;
            case "styleOpen":
                OpenStyleFile();
                break;
            case "styleSave":
                SaveStyleFile(S("name"), S("text"));
                break;
            case "flash":
                Flash();
                break;
            case "notify":
                Toast(S("title"), S("text"), N("id"));
                break;

            // settings
            case "settings":
                OpenSettings();
                break;
            case "reloadConfig":
                LoadConfig();
                PostConfig();
                break;
            case "promptStyle":
                PromptStyle.Save(S("v"));
                break;
            case "setgpu":
                SetGpu(IsTrue(r, "on"));
                break;
            case "shellmenu": // without "on": only asks how it is set
                if (r.TryGetProperty("on", out _))
                    SetShellMenu(IsTrue(r, "on"));
                Post("{\"t\":\"shellmenu\",\"on\":" + (ShellMenuOn() ? "true" : "false") + "}");
                break;
            case "defTerm":
                OnDefaultTerminal(r);
                break;
            case "update":
                OnUpdate(r);
                break;

            // files, search and git
            case "ls":
            {
                int rid = N("rid");
                string path = S("path");
                Task.Run(() => ListDir(rid, path));
                break;
            }
            case "read":
            {
                int rid = N("rid");
                string path = S("path");
                bool tail = N("tail") == 1,
                    edit = N("edit") == 1;
                Task.Run(() => ReadFile(rid, path, tail, edit));
                break;
            }
            case "write":
                SaveFile(r);
                break;
            case "unmedia":
                UnmapMedia();
                break;
            case "watch":
                SetWatches(Strings(r, "paths"));
                break;
            case "onDisk":
            {
                int id = N("id");
                var paths = Strings(r, "paths");
                Task.Run(() => FindOnDisk(id, paths));
                break;
            }
            case "exists":
            {
                int id = N("id");
                var paths = Strings(r, "paths");
                Task.Run(() => FindExisting(id, paths));
                break;
            }
            case "search":
            {
                int rid = searchRid = N("rid");
                string root = S("root"),
                    text = S("q");
                Task.Run(() => SearchFiles(rid, root, text));
                break;
            }
            case "git":
            {
                int rid = N("rid");
                string cwd = S("cwd");
                bool fresh = r.TryGetProperty("fresh", out var fr) && fr.ValueKind == JsonValueKind.True;
                Task.Run(() => GitStatus(rid, cwd, fresh));
                break;
            }
            case "gitView":
                OnGitView(r);
                break;
            case "gitTrust":
            case "gitAskFor":
            case "gitTrustList":
            case "gitTrustRemove":
                OnGitTrustMsg(t, r);
                break;
            case "thumb":
            {
                string path = S("path");
                Task.Run(() => MakeThumb(path));
                break;
            }

            // opening something outside the window, and the clipboard
            case "openWith":
                OpenWith(S("path"), S("mode"));
                break;
            case "openPath":
                OpenPath(S("path"), S("cwd"));
                break;
            case "reveal":
                RevealFile(S("path"));
                break;
            case "pick":
                PickFiles(N("id"), S("cwd"), IsTrue(r, "box"));
                break;
            case "report":
                SendReport();
                break;
            case "pageError":
                CrashLog.Page(S("kind"), S("stack"));
                break;
            case "copy":
                try
                {
                    Clipboard.SetText(S("text"));
                }
                catch { } // another program holds the clipboard
                break;
            case "clip":
                PostNow(
                    new
                    {
                        t = "paste",
                        id = N("id"),
                        text = ClipboardPayload(),
                    }
                );
                break;
            case "dictate":
                if (!Dictation.Start())
                    PostToast("Voice input did not start. Switch it on in the system settings under Keyboard > Dictation.");
                break;

            // what Claude Code did
            case "usage":
            {
                int id = N("id");
                string cwd = S("cwd");
                SetTitle(id, S("ttl"));
                Task.Run(() => ReadUsage(id, cwd));
                break;
            }
            case "chat":
            {
                int id = N("id");
                string cwd = S("cwd"),
                    file = S("file");
                long offset = r.TryGetProperty("offset", out var at) && at.ValueKind == JsonValueKind.Number ? at.GetInt64() : 0;
                SetTitle(id, S("ttl"));
                Task.Run(() => ReadChat(id, cwd, file, offset));
                break;
            }
            case "activity":
                OnActivity(r);
                break;
            case "sfiles":
            case "sfPic":
            case "sfOpen":
                OnSessionFiles(r);
                break;

            // memory
            case "mem":
                Task.Run(MemSum);
                if (r.TryGetProperty("warn", out var warn) && warn.ValueKind == JsonValueKind.True)
                    Task.Run(WatchMemory);
                break;
            case "memwatch": // the window is visible but in the background
                Task.Run(WatchMemory);
                break;
            case "memdetail":
                Task.Run(MemDetail);
                break;
            case "memtrim":
                Task.Run(MemTrim);
                break;

            // features with their own files
            case "uiAgentRes":
            case "uiAsk":
            case "uiAskReset":
            case "uiAgentSet":
            case "uiAgentSetShot":
            case "uiAgentNonce":
            case "uiOwnerTouch":
            case "uiAgentNew":
            case "uiAgentSetCap":
            case "uiOwnerAct":
                OnUiAgentMsg(r);
                break;
            case "watcherStart":
            case "watcherCtl":
            case "watcherDecide":
            case "watcherState":
            case "watcherUsage":
            case "watcherHello":
            case "watcherResumed":
            case "promptSample":
                OnWatcherMsg(r);
                break;
            case "queueLoad":
            case "queueSave":
            case "queueWho":
            case "queueSend":
            case "queueTimer":
                OnQueueMsg(t, r);
                break;
            case "schedLoad":
            case "schedPut":
            case "schedDrop":
            case "schedPause":
            case "schedTake":
            case "schedMark":
            case "schedTimer":
                OnScheduleMsg(t, r);
                break;
            case "codexUsage":
                OnCodexUsage();
                break;
            case "awakeLid":
                OnAwakeLid(r);
                break;
            case "awake":
                OnAwake(r);
                break;
            case "ws":
                OnWorkspaces(r);
                break;
            case "remote":
                OnRemote(r);
                break;
            case "claudeKeep":
                OnClaudeKeep(r);
                break;
            case "preview":
                OnPreview(r);
                break;
        }
    }

    // Mac: Settings > System > Default terminal (app-mac/MacDefault.cs)
    partial void OnDefaultTerminal(JsonElement r);

    void SetTheme(string background, bool dark, bool system)
    {
        try
        {
            BackColor = ColorTranslator.FromHtml(background);
        }
        catch { } // not a colour: keep the last one
        SetTitleBarDark(dark, system);
    }
}
