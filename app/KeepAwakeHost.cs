using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Keep awake, window side. The timer runs only while a session works, and the list of running programs is read only
// while one prints by itself. The page (web/awake.js) sends {t:"awake", on, battery, claude, asking} and gets
// {t:"awake", held, why, n} on every change.
partial class MainForm
{
    readonly KeepAwakeRule awake = new KeepAwakeRule();
    readonly PowerHold awakeHold = new PowerHold();
    System.Threading.Timer awakeTimer;
    readonly object awakeGate = new object();
    bool awakeArmed;
    volatile HashSet<int> awakeClaude = new HashSet<int>();
    string awakeSent = "";

    const int AwakeMaxIds = 500,
        AwakeFirstMs = 1000,
        AwakeEveryMs = 5000;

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
        awake.Known = true;
        awakeClaude = new HashSet<int>(Ids("claude"));
        awake.Asking(Ids("asking"));
        // a new page needs to hear the state again
        if (B("hello"))
            lock (awakeGate)
                awakeSent = "";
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
                awakeHold.Set(false);
                return;
            }
            var act = awake.Active(Environment.TickCount64);
            if (!awake.On)
                act.Clear();
            int n = 0;
            bool run = awake.On && awake.AnyWorking || awake.Phone;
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
            bool held = awakeHold.Set(d.hold);
            // the sign in the status bar is about agents: a hold for the phone does not show there
            if (d.why == "phone")
                (held, d) = (false, (false, "idle"));
            string why = d.hold && !held ? "failed" : d.why,
                sig = held + why + n;
            if (sig == awakeSent)
                return;
            awakeSent = sig;
            PostLater(
                new
                {
                    t = "awake",
                    held,
                    why,
                    n,
                }
            );
        }
        catch
        {
            // never hold after an error
            try
            {
                awakeHold.Set(false);
            }
            catch { }
        }
        finally
        {
            Monitor.Exit(awakeGate);
        }
    }
}
