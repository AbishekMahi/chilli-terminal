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
        MaxKept = 20; // sessions remembered for each launcher; the page starts none when 5 are open or this list is full
    public const long MinGapMs = 15 * 60000,
        LateMs = 2 * 3600000,
        EarlyMs = 60000,
        // a time taken further ahead than any plan reaches comes from a clock that was wrong
        FarMs = 9L * 24 * 3600000;
    const int MaxText = 160;
    static readonly string[] Results = { "started", "busy", "missed", "changed", "settings", "failed" };

    public const string Skips = "It switches off the permission questions, so it needs your click each time.",
        Changed = "Something else changed this launcher, so its time was turned off. Check it, then choose the time again.",
        OtherSettings = "The settings for Claude or the shell changed, so its time was turned off. Check them, then choose the time again.";

    // What config.json adds to a start. Any program can write that file, so it is sealed with the launcher.
    public sealed class Setup
    {
        public string Command = "claude",
            Args = "",
            Shell = "auto",
            Folder = "~";

        public string Text => JsonSerializer.Serialize(new[] { Command, Args, Shell, Folder });
    }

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
        public string setup { get; set; } = ""; // the same for the settings it starts with
        public long last { get; set; } // the newest time that was taken
        public Outcome result { get; set; }
        public List<int> open { get; set; } = new List<int>(); // sessions it started and that are not closed, the newest last
    }

    public sealed class State
    {
        public bool paused { get; set; }
        public bool restored { get; set; } // an older copy, which the user has not looked at yet
        public List<Rule> list { get; set; } = new List<Rule>();
    }

    public State Now { get; private set; } = new State();

    // An unreadable or odd list means that nothing starts. copy: an older one can hold what the user turned off since, so
    // everything in it waits for the user.
    public static ScheduleCore Read(string json, bool copy = false)
    {
        var core = new ScheduleCore();
        try
        {
            var s = string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<State>(json);
            if (s?.list != null)
            {
                s.list = s.list.Where(r => r != null && Good(r) && r.seal?.Length > 0 && r.setup?.Length > 0).GroupBy(r => r.id).Select(g => g.First()).Take(MaxRules).ToList();
                foreach (var r in s.list)
                    r.open = (r.open ?? new List<int>()).TakeLast(MaxKept).ToList();
                if (copy)
                    s.paused = s.restored = true;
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

    // Reads the text of the page: [kind, name, folder, command or options, ...]. False = not one, then nothing starts.
    static bool Parts(string launcher, out string kind, out string command)
    {
        kind = command = "";
        try
        {
            var a = string.IsNullOrEmpty(launcher) || launcher.Length > MaxLauncher ? null : JsonSerializer.Deserialize<string[]>(launcher);
            if (a == null || a.Length < 4 || a.Any(x => x == null))
                return false;
            kind = a[0];
            command = a[3];
            return kind == "claude" || kind == "shell" || kind == "command";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // A settings file of Claude that lets it work without asking
    public static bool FileSkips(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
                return d.RootElement.ValueKind == JsonValueKind.Object
                    && d.RootElement.TryGetProperty("permissions", out var p)
                    && p.ValueKind == JsonValueKind.Object
                    && p.TryGetProperty("defaultMode", out var m)
                    && m.ValueKind == JsonValueKind.String
                    && m.GetString() == "bypassPermissions";
        }
        catch (JsonException)
        {
            return false; // Claude does not use such a file
        }
    }

    static bool SkipsQuestions(string launcher, Setup with)
    {
        return !Parts(launcher, out string kind, out string command)
            || kind != "shell" && UiSuggest.SkipsQuestions(command)
            || kind == "claude"
                && (command.Contains("--add-dir", StringComparison.OrdinalIgnoreCase) || UiSuggest.SkipsQuestions(with.Command + " " + with.Args));
    }

    static string SealOf(string launcher, Setup with)
    {
        Parts(launcher, out string kind, out _);
        return SealOf(kind == "claude" ? with.Text : JsonSerializer.Serialize(new[] { with.Shell, with.Folder }));
    }

    // The user set it in the settings. Null = done, else what is wrong. was: the launcher before this edit; when that is not
    // what was sealed, something else changed it, and the edit must not approve that. edit: only the launcher was changed,
    // so a time that is gone does not come back.
    public string Put(Rule want, string launcher, string was, bool edit, Setup with, long now)
    {
        if (want == null)
            return "This time cannot be used.";
        var r = Of(want.id);
        if (r == null && edit)
            return null;
        if (!Good(want) || !Parts(launcher, out _, out _))
            return "This time cannot be used.";
        string off =
            r != null && r.seal != SealOf(was ?? "") ? Changed
            : r != null && r.setup != SealOf(was, with) ? OtherSettings
            : SkipsQuestions(launcher, with) ? Skips
            : null;
        if (off != null)
        {
            Drop(want.id);
            return off;
        }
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
        r.setup = SealOf(launcher, with);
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
        if (!on)
            Now.restored = false;
    }

    // Takes one time, once. Null = the launcher may start (or is noted as missed), else why not. The caller saves before it starts anything.
    public string Take(long id, long slot, string launcher, bool missed, Setup with, long now)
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
        else if (SkipsQuestions(launcher, with))
        {
            r.result = new Outcome
            {
                at = slot,
                kind = "failed",
                text = Skips,
            };
            return "skips";
        }
        else if (r.setup != SealOf(launcher, with))
        {
            r.result = new Outcome { at = slot, kind = "settings" };
            return "settings";
        }
        return null;
    }

    // A session was closed, or a new one gets its number.
    public void Gone(int session)
    {
        foreach (var r in Now.list)
            r.open.Remove(session);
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
        if (r.open.Count > MaxKept)
            r.open.RemoveAt(0);
    }
}
