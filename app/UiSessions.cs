using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// The connection to the session host: connecting and reconnecting, the frames that arrive, and output on its way to the page.
partial class MainForm
{
    const int FlushDelayMs = 6, // output that arrives within this time goes to the page as one message
        RestoreWaitMs = 4000,
        LostResetMinutes = 10,
        MaxLost = 3,
        MaxAgentNames = 40;

    // kind of frame, session, text
    readonly ConcurrentQueue<Tuple<char, int, string>> outQ = new ConcurrentQueue<Tuple<char, int, string>>();
    readonly Timer flushTimer;
    int flushQueued;
    readonly ConcurrentDictionary<int, int> sessPid = new ConcurrentDictionary<int, int>(); // session -> process id of its shell
    bool connected,
        reconnecting;
    int lostCount;
    DateTime lostSince = DateTime.MinValue;
    readonly ReloadLimit reloads = new ReloadLimit();
    string reloadNote; // said once the loaded page has its tabs again
    const string PageStuck =
        "The part of Chilli that draws the window stops again and again. Close Chilli and open it again. Your sessions keep running.";

    // ---------------- the page's process ended ----------------
    // True = load the page again: the sessions are in the session host and come back by themselves. False = it ended too often.
    bool PageGone()
    {
        uiAsk.MarkAllUnknown();
        if (dirtyN > 0)
            reloadNote = "The window had to be loaded again. Changes in the editor that were not saved are lost.";
        dirtyN = 0;
        if (!reloads.Allow(Environment.TickCount64))
        {
            CrashLog.Note("page engine: not loaded again, it ended too often");
            quitOk = true; // a dead page cannot ask before the window closes
            return false;
        }
        ready = restored = reconnecting = false;
        return true;
    }

    // ---------------- connecting ----------------
    // Called once the page is loaded: the session host sends its list, the page brings the saved tabs back.
    async Task ConnectSessions()
    {
        if (connected)
        {
            // the page was loaded again; without a client, reconnecting is under way and asks itself
            if (client != null)
            {
                PostHostInfo(client);
                client.Send('L', 0, "");
            }
            return;
        }
        connected = true;
        client = await connectTask;
        if (client == null)
        {
            PostToast("Could not start the part of Chilli that keeps sessions running" + HostError());
            TakePending();
            return;
        }
        HookClient(client);
        await Task.Delay(RestoreWaitMs);
        if (!restored)
            TakePending(); // the list never came: carry on without it
    }

    void TakePending()
    {
        restored = true;
        foreach (var request in pending)
            HandleReq(request, true);
        pending.Clear();
        SessionsRestored();
    }

    // Mac: questions about handed files waited for this (app-mac/MacDefault.cs)
    partial void SessionsRestored();

    static string HostError()
    {
        return DaemonClient.LastError != null ? ": " + DaemonClient.LastError : "";
    }

    void HookClient(DaemonClient c)
    {
        PostHostInfo(c);
        c.Received += OnDaemonFrame;
        c.Lost += () =>
        {
            UiHostLost(); // what was known about every session is unknown until it is attached again
            OnUi(() => OnDaemonLost(c));
        };
        c.Start();
        uiGate.HostUp();
        c.Send('L', 0, "");
    }

    // The session host ended (a crash, the Task Manager). Connect again, starting a new one only if none runs; the page then
    // attaches the sessions that are still alive and starts the lost ones again.
    async void OnDaemonLost(DaemonClient dead)
    {
        if (closing || client != dead)
            return;
        client = null;
        if ((DateTime.UtcNow - lostSince).TotalMinutes > LostResetMinutes)
        {
            lostSince = DateTime.UtcNow;
            lostCount = 0;
        }
        if (++lostCount > MaxLost)
        {
            PostToast("The part of Chilli that keeps sessions running stops again and again. Close and reopen Chilli.");
            return;
        }
        PostToast("The part of Chilli that keeps sessions running stopped. Reconnecting...");
        for (int i = 0; i < 3 && !closing; i++)
        {
            await Task.Delay(i == 0 ? 300 : 2000 * i);
            if (closing)
                return;
            var c = await Task.Run(() => DaemonClient.ConnectOrStart(exePath));
            if (c != null)
            {
                client = c;
                reconnecting = true;
                HookClient(c);
                return;
            }
        }
        PostToast("Could not restart the part of Chilli that keeps sessions running" + HostError() + ". Close and reopen Chilli.");
    }

    // ---------------- frames from the session host (its reader thread) ----------------
    void OnDaemonFrame(byte type, int id, byte[] payload)
    {
        UiFrameIn((char)type, id); // counted before the frame is queued, so "read up to here" is never too high
        switch ((char)type)
        {
            case 'O': // output
                lastOutTick[id] = Environment.TickCount64;
                AwakeOutput(id);
                Enqueue('O', id, Encoding.UTF8.GetString(payload));
                break;
            case 'Y': // a piece of the history
                Enqueue('Y', id, Encoding.UTF8.GetString(payload));
                break;
            case 'Z': // the history is complete
                Enqueue('Z', id, "");
                break;
            case 'E':
                awake.Ended(id);
                Enqueue('E', id, Encoding.UTF8.GetString(payload));
                break;
            case 'N':
                OnSessionStarted(id, payload);
                break;
            case 'W':
                OnSessionMade(id, payload);
                break;
            case 'S':
                OnSessionList(Encoding.UTF8.GetString(payload));
                break;
        }
    }

    void OnSessionStarted(int id, byte[] payload)
    {
        using (var d = JsonDocument.Parse(payload))
        {
            var r = d.RootElement;
            if (!IsTrue(r, "key"))
                keys.Forget(id); // the shell did not get it, so none is asked for
            if (r.GetProperty("ok").GetBoolean())
            {
                SetShell(id, r);
                return;
            }
            string error = r.TryGetProperty("error", out var e) ? e.GetString() : "failed";
            Enqueue('E', id, JsonSerializer.Serialize(new { code = -1, error }));
        }
    }

    void SetShell(int id, JsonElement r)
    {
        if (!r.TryGetProperty("pid", out var v) || !v.TryGetInt32(out int pid) || pid <= 0)
            return;
        sessPid[id] = pid;
        UiShellSeen(id, pid);
    }

    // chilli-cli started a session: it gets a tab, and agents may not type into it until the user has touched it
    void OnSessionMade(int id, byte[] payload)
    {
        JsonElement made = default;
        try
        {
            made = JsonSerializer.Deserialize<JsonElement>(payload);
            UiNoteStart(id, TextOrNull(made, "cwd"), TextOrNull(made, "inst"));
            SetShell(id, made);
        }
        catch { } // not readable: no tab, but the marks below still count
        UiMarkMade(id);
        ForgetTabAgent(id); // a number used before: what was known about it is not this session's
        OnUi(() =>
        {
            try
            {
                PostNow(
                    new
                    {
                        t = "adopt",
                        id,
                        kind = made.GetProperty("kind").GetString(),
                        cwd = made.GetProperty("cwd").GetString(),
                        name = made.GetProperty("name").GetString(),
                    }
                );
            }
            catch { }
            UiPostMade(); // after the tab exists: the page marks it as made by an agent
        });
    }

    static string TextOrNull(JsonElement r, string key)
    {
        return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    void OnSessionList(string json)
    {
        KeepKnown(json);
        OnUi(() =>
        {
            Post(
                "{\"t\":\"sessions\",\"list\":" + json + ",\"saved\":" + SavedTabsJson() + (reconnecting ? ",\"reconnect\":true" : "") + "}"
            );
            reconnecting = false;
            TakePending();
            if (reloadNote != null)
                PostToast(reloadNote);
            reloadNote = null;
        });
    }

    // What the window knows about sessions (start folder, touched by the user) stays only for those that live or are saved.
    // If one of the two lists cannot be read, nothing is changed.
    void KeepKnown(string json)
    {
        var live = new HashSet<int>();
        var fromCli = new HashSet<int>();
        var instances = new Dictionary<int, string>();
        var saved = new HashSet<int>();
        try
        {
            using (var d = JsonDocument.Parse(json))
                foreach (var s in d.RootElement.EnumerateArray())
                {
                    int id = s.GetProperty("id").GetInt32();
                    bool alive = !s.TryGetProperty("alive", out var a) || a.ValueKind != JsonValueKind.False;
                    if (alive)
                    {
                        live.Add(id);
                        if (IsTrue(s, "from_cli"))
                            fromCli.Add(id);
                        if (TextOrNull(s, "inst") is string instance)
                            instances[id] = instance;
                        SetShell(id, s); // the number of an ended shell may belong to another program by now
                    }
                }
            using (var d = JsonDocument.Parse(SavedTabsJson()))
                foreach (var tab in d.RootElement.EnumerateArray())
                    if (tab.TryGetProperty("id", out var v) && v.TryGetInt32(out int id))
                        saved.Add(id);
        }
        catch
        {
            return;
        }
        UiPrune(live, saved, fromCli, instances);
    }

    // ---------------- to the page ----------------
    void Enqueue(char kind, int id, string text)
    {
        outQ.Enqueue(Tuple.Create(kind, id, text));
        Schedule();
    }

    void Schedule()
    {
        if (Interlocked.Exchange(ref flushQueued, 1) == 0)
            flushTimer.Change(FlushDelayMs, Timeout.Infinite);
    }

    // sends everything that waits, in order; pieces of output that belong together become one message
    void Flush()
    {
        Interlocked.Exchange(ref flushQueued, 0);
        char kind = '\0';
        int id = -1;
        var pieces = new List<string>(); // joined once, so a block of output is not copied more often than needed
        var written = new HashSet<int>();
        void Send()
        {
            if (pieces.Count > 0)
                Post(string.Concat(pieces.ToArray()));
            pieces.Clear();
            kind = '\0';
        }
        while (outQ.TryDequeue(out var it))
        {
            if (it.Item1 == 'O' || it.Item1 == 'Y')
            {
                UiFramePosted(it.Item2);
                written.Add(it.Item2);
                if (kind != it.Item1 || id != it.Item2)
                {
                    Send();
                    kind = it.Item1;
                    id = it.Item2;
                    pieces.Add(kind + id.ToString() + "\n");
                }
                pieces.Add(it.Item3);
                continue;
            }
            Send();
            if (it.Item1 == 'm')
                Post(it.Item3); // the state of a machine tab, in order with its output
            else if (it.Item1 == 'Z')
                Post("Z" + it.Item2 + "\n");
            else if (it.Item1 == 'E')
                PostExit(it.Item2, it.Item3);
        }
        Send();
        if (written.Count > 0)
            UiPostSeqs(written); // after the data: how many frames of each session the page has now
    }

    void PostExit(int id, string json)
    {
        using (var d = JsonDocument.Parse(json))
        {
            int code = d.RootElement.GetProperty("code").GetInt32();
            string error = d.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
            if (error == null)
                PostNow(
                    new
                    {
                        t = "exit",
                        id,
                        code,
                    }
                );
            else
                PostNow(
                    new
                    {
                        t = "exit",
                        id,
                        code,
                        error,
                    }
                );
        }
    }

    // ---------------- messages from the page ----------------
    void CloseSession(int id)
    {
        LocalForget(id);
        awake.Ended(id);
        UiSessionClosed(id);
        client?.Send('K', id, "");
        ForgetTranscript(id);
        ForgetSid(id);
    }

    // In which sessions does Claude, or another known agent, run now? A shell where the user typed `claude` is then shown as a
    // Claude tab. "solo" are those where nothing else runs beside the agent.
    void FindAgents(JsonElement r)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Strings(r, "names"))
            if (names.Count < MaxAgentNames && Regex.IsMatch(name, @"^[\w.+-]{1,40}\.exe\z"))
                names.Add(name);
        int rid = r.TryGetProperty("rid", out var v) && v.TryGetInt32(out int n) ? n : 0;
        Task.Run(() =>
        {
            var all = MemInfo.Snapshot();
            var ids = new List<int>();
            var solo = new List<int>();
            var agents = new Dictionary<string, string>();
            foreach (var session in sessPid)
            {
                var tree = new HashSet<int>(MemInfo.Tree(session.Value, all));
                var programs = all.FindAll(p => tree.Contains(p.Id));
                if (programs.Exists(p => p.Name.Equals("claude.exe", StringComparison.OrdinalIgnoreCase)))
                    ids.Add(session.Key);
                int at = programs.FindIndex(p => names.Contains(p.Name));
                if (at < 0)
                    continue;
                agents[session.Key.ToString()] = programs[at].Name.ToLowerInvariant();
                if (MemInfo.Alone(session.Value, programs[at].Id, all))
                    solo.Add(session.Key);
            }
            bool resave = FindCodex(all); // the page sends its tabs again when a conversation changed
            PostLater(
                new
                {
                    t = "kinds",
                    ids,
                    solo,
                    rid,
                    agents,
                    resave,
                }
            );
        });
    }
}
