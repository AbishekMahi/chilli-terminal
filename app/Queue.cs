using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

// The window part of the task queue and of "continue after the reset" (rules in web/queue-model.js, page in web/queue.js).
// Only Chilli's own page may ask; no pipe, command line or agent reaches it.
//   queueLoad, queueSave  the lists in <RoamingDir>/queue.dat, encrypted for this user account
//   queueWho              which agent runs in the session now
//   queueSend             types one text for which the page holds a ticket, then Enter as a call of its own
//   queueTimer            a tick each second while a list runs, because timers of a hidden page are slow
partial class MainForm
{
    const int QueueTickMs = 1000,
        MinTicket = 16,
        MaxTicket = 64,
        LateTries = 16,
        LateTryMs = 500;

    static string QueuePath => Path.Combine(Profile.RoamingDir, "queue.dat");
    readonly object queueLock = new object();
    Timer queueTimer;
    int queueTickBusy;
    volatile bool queueSaved; // false: the file is older than the lists on the screen, so nothing is sent, because it could go out twice

    void OnQueueMsg(string t, JsonElement r)
    {
        if (!uiMsgFromApp)
        {
            UiAudit("queue message refused (not the app page)");
            return;
        }
        string S(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        int id = r.TryGetProperty("id", out var iv) && iv.ValueKind == JsonValueKind.Number && iv.TryGetInt32(out int ii) ? ii : 0;
        switch (t)
        {
            case "queueLoad":
                Post("{\"t\":\"queueData\",\"data\":" + JsonSerializer.Serialize(QueueRead()) + "}");
                break;
            case "queueSave":
                queueSaved = QueueWriteFile(S("data"));
                if (!queueSaved)
                    Post("{\"t\":\"queueSaveFailed\"}");
                break;
            case "queueTimer":
                queueTimer?.Dispose();
                queueTimer = null;
                if (r.TryGetProperty("on", out var on) && on.ValueKind == JsonValueKind.True)
                    queueTimer = new Timer(_ => QueueTick(), null, QueueTickMs, QueueTickMs);
                break;
            case "queueWho":
                // the page takes only the answer to its newest question
                int seq = r.TryGetProperty("seq", out var sv) && sv.ValueKind == JsonValueKind.Number && sv.TryGetInt32(out int n) ? n : 0;
                Task.Run(() =>
                {
                    var (agent, ses) = QueueWho(id);
                    PostLater(
                        new
                        {
                            t = "queueWho",
                            id,
                            seq,
                            agent,
                            ses,
                        }
                    );
                });
                break;
            case "queueSend":
            {
                string token = S("token"),
                    text = S("text"),
                    agent = S("agent"),
                    run = S("run");
                Task.Run(() => QueueSend(id, token, text, agent, run));
                break;
            }
        }
    }

    void QueueTick()
    {
        if (closing || Interlocked.Exchange(ref queueTickBusy, 1) == 1)
            return;
        try
        {
            BeginInvoke(
                new Action(() =>
                {
                    queueTickBusy = 0;
                    if (!closing)
                        Post("{\"t\":\"queueTick\"}");
                })
            );
        }
        catch
        {
            queueTickBusy = 0;
        }
    }

    // The agent that runs in a session, and the name of this run: the shell and the agent program, each by id and start time.
    // A tab id can come back for another program and a shell outlives its agent; these cannot. "" = none or not known, and
    // then "continue after the reset" sends nothing.
    (string agent, string run) QueueWho(int id)
    {
        string agent = "";
        try
        {
            if (!sessPid.TryGetValue(id, out int root) || !UiShellIs(id, root))
                return ("", "");
            agent = QueueCore.AgentOf(root, UiProcessList(), UiCommandLine, out int process);
            return (agent, agent.Length > 0 && process > 0 ? QueueStamp(root) + "." + QueueStamp(process) : "");
        }
        catch
        {
            return (agent, ""); // it has ended
        }
    }

    static string QueueStamp(int process)
    {
        using var p = Process.GetProcessById(process);
        return process + "." + new DateTimeOffset(p.StartTime.ToUniversalTime()).ToUnixTimeSeconds();
    }

    static bool QueueDrawnLate(string res)
    {
        return res != null && res.Contains("typed but") && (res.Contains("not drawn") || res.Contains("cannot read"));
    }

    void QueueSend(int id, string token, string text, string agent, string run)
    {
        string why = QueueCore.Problem(text);
        bool ok = false;
        if (why == null && (id <= 0 || token.Length < MinTicket || token.Length > MaxTicket || !QueueCore.Known(agent)))
            why = "bad request";
        if (why == null && !queueSaved)
            why = "the list could not be saved";
        if (why == null)
        {
            var a = new JsonObject
            {
                ["session"] = id,
                ["text"] = text,
                ["enter"] = true,
                ["owner"] = true,
                ["seq"] = uiGate.Received(id),
            };
            Func<string, JsonObject, string> press = (op, x) =>
            {
                var now = QueueWho(id);
                if (now.agent != agent)
                    return UiAgentCore.Fail("refused", "refused: the agent is not running in that session");
                if (run.Length > 0 && now.run != run)
                    return UiAgentCore.Fail("refused", "refused: another run is in that session now");
                x["queue"] = token;
                return UiPage(op, x);
            };
            try
            {
                string res = UiDrive.TypeWithEnter(press, uiGate.Received, a, Thread.Sleep);
                // On a busy PC the text can be typed but not yet on the screen. The page checks everything again at each try.
                for (int i = 0; i < LateTries && QueueDrawnLate(res); i++)
                {
                    Thread.Sleep(LateTryMs);
                    res = press(
                        "enter",
                        new JsonObject
                        {
                            ["session"] = id,
                            ["owner"] = true,
                            ["seq"] = uiGate.Received(id),
                        }
                    );
                }
                var n = res == null ? null : JsonNode.Parse(res);
                ok = n?["ok"]?.GetValue<bool>() == true && n["data"]?["enter"]?.GetValue<bool>() == true;
                if (!ok)
                    why = n?["message"] is JsonValue mv && mv.TryGetValue(out string ms) ? ms : "the window did not answer";
            }
            catch
            {
                ok = false;
                why = "it could not be typed";
            }
        }
        UiAudit("queue-send s=" + id + " len=" + (text ?? "").Length + (ok ? " ok" : " not sent"));
        PostLater(
            new
            {
                t = "queueSent",
                id,
                token,
                ok,
                why = TextClean.Clean(why ?? "", 160),
            }
        );
    }

    // The saved lists as JSON text, or "" when there are none or this user account cannot read them.
    string QueueRead()
    {
        foreach (var p in new[] { QueuePath, QueuePath + ".bak" })
            try
            {
                string b = SafeFile.ReadCapped(p);
                if (b == null)
                    continue;
                string j = Encoding.UTF8.GetString(WorkspaceStore.Unprotect(Convert.FromBase64String(b)));
                if (SafeFile.IsJsonObject(j))
                    return j;
            }
            catch { }
        return "";
    }

    bool QueueWriteFile(string json)
    {
        try
        {
            if (json.Length > QueueCore.MaxSave * 4 || !SafeFile.IsJsonObject(json))
                return false;
            byte[] raw = Encoding.UTF8.GetBytes(json);
            if (raw.Length > QueueCore.MaxSave)
                return false; // as base64 it stays under SafeFile.MaxRead
            lock (queueLock)
            {
                Directory.CreateDirectory(Profile.RoamingDir);
                SafeFile.WriteAtomic(QueuePath, Convert.ToBase64String(WorkspaceStore.Protect(raw)));
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
