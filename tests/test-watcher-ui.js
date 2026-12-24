// The watcher level "Works on its own". Run by scripts/test-watcher.ps1.
// The watcher is the window's first tab (a shell) and chilli-cli runs inside it. One worker asks for "npm test" (allowed), one for
// "node tools/cleanup.js" (not allowed: No, listed, told to find another way). Then the task list is closed and the watcher ends.
// A second run covers a window restart: the session host stays, no powers, Resume with one click.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const { port } = require("./test-profile.js")("watcher");
const cdp = require("./cdp.js");
const arg = k => {
  const i = process.argv.indexOf("--" + k);
  return i > 0 ? process.argv[i + 1] : undefined;
};
const work = arg("work"),
  data = arg("data"),
  cli = arg("cli"),
  shots = arg("shots"),
  exe = process.env.CHILLI_GUARD_EXE;
let pass = 0,
  fail = 0;
const T = (name, ok, info) => {
  if (ok) {
    pass++;
    console.log("PASS " + name);
  } else {
    fail++;
    console.log("FAIL " + name + (info ? "  :: " + String(info).slice(0, 500) : ""));
  }
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
const read = f => (fs.existsSync(f) ? fs.readFileSync(f, "utf8") : "");
const size = (w, h) =>
  cp.spawnSync(
    "powershell",
    [
      "-NoProfile",
      "-File",
      path.join(__dirname, "..", "scripts", "test-window.ps1"),
      "-Exe",
      exe,
      "-Width",
      w,
      "-Height",
      h,
    ].map(String),
    { windowsHide: true },
  );
let c,
  mgr,
  k = 0;
async function run(args, ms = 30000) {
  const name = "o" + ++k,
    o = path.join(work, name + ".txt"),
    code = path.join(work, name + ".code");
  const cmd =
    "& '" +
    cli +
    "' ui " +
    args +
    " --json 2>&1 | Out-File -Encoding utf8 '" +
    o +
    "'; Set-Content -Encoding ascii '" +
    code +
    "' $LASTEXITCODE";
  await c.evaluate(`byId[${mgr}].term.input(${JSON.stringify(cmd + "\r")},true);1`);
  const end = Date.now() + ms;
  while (Date.now() < end && !fs.existsSync(code)) await sleep(200);
  await sleep(150);
  const text = read(o)
    .replace(/^\uFEFF/, "")
    .trim();
  let json = null;
  try {
    json = JSON.parse(text.split(/\r?\n/).find(l => l.startsWith("{")) || "null");
  } catch (e) {}
  return { code: fs.existsSync(code) ? +read(code).trim() : -1, text, json };
}
async function click(find) {
  // a trusted click on the element an expression returns
  const p = await c.evaluate(
    `(()=>{const e=${find};if(!e)return null;e.scrollIntoView({block:"center"});const b=e.getBoundingClientRect();return {x:b.x+b.width/2,y:b.y+b.height/2}})()`,
  );
  if (!p) return false;
  for (const type of ["mousePressed", "mouseReleased"])
    await c.send("Input.dispatchMouseEvent", { type, x: p.x, y: p.y, button: "left", clickCount: 1 });
  return true;
}
const btn = t => `[...document.querySelectorAll("#wov button")].find(b=>b.textContent===${JSON.stringify(t)})`;
const panel = async () => {
  await c.evaluate(`watcherPanel();1`);
  await sleep(400);
  return c.evaluate(`(document.querySelector("#wov")||{}).innerText||""`);
};
const shot = async n => {
  if (shots) {
    fs.mkdirSync(shots, { recursive: true });
    await c.shot(path.join(shots, n));
  }
};
const start = (name, tasks) =>
  c.evaluate(
    `new Promise(res=>uiAgentTicket("watcher",n=>{J({t:"watcherStart",nonce:n,root:${mgr},name:"${name}",autonomy:"unattended",ack:true,dry:false,scopeMode:"chosen",scope:[],roots:[${JSON.stringify(work)}],unticked:[],hours:72,maxOps:2000,workers:2,share:false,tasks:${JSON.stringify(tasks)},message:"You are the watcher (auto smoke)."});res(1)}))`,
  );
async function connect() {
  for (let i = 0; i < 40; i++) {
    try {
      c = await cdp.connect(port);
      break;
    } catch (e) {
      await sleep(1000);
    }
  }
  mgr = null;
  for (let i = 0; i < 60 && !mgr; i++) {
    mgr = await c.evaluate(
      `typeof tabs!=="undefined"&&tabs.length&&!tabs[0].replay&&tabs[0].term&&tabs[0].term.buffer.active.length>1?tabs[0].id:null`,
    );
    if (!mgr) await sleep(500);
  }
}
(async () => {
  await connect();
  T("the watcher tab (first shell tab) is up", !!mgr);
  await sleep(2500);
  const A_DIR = path.join(work, "a"),
    B_DIR = path.join(work, "b");
  for (const [d, m] of [
    [A_DIR, "cmd:npm test"],
    [B_DIR, "cmd:node tools/cleanup.js"],
  ]) {
    fs.mkdirSync(path.join(d, ".git"), { recursive: true });
    fs.writeFileSync(path.join(d, "fake-mode.txt"), m);
  }
  // The form
  const form =
    await c.evaluate(`(async()=>{watcherStartForm();for(let i=0;i<40&&!document.querySelector("#wAut");i++)await new Promise(r=>setTimeout(r,100));const a=document.querySelector("#wAut"),own=document.querySelector("#wOwn"),nums=()=>[...document.querySelectorAll("#wov input[type=number]")].map(x=>x.max).join();
    const o={def:a.value,hid:own.style.display,m0:nums()};a.value="unattended";a.onchange();o.show=own.style.display;o.m1=nums();o.ack=[document.querySelector("#wAck").checked,document.querySelector("#wAck").parentNode.style.display];o.warn=document.querySelector("#wov .warn").textContent;o.scope=document.querySelectorAll("#wov select")[1].value;a.value="report";a.onchange();o.back=nums();a.value="unattended";a.onchange();document.querySelectorAll("#wov textarea").forEach(x=>{if(/^[A-Z]:\\\\/.test(x.value))x.value="C:\\\\work\\\\demo"});a.scrollIntoView({block:"center"});return o})()`);
  T(
    'form: report-only stays the default; worker settings only for "Works on its own"',
    form.def === "report" && form.hid === "none" && form.show === "",
    JSON.stringify(form),
  );
  T(
    "form: 72 h / 20000 actions only for that level, scope = its own workers, plain warning",
    form.m0 === "24,5000" &&
      form.m1 === "72,20000" &&
      form.back === "24,5000" &&
      form.scope === "own" &&
      /answered? No|gets No/.test(form.warn),
    JSON.stringify(form),
  );
  T(
    "form: the sentence about changed code is there and not ticked",
    form.ack && form.ack[0] === false && form.ack[1] === "" && /Changed code can run/.test(form.warn),
    JSON.stringify(form),
  );
  await c.evaluate(
    `new Promise(res=>uiAgentTicket("watcher",n=>{J({t:"watcherStart",nonce:n,root:${mgr},name:"noack",autonomy:"unattended",dry:false,scopeMode:"chosen",scope:[],roots:[${JSON.stringify(work)}],unticked:[],hours:1,maxOps:100,workers:1,share:false,tasks:[],message:"x"});res(1)}))`,
  );
  await sleep(800);
  let r0 = await run("watcher-info");
  T("without the tick the run does not start", r0.code === 3, r0.text);
  await sleep(300);
  await shot("form-1440.png");
  await c.evaluate(`document.querySelector("#wov").remove();1`);
  // Run 1: two workers, one yes, one no, list finished, ends itself
  await start("auto", [
    { title: "Run the tests in a", check: "npm test passes" },
    { title: "Clean up b", check: "result OK in the output" },
  ]);
  await sleep(1000);
  let r = await run("watcher-info");
  T(
    "watcher-info: level unattended, 72 h, at most 2 workers",
    r.json &&
      r.json.data.watcher.autonomy === "unattended" &&
      r.json.data.watcher.minutesLeft > 71 * 60 &&
      r.json.data.watcher.maxWorkers === 2,
    r.text,
  );
  r = await run("tasks");
  T(
    "tasks: both tasks from the form are in the list",
    r.json && r.json.data.open === 2 && r.json.data.tasks[0].doneWhen === "npm test passes",
    r.text,
  );
  await run("task-set 1 --status doing");
  r = await run("new --kind claude --cwd '" + A_DIR + "' --message 'run the tests'");
  const A = r.json && r.json.ok && r.json.data.newSession;
  T("worker A started", !!A, r.text);
  r = await run("new --kind claude --cwd '" + A_DIR + "'");
  T("a second worker in the same git folder is refused", r.code === 3 && /git folder/.test(r.text), r.text);
  await run("task-set 2 --status doing");
  r = await run("new --kind claude --cwd '" + B_DIR + "' --message 'clean up'");
  const B = r.json && r.json.ok && r.json.data.newSession;
  T("worker B started (both run at once)", !!B, r.text);
  r = await run("new --kind claude --cwd '" + work + "'");
  T("a third worker is refused (limit 2)", r.code === 3 && /at most 2/.test(r.text), r.text);
  await run("wait " + A + " --until asking --timeout 60", 70000);
  r = await run("prompt " + A);
  const HA = r.json && r.json.data.promptHash;
  r = await run("answer " + A + " yes --prompt-hash " + HA);
  T("safe question (npm test): answered yes by itself", r.code === 0 && r.json.data.option === 1, r.text);
  await run("wait " + B + " --until asking --timeout 60", 70000);
  r = await run("prompt " + B);
  const HB = r.json && r.json.data.promptHash;
  r = await run("answer " + B + " yes --prompt-hash " + HB);
  T(
    "risky question: the watcher asked for yes, Chilli answered No",
    r.code === 3 && /answered NO/.test(r.text),
    r.text,
  );
  T(
    "no Approve box is shown (nobody is there)",
    await c.evaluate(`!NeedsYou.list().some(e=>e.buttons&&e.buttons.some(b=>b.yes))`),
  );
  let recB = "";
  for (let i = 0; i < 40 && !/another way/.test(recB); i++) {
    await sleep(1000);
    recB = read(path.join(B_DIR, "fake-rec.txt"));
  }
  T(
    "worker B got Esc (never 1 or 2), was told to find another way and did",
    /answer esc/.test(recB) && !/answer [12]/.test(recB) && /Chilli answered No/.test(recB) && /another way/.test(recB),
    recB,
  );
  const recA = read(path.join(A_DIR, "fake-rec.txt"));
  T("worker A got exactly one yes", (recA.match(/answer 1/g) || []).length === 1 && !/answer (2|esc)/.test(recA), recA);
  let pan = await panel();
  T(
    'panel: says how many questions were left and links to "Needs you", without a second list',
    /1 question was left for you/.test(pan) && /Open "Needs you"/.test(pan) && !/cleanup\.js/.test(pan),
    pan.slice(0, 600),
  );
  const left = await c.evaluate(`JSON.stringify(NeedsYou.list())`);
  T(
    '"Needs you" shows the command and a plain reason',
    /node tools\/cleanup\.js/.test(left) && /not on the allowed list/.test(left),
    left.slice(0, 600),
  );
  T(
    "panel: the status words are not cut off",
    await c.evaluate(
      `[...document.querySelectorAll("#wov .tst")].every(e=>e.getBoundingClientRect().height>=11&&e.scrollWidth<=e.clientWidth+1)`,
    ),
  );
  T(
    "panel: tasks with status",
    /Tasks \(0 of 2 finished\)/.test(pan) && /1\. Run the tests in a/.test(pan) && /doing/.test(pan),
    pan.slice(0, 600),
  );
  await run("task-set 1 --status done --note 'npm test: 12 passed'");
  r = await run("watcher-done --summary 'too early'");
  T("watcher-done is refused while a task is open", r.code === 3 && /open tasks/.test(r.text), r.text);
  await run("task-set 2 --status blocked --note 'the clean-up script needs the user'");
  await panel();
  await shot("panel-1440.png");
  const dir = path.join(data, "local"),
    find = d => {
      let out = [];
      try {
        for (const e of fs.readdirSync(d, { withFileTypes: true })) {
          const p = path.join(d, e.name);
          if (e.isDirectory()) out = out.concat(find(p));
          else if (/[\\/]watchers[\\/]runs[\\/][0-9a-f]{32}\.json$/.test(p)) out.push(p);
        }
      } catch (e) {}
      return out;
    };
  T(
    "the run is on disk (task list, notes)",
    find(data).some(f => /12 passed/.test(read(f)) && /cleanup/.test(read(f))),
    find(data).join(),
  );
  r = await run("watcher-done --summary 'Auto smoke done.'");
  T(
    "list finished: the watcher ends itself with a report",
    r.code === 0 && fs.existsSync((r.json.data || {}).path || ""),
    r.text,
  );
  r = await run("tasks");
  T("after the end it has no powers", r.code === 3, r.text);
  // Run 2 + restart
  await start("again", [{ title: "Long job", check: "all green" }]);
  await sleep(1000);
  await run("task-set 1 --status doing --note 'half way'");
  r = await run("new --kind claude --cwd '" + work + "' --name keep");
  const W = r.json && r.json.ok && r.json.data.newSession;
  await sleep(4000);
  await run("task-set 1 --note 'half way, worker open'");
  c.close();
  cp.spawnSync(
    "powershell",
    [
      "-NoProfile",
      "-Command",
      "$e='" +
        exe +
        "'; $p=Get-CimInstance Win32_Process -Filter \"Name='Chilli.exe'\" | Where-Object { $_.ExecutablePath -ieq $e -and $_.CommandLine -notmatch '--daemon' } | Select-Object -First 1; $q=Get-Process -Id $p.ProcessId; [void]$q.CloseMainWindow(); [void]$q.WaitForExit(15000)",
    ],
    { windowsHide: true },
  );
  await sleep(2000);
  cp.spawnSync(
    "powershell",
    [
      "-NoProfile",
      "-Command",
      "$p = Start-Process powershell -WindowStyle Hidden -PassThru -ArgumentList '-NoProfile','-File','" +
        path.join(__dirname, "..", "scripts", "test-instance.ps1") +
        "','-Exe','" +
        exe +
        "','-Profile','auto'; [void]$p.WaitForExit(20000)",
    ],
    { stdio: "ignore", windowsHide: true },
  );
  await sleep(7000);
  size(1440, 900);
  await connect();
  await sleep(3000);
  T("restart: the window is back with the same sessions", mgr && (await c.evaluate(`!!byId[${W}]`)), mgr + " " + W);
  r = await run("tasks");
  T("restart: the old watcher tab has no powers", r.code === 3 && /WATCHER/.test(r.text), r.text);
  const chip = await c.evaluate(`(document.querySelector("#cWat")||{}).textContent||""`);
  T("restart: the chip says click to resume: " + chip, /again \(click to resume/.test(chip), chip);
  pan = await panel();
  T(
    "restart: list and note are still there",
    /half way, worker open/.test(pan) && /no powers until you resume/.test(pan),
    pan.slice(0, 500),
  );
  await shot("resume-1440.png");
  T("the user clicks Resume", await click(btn("Resume")));
  await sleep(4000);
  pan = await panel();
  T(
    "resumed: active again, the same worker belongs to it",
    /again\s+\(active/.test(pan) && /1 worker: /.test(pan),
    pan.slice(0, 500),
  );
  let rec = "";
  for (let i = 0; i < 40 && !/You are the watcher/.test(rec); i++) {
    await sleep(1000);
    rec = read(path.join(work, "fake-rec.txt"));
  }
  T("resumed: a new Claude tab got the brief", /You are the watcher/.test(rec), rec);
  r = await run("tasks");
  T("resumed: the old tab still has no powers", r.code === 3, r.text);
  size(420, 860);
  await sleep(1500);
  await panel();
  const fit = await c.evaluate(
    `(()=>{const b=document.querySelector("#wov .wb");return b.getBoundingClientRect().right<=innerWidth+1&&b.scrollWidth<=b.clientWidth+1})()`,
  );
  T("400 px: the panel fits, no sideways scrolling", fit);
  await shot("panel-400.png");
  await c.evaluate(
    `(async()=>{watcherStartForm();for(let i=0;i<40&&!document.querySelector("#wAut");i++)await new Promise(r=>setTimeout(r,100));const a=document.querySelector("#wAut");a.value="unattended";a.onchange();document.querySelectorAll("#wov textarea").forEach(x=>{if(/^[A-Z]:\\\\/.test(x.value))x.value="C:\\\\work\\\\demo"});a.scrollIntoView({block:"center"});return 1})()`,
  );
  await sleep(400);
  const ff = await c.evaluate(
    `(()=>{const b=document.querySelector("#wov .wb");return b.scrollWidth<=b.clientWidth+1})()`,
  );
  T("400 px: the form fits", ff);
  await shot("form-400.png");
  size(1440, 900);
  await sleep(1200);
  await c.evaluate(
    `document.querySelector("#wov").remove();themeName=Object.keys(THEMES).find(n=>lum(THEMES[n].background)>.5)||themeName;applyConfig();1`,
  );
  await sleep(500);
  await panel();
  await shot("panel-light-1440.png");
  await panel();
  await click(btn("Stop"));
  await sleep(600);
  c.close();
  console.log(pass + " passed, " + fail + " failed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.log("FAIL exception " + ((e && e.stack) || e));
  process.exit(1);
});
