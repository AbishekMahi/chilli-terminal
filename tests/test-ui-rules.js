// UI rules that a machine can check (docs/UI-RULES.md). Reads the source only, needs no window: node tests/test-ui-rules.js
// 1. Every button that shows only an icon has a tooltip. 2. Icon names exist. 3. No fixed dark colours for popup shadows.
// 4. Other companies' names are not used as feature names. 5. Old names stay gone. 6. Only "Needs you" asks. 7. No replaced code. tests/test-interface-ui.js checks the same on the running page.
"use strict";
const fs = require("fs"),
  path = require("path"),
  source = require("./source.js"),
  { CORE, strings } = source,
  W = path.join(source.ROOT, "web");
let ok = 0,
  bad = 0;
const t = (n, c, d) => {
  if (c) ok++;
  else {
    bad++;
    console.log("FAIL " + n + (d ? ": " + d : ""));
  }
};
const read = f => source.read("web/" + f);
const words = s => /[A-Za-z]{2,}/.test(s);
// page: <button ...>content</button>
function pageButtons(html) {
  const out = [];
  for (const m of html.matchAll(/<button\b([^>]*)>([\s\S]*?)<\/button>/g))
    if (!words(m[2].replace(/<[^>]*>/g, "")) && !/\b(title|aria-label)="[^"]+"/.test(m[1]))
      out.push(m[0].slice(0, 120));
  return out;
}
// scripts: x=document.createElement("button") / el("button","cls","text") / mk("button",...). The text is the third argument or
// x.textContent = "..."; when that is no word (or missing) x.title, setAttribute("aria-label") or data-tip must follow nearby.
function scriptButtons(src) {
  const out = [];
  for (const m of src.matchAll(
    /(?:(\w+)\s*=\s*)?(?:document\.createElement|el|mk)\("button"(?:,((?:"[^"]*"|[^,()"]|\([^()]*\))*))?(?:,((?:"(?:[^"\\]|\\.)*"|[^()"]|\((?:[^()]|\([^()]*\))*\))*))?\)/g,
  )) {
    const name = m[1],
      after = src.slice(m.index, m.index + 900),
      text = m[3];
    if (text !== undefined && (!/^\s*"/.test(text) || words(text))) continue; // words, or worked out at run time
    if (!name) {
      out.push(m[0]);
      continue;
    }
    const set = after.match(new RegExp("\\b" + name + "\\.(?:textContent|append|appendChild)\\s*(?:=\\s*|\\()([^;]*)"));
    if (text === undefined && set && !/^svg|^"[^A-Za-z]*"/.test(set[1]) && !/innerHTML/.test(set[1])) continue;
    if (new RegExp("\\b" + name + "\\.title\\s*=|\\b" + name + '\\.setAttribute\\("aria-label"').test(after)) continue;
    out.push(after.slice(0, 110));
  }
  return out;
}
// the check itself must catch a bad button
t(
  "self-test: a bare icon button in the page is found",
  pageButtons('<button class="ib" data-i="bell"></button>').length === 1,
);
t(
  "self-test: with a title it passes",
  !pageButtons('<button class="ib" title="Notifications" data-i="bell"></button>').length,
);
t(
  "self-test: a bare icon button in a script is found",
  scriptButtons('const b=el("button","ib");b.innerHTML=svg("x");box.append(b);').length === 1 &&
    scriptButtons('const b=mk("button","ib","×");box.append(b)').length === 1,
);
t(
  "self-test: words or a title pass",
  !scriptButtons('const b=el("button","pill","Save");const c=el("button","ib");c.title="Close";').length,
);
const files = fs.readdirSync(W).filter(f => f.endsWith(".js"));
const pb = pageButtons(read("index.html"));
t("index.html: every icon-only button has a tooltip", !pb.length, pb.join(" | "));
for (const f of files) {
  const r = scriptButtons(read(f));
  t(f + ": every icon-only button has a tooltip", !r.length, "\n    " + r.join("\n    "));
}
// icons
const app = source.core(),
  names = new Set(Object.keys(source.value(source.coreRaw(), "P")));
for (const f of files) for (const m of read(f).matchAll(/\bP\.(\w+)=["'`]<(?:path|circle|rect)/g)) names.add(m[1]); // icons a feature adds to the set itself
for (const f of files)
  for (const block of read(f).matchAll(/Object\.assign\(P,\s*\{([\s\S]*?)\}\)/g))
    for (const m of block[1].matchAll(/(?:^|,)\s*(\w+):\s*['"`]</g)) names.add(m[1]);
t("icon set found", names.size > 15, names.size);
for (const f of ["index.html", ...files]) {
  const s = read(f),
    used = [...s.matchAll(/\bsvg\("(\w+)"\)|data-i="(\w+)"/g)].map(m => m[1] || m[2]).filter(n => !names.has(n));
  t(f + ": icons exist in the set", !used.length, used.join(", "));
}
// shadows follow the theme
for (const f of ["chilli.css", "help.css", "page-extras.css", "needsyou-panel.css", "preview.css"]) {
  const r = [...read(f).matchAll(/box-shadow:[^;}]*\s#000[a-f0-9]?[^;}]*/g)].map(m => m[0]);
  t(f + ": popup shadows use --shade", !r.length, r.join(" | "));
}
// names
const all = files.map(f => [f, read(f)]);
for (const [f, s] of all) {
  const r = strings(s).filter(x => /^(?:Let Claude |Claude (?:activity|access|control))/i.test(x));
  t(f + ": no company name in a feature name", !r.length, r.join(" | "));
}
// old names of things that have one name now (docs/UI-RULES.md 2). `.was="..."` keeps an old name findable in the palette; the version history keeps its words
const OLD =
  /Desktop alerts|Test alert|(?:to|add to) (?:the )?chat\b|Isolated profile|hard-deny|Dev: 3 tabs|report-only \(|safe-auto:|watcher\(s\)|external resources|as a new tab|Claude tabs?\b(?! )/;
for (const [f, s] of [
  ...all.filter(x => x[0] !== "watcher-brief.js" /* words for the agent */),
  ["index.html", read("index.html")],
]) {
  const now = (f === "help-data.js" ? s.slice(0, s.indexOf("KEY_LABELS")) : s).replace(/\.was="[^"]*"/g, ""),
    texts = f === "index.html" ? [...now.matchAll(/"[^"\n]*"/g)].map(m => m[0]) : strings(now),
    r = texts.filter(x => OLD.test(x));
  t(f + ": no old names", !r.length, r.map(x => x.slice(0, 120)).join(" | "));
}
// one place asks: questions are no bell entries, a waiting task queue is in "Needs you", the watcher panel has no second list
t("bell: questions are left to Needs you", /if\(\w+!=="ask"\|\|!window\.NeedsYou\)\{/.test(app));
t(
  "task queue: a queue that waits is put in Needs you",
  source.declaration(read("queue.js"), "tell").includes("NeedsYou.put("),
);
t(
  "watcher panel: no list of questions of its own",
  !/x\.needs\)for|of x\.needs\)|Clear this list/.test(read("watcher-ui.js")),
);
// a function of the core files that another file replaces without calling the first version is dead code
{
  const coreText = source.coreRaw();
  const dead = [];
  for (const [f, s] of all)
    if (!CORE.includes(f))
      for (const m of s.matchAll(/window\.(\w+)=(?:async )?function/g))
        if (
          new RegExp("^(?:async )?function " + m[1] + "\\(", "m").test(coreText) &&
          !new RegExp("=\\s*window\\." + m[1] + "\\b(?!\\s*=)").test(s)
        )
          dead.push(f + " " + m[1]);
  t("core: no function that another file replaces completely", !dead.length, dead.join(", "));
}
console.log(`${ok} passed, ${bad} failed`);
process.exit(bad ? 1 : 0);
