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
const roaming = path.join(root, "data", "roaming");
for (const d of [drive, work, roaming]) fs.mkdirSync(d, { recursive: true });
// no real Claude: a Claude tab of this test starts a program that does nothing
fs.writeFileSync(path.join(roaming, "config.json"), JSON.stringify({ claude: { command: "/usr/bin/true" } }));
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
const SCREEN =
  "(()=>{const b=active.term.buffer.active;let s='';for(let i=0;i<b.length;i++)s+=b.getLine(i).translateToString(true)+'\\n';return s})()";
const type = (id, line) => ev(`(post('I'+${id}+'\\n'+${JSON.stringify(line + "\r")}),1)`);
const sids = () => {
  const f = path.join(roaming, "sids.json");
  return fs.existsSync(f) ? JSON.parse(fs.readFileSync(f, "utf8")) : {};
};
async function start() {
  win = cp.spawn(path.join(app, "Contents/MacOS/Chilli"), ["--cwd", work], {
    env,
    stdio: "inherit",
    windowsHide: true,
  });
  if (!(await until("tabs.length&&active&&active.id", 60000))) throw new Error("the window did not start");
  await sleep(2000);
}
async function stop() {
  if (!win || win.exitCode !== null) return;
  const ended = new Promise(r => win.once("exit", r));
  await ev("CLOSE").catch(() => {});
  await Promise.race([ended, sleep(8000)]);
  if (win.exitCode === null) win.kill();
}
const errors = () => {
  const f = path.join(root, "data", "local", "logs", "errors.log");
  return fs.existsSync(f) ? fs.readFileSync(f, "utf8") : "";
};

const end = async () => {
  const pid = await ev("WEBPID");
  await ev("(window.before=1,1)");
  process.kill(pid, "SIGKILL");
};
const back = () => until("!window.before&&tabs.length&&active&&active.id", 20000);
async function main() {
  await start();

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

  // ---- a page loaded again while much output was not confirmed: the terminal goes on ----
  await ev("(active.term.write=()=>{},1)"); // this page confirms nothing any more
  await type("active.id", "head -c 1500000 /dev/zero | tr '\\0' a; echo; echo END-$((1+1))");
  await sleep(2500);
  await end();
  await back();
  ok(
    "after the page was loaded again the output goes on",
    await until(SCREEN + ".includes('END-2')"),
    (await ev(SCREEN)).slice(-200),
  );

  // ---- the id of a conversation goes with its tab ----
  const first = await ev("active.id");
  const claude = await ev("newTab('claude').id");
  for (let i = 0; i < 50 && !sids()[claude]; i++) await sleep(200);
  ok("a Claude tab has a conversation id", !!sids()[claude], sids());
  await ev(`(closeTab(byId[${claude}]),1)`);
  await sleep(1000);
  ok("closing it forgets the id", !sids()[claude], sids());

  // ---- tabs that cannot be saved ----
  const saved = path.join(roaming, "tabs.json");
  fs.rmSync(saved, { force: true });
  fs.mkdirSync(path.join(saved, "in-the-way"), { recursive: true });
  await ev(`(J({t:'savetabs',list:[{id:${first},kind:'shell',cwd:'',name:'other'}]}),1)`);
  ok(
    "it says that the tabs were not saved",
    await until("/Could not save your open tabs/.test($('#toast').textContent)", 5000),
  );
  ok("and logs it", /save tabs: /.test(errors()), errors());
  fs.rmSync(saved, { recursive: true });

  // ---- sessions that end while no window is open ----
  const failed = await ev("newTab('shell').id"),
    fine = await ev("newTab('shell').id");
  await sleep(2000);
  await type(failed, "echo GONE-$((40+2)); sleep 3; exit 3");
  await type(fine, "sleep 3; exit 0");
  await sleep(500);
  await stop();
  await sleep(5000);
  await start();
  ok(
    "one that failed has its tab, marked as ended",
    await until(`byId[${failed}]&&byId[${failed}].ended&&byId[${failed}].code===3`),
  );
  await ev(`(activate(byId[${failed}]),1)`);
  ok(
    "with what it printed and its end",
    await until(`(s=>s.includes('GONE-42')&&s.includes('exited with code 3'))(${SCREEN})`, 5000),
    await ev(SCREEN),
  );
  // (its number may be the one of the tab that this start opens for --cwd)
  ok(
    "one that ended well is gone",
    await ev(`!tabs.some(t=>t.ended&&t.id!==${failed})`),
    await ev("tabs.map(t=>[t.id,t.ended,t.code])"),
  );

  // ---- the same when the window only lost the host for a while ----
  const lost = await ev("newTab('shell').id");
  await sleep(1500);
  // it lives on in the host here, so it must not draw its prompt again over the line that the test looks for
  await type(lost, "sleep 600");
  await sleep(500);
  await ev(
    `(route({t:'sessions',reconnect:true,saved:[],list:tabs.map(t=>({id:t.id,alive:t.id!==${lost}&&!t.ended,code:t.id===${lost}?7:3}))}),1)`,
  );
  ok("its end is shown and it is not started again", await until(`byId[${lost}].ended&&byId[${lost}].code===7`, 5000));
  await ev(`(activate(byId[${lost}]),1)`);
  ok("with the line about the end", await until(SCREEN + ".includes('exited with code 7')", 5000), await ev(SCREEN));
  await ev(`(closeTab(byId[${lost}]),closeTab(byId[${failed}]),activate(byId[${first}]),1)`);
  await sleep(1000);

  // ---- the page's own process ends ----
  await ev("(J({t:'dirty',n:1}),1)");
  await end();
  ok("the page comes back with its session", await back());
  ok("and it is logged", /page engine: ended/.test(errors()), errors());
  ok(
    "lost editor changes are said",
    await until("/not saved are lost/.test($('#toast').textContent)", 5000),
    await ev("$('#toast').textContent"),
  );
  for (let i = 0; i < 2; i++) {
    await sleep(1500);
    await end();
    await back();
  }
  await sleep(1500);
  await end();
  await sleep(4000);
  ok("a page that ends again and again is not loaded for ever", /not loaded again/.test(errors()), errors());
}

main()
  .catch(e => ok("the test ran to its end", false, String(e.stack || e)))
  .finally(async () => {
    await stop();
    // the session host of this test, and nothing else: it runs from the build under test or from a copy in the data of this test
    for (const place of [app + "/Contents/MacOS/Chilli", path.join(root, "data") + "/.*/Chilli"]) {
      const found = cp.spawnSync("pgrep", ["-f", place + " --daemon"], { windowsHide: true }).stdout.toString();
      for (const id of found.split("\n").filter(Boolean)) process.kill(Number(id));
    }
    console.log(count - bad + "/" + count + " passed");
    process.exit(bad ? 1 : 0);
  });
