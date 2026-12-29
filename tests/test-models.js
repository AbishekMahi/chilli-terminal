// Built-in local models: texts, order and rules of the Models dialog (web/models-core.js), and the rules of web/models.js
"use strict";
const fs = require("fs");
const path = require("path");
const C = require("../web/models-core.js");
let passed = 0,
  failed = 0;
const ok = (name, good, shown) => {
  if (good) passed++;
  else {
    failed++;
    console.log("FAIL " + name + (shown === undefined ? "" : "  " + JSON.stringify(shown)));
  }
};
const GB = 1e9;
const model = more => ({ id: "a", label: "Qwen", size: 4.7 * GB, fit: "good", context: 65536, tools: true, ...more });

// the codes of the window, with "computer" (no engine for it) and "smaller" (a switch the running sessions do not fit)
const CODES =
  "space net gated gone changed limit notGguf unsupported memory computer smaller engine answering busy path".split(
    " ",
  );
ok(
  "every code of the window has a sentence",
  CODES.every(c => C.PROBLEM_CODES.includes(c)) && C.PROBLEM_CODES.length === CODES.length,
  C.PROBLEM_CODES,
);
for (const code of CODES) {
  const text = C.problemText(code);
  ok(code + ": says what happened and what to do", text.split(". ").length >= 2 && /[.…]$/.test(text), text);
}
ok("unknown code still says what to do", /Try again/.test(C.problemText("zzz")));
ok("a name of Object is not a code", /Try again/.test(C.problemText("constructor")));
ok("no code, no text", C.problemText("") === "");

ok("control and direction characters go", C.clean("a\u202egpj.\u0007b\u200b") === "agpj.b");
ok("long names end", C.clean("x".repeat(5000), 200).length === 200);
ok("empty name", C.nameOf({ label: " \u200b" }) === "(no name)" && C.nameOf(null) === "(no name)");
ok("markup stays text", C.clean("<img onerror=x>") === "<img onerror=x>");

ok(
  "sizes",
  [C.sizeText(0), C.sizeText(5e8), C.sizeText(4.7e9), C.sizeText(2.4e10)].join("|") === "|500 MB|4.7 GB|24 GB",
);
ok("memory is binary", C.memoryText(16 * 2 ** 30) === "16 GB" && C.memoryText(0) === "");
ok("context", C.contextText(65536) === "64k context" && C.contextText(32768) === "32k context" && !C.contextText(0));
ok("fit words", C.fitInfo("no").cls === "no" && C.fitInfo("toString").cls === "unknown");
ok("facts", C.facts(model()).join("|") === "4.7 GB|64k context|can use tools", C.facts(model()));
ok("facts, nothing known", C.facts(model({ size: 0, context: 0, tools: null })).length === 0);
ok("no tools is said", C.facts(model({ tools: false })).includes("no tools"));

ok("a good model can start", C.modelProblem(model()) === "");
for (const [name, more] of [
  ["missing", { missing: true }],
  ["no tools", { tools: false }],
  ["too big", { fit: "no" }],
])
  ok(name + " cannot start", C.modelProblem(model(more)).length > 10);
ok("no tools can still be switched to", C.usable(model({ tools: false })));
ok("too big and missing cannot be switched to", !C.usable(model({ fit: "no" })) && !C.usable(model({ missing: true })));

const list = [
  model({ id: "miss", label: "A", missing: true }),
  model({ id: "no", label: "B", fit: "no" }),
  model({ id: "good", label: "C" }),
  model({ id: "used", label: "D", fit: "tight" }),
  { label: "no id" },
  null,
];
const order = e =>
  C.libraryRows(list, e)
    .map(m => m.id)
    .join();
ok("order: in use, good, too big, missing", order({ model: "used", state: "loaded" }) === "used,good,no,miss");
ok("a failed engine uses nothing", order({ model: "used", state: "failed" }) === "good,used,no,miss");
ok("empty library", C.libraryRows(undefined, null).length === 0);
ok("limited", C.libraryRows(Array.from({ length: 999 }, (_, i) => model({ id: "m" + i }))).length === 200);

const files = [
  { file: "big", size: 9 },
  { file: "small", size: 1 },
  { file: "best", size: 5, suggested: true },
];
ok(
  "suggested file first, then by size",
  C.fileRows(files)
    .map(f => f.file)
    .join() === "best,small,big",
);
ok("skipped", C.skippedText(0) === "" && /^1 file is/.test(C.skippedText(1)) && /^3 files are/.test(C.skippedText(3)));

ok("percent is clamped", C.percent(5, 0) === 0 && C.percent(20, 10) === 100 && C.percent(-1, 10) === 0);
ok("not 100 before the end", C.percent(999, 1000) === 99);
const job = more => ({ repo: "a/b", file: "m.gguf", done: 1.9 * GB, size: 4.7 * GB, state: "running", ...more });
ok("running", C.jobText(job()) === "Downloading 40% · 1.9 GB of 4.7 GB", C.jobText(job()));
ok("paused", /^Paused at 40%/.test(C.jobText(job({ state: "paused" }))));
ok("checking", C.jobText(job({ state: "checking" })) === "Checking the file…");
ok("failed", C.jobText(job({ state: "failed", problem: "space" })) === C.problemText("space"));
ok("failed without a code", /Try again/.test(C.jobText(job({ state: "failed" }))));
ok("job of a file", C.jobFor([job()], "a/b", "m.gguf") && !C.jobFor([job()], "a/c", "m.gguf"));
ok("leaf", C.leaf("dir/sub/m.gguf") === "m.gguf" && C.leaf("") === "(no name)");
ok(
  "repo facts",
  C.repoFacts({ downloads: 1234567, likes: 2100, gated: true }).join("|") ===
    "1.2M downloads|2k likes|needs a Hugging Face sign-in",
);
ok(
  "words are trimmed and limited",
  C.searchWords("  qwen  ") === "qwen" && C.searchWords("a".repeat(999)).length === 200,
);
ok("a link", C.isLink("https://huggingface.co/a/b") && C.isLink("huggingface.co/a") && !C.isLink("qwen coder"));

const two = [model({ id: "a", label: "Alpha" }), model({ id: "b", label: "Beta" })];
ok(
  "no note while all is well",
  ["ready", "loaded", "sleeping"].every(state => !C.engineNote({ state }, two)),
);
ok("engine missing", C.engineNote({ state: "none" }, two).action === "Get the engine");
ok("engine download", C.engineNote({ state: "downloading", percent: 40 }, two).text.endsWith("40%"));
const loading = C.engineNote({ state: "loading", model: "b", percent: 0 }, two);
ok("loading without progress shows none", loading.percent === null && loading.text === "Loading Beta…", loading);
ok("engine failed", C.engineNote({ state: "failed", problem: "memory" }, two).text === C.problemText("memory"));
ok("resting", C.useText({ state: "sleeping" }) === "In use, resting");

ok("switch worked", C.switchResult({ id: "b", ok: true }, two).text === "Now using Beta.");
const back = C.switchResult({ id: "b", ok: false, problem: "memory", back: "a" }, two);
ok("switch put back names the old model", back.bad && back.text.endsWith("Still using Alpha."), back);
ok(
  "switch with nothing left",
  C.switchResult({ id: "b", ok: false, back: "" }, two).text.endsWith("No model is running now."),
);
ok("the warning names both costs", /All sessions/.test(C.SWITCH_WARNING) && /longer/.test(C.SWITCH_WARNING));

const sized = C.repoSize({ size: 5.2e9, quant: "Q4_K_M", fit: "good" });
ok("a found model shows its size and fit", sized.text === "5.2 GB · Q4_K_M" && sized.fit === "good", sized);
ok("too big is said too", C.repoSize({ size: 21e9, quant: "Q4_K_M", fit: "no" }).fit === "no");
ok(
  "a model that fits only strongly compressed is not praised",
  C.repoSize({ size: 8e9, quant: "IQ2_S", fit: "good", weak: true }).fit === "weak" &&
    C.repoSize({ size: 80e9, quant: "IQ2_S", fit: "no", weak: true }).fit === "no" &&
    C.fitInfo("weak").cls === "tight",
);
ok("no size yet", /Checking/.test(C.repoSize(undefined).text));
ok("no usable file", /No file/.test(C.repoSize({ size: 0 }).text) && !C.repoSize({ size: 0 }).fit);
ok("a split model says why", /Split/.test(C.repoSize({ size: 0, split: true }).text));
ok("the size could not be read", C.repoSize({ problem: "net" }).text === "Size not known");

/* ---------- web/models.js ---------- */
const ui = fs.readFileSync(path.join(__dirname, "..", "web", "models.js"), "utf8");
ok("one object for the window", /window\.ModelsUI = \{ open, message, menu \};/.test(ui));
ok(
  "never markup from outside",
  (ui.match(/innerHTML[^;]*;/g) || []).every(x => /^innerHTML = svg\("\w+"\);$/.test(x)),
);
ok("no HTML helpers", !/insertAdjacentHTML|outerHTML|document\.write/.test(ui));
ok("no repeating timer", !/setInterval|requestAnimationFrame/.test(ui));
ok("the timer ends with the dialog", /clearTimeout\(waitTimer\);\s*\/\/[^\n]*\n\s*if \(search/.test(ui));
// every message that changes something is behind a real click or key
const body = name => {
  const from = ui.indexOf("function " + name + "(");
  return ui.slice(from, ui.indexOf("\n  }\n", from));
};
ok("download checks the click", /!trusted\(e\)[\s\S]*send\("download"/.test(body("download")));
ok("use checks the click", /!trusted\(e\)[\s\S]*send\("use"/.test(body("use")));
ok("start checks the click", /!trusted\(e\)[\s\S]*localModels\.open\(\{ server: "chilli"/.test(body("startWith")));
ok(
  "remove checks both clicks",
  /!trusted\(e\)[\s\S]*trusted\(window\.event\)\) send\("remove"/.test(body("askRemove")),
);
ok("add checks the click", /if \(!trusted\(e\)\) return;[^}]*send\("add"\)/.test(ui));
for (const op of ["download", "use", "remove", "add"])
  ok(op + " is sent from one place", ui.split('send("' + op + '"').length === 2);
ok(
  "engine, pause and resume check the click",
  /trusted\(e\) && send\("engine"\)/.test(ui) && /trusted\(e\) && send\(op/.test(ui),
);

console.log(passed + " passed, " + failed + " failed");
process.exit(failed ? 1 : 0);
