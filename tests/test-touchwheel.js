// trackpad steps (web/touchwheel.js):  node tests/test-touchwheel.js
const M = require("../web/touchwheel.js");
let ok = 0,
  bad = 0;
const T = (n, r) => {
  if (r) ok++;
  else {
    bad++;
    console.log("FAIL " + n);
  }
};
const run = (l, cell, dt) => {
  const s = { rest: 0, at: -1e9 };
  let t = 1000,
    sum = 0,
    first = -1;
  l.forEach((d, i) => {
    t += dt || 16;
    const n = M.steps(s, d, cell, t);
    if (n && first < 0) first = i;
    sum += n;
  });
  return { sum, first };
};
const old = (l, cell) => {
  let r = 0,
    n = 0;
  for (const d of l) {
    r += (d / cell) * (Math.abs(d) < 50 ? 0.3 : 1);
    const w = Math.trunc(r);
    r -= w;
    if (w) n += Math.sign(w);
  }
  return n;
}; // what the library does
const soft = [1, 2, 3, 5, 7, 8, 8, 7, 6, 5, 4, 3, 2, 2, 1, 1],
  fast = [10, 40, 90, 120, 110, 90, 70, 50, 40, 30, 20, 12, 8, 4, 2];
T("soft swipe: as many lines as the finger moved", Math.abs(run(soft, 20).sum - 65 / 20) <= 1);
T("soft swipe: reacts within 5 events", run(soft, 20).first >= 0 && run(soft, 20).first < 5);
T("fast swipe: nothing is lost", Math.abs(run(fast, 20).sum - 696 / 20) <= 1);
T("the library alone was far behind", old(soft, 20) <= 1 && old(fast, 20) < run(fast, 20).sum / 2);
T(
  "up is negative",
  run(
    soft.map(x => -x),
    20,
  ).sum <= -3,
);
{
  const s = { rest: 0, at: -1e9 };
  M.steps(s, 19, 20, 1000);
  const a = s.rest;
  T("other direction starts fresh", M.steps(s, -11, 20, 1010) === -1 && a > 0);
}
{
  const s = { rest: 0, at: -1e9 };
  M.steps(s, 9, 20, 1000);
  T("a pause starts fresh", M.steps(s, 9, 20, 2000) === 0 && Math.abs(s.rest - 0.95) < 1e-9);
}
T(
  "nonsense does nothing",
  [
    [NaN, 20],
    [0, 20],
    [5, 0],
    [Infinity, 20],
    [5, undefined],
  ].every(([d, c]) => M.steps({ rest: 0, at: 0 }, d, c, 1) === 0),
);
T(
  "at most a third of the screen in a frame",
  M.cap(100, 30) === 10 && M.cap(-100, 30) === -10 && M.cap(2, 30) === 2 && M.cap(9, 5) === 3,
);
{
  const s = {};
  T(
    "a wheel stays a wheel, also when turned fast",
    [0, 40, 80, 120, 900, 920].every(t => !M.finger(s, t < 200 ? 100 : -120, 1000 + t)),
  );
}
{
  const s = {};
  T(
    "a finger stays a finger, also in a fast swipe",
    [3, 12, 45, 110, 130, 90, 20, 4].every((d, i) => M.finger(s, d, 1000 + i * 16)),
  );
  T("after a pause a big step is a wheel again", M.finger(s, 100, 5000) === false);
}
{
  const g = { frac: 0 };
  let top = 100,
    sum = 0;
  for (const d of soft.map(x => -x)) {
    const n = M.glide(g, d, 20, top, 100);
    top += n;
    sum += d;
  }
  T(
    "glide: exactly as far as the finger, to the pixel",
    Math.abs((top + g.frac - 100) * 20 - sum) < 1e-6 && g.frac >= 0 && g.frac < 1,
  );
}
{
  const g = { frac: 0 };
  T(
    "glide: one pixel up leaves the last line a little",
    M.glide(g, -1, 20, 100, 100) === -1 && Math.abs(g.frac - 0.95) < 1e-9,
  );
  T("glide: and stops at the last line", M.glide(g, 50, 20, 99, 100) === 1 && g.frac === 0);
}
{
  const g = { frac: 0.5 };
  T("glide: stops at the first line", M.glide(g, -900, 20, 3, 100) === -3 && g.frac === 0);
}
{
  const g = { frac: 0.5 };
  T(
    "glide: nonsense does nothing",
    M.glide(g, NaN, 20, 3, 100) === 0 && M.glide(g, 5, 0, 3, 100) === 0 && g.frac === 0.5,
  );
}
console.log(ok + " passed, " + bad + " failed");
process.exit(bad ? 1 : 0);
