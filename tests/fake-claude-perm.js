// Stands in for `claude` in the tests of agents that steer agents. A "> " input line with bracketed paste; a task prints work for
// about 2 s and then a permission question drawn as Claude Code draws it: "1" = Yes, "2" = don't ask again, Esc = No.
// Every key it receives is written to <cwd>\fake-rec.txt. <cwd>\fake-mode.txt changes what it does:
//   password        shows a password prompt instead and only records
//   cmd:<command>   asks for exactly that command, one line, no description; after a No the next message needs no question
// Refuses to run outside a .test-profile folder.
"use strict";
const fs = require("fs"),
  path = require("path");
const cwd = process.cwd();
if (!/\.test-profile[\\/]/i.test(cwd)) {
  console.log("fake-claude-perm: run only inside a .test-profile folder");
  process.exit(2);
}
const rec = s => fs.appendFileSync(path.join(cwd, "fake-rec.txt"), s + "\n");
const out = s => process.stdout.write(s);
const mode = (() => {
  try {
    return fs.readFileSync(path.join(cwd, "fake-mode.txt"), "utf8").trim();
  } catch (e) {
    return "";
  }
})();
if (process.stdin.isTTY) process.stdin.setRawMode(true);
process.stdin.resume();
process.stdin.setEncoding("utf8");
rec("start " + (mode || "normal"));
if (mode === "password") {
  out("Cloning into 'setlist-app'...\r\nPassword for 'https://demo@github.com': ");
  process.stdin.on("data", d => rec("key " + Buffer.from(d).toString("hex")));
  setInterval(() => {}, 1 << 30);
  return;
}
out("\x1b[?1004h\x1b[c\x1b[>c\x1b[?2026$p\x1b[?2004h\x1b[38;5;209m✳ fake Claude\x1b[0m (permission smoke)\r\n\r\n> ");
let buf = "",
  state = "input",
  n = 0;
const W = Math.max(40, (process.stdout.columns || 80) - 2),
  /* Claude draws the box across the terminal */ row = s => "│ " + s.padEnd(W - 2) + " │\r\n";
const own = mode.startsWith("cmd:") ? mode.slice(4).trim() : "";
let denied = false;
function dialog() {
  n++;
  if (own && denied) {
    denied = false;
    rec("another way");
    done("Another way: task " + n + " result OK");
    return;
  }
  if (own) {
    out(
      "\r\n╭" +
        "─".repeat(W) +
        "╮\r\n" +
        row("Bash command") +
        row("") +
        row("  " + own) +
        row("") +
        row("Do you want to proceed?") +
        row("❯ 1. Yes") +
        row("  2. Yes, and don't ask again") +
        row("  3. No, and tell Claude what to do differently (esc)") +
        "╰" +
        "─".repeat(W) +
        "╯\r\n",
    );
    state = "dialog";
    return;
  }
  out(
    "\r\n╭" +
      "─".repeat(W) +
      "╮\r\n" +
      row("Bash command") +
      row("") +
      row("  npm test -- --shard " + n) +
      row("  Run shard " + n + " of the tests") +
      row("") +
      row("Do you want to proceed?") +
      row("❯ 1. Yes") +
      row("  2. Yes, and don't ask again for npm test commands in this folder") +
      row("  3. No, and tell Claude what to do differently (esc)") +
      "╰" +
      "─".repeat(W) +
      "╯\r\n",
  );
  state = "dialog";
}
function work(task) {
  state = "busy";
  rec("task " + task.length + " " + task.replace(/[^A-Za-z0-9 ]/g, "").slice(0, 60));
  out("\r\n● Working on it\r\n");
  let i = 0;
  const t = setInterval(() => {
    out(".");
    if (++i >= 10) {
      clearInterval(t);
      dialog();
    }
  }, 200);
}
function done(text) {
  out("\x1b[2J\x1b[3J\x1b[H● " + text + "\r\n\r\n> ");
  state = "input";
}
process.stdin.on("data", d => {
  if (state === "dialog") {
    rec("answer " + (d === "\x1b" ? "esc" : d.replace(/[^\x20-\x7e]/g, c => "\\x" + c.charCodeAt(0).toString(16))));
    if (d === "1") done("Done: shard " + n + " result OK (12 tests passed)");
    else if (d === "\x1b" && (denied = true)) done("Denied: shard " + n + " not run");
    else if (d === "2") done("Done: shard " + n + " (and never asked again)");
    return;
  }
  if (state !== "input") {
    rec("ignored " + Buffer.from(d).toString("hex"));
    return;
  }
  d = d
    .replace(/\x1b\[20[01]~/g, "\u0001$&")
    .replace(/\x1b(?:\[[\d;?>=$]*[A-Za-z]|P[\s\S]*?\x1b\\|\][\s\S]*?(?:\x07|\x1b\\))/g, m =>
      m === "\x1b[200~" || m === "\x1b[201~" ? m : (rec("reply " + Buffer.from(m).toString("hex")), ""),
    )
    .replace(/\u0001/g, ""); // terminal replies to the start-up queries
  buf += d.replace(/\x1b\[20[01]~/g, "");
  let i;
  while ((i = buf.indexOf("\r")) >= 0) {
    const task = buf.slice(0, i);
    buf = buf.slice(i + 1);
    if (task.trim()) {
      work(task);
      return;
    }
  }
  out(d.replace(/\x1b\[20[01]~/g, "").replace(/[\r\n]/g, ""));
});
setInterval(() => {}, 1 << 30);
