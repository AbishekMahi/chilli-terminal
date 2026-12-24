// node tests/test-claude-name.js
"use strict";
const C = require("../web/claude-name.js");
let n = 0,
  bad = 0;
const ok = (name, v) => {
  n++;
  if (!v) {
    bad++;
    console.log("FAIL " + name);
  }
};
const idle = { known: true, box: true, st: "ready", text: "", typing: false, quiet: 2000, ended: false };
ok("one line, no extra spaces", C.command("  My \n app ") === "/rename My app");
ok("types when Claude waits", C.next(idle, false, false) === "type");
for (const [why, o] of Object.entries({
  working: { st: "working" },
  question: { st: "question" },
  "half-written text": { text: "hello", st: "text" },
  "the user types": { typing: true },
  "still printing": { quiet: 100 },
  "no input box": { box: false },
  "unknown screen": { known: false },
}))
  ok("waits: " + why, C.next({ ...idle, ...o }, false, false) === "wait");
ok(
  "Enter only when the input holds the command",
  C.next({ ...idle, text: "/rename x", st: "text" }, true, true) === "enter" &&
    C.next({ ...idle, text: "other", st: "text" }, true, false) === "wait",
);
ok("ended session", C.next({ ...idle, ended: true }, false, false) === "drop");
ok("tab follows a rename in Claude", C.follow({ custom: true, sameName: true, name: "A" }, "B") === "B");
ok(
  "tab keeps its name when Claude never had it",
  C.follow({ custom: true, sameName: false, name: "A" }, "topic") === "" &&
    C.follow({ custom: true, sameName: true, name: "A" }, "") === "",
);
console.log(`${n - bad} passed, ${bad} failed`);
process.exit(bad ? 1 : 0);
