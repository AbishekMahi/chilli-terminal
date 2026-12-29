using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// The window part of agent control (docs/UI-AGENT-API.txt). The pipe, the checks and the limits are in app/UiAgentCore.cs;
// the page does the work with the functions its own buttons use (web/ui-agent.js).
//   window to page  {t:"uiAgent",rid,op,args}
//   page to window  {t:"uiAgentRes",rid,ok,data|error,message}
// The pipe thread waits for the page, the window thread never does.
partial class MainForm
{
    UiAgentServer uiSrv;
    readonly AskCache uiAsk = new AskCache();
    volatile bool uiOn;
    readonly ConcurrentDictionary<int, TaskCompletionSource<string>> uiWait = new ConcurrentDictionary<int, TaskCompletionSource<string>>();
    int uiRid;
    volatile int uiW,
        uiH;
    volatile bool uiMax;

    // The pipe answers from the start of the window; until the page reports, every session counts as unknown.
    void UiAgentStart()
    {
        uiOn = UiStart("control", "agent.uiControl");
        uiShot = UiStart("shot", "agent.uiScreenshot");
        uiSystem = UiStart("system", "agent.uiSystem");
        UiMadeLoad();
        uiAsk.LastOutput = id => lastOutTick.TryGetValue(id, out long t) ? t : 0;
        Resize += (s, e) => UiNoteSize();
        UiNoteSize();
        var h = new UiAgentHost
        {
            Enabled = () => uiOn,
            ShotEnabled = () => uiOn && uiShot,
            SystemOn = () => uiOn && uiSystem,
            System = SystemForAgent,
            MachineShown = () => MachShown,
            AppVersion = () =>
            {
                var v = typeof(MainForm).Assembly.GetName().Version;
                return v == null ? "0" : v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
            },
            Page = UiPage,
            Fence = UiFence,
            Processes = UiProcesses,
            Screenshot = UiScreenshot,
            EnrichState = UiEnrich,
            StartCwd = id => uiSess.StartOf(id),
            AgentCreated = UiMarkMade,
            Audit = UiAudit,
            Blocked = b =>
            {
                uiBlocked = b;
                UiBlockedTell();
            },
        };
        UiDriveStart(h);
        uiSrv = new UiAgentServer(h);
        UiDriveGraphLoad();
        uiSrv.Start();
        Task.Run(() => UiCleanShots(true)); // pictures left by a crash
        UiAudit(
            "switch at start: control="
                + uiOn
                + " screenshot="
                + uiShot
                + " type="
                + uiType
                + " answer="
                + uiAnswer
                + " read="
                + uiRead
                + " system="
                + uiSystem
                + (uiAccess.Broken ? " (switch file not readable: all off)" : "")
        );
    }

    readonly AgentAccess uiAccess = new AgentAccess(Path.Combine(Profile.RoamingDir, "ui-agent-switches.json"));
    volatile bool uiCfgBad;

    // A value in config.json that is not true counts as false.
    bool UiStart(string cap, string path)
    {
        if (uiCfgBad)
            return false;
        var e = Dig(path);
        return uiAccess.Start(cap, e.HasValue ? e.Value.ValueKind == JsonValueKind.True : (bool?)null);
    }

    void UiKeep(string cap, bool on)
    {
        if (!uiAccess.Set(cap, on))
        {
            UiAudit(cap + " switch could not be saved");
            UiToast("This choice holds now, but could not be saved for the next start");
        }
    }

    volatile bool uiShot,
        uiBlocked,
        uiBlockedTold,
        uiPageUp;

    // Called when it happens and again when the page is ready, because a message before that would be lost.
    void UiBlockedTell()
    {
        if (!uiPageUp || uiBlocked == uiBlockedTold)
            return;
        uiBlockedTold = uiBlocked;
        UiToast(
            uiBlocked
                ? "Agents cannot see or use this window right now: another program holds its connection. Chilli keeps trying."
                : "Agents can see and use this window again."
        );
    }

    void UiNoteSize()
    {
        try
        {
            uiW = ClientSize.Width;
            uiH = ClientSize.Height;
            uiMax = WindowState == FormWindowState.Maximized;
        }
        catch { }
    }

    // ---- Fence: does a session wait for an answer? ----
    // Every call makes the page read the screen again and say how many output frames it has drawn. FenceGate compares that
    // with the frames received from the session host. Without an answer in time the session counts as unknown.
    const int FenceMs = 400;
    readonly FenceGate uiGate = new FenceGate();
    readonly ConcurrentDictionary<int, long> uiPosted = new ConcurrentDictionary<int, long>();

    // Called on the reader thread for every frame of the host, before it is queued.
    void UiFrameIn(char type, int id)
    {
        uiGate.FrameIn(type, id);
    }

    void UiHostLost()
    {
        uiGate.HostLost(sessPid.Keys);
        uiAsk.MarkAllUnknown();
    }

    // One output frame went to the page. The count of frames follows the data, in UiPostSeqs.
    void UiFramePosted(int id)
    {
        uiPosted.AddOrUpdate(id, 1, (k, v) => v + 1);
    }

    void UiPostSeqs(HashSet<int> ids)
    {
        foreach (int id in ids)
            Post("{\"t\":\"uiSeq\",\"id\":" + id + ",\"seq\":" + (uiPosted.TryGetValue(id, out long s) ? s : 0) + "}");
    }

    string UiFence(JsonObject a)
    {
        return uiGate.Fence(a, uiAsk, x => UiPage("fence", x, FenceMs), uiSess.IsMade);
    }

    // ---- Sessions that an agent made ----
    // Agents may not use them until the user clicks in them or closes them. They are kept in a file, so a reload of the page
    // or a restart changes nothing. The rules are in AgentSessions (app/UiAgentCore.cs).
    readonly AgentSessions uiSess = new AgentSessions();
    static string UiMadePath => Path.Combine(Profile.RoamingDir, "ui-agent-sessions.json");
    readonly object uiMadeLock = new object();

    void UiMadeLoad()
    {
        try
        {
            uiSess.Load(SafeFile.ReadValid(UiMadePath, SafeFile.IsJsonObject));
        }
        catch { }
    }

    void UiMadeSave()
    {
        try
        {
            lock (uiMadeLock)
                SafeFile.WriteAtomic(UiMadePath, uiSess.Save());
        }
        catch { }
    }

    void UiMarkMade(int id)
    {
        if (!uiSess.Mark(id))
            return;
        UiMadeSave();
        UiAudit("new-session s=" + id + " fenced");
        try
        {
            BeginInvoke(new Action(UiPostMade));
        }
        catch { }
    }

    void UiSeenByUser(int id)
    {
        bool was = uiSess.Touch(id);
        UiMadeSave();
        if (was)
            UiAudit("new-session s=" + id + " seen by the owner");
    }

    void UiPostMade()
    {
        Post(JsonSerializer.Serialize(new { t = "uiAgentMade", ids = uiSess.MadeIds() }));
    }

    internal void UiNoteStart(int id, string cwd, string inst)
    {
        uiSess.SetInst(id, inst);
        uiSess.SetStart(id, cwd);
    }

    // The page started a new session, not one it had before: what was known about this id is forgotten.
    internal void UiSessionStarted(int id, string cwd)
    {
        if (uiSess.NewStart(id, cwd))
            UiMadeSave();
    }

    internal void UiSessionRestarted(int id, string cwd)
    {
        uiSess.Restarted(id, cwd);
        UiMadeSave();
    }

    internal void UiPrune(HashSet<int> live, HashSet<int> saved, HashSet<int> fromCli, Dictionary<int, string> inst)
    {
        var fenced = uiSess.Prune(live, saved, fromCli, inst, out bool changed);
        foreach (int k in fenced)
            UiAudit("new-session s=" + k + " fenced (chilli-cli)");
        if (!changed)
            return;
        UiMadeSave();
        try
        {
            BeginInvoke(new Action(UiPostMade));
        }
        catch { }
    }

    internal string UiStoredStart(int id)
    {
        return uiSess.StartOf(id);
    }

    internal void UiSessionClosed(int id)
    {
        uiSess.Close(id);
        keys.Forget(id);
        uiCreators.Remove(id);
        uiSrv?.SessionClosed(id);
        uiHub.SessionClosed(id);
        UiMadeSave();
    }

    // ---- Requests to the page and messages from it ----

    string UiPage(string op, JsonObject a)
    {
        return UiPage(op, a, UiAgentCore.PageMs);
    }

    string UiPage(string op, JsonObject a, int ms)
    {
        if (!ready || core == null || closing)
            return null;
        int rid = Interlocked.Increment(ref uiRid);
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        uiWait[rid] = tcs;
        string msg = new JsonObject
        {
            ["t"] = "uiAgent",
            ["rid"] = rid,
            ["op"] = op,
            ["args"] = a.DeepClone(),
        }.ToJsonString();
        try
        {
            BeginInvoke(new Action(() => Post(msg)));
        }
        catch
        {
            uiWait.TryRemove(rid, out _);
            return null;
        }
        bool done = tcs.Task.Wait(ms);
        uiWait.TryRemove(rid, out _);
        return done ? tcs.Task.Result : null;
    }

    // The window passes on every message of the page about agent control.
    void OnUiAgentMsg(JsonElement r)
    {
        string t = r.GetProperty("t").GetString();
        string S(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        int N(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int x) ? x : 0;
        }
        bool B(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        }
        switch (t)
        {
            case "uiAgentRes":
                if (uiWait.TryGetValue(N("rid"), out var tcs))
                    tcs.TrySetResult(r.GetRawText());
                break;
            case "uiAsk": // whether a session waits for an answer; sent at every change
                if (MachineIds.Is(N("id")))
                    break; // for agents a tab of another machine does not exist
                if (B("gone"))
                    uiAsk.Remove(N("id"));
                else
                    uiAsk.Set(
                        N("id"),
                        r.TryGetProperty("kind", out var kv) && kv.ValueKind == JsonValueKind.String ? kv.GetString() : "shell",
                        B("asking"),
                        B("known")
                    );
                break;
            case "uiAskReset": // the page was loaded and sends every session again
                uiAsk.Clear();
                UiPostSwitch();
                UiPostMade();
                uiPageUp = true;
                UiBlockedTell();
                if (!uiStartToast && uiOn && !uiAccess.Told)
                {
                    uiStartToast = true;
                    uiAccess.Tell();
                    UiToast(
                        "Claude and other agents in Chilli can see and use this window. \"Agent access\" in the status bar shows what they may do and turns it off."
                    );
                }
                break;
            case "uiAgentNew": // the page is about to start a session for an agent
                if (uiMsgFromApp)
                    UiMarkMade(N("id"));
                break;
            case "uiOwnerTouch": // the user clicked in that session or on its tab
                if (uiMsgFromApp)
                    UiSeenByUser(N("id"));
                break;
            case "uiAgentNonce": // the page asks the user for consent; the ticket is for the Allow button of that dialog
            {
                if (!uiMsgFromApp)
                    break;
                string n = Convert.ToHexString(RandomNumberGenerator.GetBytes(TicketBytes));
                string asked = S("which");
                string which =
                    asked == "shot" || asked == "type" || asked == "answer" || asked == "read" || asked == "system" || asked == "watcher"
                        ? asked
                        : "control";
                lock (uiNonces)
                {
                    uiNonces.Clear();
                    uiNonces[which] = (n, DateTime.UtcNow);
                }
                Post(
                    JsonSerializer.Serialize(
                        new
                        {
                            t = "uiAgentNonce",
                            which,
                            nonce = n,
                        }
                    )
                );
                break;
            }
            case "uiAgentSetCap": // the switches for typing, answering and reading
            {
                string cap = S("cap");
                bool on = B("on");
                if (cap != "type" && cap != "answer" && cap != "read" && cap != "system")
                    break;
                if (!uiMsgFromApp)
                {
                    UiAudit(cap + " switch refused (not the app page)");
                    UiPostSwitch();
                    break;
                }
                if (on && !UiTakeNonce(cap, S("nonce")))
                {
                    UiAudit(cap + " switch on refused (no consent ticket)");
                    UiPostSwitch();
                    break;
                }
                UiSetCap(cap, on);
                UiPostSwitch();
                break;
            }
            case "uiAgentSet": // the switch for all of it
            case "uiAgentSetShot": // the switch for pictures, which show terminal text and files
            {
                bool shot = t == "uiAgentSetShot",
                    on = B("on");
                if (!uiMsgFromApp)
                {
                    UiAudit((shot ? "screenshot " : "") + "switch refused (not the app page)");
                    UiPostSwitch();
                    break;
                }
                if (on && !UiTakeNonce(shot ? "shot" : "control", S("nonce")))
                {
                    UiAudit((shot ? "screenshot " : "") + "switch on refused (no consent ticket)");
                    UiPostSwitch();
                    break;
                }
                if (shot)
                {
                    UiKeep("shot", on);
                    if (on != uiShot)
                    {
                        uiShot = on;
                        UiAudit("screenshot switch " + (on ? "on" : "off") + " (owner)");
                    }
                }
                else
                {
                    UiKeep("control", on);
                    if (on != uiOn)
                    {
                        uiOn = on;
                        UiAudit("switch " + (on ? "on" : "off") + " (owner)");
                        // The other switches ask this one first. Answering must not come back with it.
                        if (!on && uiAnswer)
                        {
                            uiAnswer = false;
                            UiAudit("answer switch off (control off)");
                        }
                    }
                }
                UiPostSwitch();
                break;
            }
        }
    }

    internal bool uiMsgFromApp;
    bool uiStartToast;
    readonly Dictionary<string, (string nonce, DateTime at)> uiNonces = new Dictionary<string, (string, DateTime)>();

    const int TicketBytes = 16,
        TicketMinutes = 5;

    // A ticket works once, for the switch it was made for.
    bool UiTakeNonce(string which, string nonce)
    {
        lock (uiNonces)
        {
            if (!uiNonces.TryGetValue(which, out var e))
                return false;
            uiNonces.Remove(which);
            return nonce.Length == 2 * TicketBytes && e.nonce == nonce && (DateTime.UtcNow - e.at).TotalMinutes < TicketMinutes;
        }
    }

    void UiPostSwitch()
    {
        Post(
            JsonSerializer.Serialize(
                new
                {
                    t = "uiAgentSwitch",
                    on = uiOn,
                    shot = uiShot,
                    type = uiType,
                    answer = uiType && uiAnswer,
                    read = uiRead,
                    system = uiSystem,
                }
            )
        );
    }

    // ---- State, processes and pictures of the window ----

    // Adds what only the window knows to the state that the page gave.
    JsonNode UiEnrich(JsonNode data)
    {
        if (!(data is JsonObject d))
            return data;
        var w = d["window"] as JsonObject ?? new JsonObject();
        d["window"] = w;
        w["width"] = uiW;
        w["height"] = uiH;
        w["maximized"] = uiMax;
        if (d["tabs"] is JsonArray tabs)
            foreach (var n in tabs)
                if (
                    n is JsonObject tab
                    && tab["kind"]?.GetValue<string>() == "claude"
                    && tab["id"] is JsonValue iv
                    && iv.TryGetValue(out int id)
                )
                {
                    string sid;
                    lock (sids)
                        sids.TryGetValue(id, out sid);
                    if (!string.IsNullOrEmpty(sid) && Regex.IsMatch(sid, "^[0-9a-fA-F-]{36}$"))
                        tab["sid"] = sid;
                }
        return d;
    }

    // The programs under each session's shell, by name only.
    string UiProcesses(JsonObject a)
    {
        var want = new List<int>();
        if (a.ContainsKey("session"))
            want.Add(a["session"].GetValue<int>());
        else
            foreach (var x in a["known"].AsArray())
                want.Add(x.GetValue<int>());
        var snap = UiProcessList();
        var list = new List<object>();
        foreach (int id in want)
        {
            object tree = sessPid.TryGetValue(id, out int pid) && pid > 0 ? UiProcTree.Tree(pid, snap) : null;
            list.Add(
                new
                {
                    session = id,
                    running = tree != null,
                    process = tree,
                }
            );
        }
        return UiAgentCore.Ok(new { sessions = list });
    }

    const int UiMaxShots = 5, // files, with the one about to be written
        UiShotMinutes = 10,
        ShotWaitMs = 8000;
    const long MaxShotBytes = 5 * 1024 * 1024;

    static string UiShotsPath => Path.Combine(Profile.LocalDir, "ui-shots");

    // Makes the folder when it is missing. Only the user can open it.
    static string PrivateFolder(string d)
    {
        if (Directory.Exists(d))
            return d;
        var di = Directory.CreateDirectory(d);
#if MAC
        Os.PrivateDir(d);
#else
        try
        {
            OnlyThisUser(di);
        }
        catch { }
#endif
        return d;
    }

#if !MAC
    static void OnlyThisUser(DirectoryInfo folder)
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(true, false);
        sec.AddAccessRule(
            new FileSystemAccessRule(
                System.Security.Principal.WindowsIdentity.GetCurrent().User,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        folder.SetAccessControl(sec);
    }
#endif

    // Deletes the pictures in a folder that are too old or too many; keep 0 deletes them all.
    static void CleanShots(string folder, int keep, int minutes, string which = "*.png")
    {
        try
        {
            if (!Directory.Exists(folder))
                return;
            var files = new DirectoryInfo(folder).GetFiles(which);
            Array.Sort(files, (x, y) => y.LastWriteTimeUtc.CompareTo(x.LastWriteTimeUtc));
            for (int i = 0; i < files.Length; i++)
                if (i >= keep || (DateTime.UtcNow - files[i].LastWriteTimeUtc).TotalMinutes >= minutes)
                    try
                    {
                        files[i].Delete();
                    }
                    catch { }
        }
        catch { }
    }

    static void UiCleanShots(bool all)
    {
        CleanShots(UiShotsPath, all ? 0 : UiMaxShots - 1, UiShotMinutes);
    }

    readonly SemaphoreSlim uiShotOne = new SemaphoreSlim(1); // two at once would show each other what is hidden
    const int ShotDrawMs = 120;

    string UiScreenshot(JsonObject a)
    {
        if (!ready || core == null)
            return UiAgentCore.Fail("window_busy", "the window is not ready");
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            BeginInvoke(
                new Action(async () =>
                {
                    try
                    {
                        UiCleanShots(false);
                        string file = Path.Combine(
                            PrivateFolder(UiShotsPath),
                            "window-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png"
                        );
                        using (var ms = new MemoryStream())
                        {
                            if (MachShown)
                                throw new InvalidOperationException("a tab of another machine is open");
                            if (await core.ExecuteScriptAsync("window.Machines?Machines.visible():true") != "false")
                                throw new InvalidOperationException("something of another machine is on screen");
                            // what the preview shows stays out: it can be a website, or a page where the user is signed in
                            await uiShotOne.WaitAsync();
                            try
                            {
                                if (await core.ExecuteScriptAsync("document.body.classList.add('noshot'),true") != "true")
                                    throw new InvalidOperationException("the window is not ready");
                                try
                                {
                                    await Task.Delay(ShotDrawMs); // the window is drawn without it
                                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                                }
                                finally
                                {
                                    await core.ExecuteScriptAsync("document.body.classList.remove('noshot')");
                                }
                            }
                            finally
                            {
                                uiShotOne.Release();
                            }
                            if (ms.Length == 0)
                                throw new InvalidOperationException("no image");
                            if (ms.Length > MaxShotBytes)
                                throw new InvalidOperationException("image too large (over 5 MB)");
                            var b = ms.ToArray();
                            File.WriteAllBytes(file, b);
                            // The size stands in the header of a PNG file.
                            int w = b.Length > 24 ? BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16)) : 0,
                                h = b.Length > 24 ? BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20)) : 0;
                            var cleanUp = new System.Windows.Forms.Timer { Interval = UiShotMinutes * 60 * 1000 + 2000 };
                            cleanUp.Tick += (s, e) =>
                            {
                                cleanUp.Dispose();
                                UiCleanShots(false);
                            };
                            cleanUp.Start();
                            tcs.TrySetResult(
                                UiAgentCore.Ok(
                                    new
                                    {
                                        path = file,
                                        width = w,
                                        height = h,
                                        bytes = b.Length,
                                        deleteAfterMinutes = UiShotMinutes,
                                    }
                                )
                            );
                        }
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetResult(UiAgentCore.Fail("internal", "screenshot failed: " + TextClean.Clean(ex.Message, 200)));
                    }
                })
            );
        }
        catch
        {
            return UiAgentCore.Fail("window_busy", "the window is not ready");
        }
        return tcs.Task.Wait(ShotWaitMs) ? tcs.Task.Result : UiAgentCore.Fail("window_busy", "the screenshot did not finish within 8 s");
    }

    // ---- Log of what agents did: <LocalDir>/logs/ui-agent-audit.log, without names, paths or content ----

    const long MaxAuditBytes = 512 * 1024;
    const int OldAuditFiles = 5; // .1 is the newest
    static readonly object uiAuditLock = new object();
    static readonly AuditGate uiAuditGate = new AuditGate();

    static void UiAudit(string line)
    {
        try
        {
            var lines = uiAuditGate.Take(line, DateTime.UtcNow);
            if (lines.Count == 0)
                return;
            string d = Path.Combine(Profile.LocalDir, "logs");
            Directory.CreateDirectory(d);
            string f = Path.Combine(d, "ui-agent-audit.log");
            lock (uiAuditLock)
            {
                var fi = new FileInfo(f);
                if (fi.Exists && fi.Length > MaxAuditBytes)
                {
                    for (int i = OldAuditFiles - 1; i >= 1; i--)
                        if (File.Exists(f + "." + i))
                            File.Move(f + "." + i, f + "." + (i + 1), true);
                    File.Move(f, f + ".1", true);
                }
                string ts = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff");
                var sb = new StringBuilder();
                foreach (var l in lines)
                    sb.Append(ts).Append(' ').Append(l).Append("\r\n");
                File.AppendAllText(f, sb.ToString());
            }
        }
        catch { }
    }
}
