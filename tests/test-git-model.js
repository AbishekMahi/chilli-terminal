// node tests/test-git-model.js
"use strict";
const M = require("../web/git-model.js");
let n = 0,
  bad = 0;
const ok = (name, v) => {
  n++;
  if (!v) {
    bad++;
    console.log("FAIL " + name);
  }
};
const c = (h, ...p) => ({ h, p });

let g = M.layout([c("c", "b"), c("b", "a"), c("a")]);
ok("straight line stays in one lane", g.rows.every(r => r.col === 0 && r.color === 0) && M.width(g.rows) === 1);
ok(
  "first commit has no line above, last none below",
  !g.rows[0].up.length && !g.rows[2].down.length && !g.state.lanes.length,
);

g = M.layout([c("m", "a2", "b1"), c("b1", "a1"), c("a2", "a1"), c("a1")]);
ok("merge opens a second lane", g.rows[0].down.map(x => x[0]).join() === "0,1" && g.rows[1].col === 1);
ok("both lanes end in the shared commit", g.rows[3].up.map(x => x[0]).join() === "0,1" && g.rows[3].col === 0);
ok("lane that runs past", g.rows[1].pass.length === 1 && g.rows[1].pass[0][0] === 0);
ok("the lanes have different colours", g.rows[1].color !== g.rows[0].color);

const all = [c("m", "a2", "b1"), c("b1", "a1"), c("a2", "a1"), c("a1")];
const one = M.layout(all.slice(0, 2)),
  two = M.layout(all.slice(2), one.state);
ok(
  "the next page continues the lanes",
  JSON.stringify(one.rows.concat(two.rows)) === JSON.stringify(M.layout(all).rows),
);
// every line that leaves a row must arrive in the next one
const rnd = [];
let seed = 7;
const R = k => (seed = (seed * 16807) % 2147483647) % k;
for (let i = 0; i < 400; i++) {
  const p = [];
  for (let k = 0; k < 1 + (R(4) === 0) + (R(9) === 0); k++) {
    const t = i + 1 + R(12);
    if (t < 400 && !p.includes("x" + t)) p.push("x" + t);
  }
  rnd.push(c("x" + i, ...p));
}
const L = M.layout(rnd).rows;
let cut = 0;
for (let i = 0; i + 1 < L.length; i++) {
  const out = new Set(L[i].down.concat(L[i].pass).map(x => x[0])),
    inn = new Set(L[i + 1].up.concat(L[i + 1].pass).map(x => x[0]));
  if (out.size !== inn.size || [...out].some(x => !inn.has(x))) cut++;
}
ok("no broken lines in 400 random commits: " + cut, cut === 0);

const d = M.parseDiff(
  "diff --git a/x b/x\nindex 1..2\n--- a/x\n+++ b/x\n@@ -1,3 +1,3 @@ fn()\n one\n-two\n+TWO\r\n three\n\\ No newline at end of file\n@@ -9 +9,2 @@\n+--- not a header\n x",
);
ok(
  "two parts, numbers count on",
  d.hunks.length === 2 && d.hunks[0].title === "fn()" && d.hunks[0].lines[3].a === 3 && d.hunks[0].lines[3].b === 3,
);
ok(
  "changed lines",
  d.hunks[0].lines[1].k === "-" && d.hunks[0].lines[2].s === "TWO" && d.hunks[1].lines[0].s === "--- not a header",
);
ok(
  "binary file",
  M.parseDiff("diff --git a/x b/x\nBinary files a/x and b/x differ\n").binary && !M.parseDiff("").hunks.length,
);

const now = 1e12,
  t = s => now / 1000 - s;
ok(
  "ages",
  M.age(t(5), now) === "just now" &&
    M.age(t(60), now) === "1 minute ago" &&
    M.age(t(7200), now) === "2 hours ago" &&
    M.age(t(86400 * 3), now) === "3 days ago" &&
    M.age(t(86400 * 800), now) === "2 years ago" &&
    M.age(t(-50), now) === "just now",
);
ok(
  "highlighted lines are whole",
  M.splitLines('<span class="c">/* a\nb */</span> x').join("|") ===
    '<span class="c">/* a</span>|<span class="c">b */</span> x',
);
console.log(`${n - bad} passed, ${bad} failed`);
process.exit(bad ? 1 : 0);
