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
const host = (read("app/ChatHost.cs") + read("app/ChatStore.cs")).replace(/(?:Str|IsTrue)\([rf], "\w+"\)/g, "");
const codes = new Set([...host.matchAll(/(?:problem = |return |, )"([a-z]+)"(?=[;)])/g)].map(m => m[1]));
for (const code of codes)
  ok(
    "a sentence for " + code,
    Object.hasOwn(C.PROBLEMS, code) || M.PROBLEM_CODES.includes(code),
    C.problemText(code, M.problemText),
  );
const own =
    read("app/ChatServices.cs") + read("app/ChatRemote.cs") + read("app/ChatServicesHost.cs") + read("app/ChatHost.cs"),
  ownCodes = new Set([...own.matchAll(/"((?:svc|web)[a-z]+)"/g)].map(m => m[1]));
for (const code of ownCodes) ok("a sentence for " + code, Object.hasOwn(C.PROBLEMS, code));
ok("the codes of the services were found", ownCodes.size > 20, [...ownCodes]);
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

/* ---------- the user's own services and web search ---------- */
const far = { name: "OpenRouter", host: "openrouter.ai", here: false },
  near = { name: "Ollama", host: "localhost", here: true };
ok("a local chat sends nothing and says nothing", C.goesTo(null, "") === "" && C.goesTo(near, "") === "");
ok(
  "a service is named with its address",
  /whole|chat.*OpenRouter \(openrouter\.ai\)/.test(C.goesTo(far, "")),
  C.goesTo(far, ""),
);
ok("so is the search", /question.*Tavily/.test(C.goesTo(null, "tavily")) && /stays/.test(C.goesTo(near, "searxng")));
ok("the free search says who gets the question", /You\.com.*Exa.*Wikipedia/.test(C.goesTo(null, "free")));
ok("and both", /OpenRouter.*Brave/.test(C.goesTo(far, "brave")));
ok(
  "a preset does not choose who answers",
  JSON.stringify(C.atHome({ topK: 1, service: "a", model: "b", web: true })) ===
    '{"topK":1,"service":"","model":"","web":false,"context":0}',
);
ok("the service is no difference between presets", C.sameSettings({ service: "a", model: "b", web: true }, {}));
ok("names, one on each line", C.lines(" a \n\nb\na").join() === "a,b");
const linked = t =>
  C.linksIn(t)
    .map(l => l.url)
    .join(" ");
// the same cases as in tests/cs/ChatPageTests.cs
for (const [text, want] of [
  ["see https://a.org/x, and (https://b.org/y_(z)).", "https://a.org/x https://b.org/y_(z)"],
  ["[t](https://a.org/x)", "https://a.org/x"],
  ["http://a.org ftp://a.org https://localhost/x https://u:p@a.org/ https://a.org:8443/ https://", ""],
  [
    "https://a.org https://a.org https://b.org https://c.org https://d.org",
    "https://a.org https://b.org https://c.org",
  ],
  ["https://a.org/" + "x".repeat(3000), ""],
])
  ok("links of a question: " + text.slice(0, 40), linked(text) === want, linked(text));
ok(
  "the page and the program open as many links",
  read("app/ChatPage.cs").includes(
    "MostLinks = " + C.linksIn("https://a.org https://b.org https://c.org https://d.org").length,
  ),
);
const link = C.linksIn("https://a.org/x");
ok(
  "a link is said before it is sent, with who else gets the address",
  /opens this link.*Jina AI \(r\.jina\.ai\).*address.*stays on this computer/.test(C.goesTo(null, "", link)) &&
    /Jina AI.*OpenRouter/.test(C.goesTo(far, "", link)) &&
    !/stays/.test(C.goesTo(far, "", link)),
  C.goesTo(null, "", link),
);
const reasons = read("app/ChatPage.cs").match(/\["\w+"\] = "/g) || [];
ok(
  "every reason of the program has words",
  reasons.length === 10 &&
    reasons.every(c => {
      const why = c.match(/\w+/)[0];
      return why === "answer" || C.missedText("a.org", why) !== C.missedText("a.org", "answer");
    }),
);
ok(
  "an unknown reason is a plain one",
  C.missedText("a.org", "toString") === "a.org was not read: the site did not answer.",
);
ok(
  "words of the chat that go to the search are said",
  /words from this chat/.test(C.goesTo(null, "free")) && /words from this chat/.test(C.goesTo(far, "brave")),
);
ok(
  "choosing words and reading the best pages have words too",
  /search words/.test(C.waitText(-5)) && /best pages/.test(C.waitText(-6)),
);
ok("the page waits in words", /Searching/.test(C.waitText(-2)) && /service/.test(C.waitText(-3)));
ok(
  "the numbers of the program",
  /ChatStageSearch = -2/.test(read("app/ChatHost.cs")) &&
    /ChatStageService = -3/.test(read("app/ChatHost.cs")) &&
    /ChatStagePage = -4/.test(read("app/ChatHost.cs")) &&
    /Reading the page/.test(C.waitText(-4)),
);
ok("what a service says is quoted", C.saidText("no") === " It says: “no”" && C.saidText("") === "");
const forms = read("web/chat-services.js");
ok("the forms write no HTML and keep no key", !/innerHTML|insertAdjacent|store\.set|localStorage/.test(forms));
ok("a form needs a real click", /b\.onclick = e => trusted\(e\) && action\(\)/.test(forms));
ok("a key is typed hidden", /type: "password"/.test(forms));
const view = read("app/ChatServicesHost.cs");
ok(
  "the page gets no key back",
  !/key = (?:s|old|made)\.Key,|\bw\.(?:Tavily|Brave),/.test(view) && /hasKey = s\.Key\.Length > 0/.test(view),
);

/* ---------- other texts ---------- */
ok("speed and use", C.facts({ speed: 41.26, used: 500 }, 1000) === "41 tokens a second, 50% of the context used");
ok("nothing known", C.facts({}, 0) === "");
const used = { from: 1, messages: [{ used: 9 }, { used: 0 }, { used: 8214 }, { role: "user" }] };
ok(
  "how full the context is",
  C.room(used, 131072).text === "Context: 8.2k of 131k (6%)" && /8,214 of 131,072/.test(C.room(used, 131072).title),
  C.room(used, 131072),
);
ok("without a known size only the tokens", C.room(used, 0).text === "Context: 8.2k tokens" && !C.room(used, 0).full);
ok(
  "nothing before the first answer or when it was left out",
  !C.room(null, 100) && !C.room({ messages: [] }, 100) && !C.room({ from: 1, messages: [{ used: 5 }] }, 100),
);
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
ok("links of a search are checked", /linkCheck\(s\.url/.test(ui) && /check\.kind === "web"/.test(ui));
ok("the globe needs a real click or key", /!trusted\(e\)/.test(body("toggleWeb")));
ok("a search that was removed is not asked for", (ui.match(/settings: toSend\(\)/g) || []).length === 4);
ok("nothing polls", !/setInterval/.test(ui));
console.log(bad ? bad + " failed" : "all passed");
process.exit(bad ? 1 : 0);
