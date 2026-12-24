/* The Git view, rules without a page: the lines of the commit graph, the parts of a difference, ages.
   Tested with node (tests/test-git-model.js). */
(function (root) {
  "use strict";

  /* Lanes of the graph, newest commit first. Each row gets
     col    the lane of its dot
     color  its number in the colour list
     up     lanes that end in the dot      [[lane, colour]]
     down   lanes that start at the dot    [[lane, colour]]
     pass   lanes that run past it         [[lane, colour]]
   state = the answer of the call before, to go on with the next page. */
  function layout(commits, state) {
    const lanes = state ? state.lanes.slice() : []; // each lane waits for one commit: {h, color} or null
    let next = state ? state.next : 0;
    const free = () => {
      const i = lanes.indexOf(null);
      return i < 0 ? lanes.push(null) - 1 : i;
    };
    const rows = commits.map(c => {
      const up = [],
        down = [],
        pass = [];
      let col = lanes.findIndex(l => l && l.h === c.h);
      const known = col >= 0;
      if (!known) {
        col = free();
        lanes[col] = { h: c.h, color: next++ };
      }
      const color = lanes[col].color;
      lanes.forEach((l, i) => {
        if (!l) return;
        if (l.h !== c.h) pass.push([i, l.color]);
        else {
          if (known) up.push([i, l.color]);
          lanes[i] = null;
        }
      });
      c.p.forEach((p, k) => {
        let j = k === 0 ? col : lanes.findIndex(l => l && l.h === p); // the first parent always goes on in the same lane
        if (j < 0) j = free();
        if (!lanes[j]) lanes[j] = { h: p, color: k === 0 ? color : next++ };
        down.push([j, lanes[j].color]);
      });
      while (lanes.length && !lanes[lanes.length - 1]) lanes.pop();
      return { col, color, up, down, pass };
    });
    return { rows, state: { lanes, next } };
  }
  const width = rows => rows.reduce((n, r) => Math.max(n, r.col, ...r.up.concat(r.down, r.pass).map(x => x[0])), 0) + 1;

  /* "git diff" text of one file -> {binary, hunks: [{title, lines: [{k: " " | "+" | "-", a, b, s}]}]}; a and b = line numbers before and after */
  function parseDiff(text) {
    const hunks = [];
    let h = null,
      a = 0,
      b = 0,
      binary = false;
    for (const l of String(text || "").split("\n")) {
      const m = /^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@ ?(.*)$/.exec(l);
      if (m) {
        a = +m[1];
        b = +m[2];
        h = { title: m[3], lines: [] };
        hunks.push(h);
        continue;
      }
      if (/^diff --git /.test(l)) {
        h = null;
        continue;
      }
      if (!h) {
        if (/^Binary files |^GIT binary patch/.test(l)) binary = true;
        continue;
      }
      const k = l[0],
        s = l.slice(1).replace(/\r$/, "");
      if (k === "+") h.lines.push({ k, a: 0, b: b++, s });
      else if (k === "-") h.lines.push({ k, a: a++, b: 0, s });
      else if (k === " ") h.lines.push({ k, a: a++, b: b++, s });
    }
    return { binary, hunks };
  }

  function age(sec, now) {
    const s = Math.max(0, Math.floor((now === undefined ? Date.now() : now) / 1000) - sec);
    const say = (n, w) => n + " " + w + (n === 1 ? "" : "s") + " ago";
    if (!sec) return "";
    if (s < 60) return "just now";
    if (s < 3600) return say(Math.floor(s / 60), "minute");
    if (s < 86400) return say(Math.floor(s / 3600), "hour");
    if (s < 86400 * 14) return say(Math.floor(s / 86400), "day");
    if (s < 86400 * 60) return say(Math.floor(s / 604800), "week");
    if (s < 86400 * 365) return say(Math.floor(s / 2592000), "month");
    return say(Math.floor(s / 31536000), "year");
  }

  /* highlighted code as one piece -> one piece per line, with every open <span> closed and opened again */
  function splitLines(html) {
    const open = [];
    return html.split("\n").map(line => {
      const start = open.join("");
      for (const t of line.match(/<span[^>]*>|<\/span>/g) || [])
        if (t === "</span>") open.pop();
        else open.push(t);
      return start + line + "</span>".repeat(open.length);
    });
  }

  const api = { layout, width, parseDiff, age, splitLines };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.GitModel = api;
})(typeof window !== "undefined" ? window : this);
