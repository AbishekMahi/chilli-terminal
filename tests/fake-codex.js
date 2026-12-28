// Stands in for `codex` in tests/test-mac-app-limits.js: the screen of a stop at the usage limit, drawn after the sources of
// openai/codex (history cell, then the input line with its grey hint). It was not copied from the real program.
// What is submitted goes to fake-codex.txt (JSON lines). Refuses to run outside a .test-profile folder.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cwd = process.cwd();
if (!/\.test-profile[\\/]/i.test(cwd)) {
  console.log("fake-codex: run only inside a .test-profile folder");
  process.exit(2);
}
const DIM = "\x1b[2m",
  OFF = "\x1b[0m";
const d = new Date(Date.now() - 2 * 60000),
  time =
    (d.getHours() % 12 || 12) + ":" + String(d.getMinutes()).padStart(2, "0") + (d.getHours() < 12 ? " AM" : " PM");
let reply = "■ You’ve hit your usage limit. Try again at " + time + ".",
  text = "";
function draw() {
  const box = "› " + (text || DIM + "Ask Codex to do anything" + OFF);
  process.stdout.write(
    "\x1b[2J\x1b[H" +
      ["• Done.", "", reply, "", box, "", "  100% context left · ? for shortcuts"].join("\r\n") +
      "\x1b[5;" +
      (3 + text.length) +
      "H",
  );
}
process.stdin.setRawMode(true);
process.stdin.resume();
process.stdin.setEncoding("utf8");
process.stdin.on("data", data => {
  for (const c of data.replace(/\x1b\[20[01]~/g, "").replace(/\x1b(?:\[[\d;?>=$]*[A-Za-z]|\][\s\S]*?\x07)/g, "")) {
    if (c === "\r" && text) {
      fs.appendFileSync(path.join(cwd, "fake-codex.txt"), JSON.stringify(text) + "\n");
      reply = "• Going on.";
      text = "";
    } else if (c >= " ") text += c;
  }
  draw();
});
process.stdout.write("\x1b[?1049h\x1b[?2004h");
draw();
setInterval(() => {}, 1 << 30);
