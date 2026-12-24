// The tree of a split view as plain data, no DOM. A leaf is {id}, a split is {d, c, r}: d = "h" side by side or "v" one above the
// other, c = two or more children, r = their shares (sum 1). Saved without folders or commands: a leaf as its number, a split as
// {d, r, c}. Tested by tests/test-panetree.js.
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.PaneTree = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const MAX_PANES = 9,
    MAX_DEPTH = 6,
    MIN_W = 140,
    MIN_H = 72,
    HEAD = 22,
    GAP = 4;
  const isLeaf = n => !!n && typeof n.id === "number";
  const dirOf = side => (side === "left" || side === "right" ? "h" : "v");
  const before = side => side === "left" || side === "up";

  function leaves(n, out = []) {
    if (!n) return out;
    if (isLeaf(n)) out.push(n.id);
    else n.c.forEach(k => leaves(k, out));
    return out;
  }
  const has = (n, id) => leaves(n).includes(id);
  const count = n => leaves(n).length;
  const clone = n => (isLeaf(n) ? { id: n.id } : { d: n.d, r: n.r.slice(), c: n.c.map(clone) });
  const norm = r => {
    const s = r.reduce((a, b) => a + b, 0);
    return s > 0 ? r.map(x => x / s) : r.map(() => 1 / r.length);
  };

  // a split inside one of the same direction joins it; a split with one child becomes that child
  function tidy(n) {
    if (!n || isLeaf(n)) return n;
    let c = [],
      r = [];
    n.c.forEach((k, i) => {
      k = tidy(k);
      if (!k) return;
      if (!isLeaf(k) && k.d === n.d) {
        k.c.forEach((g, j) => {
          c.push(g);
          r.push(n.r[i] * k.r[j]);
        });
      } else {
        c.push(k);
        r.push(n.r[i]);
      }
    });
    if (!c.length) return null;
    if (c.length === 1) return c[0];
    return { d: n.d, c, r: norm(r) };
  }

  // puts newId beside targetId ("right", "left", "down" or "up"), which gives up half of its share
  function split(tree, targetId, newId, side) {
    if (!tree) return { id: newId };
    if (has(tree, newId) || !has(tree, targetId)) return tree;
    const d = dirOf(side),
      b = before(side);
    const walk = n => {
      if (isLeaf(n)) {
        if (n.id !== targetId) return n;
        return { d, c: b ? [{ id: newId }, { id: n.id }] : [{ id: n.id }, { id: newId }], r: [0.5, 0.5] };
      }
      const i = n.c.findIndex(k => isLeaf(k) && k.id === targetId);
      if (i >= 0 && n.d === d) {
        const c = n.c.slice(),
          r = n.r.slice(),
          half = r[i] / 2;
        r[i] = half;
        c.splice(b ? i : i + 1, 0, { id: newId });
        r.splice(b ? i : i + 1, 0, half);
        return { d: n.d, c, r };
      }
      return { d: n.d, c: n.c.map(walk), r: n.r.slice() };
    };
    return tidy(walk(tree));
  }

  // its share goes to the others of that split
  function remove(tree, id) {
    if (!tree) return null;
    if (isLeaf(tree)) return tree.id === id ? null : tree;
    const c = [],
      r = [];
    tree.c.forEach((k, i) => {
      const x = remove(k, id);
      if (x) {
        c.push(x);
        r.push(tree.r[i]);
      }
    });
    if (!c.length) return null;
    return tidy({ d: tree.d, c, r: norm(r) });
  }

  // drags a pane onto the edge of another
  function move(tree, srcId, targetId, side) {
    if (srcId === targetId || !has(tree, targetId)) return tree;
    const t = remove(tree, srcId);
    return t ? split(t, targetId, srcId, side) : tree;
  }

  function equalize(n) {
    if (!n || isLeaf(n)) return n;
    return { d: n.d, c: n.c.map(equalize), r: n.c.map(() => 1 / n.c.length) };
  }

  // the split at path (numbers of the children from the root)
  function at(tree, path) {
    let n = tree;
    for (const i of path) {
      if (!n || isLeaf(n)) return null;
      n = n.c[i];
    }
    return n;
  }
  function withNode(tree, path, fn) {
    if (!path.length) return fn(tree);
    const n = clone(tree);
    let p = n;
    for (let k = 0; k < path.length - 1; k++) p = p.c[path[k]];
    p.c[path[path.length - 1]] = fn(p.c[path[path.length - 1]]);
    return n;
  }
  // moves the line between child i and i+1 to pos (0 to 1); both keep at least minFrac of the split
  function resize(tree, path, i, pos, minFrac) {
    const s = at(tree, path);
    if (!s || isLeaf(s) || i < 0 || i >= s.c.length - 1) return tree;
    minFrac = Math.max(0, Math.min(0.45, +minFrac || 0));
    let startI = 0;
    for (let k = 0; k < i; k++) startI += s.r[k];
    const pair = s.r[i] + s.r[i + 1];
    if (pair < 2 * minFrac) return tree;
    const a = Math.max(minFrac, Math.min(pair - minFrac, (+pos || 0) - startI));
    return withNode(tree, path, n => {
      const r = n.r.slice();
      r[i] = a;
      r[i + 1] = pair - a;
      return { d: n.d, c: n.c.map(clone), r };
    });
  }
  // makes pane id bigger or smaller (step) along direction d
  function nudge(tree, id, d, step, minFrac) {
    const find = (n, path) => {
      if (isLeaf(n)) return null;
      for (let i = 0; i < n.c.length; i++) {
        const k = n.c[i];
        if (has(k, id)) {
          const deeper = find(k, path.concat(i));
          if (deeper) return deeper;
          if (n.d === d) return { path, i };
          return null;
        }
      }
      return null;
    };
    const hit = find(tree, []);
    if (!hit) return tree;
    const s = at(tree, hit.path),
      j = hit.i < s.c.length - 1 ? hit.i : hit.i - 1;
    let startJ = 0;
    for (let k = 0; k < j; k++) startJ += s.r[k];
    const sign = j === hit.i ? 1 : -1;
    return resize(tree, hit.path, j, startJ + s.r[j] + sign * step, minFrac);
  }

  // the ids in rows and columns
  function grid(ids) {
    ids = ids.slice(0, MAX_PANES);
    if (!ids.length) return null;
    if (ids.length === 1) return { id: ids[0] };
    const cols = Math.ceil(Math.sqrt(ids.length)),
      rows = Math.ceil(ids.length / cols),
      out = [];
    for (let y = 0; y < rows; y++) {
      const row = ids.slice(y * cols, (y + 1) * cols).map(id => ({ id }));
      if (row.length) out.push(row.length === 1 ? row[0] : { d: "h", c: row, r: row.map(() => 1 / row.length) });
    }
    return out.length === 1 ? out[0] : { d: "v", c: out, r: out.map(() => 1 / out.length) };
  }

  // where every pane and line is, in pixels. zoomId fills the area alone. stack: one under another, for narrow windows
  function layout(tree, rect, opt = {}) {
    const gap = opt.gap == null ? GAP : opt.gap,
      panes = [],
      dividers = [];
    if (!tree) return { panes, dividers };
    if (opt.zoomId != null && has(tree, opt.zoomId)) {
      panes.push({ id: opt.zoomId, x: rect.x, y: rect.y, w: rect.w, h: rect.h });
      return { panes, dividers };
    }
    if (opt.stack) {
      const ids = leaves(tree),
        n = ids.length,
        h = (rect.h - gap * (n - 1)) / n;
      ids.forEach((id, i) => panes.push({ id, x: rect.x, y: rect.y + i * (h + gap), w: rect.w, h }));
      return { panes, dividers };
    }
    const walk = (n, x, y, w, h, path) => {
      if (isLeaf(n)) {
        panes.push({ id: n.id, x, y, w, h });
        return;
      }
      const H = n.d === "h",
        ext = (H ? w : h) - gap * (n.c.length - 1);
      let off = H ? x : y;
      n.c.forEach((k, i) => {
        const sz = ext * n.r[i];
        if (H) walk(k, off, y, sz, h, path.concat(i));
        else walk(k, x, off, w, sz, path.concat(i));
        off += sz;
        if (i < n.c.length - 1) {
          dividers.push({
            path,
            i,
            d: n.d,
            x: H ? off : x,
            y: H ? y : off,
            w: H ? gap : w,
            h: H ? h : gap,
            start: H ? x : y,
            size: ext + gap * (n.c.length - 1),
            extent: ext,
          });
          off += gap;
        }
      });
    };
    walk(tree, rect.x, rect.y, rect.w, rect.h, []);
    return { panes, dividers };
  }

  // do both halves stay usable?
  function canSplit(p, side, gap = GAP) {
    return dirOf(side) === "h" ? (p.w - gap) / 2 >= MIN_W : (p.h - gap) / 2 >= MIN_H;
  }

  // the nearest pane in a direction, by where they are on the screen
  function neighbour(panes, id, dir) {
    const me = panes.find(p => p.id === id);
    if (!me) return null;
    const cx = me.x + me.w / 2,
      cy = me.y + me.h / 2;
    let best = null,
      bd = Infinity;
    for (const p of panes) {
      if (p.id === id) continue;
      let ok, dist, overlap;
      if (dir === "left") {
        ok = p.x + p.w <= me.x + 1;
        dist = me.x - (p.x + p.w);
        overlap = Math.min(me.y + me.h, p.y + p.h) - Math.max(me.y, p.y);
      } else if (dir === "right") {
        ok = p.x >= me.x + me.w - 1;
        dist = p.x - (me.x + me.w);
        overlap = Math.min(me.y + me.h, p.y + p.h) - Math.max(me.y, p.y);
      } else if (dir === "up") {
        ok = p.y + p.h <= me.y + 1;
        dist = me.y - (p.y + p.h);
        overlap = Math.min(me.x + me.w, p.x + p.w) - Math.max(me.x, p.x);
      } else {
        ok = p.y >= me.y + me.h - 1;
        dist = p.y - (me.y + me.h);
        overlap = Math.min(me.x + me.w, p.x + p.w) - Math.max(me.x, p.x);
      }
      if (!ok) continue;
      const score = dist * 1000 + (overlap > 0 ? 0 : 500) + Math.hypot(p.x + p.w / 2 - cx, p.y + p.h / 2 - cy) / 1000;
      if (score < bd) {
        bd = score;
        best = p.id;
      }
    }
    return best;
  }

  // the edge of a pane that a point is nearest to
  function edgeAt(p, x, y) {
    const fx = (x - p.x) / p.w,
      fy = (y - p.y) / p.h,
      dl = fx,
      dr = 1 - fx,
      du = fy,
      dd = 1 - fy,
      m = Math.min(dl, dr, du, dd);
    return m === dl ? "left" : m === dr ? "right" : m === du ? "up" : "down";
  }
  function zoneRect(p, side) {
    const hw = p.w / 2,
      hh = p.h / 2;
    return side === "left"
      ? { x: p.x, y: p.y, w: hw, h: p.h }
      : side === "right"
        ? { x: p.x + hw, y: p.y, w: hw, h: p.h }
        : side === "up"
          ? { x: p.x, y: p.y, w: p.w, h: hh }
          : { x: p.x, y: p.y + hh, w: p.w, h: hh };
  }

  function serialise(n) {
    if (!n) return null;
    if (isLeaf(n)) return n.id;
    return { d: n.d, r: n.r.map(x => Math.round(x * 10000) / 10000), c: n.c.map(serialise) };
  }
  // Reads a saved tree. What is not expected is left out, never guessed: only ids of sessions that are there, each once, at most
  // MAX_PANES and MAX_DEPTH. Fewer than two panes: null.
  function restore(obj, liveIds) {
    const live = liveIds instanceof Set ? liveIds : new Set(liveIds || []),
      seen = new Set();
    let n = 0;
    const walk = (o, depth) => {
      if (depth > MAX_DEPTH) return null;
      if (typeof o === "number") {
        if (!Number.isInteger(o) || o <= 0 || seen.has(o) || !live.has(o) || n >= MAX_PANES) return null;
        seen.add(o);
        n++;
        return { id: o };
      }
      if (
        !o ||
        typeof o !== "object" ||
        Array.isArray(o) ||
        (o.d !== "h" && o.d !== "v") ||
        !Array.isArray(o.c) ||
        o.c.length > 16
      )
        return null;
      const rs = Array.isArray(o.r) ? o.r : [],
        c = [],
        r = [];
      o.c.forEach((k, i) => {
        const x = walk(k, depth + 1);
        if (x) {
          c.push(x);
          const v = +rs[i];
          r.push(Number.isFinite(v) && v > 0.02 && v <= 1 ? v : 1 / o.c.length);
        }
      });
      if (!c.length) return null;
      return { d: o.d, c, r: norm(r) };
    };
    const t = tidy(walk(obj, 0));
    return t && count(t) >= 2 ? t : null;
  }

  return {
    MAX_PANES,
    MAX_DEPTH,
    MIN_W,
    MIN_H,
    HEAD,
    GAP,
    isLeaf,
    leaves,
    has,
    count,
    clone,
    tidy,
    split,
    remove,
    move,
    equalize,
    at,
    resize,
    nudge,
    grid,
    layout,
    canSplit,
    neighbour,
    edgeAt,
    zoneRect,
    serialise,
    restore,
  };
});
