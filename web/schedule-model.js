/* The calendar of launchers that start by themselves: when one is due, when it comes next, and the words for it. No page access
   and no clock of its own, tested in tests/test-schedule.js. app/ScheduleCore.cs decides once more and takes each time once.
   Times are those of the clock on the wall: 08:00 stays 08:00 when summer time begins. */
(function (root) {
  "use strict";
  const MIN = 60000,
    HOUR = 60 * MIN,
    LATE_MS = 2 * HOUR,
    FAR_MS = 9 * 24 * HOUR,
    MAX_RULES = 20,
    MAX_OPEN = 5,
    MAX_KEPT = 20, // the same as in app/ScheduleCore.cs
    DAY_NAMES = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"],
    ALL = [0, 1, 2, 3, 4, 5, 6],
    WORK = [1, 2, 3, 4, 5];
  // from here on a time counts; one far ahead comes from a clock that was wrong (the same as in app/ScheduleCore.cs)
  function floor(rule, now) {
    const last = rule.last > now + FAR_MS ? 0 : rule.last || 0,
      from = rule.from > now + MIN ? 0 : rule.from || 0;
    return Math.max(last, from);
  }
  // the time of a rule on the day of `at`, moved by some days
  function onDay(rule, at, move) {
    const d = new Date(at),
      [h, m] = rule.at.split(":").map(Number);
    return new Date(d.getFullYear(), d.getMonth(), d.getDate() + move, h, m);
  }
  // the first time after `after`
  function next(rule, after) {
    if (rule.every === "hours") {
      const step = rule.hours * HOUR,
        from = rule.from || 0;
      return from + (Math.floor(Math.max(0, after - from) / step) + 1) * step;
    }
    for (let i = 0; i <= 8; i++) {
      const d = onDay(rule, after, i);
      if (d.getTime() > after && rule.days.includes(d.getDay())) return d.getTime();
    }
    return 0;
  }
  // the newest time that has come, 0 = none
  function newest(rule, now) {
    if (rule.every === "hours") {
      const step = rule.hours * HOUR,
        from = rule.from || 0,
        n = Math.floor((now - from) / step);
      return n > 0 ? from + n * step : 0;
    }
    for (let i = 0; i <= 8; i++) {
      const d = onDay(rule, now, -i);
      if (d.getTime() <= now && rule.days.includes(d.getDay())) return d.getTime();
    }
    return 0;
  }
  // {slot, missed} when its time has come and was not taken yet, else null
  function due(rule, now) {
    const slot = newest(rule, now);
    return slot && slot > floor(rule, now) ? { slot, missed: now - slot > LATE_MS } : null;
  }
  // when the window should look again, 0 = never
  function wake(state, now) {
    const all = state.paused ? [] : state.list.map(r => next(r, now)).filter(Boolean);
    return all.length ? Math.min(...all) : 0;
  }
  const two = n => String(n).padStart(2, "0");
  function when(at, now) {
    const d = new Date(at),
      n = new Date(now),
      days = Math.round((new Date(d).setHours(12, 0, 0, 0) - new Date(n).setHours(12, 0, 0, 0)) / (24 * HOUR)),
      time = two(d.getHours()) + ":" + two(d.getMinutes()),
      day = { "-1": "yesterday", 0: "today", 1: "tomorrow" }[days];
    if (day) return day + " " + time;
    if (Math.abs(days) < 7) return DAY_NAMES[d.getDay()] + " " + time;
    return d.getFullYear() + "-" + two(d.getMonth() + 1) + "-" + two(d.getDate()) + " " + time;
  }
  // which entry of the choice in the settings a rule is
  function kind(rule) {
    if (!rule) return "off";
    if (rule.every === "hours") return "hours";
    const d = [...rule.days].sort().join();
    return d === ALL.join() ? "daily" : d === WORK.join() ? "work" : "days";
  }
  const RESULTS = {
    started: "started",
    busy: "skipped",
    missed: "missed, because Chilli was closed or the computer slept",
    changed:
      "not started, because the launcher was changed outside of these settings. Check it, then choose Off and your time again",
    settings: "not started, because the settings for Claude or the shell changed. Turn it off and on again",
    failed: "not started",
  };
  function resultText(rule, now) {
    const r = rule.result;
    return r ? when(r.at, now) + ", " + (RESULTS[r.kind] || "") + (r.text ? ": " + r.text : "") : "";
  }
  // why the sessions it started before keep it from starting now, "" = they do not. open: their numbers, of(id): the session
  function waits(open, of) {
    const there = open.map(of).filter(t => t && !t.ended);
    if (there.some(t => t.asking)) return "its last session waits for your answer";
    if (there.some(t => t.busy)) return "its last session is still working";
    if (there.length >= MAX_OPEN) return "its last " + MAX_OPEN + " sessions are still open, close some";
    // a full list may have forgotten one that still runs
    return open.length >= MAX_KEPT ? "close its old sessions first" : "";
  }
  const api = {
    waits,
    LATE_MS,
    MAX_RULES,
    MAX_OPEN,
    MAX_KEPT,
    DAY_NAMES,
    ALL,
    WORK,
    next,
    newest,
    due,
    wake,
    when,
    kind,
    resultText,
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.ScheduleModel = api;
})(typeof window !== "undefined" ? window : this);
