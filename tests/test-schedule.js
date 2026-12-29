// node tests/test-schedule.js : when a launcher starts by itself (web/schedule-model.js), also around the change of the clocks.
"use strict";
process.env.TZ = "Europe/Berlin";
const assert = require("assert"),
  fs = require("fs"),
  path = require("path");
const M = require("../web/schedule-model.js");
const at = s => new Date(s).getTime(),
  HOUR = 3600000;
const rule = (more = {}) => ({ id: 1, every: "days", days: M.ALL, at: "08:00", hours: 1, from: 0, last: 0, ...more });

// the next time
assert.strictEqual(M.next(rule(), at("2026-12-29T07:59")), at("2026-12-29T08:00"));
assert.strictEqual(
  M.next(rule(), at("2026-12-29T08:00")),
  at("2026-12-30T08:00"),
  "the same minute is not the next one",
);
assert.strictEqual(M.next(rule({ days: M.WORK }), at("2027-01-01T09:00")), at("2027-01-04T08:00"), "Friday to Monday");
assert.strictEqual(M.next(rule({ days: [2] }), at("2026-12-29T08:00")), at("2027-01-05T08:00"), "once a week");
assert.strictEqual(M.next(rule({ days: [] }), at("2026-12-29T08:00")), 0);

// due, late, missed, taken
const noon = at("2026-12-29T12:00");
assert.strictEqual(M.due(rule({ at: "12:01" }), noon).slot, at("2026-12-28T12:01"), "only yesterday's has come");
assert.deepStrictEqual(M.due(rule({ at: "12:00" }), noon), { slot: noon, missed: false });
assert.strictEqual(M.due(rule({ at: "10:00" }), noon).missed, false, "two hours late still runs");
assert.strictEqual(M.due(rule({ at: "09:59" }), noon).missed, true);
assert.strictEqual(M.due(rule({ at: "12:00", last: noon }), noon), null, "never twice");
assert.strictEqual(
  M.due(rule({ at: "11:00", from: noon - 1000 }), noon),
  null,
  "a time before it was set is not caught up",
);
assert.strictEqual(
  M.due(rule({ at: "12:00", last: noon + 400 * 24 * HOUR }), noon).slot,
  noon,
  "a wrong clock does not stop it",
);

// every few hours
const few = rule({ every: "hours", hours: 6, from: noon });
assert.strictEqual(M.next(few, noon), noon + 6 * HOUR);
assert.strictEqual(M.due(few, noon + 5 * HOUR), null);
assert.deepStrictEqual(M.due({ ...few, last: noon + 6 * HOUR }, noon + 25 * HOUR), {
  slot: noon + 24 * HOUR,
  missed: false,
});

// the clocks go forward at 02:00 and back at 03:00
assert.strictEqual(M.next(rule(), at("2026-03-28T09:00")), at("2026-03-29T08:00"), "08:00 stays 08:00");
assert.strictEqual(at("2026-03-29T08:00") - at("2026-03-28T08:00"), 23 * HOUR);
const gap = rule({ at: "02:30" }),
  jumped = M.next(gap, at("2026-03-28T12:00"));
assert.strictEqual(jumped, at("2026-03-29T03:30"), "a time that does not exist comes an hour later");
assert.strictEqual(M.next(gap, jumped), at("2026-03-30T02:30"));
const twice = M.next(gap, at("2026-10-24T12:00"));
assert.strictEqual(M.due({ ...gap, last: twice }, twice + HOUR), null, "the hour that comes twice counts once");
assert.strictEqual(M.next(gap, twice), at("2026-10-26T02:30"));

// the wake-up time and the words
assert.strictEqual(M.wake({ paused: false, list: [] }, noon), 0);
assert.strictEqual(M.wake({ paused: true, list: [few] }, noon), 0);
assert.strictEqual(M.wake({ paused: false, list: [few, rule({ at: "13:00" })] }, noon), at("2026-12-29T13:00"));
assert.strictEqual(M.when(at("2026-12-30T08:05"), noon), "tomorrow 08:05");
assert.strictEqual(M.when(at("2027-01-02T08:05"), noon), "Sat 08:05");
assert.deepStrictEqual([null, few, rule(), rule({ days: [5, 4, 3, 2, 1] }), rule({ days: [0] })].map(M.kind), [
  "off",
  "hours",
  "daily",
  "work",
  "days",
]);
assert.ok(/skipped: x$/.test(M.resultText(rule({ result: { at: noon, kind: "busy", text: "x" } }), noon)));

// earlier sessions, by their number: a new name changes nothing
const open = { 4: { busy: true, name: "renamed" }, 5: { ended: true, busy: true }, 6: {}, 7: { asking: true } },
  of = id => open[id];
assert.ok(/still working/.test(M.waits([4], of)));
assert.ok(/your answer/.test(M.waits([4, 7], of)));
assert.strictEqual(M.waits([5, 6, 99], of), "");
assert.ok(/still open/.test(M.waits([1, 2, 3, 4, 5], () => ({}))));
assert.ok(M.waits(Array(M.MAX_KEPT).fill(99), of), "a full list starts nothing");

// nothing but the page of the settings sets a schedule: no agent call, config import, suggestion or style file names one
const web = f => fs.readFileSync(path.join(__dirname, "..", "web", f), "utf8");
for (const f of fs.readdirSync(path.join(__dirname, "..", "web")).filter(f => f.endsWith(".js")))
  if (f !== "schedule.js") assert.ok(!/schedPut|schedPause|schedTake/.test(web(f)), f + " must not set a schedule");
console.log("ok: launchers that start by themselves");
