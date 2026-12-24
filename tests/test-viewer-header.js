// Unit tests for web/viewhdr.js (viewer header matrix + tab close rules). node tests/test-viewer-header.js
"use strict";
const H = require("../web/viewhdr.js");
const S = require("../web/safe.js");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n + (x !== undefined ? "  " + JSON.stringify(x) : ""));
};
const leaf = p => p.split(/[\\/]/).pop(),
  dirOf = p => p.replace(/[\\/][^\\/]*$/, "");
const btns = m => {
  const a = H.actionsFor(m);
  return ["edit", "ext", "more"].filter(k => a[k]).join(",");
};

// ---- every mode x every button (the full matrix, written out so a change to the table must change this test)
const WANT = {
  loading: "",
  activity: "",
  files: "",
  preview: "",
  git: "",
  panel: "",
  error: "",
  text: "edit,ext,more",
  markdown: "edit,ext,more",
  table: "edit,ext,more",
  json: "edit,ext,more",
  script: "edit,ext,more",
  svg: "edit,ext,more",
  editor: "edit,ext,more",
  "text-readonly": "ext,more",
  "text-part": "ext,more",
  big: "ext,more",
  image: "ext,more",
  pdf: "ext,more",
  audio: "ext,more",
  video: "ext,more",
  zip: "ext,more",
  archive: "ext,more",
  office: "ext,more",
  binary: "ext,more",
  program: "more",
};
ok(
  "matrix covers exactly the documented modes",
  JSON.stringify(Object.keys(WANT).sort()) === JSON.stringify(H.MODES.slice().sort()),
  H.MODES,
);
for (const m of H.MODES) {
  ok("mode " + m + " buttons", btns(m) === WANT[m], [btns(m), WANT[m]]);
  const a = H.actionsFor(m);
  ok("mode " + m + " always has Close", a.close === true);
  ok(
    "mode " + m + " tooltips on every button",
    ["edit", "ext", "more", "close"].every(k => typeof a.tips[k] === "string" && a.tips[k].length > 5),
  );
  ok("mode " + m + " editOn only in the editor", a.editOn === (m === "editor"));
}
ok("unknown mode shows only Close", btns("nonsense") === "" && H.actionsFor("nonsense").close);
ok("close tooltip says Close all tabs", /Close all tabs/.test(H.actionsFor("text").tips.close));
ok(
  "risky Ext tooltip mentions never run",
  /never run/.test(H.actionsFor("script", true).tips.ext) && !/never run/.test(H.actionsFor("text", false).tips.ext),
);
ok("editor pencil tooltip is Done", /Done/.test(H.actionsFor("editor").tips.edit));

// ---- classify: host answers -> modes
const P = "C:\\work\\setlist-app\\";
const C = (name, o, ed) => H.classify(P + name, o && { path: P + name, ...o }, ed);
const cases = [
  ["activity:view", null, false, "activity"],
  ["chat:view", null, false, "files"],
  ["help:view", null, false, "panel"],
  ["preview:", null, false, "preview"],
  ["preview:", { kind: "text", editable: true, path: "preview:" }, false, "preview"],
  ["notes.txt", null, false, "loading"],
  ["notes.txt", { kind: "text", editable: true }, false, "text"],
  ["notes.txt", { kind: "text", editable: true }, true, "editor"],
  ["README.md", { kind: "text", editable: true }, false, "markdown"],
  ["README.MARKDOWN", { kind: "text", editable: true }, false, "markdown"],
  ["tour.csv", { kind: "text", editable: true }, false, "table"],
  ["tour.tsv", { kind: "text", editable: true }, false, "table"],
  ["package.json", { kind: "text", editable: true }, false, "json"],
  ["deploy.ps1", { kind: "text", editable: true, risky: true }, false, "script"],
  ["build.bat", { kind: "text", editable: true }, false, "script"],
  ["deploy.ps1", { kind: "text", editable: true, risky: true }, true, "editor"],
  ["latin1.txt", { kind: "text", editable: false }, false, "text-readonly"],
  ["latin1.txt", { kind: "text", editable: false }, true, "text-readonly"],
  ["huge.log", { kind: "text", part: "head", editable: false }, false, "text-part"],
  ["huge.log", { kind: "text", part: "tail", editable: true }, true, "text-part"],
  ["cover.png", { kind: "img" }, false, "image"],
  ["logo.svg", { kind: "img" }, false, "svg"],
  ["logo.svg", { kind: "svg" }, false, "svg"],
  ["poster.png", { kind: "big" }, false, "big"],
  ["setlist.pdf", { kind: "pdf" }, false, "pdf"],
  ["demo.mp3", { kind: "audio" }, false, "audio"],
  ["demo.mp4", { kind: "video" }, false, "video"],
  ["src.zip", { kind: "zip" }, false, "zip"],
  ["src.7z", { kind: "archive" }, false, "archive"],
  ["plan.docx", { kind: "office" }, false, "office"],
  ["data.bin", { kind: "bin" }, false, "binary"],
  ["installer.exe", { kind: "bin", risky: true }, false, "program"],
  ["odd.ps1", { kind: "bin", risky: true }, false, "binary"], // a binary-looking script is still a file you may open in an editor
  ["missing.txt", { kind: "err" }, false, "error"],
  ["weird.xyz", { kind: "newkind" }, false, "binary"],
];
for (const [n, o, ed, want] of cases) {
  const p = /:view$/.test(n) ? n : P + n;
  const pseudo = /:view$/.test(n) || n === "preview:";
  const got = pseudo ? H.classify(n, o, ed) : C(n, o, ed);
  ok(`classify ${n} ${JSON.stringify(o)} editing=${ed}`, got === want, [got, want]);
}
ok(
  "panel paths never count as files",
  !H.isFileTab("activity:view") &&
    !H.isFileTab("chat:view") &&
    !H.isFileTab("help:view") &&
    H.isFileTab(P + "a.txt") &&
    !H.isFileTab(""),
);
ok("a drive path is never a panel", !H.isPanelPath("C:\\x\\activity:view") && !H.isPanelPath("c:view\\a"));
// script list stays the same as safe.js (the host list) for every extension
for (const e of S.SCRIPT_EXTS)
  ok("script ext " + e + " -> script mode", C("x" + e, { kind: "text", editable: true }) === "script");
ok(
  "not every code file is a script (.ts .css .cs)",
  ["a.ts", "a.css", "a.cs", "a.go"].every(f => C(f, { kind: "text", editable: true }) === "text"),
);

// ---- title and tab labels
const tf = H.titleFor("text", P + "notes.txt", leaf, dirOf);
ok(
  "file title: name, folder, full path tooltip",
  tf.main === "notes.txt" && tf.sub === "C:\\work\\setlist-app" && tf.tip === P + "notes.txt",
);
ok("activity title", H.titleFor("activity", "activity:view", leaf, dirOf).main === "Activity");
ok("files title", H.titleFor("files", "chat:view", leaf, dirOf).main === "Files in this session");
ok(
  "tab labels",
  H.tabLabel("chat:view", leaf) === "Files" &&
    H.tabLabel("activity:view", leaf) === "Activity" &&
    H.tabLabel(P + "a.md", leaf) === "a.md" &&
    H.tabLabel("help:view", leaf) === "help",
);
// The preview's pseudo path "preview:" is a panel (title + X only), never a file; drive paths stay files
ok(
  "preview is a panel, not a file",
  H.isPanelPath("preview:") &&
    !H.isFileTab("preview:") &&
    H.isFileTab("C:\\preview:") === true &&
    H.tabLabel("preview:", leaf) === "Preview" &&
    H.titleFor("preview", "preview:", leaf, dirOf).main === "Preview",
);
ok(
  "preview header: no Edit / Open externally / more",
  (a => !a.edit && !a.ext && !a.more && a.close)(H.actionsFor("preview")),
);

// ---- tab close semantics
const A = P + "a.txt",
  B = P + "b.md",
  Cc = P + "c.csv",
  ACT = "activity:view",
  F = "chat:view";
const dirty = s => p => s.includes(p);
let r = H.closePlan([A, B, Cc], B, "one", B, dirty([]));
ok(
  "close one (active, middle): next is the tab that took its place",
  JSON.stringify(r.tabs) === JSON.stringify([A, Cc]) && r.next === Cc && !r.closeViewer && r.dirty.length === 0,
  r,
);
r = H.closePlan([A, B, Cc], Cc, "one", Cc, dirty([]));
ok("close one (active, last): next is the new last", r.next === B, r);
r = H.closePlan([A, B, Cc], A, "one", Cc, dirty([]));
ok("close one (not active): active stays", r.next === A && JSON.stringify(r.tabs) === JSON.stringify([A, B]), r);
r = H.closePlan([A], A, "one", A, dirty([]));
ok("close the last tab: viewer closes", r.closeViewer && r.next === "" && r.tabs.length === 0, r);
r = H.closePlan([A, B], A, "one", B, dirty([A]));
ok("close one clean tab: no confirm even if another tab is dirty", r.dirty.length === 0, r);
r = H.closePlan([A, B], A, "one", A, dirty([A, B]));
ok("close one dirty tab: confirm covers that tab only", JSON.stringify(r.dirty) === JSON.stringify([A]), r);
r = H.closePlan([A, ACT, B, F], ACT, "all", null, dirty([B]));
ok(
  "close all: every tab incl. Activity and Files, viewer closes, dirty listed",
  r.closeViewer && r.tabs.length === 0 && r.close.length === 4 && JSON.stringify(r.dirty) === JSON.stringify([B]),
  r,
);
r = H.closePlan([A, ACT, B, F], A, "all", null, dirty([A, B]));
ok("close all: confirm covers every dirty tab", JSON.stringify(r.dirty) === JSON.stringify([A, B]), r);
r = H.closePlan([A, ACT, B, F], B, "others", ACT, dirty([B]));
ok(
  "close others: keeps that tab, shows it, dirty others listed",
  JSON.stringify(r.tabs) === JSON.stringify([ACT]) &&
    r.next === ACT &&
    JSON.stringify(r.dirty) === JSON.stringify([B]) &&
    !r.closeViewer,
  r,
);
r = H.closePlan([A], A, "others", A, dirty([]));
ok("close others with one tab: nothing to close", r.close.length === 0 && r.tabs.length === 1, r);
r = H.closePlan([A, B], A, "one", Cc, dirty([]));
ok("closing a tab that is not open changes nothing", r.close.length === 0 && r.tabs.length === 2 && r.next === A, r);
ok("activity tab closes like a file (middle click/x)", H.closePlan([ACT, A], ACT, "one", ACT, dirty([])).next === A);
ok(
  "plan does not mutate the input",
  (() => {
    const t = [A, B];
    H.closePlan(t, A, "all", null, dirty([]));
    H.closePlan(t, A, "one", A, dirty([]));
    return t.length === 2;
  })(),
);

console.log(`${pass} passed, ${fail} failed`);
process.exit(fail ? 1 : 0);
