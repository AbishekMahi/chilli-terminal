using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Watchers in the window: messages to and from the page (web/watcher-ui.js) and saved runs. The rules are in WatcherCore.cs.
// Powers live only in memory, so closing the window takes them away. The run itself is kept in watchers/runs/<key>.json and
// comes back as "saved", without powers until the user clicks Resume.
partial class MainForm
{
    readonly WatcherHub uiHub = new WatcherHub();
    System.Threading.Timer uiHubTimer;
    long uiHubPosted;
    const int WatcherTickMs = 30000,
        WatcherListDelayMs = 150,
        MaxAskCommand = 4000,
        MaxLoadedRuns = 20,
        LoadedRunDays = 30;

    void WatcherStart(UiAgentHost h)
    {
        h.Hub = uiHub;
        h.SaveSummary = WatcherSaveSummary;
        h.Escalate = (w, s, hash, tool, cat, command) =>
        {
            // Never show a cut or hidden command next to an Approve button.
            bool truncated = (command ?? "").Length > MaxAskCommand || cat == "hidden-text";
            PostLater(
                new
                {
                    t = "watcherAsk",
                    wid = w.Id,
                    name = TextClean.Clean(w.Name, 60),
                    session = s,
                    hash = hash.Split(':')[0],
                    key = hash,
                    approve = WatchRecord.OwnerMayApprove(cat) && !(hash.Contains(':') && (tool == "Create file" || tool == "Edit file")),
                    tool = TextClean.Clean(tool, 60),
                    category = cat,
                    command = truncated
                        ? ""
                        : string.Join("\n", (command ?? "").Split('\n').Select(l => TextClean.Clean(l, MaxAskCommand))),
                    truncated,
                }
            );
        };
        uiHub.OnPause = (w, why) =>
        {
            UiAudit("watcher w=" + w.Id + " paused");
            PostLater(
                new
                {
                    t = "toast",
                    text = "Watcher paused: needs you (" + TextClean.Clean(w.Name, 40) + ": " + TextClean.Clean(why, 160) + ")",
                }
            );
        };
        uiHub.OnChange = w => WatcherPostList();
        uiHub.SessKey = id =>
            sessPid.TryGetValue(id, out int sp) && UiShellIs(id, sp) && uiShell.TryGetValue(id, out var sh)
                ? sh.pid + ":" + sh.start
                : null;
        uiHub.Live = WatcherLive;
        uiHub.FreeMb = WatcherFreeMb;
        uiHub.Store = WatcherStore;
        // Chilli's own reminders obey the switches and the quiet hours, also while they wait to be typed.
        uiHub.OnWake = (w, text) =>
        {
            Func<bool> may = () => uiOn && uiType && !uiHub.InQuiet(w);
            if (!may())
                return;
            UiAudit("watcher w=" + w.Id + " woken");
            UiQueueAgentMessage(w.Root, text, 0, true, may);
        };
        try
        {
            WatcherLoad();
        }
        catch
        {
            uiHub.LoadFailed = true;
            UiAudit("watcher runs not readable: sessions cannot drive others");
        }
        uiHubTimer = new System.Threading.Timer(
            _ =>
            {
                try
                {
                    uiHub.Tick();
                }
                catch { }
            },
            null,
            WatcherTickMs,
            WatcherTickMs
        );
    }

    // ---- Saved runs: {"v":1,"seal":...,"data":{...}} ----
    // The seal ties the data to this account: a file that another program changed can be read but never resumed. A program
    // that runs as the user and knows Chilli could still make a seal, as with the launcher seal.
    const string WatcherSealText = "Chilli.watcher-run.v1";
    static string WatcherRunDir => Path.Combine(WatcherDir, "runs");

    static string WatcherCanon(string key, string data)
    {
        return "chilli-watcher-run|1|" + key + "|" + data;
    }

    void WatcherStore(string key, string data)
    {
        string seal = LauncherSeal.MakeWith(WatcherCanon(key, data), WatcherSealText);
        if (seal == null)
            throw new IOException("no seal");
        string text = "{\"v\":1,\"seal\":\"" + seal + "\",\"data\":" + data + "}";
        if (Encoding.UTF8.GetByteCount(text) > SafeFile.MaxRead)
            throw new IOException("too big"); // never write what cannot be read back
        Directory.CreateDirectory(WatcherRunDir);
        SafeFile.WriteAtomic(Path.Combine(WatcherRunDir, key + ".json"), text);
    }

    // Loads the newest runs. Finished ones only while their "Needs you" list was not read. No file is deleted.
    void WatcherLoad()
    {
        if (!Directory.Exists(WatcherRunDir))
            return;
        var files = new DirectoryInfo(WatcherRunDir)
            .GetFiles("*.json")
            .Where(f => Regex.IsMatch(f.Name, @"^[0-9a-f]{32}\.json$") && f.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-LoadedRunDays))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(MaxLoadedRuns)
            .OrderBy(f => f.LastWriteTimeUtc);
        foreach (var f in files)
            try
            {
                string key = Path.GetFileNameWithoutExtension(f.Name),
                    text = null;
                bool older = false;
                try
                {
                    text = SafeFile.ReadCapped(f.FullName);
                }
                catch { }
                if (text == null || !SafeFile.IsJsonObject(text))
                {
                    // The older copy (.bak) may be read but never resumed.
                    older = true;
                    text = SafeFile.ReadValid(f.FullName, SafeFile.IsJsonObject);
                    if (text == null)
                        continue;
                }
                using (var d = JsonDocument.Parse(text))
                {
                    if (!d.RootElement.TryGetProperty("data", out var dv) || dv.ValueKind != JsonValueKind.Object)
                        continue;
                    string st = dv.TryGetProperty("state", out var sv) && sv.ValueKind == JsonValueKind.String ? sv.GetString() : "";
                    if (
                        (st == "done" || st == "stopped" || st == "expired")
                        && !(dv.TryGetProperty("needs", out var nv) && nv.ValueKind == JsonValueKind.Array && nv.GetArrayLength() > 0)
                    )
                        continue;
                    string seal = d.RootElement.TryGetProperty("seal", out var lv) && lv.ValueKind == JsonValueKind.String
                            ? lv.GetString()
                            : null,
                        raw = dv.GetRawText();
                    var w = uiHub.Restore(key, raw, !older && LauncherSeal.CheckWith(seal, WatcherCanon(key, raw), WatcherSealText));
                    UiAudit("watcher w=" + w.Id + " loaded " + w.State + " (no powers)");
                }
            }
            catch { }
    }

    (int id, string token, DateTime at) watcherOpen;

    // The user clicked Resume on a saved run. It gets its old tab back when Claude still runs there in the same process,
    // else a new tab.
    void WatcherResumeSaved(Watcher w)
    {
        int root = w.Root;
        string k = uiHub.SessKey(root);
        if (k != null && k == w.RootKey && UiClaudeLive(root))
        {
            WatcherResumeNow(w, root, WatcherHub.ResumeText);
            return;
        }
        var b = new byte[16];
        RandomNumberGenerator.Fill(b);
        watcherOpen = (w.Id, Convert.ToHexString(b), DateTime.UtcNow);
        PostLater(
            new
            {
                t = "watcherOpen",
                id = w.Id,
                token = watcherOpen.token,
                cwd = w.Roots[0],
            }
        );
    }

    void WatcherResumeNow(Watcher w, int root, string text)
    {
        if (!uiHub.ResumeSaved(w, root, out var adopted))
        {
            PostLater(new { t = "toast", text = "The watcher was not resumed" });
            return;
        }
        foreach (int id in adopted)
            uiCreators.Set(id, root); // the same processes as before, so this run steers them again
        UiAudit("watcher w=" + w.Id + " resumed after a restart s=" + root + " workers=" + adopted.Count + " (owner)");
        UiQueueAgentMessage(root, text, 0, true);
        if (!(uiOn && uiType && uiAnswer && uiRead))
            PostLater(
                new
                {
                    t = "toast",
                    text = "The watcher is back, but it needs the switches in Settings > System: control, type, answer and read",
                }
            );
        WatcherPostList();
    }

#if !MAC
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MemStatus
    {
        public uint len,
            load;
        public ulong total,
            avail,
            pageTotal,
            pageAvail,
            virtTotal,
            virtAvail,
            ext;
    }

    [System.Runtime.InteropServices.DllImport("kernel32")]
    static extern bool GlobalMemoryStatusEx(ref MemStatus m);

    static int WatcherFreeMb()
    {
        var m = new MemStatus { len = 64 };
        return GlobalMemoryStatusEx(ref m) ? (int)Math.Min(int.MaxValue, m.avail >> 20) : -1;
    }
#else
    static int WatcherFreeMb()
    {
        return MacNative.FreeMb();
    }
#endif

    // Does Claude still run in this worker? False only when that is certain: whatever cannot be read counts as running.
    bool WatcherLive(int id)
    {
        if (!sessPid.TryGetValue(id, out int root) || !UiShellIs(id, root))
            return true; // SessionClosed removes a closed session
        var all = MemInfo.Snapshot();
        if (!all.Any(p => p.Id == root))
            return true;
        var tree = new HashSet<int>(MemInfo.Tree(root, all));
        foreach (var p in all)
            if (p.Id != root && tree.Contains(p.Id) && FirstMessage.IsClaudeProcess(p.Name))
            {
                if (!p.Name.Equals("node.exe", StringComparison.OrdinalIgnoreCase))
                    return true;
                string c = UiCommandLine(p.Id);
                if (c == null || UiDrive.IsClaudeNode(c))
                    return true;
            }
        return false;
    }

    // Sends the list to the panel: names, states, counters and the log, never typed text. Of several calls only the last sends.
    void WatcherPostList()
    {
        long n = Interlocked.Increment(ref uiHubPosted);
        Task.Delay(WatcherListDelayMs)
            .ContinueWith(_ =>
            {
                if (n != Interlocked.Read(ref uiHubPosted))
                    return;
                var now = DateTime.UtcNow;
                var list = new List<object>();
                foreach (var w in uiHub.All().OrderBy(x => x.Id))
                    list.Add(
                        new
                        {
                            info = uiHub.InfoOf(w, now),
                            tasks = uiHub.TasksFor(w),
                            needs = uiHub.NeedsFor(w),
                            log = uiHub.LogTail(w, 40),
                            summary = w.Summary != null ? TextClean.Clean(w.Summary, 400) : null,
                            summaryPath = w.SummaryPath,
                        }
                    );
                PostLater(
                    new
                    {
                        t = "watcherList",
                        list,
                        active = uiHub.AnyActive || uiHub.All().Any(x => x.State == "paused"),
                        autoWorkers = WatcherHub.AutoWorkers(WatcherFreeMb()),
                    }
                );
            });
    }

    static string WatcherDir => Path.Combine(Profile.LocalDir, "watchers");

    string WatcherSaveSummary(Watcher w, string text)
    {
        Directory.CreateDirectory(WatcherDir);
        string safe = Regex.Replace(TextClean.Clean(w.Name, 40), @"[^A-Za-z0-9_-]+", "-").Trim('-');
        if (safe.Length == 0)
            safe = "watcher";
        string f = Path.Combine(WatcherDir, safe + "-" + DateTime.Now.ToString("yyyy-MM-dd-HHmm") + ".md");
        File.WriteAllText(
            f,
            "# Watcher summary: "
                + TextClean.Clean(w.Name, 80)
                + "\r\n\r\n"
                + DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                + ", "
                + w.Ops
                + " actions, autonomy "
                + w.Autonomy
                + (w.DryRun ? " (dry run)" : "")
                + "\r\n\r\n"
                + text.Replace("\r\n", "\n").Replace("\n", "\r\n")
                + "\r\n"
        );
        UiAudit("watcher w=" + w.Id + " done len=" + text.Length);
        return f;
    }

    // Messages from Chilli's own page. Starting a watcher needs the ticket of its confirmation dialog.
    void OnWatcherMsg(JsonElement r)
    {
        if (!uiMsgFromApp)
        {
            UiAudit("watcher message refused (not the app page)");
            return;
        }
        string t = r.GetProperty("t").GetString();
        int N(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int x) ? x : 0;
        }
        string S(string k, int max)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
                ? (v.GetString().Length > max ? null : v.GetString())
                : null;
        }
        bool B(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        }
        List<int> Ids(string k)
        {
            var l = new List<int>();
            if (r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array)
                foreach (var x in v.EnumerateArray())
                    if (x.TryGetInt32(out int i) && i > 0 && l.Count < 200)
                        l.Add(i);
            return l;
        }
        List<string> Strs(string k)
        {
            var l = new List<string>();
            if (r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array)
                foreach (var x in v.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String && l.Count < 50)
                        l.Add(x.GetString());
            return l;
        }
        switch (t)
        {
            case "watcherStart":
            {
                if (!UiTakeNonce("watcher", S("nonce", 64) ?? ""))
                {
                    UiAudit("watcher start refused (no consent ticket)");
                    PostLater(new { t = "toast", text = "The watcher was not started (the confirmation expired): try again" });
                    return;
                }
                if (S("autonomy", 20) == Watcher.Own && !B("ack"))
                {
                    UiAudit("watcher start refused (the sentence about changed code was not ticked)");
                    PostLater(new { t = "toast", text = "The watcher was not started: tick the sentence about changed code first" });
                    return;
                }
                int root = N("root");
                string msg = S("message", FirstMessage.Max),
                    why = msg == null ? "the brief is empty or too long" : FirstMessage.Problem(msg);
                if (MachineIds.Is(root) || MachineIds.Any(Ids("scope")))
                    why = "tabs on other machines cannot be watched";
                if (root <= 0 || why != null)
                {
                    PostLater(new { t = "toast", text = "The watcher was not started: " + (why ?? "no tab") });
                    return;
                }
                var roots = new List<string>();
                foreach (var p in Strs("roots"))
                    if (SafePath.IsLocalDrivePath(p) && UiAgentCore.FixedDrive(p) && Directory.Exists(p))
                        roots.Add(Path.GetFullPath(p));
                if (roots.Count == 0)
                {
                    PostLater(new { t = "toast", text = "The watcher was not started: give it at least one folder on a local disk" });
                    return;
                }
                double hours = r.TryGetProperty("hours", out var hv) && hv.ValueKind == JsonValueKind.Number ? hv.GetDouble() : 8;
                Watcher w;
                try
                {
                    w = uiHub.Create(
                        TextClean.Clean(S("name", 200) ?? "watcher", 60).Trim(),
                        root,
                        S("autonomy", 20),
                        B("dry"),
                        S("scopeMode", 20),
                        Ids("scope"),
                        roots,
                        Strs("unticked"),
                        hours,
                        N("maxOps"),
                        r.TryGetProperty("quietFrom", out _) ? N("quietFrom") - 1 : -1,
                        r.TryGetProperty("quietTo", out _) ? N("quietTo") - 1 : -1,
                        msg,
                        N("workers"),
                        B("share")
                    );
                }
                catch (Exception ex)
                {
                    PostLater(new { t = "toast", text = "The watcher was not started: " + TextClean.Clean(ex.Message, 120) });
                    return;
                }
                UiAudit(
                    "watcher w="
                        + w.Id
                        + " start s="
                        + root
                        + " autonomy="
                        + w.Autonomy
                        + (w.DryRun ? " dry" : "")
                        + " scope="
                        + w.ScopeMode
                        + " n="
                        + w.Scope.Count
                        + " (owner)"
                );
                // Notes the state of the code when the user starts the run.
                if (w.Autonomy == "safe")
                    Task.Run(() =>
                    {
                        foreach (var p in roots)
                        {
                            var (top, print) = UiTree(p);
                            w.TreeSeen(top, print, true);
                        }
                    });
                if (r.TryGetProperty("tasks", out var tl) && tl.ValueKind == JsonValueKind.Array)
                    foreach (var x in tl.EnumerateArray().Take(WatcherHub.MaxTasks))
                    {
                        string V(string k)
                        {
                            return
                                x.ValueKind == JsonValueKind.Object && x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
                                ? v.GetString()
                                : "";
                        }
                        string bad = uiHub.AddTask(w, V("title"), V("check"), out _);
                        if (bad != null)
                            PostLater(new { t = "toast", text = "A task was not added: " + bad });
                    }
                UiQueueAgentMessage(root, msg, 0, true); // the brief is typed once Claude runs
                WatcherPostList();
                return;
            }
            case "watcherCtl":
            {
                var w = uiHub.Get(N("id"));
                if (w == null)
                    return;
                string act = S("action", 20);
                if (act == "stop")
                    uiHub.End(w, "stopped", "stopped by the owner");
                else if (act == "pause")
                {
                    uiHub.Pause(w, "paused by the owner");
                    if (w.PauseKind == "usage")
                        uiHub.KeepPaused(w); // a pause for the plan limit that came first must not resume by itself
                }
                else if (act == "keep")
                    uiHub.KeepPaused(w);
                else if (act == "read")
                    uiHub.ClearNeeds(w);
                else if (act == "resume" && w.State == "saved")
                    WatcherResumeSaved(w);
                else if (act == "resume")
                {
                    if (uiHub.Resume(w) && w.Unattended)
                        uiHub.OnWake(w, WatcherHub.WakeText);
                }
                else if (act == "extend")
                    uiHub.Extend(w, 2);
                UiAudit("watcher w=" + w.Id + " " + (act ?? "?") + " (owner)");
                WatcherPostList();
                return;
            }
            case "watcherHello":
                WatcherPostList();
                return;
            case "watcherResumed": // the page opened the Claude tab this window asked for; the token works once, for 60 seconds
            {
                var o = watcherOpen;
                watcherOpen = default;
                var w = uiHub.Get(N("id"));
                int root = N("root");
                if (
                    w == null
                    || o.token == null
                    || o.id != w.Id
                    || o.token != S("token", 64)
                    || DateTime.UtcNow - o.at > TimeSpan.FromSeconds(60)
                    || root <= 0
                )
                {
                    UiAudit("watcher resume refused (no ticket)");
                    return;
                }
                string msg = w.Brief + "\n\n" + WatcherHub.ResumeText;
                if (msg.Length > FirstMessage.Max)
                    msg = w.Brief.Substring(0, FirstMessage.Max - WatcherHub.ResumeText.Length - 2) + "\n\n" + WatcherHub.ResumeText;
                WatcherResumeNow(w, root, msg);
                return;
            }
            case "watcherAskGone":
            {
                string gk = S("key", 140);
                if (gk != null)
                    uiHub.AskGone(N("wid"), N("session"), gk);
                return;
            }
            case "watcherDecide": // the user clicked Approve or Deny on an escalated question
            {
                string hash = S("key", 140);
                if (hash == null || N("session") <= 0)
                    return;
                uiHub.OwnerDecided(N("wid"), N("session"), hash, B("yes"));
                UiAudit("watcher decide s=" + N("session") + " " + (B("yes") ? "approve" : "deny") + " (owner)");
                return;
            }
            case "watcherState":
            {
                int id = N("id");
                string st = S("state", 12);
                if (id > 0 && !MachineIds.Is(id) && (st == "idle" || st == "busy" || st == "asking" || st == "ended"))
                    uiHub.State(id, st);
                return;
            }
            case "watcherUsage":
            {
                if (r.TryGetProperty("five", out var fv) && fv.ValueKind == JsonValueKind.Number)
                    uiHub.SetUsage(
                        Math.Max(0, Math.Min(100, fv.GetDouble())),
                        r.TryGetProperty("resets", out var rv) && rv.ValueKind == JsonValueKind.Number ? rv.GetDouble() : 0
                    );
                else
                    uiHub.SetUsage(null, 0);
                return;
            }
            case "promptSample": // the user saves a real question as a test sample; the page masked its text
            {
                string text = S("text", 64 * 1024),
                    kind = S("kind", 10) == "tool" ? "tool" : "other";
                if (string.IsNullOrWhiteSpace(text))
                    return;
                string d = Path.Combine(Profile.LocalDir, "prompt-samples");
                Directory.CreateDirectory(d);
                string readme = Path.Combine(d, "README.txt");
                if (!File.Exists(readme))
                    File.WriteAllText(
                        readme,
                        "Real Claude Code questions you saved (palette: Save the current prompt as a test sample). Hand these files to the tests: copy them into tests\\fixtures\\real-prompts\\ (see the README there). Secrets were masked; check before sharing.\r\n"
                    );
                int n = Directory.GetFiles(d, DateTime.Now.ToString("yyyy-MM-dd") + "-*.txt").Length + 1;
                string f = Path.Combine(d, DateTime.Now.ToString("yyyy-MM-dd") + "-" + n + "." + kind + ".txt");
                File.WriteAllText(f, text.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n");
                UiAudit("prompt sample saved len=" + text.Length + " (owner)");
                PostLater(new { t = "toast", text = "Saved as a test sample: " + Path.GetFileName(f) + " (in " + d + ")" });
                return;
            }
        }
    }
}
