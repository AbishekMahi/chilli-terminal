// queue: the pure rules with a fake clock.   node tests/test-queue.js
"use strict";
const M = require("../web/queue-model.js");
let pass = 0,
  fail = 0;
const T = (n, c, x) => {
  let ok = false;
  try {
    ok = typeof c === "function" ? c() : c;
  } catch (e) {
    x = e.stack;
  }
  ok ? pass++ : fail++;
  if (!ok)
    console.log("FAIL " + n + (x !== undefined ? "  :: " + (typeof x === "string" ? x : JSON.stringify(x)) : ""));
};
const W = 100,
  RULE = "─".repeat(W),
  HINT = ' Try "create a util logging.py that…"';
const row = (s, e) => ({ s: s.trimEnd(), e: (e === undefined ? s : e).trimEnd() });
// a Claude Code screen as captured from the real program (2.1.355): reply, rule, input, rule, footer
function claude(reply, input, foot, after) {
  const R = ["❯ do the last thing", "", ...reply, ""].map(x => row(x));
  R.push(row(RULE));
  const cur = R.length;
  if (!input) R.push(row("❯" + HINT, "❯"));
  else input.split("\n").forEach((l, i) => R.push(row((i ? "  " : "❯ ") + l)));
  R.push(row(RULE), row(""), row(foot || "  ⏵⏵ auto mode on (shift+tab to cycle)"));
  (after || []).forEach(x => R.push(row(x)));
  return { rows: R, cur, cols: W };
}
const rd = (...a) => M.read(claude(...a), "claude", false);

/* Reading Claude Code's screen */
T("empty box with a dim hint = ready", rd(["● Done."]).st === "ready", rd(["● Done."]));
T("typed text = text", rd(["● Done."], "hello").st === "text" && rd(["● Done."], "hello").text === "hello");
T(
  "esc to interrupt = working",
  rd(["● Reading", "✻ Brewing… (3s · esc to interrupt)"]).st === "working" &&
    rd(["● x"], "", "  auto mode · esc to interrupt").st === "working",
);
T(
  "a reply that ends with ? = question",
  rd(["● I changed it.", "  Should I also update the tests?"]).st === "question",
);
const st = (...a) => rd(a).st;
T(
  "a question above numbered choices holds",
  st("● Which should I do?", "", "  1. Drop the table", "  2. Keep it") === "question" &&
    st("● Which should I do? Pick one:", "  1. Drop", "  2. Keep") === "question",
);
T(
  "above a list longer than the last six paragraphs",
  st("● Which one?", ...Array.from({ length: 12 }, (_, i) => "  " + (i + 1) + ". choice " + i)) === "question" &&
    st("● Which one?", ...Array.from({ length: 12 }, (_, i) => "  - choice " + i)) === "question",
);
T(
  "a question three paragraphs back holds",
  st(
    "● Should I delete the old file?",
    "",
    "  It is not used.",
    "",
    "  The tests pass.",
    "",
    "  I can also rename it.",
  ) === "question",
);
T(
  "one that the reply answers itself holds too (too often is fine)",
  st("● Why was it slow? A missing index.", "● Added it.") === "question",
);
T(
  "other ways to write it",
  st("● Really?!", "● ok") === "question" &&
    st("● **Shall I?**", "● ok") === "question" &&
    st("● 削除しますか？はい、いいえ", "● ok") === "question",
);
T(
  "harmless replies stay ready",
  st("● Open http://localhost:3000/?a=1&b=2 to see it.") === "ready" &&
    st("● Changed a?.b to a.b and x??y.", "  1. first", "  2. second") === "ready" &&
    st("● Done.", "", "  All 12 tests pass.", "", "  1. a", "  2. b") === "ready",
);
T(
  "a question far above the last part does not hold",
  st("● Why?", ...Array.from({ length: 6 }, (_, i) => "● Step " + i + " done.")) === "ready",
);
T(
  "API error = error",
  rd(["● API Error: 500 internal"]).st === "error" && rd(["  ⎿ Please run /login · API Error: 401"]).st === "error",
);
T(
  "a duration line under the reply does not hide the question",
  rd(["● Shall I go on?", "", "✻ Brewed for 12s"]).st === "question",
);
T(
  "no box, no dialog = unclear",
  M.read({ rows: [row("PS C:\\work> ")], cur: 0, cols: W }, "claude", false).st === "unclear",
);
T("a menu = asking, never a box", () => {
  const R = [RULE, "Do you want to proceed?", "❯ 1. Yes", "  2. No", RULE].map(x => row(x));
  return M.read({ rows: R, cur: 2, cols: W }, "claude", true).st === "asking";
});
T("the older boxed input works", () => {
  const R = ["● Done.", "╭" + RULE + "╮", "│ >  │", "╰" + RULE + "╯"].map(x => row(x));
  return M.read({ rows: R, cur: 2, cols: W }, "claude", false).st === "ready";
});
T(
  "unknown agent or no screen = unclear",
  M.read(claude(["● Done."]), "other").st === "unclear" && M.read(null, "claude").st === "unclear",
);
T("a box scrolled away (jump to bottom) = unclear", rd(["● Done.", "Jump to bottom (ctrl+End)"]).st === "unclear");

/* The limit */
const LIM = "  ⎿  You've hit your session limit · resets 3:45pm";
T("limit line", rd([LIM]).st === "limit" && rd([LIM]).limit.kind === "session" && !rd([LIM]).limit.builtin);
T(
  "85% warning is not a limit",
  rd(["● Done.", "You've used 85% of your session limit · resets 3:45pm"]).st !== "limit",
);
T(
  "quoted limit text inside a reply is not a limit",
  rd(["● The app prints: You've hit your session limit · resets 3:45pm"]).st !== "limit",
);
T("an old limit line with a newer reply is not a limit", rd([LIM, "● All fixed now."]).st === "ready");
T("Claude Code's own waiting is seen", () => {
  const l = rd([
    "  ⎿  Usage limit reached · limit resets 3:45pm",
    "     Continuing automatically at 3:45pm · esc to cancel",
  ]);
  return l.st === "limit" && l.limit.builtin;
});
T(
  "own waiting in the footer",
  () =>
    rd([LIM], "", "  Usage limit reached · limit resets 3:45pm", [
      "  Continuing automatically at 3:45pm · esc to cancel",
    ]).limit.builtin,
);
T(
  "wrapping up is still work, not a stop",
  !rd(["Usage limit reached · wrapping up · limit resets 3:45pm · clau.de/wrap-up"]).limit,
);
T(
  "weekly, opus",
  rd(["You've hit your weekly limit · resets Mon 12:00am"]).limit.kind === "weekly" &&
    rd(["You've hit your Opus limit · resets 3:45pm"]).limit.kind === "opus",
);
const at = (h, m, d) => new Date(2026, 11, d || 23, h, m || 0).getTime(),
  iso = x => (x === null ? null : new Date(x).toString());
const pr = (t, k, now) => M.parseReset(t, k, now, "Asia/Kolkata");
T("3:45pm today", pr("resets 3:45pm", "session", at(13)) === at(15, 45));
T("1:10am over midnight", pr("resets 1:10am", "session", at(22)) === at(1, 10, 24));
T("the session limit seen after its reset", pr("resets 3:45pm", "session", at(17)) === at(15, 45));
T(
  "weekday",
  pr("resets Mon 12:00am", "weekly", at(13)) === at(0, 0, 28),
  iso(pr("resets Mon 12:00am", "weekly", at(13))),
);
T("month and year, ordinal (Codex)", pr("or try again at Dec 24th, 2026 3:45 PM.", "usage", at(13)) === at(15, 45, 24));
T("same day (Codex)", pr("Try again at 3:45 PM.", "usage", at(13)) === at(15, 45));
T("a bare time that is over, not a 5-hour limit: unknown", pr("resets 3:45pm", "opus", at(17)) === null);
T("retry countdown (OpenCode)", pr("[retrying in 6h 4m attempt #1]", "usage", at(13)) === at(19, 4));
T(
  "other time zone, no time, nonsense: unknown",
  pr("resets 3:45pm (Europe/Paris)", "session", at(13)) === null &&
    pr("try again later.", "usage", at(13)) === null &&
    pr("resets 99:99pm", "session", at(13)) === null &&
    pr("resets 5", "session", at(13)) === null,
);
T("own time zone is fine", pr("resets 3:45pm (Asia/Kolkata)", "session", at(13)) === at(15, 45));
const lim = { kind: "session", text: "resets 3:45pm" },
  use = (p, ms) => ({ five: { used_percentage: p, resets_at: ms / 1000 } });
T("status numbers win when both agree", M.resetAt(lim, use(100, at(15, 44)), "claude", at(13)).at === at(15, 44));
T("they disagree: unknown", M.resetAt(lim, use(100, at(18)), "claude", at(13)).at === null);
T(
  "numbers of a window that is not full are not used",
  M.resetAt({ kind: "session", text: "" }, use(40, at(15)), "claude", at(13)).at === null,
);
T(
  "numbers of an older window alone: unknown",
  M.resetAt({ kind: "session", text: "" }, use(100, at(9)), "claude", at(13)).at === null,
);
T(
  "nothing reported: unknown",
  M.resetAt({ kind: "session", text: "" }, null, "claude", at(13)).at === null &&
    M.resetAt({ kind: "session", text: "" }, { five: { used_percentage: NaN, resets_at: "x" } }, "claude", at(13))
      .at === null,
);
T(
  "countdown words",
  M.left(59 * 60000) === "59m" &&
    M.left(125 * 60000) === "2h 5m" &&
    M.left(50 * 3600000) === "2d 2h" &&
    M.left(-1) === "now",
);

/* A driver with a fake clock */
function sim(o) {
  o = o || {};
  const s = o.s || M.fresh(),
    z = {
      s,
      now: o.now || at(13),
      sent: [],
      notes: [],
      scr: claude(["● Ready."]),
      over: {},
      result: "ok",
      asks: false,
    };
  z.tick = (n, f) => {
    for (let i = 0; i < (n || 1); i++) {
      z.now += z.dt || 1000;
      const ob = Object.assign(
        {
          ended: false,
          known: true,
          typing: false,
          quiet: 9000,
          usage: null,
          agent: z.agent || "claude",
          zone: "Asia/Kolkata",
        },
        M.read(z.scr, z.agent || "claude", z.asks),
        z.over,
      );
      const r = M.step(s, ob, z.now);
      if (r.note) z.notes.push(r.note);
      if (r.act) {
        const t = M.sending(s, r.act, ob.sig);
        if (t !== null) {
          if (f) f();
          z.sent.push(t);
          const n2 = M.sent(s, r.act, z.result, z.now);
          if (n2) z.notes.push(n2);
        }
      }
    }
    return z;
  };
  z.show = (...a) => {
    z.scr = claude(...a);
    return z;
  };
  return z;
}
const withTasks = (...a) => {
  const s = M.fresh();
  a.forEach(x => {
    const p = M.add(s, x);
    if (p) throw p;
  });
  M.resume(s);
  return s;
};
const busy = ["● Working", "✻ Brewing… (3s · esc to interrupt)"];
T("two tasks go out one by one, each after the session is idle", () => {
  const z = sim({ s: withTasks("one", "two") });
  z.tick(5);
  if (z.sent.join() !== "one") return false;
  z.show(busy).tick(30);
  if (z.sent.length !== 1) return false;
  z.show(["● Did one."]).tick(6);
  if (z.sent.join() !== "one,two") return false;
  z.show(busy).tick(5);
  z.show(["● Did two."]).tick(6);
  return (
    z.s.on === false &&
    z.s.why === "empty" &&
    z.s.tasks.every(t => t.st === "done") &&
    z.sent.length === 2 &&
    z.notes.length === 1 &&
    z.notes[0].kind === "done"
  );
});
T("not while output still arrives", () => {
  const z = sim({ s: withTasks("one") });
  z.over = { quiet: 1000 };
  z.tick(30);
  return !z.sent.length;
});
T("the user's typing wins, then it goes on", () => {
  const z = sim({ s: withTasks("one") });
  z.over = { typing: true };
  z.tick(30);
  if (z.sent.length) return false;
  z.over = {};
  z.show(["● Ready."], "half a sentence").tick(60);
  if (z.sent.length || !z.s.on) return false;
  z.show(["● Ready."]).tick(4);
  return z.sent.length === 1;
});
T("a question on the way: held, told once, never sent", () => {
  const z = sim({ s: withTasks("one") });
  z.tick(1);
  z.asks = true;
  z.scr = { rows: ["Do you want to proceed?", "❯ 1. Yes", "  2. No"].map(x => row(x)), cur: 1, cols: W };
  z.tick(300);
  return !z.sent.length && z.s.hold === "asking" && z.notes.length === 1;
});
T("a reply that ends with a question holds; the user may send the next anyway", () => {
  const z = sim({ s: withTasks("one") });
  z.show(["● Should I delete the old file?"]).tick(20);
  if (z.sent.length || z.s.hold !== "question") return false;
  z.s.okAsk = "● Should I delete the old file?";
  z.tick(4);
  return z.sent.length === 1;
});
T("'Send next anyway' works above a list, and only for that question", () => {
  const L = ["", "  1. Yes", "  2. No"],
    z = sim({ s: withTasks("one") });
  z.show(["● Drop the table?", ...L]).tick(20);
  if (z.sent.length || z.s.hold !== "question") return false;
  z.s.okAsk = rd(["● Drop the table?", ...L]).para;
  z.show(["● Drop the DATABASE?", ...L]).tick(20);
  if (z.sent.length) return false;
  z.show(["● Drop the table?", ...L]).tick(5);
  return z.sent.length === 1;
});
T("an error pauses", () => {
  const z = sim({ s: withTasks("one", "two") });
  z.tick(4);
  z.show(["● API Error: 529 overloaded"]).tick(8);
  return !z.s.on && z.s.why === "error" && z.sent.length === 1 && z.notes.length === 1;
});
T("a limit pauses the queue when continue is off", () => {
  const z = sim({ s: withTasks("one") });
  z.show([LIM]).tick(3);
  return !z.s.on && z.s.why === "limit" && !z.sent.length;
});
T("unclear for 20 s pauses; short flicker does not", () => {
  const z = sim({ s: withTasks("one") });
  const e = { rows: [row("?")], cur: 0, cols: W };
  z.scr = e;
  z.tick(5);
  if (!z.s.on) return false;
  z.tick(30);
  return !z.s.on && z.s.why === "unclear" && !z.sent.length;
});
T("no agent or unreadable screen for a minute pauses", () => {
  const z = sim({ s: withTasks("one") });
  z.over = { known: false };
  z.tick(30);
  if (!z.s.on) return false;
  z.tick(40);
  return !z.s.on && !z.sent.length;
});
T("no sign that the task started: paused, the next is not sent", () => {
  const z = sim({ s: withTasks("one", "two") });
  z.tick(4);
  z.tick(60);
  return z.sent.length === 1 && !z.s.on && z.s.why === "unclear";
});
T("the session ends: stops, the rest stays", () => {
  const z = sim({ s: withTasks("one") });
  z.over = { ended: true };
  z.tick(3);
  return !z.s.on && !z.sent.length && M.waiting(z.s).length === 1;
});
T("refused before typing: tried again, after a minute paused, task kept", () => {
  const z = sim({ s: withTasks("one") });
  z.result = "not";
  z.tick(120);
  return !z.s.on && z.s.why === "refused" && M.waiting(z.s).length === 1;
});
T("typed but Enter refused: paused and never sent again", () => {
  const z = sim({ s: withTasks("one", "two") });
  z.result = "typed";
  z.tick(60);
  return (
    z.sent.length === 1 &&
    !z.s.on &&
    z.s.tasks[0].st === "unsure" &&
    (M.resume(z.s), (z.result = "ok"), z.tick(5), z.sent.join() === "one,two")
  );
});
T("paused between the look and the send: nothing goes out", () => {
  const s = withTasks("one");
  M.pause(s);
  return M.sending(s, { kind: "task", id: 1 }, "") === null;
});
T("the PC slept: looks again before it sends", () => {
  const z = sim({ s: withTasks("one") });
  z.tick(1);
  z.dt = 3600000;
  z.tick(1);
  z.dt = 1000;
  return z.sent.length === 0 && (z.tick(3), z.sent.length === 1);
});

/* list, disk, texts */
T("edit, move, remove", () => {
  const s = withTasks("a", "b", "c");
  M.move(s, 3, -1);
  M.edit(s, 2, "B");
  M.remove(s, 1);
  return (
    M.waiting(s)
      .map(t => t.text)
      .join() === "c,B" && !M.move(s, 3, -1)
  );
});
T("a sent task cannot be edited", () => {
  const s = withTasks("a");
  s.tasks[0].st = "sent";
  return !!M.edit(s, 1, "x");
});
T("after a restart: paused, continue off, a half-sent task is not sent again", () => {
  const s = withTasks("a", "b");
  M.setCont(s, true);
  s.tasks[0].st = "sending";
  const l = M.load(JSON.parse(JSON.stringify(M.save(s))));
  const z = sim({ s: l });
  z.tick(60);
  return (
    !l.on &&
    l.why === "restart" &&
    !l.cont.on &&
    l.cont.why === "restart" &&
    l.tasks[0].st === "unsure" &&
    !z.sent.length
  );
});
T("a restored list is marked until the user resumes; a switch without a known run stays off", () => {
  const s = withTasks("a");
  M.setCont(s, true);
  s.cont.text = "go on";
  s.cont.sentFor = ["session:1"];
  const l = M.load(M.save(s));
  if (l.restored !== true || l.cont.on || l.cont.text !== "go on" || l.cont.sentFor.join() !== "session:1")
    return false;
  M.add(l, "b");
  if (!l.restored) return false;
  M.resume(l);
  return !l.restored && !M.fresh().restored;
});
T("after restart and resume the next one goes out", () => {
  const l = M.load(M.save(withTasks("a")));
  M.resume(l);
  return sim({ s: l }).tick(4).sent.join() === "a";
});
T("broken or hostile saved data", () => {
  for (const d of [
    null,
    5,
    [],
    { tasks: "x" },
    { tasks: [null, { text: 5 }, { text: "a\u001b[31m" }, { text: "ok", st: "__proto__" }], cont: 7 },
    { on: true, tasks: [{ text: "x".repeat(20000) }] },
  ]) {
    const s = M.load(d);
    if (s.on || s.cont.on || M.waiting(s).length) return false;
  }
  return true;
});
T("caps: 50 tasks, 16000 characters", () => {
  const s = M.fresh();
  for (let i = 0; i < 50; i++) if (M.add(s, "t" + i)) return false;
  return !!M.add(s, "x") && !!M.add(M.fresh(), "x".repeat(16001)) && !M.add(M.fresh(), "x".repeat(16000));
});
T("multi-line text stays as written, CRLF becomes LF", () => {
  const s = M.fresh();
  return !M.add(s, "line 1\r\n\r\n  line 2\n") && s.tasks[0].text === "line 1\n\n  line 2";
});
T(
  "hidden control and direction characters are refused",
  ["a\u001b[201~b", "a\u0000", "a\u202eb", "a\u2066b", "\u0003", "a\u009bb", "", "  \n "].every(x =>
    M.add(M.fresh(), x),
  ),
);
T(
  "normal text in any language passes",
  ["வணக்கம்", "日本 😀", "a\tb", '-- $(rm) `x` %PATH% "q"'].every(x => !M.add(M.fresh(), x)),
);
T(
  "the box holds the task: wrapped, pasted marker, long part; nothing else",
  M.holdsTask("hello\n  world again", "hello world again") &&
    M.holdsTask("[Pasted text #1 +4 lines]", "a\nb\nc\nd\ne") &&
    M.holdsTask("y".repeat(300), "x" + "y".repeat(900)) &&
    !M.holdsTask("hello world again!", "hello world again") &&
    !M.holdsTask("", "x") &&
    !M.holdsTask("[Pasted text #1 +4 lines] rm", "a") &&
    !M.holdsTask("hell", "hello"),
);

/* Continue after the reset */
const armed = now => {
  const z = sim({ now });
  M.setCont(z.s, true);
  return z;
};
T("waits for the reset + 90 s, sends once, then never again for this limit", () => {
  const z = armed(at(15, 40));
  z.show([LIM]).tick(5 * 60 + 80);
  if (z.sent.length) return false;
  z.tick(20);
  if (z.sent.join() !== M.DEFAULT_TEXT) return false;
  z.tick(3000);
  return z.sent.length === 1 && z.notes.length === 1;
});
T("the user's own text is sent", () => {
  const z = armed(at(15, 50));
  z.s.cont.text = "go on with step 3";
  z.show([LIM]).tick(5);
  return z.sent.join() === "go on with step 3";
});
T("off = nothing is sent", () => {
  const z = sim({ now: at(15, 50) });
  z.show([LIM]).tick(200);
  return !z.sent.length && z.s.lim.at === at(15, 45);
});
T("the agent continues by itself: Chilli sends nothing, ever", () => {
  const z = armed(at(15, 40));
  z.show(["Usage limit reached · limit resets 3:45pm", "Continuing automatically at 3:45pm · esc to cancel"]).tick(
    3600,
  );
  return !z.sent.length;
});
T("unknown reset: not sent, told once", () => {
  const z = armed(at(15, 40));
  z.show(["You've hit your session limit"]).tick(7200);
  return !z.sent.length && z.s.cont.why === "unknown" && z.notes.length === 1;
});
T("status numbers that come later are used", () => {
  const z = armed(at(15, 40));
  z.show(["You've hit your session limit"]).tick(10);
  z.over = { usage: use(100, at(15, 45)) };
  z.tick(500);
  return z.sent.length === 1;
});
T("text in the input: waits for the user", () => {
  const z = armed(at(15, 50));
  z.show([LIM], "my own words").tick(300);
  return !z.sent.length;
});
T("the user went on by themselves: nothing is sent", () => {
  const z = armed(at(15, 40));
  z.show([LIM]).tick(60);
  z.show(["● All fixed now."]).tick(900);
  return !z.sent.length && z.s.lim === null;
});
T("the user cancelled the agent's own waiting: off, told", () => {
  const z = armed(at(15, 50));
  z.show(["Usage limit reached · limit resets 3:45pm", "Automatic continue cancelled"]).tick(300);
  return !z.sent.length && !z.s.cont.on && z.s.cont.why === "cancelled" && z.notes.length === 1;
});
T("turned on after the cancel: works", () => {
  const z = sim({ now: at(15, 40) });
  z.show(["Usage limit reached · limit resets 3:45pm", "Automatic continue cancelled"]).tick(2);
  M.setCont(z.s, true, true);
  z.tick(500);
  return z.sent.length === 1;
});
T("clock moved forward: looks again, still once", () => {
  const z = armed(at(13));
  z.show([LIM]).tick(5);
  z.now = at(16);
  z.tick(1);
  if (z.sent.length) return false;
  z.tick(500);
  return z.sent.length === 1;
});
T("refused: tried again; typed only: off", () => {
  const z = armed(at(15, 50));
  z.result = "not";
  z.show([LIM]).tick(5);
  z.result = "typed";
  z.tick(30);
  return z.sent.length === 2 && !z.s.cont.on && z.s.cont.why === "unsure";
});
T("the limit menu: never answered, the user is told", () => {
  const z = armed(at(15, 50));
  z.asks = true;
  z.scr = {
    rows: [
      "You've hit your weekly limit · resets Mon 12:00am",
      "What do you want to do?",
      "❯ 1. Wait here, then continue automatically",
      "  2. Stop",
    ].map(x => row(x)),
    cur: 2,
    cols: W,
  };
  z.tick(500);
  return !z.sent.length && z.notes.length === 1;
});
T("queue + continue: limit in the middle, both go on", () => {
  const z = sim({ s: withTasks("one", "two"), now: at(15, 40) });
  M.setCont(z.s, true);
  z.tick(4);
  z.show(busy).tick(5);
  z.show([LIM]).tick(420);
  if (z.sent.join() !== "one," + M.DEFAULT_TEXT) return false;
  z.show(busy).tick(5);
  z.show(["● Did one."]).tick(8);
  return z.sent[2] === "two";
});

/* Codex and OpenCode: from their sources, not live */
const cx = (lines, cur) => ({ rows: lines.map(x => row(x, x.replace("Ask Codex to do anything", ""))), cur, cols: W });
T("codex: ready, text, working, limit", () => {
  const r = (a, c) => M.read(cx(a, c), "codex", false);
  return (
    r(["• Done.", "", "› Ask Codex to do anything", "", "  ? for shortcuts"], 2).st === "ready" &&
    r(["• Done.", "", "› hello"], 2).st === "text" &&
    r(["• Working (3s • esc to interrupt)", "", "› Ask Codex to do anything"], 2).st === "working" &&
    r(["■ You’ve hit your usage limit. Upgrade to Pro. Try again at 3:45 PM.", "", "› Ask Codex to do anything"], 2)
      .st === "limit"
  );
});
T("codex: continue after the reset; no time = unknown", () => {
  const z = armed(at(15, 50));
  z.agent = "codex";
  z.now = at(15, 40);
  z.scr = cx(["■ You’ve hit your usage limit. Try again at 3:45 PM.", "", "› Ask Codex to do anything"], 2);
  z.tick(500);
  const y = armed(at(15, 50));
  y.agent = "codex";
  y.scr = cx(["■ You’ve hit your usage limit. Try again later.", "", "› Ask Codex to do anything"], 2);
  y.tick(500);
  return z.sent.length === 1 && !y.sent.length;
});
T("opencode: retries by itself, nothing is sent", () => {
  const z = armed(at(13));
  z.agent = "opencode";
  z.scr = cx(
    [
      "┃ do it",
      "",
      "  Free usage exceeded, subscribe to Go [retrying in 2m attempt #1] esc interrupt",
      "",
      '┃ Ask anything… "Fix it"',
    ],
    4,
  );
  z.tick(1000);
  return !z.sent.length && z.s.lim && z.s.lim.builtin && z.s.lim.at !== null;
});

/* A restart of the window: the switch and the text are kept, the screen is checked again */
const RUN = "4711.1800000000/claude";
// a session whose switch was turned on, seen once, then saved and read again as after a restart of the window
function restarted(o) {
  o = o || {};
  const a = sim({ now: o.before || at(13) });
  M.setCont(a.s, true);
  a.s.cont.text = o.text || "go on with step 3";
  a.over = { ses: RUN };
  a.show(o.screen || [LIM]).tick(3);
  const b = sim({ s: M.load(JSON.parse(JSON.stringify(M.save(a.s)))), now: o.now || at(15, 50) });
  if (!o.held) M.release(b.s); // the user pressed Go on
  b.over = { ses: o.ses === undefined ? RUN : o.ses };
  return b.show(o.screen || [LIM]);
}
T("still on after a restart, with the user's text, sent once", () => {
  const z = restarted();
  if (!z.s.cont.on || z.s.cont.text !== "go on with step 3") return false;
  z.tick(2);
  if (z.sent.length) return false; // not before the screen was seen idle again
  z.tick(3000);
  return z.sent.join() === "go on with step 3" && !z.s.cont.on && z.s.cont.sent.text === "go on with step 3";
});
T("restart before the reset: waits for it", () => {
  const z = restarted({ now: at(14) });
  z.tick(5);
  return !z.sent.length && z.s.lim.at === at(15, 45);
});
T("restart: the limit is no longer on the screen, nothing is sent", () => {
  const z = restarted();
  z.show(["● All fixed now."]).tick(600);
  return !z.sent.length;
});
T("restart: a question, a password prompt or the choices of the agent get nothing", () => {
  const q = restarted();
  q.show([LIM, "● Should I drop the table?"]).tick(600);
  const p = restarted();
  p.scr = { rows: [row(LIM), row("[sudo] password for me:")], cur: 1, cols: W };
  p.tick(600);
  const m = restarted();
  m.asks = true;
  m.scr = { rows: [LIM, "What do you want to do?", "❯ 1. Wait here", "  2. Stop"].map(x => row(x)), cur: 2, cols: W };
  m.tick(600);
  return !q.sent.length && !p.sent.length && !m.sent.length;
});
T("restart: unsent text of the user, or the user typing, holds it", () => {
  const a = restarted();
  a.show([LIM], "my own words").tick(600);
  const b = restarted();
  b.over.typing = true;
  b.tick(600);
  return !a.sent.length && !b.sent.length;
});
T("restart: another run or another agent under the same tab: off, told, nothing sent", () =>
  ["9999.1800000001/claude", "4711.1800000000/codex"].every(ses => {
    const z = restarted({ ses });
    z.tick(600);
    return !z.sent.length && !z.s.cont.on && z.s.cont.why === "other" && z.notes.length === 1;
  }),
);
T("restart: a run that cannot be named yet gets nothing", () => {
  const z = restarted({ ses: "" });
  z.tick(600);
  if (z.sent.length || !z.s.cont.on) return false;
  z.over = { ses: RUN };
  z.tick(5);
  return z.sent.length === 1;
});
T("after a send, a restart does not send again and keeps the note", () => {
  const z = restarted();
  z.tick(5);
  const l = M.load(M.save(z.s));
  M.release(l);
  const y = sim({ s: l, now: at(16) });
  y.over = { ses: RUN };
  y.show([LIM]).tick(3000);
  return (
    !y.sent.length && !l.cont.on && l.cont.why === "sent" && l.cont.sent.unseen && !M.empty(l) && l.cont.sent.at > 0
  );
});
T("closed while the text was being typed: off and not typed again", () => {
  const z = restarted();
  M.sending(z.s, { kind: "continue", key: "session:x" }, "");
  const l = M.load(M.save(z.s));
  return !l.cont.on && l.cont.why === "unsure";
});
T("a text in the file that does not pass is not used, and the switch stays off", () =>
  ["a\u001b[201~b", "x".repeat(17000), "", 5].every(text => {
    const l = M.load({ cont: { on: true, ses: RUN, text } });
    return !l.cont.on && l.cont.text === M.DEFAULT_TEXT;
  }),
);
T("Codex: a restart after the reset still knows the time; hours later it does not guess", () => {
  const screen = ["■ You’ve hit your usage limit. Try again at 3:45 PM.", "", "› Ask Codex to do anything"];
  const run = now => {
    const a = sim({ now: at(15) });
    a.agent = "codex";
    a.over = { ses: "1.2/codex" };
    M.setCont(a.s, true);
    a.scr = cx(screen, 2);
    a.tick(3);
    const b = sim({ s: M.load(M.save(a.s)), now });
    M.release(b.s);
    b.agent = "codex";
    b.over = { ses: "1.2/codex" };
    b.scr = cx(screen, 2);
    return b.tick(60).sent.length;
  };
  return run(at(16)) === 1 && run(at(23)) === 0;
});

/* The switch from the file waits for one click; the agent must still be the same */
T("restart: held until the user says go on, then sent once", () => {
  const z = restarted({ held: true });
  z.tick(3000);
  if (z.sent.length || !z.s.cont.on || !z.s.cont.held || !z.s.cont.confirmed) return false;
  if (M.sending(z.s, { kind: "continue", key: "session:x" }, "") !== null) return false;
  M.release(z.s);
  z.tick(10);
  return z.sent.length === 1;
});
T("restart: a held switch of another run is off before anyone is asked about it", () => {
  const z = restarted({ held: true, ses: "9.9.9.9/claude" });
  z.tick(10);
  return !z.s.cont.on && !z.s.cont.confirmed && z.s.cont.why === "other";
});
T("held again after a second restart", () => {
  const z = restarted({ held: true });
  return M.load(M.save(z.s)).cont.held === true;
});
T("no agent any more: off at once, told, and not on again by itself", () => {
  const z = armed(at(15, 50));
  z.over = { ses: RUN };
  z.show([LIM]).tick(1);
  z.over = { known: false, gone: true, ses: "" };
  z.tick(1);
  if (z.s.cont.on || z.s.cont.why !== "gone" || z.notes.length !== 1) return false;
  z.over = { ses: RUN };
  z.tick(600);
  return !z.sent.length;
});
T("what was sent is recorded, also when the text is changed while it is typed", () => {
  const s = M.fresh();
  M.setCont(s, true);
  s.cont.text = "first";
  const act = { kind: "continue", key: "session:1" };
  M.sending(s, act, "");
  s.cont.text = "second";
  M.sent(s, act, "ok", at(16));
  return s.cont.sent.text === "first";
});
T("the notice shows the length and both ends of a long text", () => {
  const long = "start " + "x".repeat(400) + " the end";
  return (
    M.ends("go on") === "5 characters: “go on”" &&
    M.ends(long).startsWith("414 characters: “start ") &&
    M.ends(long).endsWith(" the end”") &&
    M.ends(long).length < 180
  );
});

/* An old answer about which agent runs in a session is not typed on */
T("who: only an answer that is new and came after the last question", () => {
  const w = { got: true, asked: 1000, answered: 1100 };
  return (
    M.freshWho(w, 1200) &&
    M.freshWho(w, 1100 + M.WHO_FRESH_MS) &&
    !M.freshWho(w, 1101 + M.WHO_FRESH_MS) && // stale
    !M.freshWho({ ...w, asked: 1150 }, 1200) && // asked again, not answered yet
    !M.freshWho({ got: false, asked: 1000 }, 1001) &&
    !M.freshWho(undefined, 0)
  );
});
T("restart: without the name of the run nothing is sent, also for a switch just turned on", () => {
  const z = armed(at(15, 50));
  z.over = { ses: "" };
  z.show([LIM]).tick(600);
  return !z.sent.length;
});

/* Codex: the messages of openai/codex (protocol/src/error.rs), made up into screens. Not seen on the real program */
T("codex: the long limit message wrapped over several rows", () => {
  const s = cx(
    [
      "• Done.",
      "",
      "■ You've hit your usage limit. Upgrade to Pro (https://openai.com/chatgpt/pricing), visit",
      "https://chatgpt.com/codex/settings/usage to purchase more credits or try again at 3:45 PM.",
      "",
      "› Ask Codex to do anything",
      "",
      "  100% context left · ? for shortcuts",
    ],
    5,
  );
  const r = M.read(s, "codex", false);
  return r.st === "limit" && M.parseReset(r.limit.text, r.limit.kind, at(13), "Asia/Kolkata") === at(15, 45);
});
T("codex: the offer to switch the model at the limit is never answered", () => {
  const z = armed(at(15, 50));
  z.agent = "codex";
  z.scr = cx(
    [
      "■ You’ve hit your usage limit. Try again at 3:45 PM.",
      "",
      "  Approaching rate limits",
      "  Switch to a smaller model for lower credit usage?",
      "› 1. Switch",
      "  2. Keep current model",
    ],
    4,
  );
  z.tick(600);
  return !z.sent.length;
});

/* Hostile input */
T("one tick of the user = one continue, also when the screen shows a new limit later", () => {
  const z = armed(at(15, 50));
  z.show([LIM]).tick(5);
  z.show(["  ⎿  Your usage limit has reset"]).tick(9000);
  return z.sent.length === 1 && !z.s.cont.on;
});
T("ticked again for the next limit within the hour: waits for that reset", () => {
  const z = armed(at(15, 50));
  z.show([LIM]).tick(5);
  M.setCont(z.s, true);
  z.show(busy).tick(5);
  z.show(["  ⎿  You've hit your session limit · resets 4:10pm"]).tick(60);
  if (z.sent.length !== 1 || !z.s.cont.on) return false;
  z.tick(1400);
  return z.sent.length === 2;
});
T("limit text while the numbers say 40%: nothing is sent", () => {
  const z = armed(at(15, 50));
  z.over = { usage: use(40, at(18)) };
  z.show([LIM]).tick(300);
  return !z.sent.length;
});
T(
  "a question followed by more words, or by a last line",
  rd(["● Should I drop the table? Reply yes or no."]).st === "question" &&
    rd(["● Should I drop the table?", "● Let me know."]).st === "question",
);
T(
  "opencode: a draft with an empty last line is text",
  M.read(cx(["┃ hello", "", "┃ delete the old", "┃ "], 3), "opencode", false).st === "text",
);
T(
  "codex / opencode: anything like a question stops, box or not",
  M.read(cx(["• Done.", "", "› Ask Codex to do anything"], 2), "codex", true).st === "asking",
);
T("too much text for the saved file is refused", () => {
  const s = M.fresh();
  for (let i = 0; i < 6; i++) if (M.add(s, "x".repeat(16000))) return false;
  return !!M.add(s, "x".repeat(16000)) && !!M.edit(s, 1, "y".repeat(16001));
});

console.log("queue: " + pass + " passed, " + fail + " failed");
process.exit(fail ? 1 : 0);
