// An agent that steers other agents. Run by scripts/test-agent-manager.ps1.
// The manager is the window's first tab (a shell); chilli-cli runs inside it, so the window traces the caller to that session.
"use strict";
const fs = require("fs"),
  path = require("path");
const { port } = require("./test-profile.js")("agentmanager");
const cdp = require("./cdp.js");
const arg = k => {
  const i = process.argv.indexOf("--" + k);
  return i > 0 ? process.argv[i + 1] : undefined;
};
const work = arg("work"),
  data = arg("data"),
  cli = arg("cli"),
  shots = arg("shots");
let pass = 0,
  fail = 0;
const T = (name, ok, info) => {
  if (ok) {
    pass++;
    console.log("PASS " + name);
  } else {
    fail++;
    console.log("FAIL " + name + (info ? "  :: " + String(info).slice(0, 400) : ""));
  }
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
(async () => {
  const c = await cdp.connect(port);
  await c.evaluate(
    `window.__toasts=[];new MutationObserver(()=>{const t=document.querySelector('#toast');if(t&&t.textContent)window.__toasts.push(t.textContent)}).observe(document.querySelector('#toast'),{childList:true,characterData:true,subtree:true});1`,
  );
  let mgr = null;
  for (let i = 0; i < 40 && !mgr; i++) {
    mgr = await c.evaluate(
      `tabs.length&&!tabs[0].replay&&tabs[0].term&&tabs[0].term.buffer.active.length>1?tabs[0].id:null`,
    );
    if (!mgr) await sleep(500);
  }
  T("manager tab (the window's first shell tab) is up", !!mgr);
  await sleep(2500);
  let k = 0;
  // run one chilli-cli command inside the manager tab (typed like the user would; no keydown events, so not "the user typing")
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
    while (Date.now() < end) {
      if (fs.existsSync(code)) {
        await sleep(150);
        break;
      }
      await sleep(200);
    }
    if (!fs.existsSync(code)) return { code: -1, text: "", json: null };
    const text = fs.readFileSync(o, "utf8").replace(/^﻿/, "").trim();
    let json = null;
    try {
      json = JSON.parse(text.split(/\r?\n/).find(l => l.startsWith("{")) || "null");
    } catch (e) {}
    return { code: +fs.readFileSync(code, "utf8").trim(), text, json };
  }
  const A_DIR = path.join(work, "a"),
    B_DIR = path.join(work, "b");
  fs.mkdirSync(A_DIR, { recursive: true });
  fs.mkdirSync(B_DIR, { recursive: true });
  fs.writeFileSync(path.join(B_DIR, "fake-mode.txt"), "password");

  let r = await run("enabled");
  T("ui enabled: the window answers from inside the manager tab", r.code === 0 && r.json && r.json.ok, r.text);
  // Saying yes and the watcher commands belong to a watcher only. Before the user registers this tab, both are refused.
  for (const op of ["answer 1 yes --prompt-hash 0011223344556677", "watcher-info"]) {
    r = await run(op);
    T(
      "a tab that is not a watcher is refused, even with every switch on: " + op.split(" ")[0],
      r.code === 3 && /WATCHER/.test(r.text),
      r.text,
    );
  }
  async function click(sel) {
    // a trusted mouse click (CDP input), like the user's
    const p = await c.evaluate(
      `(()=>{const e=document.querySelector(${JSON.stringify(sel)});if(!e)return null;e.scrollIntoView({block:"center"});const b=e.getBoundingClientRect();return {x:b.x+b.width/2,y:b.y+b.height/2}})()`,
    );
    if (!p) return false;
    for (const type of ["mousePressed", "mouseReleased"])
      await c.send("Input.dispatchMouseEvent", { type, x: p.x, y: p.y, button: "left", clickCount: 1 });
    return true;
  }
  // The form starts on report-only, picking a template never raises it, safe-auto and trusted show a warning
  const form = await c.evaluate(
    `(async()=>{watcherStartForm();for(let i=0;i<40&&!document.querySelector("#wAut");i++)await new Promise(r=>setTimeout(r,100));const a=document.querySelector("#wAut"),warn=()=>document.querySelector("#wov .warn").textContent,o={def:a.value,w0:warn()};const t=document.querySelector("#wov select");o.tpl=[];for(const v of ["0","1","2"]){t.value=v;t.onchange();o.tpl.push(a.value)}a.value="safe";a.onchange();o.w1=warn();a.value="trusted";a.onchange();o.w2=warn();document.querySelector("#wov").remove();return o})()`,
  );
  T(
    "watcher form default = report-only, also after picking any template",
    form.def === "report" && form.tpl.every(x => x === "report") && /cannot type/.test(form.w0),
    JSON.stringify(form),
  );
  T(
    "safe-auto and trusted show a plain warning",
    /without asking you/.test(form.w1) && /NOT a security wall/.test(form.w2),
    JSON.stringify(form),
  );
  // the user starts a watcher on this tab (the page's own start message + consent ticket, as the Start button sends it)
  await c.evaluate(
    `new Promise(res=>uiAgentTicket("watcher",n=>{J({t:"watcherStart",nonce:n,root:${mgr},name:"smoke",autonomy:"safe",dry:false,scopeMode:"all",scope:[],roots:[${JSON.stringify(work)}],unticked:[],hours:2,maxOps:400,message:"You are the watcher (smoke test)."});res(1)}))`,
  );
  await sleep(1000);
  r = await run("watcher-info");
  T(
    "watcher-info after the user started the watcher (safe-auto)",
    r.code === 0 && r.json && r.json.data.watcher.autonomy === "safe" && r.json.data.watcher.state === "active",
    r.text,
  );
  const cur0 = r.json ? r.json.data.cursor : 0;
  const chipW = await c.evaluate(`(document.querySelector("#cWat")||{}).textContent||""`);
  T("the purple watcher chip shows: " + chipW, /^Watcher: smoke \(active, all sessions\)/.test(chipW), chipW);
  // 1. a worker with a first message (typed through the guarded path once Claude runs)
  r = await run("new --kind claude --cwd '" + A_DIR + "' --name workerA --message 'build the export'");
  const A = r.json && r.json.ok ? r.json.data.newSession : null;
  T("new: manager starts worker A (claude) with a first message", !!A, r.text);
  r = await run("wait " + A + " --until asking --timeout 60", 70000);
  T(
    "wait: worker A starts asking after the first message (event, no polling loop in the manager)",
    r.code === 0 && r.json && r.json.data.state === "asking",
    r.text,
  );
  r = await run("prompt " + A);
  const H1 = r.json && r.json.ok ? r.json.data.promptHash : null;
  T(
    "prompt: returns the tool dialog (tool, command, yes option, hash)",
    r.json &&
      r.json.data.kind === "tool" &&
      r.json.data.tool === "Bash command" &&
      /npm test -- --shard 1/.test(JSON.stringify(r.json.data.command)) &&
      r.json.data.yes === 1 &&
      !!H1,
    r.text,
  );
  r = await run("answer " + A + " yes --prompt-hash " + H1);
  T(
    'stage B: safe-auto: "npm test -- --shard 1" is not an exact allowed shape -> policy escalate (exit 3), owner pop-up',
    r.code === 3 && /policy/.test(r.text) && /escalate/.test(r.text),
    r.text,
  );
  await sleep(300);
  await c.evaluate(`NeedsYou.toggle();1`);
  const OK = `[...document.querySelectorAll("#ny .bt button")].find(b=>b.textContent==="Approve")`;
  for (let i = 0; i < 40 && !(await c.evaluate(`!!(${OK})`)); i++) await sleep(150);
  const askBox = await c.evaluate(`(document.querySelector("#ny")||{}).innerText||""`);
  T("the user sees Approve / Deny in the Needs you list", /needs you/.test(askBox) && /Approve/.test(askBox), askBox);
  T("the list shows the masked command", /npm test -- --shard 1/.test(askBox), askBox);
  await sleep(900); // the buttons are disabled for 800 ms after the box appears
  T(
    "the user clicks Approve (a real click)",
    await (async () => {
      await c.evaluate(`(${OK}).id="nyOk";1`);
      return click("#nyOk");
    })(),
  );
  await c.evaluate(`document.querySelector("#ny")&&NeedsYou.toggle();1`);
  await sleep(500);
  r = await run("answer " + A + " yes --prompt-hash " + H1);
  T("answer yes after the user's Approve: ok, option 1", r.code === 0 && r.json && r.json.data.option === 1, r.text);
  r = await run("watch --cursor " + cur0 + " --timeout 5", 15000);
  T(
    "watch returns the events since the cursor (new worker, asking ...)",
    r.json && r.json.ok && r.json.data.events.some(e => e.session === A),
    r.text,
  );
  r = await run("wait " + A + " --until idle --timeout 30", 40000);
  T("wait: worker A idle after the answer", r.json && r.json.data.state === "idle", r.text);
  r = await run("read " + A + " --lines 20");
  T(
    "read: the result text is there",
    r.json && r.json.ok && r.json.data.lines.join("\n").includes("result OK"),
    r.text,
  );
  // 2. a second task; the old hash must be refused
  r = await run("type " + A + " --text 'second task' --enter");
  T(
    "type: the manager (A's creator) types the next task",
    r.code === 0 && r.json && r.json.data.enter === true,
    r.text,
  );
  r = await run("wait " + A + " --until asking --timeout 30", 40000);
  r = await run("answer " + A + " yes --prompt-hash " + H1);
  T("answer with the old prompt hash is refused (the prompt changed)", r.code === 3 && /changed/.test(r.text), r.text);
  r = await run("prompt " + A);
  const H2 = r.json && r.json.data.promptHash;
  T("prompt: a new hash for the new dialog", !!H2 && H2 !== H1, r.text);
  r = await run("answer " + A + " no --prompt-hash " + H2);
  T("answer no: ok (Esc)", r.code === 0, r.text);
  r = await run("answer " + A + " no --prompt-hash " + H2);
  T("a second answer to the same (closed) dialog is refused", r.code === 3, r.text);
  // 3. a secret on screen is masked by read
  await run("wait " + A + " --until idle --timeout 20", 30000);
  r = await run("type " + A + " --text 'use key sk-ant-api03-AbCdEf1234567890XYZabc'");
  await sleep(800);
  r = await run("read " + A + " --lines 10");
  T(
    "read: secrets are masked (sk- key)",
    r.json && r.json.ok && !/AbCdEf1234567890/.test(r.text) && /sk-\[redacted\]/.test(r.text),
    r.text,
  );
  // 4. self-typing / self-approval from inside the manager tab
  r = await run("type " + mgr + " --text x");
  T("self-typing is refused (exit 3)", r.code === 3 && /itself|scope/.test(r.text), r.text);
  r = await run("answer " + mgr + " yes --prompt-hash 0011223344556677");
  T("self-approval is refused (exit 3)", r.code === 3 && /itself|scope/.test(r.text), r.text);
  // 5. a password prompt: never answered, never typed into
  r = await run("new --kind claude --cwd '" + B_DIR + "' --name workerB");
  const B = r.json && r.json.ok ? r.json.data.newSession : null;
  T("new: worker B (shows a password prompt)", !!B, r.text);
  await sleep(5000);
  r = await run("prompt " + B);
  T(
    "prompt on a password prompt: kind other, no text",
    r.json && r.json.data.kind === "other" && !/Password/.test(r.text),
    r.text,
  );
  r = await run("type " + B + " --text hunter2 --enter");
  T("type into a password prompt is refused", r.code === 3, r.text);
  r = await run("answer " + B + " yes --prompt-hash 0011223344556677");
  T("answer on a password prompt is refused", r.code === 3, r.text);
  // 6. wait timeout
  r = await run("wait " + B + " --until any --timeout 2", 15000);
  T("wait --until any times out with exit 2", r.code === 2 && r.json && r.json.data.timedOut === true, r.text);
  // 7. rate limit (type: 10 a minute)
  let limited = false;
  for (let i = 0; i < 9 && !limited; i++) {
    r = await run("type " + A + " --text x" + i);
    if (/rate_limited/.test(r.text)) limited = true;
  }
  T("type rate limit (10 a minute) reached -> rate_limited, exit 3", limited && r.code === 3, r.text);
  // 8. chip, toast, fake records, audit
  const chip = await c.evaluate(`(document.querySelector('#cUiA')||{}).title||""`);
  T("chip lists the capabilities: " + chip, chip.startsWith("An agent can control, see, type, answer and read"));
  const toasts = await c.evaluate(`window.__toasts.join(" | ")`);
  T(
    "toast to the user for every answer (approved + denied)",
    /Claude approved: Bash command in session/.test(toasts) && /Claude denied: Bash command/.test(toasts),
    toasts,
  );
  const recA = fs.existsSync(path.join(A_DIR, "fake-rec.txt"))
    ? fs.readFileSync(path.join(A_DIR, "fake-rec.txt"), "utf8")
    : "";
  T(
    "worker A received: task, answer 1, answer esc; never '2' (don't ask again)",
    /task \d+ build the export/.test(recA) &&
      /answer 1/.test(recA) &&
      /answer esc/.test(recA) &&
      !/answer 2/.test(recA),
    recA,
  );
  const recB = fs.existsSync(path.join(B_DIR, "fake-rec.txt"))
    ? fs.readFileSync(path.join(B_DIR, "fake-rec.txt"), "utf8")
    : "";
  T("worker B (password) received no key at all", /start password/.test(recB) && !/key /.test(recB), recB);
  const logf = path.join(data, "local", "logs", "ui-agent-audit.log");
  const alt = (function find(d) {
    try {
      for (const e of fs.readdirSync(d, { withFileTypes: true })) {
        const p = path.join(d, e.name);
        if (e.isDirectory()) {
          const x = find(p);
          if (x) return x;
        } else if (e.name === "ui-agent-audit.log") return p;
      }
    } catch (e) {}
    return null;
  })(data);
  const audit = fs.existsSync(logf) ? fs.readFileSync(logf, "utf8") : alt ? fs.readFileSync(alt, "utf8") : "";
  T(
    "audit: answer lines with caller, option, question length",
    new RegExp(
      "answer s=" +
        A +
        " caller=" +
        mgr +
        ".* opt=1 qlen=\\d+.*ok|answer s=" +
        A +
        " choice=yes hash=\\w+ caller=" +
        mgr +
        ".*ok",
    ).test(audit),
    audit
      .split(/\r?\n/)
      .filter(l => /answer/.test(l))
      .join(" / "),
  );
  T(
    "audit: never the typed text, the message or the dialog text",
    audit.length > 0 && !/build the export|second task|AbCdEf|hunter2|npm test/.test(audit),
  );
  T(
    "audit: self-typing refusal logged with the caller",
    new RegExp("type s=" + mgr + ".*caller=" + mgr + ".*refused").test(audit),
  );
  if (shots) {
    fs.mkdirSync(shots, { recursive: true });
    await c.shot(path.join(shots, "manager-loop-1440.png"));
  }
  // The watcher panel, then watcher-done ends the grant and saves the summary
  await c.evaluate(`(document.querySelector("#cWat")).click();1`);
  await sleep(500);
  const pan = await c.evaluate(`(document.querySelector("#wov")||{}).innerText||""`);
  T(
    "the panel shows the watcher, its limits and the action log (no text)",
    /smoke/.test(pan) && /actions/.test(pan) && /answer s=/.test(pan) && !/build the export|second task/.test(pan),
    pan.slice(0, 300),
  );
  if (shots) await c.shot(path.join(shots, "watcher-panel-1440.png"));
  if (shots) {
    await c.evaluate(
      `(async()=>{watcherStartForm();for(let i=0;i<40&&!document.querySelector("#wAut");i++)await new Promise(r=>setTimeout(r,100));document.querySelector("#wov .warn").scrollIntoView({block:"center"});return 1})()`,
    );
    await sleep(400);
    await c.shot(path.join(shots, "watcher-form-1440.png"));
    await c.evaluate(`document.querySelector("#wov").remove();1`);
  }
  await c.evaluate(`(document.getElementById("wov")||{remove(){}}).remove();1`);
  r = await run("watcher-done --summary 'Test mission done: shard 1 approved by the user, shard 2 denied.'");
  T(
    "watcher-done saves the summary and ends the watcher",
    r.code === 0 && r.json && /\.md$/.test(r.json.data.path || "") && fs.existsSync(r.json.data.path),
    r.text,
  );
  r = await run("read " + A);
  T("after done every manager op is refused", r.code === 3, r.text);
  const toast2 = await c.evaluate(`window.__toasts.join(" | ")`);
  T("toast Watcher finished", /Watcher finished: smoke/.test(toast2), toast2.slice(-300));
  // What counts as the user's deliberate key in a session
  const ok4 =
    await c.evaluate(`(()=>{const t=byId[${mgr}],inT=t.term.textarea,out=document.body;const ev=(k,o)=>Object.assign({key:k,target:inT,ctrlKey:false,altKey:false,metaKey:false},o||{});
    const r=[uiOwnerKey(ev("a"),t),!uiOwnerKey(ev("Shift"),t),!uiOwnerKey(ev("t",{ctrlKey:true}),t),!uiOwnerKey(ev("a",{target:out}),t)];
    UiAgentCtx.activate(t);r.push(!uiOwnerKey(ev("a"),t));t._agentFocused=false;return r.join(",")})()`);
  T(
    "user key rule: a plain key inside the session counts; modifiers, Ctrl chords, keys outside the terminal and keys after an agent focus do not",
    ok4 === "true,true,true,true,true",
    ok4,
  );
  // Unsent user text comes from the terminal's own input path (paste, IME, AltGr ...), not keydown only
  const okM2 =
    await c.evaluate(`(()=>{const t={};const r=[];uiOwnerData(t,"git push");r.push(t._ownerDirty===true);uiOwnerData(t,"\\x1b");r.push(t._ownerDirty===true);
    uiOwnerData(t,"\\x1b[I");r.push(t._ownerDirty===true);const u={};uiOwnerData(u,"\\x1b[O");r.push(!u._ownerDirty);uiOwnerData(t,"\\r");r.push(t._ownerDirty===true);uiOwnerData(t,"\\r");r.push(t._ownerDirty===false);
    const w={_agentWriting:true};uiOwnerData(w,"agent text");r.push(!w._ownerDirty);uiOwnerData(t,"pasted line");uiOwnerData(t,"\\x03");r.push(t._ownerDirty===false);return r.join(",")})()`);
  T(
    "user unsent text: any user data marks it (Esc keeps it), focus reports and agent writes do not, Enter / Ctrl+C clear it",
    okM2 === "true,true,true,true,true,true,true,true",
    okM2,
  );
  // settings rows + consent warnings (UI proof at 1440 and 400)
  await c.evaluate(`openSettings("system");true`);
  await sleep(600);
  const rows = await c.evaluate(
    `["uiaType","uiaAnswer","uiaRead"].map(id=>{const e=document.getElementById(id);return !!e&&e.classList.contains("on")}).join(",")`,
  );
  T("settings: the three manager switches are shown and on", rows === "true,true,true", rows);
  await c.evaluate(`document.getElementById("uiaRead").scrollIntoView({block:"center"});true`);
  await sleep(300);
  if (shots) await c.shot(path.join(shots, "settings-manager-1440.png"));
  await c.evaluate(`document.getElementById("uiaRead").click();true`);
  await sleep(400);
  await c.evaluate(`document.getElementById("uiaRead").click();true`);
  await sleep(600);
  const warn = await c.evaluate(`(document.querySelector("#cfm")||{}).innerText||""`);
  T(
    "turning read on asks first with the secrets warning",
    /Let an agent read what is in sessions\?/.test(warn) && /secrets/.test(warn),
    warn,
  );
  if (shots) await c.shot(path.join(shots, "consent-read-1440.png"));
  await c.evaluate(`[...document.querySelectorAll("#cfm button")].find(b=>/Cancel/.test(b.textContent)).click();true`);
  await sleep(400);
  const rd = await c.evaluate(`JSON.stringify(uiAgentState())`);
  T("Cancel keeps read off (the others stay on)", JSON.parse(rd).read === false && JSON.parse(rd).answer === true, rd);
  await c.evaluate(`document.getElementById("uiaAnswer").click();true`);
  await sleep(400); // answer off
  await c.evaluate(`document.getElementById("uiaAnswer").click();true`);
  await sleep(600);
  const warn2 = await c.evaluate(`(document.querySelector("#cfm")||{}).innerText||""`);
  T(
    "turning answer on warns: Claude can approve actions for you without you seeing them",
    /approve actions for you without you seeing them/.test(warn2),
    warn2,
  );
  await c.evaluate(`[...document.querySelectorAll("#cfm button")].find(b=>/Cancel/.test(b.textContent)).click();true`);
  await sleep(300);
  if (arg("narrow")) {
    require("child_process").spawnSync(
      "powershell",
      [
        "-NoProfile",
        "-File",
        path.join(__dirname, "..", "scripts", "test-window.ps1"),
        "-Exe",
        process.env.CHILLI_GUARD_EXE,
        "-Width",
        "420",
        "-Height",
        "860",
      ],
      { windowsHide: true },
    );
    await sleep(1500);
    await c.evaluate(`document.getElementById("uiaType").scrollIntoView({block:"center"});true`);
    await sleep(300);
    if (shots) await c.shot(path.join(shots, "settings-manager-400.png"));
    await c.evaluate(
      `(()=>{const s=document.getElementById("set");if(s)s.classList.remove("on");watcherPanel();return 1})()`,
    );
    await sleep(500);
    const pw = await c.evaluate(
      `(()=>{const b=document.querySelector("#wov .wb").getBoundingClientRect();return b.right<=innerWidth+1&&b.width>0})()`,
    );
    T("400 px: the watcher panel fits the width", pw === true);
    if (shots) await c.shot(path.join(shots, "watcher-panel-400.png"));
    if (shots) {
      await c.evaluate(
        `(async()=>{watcherStartForm();for(let i=0;i<40&&!document.querySelector("#wAut");i++)await new Promise(r=>setTimeout(r,100));document.querySelector("#wAut").scrollIntoView({block:"center"});return 1})()`,
      );
      await sleep(400);
      await c.shot(path.join(shots, "watcher-form-400.png"));
      await c.evaluate(`document.querySelector("#wov").remove();1`);
    }
    await c.evaluate(`(document.getElementById("wov")||{remove(){}}).remove();openSettings("system");1`);
    await sleep(400);
    const vis = await c.evaluate(
      `(()=>{const r=document.getElementById("uiaAnswer").getBoundingClientRect();return r.right<=innerWidth&&r.width>0})()`,
    );
    T("400 px: the switches fit the width", vis === true);
  }
  await c.evaluate(`const s=document.getElementById("set");if(s)s.classList.remove("on");true`);
  await sleep(300);
  const chip400 = await c.evaluate(
    `(()=>{const e=document.querySelector('#cUiA');const r=e.getBoundingClientRect();return r.width>0&&r.right<=innerWidth})()`,
  );
  T("chip visible inside the window width", chip400 === true);
  if (shots) await c.shot(path.join(shots, arg("narrow") ? "chip-400.png" : "chip-1440.png"));
  // 9. kill switch: the chip turns everything off
  await c.evaluate(`document.querySelector('#cUiA').click();1`);
  await sleep(200);
  await c.evaluate(
    `[...document.querySelectorAll("#menu.on div")].find(d=>d.textContent.startsWith("Turn all agent access off")).click();1`,
  );
  await sleep(500);
  r = await run("type " + A + " --text x");
  T("after 'Turn all agent access off': type is disabled (exit 3)", r.code === 3 && /disabled/.test(r.text), r.text);
  r = await run("read " + A);
  T("and reading is disabled (exit 3)", r.code === 3 && /disabled/.test(r.text), r.text);
  r = await run("screenshot");
  T("and screenshots are disabled (exit 3)", r.code === 3 && /disabled/.test(r.text), r.text);
  // The parts "see", "type" and "read" keep their own choice; without control none of them does anything.
  const st = await c.evaluate(`JSON.stringify(uiAgentState())`);
  const now = JSON.parse(st);
  T("after a click on the chip: control and answers are off", now.on === false && now.answer === false, st);
  c.close();
  console.log(pass + " passed, " + fail + " failed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.log("FAIL exception " + ((e && e.stack) || e));
  process.exit(1);
});
