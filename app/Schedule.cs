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
        lock (schedLock)
            schedWork = schedWork.ContinueWith(_ => SchedDo(t, copy), TaskScheduler.Default);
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

    void SchedDo(string t, JsonElement r)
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
        sched = sched ?? SchedRead(now);
        string before = sched.Write(),
            why = null;
        try
        {
            switch (t)
            {
                case "schedPut":
                    why = sched.Put(r.GetProperty("rule").Deserialize<ScheduleCore.Rule>(), S("launcher"), now);
                    break;
                case "schedDrop":
                    sched.Drop(id);
                    break;
                case "schedPause":
                    sched.Pause(B("on"), now);
                    break;
                case "schedTake":
                    why = sched.Take(id, slot, S("launcher"), B("missed"), now);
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
                why = t == "schedTake" ? "" : why ?? "",
            }
        );
    }

    static ScheduleCore SchedRead(long now)
    {
        foreach (var p in new[] { SchedulePath, SchedulePath + ".bak" })
            try
            {
                string b = SafeFile.ReadCapped(p);
                if (b != null)
                    return ScheduleCore.Read(
                        Encoding.UTF8.GetString(WorkspaceStore.Unprotect(Convert.FromBase64String(b))),
                        p == SchedulePath ? 0 : now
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
