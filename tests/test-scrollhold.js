// Holding terminal output while the wheel moves (web/scrollhold.js).
"use strict";
const assert = require("assert");
const H = require("../web/scrollhold.js");
let n = 0;
const ok = (name, fn) => {
  fn();
  n++;
  console.log("ok", name);
};
ok("no wheel yet: never hold", () => assert.strictEqual(H.shouldHold(10000, -1e9, null), false));
ok("wheel just moved: hold", () => assert.strictEqual(H.shouldHold(1000, 900, null), true));
ok("wheel quiet for QUIET ms: write", () => assert.strictEqual(H.shouldHold(1000 + H.QUIET, 1000, null), false));
ok("queue in arrival order with char count", () => {
  let q = H.push(null, "ab", 100);
  q = H.push(q, "\x1b[2K", 120);
  q = H.push(q, "é✳", 130);
  assert.deepStrictEqual(H.take(q), { text: "ab\x1b[2Ké✳", chars: 2 + 4 + 2 });
  assert.strictEqual(q.since, 100);
});
ok("continuous scrolling: queue written after MAXHOLD", () => {
  const q = H.push(null, "x", 0);
  assert.strictEqual(H.shouldHold(H.MAXHOLD - 1, H.MAXHOLD - 10, q), true);
  assert.strictEqual(H.shouldHold(H.MAXHOLD, H.MAXHOLD - 10, q), false);
  assert.strictEqual(H.due(H.MAXHOLD, H.MAXHOLD - 10, q), true);
});
ok("big queue written at MAXCHARS (stays under the host's 400000 flow-control window)", () => {
  assert.ok(H.MAXCHARS < 400000);
  const q = H.push(null, "y".repeat(H.MAXCHARS), 0);
  assert.strictEqual(H.shouldHold(10, 5, q), false);
  assert.strictEqual(H.due(10, 5, q), true);
});
ok("due: nothing queued -> false; wheel still moving -> false; wheel quiet -> true", () => {
  assert.strictEqual(H.due(10, 5, null), false);
  const q = H.push(null, "z", 0);
  assert.strictEqual(H.due(100, 50, q), false);
  assert.strictEqual(H.due(50 + H.QUIET, 50, q), true);
});
ok("after a MAXHOLD flush a new queue starts (output keeps flowing every MAXHOLD ms)", () => {
  assert.strictEqual(H.shouldHold(5000, 4990, null), true);
});
ok("wheel belongs to the program (alternate screen / mouse reporting): never hold", () => {
  assert.strictEqual(H.shouldHold(1000, 990, null, true), false);
  assert.strictEqual(H.shouldHold(1000, 990, null, false), true);
});
ok("queue of a tab that switched to a full-screen program is due at once", () => {
  const q = H.push(null, "a", 990);
  assert.strictEqual(H.due(1000, 995, q, false), false);
  assert.strictEqual(H.due(1000, 995, q, true), true);
});
// The terminal under the wheel is not held while it sits at the bottom (wheelFollows)
ok("atBottom: viewport at the bottom (viewportY == baseY) = follows", () => {
  assert.strictEqual(H.atBottom({ viewportY: 500, baseY: 500 }), true);
  assert.strictEqual(H.atBottom({ viewportY: 0, baseY: 0 }), true);
});
ok("atBottom: scrolled up = held like the rest", () =>
  assert.strictEqual(H.atBottom({ viewportY: 480, baseY: 500 }), false),
);
ok("atBottom: unreadable buffer = not at the bottom (held, never a silent pass)", () => {
  assert.strictEqual(H.atBottom(null), false);
  assert.strictEqual(H.atBottom({}), false);
});
// the page's rule, run from the real source: hold = !(program || (wheel target && at bottom))
{
  const { coreRaw, declaration } = require("./source.js");
  const app = coreRaw();
  const vm = require("vm");
  const sb = { ScrollHold: H, SCROLLFIX: { altPass: true }, wheelTab: null };
  vm.createContext(sb);
  vm.runInContext(
    "let wheelTab=null;" +
      ["wheelIsProgram", "wheelFollows", "holdPass"].map(name => declaration(app, name)).join("\n") +
      "\nthis.set=t=>{wheelTab=t};this.holdPass=holdPass;",
    sb,
  );
  const term = (vy, by, alt, mouse) => ({
    term: {
      modes: { mouseTrackingMode: mouse || "none" },
      buffer: { active: { type: alt ? "alternate" : "normal", viewportY: vy, baseY: by } },
    },
  });
  const now = 1000,
    wheel = 990;
  ok("page: the wheeled terminal at the bottom is not held (output flows)", () => {
    const a = term(200, 200);
    sb.set(a);
    assert.strictEqual(H.shouldHold(now, wheel, null, sb.holdPass(a)), false);
  });
  ok("page: the wheeled terminal scrolled up IS held", () => {
    const a = term(150, 200);
    sb.set(a);
    assert.strictEqual(H.shouldHold(now, wheel, null, sb.holdPass(a)), true);
  });
  ok("page: another session at the bottom IS held while a wheel moves elsewhere", () => {
    const a = term(200, 200),
      b = term(200, 200);
    sb.set(a);
    assert.strictEqual(H.shouldHold(now, wheel, null, sb.holdPass(b)), true);
    sb.set(null);
    assert.strictEqual(H.shouldHold(now, wheel, null, sb.holdPass(b)), true);
  });
  ok("page: a held queue of the wheeled terminal is due once it is back at the bottom", () => {
    const a = term(150, 200);
    sb.set(a);
    const q = H.push(null, "x", 995);
    assert.strictEqual(H.due(now, wheel, q, sb.holdPass(a)), false);
    a.term.buffer.active.viewportY = 200;
    assert.strictEqual(H.due(now, wheel, q, sb.holdPass(a)), true);
  });
  ok("page: less/vim/htop (alternate screen, mouse reporting) still never held", () => {
    sb.set(null);
    assert.strictEqual(H.shouldHold(now, wheel, null, sb.holdPass(term(0, 0, true))), false);
    assert.strictEqual(H.shouldHold(now, wheel, null, sb.holdPass(term(0, 50, false, "any"))), false);
  });
}
console.log(`scrollhold: ${n} passed`);
