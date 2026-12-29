// node tests/test-images.js : where the small previews of printed pictures go (web/images.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm");
let passed = 0,
  failed = 0;
const ok = (name, good, got) => {
  good ? passed++ : failed++;
  if (!good) console.log("FAIL " + name + "  " + JSON.stringify(got));
};
const c = vm.createContext({ Os: { mac: true }, CFG: {}, J() {}, leaf: p => p.split("/").pop(), console });
vm.runInContext(fs.readFileSync(path.join(__dirname, "../web/images.js"), "utf8"), c);

// a screen of 30 rows of 20 px, the prompt below the last line
function session(lines, more) {
  const placed = [],
    b = {
      length: lines.length + 1,
      baseY: 0,
      cursorY: lines.length,
      getLine: i => ({ translateToString: () => lines[i] || "" }),
    };
  const term = {
    cols: 100,
    rows: 30,
    element: { clientWidth: 800, clientHeight: 600 },
    buffer: { active: b },
    registerMarker: off => ({ line: b.baseY + b.cursorY + off }),
    registerDecoration: o => {
      const d = {
        marker: o.marker,
        height: o.height,
        isDisposed: false,
        onRender() {},
        dispose: () => (d.isDisposed = true),
      };
      placed.push(d);
      return d;
    },
  };
  return Object.assign({ term, placed, shots: [], kind: "shell" }, more);
}
const show = (t, p) => {
  const it = { path: p };
  t.shots.push(it);
  c.placeInline(t, it);
  return it;
};
const text = [...Array(12).fill("x"), "/tmp/one.png"];
let t = session(text);
show(t, "/tmp/one.png");
ok("a shell shows it", t.placed.length === 1);
ok(
  "it ends on the line that names it, the prompt stays free",
  t.placed[0].marker.line + t.placed[0].height - 1 === 12,
  t.placed[0],
);
t = session(["/tmp/one.png"]);
show(t, "/tmp/one.png");
ok("never above the first line", t.placed[0].marker.line === 0);
for (const more of [{ kind: "claude" }, { agentExe: "codex" }]) {
  t = session(text, more);
  show(t, "/tmp/one.png");
  ok("not over an agent's screen", !t.placed.length, more);
}
t = session([...text, "/tmp/two.png"]);
const one = show(t, "/tmp/one.png");
show(t, "/tmp/two.png");
ok("two pictures do not cover each other", t.placed.length === 1);
c.dropInline(one);
ok("a removed picture leaves the text too", t.placed[0].isDisposed);
show(t, "/tmp/two.png");
ok("and its place is free again", t.placed.length === 2);
// the activity list asks for the same picture, so two answers come
t = session(text, { images: new Set() });
c.tabs = [t];
c.drawShots = () => {};
c.capSet = () => {};
const answer = { path: "/tmp/one.png", ok: true, data: "" };
c.scanImages(t, "see /tmp/one.png\n");
c.onThumb(answer);
ok("a printed picture is shown", t.shots.length === 1);
t.shots = []; // Clear
c.onThumb(answer);
ok("a second answer does not bring it back", t.shots.length === 0);
console.log(passed + " passed, " + failed + " failed");
process.exit(failed ? 1 : 0);
