// The scan of a session's screen after output (web/ui-agent.js) runs at most ten times a second. These checks show that nothing can
// be typed, answered or allowed on the picture of an older scan: node tests/test-fence-scan.js
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm");
const web = name => fs.readFileSync(path.join(__dirname, "..", "web", name), "utf8").replace(/\r\n/g, "\n");
let passed = 0,
  failed = 0;
const ok = (name, good, seen) => {
  good ? passed++ : failed++;
  if (!good) console.log("FAIL " + name + (seen === undefined ? "" : "  " + JSON.stringify(seen)));
};
const app = require("./source.js").coreRaw();
const func = name => {
  const from = app.indexOf("\nfunction " + name + "(") + 1;
  return app.slice(from, app.indexOf("\n}\n", from) + 2);
};
const constant = name => {
  const from = app.indexOf("\nconst " + name + " ") + 1;
  return app.slice(from, app.indexOf(";\n", from) + 1).replace("const ", "var ");
};

// a page with one session and a clock of its own
function world() {
  let now = 1e6,
    next = 1,
    scans = 0;
  const timers = new Map(),
    sent = [],
    typed = [];
  const element = () => ({
    style: {},
    dataset: {},
    classList: { toggle() {}, add() {}, remove() {}, contains: () => false },
    append() {},
    appendChild() {},
    setAttribute() {},
    removeAttribute() {},
  });
  const box = {
    console,
    TextEncoder,
    performance: { now: () => now },
    setTimeout: (fn, ms, ...args) => (timers.set(next, { at: now + (ms || 0), fn, args }), next++),
    clearTimeout: id => timers.delete(id),
    J: o => sent.push(o),
    tabs: [],
    byId: {},
    settingsPages: {},
    CFG: {},
    store: { get: (k, d) => d },
    document: {
      createElement: element,
      head: { appendChild() {} },
      querySelector: () => null,
      querySelectorAll: () => [],
      addEventListener() {},
    },
    $: () => null,
    checkAttention() {},
    scanAttention() {},
    newTab: () => null,
    closeTab(t) {
      box.tabs.splice(box.tabs.indexOf(t), 1);
      delete box.byId[t.id];
    },
    setKind() {},
    items: () => [],
    route() {},
    loadScript: async name => vm.runInContext(web(name), box),
  };
  vm.createContext(box);
  box.window = box.self = box;
  vm.runInContext(
    [
      ...["FENCE_RE", "FENCE_SECRET"].map(constant),
      ...["screenLines", "fenceSelector", "fenceSecret"].map(func),
      web("ui-agent.js"),
    ].join("\n"),
    box,
  );
  const t = { id: 1, kind: "claude", rows: ["ready"], _seqParsed: 1, asking: false, lastOut: 0 };
  const buffer = {
    type: "normal",
    get length() {
      return t.rows.length;
    },
    baseY: 0,
    get cursorY() {
      return t.rows.length - 1;
    },
    getLine: i => {
      if (i === 0) scans++;
      return t.rows[i] === undefined ? undefined : { isWrapped: false, translateToString: () => t.rows[i] };
    },
  };
  t.term = {
    rows: 24,
    write: (data, done) => done && done(),
    input: data => typed.push(data),
    paste: data => typed.push(data),
    buffer: { active: buffer },
  };
  box.tabs.push(t);
  box.byId[1] = t;
  return {
    box,
    t,
    sent,
    typed,
    timers,
    scans: () => scans,
    // a piece of output: the screen is this now
    draw(rows) {
      t.rows = rows;
      t._seqParsed++;
      box.scanAttention(t, "x");
    },
    tick(ms) {
      const end = now + ms;
      for (;;) {
        const due = [...timers].filter(([, x]) => x.at <= end).sort((a, b) => a[1].at - b[1].at)[0];
        if (!due) break;
        timers.delete(due[0]);
        now = due[1].at;
        due[1].fn(...due[1].args);
      }
      now = end;
    },
    told: () => sent.filter(o => o.t === "uiAsk").pop(),
    fence: () => box.uiAgentFence({ sessions: [1] }).data.sessions[0],
    async call(op, args) {
      box.route({ t: "uiAgent", rid: next, op, args: { session: 1, seq: t._seqParsed, ...args } });
      for (let i = 0; i < 20; i++) await null;
      await new Promise(setImmediate);
      return sent.filter(o => o.t === "uiAgentRes").pop();
    },
  };
}
const QUESTION = ["Bash command", "  rm -rf build", "Do you want to proceed?", "❯ 1. Yes", "  2. No"];

(async () => {
  let w = world();
  w.draw(["a"]);
  const first = w.scans();
  for (let i = 0; i < 50; i++) w.draw(["line " + i]);
  ok("a burst is not scanned piece by piece", w.scans() === first && w.timers.size === 1, w.scans());
  ok("between two scans the state is not known", w.t.fenceAsk === null);
  w.box.uiAgentPush(w.t);
  ok("and the window is told so", w.told().known === false, w.told());
  w.tick(100);
  ok(
    "the scan after the burst settles it",
    w.t.fenceAsk === false && w.told().known === true && w.scans() === 2 * first,
  );
  ok("no timer is left", w.timers.size === 0);

  // a question comes in between two scans
  w = world();
  w.draw(["a"]);
  w.draw(QUESTION);
  ok("a question between two scans is not seen yet", w.t.fenceAsk === null && !w.told().asking);
  ok("a request for the state looks at the screen of now", w.fence().asking === true, w.fence());
  w = world();
  w.draw(["a"]);
  w.draw(QUESTION);
  ok("an agent may not move the focus there", /waiting on a prompt/.test(w.box.UiAgentCtx.focusable(w.t)));
  ok("its status is asking", w.box.uiAgentStatusOf(w.t) === "asking");
  w.box.route({ t: "uiAgentSwitch", on: true, shot: false, type: true, answer: true, read: true });
  let r = await w.call("type", { text: "x" });
  ok("typing is refused", r.ok === false && /asking a question/.test(r.message) && !w.typed.length, r);
  w.t.fenceAsk = null;
  r = await w.call("enter", {});
  ok("Enter is refused", r.ok === false && /asking something/.test(r.message) && !w.typed.length, r);
  w.t.fenceAsk = false; // even a wrong old answer changes nothing
  r = await w.call("type", { text: "x" });
  ok("an old 'no question' allows nothing", r.ok === false && !w.typed.length, r);
  w.draw(["ready"]);
  r = await w.call("type", { text: "x" });
  ok("typing works once the screen of now has no question", r.ok === true && w.typed.join() === "x", r);

  // a question goes away between two scans
  w = world();
  w.draw(QUESTION);
  ok("a question after a pause is seen at once", w.t.fenceAsk === true && w.told().asking === true);
  w.draw(["done"]);
  w.box.uiAgentPush(w.t);
  ok("it stays one until a scan says it is gone", w.told().asking === true && w.told().known === false, w.told());
  w.tick(100);
  ok("then the window hears it", w.told().asking === false && w.told().known === true, w.told());

  // a phone was shown a question, or somebody answered one: every piece counts
  w = world();
  w.draw(QUESTION);
  w.t._phoneAsk = { raw: "shown", D: {} };
  const number = w.t._askNo || 0;
  w.draw(["done"]);
  ok("a question a phone was shown gets a new number with the very next piece", w.t._askNo === number + 1, w.t._askNo);
  w = world();
  w.draw(QUESTION);
  w.t._answered = "hash";
  w.draw(QUESTION);
  ok("an answered question stays answered while it is on the screen", w.t._answered === "hash");
  w.draw(["done"]);
  ok("gone for one piece: the next one may be answered again", w.t._answered === null);

  w = world();
  w.draw(["a"]);
  w.draw(["b"]);
  w.box.closeTab(w.t);
  const count = w.sent.length;
  w.tick(1000);
  ok("a closed session leaves no timer and says nothing more", !w.timers.size && w.sent.length === count);

  const source = web("ui-agent.js"),
    actions = source.slice(source.indexOf("  async function drive("));
  ok("no action reads the kept scan", actions.length > 1000 && !/\.fenceAsk\b|_wasAsking/.test(actions));
  for (const name of fs
    .readdirSync(path.join(__dirname, "..", "web"))
    .filter(n => /\.js$/.test(n) && n !== "ui-agent.js"))
    if (/\.fenceAsk\b/.test(web(name))) ok(name + " does not read the kept scan", false);

  console.log("fence scan: " + passed + "/" + (passed + failed) + " passed");
  process.exit(failed ? 1 : 0);
})();
