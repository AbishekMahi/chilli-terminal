// node tests/test-safe.js : checks the pure helpers in web/safe.js (path guard, text cleaning, paste, caps, next asking).
"use strict";
const path = require("path"),
  fs = require("fs"),
  assert = require("assert");
const S = require(path.join(__dirname, "..", "web", "safe.js"));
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

// path guard: same cases as the C# rule (tests/cs)
const cases = JSON.parse(fs.readFileSync(path.join(__dirname, "cwd-cases.json"), "utf8"));
for (const c of cases)
  t("isLocalDrivePath " + JSON.stringify(c.p).slice(0, 60), () => assert.strictEqual(S.isLocalDrivePath(c.p), c.ok));
const fcases = JSON.parse(fs.readFileSync(path.join(__dirname, "file-cases.json"), "utf8"));
for (const c of fcases)
  t("isPlainFilePath " + JSON.stringify(c.p), () => assert.strictEqual(S.isPlainFilePath(c.p), c.ok));
t("isLocalDrivePath non-string", () => {
  assert.strictEqual(S.isLocalDrivePath(null), false);
  assert.strictEqual(S.isLocalDrivePath(5), false);
});

// text cleaning
t("cleanText strips bidi and zero-width", () => assert.strictEqual(S.cleanText("ab‮cd​ef⁦g﻿"), "abcdefg"));
t("cleanText strips tag chars", () => assert.strictEqual(S.cleanText("a\u{E0041}b"), "ab"));
t("cleanText control chars become spaces", () => assert.strictEqual(S.cleanText("a\x1b[31mb\x07"), "a [31mb "));
t("cleanText caps length", () => assert.strictEqual(S.cleanText("x".repeat(100000), 256).length, 256));
t("cleanText keeps normal unicode", () => assert.strictEqual(S.cleanText("Café ✳ 日本"), "Café ✳ 日本"));
t("cleanText null", () => assert.strictEqual(S.cleanText(null), ""));

// paste
t("pasteClean keeps tab and newline, normalises CRLF", () =>
  assert.strictEqual(S.pasteClean("a\tb\r\nc\rd\n"), "a\tb\nc\nd\n"),
);
t("pasteClean drops ESC and C1", () => assert.strictEqual(S.pasteClean("x\x1b[201~y\x9bz\x00"), "x[201~yz"));
t("needsPasteConfirm multi-line, no bracketed paste", () =>
  assert.strictEqual(S.needsPasteConfirm("ls\nrm -rf x", false), true),
);
t("needsPasteConfirm trailing newline counts (it would run)", () =>
  assert.strictEqual(S.needsPasteConfirm("ls\n", false), true),
);
t("needsPasteConfirm one line", () => assert.strictEqual(S.needsPasteConfirm("ls -la", false), false));
t("needsPasteConfirm bracketed paste on", () => assert.strictEqual(S.needsPasteConfirm("a\nb", true), false));

// set cap keeps the newest
t("capSet drops oldest", () => {
  const s = new Set();
  for (let i = 0; i < 2500; i++) s.add("p" + i);
  S.capSet(s, 2000);
  assert.strictEqual(s.size, 2000);
  assert.ok(!s.has("p0") && !s.has("p499") && s.has("p500") && s.has("p2499"));
});
t("capSet under limit untouched", () => {
  const s = new Set(["a"]);
  S.capSet(s, 2000);
  assert.strictEqual(s.size, 1);
});

// next asking session
const A = { id: 1 },
  B = { id: 2, asking: true },
  C = { id: 3 },
  D = { id: 4, asking: true };
t("nextAsking after active", () => assert.strictEqual(S.nextAsking([A, B, C, D], B), D));
t("nextAsking wraps", () => assert.strictEqual(S.nextAsking([A, B, C, D], D), B));
t("nextAsking none", () => assert.strictEqual(S.nextAsking([A, C], A), null));
t("nextAsking only the active one asks", () => assert.strictEqual(S.nextAsking([A, B], B), null));

// Scripts (same list as app/Files.cs FileKind.Script; tests\cs compares the two)
t("isScriptPath ps1, BAT, sh, py, url", () =>
  assert.ok(
    S.isScriptPath("C:\\x\\a.ps1") &&
      S.isScriptPath("C:\\x\\b.BAT") &&
      S.isScriptPath("C:\\x\\c.sh") &&
      S.isScriptPath("C:\\x\\d.py") &&
      S.isScriptPath("C:\\x\\e.url"),
  ),
);
t("isScriptPath not txt/md/exe/none", () =>
  assert.ok(
    !S.isScriptPath("C:\\x\\a.txt") &&
      !S.isScriptPath("C:\\x\\a.md") &&
      !S.isScriptPath("C:\\x\\a.exe") &&
      !S.isScriptPath("C:\\x\\README") &&
      !S.isScriptPath(null),
  ),
);
t("isScriptPath uses the last extension", () =>
  assert.ok(S.isScriptPath("C:\\x\\notes.txt.ps1") && !S.isScriptPath("C:\\x\\run.ps1.txt")),
);
t("SCRIPT_EXTS lower-case, dotted, no duplicates", () =>
  assert.ok(S.SCRIPT_EXTS.every(e => /^\.[a-z0-9]+$/.test(e)) && new Set(S.SCRIPT_EXTS).size === S.SCRIPT_EXTS.length),
);
t("defaultAppLabel says scripts are only revealed", () =>
  assert.ok(
    /shows it in Explorer/.test(S.defaultAppLabel("C:\\x\\a.ps1")) &&
      S.defaultAppLabel("C:\\x\\a.txt") === "Open with default app",
  ),
);

// clickable path detection and resolution (folder links, suffixes, punctuation, relative, tilde, refused)
const links = s => S.findPathLinks(s).map(l => l.text);
const eqL = (s, want) => t("findPathLinks " + JSON.stringify(s), () => assert.deepStrictEqual(links(s), want));
eqL("see C:\\Users\\sam\\Tools\\demo-logo\\assets\\branding\\previews", [
  "C:\\Users\\sam\\Tools\\demo-logo\\assets\\branding\\previews",
]);
eqL("Saved to C:\\work\\setlist\\exports.", ["C:\\work\\setlist\\exports"]);
eqL("files: C:\\work\\a.txt, C:\\work\\b.txt; done", ["C:\\work\\a.txt", "C:\\work\\b.txt"]);
eqL("(see C:\\work\\tour\\dates.csv)", ["C:\\work\\tour\\dates.csv"]);
eqL("in 'C:\\work\\notes.md': ok", ["C:\\work\\notes.md"]);
eqL('open "C:\\Program Files (x86)\\Chilli\\notes.txt" now', ["C:\\Program Files (x86)\\Chilli\\notes.txt"]);
eqL("C:\\Program\\Tool (x86)\\bin", ["C:\\Program\\Tool"]); // unquoted: stops at the space
eqL("at C:\\work\\app\\src\\main.ts:42:7.", ["C:\\work\\app\\src\\main.ts:42:7"]);
eqL("C:\\work\\app\\Program.cs(12,5): error CS1002", ["C:\\work\\app\\Program.cs(12,5)"]);
eqL("edit src/components/Setlist.tsx:10 please", ["src/components/Setlist.tsx:10"]);
eqL("run ./scripts/build.ps1 and ../shared/", ["./scripts/build.ps1", "../shared/"]);
eqL("home ~/projects/setlist/README.md!", ["~/projects/setlist/README.md"]);
eqL("forward C:/work/setlist/ then", ["C:/work/setlist/"]);
eqL("url https://example.com/a/b.js and http://x.io/docs/readme.md", []);
eqL("file:///C:/work/setlist/index.html", ["file:///C:/work/setlist/index.html"]);
eqL("notes.md", ["notes.md"]);
t("findPathLinks offsets point at the text", () => {
  const s = 'x "C:\\a b\\c.txt" y',
    l = S.findPathLinks(s)[0];
  assert.strictEqual(s.slice(l.start, l.end), l.text);
});
// names with spaces and no quotes: the longest text that is really on the disk
const joined = (text, disk) =>
  S.joinSpaced(text, S.findPathLinks(text), x => {
    const r = S.resolveLinkPath(x, "C:\\work", "C:\\Users\\sam");
    return !!r && disk.includes(r.path);
  });
const eqJ = (text, disk, want) =>
  t("path with spaces " + JSON.stringify(text), () => {
    const found = joined(text, disk);
    assert.deepStrictEqual(
      found.map(l => l.text),
      want,
    );
    for (const l of found) assert.strictEqual(text.slice(l.start, l.end), l.text);
  });
const REPORT = "C:\\Users\\sam\\My tour\\night one\\REPORT.md",
  DATES = "C:\\work\\Tour files\\dates.csv";
eqJ("- " + REPORT, [REPORT, "C:\\Users\\sam"], [REPORT]);
eqJ(
  "- C:\\Users\\sam\\My tour\\LAUNCH.html",
  ["C:\\Users\\sam\\My tour\\LAUNCH.html"],
  ["C:\\Users\\sam\\My tour\\LAUNCH.html"],
);
eqJ("Saved to " + REPORT + ". Open it now.", [REPORT], [REPORT]);
eqJ("(see " + REPORT + ")", [REPORT], [REPORT]);
eqJ(REPORT + ":42:7 is wrong", [REPORT], [REPORT + ":42:7"]);
eqJ(
  "open C:\\work\\set list (final) v2.txt please",
  ["C:\\work\\set list (final) v2.txt"],
  ["C:\\work\\set list (final) v2.txt"],
);
eqJ("folder C:\\Users\\sam\\My tour is new", ["C:\\Users\\sam\\My tour"], ["C:\\Users\\sam\\My tour"]);
eqJ("~\\My tour\\a.md", ["C:\\Users\\sam\\My tour\\a.md"], ["~\\My tour\\a.md"]);
eqJ("wrote Tour files\\dates.csv today", [DATES], ["Tour files\\dates.csv"]);
eqJ(REPORT + " " + DATES, [REPORT, DATES], [REPORT, DATES]);
eqJ(
  "C:\\work\\a.txt and C:\\work\\b.txt",
  ["C:\\work\\a.txt", "C:\\work\\b.txt"],
  ["C:\\work\\a.txt", "C:\\work\\b.txt"],
);
eqJ(
  "C:\\work\\a.txt or ..\\work\\b.txt",
  ["C:\\work\\a.txt", "C:\\work\\b.txt"],
  ["C:\\work\\a.txt", "..\\work\\b.txt"],
); // "a.txt or .." is no folder
eqJ("- " + REPORT, [], ["C:\\Users\\sam\\My", "one\\REPORT.md"]); // nothing there: as before
eqJ('"' + REPORT + '" and more', [REPORT], [REPORT]);
t("longer texts of a link are limited", () => {
  const text = "C:\\a" + " b".repeat(5000),
    list = S.longerLinks(text, S.findPathLinks(text)[0]);
  assert.ok(list.length > 0 && list.length <= 12);
  assert.ok(list.every(x => x.text.length <= 300));
});
const R = (raw, cwd, home) =>
  S.resolveLinkPath(raw, cwd === undefined ? "C:\\work\\setlist" : cwd, home === undefined ? "C:\\Users\\sam" : home);
const eqR = (raw, want, cwd, home) =>
  t(
    "resolveLinkPath " +
      JSON.stringify(raw) +
      (cwd !== undefined ? " cwd=" + cwd : "") +
      (home !== undefined ? " home=" + JSON.stringify(home) : ""),
    () => assert.deepStrictEqual(R(raw, cwd, home), want),
  );
eqR("C:\\Users\\sam\\Tools\\demo-logo\\assets\\branding\\previews", {
  path: "C:\\Users\\sam\\Tools\\demo-logo\\assets\\branding\\previews",
  line: 0,
  col: 0,
});
eqR("C:\\work\\setlist\\exports\\", { path: "C:\\work\\setlist\\exports", line: 0, col: 0 });
eqR("C:/work/setlist/src/main.ts:42:7", { path: "C:\\work\\setlist\\src\\main.ts", line: 42, col: 7 });
eqR("C:\\work\\app\\Program.cs(12,5)", { path: "C:\\work\\app\\Program.cs", line: 12, col: 5 });
eqR("src/components/Setlist.tsx:10", { path: "C:\\work\\setlist\\src\\components\\Setlist.tsx", line: 10, col: 0 });
eqR("../shared/", { path: "C:\\work\\shared", line: 0, col: 0 });
eqR(".\\scripts\\..\\README.md", { path: "C:\\work\\setlist\\README.md", line: 0, col: 0 });
eqR("~/projects/notes.md", { path: "C:\\Users\\sam\\projects\\notes.md", line: 0, col: 0 });
eqR("~", { path: "C:\\Users\\sam", line: 0, col: 0 });
eqR('"C:\\Program Files (x86)\\Chilli"', { path: "C:\\Program Files (x86)\\Chilli", line: 0, col: 0 });
eqR("file:///C:/work/My%20Docs/a.txt", { path: "C:\\work\\My Docs\\a.txt", line: 0, col: 0 });
eqR("C:\\", { path: "C:\\", line: 0, col: 0 });
eqR("C:\\..\\..\\Windows", { path: "C:\\Windows", line: 0, col: 0 });
for (const bad of [
  "\\\\server\\share\\x.txt",
  "//server/share/x.txt",
  "\\\\?\\C:\\x.txt",
  "\\\\.\\PhysicalDrive0",
  "C:\\work\\CON",
  "C:\\work\\nul.txt",
  "C:foo.txt",
  "\\Windows\\x.txt",
  "file://server/share/x",
  "C:\\work\\a?.txt",
  "",
])
  eqR(bad, null);
eqR("notes.md", null, "\\\\server\\share"); // relative against a network cwd: refused
eqR("~/x.md", null, undefined, ""); // no home known: refused
t("linkRange maps a wrapped link across rows (1-based, inclusive end)", () =>
  assert.deepStrictEqual(S.linkRange(75, 95, 3, 80), { start: { x: 76, y: 3 }, end: { x: 15, y: 4 } }),
);
t("linkRange single row", () =>
  assert.deepStrictEqual(S.linkRange(2, 12, 7, 80), { start: { x: 3, y: 7 }, end: { x: 12, y: 7 } }),
);

console.log(n - fail + "/" + n + " passed");
process.exit(fail ? 1 : 0);
