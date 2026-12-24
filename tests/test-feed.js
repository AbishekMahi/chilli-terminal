// The search for file names in terminal output (web/feed.js): collected pieces, cut names, limits, closed sessions.
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm"),
  assert = require("assert");
let passed = 0,
  failed = 0;
const check = (name, fn) => {
  try {
    fn();
    passed++;
  } catch (e) {
    failed++;
    console.log("FAIL " + name + " " + e.message);
  }
};

// a page with a clock of its own: tick(ms) runs the timers that are due
function page() {
  let now = 0,
    next = 1;
  const timers = new Map(),
    images = [];
  const box = {
    Os: { mac: false, native: s => s.replace(/\//g, "\\") },
    byId: {},
    tabs: [],
    CHATP: "chat",
    V: { path: "" },
    images,
    setTimeout: (fn, ms, ...args) => (timers.set(next, { at: now + ms, fn, args }), next++),
    clearTimeout: id => timers.delete(id),
    setInterval() {},
    IntersectionObserver: class {},
    absPath: (p, cwd) => (/^[A-Za-z]:/.test(p) ? p : cwd + "\\" + p),
    capSet() {},
    longerLinks: require("../web/safe.js").longerLinks,
    scanImages: (t, text) => images.push(text),
    J() {},
    closeTab(t) {
      delete box.byId[t.id];
    },
    route() {},
  };
  box.window = box;
  vm.createContext(box);
  vm.runInContext(fs.readFileSync(path.join(__dirname, "..", "web", "feed.js"), "utf8"), box);
  const tick = ms => {
    const end = now + ms;
    for (;;) {
      const due = [...timers].filter(([, x]) => x.at <= end).sort((a, b) => a[1].at - b[1].at)[0];
      if (!due) break;
      timers.delete(due[0]);
      now = due[1].at;
      due[1].fn(...due[1].args);
    }
    now = end;
  };
  const session = () => (box.byId[1] = { id: 1, cwd: "C:\\code" });
  const names = t => [...(t.fseen || [])];
  return { box, timers, images, tick, session, names };
}

check("nothing is searched before the time is up, then everything at once", () => {
  const p = page(),
    t = p.session();
  for (let i = 0; i < 20; i++) p.box.scanFiles(t, "see src/a" + i + ".ts now\r\n");
  assert.strictEqual(p.names(t).length, 0);
  assert.strictEqual(p.timers.size, 1);
  p.tick(250);
  assert.strictEqual(p.names(t).length, 20);
  assert.strictEqual(p.images.length, 1);
});
check("a name cut between two pieces is found whole, and only whole", () => {
  const p = page(),
    t = p.session();
  p.box.scanFiles(t, "wrote src/app.js");
  p.tick(250);
  p.box.scanFiles(t, "on and more\r\n");
  p.tick(1000);
  assert.deepStrictEqual(p.names(t), ["c:\\code\\src/app.json"]);
});
check("a name at the very end is found when nothing follows, and the timer stops", () => {
  const p = page(),
    t = p.session();
  p.box.scanFiles(t, "wrote src/app.js");
  p.tick(500);
  assert.deepStrictEqual(p.names(t), ["c:\\code\\src/app.js"]);
  p.tick(500); // the question to the program whether it exists
  assert.strictEqual(p.timers.size, 0);
});
check("a full path with spaces is asked for whole", () => {
  const p = page(),
    t = p.session();
  p.box.scanFiles(t, "- C:\\My tour\\night one\\REPORT.md:12 done\r\nnext line.md\r\n");
  p.tick(250);
  assert.ok(p.names(t).includes("c:\\my tour\\night one\\report.md"), p.names(t).join(" | "));
  assert.ok(!p.names(t).some(x => /[\r\n]/.test(x)));
});
check("the collected text has a limit and keeps the newest", () => {
  const p = page(),
    t = p.session();
  p.box.scanFiles(t, "old/first.ts\r\n");
  for (let i = 0; i < 300; i++) {
    p.box.scanFiles(t, "x ".repeat(2000));
    assert.ok(t.found.text.length <= 128 * 1024);
  }
  p.box.scanFiles(t, "new/last.ts\r\n");
  p.tick(250);
  assert.deepStrictEqual(p.names(t), ["c:\\code\\new/last.ts"]);
});
check("a closed session drops its text and its timer", () => {
  const p = page(),
    t = p.session();
  p.box.scanFiles(t, "src/a.ts\r\n");
  p.box.closeTab(t);
  assert.strictEqual(p.timers.size, 0);
  assert.strictEqual(t.found, null);
  p.tick(1000);
  assert.strictEqual(p.names(t).length, 0);
});
check("a name belongs to the folder it was printed in", () => {
  const p = page(),
    t = p.session();
  p.box.scanFiles(t, "a.md\r\n");
  t.cwd = "C:\\other";
  p.box.scanFiles(t, "b.md\r\n");
  p.tick(250);
  assert.deepStrictEqual(p.names(t), ["c:\\code\\a.md", "c:\\other\\b.md"]);
});
check("output that is replayed has no time and shows no pictures", () => {
  const p = page(),
    t = p.session();
  t.replay = true;
  p.box.scanFiles(t, "a.png\r\n");
  t.replay = false;
  p.box.scanFiles(t, "b.png\r\n");
  p.tick(250);
  assert.deepStrictEqual(
    Array.from(t.fpend, x => x.at > 0),
    [false, true],
  );
  assert.strictEqual(p.images.length, 1);
});
check("a long run without a break does not block the page", () => {
  const p = page(),
    t = p.session();
  p.box.scanFiles(t, "src/a.ts " + "QUJD".repeat(15000) + ".x\r\n");
  const start = Date.now();
  p.tick(250);
  assert.ok(Date.now() - start < 500, Date.now() - start + " ms");
  assert.deepStrictEqual(p.names(t), ["c:\\code\\src/a.ts"]);
});

console.log("feed: " + passed + "/" + (passed + failed) + " passed");
process.exit(failed ? 1 : 0);
