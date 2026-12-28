// node tests/test-os.js : what differs on a Mac (web/os.js, web/help-mac.js): keys, words, paths, quoting. The same run checks that
// without the flag (Windows) every function gives back what it was given.
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm"),
  assert = require("assert"),
  { read, coreRaw, declaration, strings, value } = require("./source.js");
const WEB = path.join(__dirname, "..", "web"),
  W = f => fs.readFileSync(path.join(WEB, f), "utf8");
const Os = require(path.join(WEB, "os.js")),
  S = require(path.join(WEB, "safe.js")),
  P = require(path.join(WEB, "preview-url.js")),
  L = require(path.join(WEB, "launcher-opts.js")),
  V = require(path.join(WEB, "viewhdr.js"));
let n = 0,
  bad = 0;
const t = (name, fn) => {
  n++;
  try {
    fn();
  } catch (e) {
    bad++;
    console.log("FAIL " + name + ": " + e.message.slice(0, 700));
  }
};
const eq = (name, a, b) => t(name, () => assert.deepStrictEqual(a, b));
const js = fs.readdirSync(WEB).filter(f => f.endsWith(".js") && f !== "os.js" && f !== "help-mac.js"),
  all = js.map(f => read("web/" + f)).join("\n"),
  pageText = js.flatMap(f => strings(W(f))).join("\n");

/* Windows: nothing changes */
Os.set("");
const WORDS = [...Object.keys(Os.TEXT), "Show in Windows Explorer", "Ctrl+S", "this PC", "C:\\work"];
eq("Windows: words stay", WORDS.map(Os.text), WORDS);
{
  const m = Object.fromEntries(Object.entries(Os.KEYS).map(([a, k]) => [a, k[0]])),
    c = { ...m };
  Os.fixKeys(m);
  eq("Windows: keys stay", m, c);
}
eq("Windows: spelling of keys stays", Os.norm("Shift+Ctrl+T"), "shift+ctrl+t");
eq(
  "Windows: paths",
  [Os.native("a/b"), Os.quote("C:\\a b"), Os.quote("C:\\a&b"), Os.slashEnd("C:\\x\\\\"), Os.termKey("cmd+k")],
  ["a\\b", '"C:\\a b"', "C:\\a&b", "C:\\x", null],
);
eq("Windows: command key", [Os.mod({ ctrlKey: true }), Os.mod({ metaKey: true, ctrlKey: false })], [true, false]);

/* The tables match the code */
const DEF = {
  ...value(coreRaw(), "DEFAULTS").keys,
  ...value(W("panes-boot.js"), "PK"),
  ...value(W("activity-boot.js"), "AK"),
  ...value(W("help-boot.js"), "HK"),
  ...value(W("preview-boot.js"), "PK"),
};
eq(
  "every shortcut has a Mac one, from the same Windows default",
  Object.fromEntries(
    Object.entries(Os.KEYS)
      .map(([a, k]) => [a, k[0]])
      .sort(),
  ),
  Object.fromEntries(Object.entries(DEF).sort()),
);
eq(
  "every changed text is still in the page",
  Object.keys(Os.TEXT).filter(k => !pageText.includes(k)),
  [],
);
t("os.js is the first script of the page", () =>
  assert.ok(/<script src="([^"]+)"/.exec(W("index.html"))[1] === "os.js"),
);
t("the CSP only got the Mac media address", () => {
  const c = /Content-Security-Policy"\s+content="([^"]+)"/.exec(W("index.html"))[1];
  assert.ok(!/\*|https:(?!\/\/media\.invalid)|http:/.test(c), c);
});

/* Keys on a Mac */
Os.set("mac");
const M = Object.fromEntries(Object.entries(Os.KEYS).map(([a, k]) => [a, k[0]]));
M.find = "cmd+shift+x";
Os.fixKeys(M);
eq("a key the user chose stays", M.find, "cmd+shift+x");
eq(
  "no shortcut twice",
  Object.values(M).filter((k, i, l) => l.indexOf(k) !== i),
  [],
);
eq(
  "Ctrl+letter is never taken",
  Object.entries(M).filter(([, k]) => /^ctrl\+(shift\+)?[a-z\\]$/.test(k)),
  [],
);
eq(
  "Cmd+Q, H, M, C-Z of the menu bar are not taken",
  Object.values(M).filter(k => /^cmd\+[qhmzxa]$/.test(k)),
  [],
);
eq(
  "no double focus keys",
  Object.keys(M).filter(k => /Alt$/.test(k)),
  [],
);
eq("any order of keys", ["shift+cmd+t", "Command+Shift+T", "option+meta+arrowleft", "cmd++", "cmd+="].map(Os.norm), [
  "cmd+shift+t",
  "cmd+shift+t",
  "cmd+alt+arrowleft",
  "cmd++",
  "cmd+=",
]);
{
  const map = {};
  for (const [a, k] of Object.entries(M)) map[Os.norm(k)] = a;
  Os.moreKeys(map, M);
  eq(
    "other spellings",
    ["cmd+shift++", "cmd+_", "cmd+shift+}", "cmd+shift+{", "f1", "cmd+shift+?"].map(k => map[k]),
    ["zoomIn", "zoomOut", "nextTab", "prevTab", "help", "help"],
  );
}
eq(
  "names of keys",
  [
    "cmd+shift+t",
    "ctrl+cmd+arrowleft",
    "cmd+alt+arrowup",
    "ctrl+shift+tab",
    "cmd+,",
    "cmd+=",
    "cmd++",
    "escape",
    "shift+enter",
    "cmd+\\",
    "f1",
  ].map(Os.keyText),
  ["⇧⌘T", "⌃⌘←", "⌥⌘↑", "⌃⇧⇥", "⌘,", "⌘=", "⌘+", "Esc", "⇧↩", "⌘\\", "F1"],
);
{
  const got = [],
    T = { input: s => got.push(s), clear: () => got.push("clear"), selectAll: () => got.push("all") };
  for (const k of [
    "cmd+arrowleft",
    "cmd+arrowright",
    "cmd+backspace",
    "alt+arrowleft",
    "alt+arrowright",
    "alt+backspace",
    "cmd+k",
    "cmd+a",
  ])
    Os.termKey(k)(T);
  eq("terminal habits", got, ["\x01", "\x05", "\x15", "\x1bb", "\x1bf", "\x1b\x7f", "clear", "all"]);
  eq("Ctrl keys are left alone", ["ctrl+a", "ctrl+c", "ctrl+v", "ctrl+k", "ctrl+b"].map(Os.termKey), [
    null,
    null,
    null,
    null,
    null,
  ]);
}
// combo() of the page itself
const combo = (() => {
  return vm.runInNewContext(declaration(coreRaw(), "combo") + ";combo", { Os });
})();
const ev = (key, o) => ({ key, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false, code: "", ...o });
eq(
  "combo",
  [
    combo(ev("t", { metaKey: true })),
    combo(ev("∂", { metaKey: true, altKey: true, code: "KeyD" })),
    combo(ev("å", { altKey: true, code: "KeyA" })),
    combo(ev("Tab", { ctrlKey: true, shiftKey: true })),
    combo(ev("Meta", { metaKey: true })),
  ],
  ["cmd+t", "cmd+alt+d", "alt+å", "ctrl+shift+tab", ""],
);
Os.set("");
eq("combo on Windows does not know Cmd", combo(ev("t", { metaKey: true, ctrlKey: true })), "ctrl+t");
Os.set("mac");

/* Words */
eq(
  "words",
  [
    "Show in Windows Explorer",
    "Windows alert when a session",
    "Save (Ctrl+S)",
    "Ctrl+click: open",
    "Localhost preview (Ctrl+Shift+U)",
    "PC may sleep",
    "e.g. C:\\code\\my-project  (empty = home)",
    "Also changes with Ctrl + and Ctrl -",
    "Previous (Shift+Enter)",
    "Windows account",
  ].map(Os.text),
  [
    "Show in Finder",
    "Notification when a session",
    "Save (⌘S)",
    "Cmd+click: open",
    "Localhost preview (⇧⌘U)",
    "Mac may sleep",
    "e.g. /Users/you/code/my-project  (empty = home)",
    "Also changes with ⌘+ and ⌘-",
    "Previous (⇧↩)",
    "Mac user account",
  ],
);
const LEFT =
  /Windows|(?:logs|docs|scripts)\\|\bPC\b|PowerShell|WebView2|\bCtrl|\bAlt\+|C:\\|%\w+%|\.exe\b(?! at the end)|\.cmd\b|DPAPI|\\\\|Notepad|taskbar/;
const said = [];
for (const m of all.matchAll(/osT\(("(?:[^"\\]|\\.)*")\)/g)) said.push(JSON.parse(m[1]));
t("wrapped texts found", () => assert.ok(said.length > 80, said.length));
eq(
  "no Windows word is left in the page",
  said.map(Os.text).filter(x => LEFT.test(x)),
  [],
);
const HM = require(path.join(WEB, "help-mac.js")),
  HD = require(path.join(WEB, "help-data.js"));
const texts = h =>
  [
    ...h.ENTRIES.flatMap(e => [e.name, e.what, e.where, ...(e.how || []), ...(e.fixed || []), ...(e.palette || [])]),
    ...h.FIXED_KEYS.flat(),
    ...h.WHATS_NEW.flatMap(w => w.items),
    ...h.TOUR.flatMap(x => [x.t, x.x]),
  ].filter(Boolean);
const before = texts(HD);
eq(
  "every changed help text still exists",
  HM.SAY.map(x => x[0]).filter(k => !before.some(s => s.startsWith(k))),
  [],
);
HM.apply(HD);
eq(
  "no Windows word is left in the help",
  texts(HD).filter(x => LEFT.test(x)),
  [],
);
eq(
  "help entries stay whole",
  HD.ENTRIES.filter(e => !e.name || !e.what || !e.how.length || e.what.length > 260).map(e => e.id),
  [],
);
eq(
  "help keys exist on a Mac",
  HD.ENTRIES.flatMap(e => e.keys || []).filter(k => !(k in M)),
  [],
);
eq(
  'no "See" button points at a help entry that is gone',
  HD.ENTRIES.filter(e => e.tryIt && e.tryIt.k === "help" && !HD.byId(e.tryIt.id)).map(e => e.id),
  [],
);
t("shell install commands", () => {
  const s = W("start.js");
  assert.ok(
    s.includes('"curl -fsSL https://claude.ai/install.sh | bash"') &&
      s.includes('"curl -fsSL https://chatgpt.com/codex/install.sh | sh"'),
  );
});

/* Paths */
for (const [f, fn] of [
  ["cwd-cases-mac.json", "isLocalDrivePath"],
  ["file-cases-mac.json", "isPlainFilePath"],
])
  for (const c of JSON.parse(fs.readFileSync(path.join(__dirname, f), "utf8")))
    eq(fn + " " + JSON.stringify(c.p), S[fn](c.p), c.ok);
eq("too long", [S.isLocalDrivePath("/" + "a".repeat(4095)), S.isLocalDrivePath("/" + "a".repeat(4096))], [true, false]);
const links = s => S.findPathLinks(s).map(x => x.text);
for (const [s, want] of [
  ["see /Users/me/work/notes.txt.", ["/Users/me/work/notes.txt"]],
  ["(see /tmp/a/b.csv)", ["/tmp/a/b.csv"]],
  ["at /Users/me/app/main.ts:42:7.", ["/Users/me/app/main.ts:42:7"]],
  ['"/Users/me/My Docs/a.txt" now', ["/Users/me/My Docs/a.txt"]],
  ["/Users/me/My\\ Docs/a.txt now", ["/Users/me/My\\ Docs/a.txt"]],
  ["~/x/readme.md ./run.sh ../shared/", ["~/x/readme.md", "./run.sh", "../shared/"]],
  ["file:///Users/me/a%20b.html", ["file:///Users/me/a%20b.html"]],
  ["type /clear or /mcp", []],
  ["and/or 1/2/3 // comment", []],
  ["https://example.com/a/b.js", []],
  ["edit src/app.ts:10", ["src/app.ts:10"]],
  ["notes.md", ["notes.md"]],
])
  eq("links in " + JSON.stringify(s), links(s), want);
const R = (s, cwd = "/Users/me/app", home = "/Users/me") => {
  const r = S.resolveLinkPath(s, cwd, home);
  return r && [r.path, r.line, r.col];
};
for (const [s, want] of [
  ["/Users/me/a.txt", ["/Users/me/a.txt", 0, 0]],
  ["/Users/me/a.ts:4:2", ["/Users/me/a.ts", 4, 2]],
  ["/x/P.cs(12,5)", ["/x/P.cs", 12, 5]],
  ["~/n.md", ["/Users/me/n.md", 0, 0]],
  ["~", ["/Users/me", 0, 0]],
  ["../shared/", ["/Users/me/shared", 0, 0]],
  ["./a/../b.md", ["/Users/me/app/b.md", 0, 0]],
  ["/", ["/", 0, 0]],
  ["/../../etc", ["/etc", 0, 0]],
  ["/Users/me/My\\ Docs/a.txt", ["/Users/me/My Docs/a.txt", 0, 0]],
  ["file:///Users/me/a%20b.html", ["/Users/me/a b.html", 0, 0]],
  ["//host/x", null],
  ["file://host/x", null],
  ["~bob/x", null],
  ["/net/h/x", null],
  ["/tmp/../net/h/x", null],
  ["/dev/ttys001", null],
  ["file:///Users/me/a%0Ab", null],
  ["file:////host/x", null],
  ["", null],
])
  eq("resolve " + JSON.stringify(s), R(s), want);
eq("no home, no folder", [R("~/x", "/a", ""), R("x.md", "", "/Users/me")], [null, null]);
eq("quoting for a shell", ["/a/b-c_1.txt", "/a b/it's (1) $x&`y`.png", "/Müller/日本 x"].map(Os.quote), [
  "/a/b-c_1.txt",
  "/a\\ b/it\\'s\\ \\(1\\)\\ \\$x\\&\\`y\\`.png",
  "/Müller/日本\\ x",
]);
eq(
  "preview address",
  [
    P.previewFromInput("/Users/me/a b.html"),
    P.previewCheck(P.previewFromInput("/Users/me/a b.html"), []).path,
    P.previewCheck("file:///dev/x.html", []).ok,
    P.previewCheck("file:///net/h/x.html", []).ok,
    P.previewCheck("file:////h/x.html", []).ok,
  ],
  ["file:///Users/me/a%20b.html", "/Users/me/a b.html", false, false, false],
);
eq(
  "launcher folder",
  [
    L.dirProblem("/Users/me/my work"),
    L.dirProblem("/x"),
    !!L.dirProblem("/a/../b"),
    !!L.dirProblem("~/x"),
    !!L.dirProblem("C:\\x"),
  ],
  ["", "", true, true, true],
);
eq("viewer header", V.titleFor ? typeof V.titleFor : "", "function");
// images and files printed in a terminal
{
  const re = vm.runInNewContext(declaration(coreRaw(), "IMG_RE") + "IMG_RE", { Os: { mac: true } }),
    f = s => [...s.matchAll(re)].map(x => x[2]);
  eq(
    "images in output",
    [f("saved /tmp/shot-1.png ok"), f("\x1b[34m/Users/me/a.jpg\x1b[0m"), f("https://x.io/a/b.png"), f("src/img/b.png")],
    [["/tmp/shot-1.png"], ["/Users/me/a.jpg"], [], []],
  );
}
{
  const re = m => vm.runInNewContext(declaration(W("feed.js"), "ABS") + "ABS", { Os: { mac: m } });
  const old =
    /(?:[A-Za-z]:[\\\/][^\s"'<>|*?`()\[\]{}]+|(?:\.{1,2}[\\\/])?(?:[\w.@~-]+[\\\/])+[\w.@-]+\.[A-Za-z0-9]{1,8}|(?<![\w.@-])[\w.@-]{1,120}\.(?:md|markdown|png|jpe?g|gif|webp|json|txt|pdf|csv|html|log))/g;
  eq("files in output, Windows: the rule is unchanged", [re(false).source, re(false).flags], [old.source, old.flags]);
  eq(
    "files in output, Mac",
    ["wrote /Users/me/a.md and src/b.ts", "~/x/c.json"].map(s => Array.from(s.match(re(true)))),
    [["/Users/me/a.md", "src/b.ts"], ["~/x/c.json"]],
  );
}
// Finder has no "Open with Chilli" switch, but the System page must stay: the agent switches and the watcher are on it
for (const [os, page] of [
  ["mac", "undefined"],
  ["", "function"],
]) {
  Os.set(os);
  const c = { Os, settingsSections: [["keys", "Shortcuts"]], settingsPages: {} };
  c.window = c;
  vm.runInNewContext(W("shellmenu.js"), c);
  eq(
    "System page " + (os || "windows"),
    [c.settingsSections.map(s => s[0]).join(), typeof c.settingsPages.system],
    ["system,keys", page],
  );
}
t("preview: a plain sentence only when the program says it has none", () =>
  assert.ok(
    /case"unavailable":\w+\.none=true/.test(read("web/preview.js")) &&
      read("web/preview.js").split(/\w\.none=(?!=)/).length === 2,
  ),
);
// Copy and Paste of the menu bar: the terminal only while it has the keyboard
const at = (tagName, more = {}) => ({ tagName, closest: () => null, ...more });
const where = (activeElement, selected = "") => ({ activeElement, getSelection: () => ({ toString: () => selected }) });
const inTerminal = at("TEXTAREA", { closest: s => (s === ".term" ? {} : null) });
for (const [name, doc, copy, paste] of [
  ["a terminal", where(inTerminal), false, false],
  ["a terminal, with text selected elsewhere", where(inTerminal, "x"), false, false],
  ["a text field", where(at("INPUT")), true, true],
  ["a message box", where(at("TEXTAREA")), true, true],
  ["an editable part", where(at("DIV", { isContentEditable: true })), true, true],
  ["selected text of the page", where(at("BODY"), "words"), true, false],
  ["nothing", where(at("BODY")), false, false],
])
  eq("menu bar: " + name, [Os.nativeEdit("copy", doc), Os.nativeEdit("paste", doc)], [copy, paste]);
Os.set("");
console.log(`${n - bad}/${n} passed`);
process.exit(bad ? 1 : 0);
