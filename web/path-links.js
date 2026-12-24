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
      const out = [];
      for (const k of findPathLinks(text)) {
        const range = linkRange(k.start, k.end, s + 1, cols);
        if (range.start.y > y || range.end.y < y) continue;
        out.push({ range, text: k.text, activate: (ev, tx) => openLinkPath(tx, t.cwd, ev) });
      }
      cb(out.length ? out : undefined);
    },
  });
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
