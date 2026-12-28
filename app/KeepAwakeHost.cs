using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Keep awake, window side. The timer runs only while a session works, and the list of running programs is read only
// while one prints by itself. The page (web/awake.js) sends {t:"awake", on, battery, screen, claude, asking} and gets
// {t:"awake", held, why, n, lid, lidOn} on every change. {t:"awakeLid", on} is the user's click on the lid switch: the choice is
// kept in a file of its own, so no agent changes it through the settings of the page.
partial class MainForm
{
    readonly KeepAwakeRule awake = new KeepAwakeRule();
    readonly PowerHold awakeHold = new PowerHold();
    readonly LidHold awakeLid = new LidHold();
    bool awakeLidRead;
    int awakeLidBusy;
    long awakeLidAgain; // after a refusal not every five seconds
    volatile bool awakeLidStuck, // the setting could not be put back: tried again, and the page says so
        awakeTellAgain;
    System.Threading.Timer awakeTimer;
    readonly object awakeGate = new object();
    bool awakeArmed;
    volatile HashSet<int> awakeClaude = new HashSet<int>();
    string awakeSent = "";

    const int AwakeMaxIds = 500,
        AwakeFirstMs = 1000,
        AwakeEveryMs = 5000,
        AwakeLidAgainMs = 5 * 60000,
        AwakeLidRetryMs = 60000;

    static string AwakeLidFile => Path.Combine(Profile.LocalDir, "lid-awake.on");

    // The choice of the last time, and a change that a killed guard left behind
    void AwakeLidStart()
    {
        awakeLidRead = true;
#if MAC
        awake.Lid = File.Exists(AwakeLidFile) && MacPower.Ready;
#else
        awake.Lid = File.Exists(AwakeLidFile);
#endif
        AwakeLidEnd();
    }

    // Ends the guard, which puts the setting back. If it could not, because it was killed, this does. Never on the window's thread
    bool AwakeLidEnd()
    {
        awakeLid.Set(false);
        var setting = new LidSetting(Profile.LocalDir);
        if (!setting.Left)
        {
            awakeLidStuck = false;
            return true;
        }
        long now = Environment.TickCount64;
        if (awakeLidStuck && now < awakeLidAgain)
            return false;
        awakeLidStuck = !setting.Restore();
        awakeLidAgain = awakeLidStuck ? now + AwakeLidRetryMs : 0;
        UiAudit("lid setting put back" + (awakeLidStuck ? ": failed" : ""));
        return !awakeLidStuck;
    }

    void OnAwakeLid(JsonElement r)
    {
        bool on = r.TryGetProperty("on", out var v) && v.ValueKind == JsonValueKind.True;
        if (!uiMsgFromApp || on && !OwnerIsHere())
        {
            UiAudit("lid switch refused");
            AwakeLidSay("Click the switch yourself, with the Chilli window in front.");
            return;
        }
        if (Interlocked.Exchange(ref awakeLidBusy, 1) == 1)
            return;
        Task.Run(() =>
        {
            string problem = null;
            try
            {
                bool back;
                lock (awakeGate)
                {
                    awakeLidRead = true;
                    awake.Lid = false;
                    awakeLidAgain = 0;
                    back = AwakeLidEnd();
                }
#if MAC
                // without its permission Chilli could never put the setting back
                if (!on && !back)
                    problem = "Switched off, but the Mac still does not sleep. Chilli tries again every minute.";
                else if (on ? !(MacPower.Ready || MacPower.Setup()) : !MacPower.Remove())
                    problem = on
                        ? "Not switched on: macOS did not get an administrator password."
                        : "The permission could not be removed. The switch is off anyway.";
#endif
                if (on && problem == null)
                {
                    Directory.CreateDirectory(Profile.LocalDir);
                    File.WriteAllText(AwakeLidFile, "1");
                    awake.Lid = true;
                }
                else
                    File.Delete(AwakeLidFile);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                problem = "The choice could not be saved.";
            }
            finally
            {
                Interlocked.Exchange(ref awakeLidBusy, 0);
            }
            UiAudit("lid switch " + (awake.Lid ? "on" : "off") + (problem == null ? "" : " (problem)"));
            AwakeLidSay(problem);
            AwakeTick();
        });
    }

    void AwakeLidSay(string problem)
    {
        PostLater(
            new
            {
                t = "awakeLid",
                on = awake.Lid,
                problem,
            }
        );
    }

    void OnAwake(JsonElement r)
    {
        bool B(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        }
        List<int> Ids(string k)
        {
            var l = new List<int>();
            if (r.TryGetProperty(k, out var a) && a.ValueKind == JsonValueKind.Array)
                foreach (var x in a.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out int i) && l.Count < AwakeMaxIds)
                        l.Add(i);
            return l;
        }
        awake.On = B("on");
        awake.Battery = B("battery");
        awake.Screen = B("screen");
        awake.Known = true;
        awakeClaude = new HashSet<int>(Ids("claude"));
        awake.Asking(Ids("asking"));
        // a new page needs to hear the state again
        if (B("hello"))
            awakeTellAgain = true;
        Task.Run(AwakeTick);
    }

    void AwakeOutput(int id)
    {
        if (awake.Output(id, Environment.TickCount64))
            AwakeArm(true);
    }

    void AwakeArm(bool on)
    {
        lock (awake)
        {
            if (awakeTimer == null)
            {
                if (!on)
                    return;
                awakeTimer = new System.Threading.Timer(_ => AwakeTick(), null, Timeout.Infinite, Timeout.Infinite);
            }
            if (on && !awakeArmed)
                awakeTimer.Change(AwakeFirstMs, AwakeEveryMs);
            else if (!on && awakeArmed)
                awakeTimer.Change(Timeout.Infinite, Timeout.Infinite);
            awakeArmed = on;
        }
    }

    void AwakeTick()
    {
        if (!Monitor.TryEnter(awakeGate))
            return;
        try
        {
            if (closing && quitOk)
            {
                AwakeLidEnd();
                awakeHold.Set(false);
                return;
            }
            if (!awakeLidRead)
                AwakeLidStart();
            var act = awake.Active(Environment.TickCount64);
            if (!awake.On)
                act.Clear();
            int n = 0;
            bool run = awake.On && awake.AnyWorking || awake.Phone || awakeLidStuck;
            AwakeArm(run);
            if (!run && awake.On && awake.AnyWorking)
                AwakeArm(true); // one began in between
            if (act.Count > 0)
            {
                // a Claude session, or a shell with an agent program running in it
                var rest = act.Where(i => !awakeClaude.Contains(i)).ToList();
                n = act.Count - rest.Count;
                if (rest.Count > 0)
                {
                    var snap = MemInfo.Snapshot();
                    var names = snap.Where(p => KeepAwakeRule.IsAgent(p.Name)).Select(p => p.Id).ToHashSet();
                    if (names.Count > 0)
                        foreach (int i in rest)
                            if (sessPid.TryGetValue(i, out int pid) && pid > 0 && MemInfo.Tree(pid, snap).Any(names.Contains))
                                n++;
                }
            }
#if MAC
            bool plugged = MacNative.chilli_plugged() != 0;
#else
            // unknown counts as battery
            bool plugged = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
#endif
            var d = awake.Decide(n, plugged);
            string lid = AwakeLidTick(d.why, plugged);
            // The lid may be closed already, where nobody sees the battery run out
            if (lid == "battery")
                d = (false, "battery");
            bool held = awakeHold.Set(d.hold, awake.Screen && d.why == "working");
            if (awakeLidStuck)
            {
                lid = "stuck";
                AwakeArm(true);
            }
            // the sign in the status bar is about agents: a hold for the phone does not show there
            if (d.why == "phone")
                (held, d) = (false, (false, "idle"));
            string why = d.hold && !held ? "failed" : d.why,
                sig = held + why + n + lid + awake.Lid;
            if (sig == awakeSent && !awakeTellAgain)
                return;
            awakeTellAgain = false;
            awakeSent = sig;
            PostLater(
                new
                {
                    t = "awake",
                    held,
                    why,
                    n,
                    lid,
                    lidOn = awake.Lid,
                }
            );
        }
        catch
        {
            // never hold after an error
            try
            {
                awakeHold.Set(false);
                AwakeLidEnd();
            }
            catch { }
        }
        finally
        {
            Monitor.Exit(awakeGate);
        }
    }

    // "held", "battery" (too low), "failed" or "" for the page
    string AwakeLidTick(string why, bool plugged)
    {
        if (!awake.Lid || why != "working")
        {
            AwakeLidEnd();
            return "";
        }
        int? percent = null;
        if (!plugged)
            percent = SystemReader.BatteryNow();
        if (!awake.LidHeld(why, plugged, percent))
        {
            AwakeLidEnd();
            return "battery";
        }
        long now = Environment.TickCount64;
        if (now < awakeLidAgain)
            return "failed";
        if (awakeLid.Set(true))
            return "held";
        AwakeLidEnd();
        awakeLidAgain = now + AwakeLidAgainMs;
        return "failed";
    }
}
