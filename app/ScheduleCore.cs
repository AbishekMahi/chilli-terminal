using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Launchers that start by themselves: what the user set and what became of it, and the decision whether one may start now.
// The page knows the calendar (web/schedule-model.js); here a time is taken once only, and only for the launcher as it was
// when the user set the schedule. Nothing here reads a clock or a file, so it is tested as it is.
sealed class ScheduleCore
{
    public const int MaxRules = 20,
        MaxLauncher = 40000,
        MaxOpen = 5;
    public const long MinGapMs = 15 * 60000,
        LateMs = 2 * 3600000,
        EarlyMs = 60000,
        // a time taken further ahead than any plan reaches comes from a clock that was wrong
        FarMs = 9L * 24 * 3600000;
    const int MaxText = 160;
    static readonly string[] Results = { "started", "busy", "missed", "changed", "failed" };

    public sealed class Outcome
    {
        public long at { get; set; }
        public string kind { get; set; }
        public string text { get; set; }
    }

    public sealed class Rule
    {
        public long id { get; set; } // of the launcher
        public string every { get; set; } = "days"; // or hours
        public int[] days { get; set; } = new int[0]; // 0 = Sunday
        public string at { get; set; } = "09:00";
        public int hours { get; set; } = 1;
        public long from { get; set; } // counts from here: an earlier time is not caught up
        public string seal { get; set; } = ""; // of the launcher's text
        public long last { get; set; } // the newest time that was taken
        public Outcome result { get; set; }
        public List<int> open { get; set; } = new List<int>(); // sessions it started, the newest last
    }

    public sealed class State
    {
        public bool paused { get; set; }
        public List<Rule> list { get; set; } = new List<Rule>();
    }

    public State Now { get; private set; } = new State();

    // An unreadable or odd list means that nothing starts. from: an older copy does not know what was started since, so it
    // counts from now.
    public static ScheduleCore Read(string json, long from = 0)
    {
        var core = new ScheduleCore();
        try
        {
            var s = string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<State>(json);
            if (s?.list != null)
            {
                s.list = s.list.Where(r => r != null && Good(r) && r.seal?.Length > 0).GroupBy(r => r.id).Select(g => g.First()).Take(MaxRules).ToList();
                foreach (var r in s.list)
                {
                    r.open = (r.open ?? new List<int>()).TakeLast(MaxOpen).ToList();
                    r.from = Math.Max(r.from, from);
                }
                core.Now = s;
            }
        }
        catch (JsonException) { } // nothing starts
        return core;
    }

    public string Write()
    {
        return JsonSerializer.Serialize(Now);
    }

    static bool Good(Rule r)
    {
        return r.id > 0
            && (
                r.every == "hours" && r.hours >= 1 && r.hours <= 24
                || r.every == "days"
                    && r.days != null
                    && r.days.Length >= 1
                    && r.days.Length <= 7
                    && r.days.All(d => d >= 0 && d <= 6)
                    && r.days.Distinct().Count() == r.days.Length
                    && Regex.IsMatch(r.at ?? "", @"^([01]\d|2[0-3]):[0-5]\d\z")
            );
    }

    static string SealOf(string launcher)
    {
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(launcher)));
    }

    Rule Of(long id)
    {
        return Now.list.Find(r => r.id == id);
    }

    // The user set it in the settings. Null = done, else what is wrong.
    public string Put(Rule want, string launcher, long now)
    {
        if (want == null || !Good(want) || string.IsNullOrEmpty(launcher) || launcher.Length > MaxLauncher)
            return "This time cannot be used.";
        var r = Of(want.id);
        if (r == null)
        {
            if (Now.list.Count >= MaxRules)
                return "At most " + MaxRules + " launchers can start by themselves.";
            Now.list.Add(r = new Rule { id = want.id });
        }
        bool same = r.every == want.every && (r.every == "hours" ? r.hours == want.hours : r.at == want.at && r.days.OrderBy(d => d).SequenceEqual(want.days.OrderBy(d => d)));
        r.every = want.every;
        r.days = want.days ?? new int[0];
        r.at = want.at ?? "09:00";
        r.hours = want.hours;
        if (!same || r.seal.Length == 0)
            r.from = now;
        r.seal = SealOf(launcher);
        return null;
    }

    public void Drop(long id)
    {
        Now.list.RemoveAll(r => r.id == id);
    }

    // Times that passed during a pause are not caught up.
    public void Pause(bool on, long now)
    {
        if (Now.paused && !on)
            foreach (var r in Now.list)
                r.from = now;
        Now.paused = on;
    }

    // Takes one time, once. Null = the launcher may start (or is noted as missed), else why not. The caller saves before it starts anything.
    public string Take(long id, long slot, string launcher, bool missed, long now)
    {
        var r = Of(id);
        if (r == null || Now.paused)
            return "off";
        long last = r.last > now + FarMs ? 0 : r.last,
            from = r.from > now + EarlyMs ? 0 : r.from;
        if (slot <= last || slot <= from || last > 0 && slot - last < MinGapMs)
            return "taken";
        if (slot > now + EarlyMs)
            return "early";
        if (!missed && now - slot > LateMs)
            return "late";
        r.last = slot;
        if (missed)
            r.result = new Outcome { at = slot, kind = "missed" };
        else if (r.seal != SealOf(launcher ?? ""))
        {
            r.result = new Outcome { at = slot, kind = "changed" };
            return "changed";
        }
        return null;
    }

    public void Mark(long id, long slot, string kind, string text, int session)
    {
        var r = Of(id);
        if (r == null || r.last != slot || Array.IndexOf(Results, kind) < 0)
            return;
        r.result = new Outcome
        {
            at = slot,
            kind = kind,
            text = TextClean.Clean(text ?? "", MaxText),
        };
        if (kind != "started" || session <= 0)
            return;
        r.open.Remove(session);
        r.open.Add(session);
        if (r.open.Count > MaxOpen)
            r.open.RemoveAt(0);
    }
}
