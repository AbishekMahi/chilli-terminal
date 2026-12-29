using System;
using System.Linq;

// launchers that start by themselves: each time once, never late, never another launcher than the user meant
static class ScheduleTests
{
    const long Hour = 3600000,
        Now = 1800000000000;

    static ScheduleCore.Rule Daily(long id)
    {
        return new ScheduleCore.Rule
        {
            id = id,
            days = new[] { 1, 2, 3 },
            at = "08:00",
        };
    }

    static ScheduleCore With(string launcher = "a")
    {
        var s = new ScheduleCore();
        return s.Put(Daily(7), launcher, Now - 5 * Hour) == null ? s : null;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "schedule: a time is taken once, also after a restart",
            () =>
            {
                var s = With();
                bool first = s.Take(7, Now, "a", false, Now) == null,
                    again = s.Take(7, Now, "a", false, Now) == "taken";
                var later = ScheduleCore.Read(s.Write());
                return first
                    && again
                    && later.Take(7, Now, "a", false, Now) == "taken"
                    && later.Take(7, Now - Hour, "a", false, Now) == "taken"
                    && later.Take(7, Now + 60000, "a", false, Now + 60000) == "taken" // closer than the smallest gap
                    && later.Take(7, Now + Hour, "a", false, Now + Hour) == null;
            }
        );
        T(
            "schedule: refused when paused, unknown, too early, too late or from before it was set",
            () =>
            {
                var s = With();
                bool ok =
                    s.Take(8, Now, "a", false, Now) == "off"
                    && s.Take(7, Now + Hour, "a", false, Now) == "early"
                    && s.Take(7, Now - 3 * Hour, "a", false, Now) == "late"
                    && s.Take(7, Now - 6 * Hour, "a", true, Now) == "taken";
                s.Pause(true, Now);
                ok = ok && s.Take(7, Now, "a", false, Now) == "off";
                s.Pause(false, Now);
                return ok && s.Take(7, Now, "a", false, Now) == "taken" && s.Take(7, Now + Hour, "a", false, Now + Hour) == null;
            }
        );
        T(
            "schedule: a launcher that something else changed does not start",
            () =>
            {
                var s = With();
                return s.Take(7, Now, "a --dangerously", false, Now) == "changed"
                    && s.Now.list[0].result.kind == "changed"
                    && s.Take(7, Now, "a", false, Now) == "taken";
            }
        );
        T(
            "schedule: missed is noted and starts nothing twice",
            () =>
            {
                var s = With();
                return s.Take(7, Now - 3 * Hour, "", true, Now) == null
                    && s.Now.list[0].result.kind == "missed"
                    && s.Take(7, Now - 3 * Hour, "a", false, Now - 3 * Hour) == "taken";
            }
        );
        T(
            "schedule: a clock that was wrong does not stop it for ever",
            () =>
            {
                var s = With();
                long wrong = Now + 400L * 24 * Hour;
                return s.Take(7, wrong, "a", false, wrong) == null && s.Take(7, Now, "a", false, Now) == null;
            }
        );
        T(
            "schedule: limits and odd input",
            () =>
            {
                var s = new ScheduleCore();
                for (int i = 1; i <= ScheduleCore.MaxRules; i++)
                    if (s.Put(Daily(i), "a", Now) != null)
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
                return s.Put(Daily(99), "a", Now) != null
                    && s.Put(Daily(3), "b", Now) == null
                    && odd.All(f =>
                    {
                        var r = Daily(5);
                        f(r);
                        return s.Put(r, "a", Now) != null;
                    })
                    && s.Put(Daily(5), "", Now) != null
                    && s.Now.list.Count == ScheduleCore.MaxRules;
            }
        );
        T(
            "schedule: an odd file starts nothing, an old copy catches nothing up",
            () =>
            {
                var s = With();
                return new[] { null, "", "x", "[]", "{\"list\":null}", "{\"list\":[null,{\"id\":7}]}" }.All(x => ScheduleCore.Read(x).Now.list.Count == 0)
                    && ScheduleCore.Read(s.Write(), Now).Take(7, Now, "a", false, Now) == "taken";
            }
        );
        T(
            "schedule: only the newest sessions are remembered, and only for the time that was taken",
            () =>
            {
                var s = With();
                for (int i = 0; i < 8; i++)
                {
                    s.Take(7, Now + i * Hour, "a", false, Now + i * Hour);
                    s.Mark(7, Now + i * Hour, "started", "", 100 + i);
                    s.Mark(7, Now - Hour, "started", "", 5);
                }
                return s.Now.list[0].open.SequenceEqual(new[] { 103, 104, 105, 106, 107 });
            }
        );
    }
}
