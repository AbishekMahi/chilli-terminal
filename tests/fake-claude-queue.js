// Stands in for `claude` in the task queue test (profile "queue"). Draws the input box as Claude Code does and does what the
// task text asks for:
//   "ask" a permission menu   "question" a reply that ends with ?   "error" an API error
//   "limit past|soon|later|auto" a usage limit
// Every submitted text is recorded in <cwd>\fake-rec.txt (JSON lines). Refuses to run outside a .test-profile folder.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cwd = process.cwd();
if (!/\.test-profile[\\/]/i.test(cwd)) {
  console.log("fake-claude-queue: run only inside a .test-profile folder");
  process.exit(2);
}
const rec = (k, v) => fs.appendFileSync(path.join(cwd, "fake-rec.txt"), JSON.stringify([k, v]) + "\n");
const DIM = "\x1b[2m",
  OFF = "\x1b[0m";
let echo = "",
  reply = ["● Ready."],
  buf = "",
  state = "input",
  inPaste = false,
  pn = 0,
  shown = "";
process.stdin.setRawMode(true);
process.stdin.resume();
process.stdin.setEncoding("utf8");
const hm = ms => {
  const d = new Date(ms);
  return (
    ((d.getHours() + 11) % 12) + 1 + ":" + String(d.getMinutes()).padStart(2, "0") + (d.getHours() < 12 ? "am" : "pm")
  );
};
function draw() {
  const W = process.stdout.columns || 80,
    rule = DIM + "─".repeat(W) + OFF,
    L = [];
  if (echo) L.push("❯ " + echo.split("\n")[0].slice(0, W - 4), "");
  L.push(...reply, "");
  if (state === "menu") {
    process.stdout.write(
      "\x1b[2J\x1b[H" + L.concat(["Do you want to proceed?", "❯ 1. Yes", "  2. No"]).join("\r\n") + "\x1b[A\x1b[3G",
    );
    return;
  }
  L.push(rule);
  const t = shown || buf,
    rows = t ? t.split("\n").flatMap(l => l.match(new RegExp(".{1," + (W - 3) + "}", "gu")) || [""]) : null;
  const top = L.length;
  if (rows) rows.forEach((r, i) => L.push((i ? "  " : "❯ ") + r));
  else L.push("❯ " + DIM + 'Try "fix the export"' + OFF);
  L.push(rule, "", state === "busy" ? "  esc to interrupt" : "  ⏵⏵ auto mode on (shift+tab to cycle)");
  process.stdout.write(
    "\x1b[2J\x1b[H" +
      L.join("\r\n") +
      "\x1b[" +
      (top + (rows ? rows.length : 1)) +
      ";" +
      (rows ? Math.min(W, rows[rows.length - 1].length + 3) : 3) +
      "H",
  );
}
function submit(t) {
  rec("task", t);
  echo = t;
  buf = shown = "";
  state = "busy";
  reply = ["● Working on it"];
  draw();
  let i = 0;
  const h = setInterval(() => {
    reply[0] += ".";
    draw();
    if (++i < 8) return;
    clearInterval(h);
    state = "input";
    if (/^ask/.test(t)) {
      reply = ["● I want to run the tests."];
      state = "menu";
    } else if (/^question/.test(t)) reply = ["● I changed the export. Should I also update the tests?"];
    else if (/^error/.test(t)) reply = ["● API Error: 529 Overloaded"];
    else if (/^limit past/.test(t))
      reply = ["  ⎿  You've hit your session limit · resets " + hm(Date.now() - 4 * 60000)];
    else if (/^limit soon/.test(t))
      reply = ["  ⎿  You've hit your session limit · resets " + hm(Date.now() + 90 * 60000)];
    else if (/^limit later/.test(t))
      // the limit appears some seconds after the reply: a test closes the window in that time
      setTimeout(() => {
        reply = ["  ⎿  You've hit your session limit · resets " + hm(Date.now() - 4 * 60000)];
        draw();
      }, 6000);
    else if (/^limit auto/.test(t))
      reply = [
        "  ⎿  Usage limit reached · limit resets " + hm(Date.now() + 90 * 60000),
        "     Continuing automatically at " + hm(Date.now() + 90 * 60000) + " · esc to cancel",
      ];
    else reply = ["● Finished: " + t.split("\n")[0].slice(0, 60)];
    draw();
  }, 250);
}
process.stdin.on("data", d => {
  if (state === "menu") {
    rec("menu", d);
    if (d === "1") {
      reply = ["● The tests passed."];
      state = "input";
      draw();
    }
    return;
  }
  for (const part of d.split(/(\x1b\[20[01]~)/)) {
    if (part === "\x1b[200~") {
      inPaste = true;
      buf = buf || "";
      continue;
    }
    if (part === "\x1b[201~") {
      inPaste = false;
      const n = buf.split("\n").length;
      shown = n > 3 ? "[Pasted text #" + ++pn + " +" + (n - 1) + " lines]" : "";
      draw();
      continue;
    }
    if (inPaste) {
      buf += part.replace(/\r\n?/g, "\n");
      continue;
    }
    for (const c of part.replace(/\x1b(?:\[[\d;?>=$]*[A-Za-z]|P[\s\S]*?\x1b\\|\][\s\S]*?(?:\x07|\x1b\\))/g, "")) {
      if (c === "\r") {
        if (state === "input" && buf.trim()) submit(buf);
      } else if (c === "\x03") {
        buf = shown = "";
        draw();
      } else if (c === "\x7f") {
        buf = buf.slice(0, -1);
        draw();
      } else if (c >= " ") {
        buf += c;
        draw();
      }
    }
  }
});
process.stdout.on("resize", draw);
process.stdout.write("\x1b[?1049h\x1b[?2004h");
draw();
setInterval(() => {}, 1 << 30);
