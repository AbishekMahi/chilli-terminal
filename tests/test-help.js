// The help data, and a check that it matches the program.   node tests/test-help.js
// The drift guard reads the real sources (web/*.js, app/Program.cs, app/*.cs, CHANGELOG.md, docs/FEATURES.md) and fails
// when a palette item, shortcut, settings page/row, config key or window action exists without an entry in
// web/help-data.js. Adding a feature = adding an entry there (then: node scripts/gen-features.js).
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm");
const ROOT = path.join(__dirname, ".."),
  WEB = path.join(ROOT, "web");
const H = require(path.join(WEB, "help-data.js"));
const source = require("./source.js");
const { raw: read, value } = source;
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log(
    (c ? "PASS " : "FAIL ") +
      n +
      (!c && x !== undefined ? "\n     " + (typeof x === "string" ? x : JSON.stringify(x)) : ""),
  );
};
const missing = (name, list) => ok(name, list.length === 0, "missing: " + list.join(" | "));

// all web scripts that are app code (not vendored libs, not the help files themselves)
const SRC = fs
  .readdirSync(WEB)
  .filter(f => f.endsWith(".js") && !/^help/.test(f))
  .map(f => ({ f, s: source.read("web/" + f) }));
const src = f => SRC.find(x => x.f === f).s;
const CORE_SRC = source.core();
const E = H.ENTRIES;

/* Schema */
const cats = new Set(H.CATEGORIES.map(c => c[0]));
const ids = E.map(e => e.id);
ok(
  "entry ids unique",
  new Set(ids).size === ids.length,
  ids.filter((x, i) => ids.indexOf(x) !== i),
);
ok(
  "entry ids are [a-z0-9-]",
  ids.every(i => /^[a-z0-9-]+$/.test(i)),
);
const bad = [];
for (const e of E) {
  if (!cats.has(e.cat)) bad.push(e.id + ": category " + e.cat);
  if (typeof e.name !== "string" || !e.name.trim() || e.name.length > 70) bad.push(e.id + ": name");
  if (typeof e.what !== "string" || e.what.length < 20 || e.what.length > 260) bad.push(e.id + ": what (20-260 chars)");
  if (!Array.isArray(e.how) || !e.how.length || e.how.some(h => typeof h !== "string" || !h.trim()))
    bad.push(e.id + ": how steps");
  for (const k of ["keys", "fixed", "config", "palette", "actions", "settings"])
    if (e[k] !== undefined && !Array.isArray(e[k])) bad.push(e.id + ": " + k + " not an array");
  for (const s of e.settings || []) if (!Array.isArray(s) || s.length !== 2) bad.push(e.id + ": settings item");
  const extra = Object.keys(e).filter(
    k =>
      ![
        "id",
        "cat",
        "name",
        "what",
        "how",
        "where",
        "keys",
        "fixed",
        "config",
        "settings",
        "palette",
        "actions",
        "tryIt",
        "hidden",
      ].includes(k),
  );
  if (extra.length) bad.push(e.id + ": unknown fields " + extra);
}
missing("every entry has a valid schema", bad);
for (const c of H.CATEGORIES)
  ok(
    "category has entries: " + c[1],
    E.some(e => e.cat === c[0]),
  );
ok(
  "11 categories in the asked order",
  H.CATEGORIES.map(c => c[1]).join("|") ===
    "Sessions|Claude|Files & editor|Splits|Tab strip & layout|Search & palette|Terminal|Safety & privacy|Settings|Shortcuts|Troubleshooting & rollback",
);

/* Try it: allow-list only (never destructive, never starts a session) */
const tryBad = [];
for (const e of E) {
  const t = e.tryIt;
  if (!t) continue;
  if (t.k === "palette") {
    if (typeof t.q !== "string" || !t.q) tryBad.push(e.id + ": palette q");
  } else if (t.k === "settings") {
    if (typeof t.sec !== "string" || typeof t.row !== "string") tryBad.push(e.id + ": settings");
  } else if (t.k === "open") {
    if (!H.TRY_TARGETS.includes(t.target)) tryBad.push(e.id + ": open target " + t.target);
  } else if (t.k === "help") {
    if (!H.byId(t.id)) tryBad.push(e.id + ": help id " + t.id);
  } else tryBad.push(e.id + ": kind " + t.k);
  const extra = Object.keys(t).filter(k => !["k", "q", "sec", "row", "target", "id"].includes(k));
  if (extra.length) tryBad.push(e.id + ": tryIt fields " + extra);
}
missing("Try it uses only the allow-listed kinds", tryBad);
const TRY_FORBIDDEN = /newTab|newClaudeTab|closeTab|quitAll|closeAllTabs|memFree|split|launcher|send|compact/i;
ok(
  "Try it targets never name a destructive / session-starting action",
  !E.some(e => e.tryIt && e.tryIt.k === "open" && TRY_FORBIDDEN.test(e.tryIt.target)),
);
// a palette prefill is one Enter away from running: never prefill anything that ends, closes or removes
missing(
  "Try it never pre-types a quit / close / end / delete / free command",
  E.filter(
    e => e.tryIt && e.tryIt.k === "palette" && /quit|close|\bend\b|delete|remove|free memory|clear/i.test(e.tryIt.q),
  ).map(e => e.id),
);
ok(
  "view ids (shortcuts, whatsnew, about) are not category ids",
  !H.CATEGORIES.some(c => ["shortcuts", "whatsnew", "about", "all"].includes(c[0])),
);
// help.js only performs Try it through that allow-list (no run() of arbitrary actions, no newTab)
const HJS = source.read("web/help.js");
ok(
  "help.js never calls newTab / closeTab / send / runLauncher / memtrim",
  !/\bnewTab\(|\bcloseTab\(|\bsend\(|runLauncher|memtrim|quitAll|closeAllTabs/.test(HJS),
);
ok(
  "help.js renders without innerHTML / outerHTML / insertAdjacentHTML",
  !/innerHTML|outerHTML|insertAdjacentHTML|document\.write/.test(HJS),
);
const BOOT = source.read("web/help-boot.js");
ok(
  "help-boot.js renders without innerHTML except the static svg() icon",
  !/innerHTML\s*=\s*(?!svg\()/.test(BOOT) && !/outerHTML|insertAdjacentHTML/.test(BOOT),
);

/* Drift guard: shortcuts */
// the key maps come from the page's own constants, not from a copy here
const DEF = value(CORE_SRC, "DEFAULTS");
const PK = value(src("panes-boot.js"), "PK");
const AK = { ...value(src("activity-boot.js"), "AK"), ...value(src("notes-boot.js"), "NK") };
const HK = value(BOOT, "HK");
// any other *-boot.js (or other script) that adds keys the same way: "const XK={...};for(const k in XK)"
const otherKeyMaps = {};
for (const { f, s } of SRC) {
  const re = /const (\w+)=(\{[^;]*?\});\s*for\(const k in \1\)\{if\(!\(k in DEFAULTS\.keys\)\)/g;
  let m;
  while ((m = re.exec(s))) Object.assign(otherKeyMaps, vm.runInNewContext("(" + m[2] + ")"));
}
const ALLKEYS = { ...DEF.keys, ...PK, ...AK, ...otherKeyMaps, ...HK };
const documentedKeys = new Set(E.flatMap(e => e.keys || []));
missing(
  "every shortcut (keymap action) has a help entry",
  Object.keys(ALLKEYS).filter(a => !documentedKeys.has(a)),
);
missing(
  "every shortcut has a friendly label for the cheat sheet",
  Object.keys(ALLKEYS).filter(a => !H.KEY_LABELS[a]),
);
missing(
  "no help entry names a keymap action that does not exist",
  [...documentedKeys].filter(a => !(a in ALLKEYS)),
);
const PROG = read("app/Program.cs");
const DCFG = JSON.parse(/public const string Text = """\s*([\s\S]*?)\s*""";/.exec(PROG)[1]);
missing(
  "every key in the default config.json is a known action",
  Object.keys(DCFG.keys).filter(a => !(a in ALLKEYS)),
);
// no two actions share a default key
const seen = {};
const dup = [];
for (const [a, k] of Object.entries(ALLKEYS)) {
  const kk = String(k).toLowerCase();
  if (seen[kk]) dup.push(kk + ": " + seen[kk] + " + " + a);
  seen[kk] = a;
}
missing("no default shortcut is used twice", dup);
ok("help key defaults to F1", HK.help === "f1");
// fixed keys handled in keyHandler (c==="...") must be documented in some entry's fixed list
const fixedIn = new Set();
for (const m of source.declaration(CORE_SRC, "keyHandler").matchAll(/\b\w+==="([^"]+\+[^"]+)"/g)) fixedIn.add(m[1]);
ok(
  "keyHandler fixed keys parsed (sanity)",
  ["shift+enter", "ctrl+c", "ctrl+v", "ctrl+b"].every(k => fixedIn.has(k)),
  [...fixedIn],
);
const fixedDoc = E.flatMap(e => e.fixed || [])
  .join(" | ")
  .toLowerCase();
missing(
  "every fixed terminal key in keyHandler is documented",
  [...fixedIn].filter(c => !fixedDoc.includes(c.replace(/\+(\w)$/, (x, y) => "+" + y))),
);
const edKeys = new Set();
{
  const re = /k==="(\w+)"/g;
  let m;
  while ((m = re.exec(src("editor.js")))) edKeys.add(m[1]);
}
const edDoc = (H.byId("editor").fixed || []).join(" ").toLowerCase();
missing(
  "every built-in editor key is documented",
  [...edKeys].filter(k => !edDoc.includes(k === "escape" ? "esc" : k)),
);

/* Drift guard: palette */
// static labels: first argument of A("...") / A(cond?"x":"y") and label:"..." in every web script
// first argument of a call / value of a property: balanced brackets, string-aware
function firstArg(s, i) {
  let d = 0,
    q = null,
    j = i;
  for (; j < s.length; j++) {
    const c = s[j];
    if (q) {
      if (c === "\\") j++;
      else if (c === q) q = null;
      continue;
    }
    if (c === '"' || c === "'" || c === "`") q = c;
    else if ("([{".includes(c)) d++;
    else if (")]}".includes(c)) {
      if (!d) break;
      d--;
    } else if (c === "," && !d) break;
  }
  return s.slice(i, j).trim();
}
function addLabel(out, arg, f) {
  const lits = (arg.match(/"((?:[^"\\]|\\.)*)"/g) || []).map(x => JSON.parse(x));
  if (/^[^"]*\?\s*"/.test(arg) && lits.length === 2)
    lits.forEach(l => out.set(l, f)); // cond ? "a" : "b"
  else if (/^"(?:[^"\\]|\\.)*"\s*\+/.test(arg))
    out.set(lits[0] + "*", f); // "Prefix "+name
  else if (/^"(?:[^"\\]|\\.)*"$/.test(arg))
    out.set(lits[0], f); // "Exact"
  else out.set("@dynamic:" + arg.replace(/\s+/g, ""), f);
}
function paletteLabels() {
  const out = new Map(); // label -> file
  for (const { f, s } of SRC) {
    for (const m of s.matchAll(/\bA\(/g)) addLabel(out, firstArg(s, m.index + 2), f); // items(): A(label,hint,fn)
    for (const m of s.matchAll(/\{label:/g)) {
      const v = firstArg(s, m.index + 7),
        rest = s.slice(m.index + 7 + v.length, m.index + 7 + v.length + 7);
      if (/^\s*,\s*hint:/.test(rest)) addLabel(out, v, f);
    } // {label, hint, fn} palette items
  }
  return out;
}
const PAL = paletteLabels();
const docPal = new Set(E.flatMap(e => e.palette || []));
// labels built from data at run time: the expression must be one of these; [documenting entry, labels it produces]
const DYNAMIC = {
  'tabTitle(t)+"—"+short(t.cwd)': ["switch-sessions", ["<session title> — <folder>"]],
  'defaultAppLabel(p).replace("Openwith","Openthisfilewith")': ["file-menu", ["Open this file with default app"]],
  "cut(p)[1]": ["quick-open", ["<recent file>"]],
  "it.p": ["palette", ["<matching file>"]],
};
const dynLabels = new Set(Object.values(DYNAMIC).flatMap(d => d[1]));
const palMiss = [];
for (const [l, f] of PAL) {
  if (l.startsWith("@dynamic:")) {
    const ex = l.slice(9);
    const d = Object.keys(DYNAMIC).find(k => k.replace(/\s+/g, "") === ex);
    if (!d || !(H.byId(DYNAMIC[d][0]).palette || []).some(p => DYNAMIC[d][1].includes(p)))
      palMiss.push(l + " (" + f + ")");
    continue;
  }
  if (!docPal.has(l)) palMiss.push(l + " (" + f + ")");
}
missing("every palette item has a help entry", palMiss);
ok(
  "palette scan found the known items (parser sanity)",
  PAL.has("Tab strip: bottom") &&
    PAL.has("Activity") &&
    PAL.has("Equalize panes") &&
    PAL.has("Restore all panes") &&
    PAL.has("Zoom this pane") &&
    PAL.has("Theme: *") &&
    PAL.has("Help: features") === false &&
    PAL.size > 40,
  PAL.size,
);
missing(
  "no help entry lists a palette label that is not in the code",
  [...docPal].filter(l => !PAL.has(l) && !dynLabels.has(l) && !/^Help: /.test(l)),
);
ok(
  "help palette entries exist in help-boot.js",
  ["Help: features", "Help: shortcuts", "Help: what's new", "Help: tour"].every(l => BOOT.includes(JSON.stringify(l))),
);

/* Drift guard: settings pages and rows */
const SET = src("settings.js");
const sections = [...SET.matchAll(/\["(\w+)","[^"]+"\]/g)]
  .filter(m => /SECTIONS=/.test(SET.slice(Math.max(0, m.index - 400), m.index + 1)))
  .map(m => m[1]);
for (const { s } of SRC)
  for (const m of s.matchAll(/settingsSections\.splice\([^;]{0,200}?,\s*0,\s*\["(\w+)"/g)) sections.push(m[1]); // Also splice(Math.max(0,...),0,[...]) (pages)
for (const m of BOOT.matchAll(/settingsSections\.splice\([^,]+,\s*0,\s*\["(\w+)"/g)) sections.push(m[1]);
const docSec = new Set(E.flatMap(e => (e.settings || []).map(s => s[0])));
missing(
  "every settings page has a help entry",
  [...new Set(sections)].filter(s => !docSec.has(s)),
);
ok(
  "settings sections parsed (sanity)",
  [
    "appearance",
    "terminal",
    "layout",
    "notify",
    "keys",
    "about",
    "launch",
    "system",
    "help",
    "workspaces",
    "remote",
  ].every(s => sections.includes(s)),
  sections,
);
const rows = new Set();
for (const { s } of SRC) for (const m of s.matchAll(/\brow\("([^"]+)"/g)) rows.add(m[1]);
const docRows = new Set(E.flatMap(e => (e.settings || []).map(s => s[1]).filter(Boolean)));
missing(
  "every settings row has a help entry",
  [...rows].filter(r => !docRows.has(r)),
);
missing(
  "no help entry points at a settings row that does not exist",
  [...docRows].filter(r => !rows.has(r)),
);
for (const e of E)
  if (e.tryIt && e.tryIt.k === "settings") {
    if (!sections.includes(e.tryIt.sec)) ok("Try it section exists: " + e.id, false, e.tryIt.sec);
    if (e.tryIt.row && !rows.has(e.tryIt.row)) ok("Try it row exists: " + e.id, false, e.tryIt.row);
  }

/* Drift guard: config keys */
const docCfg = E.flatMap(e => e.config || []);
const covered = p => docCfg.some(d => d === p || d.startsWith(p + ".") || p.startsWith(d + "."));
const paths = new Set();
const walk = (o, pre) => {
  for (const k of Object.keys(o)) {
    const p = pre ? pre + "." + k : k;
    if (
      o[k] &&
      typeof o[k] === "object" &&
      !Array.isArray(o[k]) &&
      !["keys", "themes"].includes(k) &&
      Object.keys(o[k]).length
    )
      walk(o[k], p);
    else paths.add(p);
  }
};
walk(DEF, "");
walk(DCFG, "");
for (const cs of fs.readdirSync(path.join(ROOT, "app")).filter(f => f.endsWith(".cs")))
  for (const m of read("app/" + cs).matchAll(/\b(?:CfgStr|CfgBool|CfgInt|Dig)\("([\w.]+)"/g)) paths.add(m[1]);
for (const { s } of SRC)
  for (const m of s.matchAll(/\bCFG\.([a-zA-Z_]\w*(?:\.[a-zA-Z_]\w*)*)/g)) {
    let p = m[1].replace(/\.(length|includes|find|some|filter|map)$/, "");
    if (/^keys(\.|$)/.test(p)) p = "keys";
    if (/^themes(\.|$)/.test(p)) p = "themes";
    paths.add(p);
  }
for (const { s } of SRC) for (const m of s.matchAll(/\bsetPref(?:Ext)?\("([\w.]+)"/g)) paths.add(m[1]);
for (const m of (BOOT + HJS).matchAll(/\bsetPrefExt\("([\w.]+)"/g)) paths.add(m[1]);
for (const m of src("activity.js").matchAll(/c\.(previewLines|pollMs)/g)) paths.add("activity." + m[1]);
for (const m of CORE_SRC.matchAll(/CFG\.notify\.(\w+)/g)) paths.add("notify." + m[1]);
missing(
  "every config key / page preference has a help entry",
  [...paths].filter(p => p && !covered(p) && !(p in H.NOT_FEATURES.config)),
);
ok(
  "config scan found the known keys (parser sanity)",
  [
    "engine.renderer",
    "shell",
    "startDir",
    "idleScrollbackTrim",
    "activity.pollMs",
    "tabs.position",
    "ui.inlineImages",
    "engine.devtools",
    "help.tourDone",
  ].every(p => paths.has(p)),
  [...paths].join(","),
);

/* Drift guard: window actions (run(), usable as Chilli.exe --action NAME) */
const RUN = source.declaration(CORE_SRC, "run");
const acts = new Set();
for (const m of RUN.matchAll(/case"(\w+)"/g)) acts.add(m[1]);
for (const m of RUN.matchAll(/a==="([\w-]+)"/g)) acts.add(m[1]);
for (const m of RUN.matchAll(/a\.startsWith\("([\w-]+:)"\)/g)) acts.add(m[1]);
for (const { s } of SRC) for (const m of s.matchAll(/window\.run=function\(a\)\{if\(a==="([\w-]+)"/g)) acts.add(m[1]);
for (const m of BOOT.matchAll(/(?<!typeof )\ba==="([\w-]+)"|a\.startsWith\("([\w-]+:)"\)/g)) acts.add(m[1] || m[2]);
const docActs = new Set([...E.flatMap(e => e.actions || []), ...Object.keys(ALLKEYS)]);
missing(
  "every window action is documented (or a named test hook)",
  [...acts].filter(a => !docActs.has(a) && !(a in H.NOT_FEATURES.actions)),
);
ok(
  "action scan sanity",
  ["quitAll", "bell", "memFree", "settings:", "theme:", "help", "help:"].every(a => acts.has(a)),
  [...acts].join(","),
);
// command line flags of Program.cs
const flags = [...(PROG + read("app/LaunchArgs.cs")).matchAll(/a == "(--[a-z-]+)"/g)].map(m => m[1]); // The loop moved to app/LaunchArgs.cs
ok(
  "command line flags parsed (sanity)",
  ["--claude", "--cwd", "--prompt", "--name", "--action", "--split"].every(f => flags.includes(f)),
  flags,
);
const cl = H.byId("command-line"),
  clText = cl.how.join(" ") + " " + cl.what;
missing(
  "every user CLI flag is in the Command line entry",
  flags.filter(f => !["--shot"].includes(f) && !clText.includes(f)),
);

/* what's new = CHANGELOG */
const CL = read("CHANGELOG.md"),
  top = /^## (\d+\.\d+\.\d+)/m.exec(CL)[1];
ok(
  "help version = top CHANGELOG version (" + top + ")",
  H.VERSION === top && H.WHATS_NEW.find(w => w.v !== "Unreleased").v === top,
  H.VERSION,
);
const clVersions = new Set([...CL.matchAll(/^## (\d+\.\d+\.\d+)/gm)].map(m => m[1]));
missing(
  "every What's new version is a CHANGELOG heading (or Unreleased)",
  H.WHATS_NEW.filter(w => w.v !== "Unreleased" && !clVersions.has(w.v)).map(w => w.v),
);
ok(
  "What's new has an Unreleased block exactly when CHANGELOG has one",
  H.WHATS_NEW.some(w => w.v === "Unreleased") === /^## Unreleased/m.test(CL),
);
ok(
  "tour has at most 7 steps, each pointing at an entry and known to tour.js",
  H.TOUR.length <= 7 &&
    H.TOUR.every(c => new RegExp("[{,]" + c.id + ":\\{").test(source.read("web/tour.js"))) &&
    H.TOUR.every(c => c.t && c.x && H.byId(c.go)),
);

/* Search */
const names = q => H.search(E, q).map(e => e.id);
ok("search: empty query returns everything in order", names("").join() === ids.join());
ok("search: 'split' ranks the split entries first", names("split")[0] === "splits", names("split").slice(0, 3));
ok("search: 'tab strip' finds tab-strip first", names("tab strip")[0] === "tab-strip", names("tab strip").slice(0, 3));
ok("search: all words must match", names("activity zzzqqq").length === 0);
ok("search: config keys are searchable", names("smoothScrollMs")[0] === "smooth-scroll");
ok("search: case-insensitive", names("CLAUDE ACTIVITY")[0] === "activity");
ok(
  "search: key text from the live map is searchable",
  H.search(E, "ctrl+shift+a", e => (e.keys || []).map(a => ALLKEYS[a]).join(" "))[0].id === "activity",
);
ok(
  "ranges: merged and ordered",
  JSON.stringify(H.ranges("Split right and split down", "split")) === "[[0,5],[16,21]]" &&
    JSON.stringify(H.ranges("abcabc", "abc bca")) === "[[0,6]]",
);
ok(
  "prettyKey",
  H.prettyKey("ctrl+shift+arrowleft") === "Ctrl+Shift+Left" &&
    H.prettyKey("f1") === "F1" &&
    H.prettyKey("ctrl+\\") === "Ctrl+\\" &&
    H.prettyKey("") === "not set",
);
const kr = H.keyRows({ ...ALLKEYS, help: "ctrl+shift+p" }, ALLKEYS);
const hr = kr.find(r => r.action === "help");
ok(
  "keyRows: an override shows as changed and the clash is named",
  hr.changed && hr.clash.includes("palette") && kr.find(r => r.action === "palette").clash.includes("help"),
);

/* Docs are generated from the data */
const gen = require(path.join(ROOT, "scripts", "gen-features.js"));
const want = gen.render(H);
let have = "";
try {
  have = read("docs/FEATURES.md");
} catch (e) {}
ok(
  "docs/FEATURES.md is up to date (run: node scripts/gen-features.js)",
  have.replace(/\r\n/g, "\n") === want.replace(/\r\n/g, "\n"),
);
for (const [f, mac] of gen.GUIDES) {
  let g = "";
  try {
    g = read(f).replace(/\r\n/g, "\n");
  } catch (e) {}
  const w = gen.guide(H, mac);
  ok(f + " is up to date (run: node scripts/gen-features.js)", g === w);
  ok(
    f + ": the newest changes and every command are in it",
    /\n=== whats-new \|/.test(w) && w.includes("chilli-cli ui split ID") && w.includes("chilli-cli capture"),
  );
  ok(
    f + ": every feature is in it",
    E.every(e => w.includes("\n=== " + e.id + " | ")),
  );
  ok(
    f + (mac ? ": no Windows keys or paths left" : ": Windows keys"),
    mac ? !/Ctrl\+Shift\+[A-Z]\b/.test(w) : /Ctrl\+Shift\+J/.test(w),
    mac && (w.match(/.{30}Ctrl\+Shift\+[A-Z]\b.{10}/g) || []).slice(0, 5),
  );
}

/* Lazy load wiring */
const IDX = read("web/index.html");
ok(
  "index.html loads only help-boot.js eagerly",
  /<script src="help-boot\.js"><\/script>/.test(IDX) &&
    !/src="help-data\.js"|src="help\.js"|href="help\.css"/.test(IDX),
);
ok(
  "help-boot.js loads data, panel and css on demand",
  /loadScript\("help-data\.js"\)/.test(BOOT) && /loadScript\("help\.js"\)/.test(BOOT) && /help\.css/.test(BOOT),
);

console.log(
  `\n${pass} passed, ${fail} failed (${E.length} help entries, ${Object.keys(ALLKEYS).length} shortcuts, ${PAL.size} palette labels, ${rows.size} settings rows, ${paths.size} config paths, ${acts.size} actions)`,
);
process.exit(fail ? 1 : 0);
