// The test drive of the real Mac app, shared by tests/test-mac-app-*.js: a hidden window of a test build with a profile, a home
// folder and a data folder of its own. It takes page scripts and real mouse and key events through app-mac/MacTest.cs.
//   CHILLI_TEST_BUILD=1 scripts/build-mac.sh <folder>
//   node scripts/run-window-tests-mac.js "<folder>/Chilli Terminal.app"
// Nothing of an installed Chilli is reached: the profile has its own pipes and folders, and no CHILLI_* variable is passed on.
"use strict";
const fs = require("fs"),
  os = require("os"),
  path = require("path"),
  cp = require("child_process");

const sleep = ms => new Promise(r => setTimeout(r, ms));
const START_MS = 60000,
  ANSWER_MS = 20000,
  POLL_MS = 100;

// macOS virtual key codes and the character each key gives
const KEYCODES = {
  a: 0,
  s: 1,
  d: 2,
  f: 3,
  h: 4,
  g: 5,
  z: 6,
  x: 7,
  c: 8,
  v: 9,
  b: 11,
  q: 12,
  w: 13,
  e: 14,
  r: 15,
  y: 16,
  t: 17,
  1: 18,
  2: 19,
  3: 20,
  4: 21,
  6: 22,
  5: 23,
  "=": 24,
  9: 25,
  7: 26,
  "-": 27,
  8: 28,
  0: 29,
  "]": 30,
  o: 31,
  u: 32,
  "[": 33,
  i: 34,
  p: 35,
  l: 37,
  j: 38,
  "'": 39,
  k: 40,
  ";": 41,
  "\\": 42,
  ",": 43,
  "/": 44,
  n: 45,
  m: 46,
  ".": 47,
  " ": 49,
  "`": 50,
};
const NAMED = {
  enter: [36, "\r"],
  tab: [48, "\t"],
  backspace: [51, "\x7f"],
  escape: [53, "\x1b"],
  left: [123, "\uf702"],
  right: [124, "\uf703"],
  down: [125, "\uf701"],
  up: [126, "\uf700"],
  f1: [122, "\uf704"],
};
const SHIFTED = '~!@#$%^&*()_+{}|:"<>?',
  PLAIN = "`1234567890-=[]\\;',./";

// area = the name in the output; options: config (config.json before the first start), args, size
function create(area, options = {}) {
  const app = process.argv[2];
  if (process.platform !== "darwin" || !app) {
    console.log("skipped: needs a Mac and the test build of the app");
    process.exit(0);
  }
  const program = path.join(app, "Contents/MacOS/Chilli"),
    cliProgram = path.join(app, "Contents/Resources/bin/chilli-cli");
  // short on purpose: the sockets of a profile are below this folder, and their path may hold 103 bytes
  const top = fs.realpathSync(fs.mkdtempSync("/tmp/ce-")),
    profile = ("e2e" + area.replace(/[^a-z]/g, "").slice(0, 7) + (process.pid % 100000)).slice(0, 16),
    root = path.join(top, ".test-profile", profile),
    data = path.join(root, "data"),
    roaming = path.join(data, "roaming"),
    local = path.join(data, "local"),
    drive = path.join(root, "drive"),
    work = path.join(root, "work folder"), // a space on purpose
    home = path.join(root, "home"),
    projects = path.join(root, "claude-projects");
  for (const d of [roaming, drive, work, home, projects]) fs.mkdirSync(d, { recursive: true });
  // the prompt stays the one macOS gives: Chilli has to know it when it looks whether a session is idle
  fs.writeFileSync(path.join(home, ".zshrc"), "unsetopt beep\n");
  fs.writeFileSync(path.join(home, ".gitconfig"), "[user]\n\tname = Test\n\temail = test@example.invalid\n");
  if (options.config)
    fs.writeFileSync(
      path.join(roaming, "config.json"),
      JSON.stringify({ prompt: { style: "off" }, ...options.config }, null, 1),
    );

  // only what a shell needs: no variable of the Chilli or the agent that runs the test
  const env = {
    HOME: home,
    USER: os.userInfo().username,
    LOGNAME: os.userInfo().username,
    SHELL: "/bin/zsh",
    LANG: "en_US.UTF-8",
    TMPDIR: os.tmpdir(),
    PATH: [path.dirname(process.execPath), "/usr/bin", "/bin", "/usr/sbin", "/sbin"].join(":"),
    CHILLI_PROFILE: profile,
    CHILLI_DATA_DIR: data,
    CHILLI_TEST_HIDDEN: "1",
    CHILLI_TEST_DRIVE: drive,
    CHILLI_TEST_OPENLOG: path.join(root, "opened.txt"),
    CHILLI_CLAUDE_PROJECTS: projects,
    ...options.env,
  };

  let count = 0,
    bad = 0,
    calls = 0,
    win = null,
    consoleErrors = [];
  const cleanups = [];

  function ok(name, good, more) {
    count++;
    if (!good) bad++;
    const note = good || more === undefined ? "" : "  " + String(JSON.stringify(more)).slice(0, 700);
    console.log((good ? "PASS " : "FAIL ") + area + ": " + name + note);
    return !!good;
  }
  // one scenario: when it throws, that is one failure and the next one still runs
  async function step(name, fn) {
    try {
      await fn();
    } catch (e) {
      ok(name + " ran to its end", false, String(e.stack || e));
    }
  }

  // ---- the drive ----
  async function send(command, ms = ANSWER_MS) {
    const f = path.join(drive, String(++calls).padStart(6, "0"));
    fs.writeFileSync(f + ".tmp", command);
    fs.renameSync(f + ".tmp", f + ".js");
    for (const end = Date.now() + ms; Date.now() < end; await sleep(20)) {
      if (!fs.existsSync(f + ".json")) continue;
      const r = JSON.parse(fs.readFileSync(f + ".json", "utf8"));
      fs.rmSync(f + ".json");
      if (r && r.error) throw new Error(command.slice(0, 120) + ": " + r.error);
      return r;
    }
    throw new Error("no answer from the window: " + command.slice(0, 120));
  }
  const ev = js => send(js);
  // waits until the expression gives something; null when it did not within the limit
  async function until(js, ms = 15000) {
    for (const end = Date.now() + ms; ; await sleep(POLL_MS)) {
      const r = await ev(js).catch(() => null);
      if (r) return r;
      if (Date.now() > end) return null;
    }
  }
  async function waitFor(fn, ms = 15000) {
    for (const end = Date.now() + ms; ; await sleep(POLL_MS)) {
      const r = await fn();
      if (r) return r;
      if (Date.now() > end) return r;
    }
  }
  // an async expression of the page, with its value
  async function evAsync(js, ms = 20000) {
    const key = "__r" + ++calls;
    await ev(
      `((${js}).then(v=>{window.${key}={v:v===undefined?null:v}},e=>{window.${key}={e:String(e&&e.message||e)}}),true)`,
    );
    const r = await until(`window.${key}`, ms);
    if (!r) throw new Error("no result: " + js.slice(0, 120));
    if (r.e) throw new Error(r.e);
    return r.v;
  }

  // a real key event, "cmd+shift+p", "enter", "a"
  async function key(combo) {
    const parts = combo === "+" ? ["+"] : combo.split("+");
    let name = parts.pop();
    const mods = new Set(parts);
    let code, ch;
    if (NAMED[name]) [code, ch] = NAMED[name];
    else {
      const at = SHIFTED.indexOf(name);
      if (at >= 0) {
        mods.add("shift");
        ch = name;
        name = PLAIN[at];
      } else {
        if (/^[A-Z]$/.test(name)) mods.add("shift");
        ch = mods.has("shift") ? name.toUpperCase() : name;
        name = name.toLowerCase();
      }
      code = KEYCODES[name];
      if (code === undefined) {
        code = 0; // a letter of another script: the character is what counts
        ch = name;
      }
    }
    const text = [...ch].map(c => "\\u" + c.charCodeAt(0).toString(16).padStart(4, "0")).join("");
    return send(`KEY ${code} ${text} ${[...mods].join(",")}`);
  }
  async function type(text) {
    for (const c of text) await key(c === "\n" || c === "\r" ? "enter" : c);
  }
  // the middle of an element, once it is there and can be hit
  const spot = expr =>
    `(()=>{const e=${expr};if(!e)return null;e.scrollIntoView({block:"nearest",inline:"nearest"});const r=e.getBoundingClientRect();` +
    `if(!r.width||!r.height)return null;const x=r.left+r.width/2,y=r.top+r.height/2,h=document.elementFromPoint(x,y);` +
    `return h&&(e===h||e.contains(h)||h.contains(e))?{x,y}:null})()`;
  // a real mouse click; expr is page code that gives the element
  async function click(expr, { right = false, ms = 10000 } = {}) {
    const p = await until(spot(expr), ms);
    if (!p) throw new Error("nothing to click: " + expr.slice(0, 160));
    await send(`CLICK ${p.x} ${p.y}${right ? " right" : ""}`);
  }
  const button = (within, label) =>
    `[...document.querySelectorAll(${JSON.stringify(within + " button")})].find(b=>b.textContent.trim()===${JSON.stringify(label)}&&!b.disabled)`;

  // ---- terminals ----
  const screen = id =>
    ev(
      `(()=>{const t=byId[${id}];if(!t)return "";const b=t.term.buffer.active;let s="";for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l)s+=l.translateToString(true)+(b.getLine(i+1)&&b.getLine(i+1).isWrapped?"":"\\n")}return s.trimEnd()})()`,
    );
  const put = (id, text) => ev(`(post("I${id}\\n"+${JSON.stringify(text)}),true)`);
  async function sees(id, what, ms = 20000) {
    const found = await waitFor(async () => {
      const s = await screen(id);
      return (what instanceof RegExp ? what.test(s) : s.includes(what)) && s;
    }, ms);
    return found || false;
  }
  // a prompt of the shell in this session
  const prompt = (id, ms) => sees(id, /[%#❯\ue0b0] *$/, ms);
  async function newShell(cwd = work) {
    const id = await ev(
      `(()=>{const t=newTab("shell",{cwd:${JSON.stringify(cwd)}});activate(t);termFocus();return t.id})()`,
    );
    if (!(await prompt(id))) throw new Error("no shell prompt in session " + id);
    return id;
  }

  // ---- the program ----
  async function start(args = ["--cwd", work]) {
    for (const f of fs.readdirSync(drive)) fs.rmSync(path.join(drive, f));
    win = cp.spawn(program, args, { env, stdio: ["ignore", "pipe", "pipe"], windowsHide: true });
    const log = d => fs.appendFileSync(path.join(root, "window.log"), d);
    win.stdout.on("data", log);
    win.stderr.on("data", log);
    const ready = await until("typeof tabs==='object'&&typeof tabsReady!=='undefined'&&tabsReady&&!!CFG", START_MS);
    if (!ready) throw new Error("the window did not start");
    await ev(
      `(()=>{window.__errs=[];const c=console.error.bind(console);console.error=(...a)=>{window.__errs.push(a.map(String).join(" ").slice(0,300));c(...a)};return true})()`,
    );
  }
  const running = () => !!win && win.exitCode === null && win.signalCode === null;
  async function collectConsole() {
    if (running()) consoleErrors.push(...(await ev("window.__errs||[]").catch(() => [])));
  }
  // closes the window as the red button does; the session host stays
  async function close() {
    if (!running()) return true;
    await collectConsole();
    const ended = new Promise(r => win.once("exit", r));
    await send("CLOSE").catch(() => {});
    await Promise.race([ended, sleep(10000)]);
    const gone = !running();
    if (!gone) win.kill("SIGKILL");
    return gone;
  }
  // the session host of this test and nothing else: it is the program that holds the lock file in our own data folder
  function hostPids() {
    const lock = path.join(local, "run", "host.lock");
    if (!fs.existsSync(lock)) return [];
    const r = cp.spawnSync("/usr/sbin/lsof", ["-t", lock], { encoding: "utf8", windowsHide: true });
    return (r.stdout || "").split("\n").filter(Boolean).map(Number);
  }

  // chilli-cli of the test build against this profile
  function cli(args, more = {}) {
    return new Promise(resolve => {
      cp.execFile(
        cliProgram,
        args,
        { env: { ...env, ...more }, cwd: work, timeout: 40000, maxBuffer: 1 << 24, windowsHide: true },
        (e, stdout, stderr) =>
          resolve({ code: e ? (typeof e.code === "number" ? e.code : -1) : 0, out: (stdout + stderr).trim() }),
      );
    });
  }

  const errorLog = () => {
    const f = path.join(local, "logs", "errors.log");
    return fs.existsSync(f) ? fs.readFileSync(f, "utf8").trim() : "";
  };

  async function run(main) {
    let ran = false;
    const finish = async () => {
      if (ran) return;
      ran = true;
      for (const f of cleanups) await f();
      await close().catch(() => {});
      for (const pid of hostPids())
        try {
          process.kill(pid);
        } catch {
          // it ended by itself
        }
      await waitFor(async () => !hostPids().length, 8000);
      ok("no page error and no program error was logged", !errorLog() && !consoleErrors.length, [
        errorLog().slice(-600),
        consoleErrors.slice(0, 5),
      ]);
      console.log(area + ": " + (count - bad) + "/" + count + " passed" + (bad ? "  (kept: " + top + ")" : ""));
      // a program that is just ending may still write there
      if (!bad) fs.rmSync(top, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 });
      process.exit(bad ? 1 : 0);
    };
    for (const signal of ["SIGINT", "SIGTERM"]) process.on(signal, () => finish());
    try {
      await main();
    } catch (e) {
      ok("the test ran to its end", false, String(e.stack || e));
    }
    await finish();
  }

  return {
    app,
    program,
    env,
    profile,
    root,
    data,
    roaming,
    local,
    work,
    home,
    projects,
    ok,
    step,
    run,
    cleanups,
    send,
    ev,
    evAsync,
    until,
    waitFor,
    sleep,
    key,
    type,
    click,
    button,
    screen,
    sees,
    put,
    prompt,
    newShell,
    start,
    close,
    running,
    hostPids,
    cli,
    errorLog,
  };
}

// A copy of Node under the name of an agent. Some builds of Node (Homebrew's new ones) keep their code in a library beside
// the program, which they look for in ../lib.
function copyNode(to) {
  const real = fs.realpathSync(process.execPath),
    from = path.join(path.dirname(real), "..", "lib"),
    lib = path.join(path.dirname(to), "..", "lib");
  fs.copyFileSync(real, to);
  fs.chmodSync(to, 0o755);
  const parts = fs.existsSync(from) ? fs.readdirSync(from).filter(f => /^libnode\..*dylib$/.test(f)) : [];
  if (parts.length) fs.mkdirSync(lib, { recursive: true });
  for (const f of parts) {
    fs.rmSync(path.join(lib, f), { force: true }); // Homebrew's file is read-only, and so is a copy made before
    fs.copyFileSync(path.join(from, f), path.join(lib, f));
  }
}

module.exports = { create, copyNode };
