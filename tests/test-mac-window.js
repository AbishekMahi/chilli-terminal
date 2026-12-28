// The preview in the real Mac app, in a window that nobody sees and with data of its own.
//   CHILLI_TEST_BUILD=1 scripts/build-mac.sh <folder>
//   node tests/test-mac-window.js "<folder>/Chilli Terminal.app"
// The app takes page scripts from a folder (app-mac/MacTest.cs). It never reaches an installed Chilli (app/Profile.cs).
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
  work = path.join(root, "work"),
  cookies = path.join(root, "cookies.txt"),
  PORT = 9584,
  SITE = "http://localhost:" + PORT,
  // where the test itself asks the site: it listens on 127.0.0.1 only, and Node 18 takes "localhost" for ::1
  API = "http://127.0.0.1:" + PORT,
  CLI = path.join(app, "Contents/Resources/bin/chilli-cli");
for (const d of [drive, work]) fs.mkdirSync(d);
// nothing of a Chilli that the test is started from
const env = {
  ...Object.fromEntries(Object.entries(process.env).filter(([k]) => !k.startsWith("CHILLI_"))),
  CHILLI_PROFILE: "macwindow",
  CHILLI_DATA_DIR: path.join(root, "data"),
  CHILLI_TEST_HIDDEN: "1",
  CHILLI_TEST_DRIVE: drive,
  CHILLI_TEST_COOKIES: cookies,
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
let bad = 0,
  count = 0,
  win;
function ok(name, good, more) {
  count++;
  if (!good) bad++;
  console.log((good ? "PASS " : "FAIL ") + name + (good || more === undefined ? "" : "  " + JSON.stringify(more)));
}

let calls = 0;
async function ev(js) {
  const f = path.join(drive, String(++calls).padStart(5, "0"));
  fs.writeFileSync(f + ".tmp", js);
  fs.renameSync(f + ".tmp", f + ".js");
  for (let i = 0; i < 400; i++) {
    if (fs.existsSync(f + ".json")) {
      const r = JSON.parse(fs.readFileSync(f + ".json", "utf8"));
      if (r && r.error) throw new Error(js.slice(0, 80) + ": " + r.error);
      return r;
    }
    await sleep(50);
  }
  throw new Error("no answer from the window: " + js.slice(0, 80));
}
async function until(js, ms = 15000) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(200)) {
    const r = await ev(js).catch(() => null);
    if (r) return r;
  }
  return null;
}
const seen = async () => (await fetch(API + "/seen")).json();
async function go(at) {
  await fetch(API + "/reset");
  await ev(`(openPreview(${JSON.stringify(SITE + at)},{typed:true}),true)`);
  for (let i = 0; i < 60; i++) {
    const s = await seen();
    if (s.last.n && s.ls) return s;
    await sleep(200);
  }
  return seen();
}
async function close() {
  await ev("(closeFile(PVP),true)");
  await until("!Preview.isOpen()");
  await sleep(1000);
}
const press = async re => {
  await until(`[...document.querySelectorAll('#cfm button')].some(b=>${re}.test(b.textContent)&&!b.disabled)`, 6000);
  await ev(`([...document.querySelectorAll('#cfm button')].find(b=>${re}.test(b.textContent)).click(),true)`);
};
// a command of an agent, typed into the session, because only a program inside it has its key
async function agent(words) {
  const out = path.join(root, "out-" + ++calls);
  const line = `'${CLI}' preview ${words} > '${out}.tmp' 2>&1; mv '${out}.tmp' '${out}'`;
  await ev(`(post('I'+active.id+'\\n'+${JSON.stringify(line)}+'\\r'),true)`);
  for (let i = 0; i < 200; i++) {
    if (fs.existsSync(out)) return fs.readFileSync(out, "utf8");
    await sleep(100);
  }
  return "no answer";
}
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
  const ended = new Promise(r => win.once("exit", r));
  await ev("CLOSE").catch(() => {});
  await Promise.race([ended, sleep(8000)]);
  if (win.exitCode === null) win.kill();
}

async function main() {
  await start();

  // ---- agents, before anything is signed in ----
  let s = await go("/");
  ok("a page of this Mac opens", s.last.signedIn === false && s.ls === "none", s);
  ok("its state is known", await until("pvHost.open&&!pvHost.loading&&!pvHost.fail"), await ev("pvHost"));
  ok("agents are refused before the yes", !/signed out/i.test(await agent("text")));
  await ev("(J({t:'preview',op:'agent',sid:active.id,on:true,act:true,web:true}),true)");
  await sleep(1500);
  const text = await agent("text");
  ok("an agent reads the page after the yes", /signed out/i.test(text), text.slice(0, 300));
  const sized = await agent("size phone");
  ok("an agent makes it a phone", !/not possible|error|refused/i.test(sized), sized.slice(0, 300));
  await agent("size fit");

  // ---- private, as at the start ----
  s = await go("/login");
  ok("sign in", s.last.signedIn === true, s);
  await close();
  s = await go("/");
  ok("off: closed and opened again = forgotten", s.last.signedIn === false && s.ls === "none", s);

  // ---- imported sign-ins ----
  const line = ["#HttpOnly_localhost", "FALSE", "/", "FALSE", "2000000000", "sid", "import-abc-123"].join("\t");
  const choose = async () => {
    fs.writeFileSync(cookies, "# Netscape HTTP Cookie File\n" + line + "\n");
    await ev("(withSignin().then(S=>S.askImport()),true)");
    await sleep(500);
    if (await ev("[...document.querySelectorAll('#cfm button')].some(b=>/^Choose/.test(b.textContent))"))
      await press("/^Choose/");
    await press("/^Import 1 site/");
  };
  const load = async () => {
    await choose();
    return until("pvHost.imported&&pvHost.open", 12000);
  };
  await fetch(API + "/reset");
  ok("import from a file", await load(), await ev("[document.querySelector('#cfm')?.textContent,pvHost]"));
  for (let i = 0; i < 40 && !(await seen()).last.n; i++) await sleep(200);
  s = await seen();
  ok("the page that the user opened comes back signed in", s.last.signedIn === true, s);
  ok("agents are shut out of it", /signed in/.test(await agent("text")));
  ok(
    "it says to delete the file",
    await until("/delete the file/.test((document.querySelector('.pvmsg')||{}).textContent||'')"),
  );
  await close();
  s = await go("/");
  ok("closed = the imported sign-in is gone", s.last.signedIn === false, s);

  // ---- stay signed in ----
  await ev("(withSignin().then(S=>S.askKeep(true)),true)");
  await sleep(500);
  await press("/Stay signed in/");
  ok(
    "stay signed in goes on",
    await until("pvHost.keep", 20000),
    await ev("[...document.querySelectorAll('.toast')].map(t=>t.textContent)"),
  );
  await until("pvHost.open&&!pvHost.loading");
  s = await go("/login");
  ok("sign in again", s.last.signedIn === true, s);
  await sleep(2000);
  await close();
  s = await go("/");
  ok("on: closed and opened again = still signed in", s.last.signedIn === true && s.ls === "kept", s);

  // kept sign-ins are one set, so importing in one tab takes back the yes for the others
  await ev("(J({t:'preview',op:'agent',sid:active.id,on:true,gen:pvHost.signGen}),true)");
  ok("agents are allowed in the first tab", await until("pvHost.agent", 6000), await ev("pvHost"));
  const first = await ev("Preview.tabs().find(t=>t.on).n");
  await ev("(Preview.newTab(),true)");
  await sleep(500);
  await choose();
  ok(
    "imported in a second tab",
    await until("/^Imported 1 cookie/.test((document.querySelector('.pvmsg')||{}).textContent||'')", 12000),
  );
  await ev(`(Preview.closeTab(Preview.tabs().find(t=>t.on).n),Preview.pickTab(${first}),true)`);
  await sleep(1000);
  ok("and agents are shut out of the first", /signed in/.test(await agent("text")));

  await sleep(1500);
  await stop();
  await start();
  s = await go("/");
  ok("the window was closed and opened = still signed in", s.last.signedIn === true && s.ls === "kept", s);
  await ev("(withSignin().then(S=>S.askKeep(false)),true)");
  await sleep(500);
  // the page loads again by itself, and only this first load tells what was left: it writes a new mark of its own
  await fetch(API + "/reset");
  await press("/Turn off and delete/");
  await until("!pvHost.keep&&!pvHost.busy&&pvHost.open", 20000);
  for (let i = 0; i < 50 && !(await seen()).ls; i++) await sleep(200);
  s = await seen();
  ok("turned off = the sign-in is deleted", s.last.signedIn === false && s.ls === "none", s);
}

const site = cp.spawn(process.execPath, [path.join(__dirname, "login-server.js"), String(PORT)], {
  stdio: "inherit",
  windowsHide: true,
});
main()
  .catch(e => ok("the test ran to its end", false, String(e.stack || e)))
  .finally(async () => {
    if (win && win.exitCode === null) await stop();
    site.kill();
    // the session host of this test, and nothing else: its data folder is in no other command
    const log = path.join(root, "data", "local", "logs");
    if (bad && fs.existsSync(log))
      for (const f of fs.readdirSync(log))
        console.log("--- " + f + "\n" + fs.readFileSync(path.join(log, f), "utf8").slice(-4000));
    // it runs from a copy of the app (app-mac/MacHostCopy.cs); the app it serves is named in its start words
    cp.spawnSync("pkill", ["-f", "--", "--daemon --window=" + fs.realpathSync(app) + "/Contents/MacOS/Chilli"], {
      windowsHide: true,
    });
    console.log(count - bad + "/" + count + " passed");
    process.exit(bad ? 1 : 0);
  });
