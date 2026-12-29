using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The window part of launchers that start by themselves (rules in ScheduleCore.cs, page in web/schedule.js). Only Chilli's own
// page may ask; no pipe, command line, config file or agent reaches it.
//   schedLoad                      the list, from <RoamingDir>/schedules.dat, encrypted for this user account
//   schedPut, schedDrop, schedPause   the user changed it in the settings
//   schedTake                      the page wants to start one: answered once for each time, after it was saved
//   schedMark                      what became of it
//   schedTimer                     one timer to the next time; none while nothing is planned
partial class MainForm
{
    // A timer stands still while the computer sleeps and knows nothing of a changed clock, so a long wait is made in parts.
    const int SchedLookMs = 60000;

    static string SchedulePath => Path.Combine(Profile.RoamingDir, "schedules.dat");
    readonly object schedLock = new object();
    Task schedWork = Task.CompletedTask; // one after the other, in the order of the page
    ScheduleCore sched;
    Timer schedTimer;
    long schedAt;
    volatile string schedAllowed; // the settings for which the last start was allowed

    void OnScheduleMsg(string t, JsonElement r)
    {
        if (!uiMsgFromApp)
        {
            UiAudit("schedule message refused (not the app page)");
            return;
        }
        if (t == "schedTimer")
        {
            Interlocked.Exchange(ref schedAt, SchedLong(r, "at"));
            schedTimer?.Dispose();
            schedTimer = null;
            if (SchedLong(r, "at") > 0)
                schedTimer = new Timer(_ => SchedLook(), null, SchedWait(), Timeout.Infinite);
            return;
        }
        var copy = r.Clone(); // the message ends before the work does
        var with = SchedSetup();
        lock (schedLock)
            schedWork = schedWork.ContinueWith(_ => SchedDo(t, copy, with), TaskScheduler.Default);
    }

    ScheduleCore.Setup SchedSetup()
    {
        return new ScheduleCore.Setup
        {
            Command = CfgStr("claude.command", "claude"),
            Args = CfgStr("claude.args", ""),
            Shell = CfgStr("shell", "auto"),
            Folder = CfgStr("startDir", "~"),
        };
    }

    // Between the answer to the page and the start the settings could change once more.
    bool SchedStillAllowed(JsonElement r, int id, string folder)
    {
        if (!IsTrue(r, "byItself"))
            return true;
        string why =
            SchedSetup().Text != schedAllowed ? "The settings changed at this moment, so nothing was started."
            : Str(r, "kind") != "shell" && SchedFolderSkips(folder)
                ? "The settings of Claude for this folder switch off the permission questions, so it needs your click."
            : null;
        if (why == null)
            return true;
        Enqueue('E', id, JsonSerializer.Serialize(new { code = -1, error = why }));
        return false;
    }

    // An agent can write these files, and Claude reads them at its start.
    static bool SchedFolderSkips(string folder)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (string file in new[] { Path.Combine(folder, ".claude", "settings.json"), Path.Combine(folder, ".claude", "settings.local.json"), Path.Combine(home, ".claude", "settings.json") })
            try
            {
                // it can be anything that has this name, also something that never ends
                if (!File.Exists(file))
                    continue;
                var read = Task.Run(() => SchedStart(file));
                if (!read.Wait(SettingsMs) || read.Result == null || ScheduleCore.FileSkips(read.Result))
                    return true;
            }
            catch (AggregateException) { } // Claude cannot read it either
        return false;
    }

    // null = too long
    static string SchedStart(string file)
    {
        using (var f = new StreamReader(file))
        {
            var text = new char[MaxClaudeSettings + 1];
            int n = f.ReadBlock(text, 0, text.Length);
            return n > MaxClaudeSettings ? null : new string(text, 0, n);
        }
    }

    const int MaxClaudeSettings = 1 << 20,
        SettingsMs = 2000;

    // Its number means another session from now on.
    void SchedSessionGone(int id)
    {
        lock (schedLock)
            schedWork = schedWork.ContinueWith(
                _ =>
                {
                    if (sched == null && !File.Exists(SchedulePath) && !File.Exists(SchedulePath + ".bak"))
                        return;
                    sched = sched ?? SchedRead();
                    string before = sched.Write();
                    sched.Gone(id);
                    string after = sched.Write();
                    if (after != before)
                        SchedWrite(after); // not saved: a session too many counts as open, which only starts less
                },
                TaskScheduler.Default
            );
    }

    static long SchedLong(JsonElement r, string k)
    {
        return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;
    }

    static long SchedNow()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    int SchedWait()
    {
        return (int)Math.Clamp(Interlocked.Read(ref schedAt) - SchedNow(), 50, SchedLookMs);
    }

    void SchedLook()
    {
        if (closing)
            return;
        if (SchedNow() >= Interlocked.Read(ref schedAt))
        {
            PostLater(new { t = "schedTick" }); // the page sets the timer again
            return;
        }
        try
        {
            schedTimer?.Change(SchedWait(), Timeout.Infinite);
        }
        catch (ObjectDisposedException) { } // another one took its place
    }

    void SchedDo(string t, JsonElement r, ScheduleCore.Setup with)
    {
        string S(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        bool B(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        }
        long id = SchedLong(r, "id"),
            slot = SchedLong(r, "slot"),
            now = SchedNow();
        sched = sched ?? SchedRead();
        string before = sched.Write(),
            why = null;
        try
        {
            switch (t)
            {
                case "schedPut":
                    why = sched.Put(r.GetProperty("rule").Deserialize<ScheduleCore.Rule>(), S("launcher"), S("was"), B("edit"), with, now);
                    break;
                case "schedDrop":
                    sched.Drop(id);
                    break;
                case "schedPause":
                    sched.Pause(B("on"), now);
                    break;
                case "schedTake":
                    why = sched.Take(id, slot, S("launcher"), B("missed"), with, now);
                    break;
                case "schedMark":
                    sched.Mark(id, slot, S("kind"), S("text"), (int)Math.Clamp(SchedLong(r, "session"), 0, int.MaxValue));
                    break;
            }
        }
        catch (Exception)
        {
            why = "This time cannot be used.";
            sched = ScheduleCore.Read(before);
        }
        string after = sched.Write();
        if (after != before && !SchedWrite(after))
        {
            sched = ScheduleCore.Read(before);
            why = "The schedule could not be saved.";
        }
        if (t == "schedTake")
        {
            if (why == null && !B("missed"))
                schedAllowed = with.Text;
            UiAudit("schedule " + (why == null ? B("missed") ? "missed" : "start" : "not started"));
            PostLater(
                new
                {
                    t = "schedTaken",
                    id,
                    slot,
                    missed = B("missed"),
                    ok = why == null,
                    why = why ?? "",
                }
            );
        }
        PostLater(
            new
            {
                t = "schedData",
                data = sched.Now,
                id = t == "schedPut" ? SchedLong(r.GetProperty("rule"), "id") : 0,
                why = t == "schedTake" ? "" : why ?? "",
            }
        );
    }

    static ScheduleCore SchedRead()
    {
        foreach (var p in new[] { SchedulePath, SchedulePath + ".bak" })
            try
            {
                string b = SafeFile.ReadCapped(p);
                if (b != null)
                    return ScheduleCore.Read(
                        Encoding.UTF8.GetString(WorkspaceStore.Unprotect(Convert.FromBase64String(b))),
                        p != SchedulePath
                    );
            }
            catch (Exception) { } // the copy, or nothing
        return new ScheduleCore();
    }

    static bool SchedWrite(string json)
    {
        try
        {
            Directory.CreateDirectory(Profile.RoamingDir);
            SafeFile.WriteAtomic(SchedulePath, Convert.ToBase64String(WorkspaceStore.Protect(Encoding.UTF8.GetBytes(json))));
            return true;
        }
        catch (Exception)
        {
            return false; // then nothing starts
        }
    }
}
