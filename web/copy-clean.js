// "Copy clean" and "Copy as one paragraph": rules without a page. Text copied from a terminal or an agent's reply carries the
// reply's left indent, trailing spaces and hard line breaks. Tested with node (tests/test-copy-clean.js).
(function (root) {
  "use strict";
  const blank = s => !/\S/.test(s);

  // The frame or quote bar an agent draws around text. Only where every line shows it is certain; else the lines stay as they are.
  function unmark(lines, agent) {
    const full = lines.filter(l => !blank(l));
    if (!agent || !full.length) return lines;
    // the sign in front of a reply, with the rest of the reply set in by two
    const sign = agent === "claude" ? /^[⏺●] / : /^⏺ /;
    if (sign.test(lines[0]) && lines.slice(1).every(l => blank(l) || l.startsWith("  ")))
      return ["  " + lines[0].slice(2), ...lines.slice(1)];
    if (full.every(l => /^\s*▎( |$)/.test(l))) return lines.map(l => l.replace(/^(\s*)▎ ?/, "$1"));
    // a whole box, top and bottom included: a part of one could be a table
    const a = full[0].trim(),
      z = full[full.length - 1].trim(),
      inner = full.slice(1, -1);
    if (/^╭─+╮$/.test(a) && /^╰─+╯$/.test(z) && inner.every(l => /^\s*│[^│]*│$/.test(l)))
      return inner.map(l => l.replace(/^\s*│ ?/, "").replace(/\s*│$/, ""));
    return lines;
  }

  // Trailing spaces and the indent that all lines with text share go; what is set in further than that stays exactly.
  function clean(text, agent) {
    let lines = String(text == null ? "" : text)
      .split(/\r?\n/)
      .map(l => l.replace(/[ \t\u00a0]+$/, ""));
    while (lines.length && blank(lines[0])) lines.shift();
    while (lines.length && blank(lines[lines.length - 1])) lines.pop();
    lines = unmark(lines, agent);
    let shared = null;
    for (const l of lines) {
      if (blank(l)) continue;
      const indent = /^[ \t]*/.exec(l)[0];
      if (shared === null) shared = indent;
      let i = 0;
      while (i < shared.length && shared[i] === indent[i]) i++;
      shared = shared.slice(0, i);
    }
    return lines.map(l => (blank(l) ? "" : l.slice(shared.length))).join("\n");
  }

  const LIST = /^(\s*)([-*+•]|\d{1,3}[.)])\s+/,
    OWN_LINE = /^\s*(#{1,6}\s|>|\||[-=_*]{3,}$|[│┌└├╭╰┃])/, // headings, quotes, tables, rules, drawn frames
    FENCE = /^\s*(```|~~~)/,
    NO_SPACE = /[\u2e80-\u30ff\u3400-\u9fff\uf900-\ufaff\uff00-\uff60]/; // Chinese and Japanese: no space between words

  const CODE = /^\s*(\/\/|\$ )|[;{}\\]$/,
    MIN_WRAP = 40; // no text is wrapped narrower than this
  // columns on the screen: a Chinese or Japanese character takes two
  const columns = s => [...s].reduce((n, c) => n + (NO_SPACE.test(c) ? 2 : 1), 0);

  // Hard-wrapped lines of prose become one line each. Blank lines, list items, headings, tables, fenced and indented code stay.
  // A line goes on the one before only when its first word had no room there, so that short lines such as two commands stay two.
  function paragraph(text, agent) {
    const out = [];
    let fenced = false,
      open = null, // the indent that a line must have to go on with the line before
      last = ""; // that line as it was on the screen
    const lines = clean(text, agent).split("\n"),
      width = lines.reduce((n, l) => Math.max(n, columns(l)), 0);
    const wrapped = next =>
      width >= MIN_WRAP &&
      !CODE.test(last) &&
      !CODE.test(next) &&
      columns(last) + 1 + columns(NO_SPACE.test(next[0]) ? next[0] : next.split(/\s/)[0]) > width;
    for (const l of lines) {
      const fence = FENCE.test(l);
      if (fenced || fence) {
        fenced = fenced !== fence;
        out.push(l);
        open = null;
        continue;
      }
      const item = LIST.exec(l),
        indent = /^\s*/.exec(l)[0].length;
      if (open !== null && !item && !blank(l) && indent === open && !OWN_LINE.test(l) && wrapped(l.trim())) {
        const before = out[out.length - 1],
          next = l.trim(),
          glue = NO_SPACE.test(before.slice(-1)) && NO_SPACE.test(next[0]) ? "" : " ";
        out[out.length - 1] = before + glue + next;
        last = l;
        continue;
      }
      out.push(l);
      last = l;
      if (item) open = item[0].length;
      else if (blank(l) || OWN_LINE.test(l) || indent >= 4 || l[0] === "\t") open = null;
      else open = indent;
    }
    return out.join("\n");
  }

  const api = { clean, paragraph };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.CopyClean = api;
})(typeof window !== "undefined" ? window : this);
