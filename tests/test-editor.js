// node tests/test-editor.js : pure logic of the built-in editor (web/editmodel.js) and viewer helpers (web/views.js).
"use strict";
const path = require("path"),
  assert = require("assert");
const E = require(path.join(__dirname, "..", "web", "editmodel.js"));
const V = require(path.join(__dirname, "..", "web", "views.js"));
let n = 0,
  fail = 0;
const t = (name, fn) => {
  n++;
  try {
    fn();
  } catch (e) {
    fail++;
    console.log("FAIL " + name + ": " + e.message);
  }
};

// diff / apply
t("diff null when equal", () => assert.strictEqual(E.diff("abc", "abc"), null));
t("diff insert", () => assert.deepStrictEqual(E.diff("abc", "abXc"), { at: 2, del: "", ins: "X" }));
t("diff delete", () => assert.deepStrictEqual(E.diff("abcd", "ad"), { at: 1, del: "bc", ins: "" }));
t("diff replace", () =>
  assert.deepStrictEqual(E.diff("hello world", "hello there"), { at: 6, del: "world", ins: "there" }),
);
t("apply inverts diff", () => {
  const a = "line1\nline2\n",
    b = "line1\nLINE 2!\n";
  assert.strictEqual(E.apply(a, E.diff(a, b)), b);
});

// undo / redo
t("typing merges into one undo step", () => {
  const m = new E.EditModel("x");
  m.change("xa", [2, 2], 1000);
  m.change("xab", [3, 3], 1100);
  m.change("xabc", [4, 4], 1200);
  assert.strictEqual(m.undoS.length, 1);
  assert.strictEqual(m.undo().text, "x");
  assert.strictEqual(m.dirty, false);
});
t("pause splits undo steps", () => {
  const m = new E.EditModel("");
  m.change("a", [1, 1], 0);
  m.change("ab", [2, 2], 5000);
  assert.strictEqual(m.undo().text, "a");
  assert.strictEqual(m.undo().text, "");
  assert.strictEqual(m.undo(), null);
});
t("newline is its own step", () => {
  const m = new E.EditModel("");
  m.change("a", [1, 1], 0);
  m.change("a\n", [2, 2], 10);
  assert.strictEqual(m.undoS.length, 2);
});
t("redo after undo, cleared by new edit", () => {
  const m = new E.EditModel("abc");
  m.change("abcd", [4, 4], 0);
  m.undo();
  assert.strictEqual(m.redo().text, "abcd");
  m.undo();
  m.change("abcX", [4, 4], 9000);
  assert.strictEqual(m.redo(), null);
});
t("dirty tracks saved text, not history", () => {
  const m = new E.EditModel("a");
  m.change("ab", [2, 2], 0);
  assert.ok(m.dirty);
  m.markSaved();
  assert.ok(!m.dirty);
  m.undo();
  assert.ok(m.dirty);
  m.redo();
  assert.ok(!m.dirty);
});
t("undo limit", () => {
  const m = new E.EditModel("", { limit: 10, mergeMs: 0 });
  let s = "";
  for (let i = 0; i < 50; i++) {
    s += "\n";
    m.change(s, [i, i], i * 1000);
  }
  assert.strictEqual(m.undoS.length, 10);
});
t("undo memory cap keeps diffs small", () => {
  const big = "x".repeat(100000);
  const m = new E.EditModel("", { maxBytes: 250000, mergeMs: 0 });
  m.change(big, [0, 0], 0);
  m.change(big + big, [0, 0], 1e4);
  m.change("", [0, 0], 2e4);
  assert.ok(m.chars <= 250000 || m.undoS.length === 1);
});
t("steps that were undone and replaced no longer count as memory", () => {
  const m = new E.EditModel("", { mergeMs: 0 });
  for (let i = 0; i < 5; i++) {
    m.change("x".repeat(1000), [0, 0], i * 10);
    m.undo();
  }
  m.change("y", [1, 1], 100);
  assert.strictEqual(m.chars, 1);
});
t("selection restored on undo", () => {
  const m = new E.EditModel("hello");
  m.selBefore = [5, 5];
  m.change("hello!", [6, 6], 0);
  assert.deepStrictEqual(m.undo().sel, [5, 5]);
});

// line endings
t("eolFor keeps file's own", () => {
  assert.strictEqual(E.eolFor("a\nb", "crlf"), "crlf");
  assert.strictEqual(E.eolFor("a", "lf"), "lf");
  assert.strictEqual(E.eolFor("a", "cr"), "cr");
});
t("eolFor none -> lf", () => assert.strictEqual(E.eolFor("a\nb", "none"), "lf"));
t("eolFor mixed -> most common", () => {
  assert.strictEqual(E.eolFor("a\r\nb\r\nc\nd", "mixed"), "crlf");
  assert.strictEqual(E.eolFor("a\nb\nc\r\nd", "mixed"), "lf");
});

// find / go to line
t("findAll case-insensitive", () => assert.deepStrictEqual(E.findAll("Foo foo FOO", "foo", false), [0, 4, 8]));
t("findAll case-sensitive", () => assert.deepStrictEqual(E.findAll("Foo foo FOO", "foo", true), [4]));
t("findAll non-overlapping, capped", () => {
  assert.deepStrictEqual(E.findAll("aaaa", "aa", true), [0, 2]);
  assert.strictEqual(E.findAll("x".repeat(50), "x", true, 7).length, 7);
});
t("findAll empty query", () => assert.deepStrictEqual(E.findAll("abc", "", true), []));
t("lineStart / lineOf", () => {
  const s = "ab\ncd\nef";
  assert.strictEqual(E.lineStart(s, 1), 0);
  assert.strictEqual(E.lineStart(s, 2), 3);
  assert.strictEqual(E.lineStart(s, 3), 6);
  assert.strictEqual(E.lineStart(s, 99), 6);
  assert.strictEqual(E.lineOf(s, 0), 1);
  assert.strictEqual(E.lineOf(s, 4), 2);
  assert.strictEqual(E.lineOf(s, 7), 3);
});

// CSV
t("csv quotes, doubled quotes, newline in field", () => {
  const r = V.parseCsv('a,b\n"x,1","say ""hi""\nthere"\n', ",");
  assert.deepStrictEqual(r.rows, [
    ["a", "b"],
    ["x,1", 'say "hi"\nthere'],
  ]);
});
t("csv CRLF and BOM", () =>
  assert.deepStrictEqual(V.parseCsv("﻿a,b\r\n1,2\r\n", ",").rows, [
    ["a", "b"],
    ["1", "2"],
  ]),
);
t("tsv", () =>
  assert.deepStrictEqual(V.parseCsv("a\tb\n1\t2", "\t").rows, [
    ["a", "b"],
    ["1", "2"],
  ]),
);
t("csv row cap", () => {
  let s = "";
  for (let i = 0; i < 5000; i++) s += i + ",x\n";
  const r = V.parseCsv(s, ",", 100);
  assert.strictEqual(r.rows.length, 100);
  assert.ok(r.more);
});
// hex
t("hexDump format", () => {
  const d = V.hexDump(new Uint8Array([0x50, 0x4b, 3, 4, 65, 66, 0, 255]));
  assert.ok(d.startsWith("00000000  50 4b 03 04 41 42 00 ff "));
  assert.ok(d.endsWith("PK..AB.."));
});
t("hexDump 4 KB = 256 lines", () => assert.strictEqual(V.hexDump(new Uint8Array(4096)).split("\n").length, 256));
// virtual list window
t("listWindow middle", () =>
  assert.deepStrictEqual(V.listWindow(10000, 22, 22000, 440, 10), { start: 990, end: 1030 }),
);
t("listWindow top / bottom clamp", () => {
  assert.deepStrictEqual(V.listWindow(100, 20, 0, 400, 5), { start: 0, end: 25 });
  assert.deepStrictEqual(V.listWindow(100, 20, 1900, 400, 5), { start: 90, end: 100 });
});
t("listWindow empty", () => assert.deepStrictEqual(V.listWindow(0, 20, 0, 400, 5), { start: 0, end: 0 }));

console.log(n - fail + "/" + n + " passed");
process.exit(fail ? 1 : 0);
