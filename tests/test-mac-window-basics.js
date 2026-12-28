// The window of the real Mac app, in a window that nobody sees and with data of its own: what macOS does differently from
// Windows and has to be made good by the program.
//   CHILLI_TEST_BUILD=1 scripts/build-mac.sh <folder>
//   node tests/test-mac-window-basics.js "<folder>/Chilli Terminal.app"
// The clipboard of the user is not touched.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const app = process.argv[2];
if (process.platform !== "darwin" || !app) {
  console.log("skipped: needs a Mac and the test build of the app");
  process.exit(0);
}

// short: the sockets of the profile are below it, and a longer path would put them into the home folder
const root = fs.realpathSync(fs.mkdtempSync("/tmp/cm-")),
  drive = path.join(root, "drive"),
  work = path.join(root, "work");
for (const d of [drive, work]) fs.mkdirSync(d);
// nothing of a Chilli that the test is started from
const env = {
  ...Object.fromEntries(Object.entries(process.env).filter(([k]) => !k.startsWith("CHILLI_"))),
  CHILLI_PROFILE: "macapp",
  CHILLI_DATA_DIR: path.join(root, "data"),
  CHILLI_TEST_HIDDEN: "1",
  CHILLI_TEST_DRIVE: drive,
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
let bad = 0,
  count = 0,
  calls = 0,
  win;
function ok(name, good, more) {
  count++;
  if (!good) bad++;
  console.log((good ? "PASS " : "FAIL ") + name + (good || more === undefined ? "" : "  " + JSON.stringify(more)));
}
async function ev(js) {
  const f = path.join(drive, String(++calls).padStart(5, "0"));
  fs.writeFileSync(f + ".tmp", js);
  fs.renameSync(f + ".tmp", f + ".js");
  for (let i = 0; i < 200; i++) {
    if (fs.existsSync(f + ".json")) {
      const r = JSON.parse(fs.readFileSync(f + ".json", "utf8"));
      if (r && r.error) throw new Error(js.slice(0, 80) + ": " + r.error);
      return r;
    }
    await sleep(50);
  }
  throw new Error("no answer from the window: " + js.slice(0, 80));
}
async function until(js, ms = 20000) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(200)) {
    const r = await ev(js).catch(() => null);
    if (r) return r;
  }
  return null;
}
const errors = () => {
  const f = path.join(root, "data", "local", "logs", "errors.log");
  return fs.existsSync(f) ? fs.readFileSync(f, "utf8") : "";
};

async function main() {
  win = cp.spawn(path.join(app, "Contents/MacOS/Chilli"), ["--cwd", work], {
    env,
    stdio: "inherit",
    windowsHide: true,
  });
  if (!(await until("tabs.length&&active&&active.id", 60000))) throw new Error("the window did not start");
  await sleep(2000);

  // ---- a text field has Undo, which macOS only offers through the menu bar ----
  await ev(
    "(()=>{const i=document.createElement('input');i.id='probe';document.body.appendChild(i);i.focus();document.execCommand('insertText',false,'typed');return 1})()",
  );
  await ev("KEY 6 z cmd");
  ok("Cmd+Z takes back what was typed in a text field", await until("probe.value===''", 5000), await ev("probe.value"));
  await ev("(probe.remove(),active.term.focus(),1)");

  // ---- Cmd+W closes what is in front, not the session behind it ----
  const settingsOpen = "!!document.querySelector('#set.on')";
  await ev("(store.set('noConfirmClose',true),openSettings(),1)");
  ok("Settings are open", await until(settingsOpen, 5000));
  await ev("MENU closeTab");
  ok("Cmd+W closes Settings", await until("!document.querySelector('#set.on')", 5000));
  await sleep(500);
  ok("and the session is still there", await ev("tabs.length===1&&!active.ended"));
  await ev("(choose('Question','Text',[['Cancel',null],['Go',null]]),1)");
  await ev("MENU closeTab");
  await sleep(500);
  ok("Cmd+W leaves a question and the session alone", await ev("!!document.querySelector('#cfm')&&tabs.length===1"));
  ok(
    "a question is a dialog for VoiceOver",
    await ev("!!document.querySelector('#cfm [role=alertdialog][aria-labelledby]')"),
  );
  await ev("(document.querySelector('#cfm button').click(),1)");

  // ---- Cmd+G is "find next" while the search is open ----
  await ev("(openFind(),window.steps=0,window.realStep=findStep,window.findStep=()=>steps++,1)");
  await ev("MENU richInput");
  ok("Cmd+G finds the next match", await until("steps===1", 5000));
  await ev("(window.findStep=realStep,closeOverlays(),1)");

  // ---- errors that nothing catches: the window goes on, says so and logs them ----
  for (const how of ["timer", "call", "async"]) {
    await ev("THROW " + how);
    await sleep(500);
    ok("uncaught error (" + how + "): the window still answers", (await ev("1+1")) === 2);
  }
  ok("it says so on the screen", /Something in Chilli went wrong/.test(await ev("$('#toast').textContent")));
  ok(
    "and in the log, without the message of the error",
    (errors().match(/InvalidOperationException/g) || []).length === 3,
    errors(),
  );
  await ev("(setTimeout(()=>combo(null),0),1)");
  await sleep(1000);
  ok("an error of the page is logged with its place", /page: TypeError\n\s+keys\.js:\d+:\d+/.test(errors()), errors());

  // ---- the page's own process ends ----
  const pid = await ev("WEBPID");
  await ev("(window.before=1,1)");
  process.kill(pid, "SIGKILL");
  ok("the page comes back with its session", await until("!window.before&&tabs.length&&active&&active.id"));
  ok("and it is logged", /page engine: ended/.test(errors()), errors());
}

main()
  .catch(e => ok("the test ran to its end", false, String(e.stack || e)))
  .finally(async () => {
    if (win && win.exitCode === null) {
      const ended = new Promise(r => win.once("exit", r));
      await ev("CLOSE").catch(() => {});
      await Promise.race([ended, sleep(8000)]);
      if (win.exitCode === null) win.kill();
    }
    // the session host of this test, and nothing else: it runs from the build under test or from a copy in the data of this test
    for (const place of [app + "/Contents/MacOS/Chilli", path.join(root, "data") + "/.*/Chilli"]) {
      const found = cp.spawnSync("pgrep", ["-f", place + " --daemon"], { windowsHide: true }).stdout.toString();
      for (const id of found.split("\n").filter(Boolean)) process.kill(Number(id));
    }
    console.log(count - bad + "/" + count + " passed");
    process.exit(bad ? 1 : 0);
  });
