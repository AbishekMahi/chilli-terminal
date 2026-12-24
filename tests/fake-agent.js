// Stand-in agents for the live "Needs you" test (scripts/test-needs-you.ps1). Draws what the real programs draw.
//   claude.exe fake-agent.js claude [question.json]   full screen, star / half-circle title, reads one key per question
//   node fake-agent.js print                          prints a perfect copy of a question from a plain program
//   node fake-agent.js codex                          status reports only (OSC 7501), then waits for a key
// Control: files in the current folder. <name>.next = the next question's command, <name>.keys = keys received.
"use strict";
const fs = require("fs"),
  mode = process.argv[2],
  name = process.env.FAKE_NAME || mode + process.pid,
  out = s => process.stdout.write(s);
const W = () => process.stdout.columns || 80,
  cut = (s, n) => {
    const o = [];
    while (s.length > n) {
      o.push(s.slice(0, n));
      s = s.slice(n);
    }
    o.push(s);
    return o;
  };
function frame(cmd) {
  const w = W(),
    body = cmd.split("\n").flatMap(l => cut(l, w - 6)),
    multi = cmd.includes("\n");
  return [
    "\u25cf I'll do that now.",
    "",
    "\u2500".repeat(w),
    " Bash command",
    " Claude's short description",
    "",
    "\u254c".repeat(w),
    ...body.map(l => (multi ? " \u2502 " : " ") + l),
    "\u254c".repeat(w),
    "",
    " Do you want to proceed?",
    " \u276f 1. Yes",
    "   2. Yes, and don't ask again for",
    "      npm run lint",
    "   3. No",
    "",
    " tab to amend \u00b7 esc to cancel",
  ];
}
const choice = () => [
  "\u2500".repeat(W()),
  "  Ask \u00b7 Colour",
  "",
  "  Which colour should I use?",
  "  \u276f 1. Red",
  "    2. Blue",
  "",
  "  \u2191/\u2193 to navigate \u00b7 enter to select \u00b7 esc to cancel",
];
let box = ""; // the words in the input field, not sent yet
const rest = msg => [
  "\u25cf " + msg,
  "",
  "\u2500".repeat(W()),
  ...cut("\u276f " + box, W() - 4).map((l, i) => (i ? "  " : "") + l),
  "\u2500".repeat(W()),
  "  \u23f8 manual mode on \u00b7 ? for shortcuts",
];
const show = L => out("\x1b[2J\x1b[H" + L.join("\r\n")),
  title = s => out("\x1b]0;" + s + "\x07");
const keys = d => fs.appendFileSync(name + ".keys", JSON.stringify(d.toString("latin1")) + "\n");
if (process.stdin.isTTY) process.stdin.setRawMode(true);
process.stdin.resume();
if (mode === "claude") {
  let q = process.env.FAKE_CMD || "npm run lint",
    spin = 0;
  const ask = () => {
    if (q === "CHOICE") show(choice());
    else if (q === "REST") show(rest("All 12 checks passed."));
    else show(frame(q));
    title("\u2733 " + (process.env.FAKE_TITLE || "Fix the login form"));
  };
  out("\x1b[?1049h");
  title("\u25d0 " + (process.env.FAKE_TITLE || "Fix the login form"));
  show(rest("Working"));
  setTimeout(ask, 1500);
  process.stdout.on("resize", ask);
  process.stdin.on("data", d => {
    if (/^\x1b\[[IO]$/.test(d.toString("latin1"))) return;
    keys(d);
    const x = d.toString("latin1");
    if (q === "REST" && !/\r$/.test(x)) {
      box += Buffer.from(x.replace(/\x1b\[20[01]~/g, ""), "latin1").toString("utf8");
      return ask();
    }
    box = "";
    q = "REST";
    title("\u25d0 " + (process.env.FAKE_TITLE || "Fix the login form"));
    show(rest("Working"));
    setTimeout(ask, 1500);
  });
  setInterval(() => {
    const f = name + ".next";
    if (fs.existsSync(f)) {
      q = fs.readFileSync(f, "utf8");
      fs.unlinkSync(f);
      ask();
    }
  }, 100);
} else if (mode === "print") {
  title("\u2733 Totally Claude");
  show(frame("del important.txt"));
  process.stdin.on("data", keys);
} else if (mode === "codex") {
  const b = s => Buffer.from(s).toString("base64");
  let got = "";
  process.stdin.on("data", d => {
    got += d.toString("latin1");
    fs.writeFileSync(name + ".keys", JSON.stringify(got));
  });
  out("\x1b]7501;?\x1b\\");
  console.log("codex stand-in");
  setTimeout(() => out("\x1b]7501;state=working:app=codex\x1b\\"), 800);
  setTimeout(
    () => out("\x1b]7501;state=blocked:kind=permission:app=codex:msg=" + b("Allow npm install?") + "\x1b\\"),
    4000,
  );
  setInterval(() => {
    if (fs.existsSync(name + ".next")) {
      fs.unlinkSync(name + ".next");
      out("\x1b]7501;state=done:app=codex\x1b\\");
    }
  }, 100);
}
