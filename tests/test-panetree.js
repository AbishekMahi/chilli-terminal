// Pane tree logic (web/panetree.js): split, close, resize, zoom, rearrange, serialise, restore, min sizes.
//   node tests/test-panetree.js
"use strict";
const T = require("../web/panetree.js");
let pass = 0,
  fail = 0;
const ok = (name, c, x) => {
  if (c) pass++;
  else {
    fail++;
    console.log("FAIL " + name + (x !== undefined ? "  " + JSON.stringify(x) : ""));
  }
};
const eq = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const S = T.serialise,
  near = (a, b) => Math.abs(a - b) < 1e-9;

// split
let t = T.split(null, 1, 1, "right");
ok("first split of nothing is a leaf", eq(t, { id: 1 }));
t = T.split({ id: 1 }, 1, 2, "right");
ok("split right", eq(S(t), { d: "h", r: [0.5, 0.5], c: [1, 2] }), S(t));
ok("split left puts the new pane first", eq(S(T.split({ id: 1 }, 1, 2, "left")), { d: "h", r: [0.5, 0.5], c: [2, 1] }));
ok("split down", eq(S(T.split({ id: 1 }, 1, 2, "down")), { d: "v", r: [0.5, 0.5], c: [1, 2] }));
ok("split up", eq(S(T.split({ id: 1 }, 1, 2, "up")), { d: "v", r: [0.5, 0.5], c: [2, 1] }));
t = T.split(t, 2, 3, "right");
ok(
  "same direction adds a sibling and halves the target",
  eq(S(t), { d: "h", r: [0.5, 0.25, 0.25], c: [1, 2, 3] }),
  S(t),
);
t = T.split(t, 1, 4, "down");
ok(
  "other direction nests",
  eq(S(t), { d: "h", r: [0.5, 0.25, 0.25], c: [{ d: "v", r: [0.5, 0.5], c: [1, 4] }, 2, 3] }),
  S(t),
);
ok("leaves in order", eq(T.leaves(t), [1, 4, 2, 3]));
ok("splitting with an id already in the tree does nothing", eq(S(T.split(t, 1, 2, "right")), S(t)));
ok("splitting a missing target does nothing", eq(S(T.split(t, 99, 5, "right")), S(t)));

// remove / close
let r = T.remove(t, 4);
ok("close collapses a one-child split", eq(S(r), { d: "h", r: [0.5, 0.25, 0.25], c: [1, 2, 3] }), S(r));
r = T.remove(r, 1);
ok("close gives the share to the others", eq(S(r), { d: "h", r: [0.5, 0.5], c: [2, 3] }), S(r));
r = T.remove(T.remove(r, 2), 3);
ok("closing the last pane leaves nothing", r === null);
ok("remove missing id is harmless", eq(S(T.remove(t, 99)), S(t)));
const nested = T.restore(
  { d: "h", r: [0.5, 0.5], c: [1, { d: "v", r: [0.5, 0.5], c: [2, { d: "h", r: [0.5, 0.5], c: [3, 4] }] }] },
  [1, 2, 3, 4],
);
ok(
  "removing the middle pane flattens same-direction splits",
  eq(S(T.remove(nested, 2)), { d: "h", r: [0.5, 0.25, 0.25], c: [1, 3, 4] }),
  S(T.remove(nested, 2)),
);

// move / rearrange
let m = T.move(T.restore({ d: "h", r: [0.5, 0.5], c: [1, 2] }, [1, 2]), 1, 2, "down");
ok("move pane below another", eq(S(m), { d: "v", r: [0.5, 0.5], c: [2, 1] }), S(m));
m = T.move(T.grid([1, 2, 3, 4]), 4, 1, "left");
ok("move within a grid", eq(T.leaves(m), [4, 1, 2, 3]), T.leaves(m));
ok("move onto itself does nothing", eq(S(T.move(m, 4, 4, "left")), S(m)));

// equalize / zoom
let e = T.equalize(t);
ok("equalize", e.r.every(x => near(x, 1 / 3)) && e.c[0].r.every(x => near(x, 0.5)));
const L0 = T.layout(t, { x: 0, y: 0, w: 1000, h: 600 }, { zoomId: 2 });
ok(
  "zoom shows one pane full size",
  L0.panes.length === 1 && L0.panes[0].id === 2 && L0.panes[0].w === 1000 && L0.dividers.length === 0,
);
ok(
  "zoom on a missing id shows the normal layout",
  T.layout(t, { x: 0, y: 0, w: 1000, h: 600 }, { zoomId: 77 }).panes.length === 4,
);

// layout
const L = T.layout(T.split({ id: 1 }, 1, 2, "right"), { x: 0, y: 0, w: 1004, h: 600 }, { gap: 4 });
ok(
  "layout two panes side by side",
  L.panes[0].w === 500 &&
    L.panes[1].x === 504 &&
    L.panes[1].w === 500 &&
    L.dividers.length === 1 &&
    L.dividers[0].x === 500,
  L,
);
const L4 = T.layout(T.grid([1, 2, 3, 4]), { x: 0, y: 0, w: 1000, h: 800 }, { gap: 0 });
ok("grid of 4 is 2x2", L4.panes.length === 4 && L4.panes.every(p => p.w === 500 && p.h === 400));
ok(
  "grid of 3 is two rows",
  eq(S(T.grid([1, 2, 3])), { d: "v", r: [0.5, 0.5], c: [{ d: "h", r: [0.5, 0.5], c: [1, 2] }, 3] }),
);
ok("grid of 5 is 3 + 2", eq(T.grid([1, 2, 3, 4, 5]).c.map(T.count), [3, 2]));
ok("grid caps at MAX_PANES", T.count(T.grid([...Array(20)].map((_, i) => i + 1))) === T.MAX_PANES);
const LS = T.layout(T.grid([1, 2, 3, 4]), { x: 0, y: 0, w: 400, h: 700 }, { stack: true, gap: 4 });
ok(
  "narrow: panes stack one under another",
  LS.panes.every(p => p.w === 400) &&
    LS.panes[3].y > LS.panes[2].y &&
    LS.dividers.length === 0 &&
    eq(
      LS.panes.map(p => p.id),
      [1, 2, 3, 4],
    ),
);

// resize and min sizes
const two = T.split({ id: 1 }, 1, 2, "right");
let rz = T.resize(two, [], 0, 0.7, 0.1);
ok("resize divider", near(rz.r[0], 0.7) && near(rz.r[1], 0.3));
rz = T.resize(two, [], 0, 0.99, 0.2);
ok("resize keeps the minimum share", near(rz.r[0], 0.8) && near(rz.r[1], 0.2), rz.r);
rz = T.resize(two, [], 0, -5, 0.2);
ok("resize clamps below too", near(rz.r[0], 0.2));
ok("resize with a bad index does nothing", eq(S(T.resize(two, [], 3, 0.5, 0.1)), S(two)));
const three = T.restore({ d: "h", r: [0.2, 0.3, 0.5], c: [1, 2, 3] }, [1, 2, 3]);
rz = T.resize(three, [], 1, 0.6, 0.05);
ok(
  "resize the second divider only moves its two panes",
  near(rz.r[0], 0.2) && near(rz.r[1], 0.4) && near(rz.r[2], 0.4),
  rz.r,
);
rz = T.resize(t, [0], 0, 0.8, 0.1);
ok("resize a nested split by path", near(rz.c[0].r[0], 0.8) && near(rz.r[0], 0.5));
let nd = T.nudge(two, 1, "h", 0.1, 0.1);
ok("keyboard grow of the left pane", near(nd.r[0], 0.6), nd.r);
nd = T.nudge(two, 2, "h", 0.1, 0.1);
ok("keyboard grow of the right pane", near(nd.r[1], 0.6), nd.r);
ok("keyboard resize with no split in that direction does nothing", eq(S(T.nudge(two, 1, "v", 0.1, 0.1)), S(two)));
ok(
  "canSplit refuses a pane that would be too narrow",
  !T.canSplit({ w: T.MIN_W * 2 - 10, h: 500 }, "right") && T.canSplit({ w: T.MIN_W * 2 + 10, h: 500 }, "right"),
);
ok(
  "canSplit refuses a pane that would be too short",
  !T.canSplit({ w: 900, h: T.MIN_H * 2 - 10 }, "down") && T.canSplit({ w: 900, h: T.MIN_H * 2 + 10 }, "down"),
);

// keyboard focus and drop zones
const P = T.layout(T.grid([1, 2, 3, 4]), { x: 0, y: 0, w: 1000, h: 800 }, { gap: 4 }).panes;
ok("neighbour right", T.neighbour(P, 1, "right") === 2);
ok("neighbour down", T.neighbour(P, 1, "down") === 3);
ok("neighbour left from 4", T.neighbour(P, 4, "left") === 3);
ok("neighbour up from 4", T.neighbour(P, 4, "up") === 2);
ok("no neighbour past the edge", T.neighbour(P, 1, "left") === null);
const p = { x: 0, y: 0, w: 400, h: 200 };
ok(
  "edgeAt left/right/up/down",
  T.edgeAt(p, 10, 100) === "left" &&
    T.edgeAt(p, 390, 100) === "right" &&
    T.edgeAt(p, 200, 5) === "up" &&
    T.edgeAt(p, 200, 195) === "down",
);
ok(
  "zoneRect is the half on that side",
  eq(T.zoneRect(p, "right"), { x: 200, y: 0, w: 200, h: 200 }) &&
    eq(T.zoneRect(p, "down"), { x: 0, y: 100, w: 400, h: 100 }),
);

// serialise / restore
const saved = JSON.parse(JSON.stringify(S(t)));
const back = T.restore(saved, [1, 2, 3, 4]);
ok("serialise then restore round trip", eq(S(back), S(t)));
ok("restore drops sessions that are gone", eq(T.leaves(T.restore(saved, [1, 2, 3])), [1, 2, 3]));
ok("restore with one live pane is no split", T.restore(saved, [2]) === null);
ok("restore with no live panes is no split", T.restore(saved, []) === null);
ok(
  "restore refuses duplicate ids",
  eq(T.leaves(T.restore({ d: "h", r: [0.5, 0.5, 0.5], c: [1, 1, 2] }, [1, 2])), [1, 2]),
);
ok("restore refuses non-integer and negative ids", T.restore({ d: "h", c: [1.5, -2, "3", 4] }, [1, 2, 3, 4]) === null);
ok("restore refuses bad directions", T.restore({ d: "x", c: [1, 2] }, [1, 2]) === null);
ok(
  "restore refuses arrays and strings",
  T.restore([1, 2], [1, 2]) === null && T.restore("1,2", [1, 2]) === null && T.restore(null, [1, 2]) === null,
);
const deep = (n, k) => (k ? { d: k % 2 ? "h" : "v", c: [n, deep(n + 1, k - 1)] } : n);
ok(
  "restore caps the depth",
  T.restore(
    deep(1, 20),
    [...Array(30)].map((_, i) => i + 1),
  ) !== null &&
    T.count(
      T.restore(
        deep(1, 20),
        [...Array(30)].map((_, i) => i + 1),
      ),
    ) <=
      T.MAX_DEPTH + 1,
);
ok(
  "restore caps the number of panes",
  T.count(
    T.restore(
      { d: "h", c: [...Array(16)].map((_, i) => i + 1) },
      [...Array(16)].map((_, i) => i + 1),
    ),
  ) === T.MAX_PANES,
);
const fixed = T.restore({ d: "h", r: [NaN, -1, 5], c: [1, 2, 3] }, [1, 2, 3]);
ok(
  "restore repairs bad shares",
  fixed.r.every(x => x > 0) &&
    near(
      fixed.r.reduce((a, b) => a + b, 0),
      1,
    ),
  fixed.r,
);
ok(
  "restore ignores extra keys (a folder or command is never read)",
  eq(T.leaves(T.restore({ d: "h", r: [0.5, 0.5], c: [1, 2], cmd: "rm -rf", cwd: "\\\\evil\\x" }, [1, 2])), [1, 2]) &&
    !("cmd" in T.restore({ d: "h", c: [1, 2], cmd: "x" }, [1, 2])),
);
ok(
  "restore collapses a one-child split",
  eq(S(T.restore({ d: "h", c: [{ d: "v", c: [1, 2] }] }, [1, 2])), { d: "v", r: [0.5, 0.5], c: [1, 2] }),
);

// A saved view carries "z" (zoomed pane) on its root; panetree.js (unchanged since 1.1.0, so this is also
// what a 1.1.0 build does) restores the same tree and simply ignores z
ok(
  "restore ignores the zoom key z (1.1.0 reads a zoomed layout fine)",
  eq(S(T.restore({ d: "h", r: [0.5, 0.5], c: [1, 2], z: 2 }, [1, 2])), { d: "h", r: [0.5, 0.5], c: [1, 2] }),
);

console.log(pass + "/" + (pass + fail) + " passed");
process.exit(fail ? 1 : 0);
