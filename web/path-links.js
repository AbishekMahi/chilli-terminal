// Paths printed in a terminal become links. Click opens (a folder in the explorer), Shift+click shows it in the file manager.
"use strict";
// Searched on the whole line, also when it is wrapped over several rows. resolveLinkPath decides what may be opened; the program
// looks whether it is a file, a folder or missing.
function registerLinks(t) {
  t.term.registerLinkProvider({
    provideLinks(y, cb) {
      const buf = t.term.buffer.active,
        cols = t.term.cols;
      let s = y - 1;
      while (s > 0) {
        const l = buf.getLine(s);
        if (!l || !l.isWrapped) break;
        s--;
      }
      const rows = [];
      for (let r = s; r < buf.length && rows.length < 40; r++) {
        const l = buf.getLine(r);
        if (!l || (r > s && !l.isWrapped)) break;
        rows.push(l);
      }
      if (!rows.length) return cb(undefined);
      const text = rows.map((l, i) => l.translateToString(i < rows.length - 1 ? false : true)).join("");
      withSpaces(text, findPathLinks(text), t.cwd, links => {
        const out = [];
        for (const k of links) {
          const range = linkRange(k.start, k.end, s + 1, cols);
          if (range.start.y > y || range.end.y < y) continue;
          out.push({ range, text: k.text, activate: (ev, tx) => openLinkPath(tx, t.cwd, ev) });
        }
        cb(out.length ? out : undefined);
      });
    },
  });
}
// Where a name with spaces ends is asked from the disk. Without an answer in time the links stay as they were found.
const DISK_WAIT_MS = 600,
  DISK_MAX = 150;
let diskAsk = 0;
const diskAsks = new Map();
function withSpaces(text, links, cwd, done) {
  const base = cwd || EX.root || HOME,
    pathOf = s => (resolveLinkPath(s, base, HOME) || {}).path;
  const paths = [...new Set(links.flatMap(k => longerLinks(text, k).map(x => pathOf(x.text))))].filter(Boolean);
  if (!paths.length) return done(links);
  const id = ++diskAsk;
  const answer = there => {
    clearTimeout(timer);
    if (diskAsks.delete(id)) done(joinSpaced(text, links, s => there.has(pathOf(s))));
  };
  const timer = setTimeout(answer, DISK_WAIT_MS, new Set());
  diskAsks.set(id, answer);
  J({ t: "onDisk", id, paths: paths.slice(0, DISK_MAX) });
}
function onDisk(o) {
  const answer = diskAsks.get(o.id);
  if (answer) answer(new Set(o.ok));
}
function openLinkPath(text, cwd, ev) {
  const r = resolveLinkPath(text, cwd || EX.root || HOME, HOME);
  if (!r)
    return toast(
      osT("Only local drive paths are opened (not network or device paths): ") + cleanText(text, 200),
      "err",
    );
  if (ev && ev.shiftKey) return J({ t: "reveal", path: r.path });
  openFile(r.path, r.line);
}
window.openLinkPath = openLinkPath;
