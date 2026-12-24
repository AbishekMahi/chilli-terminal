// Stands in for `claude` in the test of the first message (profile "firstmessage"). Every byte it receives is appended to
// <CHILLI_CLAUDE_PROJECTS>/received-<marker>.bin, where <marker> is the value of --name-marker or "pid<pid>", and its arguments go
// to argv-<marker>.json, so the test can prove that the first message never reached the command line.
// Refuses to run outside a .test-profile folder.
"use strict";
const fs = require("fs"),
  path = require("path");
const root = process.env.CHILLI_CLAUDE_PROJECTS;
if (!root || !/\.test-profile[\\/]/i.test(root)) {
  console.log("fake-claude-echo: CHILLI_CLAUDE_PROJECTS must point into a .test-profile folder");
  process.exit(2);
}
fs.mkdirSync(root, { recursive: true });
const marker = "pid" + process.pid;
fs.writeFileSync(
  path.join(root, "argv-" + marker + ".json"),
  JSON.stringify({ argv: process.argv.slice(2), cwd: process.cwd() }),
);
const out = path.join(root, "received-" + marker + ".bin");
fs.writeFileSync(out, Buffer.alloc(0));
process.stdout.write("\x1b[?2004h fake claude ready\r\n> ");
if (process.stdin.isTTY) process.stdin.setRawMode(true);
process.stdin.on("data", d => {
  fs.appendFileSync(out, d);
  if (d.includes(0x03)) process.exit(0);
});
setTimeout(() => process.exit(0), 10 * 60 * 1000);
