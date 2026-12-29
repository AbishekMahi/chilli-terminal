using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// The window part of what an agent may do inside other sessions: the switches, which session a program runs in, and the
// first message of a session that an agent started. The rules are in app/UiDriveCore.cs, the page part in web/ui-agent.js.
partial class MainForm
{
    volatile bool uiType,
        uiAnswer,
        uiRead;
    readonly AgentCreators uiCreators = new AgentCreators();

    void UiDriveStart(UiAgentHost h)
    {
        uiType = UiStart("type", "agent.uiType");
        uiAnswer = UiStart("answer", "agent.uiAnswer");
        uiRead = UiStart("read", "agent.uiRead");
        h.TypeOn = () => uiOn && uiType;
        h.AnswerOn = () => uiOn && uiType && uiAnswer;
        h.ReadOn = () => uiOn && uiRead;
        h.CallerSession = UiCallerSession;
        h.Received = id => uiGate.Received(id);
        LocalPublish();
        h.IsLocal = id => localIds.Contains(id);
        h.IsMade = id => uiSess.IsMade(id);
        h.Creator = (int id, out int c) => uiCreators.TryGet(id, out c);
        h.SetCreator = (id, c) => uiCreators.Set(id, c);
        h.MadeLive = () =>
        {
            uiCreators.Prune(new HashSet<int>(sessPid.Keys));
            return uiCreators.Count;
        };
        h.QueueMessage = UiQueueAgentMessage;
        h.PidStart = UiCreated;
        // Only the record with the id that Chilli gave to, or read from, that very session: never a guess by title or date.
        h.Record = id =>
        {
            string sid;
            lock (sids)
                sids.TryGetValue(id, out sid);
            string cwd = uiSess.StartOf(id);
            return sid != null && cwd != null && Regex.IsMatch(sid, @"^[0-9A-Fa-f-]{36}\z")
                ? WatchRecord.Read(Path.Combine(ProjectDir(id, cwd), sid + ".jsonl"))
                : null;
        };
        h.ClaudeLive = UiClaudeLive;
        h.Tree = UiTree;
        h.ClaudeAlone = id => UiClaudeLive(id, true);
        h.GraphOk = () => !uiDrvBad;
        WatcherStart(h);
        h.Toast = UiToast;
        VaultStart(h);
    }

    void UiToast(string text)
    {
        PostLater(new { t = "toast", text });
    }

    // ---- Who typed into whom, also across a restart of the window ----

    static string UiDriversPath => Path.Combine(Profile.RoamingDir, "ui-agent-drivers.json");
    readonly object uiDrvLock = new object();
    volatile bool uiDrvBad; // the file could not be read or saved: no agent may answer questions

    void UiDriveGraphLoad()
    {
        try
        {
            string j = SafeFile.ReadValid(UiDriversPath, SafeFile.IsJsonObject);
            if (j == null && File.Exists(UiDriversPath))
                uiDrvBad = true;
            else
                uiSrv.Drivers.Load(j);
        }
        catch
        {
            uiDrvBad = true;
        }
        if (uiDrvBad)
        {
            UiAudit("driver graph not readable: answers refused");
            return; // and never overwritten, so answers stay refused after the next start too
        }
        uiSrv.Drivers.Changed = () =>
        {
            try
            {
                lock (uiDrvLock)
                    SafeFile.WriteAtomic(UiDriversPath, uiSrv.Drivers.Save());
            }
            catch
            {
                uiDrvBad = true;
            }
        };
    }

    // ---- Which session a program runs in ----
#if !MAC
    const uint ProcessQueryLimited = 0x1000;
    const int ProcessCommandLineInformation = 60,
        CommandLineBytes = 70000;

    [DllImport("kernel32", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32", SetLastError = true)]
    static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);

    [DllImport("kernel32")]
    static extern bool CloseHandle(IntPtr h);

    static long UiCreated(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero)
            return 0;
        try
        {
            return GetProcessTimes(h, out long c, out _, out _, out _) ? c : 0;
        }
        finally
        {
            CloseHandle(h);
        }
    }
#else
    static long UiCreated(int pid)
    {
        return MacNative.chilli_proc(pid, out _, out _, out long start) == 0 ? start : 0;
    }
#endif

    // The process id and start time of each session's shell, because an id can be used again.
    readonly ConcurrentDictionary<int, (int pid, long start)> uiShell = new ConcurrentDictionary<int, (int, long)>();

    void UiShellSeen(int id, int pid)
    {
        long s = UiCreated(pid);
        uiShell.AddOrUpdate(id, (pid, s), (_, o) => o.pid == pid && o.start > 0 ? o : (pid, s));
    }

    bool UiShellIs(int id, int pid)
    {
        return uiShell.TryGetValue(id, out var o) && o.pid == pid && o.start > 0 && UiCreated(pid) == o.start;
    }

    (string, string) UiTree(string cwd)
    {
        string p = WorkTree.Print(cwd, GitTrust.Has, out string top);
        return (top, p);
    }

    bool UiClaudeLive(int id)
    {
        return UiClaudeLive(id, false);
    }

    // alone: and no other program could have drawn on that session's screen.
    bool UiClaudeLive(int id, bool alone)
    {
        if (!sessPid.TryGetValue(id, out int root) || !UiShellIs(id, root))
            return false;
        var all = MemInfo.Snapshot();
        var tree = new HashSet<int>(MemInfo.Tree(root, all));
        foreach (var p in all)
            if (
                p.Id != root
                && tree.Contains(p.Id)
                && FirstMessage.IsClaudeProcess(p.Name)
                && (!p.Name.Equals("node.exe", StringComparison.OrdinalIgnoreCase) || UiDrive.IsClaudeNode(UiCommandLine(p.Id)))
                && (!alone || MemInfo.Alone(root, p.Id, all))
            )
                return true;
        return false;
    }

#if !MAC
    [DllImport("ntdll")]
    static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr buf, int len, out int ret);

    // Null when unknown. Windows gives a UNICODE_STRING (length, then a pointer) followed by its text.
    static string UiCommandLine(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero)
            return null;
        IntPtr b = Marshal.AllocHGlobal(CommandLineBytes);
        try
        {
            if (NtQueryInformationProcess(h, ProcessCommandLineInformation, b, CommandLineBytes, out _) != 0)
                return null;
            int n = (ushort)Marshal.ReadInt16(b);
            return n == 0 ? null : Marshal.PtrToStringUni(Marshal.ReadIntPtr(b, IntPtr.Size), n / 2);
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(b);
            CloseHandle(h);
        }
    }
#else
    static string UiCommandLine(int pid)
    {
        return MacNative.CommandLine(pid);
    }
#endif

    int UiCallerSession(int pid)
    {
        var map = new Dictionary<int, int>();
        foreach (var kv in sessPid)
            if (kv.Value > 0 && UiShellIs(kv.Key, kv.Value))
                map[kv.Value] = kv.Key;
        int id = UiDrive.Trace(pid, UiProcessList(), map, UiCreated);
#if MAC
        // a program that left its parents (nohup) still belongs to the terminal of its session
        if (id == 0 && map.TryGetValue(MacNative.TerminalOf(pid), out int at))
            id = at;
#else
        // a program whose parent has ended, as Git Bash often leaves them, is still in the group of its session
        if (id == 0)
            id = map.Where(s => SessionGroup.Has(s.Key, pid)).Select(s => s.Value).FirstOrDefault();
#endif
        return id;
    }

    static List<UiProcTree.P> UiProcessList()
    {
        return MemInfo
            .Snapshot()
            .ConvertAll(p => new UiProcTree.P
            {
                Id = p.Id,
                Parent = p.Parent,
                Name = p.Name,
            });
    }

    // ---- The first message of a Claude session that an agent started ----

    const int MessageTryMs = 1000,
        MessageGiveUpMs = 120000,
        ClaudeSettleMs = 2500;

    void UiQueueAgentMessage(int id, string text, int creator)
    {
        UiQueueAgentMessage(id, text, creator, false);
    }

    // Waits until Claude runs in the session and types through the page's checks, which refuse while a question is on the
    // screen (folder trust, login, permission). Tries again for two minutes, then tells the user.
    //   owner    the instructions of a watcher that the user started, typed whatever the type switch says
    //   allowed  asked again before every key press
    void UiQueueAgentMessage(int id, string text, int creator, bool owner, Func<bool> allowed = null)
    {
        long start = Environment.TickCount64;
        bool plain = !owner && uiHub.ForCaller(creator) == null && !uiHub.WasWatcher(creator);
        // Why it may no longer be typed: a switch went off, or its watcher was stopped, paused or has ended. Null when it may.
        string Gone()
        {
            if (allowed != null && !allowed())
                return "not allowed now";
            if (plain)
                return uiOn && uiType ? null : "typing was switched off";
            var watcher = uiHub.ForCaller(owner ? id : creator);
            return watcher == null ? "ended" : uiHub.StillOk(watcher, owner);
        }
        Task.Run(async () =>
        {
            long seen = 0;
            while (Environment.TickCount64 - start < MessageGiveUpMs)
            {
                await Task.Delay(MessageTryMs);
                if (closing)
                    return;
                if (!sessPid.TryGetValue(id, out int root))
                    continue;
                if (!UiClaudeUnder(root))
                {
                    seen = 0;
                    continue;
                }
                long now = Environment.TickCount64;
                if (seen == 0)
                    seen = now;
                if (now - seen < ClaudeSettleMs)
                    continue;
                if (!owner && !(uiOn && uiType))
                    break;
                if (Gone() != null)
                    break;
                var a = new JsonObject
                {
                    ["session"] = id,
                    ["text"] = text,
                    ["enter"] = true,
                    ["allowMade"] = true,
                    ["seq"] = uiGate.Received(id),
                    ["first"] = true,
                };
                if (owner)
                    a["owner"] = true;
                if (creator > 0)
                    uiSrv?.NoteDriver(id, creator);
                string r = UiDrive.TypeWithEnter(
                    (op, x) =>
                        Gone() != null || !UiClaudeLive(id)
                            ? UiAgentCore.Fail("refused", "refused: the watcher ended or Claude is not running")
                            : UiPage(op, x),
                    uiGate.Received,
                    a,
                    Thread.Sleep
                );
                bool ok = false;
                try
                {
                    ok = r != null && JsonNode.Parse(r)?["ok"]?.GetValue<bool>() == true;
                }
                catch { }
                UiAudit("new-message s=" + id + (ok ? " ok" : " waiting"));
                if (ok)
                    return;
            }
            UiToast(
                "The first message for session "
                    + id
                    + " was not typed: the session was not ready or is waiting on a question. Open it to answer."
            );
        });
    }

    static bool UiClaudeUnder(int root)
    {
        try
        {
            var all = MemInfo.Snapshot();
            var tree = new HashSet<int>(MemInfo.Tree(root, all));
            return all.Exists(p => p.Id != root && tree.Contains(p.Id) && FirstMessage.IsClaudeProcess(p.Name));
        }
        catch
        {
            return false;
        }
    }

    // Turns one of the three switches. Only the page of the app may ask for it, never the pipe.
    void UiSetCap(string cap, bool on)
    {
        bool was;
        switch (cap)
        {
            case "type":
                was = uiType;
                uiType = on;
                if (!on)
                    uiAnswer = false; // it needs typing
                break;
            case "answer":
                was = uiAnswer;
                uiAnswer = on;
                break;
            case "read":
                was = uiRead;
                uiRead = on;
                break;
            case "system":
                was = uiSystem;
                uiSystem = on;
                break;
            default:
                return;
        }
        UiKeep(cap, on);
        if (was != on)
            UiAudit(cap + " switch " + (on ? "on" : "off") + " (owner)");
    }
}
