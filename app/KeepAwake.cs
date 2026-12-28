using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

// Keeps the computer awake while an agent works. KeepAwakeRule decides: which sessions print something by themselves,
// which wait for an answer, the settings and the power source. PowerHold asks the system, which drops the request
// when Chilli ends or crashes. The screen turns off as usual unless the user wants it on. The lid: LidAwake.cs.
class KeepAwakeRule
{
    // Output in this many different seconds within the window means working; one redraw or a typed key does not.
    public const int StartHits = 3;
    public const long StartWindow = 10000;

    // An agent prints all the time while it works, so this much silence means that it has finished.
    public const long QuietMs = 60000;

    // Output right after the user's own key press is its echo.
    public const long TypedMs = 1500;

    class S
    {
        public readonly List<long> Hits = new List<long>();
        public long Last = -QuietMs * 2,
            Typed = -QuietMs * 2;
        public bool Working;
    }

    readonly Dictionary<int, S> all = new Dictionary<int, S>();
    readonly object gate = new object();
    HashSet<int> asking = new HashSet<int>();

    // Known = the page has sent the settings; nothing is held before that
    public bool Known,
        On,
        Battery,
        Screen, // the screen stays on too, so the computer does not lock itself
        Lid; // closing the lid does not count

    // with the lid closed nobody sees the battery run out or feels the heat
    public const int LidBattery = 20;

    public bool LidHeld(string why, bool pluggedIn, int? percent)
    {
        return Lid && why == "working" && (pluggedIn || percent >= LidBattery);
    }

    // phone access is on and the user chose to stay awake for it
    public volatile bool Phone;

    S Get(int id)
    {
        if (!all.TryGetValue(id, out var s))
            all[id] = s = new S();
        return s;
    }

    public void Typed(int id, long now)
    {
        lock (gate)
            Get(id).Typed = now;
    }

    // True = this session just started to work, so the window starts its timer.
    public bool Output(int id, long now)
    {
        lock (gate)
        {
            var s = Get(id);
            if (now - s.Typed < TypedMs)
                return false;
            s.Last = now;
            long sec = now / 1000;
            if (s.Hits.Count == 0 || s.Hits[s.Hits.Count - 1] / 1000 != sec)
                s.Hits.Add(now);
            s.Hits.RemoveAll(h => now - h > StartWindow);
            if (s.Working || s.Hits.Count < StartHits)
                return false;
            return s.Working = true;
        }
    }

    public void Ended(int id)
    {
        lock (gate)
            all.Remove(id);
    }

    // Also those that wait for an answer.
    public bool AnyWorking
    {
        get
        {
            lock (gate)
                return all.Values.Any(s => s.Working);
        }
    }

    public void Asking(IEnumerable<int> ids)
    {
        lock (gate)
            asking = new HashSet<int>(ids);
    }

    // Sessions that print by themselves now and do not wait for an answer. The caller checks which are agents.
    public List<int> Active(long now)
    {
        lock (gate)
        {
            foreach (var s in all.Values)
                if (now - s.Last > QuietMs)
                {
                    s.Working = false;
                    s.Hits.Clear();
                }
            return all.Where(kv => kv.Value.Working && !asking.Contains(kv.Key)).Select(kv => kv.Key).ToList();
        }
    }

    // hold = keep the computer awake; why = "off", "idle", "battery", "working" or "phone".
    public (bool hold, string why) Decide(int working, bool pluggedIn)
    {
        var agents = DecideAgents(working, pluggedIn);
        return !agents.hold && Phone && pluggedIn ? (true, "phone") : agents;
    }

    (bool hold, string why) DecideAgents(int working, bool pluggedIn)
    {
        if (!Known || !On)
            return (false, "off");
        if (working <= 0)
            return (false, "idle");
        if (!pluggedIn && !Battery)
            return (false, "battery");
        return (true, "working");
    }

    // Coding agents by the name of the running program, so a shell in which one was started counts too.
    static readonly HashSet<string> Agents = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "claude.exe",
        "codex.exe",
        "opencode.exe",
        "aider.exe",
        "goose.exe",
        "crush.exe",
        "copilot.exe",
        "gemini.exe",
        "amp.exe",
        "cursor-agent.exe",
    };

    public static bool IsAgent(string exe)
    {
        return exe != null && Agents.Contains(exe);
    }
}

#if MAC
sealed class PowerHold : IDisposable
{
    // "pmset -g assertions" shows it
    uint id;
    bool lit;
    public bool Held => id != 0;

    public bool Set(bool on, bool screen = false)
    {
        if (on && id != 0 && screen != lit)
            Set(false);
        if (on && id == 0)
        {
            id = MacNative.chilli_awake("Chilli keeps the computer awake", screen ? 1 : 0);
            lit = screen;
        }
        else if (!on && id != 0)
        {
            MacNative.chilli_awake_end(id);
            id = 0;
        }
        return Held;
    }

    public void Dispose()
    {
        Set(false);
    }
}
#else
sealed class PowerHold : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct REASON_CONTEXT
    {
        public uint Version,
            Flags;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string Reason;
        public IntPtr pad1,
            pad2;
    }

    [DllImport("kernel32", SetLastError = true)]
    static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT c);

    [DllImport("kernel32", SetLastError = true)]
    static extern bool PowerSetRequest(IntPtr h, int type);

    [DllImport("kernel32", SetLastError = true)]
    static extern bool PowerClearRequest(IntPtr h, int type);

    [DllImport("kernel32")]
    static extern bool CloseHandle(IntPtr h);

    const int DisplayRequired = 0,
        SystemRequired = 1;
    const uint SimpleReason = 1;
    static readonly IntPtr Invalid = new IntPtr(-1);
    IntPtr h = IntPtr.Zero;
    bool lit;
    public bool Held { get; private set; }

    // Returns the real state after the call.
    public bool Set(bool on, bool screen = false)
    {
        Hold(on);
        screen &= Held;
        if (h == IntPtr.Zero)
            lit = false; // the closed request took it along
        else if (screen != lit && (screen ? PowerSetRequest(h, DisplayRequired) : PowerClearRequest(h, DisplayRequired)))
            lit = screen;
        return Held;
    }

    bool Hold(bool on)
    {
        if (on == Held)
            return Held;
        if (on)
        {
            if (h == IntPtr.Zero || h == Invalid)
            {
                var c = new REASON_CONTEXT
                {
                    Version = 0,
                    Flags = SimpleReason,
                    // shown by powercfg /requests
                    Reason = "Chilli keeps the computer awake",
                };
                h = PowerCreateRequest(ref c);
                if (h == IntPtr.Zero || h == Invalid)
                    return false;
            }
            Held = PowerSetRequest(h, SystemRequired);
        }
        else if (PowerClearRequest(h, SystemRequired))
            Held = false;
        else
        {
            // closing the request ends it for certain
            CloseHandle(h);
            h = IntPtr.Zero;
            Held = false;
        }
        return Held;
    }

    public void Dispose()
    {
        if (h != IntPtr.Zero && h != Invalid)
        {
            CloseHandle(h);
            h = IntPtr.Zero;
        }
        Held = false;
    }
}
#endif
