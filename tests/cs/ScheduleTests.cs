using System;
using System.Linq;

// launchers that start by themselves: each time once, never late, never another launcher than the user meant
static class ScheduleTests
{
    const long Hour = 3600000,
        Now = 1800000000000;
    static readonly ScheduleCore.Setup Set = new ScheduleCore.Setup();

    static string L(string command, string kind = "command")
    {
        return System.Text.Json.JsonSerializer.Serialize(new[] { kind, "Nightly", "", command, "go", "", "" });
    }

    static readonly string A = L("npm test");

    static ScheduleCore.Rule Daily(long id)
    {
        return new ScheduleCore.Rule
        {
            id = id,
            days = new[] { 1, 2, 3 },
            at = "08:00",
        };
    }

    static bool Files()
    {
        return ScheduleCore.FileSkips("{\"permissions\":{\"defaultMode\":\"bypassPermissions\"}}")
            && new[] { "", "7", "[]", "{", "{\"permissions\":{\"disableBypassPermissionsMode\":\"disable\"}}", "{\"permissions\":{\"defaultMode\":\"plan\"}}" }.All(x => !ScheduleCore.FileSkips(x));
    }

    static ScheduleCore With(string launcher = null)
    {
        var s = new ScheduleCore();
        return s.Put(Daily(7), launcher ?? A, "", false, Set, Now - 5 * Hour) == null ? s : null;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T("schedule: settings of Claude that switch off its questions are found", Files);
        T(
            "schedule: a time is taken once, also after a restart",
            () =>
            {
                var s = With();
                bool first = s.Take(7, Now, A, false, Set, Now) == null,
                    again = s.Take(7, Now, A, false, Set, Now) == "taken";
                var later = ScheduleCore.Read(s.Write());
                return first
                    && again
                    && later.Take(7, Now, A, false, Set, Now) == "taken"
                    && later.Take(7, Now - Hour, A, false, Set, Now) == "taken"
                    && later.Take(7, Now + 60000, A, false, Set, Now + 60000) == "taken" // closer than the smallest gap
                    && later.Take(7, Now + Hour, A, false, Set, Now + Hour) == null;
            }
        );
        T(
            "schedule: refused when paused, unknown, too early, too late or from before it was set",
            () =>
            {
                var s = With();
                bool ok =
                    s.Take(8, Now, A, false, Set, Now) == "off"
                    && s.Take(7, Now + Hour, A, false, Set, Now) == "early"
                    && s.Take(7, Now - 3 * Hour, A, false, Set, Now) == "late"
                    && s.Take(7, Now - 6 * Hour, A, true, Set, Now) == "taken";
                s.Pause(true, Now);
                ok = ok && s.Take(7, Now, A, false, Set, Now) == "off";
                s.Pause(false, Now);
                return ok && s.Take(7, Now, A, false, Set, Now) == "taken" && s.Take(7, Now + Hour, A, false, Set, Now + Hour) == null;
            }
        );
        T(
            "schedule: a launcher that something else changed does not start",
            () =>
            {
                var s = With();
                return s.Take(7, Now, L("npm test; other"), false, Set, Now) == "changed"
                    && s.Now.list[0].result.kind == "changed"
                    && s.Take(7, Now, A, false, Set, Now) == "taken";
            }
        );
        T(
            "schedule: missed is noted and starts nothing twice",
            () =>
            {
                var s = With();
                return s.Take(7, Now - 3 * Hour, "", true, Set, Now) == null
                    && s.Now.list[0].result.kind == "missed"
                    && s.Take(7, Now - 3 * Hour, A, false, Set, Now - 3 * Hour) == "taken";
            }
        );
        T(
            "schedule: a clock that was wrong does not stop it for ever",
            () =>
            {
                var s = With();
                long wrong = Now + 400L * 24 * Hour;
                return s.Take(7, wrong, A, false, Set, wrong) == null && s.Take(7, Now, A, false, Set, Now) == null;
            }
        );
        T(
            "schedule: limits and odd input",
            () =>
            {
                var s = new ScheduleCore();
                for (int i = 1; i <= ScheduleCore.MaxRules; i++)
                    if (s.Put(Daily(i), A, A, false, Set, Now) != null)
                        return false;
                var odd = new Action<ScheduleCore.Rule>[]
                {
                    r => r.id = 0,
                    r => r.at = "24:00",
                    r => r.at = "08:00\n",
                    r => r.at = null,
                    r => r.days = null,
                    r => r.days = new int[0],
                    r => r.days = new[] { 1, 1 },
                    r => r.days = new[] { 7 },
                    r => r.every = "minutes",
                    r => (r.every, r.hours) = ("hours", 0),
                };
                return s.Put(Daily(99), A, A, false, Set, Now) != null
                    && s.Put(Daily(3), L("other"), A, true, Set, Now) == null
                    && odd.All(f =>
                    {
                        var r = Daily(5);
                        f(r);
                        return s.Put(r, A, A, false, Set, Now) != null;
                    })
                    && s.Put(Daily(5), "", A, false, Set, Now) != null
                    && s.Now.list.Count == ScheduleCore.MaxRules;
            }
        );
        T(
            "schedule: an odd file starts nothing, an older copy waits for the user",
            () =>
            {
                var s = With();
                return new[] { null, "", "x", "[]", "{\"list\":null}", "{\"list\":[null,{\"id\":7}]}" }.All(x => ScheduleCore.Read(x).Now.list.Count == 0)
                    && Waits(ScheduleCore.Read(s.Write(), true));
            }
        );
        T(
            "schedule: sessions go by their number, until they are closed or the number is given again",
            () =>
            {
                var s = With();
                for (int i = 0; i < 25; i++)
                {
                    s.Take(7, Now + i * Hour, A, false, Set, Now + i * Hour);
                    s.Mark(7, Now + i * Hour, "started", "", 100 + i);
                    s.Mark(7, Now - Hour, "started", "", 5);
                }
                bool full = s.Now.list[0].open.SequenceEqual(Enumerable.Range(105, ScheduleCore.MaxKept));
                s.Gone(110);
                return full && !ScheduleCore.Read(s.Write()).Now.list[0].open.Contains(110) && s.Now.list[0].open.Count == ScheduleCore.MaxKept - 1;
            }
        );
        T(
            "schedule: what switches off the questions never starts by itself",
            () =>
            {
                var s = new ScheduleCore();
                var skipping = new[]
                {
                    L("claude --dangerously-skip-permissions"),
                    L("codex --YOLO"),
                    L("claude --permission-mode bypassPermissions"),
                    L("--dangerously-skip-permissions", "claude"),
                    L("--add-dir /tmp", "claude"),
                };
                var free = new ScheduleCore.Setup { Args = "--permission-mode bypassPermissions" };
                var wrapped = new ScheduleCore.Setup { Command = "claude --dangerously-skip-permissions" };
                string agent = L("--model opus", "claude");
                bool put =
                    skipping.All(x => s.Put(Daily(7), x, x, false, Set, Now) == ScheduleCore.Skips)
                    && s.Put(Daily(7), agent, "", false, free, Now) == ScheduleCore.Skips
                    && s.Put(Daily(7), agent, "", false, wrapped, Now) == ScheduleCore.Skips
                    && s.Now.list.Count == 0;
                // set before the program knew these words, or with settings that changed since
                s = With(agent);
                bool take = s.Take(7, Now, agent, false, free, Now) == "skips" && s.Now.list[0].result.text == ScheduleCore.Skips;
                // an edit that adds them turns the time off
                s = With();
                return put && take && s.Put(Daily(7), skipping[0], A, true, Set, Now) == ScheduleCore.Skips && s.Now.list.Count == 0;
            }
        );
        T(
            "schedule: other settings for Claude or the shell stop it",
            () =>
            {
                string agent = L("", "claude");
                var other = new[]
                {
                    new ScheduleCore.Setup { Command = "/tmp/claude" },
                    new ScheduleCore.Setup { Args = "--model x" },
                    new ScheduleCore.Setup { Shell = "/tmp/sh" },
                    new ScheduleCore.Setup { Folder = "/tmp" },
                };
                return other.All(x => With(agent).Take(7, Now, agent, false, x, Now) == "settings")
                    && other.All(x => With(agent).Put(Daily(7), agent, agent, true, x, Now) == ScheduleCore.OtherSettings)
                    && With().Take(7, Now, A, false, other[2], Now) == "settings"
                    && With().Take(7, Now, A, false, other[0], Now) == null // a command does not use it
                    && With(agent).Take(7, Now, agent, false, new ScheduleCore.Setup(), Now) == null;
            }
        );
        T(
            "schedule: an edit approves no change from outside, and brings no time back",
            () =>
            {
                string outside = L("npm test; other"),
                    edited = L("npm test; other # mine");
                var s = With();
                bool off = s.Put(Daily(7), edited, outside, true, Set, Now) == ScheduleCore.Changed && s.Now.list.Count == 0;
                bool late = s.Put(Daily(7), edited, outside, true, Set, Now) == null && s.Now.list.Count == 0;
                bool byHand = s.Put(Daily(7), edited, edited, false, Set, Now) == null && s.Now.list.Count == 1;
                s = With();
                return off && late && byHand && s.Put(Daily(7), L("npm run mine"), A, true, Set, Now) == null && s.Now.list.Count == 1;
            }
        );
    }

    static bool Waits(ScheduleCore s)
    {
        bool stands = s.Now.paused && s.Now.restored && s.Take(7, Now, A, false, Set, Now) == "off";
        s.Pause(false, Now);
        return stands && !s.Now.restored && s.Take(7, Now + Hour, A, false, Set, Now + Hour) == null;
    }
}
