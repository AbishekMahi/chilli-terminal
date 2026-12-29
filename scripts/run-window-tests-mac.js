// Runs every test of the real Mac app, one after the other, and prints what passed. It builds nothing:
//   CHILLI_TEST_BUILD=1 scripts/build-mac.sh /tmp/chilli-test      # never install or share this build
//   node scripts/run-window-tests-mac.js "/tmp/chilli-test/Chilli Terminal.app" [names...]
// Names are parts of file names ("cli", "preview"); without any, all run. The windows are never seen, and every test has its
// own profile and data, so an installed Chilli and its sessions are not touched.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");

const TESTS = [
  ["sessions", "test-mac-app-sessions.js"],
  ["files", "test-mac-app-files.js"],
  ["panels", "test-mac-app-panels.js"],
  ["bottom", "test-mac-app-bottom.js"],
  ["style", "test-mac-app-style.js"],
  ["system", "test-mac-app-system.js"],
  ["agents", "test-mac-app-agents.js"],
  ["keys", "test-mac-app-keys.js"],
  ["notes", "test-mac-app-notes.js"],
  ["schedule", "test-mac-app-schedule.js"],
  ["limits", "test-mac-app-limits.js"],
  ["cli", "test-mac-app-cli.js"],
  ["ask", "test-mac-app-ask.js"],
  ["phone", "test-mac-app-phone.js"],
  ["phone-chats", "test-mac-app-phone-chats.js", true], // needs a browser without a window
  ["accounts", "test-mac-app-accounts.js"],
  ["memory", "test-mac-app-memory.js"],
  ["window", "test-mac-window-basics.js"],
  ["default", "test-mac-app-default.js"],
  ["preview", "test-mac-window.js"],
  ["commands", "test-mac-preview-window.js"],
  ["prompt", "test-mac-app-prompt.js"],
  ["thoughts", "test-mac-app-thoughts.js"],
  ["pages", "test-mac-app-pages.js"],
  ["models", "test-mac-app-models.js", true], // true: may skip itself, it needs an engine and models
];
const TIME_LIMIT_MS = 15 * 60000,
  END_MS = 30000;

const [app, ...only] = process.argv.slice(2);
if (process.platform !== "darwin" || !app || !fs.existsSync(path.join(app, "Contents/MacOS/Chilli"))) {
  console.log('use, on a Mac: node scripts/run-window-tests-mac.js "<folder>/Chilli Terminal.app" [names...]');
  process.exit(2);
}
const chosen = only.length ? TESTS.filter(([name]) => only.some(o => name.includes(o))) : TESTS;

// nothing of a Chilli or an agent that this is started from, and a home folder that is not yours
const home = fs.mkdtempSync("/tmp/ch-");
const env = Object.fromEntries(Object.entries(process.env).filter(([k]) => !/^(CHILLI_|CLAUDE|ZDOTDIR)/.test(k)));
env.HOME = home;
env.SHELL = "/bin/zsh";

function run([name, file, maySkip]) {
  return new Promise(resolve => {
    console.log("\n=== " + name + "  (tests/" + file + ")");
    const count = { name, pass: 0, fail: 0, code: 0 };
    let rest = "";
    const child = cp.spawn(process.execPath, [path.join(__dirname, "..", "tests", file), path.resolve(app)], {
      env,
      stdio: ["ignore", "pipe", "pipe"],
      windowsHide: true,
    });
    const take = chunk => {
      const lines = (rest + chunk).split("\n");
      rest = lines.pop();
      for (const line of lines) {
        if (line.startsWith("PASS ")) count.pass++;
        else if (line.startsWith("FAIL ")) count.fail++;
        else if (maySkip && line.startsWith("skipped: needs CHILLI_TEST_ENGINE")) count.skipped = true;
        // the window logs its own lines; only what the test says is shown
        else if (/^\d{4}-\d\d-\d\d \d\d:/.test(line)) continue;
        console.log(line);
      }
    };
    child.stdout.on("data", take);
    child.stderr.on("data", take);
    let hard;
    const limit = setTimeout(() => {
      console.log("FAIL " + name + ": not finished in time");
      count.fail++;
      child.kill("SIGTERM"); // the test ends its window and session host
      hard = setTimeout(() => child.kill("SIGKILL"), END_MS);
    }, TIME_LIMIT_MS);
    child.on("close", code => {
      clearTimeout(limit);
      clearTimeout(hard);
      take("\n");
      // a test that ended badly without saying why is a failure too
      count.code = code === 0 ? 0 : 1;
      if (count.code && !count.fail) count.fail++;
      if (!code && !count.pass && !count.skipped) count.fail++;
      resolve(count);
    });
  });
}

(async () => {
  const results = [];
  for (const test of chosen) results.push(await run(test));
  // a shell that is just ending may still write its history there
  for (let i = 0; i < 5 && fs.existsSync(home); i++)
    try {
      fs.rmSync(home, { recursive: true, force: true });
    } catch {
      await new Promise(r => setTimeout(r, 1000));
    }
  console.log("\n" + "area".padEnd(12) + "passed  failed");
  for (const r of results)
    console.log(
      r.name.padEnd(12) + String(r.pass).padStart(6) + String(r.fail).padStart(8) + (r.skipped ? "  skipped" : ""),
    );
  const sum = k => results.reduce((n, r) => n + r[k], 0);
  console.log("all".padEnd(12) + String(sum("pass")).padStart(6) + String(sum("fail")).padStart(8));
  process.exit(sum("fail") ? 1 : 0);
})();
