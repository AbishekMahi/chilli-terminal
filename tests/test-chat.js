// The chat with the built-in model: texts and rules (web/chat-core.js), and what web/chat.js must never do with foreign text.
//   node tests/test-chat.js
"use strict";
const fs = require("fs");
const path = require("path");
const C = require("../web/chat-core.js");
const M = require("../web/models-core.js");
const { read } = (() => {
  const root = path.join(__dirname, "..");
  return { read: f => fs.readFileSync(path.join(root, f), "utf8") };
})();
let bad = 0;
const ok = (name, pass, got) => {
  if (!pass) bad++;
  console.log((pass ? "ok   " : "FAIL ") + name + (pass ? "" : "  " + JSON.stringify(got)));
};

/* ---------- problems ---------- */
const host = (read("app/ChatHost.cs") + read("app/ChatStore.cs")).replace(/(?:Str|IsTrue)\(r, "\w+"\)/g, "");
const codes = new Set([...host.matchAll(/(?:problem = |return |, )"([a-z]+)"(?=[;)])/g)].map(m => m[1]));
for (const code of codes)
  ok(
    "a sentence for " + code,
    Object.hasOwn(C.PROBLEMS, code) || M.PROBLEM_CODES.includes(code),
    C.problemText(code, M.problemText),
  );
ok("the codes were found", codes.size >= 7, [...codes]);
ok("codes of the engine use its texts", C.problemText("memory", M.problemText) === M.problemText("memory"));
ok("a strange code is no text of an object", C.problemText("constructor") === "Try again.");

/* ---------- context sizes ---------- */
const model = {
  auto: 65536,
  sizes: [
    { tokens: 8192, bytes: 6 * 2 ** 30, fits: true },
    { tokens: 65536, bytes: 8.5 * 2 ** 30, fits: true },
    { tokens: 131072, bytes: 0, fits: false },
  ],
};
const sizes = C.sizeOptions(model, 0);
ok("automatic says its size", sizes[0].text === "Automatic (64k)" && sizes[0].value === 0, sizes[0]);
ok("a size with its memory", !sizes[1].off && sizes[1].text === "8k, 6.0 GB", sizes[1]);
ok("a size that fits", !sizes[2].off && sizes[2].text === "64k, 8.5 GB", sizes[2]);
ok("a size that does not fit", sizes[3].off && /too big/.test(sizes[3].text), sizes[3]);
ok(
  "the chosen size is always in the list",
  C.sizeOptions(null, 16384).some(x => x.value === 16384),
);

/* ---------- numbers ---------- */
const f = { least: 0, most: 1, step: 0.05 };
ok("empty means the model's own", C.number(" ", f) === null);
ok("a comma is fine", C.number("0,5", f) === 0.5);
ok("zero is a number", C.number("0", f) === 0);
for (const t of ["2", "-1", "x", "1e99", "NaN"]) ok("not usable: " + t, C.number(t, f) === undefined, C.number(t, f));

/* ---------- presets and stop words ---------- */
ok(
  "the same settings, whatever the order",
  C.sameSettings({ topK: 1, minP: null, context: 5 }, { json: false, topK: 1 }),
);
ok("zero is a setting of its own", !C.sameSettings({ temperature: 0 }, {}));
ok("as the model likes is not a setting", C.sameSettings({ thinking: "auto", longest: 0 }, {}));
ok("stop words", C.stops("a\n\na\nb").join() === "a,b" && C.stops("x\n".repeat(3) + "y".repeat(101)).join() === "x");
for (const [name, value] of [
  ["MaxFiles", C.MAX_FILES],
  ["MaxFileText", C.MAX_FILE_TEXT],
  ["MaxPresets", C.MAX_PRESETS],
])
  ok("the page and the program agree on " + name, read("app/ChatCore.cs").includes(name + " = " + value));

/* ---------- other texts ---------- */
ok("speed and use", C.facts({ speed: 41.26, used: 500 }, 1000) === "41 tokens a second, 50% of the context used");
ok("nothing known", C.facts({}, 0) === "");
ok(
  "a finished answer has no note",
  C.endText("stop") === "" && C.endText("cut") !== "" && C.endText("toString") === "",
);
const now = new Date(2026, 5, 15, 12).getTime(),
  day = 86400000;
ok(
  "groups",
  [now, now - 12.5 * 3600000, now - 3 * day, now - 30 * day].map(t => C.groupOf(t, now)).join() ===
    "Today,Yesterday,Last 7 days,Older",
);
ok("waiting", C.waitText(-1) === "Loading the model…" && /40%/.test(C.waitText(40)) && C.waitText(100) === "Thinking…");
ok(
  "the page and the program agree on the longest message",
  read("app/ChatCore.cs").includes("MaxMessage = " + C.MAX_MESSAGE),
);

/* ---------- web/chat.js ---------- */
const ui = read("web/chat.js");
const body = name =>
  ui.slice(ui.indexOf("function " + name + "("), ui.indexOf("\n  }\n", ui.indexOf("function " + name + "(")));
const html = [...ui.matchAll(/\.innerHTML = ([^;\n]+)/g)].map(m => m[1]);
ok(
  "only icons, cleaned Markdown and the highlighter write HTML",
  html.length === 3 && html.every(h => /^(svg\(icon\)|DOMPurify\.sanitize\(|hljs\.highlight\()/.test(h)),
  html,
);
const tags = eval("(" + /const TAGS = \(([\s\S]*?)\)\.split/.exec(ui)[1] + ")").split(" ");
for (const tag of ["img", "style", "form", "svg", "iframe", "button", "label", "input", "details"])
  ok("the model cannot show <" + tag + ">", tags.length > 20 && !tags.includes(tag));
ok(
  "no attribute that reaches another element",
  /ATTRIBUTES = \["href", "class", "start", "align"\]/.test(ui) && /ALLOW_DATA_ATTR: false/.test(ui),
);
ok(
  "nothing dropped here reaches the session below",
  /"dragover", "dragleave", "drop"[\s\S]{0,120}stopPropagation/.test(ui),
);
ok("a file in the viewer cannot press buttons either", /"label"/.test(read("web/viewer.js")));
ok("links of the model are checked", /closest\("#chat"\)[\s\S]{0,80}linkCheck/.test(read("web/links.js")));
ok(
  "also not beside the page",
  /ChatUI\.isOpen\(\)\)\) return;[\s\S]{0,700}guardedPaste\(active/.test(read("web/input.js")),
);
ok("a middle click asks too", /"auxclick"[\s\S]{0,500}if \(chat\)[\s\S]{0,120}askFirst/.test(read("web/links.js")));
ok("a changed question needs a real click or key", /!trusted\(e\) \|\| !t/.test(body("edit")));
const cards = read("web/chat-boot.js");
ok(
  "a card writes only icons as HTML",
  [...cards.matchAll(/innerHTML = ([^;]+)/g)].every(m => /^svg\("/.test(m[1])),
);
ok("the cards have a limit", /MOST = 20/.test(cards) && /list\.length > MOST/.test(cards));
for (const name of ["ask", "again", "remove"])
  ok(name + " needs a real click or key", /!trusted\(e\)/.test(body(name)), body(name).slice(0, 80));
ok("so does the button to stop", /trusted\(e\) && send\("stop"\)/.test(ui));
ok(
  "the program checks where the message came from",
  /void OnChat\(JsonElement r\)\s*\{\s*if \(!uiMsgFromApp\)\s*return;/.test(host),
);
ok("nothing polls", !/setInterval/.test(ui));
console.log(bad ? bad + " failed" : "all passed");
process.exit(bad ? 1 : 0);
