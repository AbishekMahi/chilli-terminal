// The setup program: install, update while a session runs, finish update, go back, repair, a stopped setup, uninstall, the plain
// zip. Run by scripts/test-setup.ps1. CHILLI_SETUP_TEST redirects folders, Start menu and registry into a scratch folder whose
// name has spaces, accents and Tamil letters.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const root = path.join(__dirname, ".."),
  { port } = require("./test-profile.js")("startsetup");
const arg = k => {
  const i = process.argv.indexOf("--" + k);
  return i > 0 ? process.argv[i + 1] : "";
};
const s1 = path.resolve(arg("old")),
  s2 = path.resolve(arg("new")),
  zip = path.resolve(arg("zip")),
  shots = arg("shots"),
  V1 = arg("v1"),
  V2 = arg("v2");
const base = path.join(process.env.PUBLIC, "chilli-setup-test"),
  T = path.join(base, "PC of José தமிழ்"),
  data = path.join(base, "data");
const R = path.join(T, "local", "Programs", "Chilli"),
  S = path.join(R, "Chilli.exe"),
  sleep = ms => new Promise(r => setTimeout(r, ms));
const exeOf = v => path.join(R, "versions", v, "bin", "Chilli.exe"),
  rd = f => {
    try {
      return fs.readFileSync(path.join(R, f), "utf8").trim();
    } catch {
      return null;
    }
  };
let n = 0,
  bad = 0,
  c = null;
const ok = (name, v) => {
  n++;
  if (!v) bad++;
  console.log((v ? "ok   " : "FAIL ") + name);
};
const env = {
  ...process.env,
  CHILLI_SETUP_TEST: T,
  CHILLI_PROFILE: "startsetup",
  CHILLI_DATA_DIR: data,
  CHILLI_CLAUDE_PROJECTS: path.join(data, "claude-projects"),
};
const run = (f, a) => cp.spawnSync(f, a, { env, encoding: "utf8", windowsHide: true, timeout: 180000 });
const bg = (f, a = []) => {
  const p = cp.spawn(f, a, { env, detached: true, stdio: "ignore", windowsHide: true });
  p.unref();
  return p;
};
const ps = (f, ...a) =>
  cp.spawnSync("powershell", ["-NoProfile", "-File", path.join(root, "tests", f), ...a], {
    encoding: "utf8",
    windowsHide: true,
  });
const reg = (k, name = "") =>
  ps("reg-file.ps1", "-File", path.join(T, "registry.dat"), "-Key", k, ...(name ? ["-Name", name] : [])).stdout;
// processes of this test installation only: [{id, image, daemon}]
const procs = () => {
  const o = cp.spawnSync(
    "powershell",
    [
      "-NoProfile",
      "-Command",
      "[Console]::OutputEncoding=[Text.Encoding]::UTF8; ConvertTo-Json -Compress @(Get-CimInstance Win32_Process -Filter \"Name='Chilli.exe'\" | Where-Object { $_.ExecutablePath -like '*\\Public\\chilli-setup-test\\*' } | ForEach-Object { @{ id = $_.ProcessId; image = $_.ExecutablePath; daemon = [bool]($_.CommandLine -match '--daemon') } })",
    ],
    { encoding: "utf8", windowsHide: true },
  ).stdout;
  try {
    return JSON.parse(o || "[]");
  } catch {
    return [];
  }
};
const winp = () => procs().find(p => !p.daemon),
  host = () => procs().find(p => p.daemon);
const ev = x => c.evaluate(x),
  until = async (x, ms = 20000) => {
    const end = Date.now() + ms;
    while (Date.now() < end) {
      if (await ev(x).catch(() => false)) return true;
      await sleep(300);
    }
    return false;
  };
const text = () =>
  ev(
    "(()=>{const b=active.term.buffer.active;let s='';for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l)s+=l.translateToString(true)+'\\n'}return s})()",
  );
const shotWin = (pid, name) =>
  ps("win-text.ps1", "-ProcessId", String(pid), ...(shots ? ["-Shot", path.join(shots, name + ".png")] : [])).stdout;
async function open(exe) {
  bg(S);
  let w;
  for (let i = 0; i < 40 && !(w = winp()); i++) await sleep(300);
  await sleep(4000);
  ps("win-text.ps1", "-ProcessId", String(w.id), "-PlaceWidth", "1440");
  process.env.CHILLI_GUARD_EXE = exe;
  delete require.cache[require.resolve("./cdp.js")];
  c = await require("./cdp.js").connect(port);
  await c.send("Emulation.setDeviceMetricsOverride", { width: 1440, height: 900, deviceScaleFactor: 1, mobile: false });
  return w;
}
async function closeWin() {
  await ev("J({t:'quit',force:true});true").catch(() => {});
  c.close();
  for (let i = 0; i < 30 && winp(); i++) await sleep(300);
}

(async () => {
  fs.rmSync(base, { recursive: true, force: true });
  fs.mkdirSync(path.join(data, "roaming"), { recursive: true });
  fs.mkdirSync(T, { recursive: true });
  if (shots) fs.mkdirSync(shots, { recursive: true });
  fs.writeFileSync(
    path.join(data, "roaming", "config.json"),
    JSON.stringify({
      theme: "warm",
      engine: { gpu: false, extraFlags: `--remote-debugging-port=${port} --disable-backgrounding-occluded-windows` },
    }),
  );
  // ---- the setup window, first install
  let t0 = Date.now(),
    p = bg(s1);
  await sleep(2500);
  ps("win-text.ps1", "-ProcessId", String(p.pid), "-PlaceWidth", "1", "-PlaceHeight", "0");
  await sleep(400);
  let w = shotWin(p.pid, "setup-1-install");
  ok(
    "setup window: version, for you only, the folder",
    w.includes("Install Chilli " + V1) && /needs no administrator/.test(w),
  );
  if (!w.includes("Install Chilli")) console.log(w);
  t0 = Date.now();
  ps("win-text.ps1", "-ProcessId", String(p.pid), "-Click", "Install");
  for (let i = 0; i < 200 && !/is ready/.test(w); i++) {
    await sleep(500);
    w = ps("win-text.ps1", "-ProcessId", String(p.pid)).stdout;
  }
  console.log(`     install took ${Math.round((Date.now() - t0) / 1000)} s`);
  shotWin(p.pid, "setup-2-ready");
  ok("setup window: ready, button to open", /Open Chilli/.test(w));
  ps("win-text.ps1", "-ProcessId", String(p.pid), "-Click", "Close");
  ok(
    "installed: starter, commands, program",
    [
      S,
      path.join(R, "chilli.cmd"),
      path.join(R, "chilli-cli.cmd"),
      exeOf(V1),
      path.join(R, "versions", V1, "web", "index.html"),
      path.join(R, "versions", V1, "chilli-status.js"),
    ].every(f => fs.existsSync(f)) && rd("current.txt") === V1,
  );
  ok("the install folder is easy to read (few files)", fs.readdirSync(R).length <= 9);
  const lnk = fs.readFileSync(path.join(T, "start-menu", "Chilli.lnk"));
  ok(
    "Start menu entry points to the starter (Tamil path) and carries the program id",
    lnk.includes(Buffer.from("José தமிழ்\\local\\Programs\\Chilli\\Chilli.exe", "utf16le")) &&
      lnk.includes(Buffer.from("Chilli.Terminal", "utf16le")),
  );
  const UK = "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Chilli";
  ok(
    "entry in Windows Settings > Apps",
    reg(UK, "DisplayVersion") === V1 && reg(UK, "UninstallString") === `"${S}" --uninstall`,
  );

  // ---- start it and leave a session running
  w = await open(exeOf(V1));
  ok("the starter opens the installed version", w.image === exeOf(V1));
  ok("start page", await until("!!document.querySelector('#start.on')"));
  fs.mkdirSync(path.join(base, "My project"), { recursive: true });
  await ev(
    `(()=>{const i=document.querySelector("#stPath");i.value=${JSON.stringify(path.join(base, "My project"))};i.oninput();document.querySelector('.sag[data-a=shell]').click();return true})()`,
  );
  await until("tabs.length===1&&active.lastOut>0");
  await sleep(4000);
  await ev("post('I'+active.id+'\\n$keep=41+1\\r');true");
  await sleep(800);
  const h1 = host();
  // ---- update while the window is open and the session runs
  p = bg(s2);
  await sleep(2500);
  ps("win-text.ps1", "-ProcessId", String(p.pid), "-PlaceWidth", "1", "-PlaceHeight", "0");
  await sleep(300);
  w = shotWin(p.pid, "setup-3-update");
  ok("update window names both versions", w.includes(`Change Chilli ${V1} to ${V2}`));
  ps("win-text.ps1", "-ProcessId", String(p.pid), "-Click", "Update");
  for (let i = 0; i < 200 && !/is ready/.test(w); i++) {
    await sleep(500);
    w = ps("win-text.ps1", "-ProcessId", String(p.pid)).stdout;
  }
  shotWin(p.pid, "setup-4-reopen");
  ok("update done: offers to reopen the old window", /Reopen the window/.test(w));
  ok("switched, old version kept", rd("current.txt") === V2 && rd("previous.txt") === V1 && fs.existsSync(exeOf(V1)));
  ok("session host was not touched", (host() || {}).id === h1.id);
  c.close();
  ps("win-text.ps1", "-ProcessId", String(p.pid), "-Click", "Reopen the window");
  for (let i = 0; i < 60 && (winp() || {}).image !== exeOf(V2); i++) await sleep(500);
  await sleep(3000);
  w = await open(exeOf(V2));
  ok("the window is now the new version", w.image === exeOf(V2));
  await until("tabs.length===1&&!!active");
  await sleep(1500);
  await ev("post('I'+active.id+'\\necho \"kept-$keep\"\\r');true");
  await sleep(1500);
  ok("the session lived through the update", (await text()).includes("kept-42") && (host() || {}).id === h1.id);
  ok("Finish update chip", await until("!!document.querySelector('#cHost')"));
  let r = cp.spawnSync("cmd", ["/d", "/c", ".\\chilli-cli.cmd", "--json", "list"], {
    cwd: R,
    env,
    encoding: "utf8",
    windowsHide: true,
  });
  ok("chilli-cli of the new version talks to the old session host", r.status === 0 && /"ok":\s*true/.test(r.stdout));
  if (r.status) console.log(r.stdout, r.stderr);
  await ev("document.querySelector('#cHost').click();true");
  await sleep(500);
  if (shots) await c.shot(path.join(shots, "1440-finish-update.png"));
  ok("it says which sessions end", await ev("document.body.textContent.includes('A restart ends this session')"));
  await c.send("Emulation.setDeviceMetricsOverride", { width: 400, height: 900, deviceScaleFactor: 1, mobile: false });
  await sleep(500);
  if (shots) await c.shot(path.join(shots, "400-finish-update.png"));
  await ev(
    "[...document.querySelectorAll('button')].find(b=>b.textContent.startsWith('Restart and end')).click();true",
  );
  for (let i = 0; i < 40 && (host() || {}).image !== exeOf(V2); i++) await sleep(500);
  ok("after it the session host is the new version too", (host() || {}).image === exeOf(V2));
  ok("the session is open again, chip gone", await until("tabs.length===1&&!document.querySelector('#cHost')"));
  await closeWin();

  // ---- go back, repair, a setup that is stopped in the middle
  r = run(S, ["--previous-version", "--quiet"]);
  ok("go back to the earlier version", r.status === 0 && rd("current.txt") === V1 && reg(UK, "DisplayVersion") === V1);
  await open(exeOf(V1));
  ok(
    "the earlier version opens with the newer session host",
    (winp() || {}).image === exeOf(V1) && (await until("tabs.length===1")),
  );
  await closeWin();
  p = bg(s2, ["--quiet"]);
  await sleep(1500);
  try {
    process.kill(p.pid);
  } catch {}
  await sleep(500);
  ok(
    "setup stopped in the middle: the installed version is unchanged",
    rd("current.txt") === V1 && fs.existsSync(exeOf(V1)),
  );
  r = run(s2, ["--quiet"]);
  ok(
    "setup again: works, leftovers are gone",
    r.status === 0 &&
      rd("current.txt").startsWith(V2) &&
      !fs.readdirSync(path.join(R, "versions")).some(x => x.startsWith("new-")),
  );
  if (r.status) console.log(r.stderr);
  // of two more installs of this version at least one must take a second folder, "<version>-r2"
  const repairs = [0, 1].map(() => ({
    status: run(s2, ["--quiet"]).status,
    folder: rd("current.txt"),
    shown: reg(UK, "DisplayVersion"),
  }));
  ok(
    "a repair goes into a second folder, and Windows still shows the plain version (winget compares it)",
    repairs.every(x => x.status === 0 && x.shown === V2) && repairs.some(x => x.folder.startsWith(V2 + "-r")),
    JSON.stringify(repairs),
  );

  // ---- uninstall
  fs.writeFileSync(path.join(R, "my own note.txt"), "x");
  for (const d of ["local", "roaming"]) {
    fs.mkdirSync(path.join(T, d, "Chilli"), { recursive: true });
    fs.writeFileSync(path.join(T, d, "Chilli", "keep.json"), "{}");
  }
  const MK = "Software\\Classes\\Directory\\shell\\Chilli\\command",
    MK2 = "Software\\Classes\\Directory\\Background\\shell\\Chilli\\command";
  ps("reg-file.ps1", "-File", path.join(T, "registry.dat"), "-Key", MK, "-Set", `"${S}" --cwd "%1"`);
  ps("reg-file.ps1", "-File", path.join(T, "registry.dat"), "-Key", MK2, "-Set", '"C:\\Other\\Chilli.exe" --cwd "%V"');
  const hid = (host() || {}).id;
  r = run(S, ["--uninstall", "--quiet"]);
  ok("quiet uninstall refuses while sessions run", r.status === 1 && fs.existsSync(S) && (host() || {}).id === hid);
  p = bg(S, ["--uninstall"]);
  await sleep(3000);
  const un = +cp.spawnSync(
    "powershell",
    [
      "-NoProfile",
      "-Command",
      "(Get-CimInstance Win32_Process -Filter \"Name='Chilli.exe'\" | Where-Object { $_.CommandLine -match '--uninstall-from' }).ProcessId",
    ],
    { windowsHide: true, encoding: "utf8" },
  ).stdout;
  ps("win-text.ps1", "-ProcessId", String(un), "-PlaceWidth", "1", "-PlaceHeight", "0");
  await sleep(300);
  w = shotWin(un, "setup-5-remove");
  ok(
    "uninstall window: sessions will end, settings are asked about",
    /All sessions in it will end/.test(w) && /Also delete my Chilli settings/.test(w),
  );
  ps("win-text.ps1", "-ProcessId", String(un), "-Click", "End sessions and remove");
  for (let i = 0; i < 80 && !/was removed/.test(w); i++) {
    await sleep(500);
    w = ps("win-text.ps1", "-ProcessId", String(un)).stdout;
  }
  shotWin(un, "setup-6-removed");
  ps("win-text.ps1", "-ProcessId", String(un), "-Click", "Close");
  ok("removed completely, no message about leftovers", /settings were kept/.test(w));
  if (!/settings were kept/.test(w)) console.log(w);
  ok(
    "program, Start menu entry and Apps entry are gone, nothing runs",
    !fs.existsSync(S) &&
      !fs.existsSync(path.join(R, "versions")) &&
      !fs.existsSync(path.join(T, "start-menu", "Chilli.lnk")) &&
      reg(UK) === "(no key)" &&
      procs().length === 0,
  );
  ok("Explorer entry: ours removed, another copy's kept", reg(MK) === "(no key)" && reg(MK2).includes("Other"));
  ok(
    "the user's own file and settings stay",
    fs.existsSync(path.join(R, "my own note.txt")) &&
      fs.existsSync(path.join(T, "local", "Chilli", "keep.json")) &&
      fs.existsSync(path.join(T, "roaming", "Chilli", "keep.json")),
  );
  await sleep(5000);
  ok(
    "the temporary uninstall copy deleted itself",
    !fs.readdirSync(require("os").tmpdir()).some(x => /^chilli-uninstall-/.test(x)),
  );
  run(s1, ["--quiet"]);
  r = run(S, ["--uninstall", "--quiet", "--delete-data"]);
  await sleep(12000);
  ok(
    "with --delete-data the settings go too",
    !fs.existsSync(S) &&
      !fs.existsSync(path.join(T, "local", "Chilli")) &&
      !fs.existsSync(path.join(T, "roaming", "Chilli")) &&
      fs.existsSync(path.join(R, "my own note.txt")),
  );

  // ---- the plain zip
  const Z = path.join(base, "unpacked ஜிப் é");
  fs.mkdirSync(Z);
  cp.spawnSync(
    "powershell",
    ["-NoProfile", "-Command", "Expand-Archive -LiteralPath $env:Z1 -DestinationPath $env:Z2"],
    { env: { ...process.env, Z1: zip, Z2: Z }, windowsHide: true },
  );
  const top = path.join(Z, fs.readdirSync(Z)[0]),
    names = fs.readdirSync(top);
  console.log("     zip top folder: " + names.join(", "));
  ok("zip: Chilli.exe is one of a few files", names.includes("Chilli.exe") && names.length <= 7);
  bg(path.join(top, "Chilli.exe"));
  let zw;
  for (let i = 0; i < 40 && !(zw = winp()); i++) await sleep(300);
  ok(
    "zip: Chilli.exe starts the program (Tamil and accents in the path)",
    !!zw && zw.image === path.join(top, "app", "bin", "Chilli.exe"),
  );
  await sleep(4000);
  process.env.CHILLI_GUARD_EXE = path.join(top, "app", "bin", "Chilli.exe");
  ps("win-text.ps1", "-ProcessId", String(zw.id), "-PlaceWidth", "1000");
  c = await require("./cdp.js").connect(port);
  ok(
    "zip: the window works",
    await until("typeof CFG==='object'&&(!!document.querySelector('#start.on')||tabs.length>0)"),
  );
  await ev("J({t:'quitAll',force:true});true").catch(() => {});
  c.close();
  await sleep(3000);
  try {
    fs.rmSync(base, { recursive: true, force: true });
  } catch {}
  console.log(`${n - bad}/${n} passed`);
  process.exit(bad ? 1 : 0);
})().catch(e => {
  console.error("STOPPED:", e.stack);
  console.log(`${n - bad}/${n} passed before the stop`);
  process.exit(1);
});
