// Text that reaches a session is either the user's own input, which is marked as such, or an agent's, which never is.
// (1) Every place of the page that writes to a session is listed here with the reason why it is safe. A new post("I" ...) in web/*.js
// fails this test until it is listed and marked in ui-agent.js. (2) The rule that decides whether the user has unsent text.
//   node tests/test-user-writers.js
"use strict";
const fs = require("fs");
const path = require("path");
const vm = require("vm");
const { ROOT, CORE, read, declaration, calls } = require("./source.js");
let pass = 0,
  fail = 0;
const T = (n, ok, info) => {
  if (ok) {
    pass++;
    console.log("PASS " + n);
  } else {
    fail++;
    console.log("FAIL " + n + (info ? "  :: " + info : ""));
  }
};
// (1) the writers
// each one is recognised by the code in front of it, up to and including the write
const KNOWN = [
  [
    "core",
    /term\.onData\((\w+)=>\{if\((\w+)\.machine&&Machines\.key\(\2,\1\)&&!\2\.ended\)return;if\(\2\.ended\)\{[^{}]*return\}post\("I"\+id\+"\\n"\+\1\)$/,
    "the terminal's own input (keys, paste, IME): onData calls uiOwnerData",
  ],
  [
    "core",
    /function send\((\w+)\)\{if\(!active\)return;post\("I"\+active\.id\+"\\n"\+\1\)$/,
    "send() is wrapped in ui-agent.js",
  ],
  [
    "core",
    /function sendRich\(\)\{(?:(?!function ).)*post\("I"\+active\.id\+"\\n\\r"\)$/,
    "Enter of the big input box: sendRich() is wrapped in ui-agent.js",
  ],
  [
    "core",
    /==="shift\+enter"&&(\w+)\.kind==="claude"\)\{post\("I"\+\1\.id\+"\\n\\x1b\\r"\)$/,
    "Shift+Enter: the key press already marks unsent text",
  ],
  [
    "needsyou.js",
    /checkAttention\((\w+)\);if\(\1\.asking\)return;post\("I"\+\1\.id\+"\\n"\+S\.replyKeys\(\)\)$/,
    "the terminal's fixed answer to a status question of a program (OSC 7501): no typing, no text from outside",
  ],
  [
    "start.js",
    /uiOwnerData\((\w+),(\w+)\);post\("I"\+\1\.id\+"\\n"\+\2\)$/,
    "a fixed install command typed into a new shell without Enter, marked as unsent text first",
  ],
];
const found = [];
for (const file of fs.readdirSync(path.join(ROOT, "web")).filter(name => name.endsWith(".js"))) {
  const code = read("web/" + file);
  for (const [start, end] of calls(code, "post"))
    if (/^post\(["`]I/.test(code.slice(start, end)))
      found.push({ file: CORE.includes(file) ? "core" : file, code: code.slice(Math.max(0, start - 400), end) });
}
const unknown = found.filter(w => !KNOWN.some(([file, before]) => file === w.file && before.test(w.code)));
T(
  'every post("I" ...) in web/*.js is a known place (' + found.length + " found)",
  unknown.length === 0,
  unknown.map(w => w.file + " ..." + w.code.slice(-120)).join(", "),
);
T(
  "the list of known places is current, each stands once",
  KNOWN.every(([file, before]) => found.filter(w => w.file === file && before.test(w.code)).length === 1),
);
const ua = read("web/ui-agent.js");
T(
  "ui-agent.js wraps send() and sendRich() and listens to every tab",
  /window\.send=function\((\w+)\)\{if\(active\)ownerData\(active,String\(\1/.test(ua) &&
    /window\.sendRich=function\(\)\{[^}]*\{\}[^}]*ownerData\(\w+,"\\r"\)/.test(ua) &&
    /tabs\.forEach\(hookData\)/.test(ua),
);
{
  const agentWrites = calls(ua, "agentWrite");
  const writes = [...ua.matchAll(/\bterm\.(?:input|paste)\(/g)].map(m => m.index);
  const outside = writes.filter(at => !agentWrites.some(([start, end]) => start < at && at < end));
  T(
    "agent writes (type, Enter, answer) all go through agentWrite, so they never count as input of the user",
    writes.length > 0 && !outside.length,
    outside.map(at => ua.slice(at - 60, at + 40)).join(" | "),
  );
}
// (2) the rule, taken from ui-agent.js
const src =
  ["AUTO", "submits", "ownerData"].map(name => declaration(ua, name)).join("\n") + "\nthis.ownerData=ownerData;";
const ctx = { performance };
vm.runInNewContext(src, ctx);
const dirty = d => {
  const t = {};
  ctx.ownerData(t, d);
  return t._ownerDirty;
};
T("plain text -> unsent", dirty("git push") === true);
T("Enter (CR) -> submitted", dirty("\r") === false && dirty("npm test\r") === false);
T("Ctrl+C -> clears", dirty("\x03") === false);
T("Alt/Shift+Enter (ESC CR) -> unsent (a newline in Claude)", dirty("\x1b\r") === true);
T("backslash + Enter -> unsent (Claude's newline form)", dirty("\\\r") === true && dirty("line one \\\r") === true);
T("CSI-u Shift+Enter -> unsent", dirty("\x1b[13;2u") === true);
T(
  "bracketed paste (even ending in CR) -> unsent",
  dirty("\x1b[200~rm -rf build\r\x1b[201~") === true && dirty("\x1b[200~echo hi\x1b[201~\r") === true,
);
T("Esc alone -> unsent (a shell keeps its line)", dirty("\x1b") === true);
T("arrow keys (history recall) -> unsent", dirty("\x1b[A") === true);
for (const [n, d] of [
  ["focus in", "\x1b[I"],
  ["focus out", "\x1b[O"],
  ["cursor position", "\x1b[12;40R"],
  ["DA1", "\x1b[?1;2c"],
  ["DA2", "\x1b[>0;276;0c"],
  ["DECRPM mode report", "\x1b[?2026;2$y"],
  ["DCS xterm version", "\x1bP>|xterm.js(5.5.0)\x1b\\"],
  ["OSC colour", "\x1b]11;rgb:1e1e/1e1e/1e1e\x1b\\"],
  ["SGR mouse", "\x1b[<0;10;5M"],
])
  T("terminal reply is not typing: " + n, dirty(d) === undefined);
// a shell that was there before this window: its line is unknown until it was sent or cancelled
const known = d => {
  const t = { _lineUnknown: true };
  ctx.ownerData(t, d);
  return !t._lineUnknown;
};
T("unknown line: known after Enter or Ctrl+C, not after typing", known("\r") && known("\x03") && !known("ls"));
T(
  "a restored tab starts with an unknown line",
  /_lineUnknown: !!opts\.restore\b/.test(fs.readFileSync(path.join(__dirname, "..", "web", "app.js"), "utf8")),
);
const seq = (...ds) => {
  const t = {};
  for (const d of ds) ctx.ownerData(t, d);
  return t._ownerDirty;
};
T("backslash then a lone CR in a second chunk -> still unsent", seq("echo a \\", "\r") === true);
T("Shift+Enter across chunks (ESC, then CR) -> unsent", seq("abc", "\x1b", "\r") === true);
T(
  "after an arrow key the first Enter is not trusted (unknown position), the second clears",
  seq("\x1b[A", "\r") === true && seq("\x1b[A", "\r", "\r") === false,
);
T("backspace makes the position unknown", seq("ab", "\x7f", "\r") === true);
T("normal typing then Enter in two chunks -> submitted", seq("npm test", "\r") === false);
T(
  "agent writes are not user input",
  (() => {
    const t = { _agentWriting: true };
    ctx.ownerData(t, "x");
    return t._ownerDirty === undefined;
  })(),
);
console.log(pass + " passed, " + fail + " failed");
process.exit(fail ? 1 : 0);
