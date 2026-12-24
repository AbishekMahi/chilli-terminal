// The start page: agents that are missing, installed later or blocked .ps1 files, the context meter, WebView2 missing. Run by
// scripts/test-start.ps1. Nothing is installed: programs are imitated through CHILLI_TEST_PATH, which only a test profile honours.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const root = path.join(__dirname, ".."),
  { port } = require("./test-profile.js")("start");
const arg = k => {
  const i = process.argv.indexOf("--" + k);
  return i > 0 ? process.argv[i + 1] : "";
};
const exe = path.resolve(arg("exe") || path.join(root, "out", "Chilli.exe")),
  shots = arg("shots");
process.env.CHILLI_GUARD_EXE = exe;
const { connect } = require("./cdp.js");
const data = path.join(root, ".test-profile", "start"),
  sleep = ms => new Promise(r => setTimeout(r, ms));
const sys = process.env.SystemRoot,
  BASE = [sys + "\\System32", sys, sys + "\\System32\\WindowsPowerShell\\v1.0"].join(";");
// a neutral folder, so no user name is in the pictures; made and removed by this test
const FX = path.join(process.env.PUBLIC, "chilli-start-test-" + process.pid),
  projA = path.join(FX, "My Shop José"),
  projB = path.join(FX, "தமிழ் திட்டம்"),
  late = path.join(data, "npm late"),
  claudeProj = path.join(data, "claude-projects");
let n = 0,
  bad = 0,
  c = null;
const ok = (name, v) => {
  n++;
  if (!v) bad++;
  console.log((v ? "ok   " : "FAIL ") + name);
};
const pids = new Set();
function env(extra) {
  const e = {
    ...process.env,
    CHILLI_PROFILE: "start",
    CHILLI_DATA_DIR: data,
    CHILLI_CLAUDE_PROJECTS: claudeProj,
    PSExecutionPolicyPreference: "Restricted",
    CHILLI_TEST_PATH: BASE,
    ...extra,
  };
  for (const k of Object.keys(e)) if (e[k] == null || /^CLAUDE/.test(k)) delete e[k];
  return e;
}
const ps = (...a) => cp.spawnSync("powershell", ["-NoProfile", ...a], { encoding: "utf8", windowsHide: true });
async function start(extra = {}, w = 1440) {
  const e = env(extra);
  if (extra.PATH) {
    for (const k of Object.keys(e)) if (k !== "PATH" && k.toUpperCase() === "PATH") delete e[k];
  }
  const p = cp.spawn(exe, [], { env: e, detached: true, stdio: "ignore", windowsHide: true });
  pids.add(p.pid);
  p.unref();
  await sleep(5000);
  const r = ps(
    "-File",
    path.join(root, "tests", "win-text.ps1"),
    "-ProcessId",
    String(p.pid),
    "-PlaceWidth",
    String(w),
  );
  if (r.status) console.log(r.stderr);
  await sleep(1200);
  return p;
}
const ev = x => c.evaluate(x);
const until = async (x, ms = 15000) => {
  const end = Date.now() + ms;
  while (Date.now() < end) {
    if (await ev(x).catch(() => false)) return true;
    await sleep(250);
  }
  return false;
};
const text = id =>
  ev(
    `(()=>{const t=byId[${id}]||active;const b=t.term.buffer.active;let s="";for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l)s+=l.translateToString(true)+(l.isWrapped?"":"\\n")}return s})()`,
  );
const width = async w => {
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
  if (w)
    await c.send("Emulation.setDeviceMetricsOverride", { width: w, height: 900, deviceScaleFactor: 1, mobile: false });
  else await c.send("Emulation.clearDeviceMetricsOverride");
  await sleep(500);
};
const PROMPT =
  "/>\\s*$/.test((()=>{const b=active.term.buffer.active,l=b.getLine(b.baseY+b.cursorY);return l?l.translateToString(true):''})())";
const shot = async name => {
  if (shots) {
    fs.mkdirSync(shots, { recursive: true });
    await c.shot(path.join(shots, name + ".png"));
  }
};
const overflow = () =>
  ev(
    "(()=>{const s=document.querySelector('#start.on,.term.on .smiss');return s.scrollWidth>s.clientWidth+1||document.documentElement.scrollWidth>innerWidth})()",
  );
const click = (sel, t) =>
  ev(
    `(()=>{const b=[...document.querySelectorAll(${JSON.stringify(sel)})].find(x=>x.textContent.includes(${JSON.stringify(t || "")}));if(!b)return false;b.click();return true})()`,
  );
const setFolder = p =>
  ev(`(()=>{const i=document.querySelector("#stPath");i.value=${JSON.stringify(p)};i.oninput();return true})()`);
async function quitWindow() {
  await ev("J({t:'quit',force:true});true").catch(() => {});
  c.close();
  await sleep(2500);
}
async function endAll() {
  await ev("J({t:'quitAll',force:true});true").catch(() => {});
  c.close();
  await sleep(3500);
}

(async () => {
  fs.rmSync(data, { recursive: true, force: true });
  fs.rmSync(FX, { recursive: true, force: true });
  process.on("exit", () => {
    try {
      fs.rmSync(FX, { recursive: true, force: true });
    } catch {}
  });
  for (const d of [path.join(data, "roaming"), projA, projB, late, claudeProj]) fs.mkdirSync(d, { recursive: true });
  const cfg = path.join(data, "roaming", "config.json");
  // ---- 1. a stranger's first start: no config file at all (then only the test port is added to the file Chilli wrote)
  let p = await start();
  ok(
    "first start wrote a config without the /remote-control button",
    /"statusChips": \[\]/.test(fs.readFileSync(cfg, "utf8")),
  );
  ps("-Command", `Stop-Process -Id ${p.pid}`);
  await sleep(1500); // our own test window; it has no debugging port yet
  fs.writeFileSync(
    cfg,
    fs
      .readFileSync(cfg, "utf8")
      .replace(
        '"engine": { "gpu": false',
        `"engine": { "extraFlags": "--remote-debugging-port=${port} --disable-backgrounding-occluded-windows", "gpu": false`,
      ),
  );
  await start();
  c = await connect(port);
  await width(1440);
  ok(
    "start page opens by itself",
    await until(
      "!!document.querySelector('#start.on')&&!document.querySelector('.sag small').textContent.startsWith('Looking')",
    ),
  );
  ok("no session was started behind it", await ev("tabs.length===0"));
  await sleep(3000);
  ok("the tour does not pop up", await ev("!document.querySelector('#htour.on')"));
  ok(
    "panels are out of the way",
    await ev("getComputedStyle($('#exp')).display==='none'&&getComputedStyle($('#side')).display==='none'"),
  );
  ok("no /remote-control button", await ev("CFG.statusChips.length===0"));
  ok("all three agents: not installed", await ev("[...document.querySelectorAll('.sag.off')].length===3"));
  await shot("1440-start-nothing-installed");
  await click(".sag", "Claude Code");
  await sleep(300);
  ok(
    "Claude Code: official command, copy, guide",
    await ev(
      "(()=>{const s=document.querySelector('.sinst');return s&&s.textContent.includes('irm https://claude.ai/install.ps1 | iex')&&[...s.querySelectorAll('button')].map(b=>b.textContent).join('|').includes('Copy')})()",
    ),
  );
  await shot("1440-start-install-claude");
  await width(400);
  ok("400 px: nothing cut off", !(await overflow()));
  await shot("400-start-install-claude");
  await click(".sag", "OpenCode");
  await sleep(200);
  ok(
    "OpenCode without npm: says Node.js first",
    await ev("document.querySelector('.sinst').textContent.includes('Install Node.js first')"),
  );
  await click(".sag", "OpenCode");
  await sleep(200);
  await shot("400-start");
  await width(1440);
  await setFolder("C:\\does not exist\\x");
  await click(".sag", "Plain shell");
  ok(
    "wrong folder: a plain sentence, no session",
    (await until("(document.querySelector('.serr')||{textContent:''}).textContent.includes('does not exist')")) &&
      (await ev("tabs.length===0")),
  );
  await ev(
    "document.querySelector('#stCmd').value='';document.querySelector('.sfolder button[type=submit]').click();true",
  );
  ok(
    "empty command: says what to do",
    await until("document.querySelector('.serr').textContent.includes('Type a command')"),
  );
  ok(
    "keys that need a session do not throw",
    await ev(
      "(()=>{try{['find','copy','paste','closeTab','richInput'].forEach(a=>run(a));return true}catch(e){return false}})()",
    ),
  );

  // ---- 2. plain shell in a folder with accents; missing agent inside a session
  await setFolder(projA);
  await click(".sag", "Plain shell");
  ok(
    "plain shell starts in the folder (space + accent)",
    await until(`tabs.length===1&&active.cwd===${JSON.stringify(projA)}`),
  );
  const shellId = await ev("active.id");
  ok(
    "start page closed",
    await ev("!document.querySelector('#start.on')&&!document.body.classList.contains('starting')"),
  );
  await until(PROMPT, 40000);
  await sleep(500);
  await ev("post('I'+active.id+'\\n$env:KEEP=\"alive-42\"\\r');true");
  await sleep(600);
  await ev("run('newClaudeTab');true");
  ok("missing Claude: a card, not red text", await until("!!document.querySelector('.term.on .smiss')"));
  ok(
    "card has Try again, plain shell, start anyway",
    await ev(
      "(()=>{const s=document.querySelector('.term.on .smiss').textContent;return ['Try again','Plain shell instead','Start it anyway','is not on this PC yet'].every(x=>s.includes(x))})()",
    ),
  );
  ok("no context meter on it", await ev("$('#cCtx').classList.contains('none')"));
  await shot("1440-missing-card");
  await width(400);
  ok(
    "400 px: the panels do not cover the card",
    (await ev("getComputedStyle($('#exp')).display==='none'&&getComputedStyle($('#side')).display==='none'")) &&
      !(await overflow()),
  );
  await shot("400-missing-card");
  await width(1440);
  ok("back at full width the panels return", await until("getComputedStyle($('#side')).display!=='none'"));
  await click(".term.on .smiss button", "Open a shell with this command");
  await until("active.name==='Install'");
  let typed = "";
  for (let i = 0; i < 90 && !/iex\s*$/.test(typed); i++) {
    await sleep(500);
    typed = (await text()).replace(/\n/g, "").trim();
  }
  ok("install command is typed, not run", /> irm https:\/\/claude\.ai\/install\.ps1 \| iex$/.test(typed));
  await ev("closeTab(active);true");
  await sleep(300);

  // The agent is installed later. Same session host (it keeps the old PATH), window reopened with the new one.
  const fake = path.join(root, "tests", "fake-claude.js"),
    node = process.execPath;
  fs.writeFileSync(path.join(late, "claude.ps1"), "Write-Host PS1-WAS-USED");
  fs.writeFileSync(path.join(late, "claude.cmd"), `@"${node}" "${fake}" %*\r\n`);
  fs.writeFileSync(path.join(late, "codex.cmd"), "@echo FAKE-CODEX-RUNS\r\n");
  fs.writeFileSync(path.join(late, "codex.ps1"), "Write-Host PS1-WAS-USED");
  const foreign = path.join(claudeProj, projB.replace(/[^A-Za-z0-9]/g, "-"));
  fs.mkdirSync(foreign, { recursive: true });
  const usage = k =>
    JSON.stringify({
      type: "assistant",
      message: {
        role: "assistant",
        model: "claude-sonnet",
        usage: { input_tokens: 10, cache_read_input_tokens: k, cache_creation_input_tokens: 0, output_tokens: 5 },
      },
    }) + "\n";
  fs.writeFileSync(path.join(foreign, "11111111-2222-3333-4444-555555555555.jsonl"), usage(198000)); // somebody else's session in this folder
  const missId = await ev("(tabs.find(t=>t.missing)||{}).id");
  await quitWindow();
  const old = BASE + ";" + late;
  await start({ CHILLI_TEST_PATH: old });
  c = await connect(port);
  await width(1440);
  ok(
    "window reopened: sessions restored, no start page",
    (await until("tabs.length>=1")) && (await ev("!document.querySelector('#start.on')")),
  );
  await ev(`activate(byId[${shellId}]);post('I${shellId}\\necho "still-$env:KEEP"\\r');true`);
  let kept = false;
  for (let i = 0; i < 40 && !kept; i++) {
    await sleep(500);
    kept = (await text(shellId)).includes("still-alive-42");
  }
  ok("the earlier session kept running", kept);
  await ev("run('start');true");
  await until(
    "!!document.querySelector('.sag[data-a=claude] small')&&document.querySelector('.sag[data-a=claude] small').textContent==='Ready'",
  );
  ok(
    "start page now says Ready",
    await ev("document.querySelector('.sag[data-a=claude] small').textContent==='Ready'"),
  );
  ok(
    "recent folder is offered",
    await ev(`[...document.querySelectorAll('.srow')].some(r=>r.textContent.includes("My Shop José"))`),
  );
  await shot("1440-start-ready");
  await width(400);
  await shot("400-start-ready");
  ok("400 px with recents: nothing cut off", !(await overflow()));
  await width(1440);
  await setFolder(projB);
  await click(".sag", "Claude Code");
  ok(
    "Claude starts in a Tamil folder",
    await until(`active&&active.kind==='claude'&&active.cwd===${JSON.stringify(projB)}`),
  );
  const cid = await ev("active.id");
  await sleep(5000);
  const ct = await text(cid);
  ok(
    "scripts disabled: the .cmd is used, no red text",
    !/PS1-WAS-USED|disabled on this system|not recognized/i.test(ct) && ct.trim().length > 20,
  );
  await shot("1440-claude-running");
  if (/disabled|recognized/.test(ct)) console.log(ct.slice(0, 600));
  await ev(`J({t:'usage',id:${cid},cwd:byId[${cid}].cwd,ttl:''});true`);
  await sleep(800);
  const own = path.join(
    foreign,
    JSON.parse(fs.readFileSync(path.join(data, "roaming", "sids.json"), "utf8"))[cid] + ".jsonl",
  );
  await sleep(6000);
  fs.rmSync(own, { force: true });
  await ev(`J({t:'usage',id:${cid},cwd:byId[${cid}].cwd,ttl:''});true`);
  await sleep(800);
  ok("another session's 198k is not shown", await ev("$('#cCtx').classList.contains('none')"));
  fs.writeFileSync(own, usage(50000));
  await ev(`J({t:'usage',id:${cid},cwd:byId[${cid}].cwd,ttl:''});true`);
  await sleep(800);
  ok(
    "its own 50k is shown",
    await ev("!$('#cCtx').classList.contains('none')&&$('#cCtx .tx').textContent.includes('50k')"),
  );
  await ev("run('start');true");
  await sleep(800);
  await click(".sag", "Codex");
  ok(
    "Codex starts through its .cmd",
    (await until("active.name==='Codex'")) &&
      (await (async () => {
        await sleep(4000);
        const t = await text();
        return t.includes("FAKE-CODEX-RUNS") && !t.includes("PS1-WAS-USED");
      })()),
  );
  await ev("run('start');true");
  await sleep(800);
  await ev(
    "(()=>{const i=document.querySelector('#stCmd');i.value='no-such-agent --x';i.oninput();document.querySelector('.sfolder button[type=submit]').click();return true})()",
  );
  await until("active.newMsg&&active.newMsg.typed");
  await sleep(4000);
  {
    const t = await text();
    ok("unknown command: a plain sentence", t.includes("could not find") && !/not recognized/.test(t));
  }
  // Escape, themes
  await ev("run('start');true");
  await sleep(500);
  await ev("themeName='light';applyConfig();true");
  await sleep(400);
  await shot("1440-start-light");
  await ev("themeName=null;applyConfig();true");
  await ev("active.term.focus();true");
  ok(
    "focus never goes to the session hidden under the page",
    await ev("document.querySelector('#start').contains(document.activeElement)"),
  );
  await c.send("Input.dispatchKeyEvent", { type: "keyDown", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
  await sleep(300);
  ok("Esc closes the start page when sessions exist", await ev("!document.querySelector('#start.on')"));
  await ev("openSettings('about');true");
  await sleep(400);
  ok("About shows the version", await ev("document.querySelector('#set').textContent.includes('Version ')"));
  await ev("openSettings('updates');true");
  ok(
    "Updates has the check button",
    await until("[...document.querySelectorAll('#set button')].some(b=>b.textContent==='Check now')", 8000),
  );
  await ev("closeOverlays();true");
  ok("same version: no Finish update chip", await ev("!document.querySelector('#cHost')"));
  await endAll();

  // ---- 4. real registry PATH: a process whose own PATH is bare still finds what the registry lists
  fs.rmSync(path.join(data, "roaming", "tabs.json"), { force: true });
  fs.rmSync(path.join(data, "roaming", "tabs.json.bak"), { force: true });
  await start({ PATH: BASE, CHILLI_TEST_PATH: null });
  c = await connect(port);
  await width(1440);
  await until("!!document.querySelector('#start.on')");
  await click(".sag", "Plain shell");
  await until("tabs.length===1");
  await sleep(4000);
  await ev(
    "post('I'+active.id+'\\nif(Get-Command git.exe,node.exe -ErrorAction SilentlyContinue){\"fresh-\"+\"path-ok\"}\\r');true",
  );
  await sleep(2500);
  ok("new session gets the PATH from the registry, not the old one", (await text()).includes("fresh-path-ok"));
  await endAll();

  // ---- 5. WebView2 missing (imitated: Microsoft's own override variable points at an empty folder)
  const nowv = path.join(data, "nowv");
  fs.mkdirSync(nowv, { recursive: true });
  p = await start({ WEBVIEW2_BROWSER_EXECUTABLE_FOLDER: nowv }, 1000);
  const wins = ps(
    "-File",
    path.join(root, "tests", "win-text.ps1"),
    "-ProcessId",
    String(p.pid),
    "-Shot",
    shots ? path.join(shots, "webview2-missing.png") : "",
  );
  const wt = wins.stdout || "";
  ok(
    "WebView2 missing: plain page with Microsoft's link, no crash box",
    /One Windows part is missing/.test(wt) &&
      /developer\.microsoft\.com\/microsoft-edge\/webview2/.test(wt) &&
      !/Unhandled exception/i.test(wt),
  );
  if (!/One Windows/.test(wt)) console.log(wt, wins.stderr);
  ps("-Command", `Stop-Process -Id ${p.pid}`);
  console.log(`${n - bad}/${n} passed`);
  process.exit(bad ? 1 : 0);
})().catch(e => {
  console.error("STOPPED:", e.message);
  console.log(`${n - bad}/${n} passed before the stop`);
  process.exit(1);
});
