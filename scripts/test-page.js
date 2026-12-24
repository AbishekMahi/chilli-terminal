// Runs every page test that needs no window: node scripts/test-page.js [name]
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");
const { spawn } = require("child_process");

const DIR = path.join(__dirname, "..", "tests");
const TIME_LIMIT_MS = 120000;
// these drive a real window or a finished program and have their own scripts
const needsWindow = name =>
  /require\("\.\/(cdp|test-profile)/.test(fs.readFileSync(path.join(DIR, name), "utf8")) ||
  /-(setup-quiet|window-runner)\.js$/.test(name);

const only = process.argv[2] || "";
const waiting = fs
  .readdirSync(DIR)
  .filter(name => /^test-.*\.js$/.test(name) && name.includes(only) && !needsWindow(name));
const failed = [];
let running = 0;

function next() {
  while (running < Math.min(6, os.cpus().length) && waiting.length) run(waiting.shift());
  if (running) return;
  console.log(failed.length ? "\nFailed: " + failed.join(", ") : "\nAll page tests passed");
  process.exit(failed.length ? 1 : 0);
}

function run(name) {
  running++;
  let text = "";
  const child = spawn(process.execPath, [path.join(DIR, name)], { timeout: TIME_LIMIT_MS, windowsHide: true });
  child.stdout.on("data", part => (text += part));
  child.stderr.on("data", part => (text += part));
  child.on("close", code => {
    running--;
    const lines = text.trimEnd().split("\n");
    console.log((code ? "FAIL " : "ok   ") + name + "  " + lines[lines.length - 1].trim());
    if (code) {
      failed.push(name);
      console.log(
        lines
          .filter(line => /FAIL|Error/.test(line))
          .slice(0, 12)
          .join("\n"),
      );
    }
    next();
  });
}
next();
