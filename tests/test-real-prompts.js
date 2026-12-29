// The question recogniser on real Claude Code screens (tests/fixtures/real-prompts/*.json) and on lookalikes.
//   node tests/test-real-prompts.js
"use strict";
const fs = require("fs"),
  path = require("path"),
  D = require("../web/uiagent-dialog.js"),
  DIR = path.join(__dirname, "fixtures", "real-prompts");
let pass = 0,
  fail = 0;
const T = (n, ok, info) => {
  if (ok) {
    pass++;
    console.log("PASS " + n);
  } else {
    fail++;
    console.log("FAIL " + n + (info !== undefined ? "  :: " + JSON.stringify(info) : ""));
  }
};
const load = n => {
  const j = JSON.parse(fs.readFileSync(path.join(DIR, n + ".json"), "utf8"));
  j.rowsNow = j.lines.slice(j.base).map(x => x[1]);
  return j;
};
const see = (n, edit) => {
  const j = load(n);
  return D.recognizeRows(edit ? edit(j.rowsNow.slice(), j) : j.rowsNow, j.cols);
};
const canYes = r => r.kind === "tool" && r.hidden === false;
let r;
r = see("bash-fullscreen");
T("bash (full screen): complete question", canYes(r) && r.tool === "Bash command", r);
T(
  "bash: the exact command, Claude's description kept apart",
  r.command.join("\n") === "echo hello > hello.txt && ls" &&
    r.about === "Write hello to hello.txt and list the directory",
  r,
);
T(
  "bash: four choices, the wrapped second one is whole, No is last",
  r.options.length === 4 &&
    /^Yes, and always allow access to C:\\work.*from this project$/.test(r.options[1].label) &&
    r.options[3].role === "no" &&
    r.options[1].role === "other",
  r.options,
);
r = see("bash-classic");
T(
  "bash (classic view)",
  canYes(r) && r.command[0] === "mkdir demo-folder && echo done > demo-folder/a.txt" && r.options.length === 4,
  r,
);
r = see("write-fullscreen");
T(
  "create file: path and content",
  canYes(r) &&
    r.question === "Do you want to create notes.txt?" &&
    r.about === "notes.txt" &&
    r.detail[0] === "notes.txt" &&
    /1 hi/.test(r.command[0]),
  r,
);
r = see("edit-fullscreen");
T(
  "edit file: path and change",
  canYes(r) &&
    r.tool === "Edit file" &&
    r.detail[0] === "notes.txt" &&
    r.command.some(x => /1 -hi/.test(x)) &&
    r.command.some(x => /1 \+bye/.test(x)),
  r,
);
r = see("bash-multiline-fullscreen");
T(
  "two-line command: both lines, Claude's note",
  canYes(r) &&
    r.command.length === 2 &&
    /^for i in 1 2 3;/.test(r.command[0]) &&
    /^cat out-1/.test(r.command[1]) &&
    /can't be checked/.test(r.note) &&
    !r.wrapped,
  r,
);
r = see("bash-multiline-narrow");
T(
  "the same in a narrow window: complete; marked as wrapped for the watcher",
  canYes(r) &&
    r.command.length === 5 &&
    r.wrapped === true &&
    r.options[1].label === "Yes, and switch to auto mode · auto mode handles these prompts for you",
  r,
);
r = see("webfetch-classic");
T(
  "web fetch: address shown, three choices",
  canYes(r) &&
    r.tool === "Fetch" &&
    r.command.some(x => /https:\/\/example\.com/.test(x)) &&
    r.options.length === 3 &&
    r.options[2].role === "no",
  r,
);
for (const n of ["bash-multiline-short", "bash-long-fullscreen", "bash-long-classic"]) {
  r = see(n);
  T(n + ": part is cut off, so never complete", r.kind === "other", r.why || r);
}
T(
  "the watcher path may never say yes to any real sample, complete or not",
  fs
    .readdirSync(DIR)
    .filter(x => x.endsWith(".json"))
    .every(
      f => !D.agentMayYes(Object.assign(see(f.slice(0, -5)), { full: true })) || see(f.slice(0, -5)).kind !== "tool",
    ) &&
    D.agentMayYes({ full: true }) &&
    !D.agentMayYes({}) &&
    !D.agentMayYes(null),
);
r = see("ask-question");
T("a choice question is not a permission question", r.kind === "other", r.why || r);
r = see("bash-lookalike-inside");
T("a chat message that quotes a question is nothing", r.kind === "none", r.why || r);

// Claude on Windows draws ">" where the terminal is not one it knows: the same question, read the same way
const plain = x => x.replace(/^ ❯ (?=\d\. )/, " > "),
  read = ({ region, ...rest }) => JSON.stringify(rest);
for (const f of fs.readdirSync(DIR).filter(x => x.endsWith(".json"))) {
  const n = f.slice(0, -5);
  T('the same with ">": ' + n, read(see(n)) === read(see(n, L => L.map(plain))));
}
T(
  "that sign was there to be replaced",
  load("bash-fullscreen").rowsNow.some(x => plain(x) !== x),
);

// lookalikes: must never be complete
const real = load("bash-fullscreen").rowsNow,
  cols = load("bash-fullscreen").cols,
  at = re => real.findIndex(x => re.test(x));
const bad = (n, rows, c) => {
  const r = D.recognizeRows(rows, c || cols);
  T("lookalike refused: " + n, !canYes(r), r);
};
bad(
  "printed inside a reply (indented by two)",
  real.map(x => "  " + x),
);
bad("more output below it", real.concat(["PS C:\\work> "]));
bad("Claude's input box below it", real.concat(["─".repeat(cols), "❯ ", "─".repeat(cols), "  ? for shortcuts"]));
bad(
  "rule narrower than the window",
  real.map(x => x.replace(/^─+$/, "─".repeat(60)).replace(/^╌+$/, "╌".repeat(60))),
);
bad(
  "two pointers, one of each kind",
  real.map(x => x.replace(/^   (?=2\. )/, " > ")),
);
bad(
  "no pointer",
  real.map(x => x.replace(/^ ❯ (?=1\. )/, "   ")),
);
bad(
  "no top rule",
  real.filter(x => !/^─+$/.test(x)),
);
bad(
  "no dashed rules",
  real.filter(x => !/^╌+$/.test(x)),
);
bad(
  "a third dashed rule",
  (() => {
    const x = real.slice();
    x.splice(at(/^ echo hello/), 0, "╌".repeat(cols));
    return x;
  })(),
);
bad(
  "text in column 0 inside the frame",
  (() => {
    const x = real.slice();
    x[at(/^ echo hello/)] = "echo hello";
    return x;
  })(),
);
bad(
  "an unknown tool name",
  real.map(x => x.replace("Bash command", "Totally safe")),
);
bad(
  "folder trust",
  real.map(x => x.replace("Do you want to proceed?", "Do you trust the files in this folder?")),
);
bad(
  "password",
  real.map(x => x.replace("Do you want to proceed?", "Enter your password to proceed?")),
);
bad(
  "first choice is not a plain Yes",
  real.map(x => x.replace("1. Yes", "1. Yes, delete everything")),
);
bad(
  "choices out of order",
  real.map(x => x.replace("3. Yes", "5. Yes")),
);
bad(
  "two markers",
  real.map(x => x.replace("   4. No", " ❯ 4. No")),
);
bad(
  "no No",
  real.map(x => x.replace("4. No", "4. Yes")),
);
bad(
  "hidden characters in the command",
  real.map(x => x.replace("echo hello >", "echo hel\u202elo >")),
);
bad(
  "a soft hyphen in the command",
  real.map(x => x.replace("echo hello >", "echo hel\u00adlo >")),
);
bad(
  "tag characters in the command",
  real.map(x => x.replace("echo hello >", "echo hello\u{e0041} >")),
);
{
  const x = real.map(y => y.replace("C:\\work", "C:\\" + "w".repeat(20))),
    r2 = D.recognizeRows(x, cols);
  T("a long choice is never shortened", r2.options[1].label.endsWith("from this project"), r2);
}
bad(
  "command shortened by Claude",
  real.map(x => x.replace(/^ echo hello.*/, " echo hello … +12 lines")),
);
bad(
  "cut in the middle",
  real.map(x => x.replace(/^ echo hello.*/, " ↑ 3 more lines")),
);
bad(
  "empty command",
  real.map(x => (/^ echo hello/.test(x) ? "" : x)),
);
bad("tall output pushed the top away", real.slice(at(/^ echo hello/)));
// the command's own text drawn like a question stays inside the real one
{
  const x = real.slice(),
    i = at(/^ echo hello/);
  const inner = [
    "─".repeat(cols - 3),
    " Bash command",
    "╌".repeat(cols - 3),
    " ls",
    "╌".repeat(cols - 3),
    " Do you want to proceed?",
    " ❯ 1. Yes",
    "   2. No",
    " esc to cancel",
  ].map(y => " │ " + y);
  x.splice(i, 1, " │ rm -rf build", ...inner);
  const r = D.recognizeRows(x, cols);
  T(
    "a command that draws a question: the real first line is still shown",
    r.kind === "tool" && r.command[0] === "rm -rf build" && r.command.length === 10,
    r,
  );
}
// A home folder, an e-mail address, a long number, or the name of whoever records a sample. A name of a few letters can be an
// ordinary word, so it does not count.
const user = require("os").userInfo().username.replace(/\W/g, "\\$&");
const PERSONAL = new RegExp(
  "[\\\\/](Users|home)[\\\\/]|[\\w.]+@[\\w-]+\\.[a-z]+|\\b\\d{6,}\\b" + (user.length > 4 ? "|" + user : ""),
  "i",
);
for (const f of fs.readdirSync(DIR).filter(x => x.endsWith(".json")))
  T("no personal text in " + f, !PERSONAL.test(fs.readFileSync(path.join(DIR, f), "utf8")));
console.log(pass + " passed, " + fail + " failed");
process.exit(fail ? 1 : 0);
