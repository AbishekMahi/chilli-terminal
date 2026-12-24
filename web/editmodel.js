// The text model of the built-in editor: undo and redo, line endings, search. No DOM; tested by tests/test-editor.js.
// Undo keeps small differences, not copies of the text, so a large file with many edits stays small in memory.
(function (root) {
  "use strict";
  // smallest single change that turns a into b: {at, del, ins}
  function diff(a, b) {
    if (a === b) return null;
    let s = 0;
    const n = Math.min(a.length, b.length);
    while (s < n && a.charCodeAt(s) === b.charCodeAt(s)) s++;
    let ea = a.length,
      eb = b.length;
    while (ea > s && eb > s && a.charCodeAt(ea - 1) === b.charCodeAt(eb - 1)) {
      ea--;
      eb--;
    }
    return { at: s, del: a.slice(s, ea), ins: b.slice(s, eb) };
  }
  const apply = (t, c) => t.slice(0, c.at) + c.ins + t.slice(c.at + c.del.length);
  const invert = c => ({ at: c.at, del: c.ins, ins: c.del });
  const size = step => step.c.ins.length + step.c.del.length;
  const MERGE_CAP = 200; // characters typed into one undo step at most

  // opts: {limit: undo steps, maxBytes: characters kept for undo, mergeMs: typing within this time is one step}
  function EditModel(text, opts) {
    opts = opts || {};
    this.text = text;
    this.saved = text;
    this.undoS = [];
    this.redoS = [];
    this.limit = opts.limit || 500;
    this.maxChars = opts.maxBytes || 8e6;
    this.mergeMs = opts.mergeMs == null ? 700 : opts.mergeMs;
    this.lastAt = 0;
    this.chars = 0;
  }
  EditModel.prototype = {
    // the textarea now shows `next` (selection after: sel). Returns true when something changed.
    change(next, sel, now) {
      const c = diff(this.text, next);
      if (!c) return false;
      now = now == null ? Date.now() : now;
      const top = this.undoS[this.undoS.length - 1];
      // one word typed letter by letter = one undo step (plain insertions right after the previous one, within mergeMs)
      if (
        top &&
        !c.del &&
        !top.c.del &&
        top.c.at + top.c.ins.length === c.at &&
        now - this.lastAt < this.mergeMs &&
        !/\n/.test(c.ins) &&
        top.c.ins.length < MERGE_CAP
      ) {
        top.c.ins += c.ins;
        top.after = sel;
        this.chars += c.ins.length;
      } else {
        this.undoS.push({ c, before: this.selBefore, after: sel });
        this.chars += c.ins.length + c.del.length;
      }
      for (const step of this.redoS) this.chars -= size(step); // steps that were undone still counted
      this.redoS = [];
      this.text = next;
      this.lastAt = now;
      this.trim();
      return true;
    },
    trim() {
      while (this.undoS.length > this.limit || (this.chars > this.maxChars && this.undoS.length > 1)) {
        this.chars -= size(this.undoS.shift());
      }
    },
    undo() {
      const s = this.undoS.pop();
      if (!s) return null;
      this.text = apply(this.text, invert(s.c));
      this.redoS.push(s);
      this.lastAt = 0;
      return { text: this.text, sel: s.before || [s.c.at + s.c.del.length, s.c.at + s.c.del.length] };
    },
    redo() {
      const s = this.redoS.pop();
      if (!s) return null;
      this.text = apply(this.text, s.c);
      this.undoS.push(s);
      this.lastAt = 0;
      return { text: this.text, sel: s.after || [s.c.at + s.c.ins.length, s.c.at + s.c.ins.length] };
    },
    get dirty() {
      return this.text !== this.saved;
    },
    markSaved() {
      this.saved = this.text;
    },
    reset(text) {
      this.text = text;
      this.saved = text;
      this.undoS = [];
      this.redoS = [];
      this.chars = 0;
    },
  };

  // the line ending to save with: the file's own one; for a mixed file the most common one; a one-line file keeps \n
  function eolFor(text, eol) {
    if (eol === "crlf" || eol === "lf" || eol === "cr") return eol;
    if (eol !== "mixed") return "lf";
    let crlf = 0,
      lf = 0,
      cr = 0;
    for (let i = 0; i < text.length; i++) {
      const c = text.charCodeAt(i);
      if (c === 13) {
        if (text.charCodeAt(i + 1) === 10) {
          crlf++;
          i++;
        } else cr++;
      } else if (c === 10) lf++;
    }
    return crlf >= lf && crlf >= cr ? "crlf" : lf >= cr ? "lf" : "cr";
  }

  // find: all match starts of q in text (case toggle), capped
  function findAll(text, q, caseSens, cap) {
    const out = [];
    if (!q) return out;
    cap = cap || 10000;
    const T = caseSens ? text : text.toLowerCase(),
      Q = caseSens ? q : q.toLowerCase();
    let i = T.indexOf(Q);
    while (i >= 0 && out.length < cap) {
      out.push(i);
      i = T.indexOf(Q, i + Math.max(1, Q.length));
    }
    return out;
  }
  // offset of the start of line n (1-based), clamped
  function lineStart(text, n) {
    if (n <= 1) return 0;
    let i = -1,
      k = 1;
    while (k < n) {
      const j = text.indexOf("\n", i + 1);
      if (j < 0) return i + 1;
      i = j;
      k++;
    }
    return i + 1;
  }
  function lineOf(text, pos) {
    let n = 1,
      i = -1;
    while ((i = text.indexOf("\n", i + 1)) >= 0 && i < pos) n++;
    return n;
  }

  const api = { diff, apply, EditModel, eolFor, findAll, lineStart, lineOf };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.EditModelLib = api;
})(typeof window !== "undefined" ? window : globalThis);
