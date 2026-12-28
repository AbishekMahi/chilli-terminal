// Updating inside the real Mac app, in a window that nobody sees and with data of its own: to another version and back while a
// command runs in a session. The releases come from a folder (app-mac/MacTest.cs, test builds only).
//   CHILLI_TEST_BUILD=1 scripts/build-mac.sh <folder>          twice, the second time with another version in
//                                                              app-mac/Chilli.Mac.csproj
//   node tests/test-mac-update.js "<first>/Chilli Terminal.app" "<second>/Chilli Terminal.app"
"use strict";
const fs = require("fs"),
  os = require("os"),
  path = require("path"),
  crypto = require("crypto"),
  cp = require("child_process");
const [first, second] = process.argv.slice(2);
if (process.platform !== "darwin" || !first || !second) {
  console.log("skipped: needs a Mac and two test builds of the app");
  process.exit(0);
}

const root = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), "chilli-upd-"))),
  drive = path.join(root, "drive"),
  work = path.join(root, "work"),
  feed = path.join(root, "feed"),
  app = path.join(root, "install", "Chilli Terminal.app"),
  exe = path.join(app, "Contents/MacOS/Chilli"),
  count = path.join(root, "count.txt"),
  said = path.join(root, "cli.txt");
for (const d of [drive, work, feed, path.dirname(app)]) fs.mkdirSync(d);
// nothing of a Chilli this test may itself run in: not its variables, not its chilli-cli
const outside = Object.fromEntries(Object.entries(process.env).filter(([k]) => !k.startsWith("CHILLI_")));
outside.PATH = (outside.PATH || "")
  .split(":")
  .filter(d => !d.includes("Chilli Terminal.app"))
  .join(":");
const env = {
  ...outside,
  CHILLI_PROFILE: "macupdate",
  CHILLI_DATA_DIR: path.join(root, "data"),
  CHILLI_TEST_HIDDEN: "1",
  CHILLI_TEST_DRIVE: drive,
  CHILLI_TEST_UPDATES: feed,
};
const run = (program, ...args) => cp.execFileSync(program, args, { encoding: "utf8", windowsHide: true });
const version = a =>
  run("/usr/libexec/PlistBuddy", "-c", "Print CFBundleShortVersionString", path.join(a, "Contents/Info.plist")).trim();
const sleep = ms => new Promise(r => setTimeout(r, ms));
// every process this test started has its folder in its command line or program file
const processes = () =>
  run("/bin/ps", "-axo", "pid=,command=")
    .split("\n")
    .map(l => l.trim().match(/^(\d+) (.*)$/))
    .filter(m => m && m[2].includes(root) && +m[1] !== process.pid)
    .map(m => ({ pid: +m[1], line: m[2] }));
const windows = () => processes().filter(p => p.line === exe || p.line.startsWith(exe + " --cwd"));
const hosts = () => processes().filter(p => p.line.includes(" --daemon"));
let bad = 0,
  total = 0;
function ok(name, good, more) {
  total++;
  if (!good) bad++;
  console.log((good ? "PASS " : "FAIL ") + name + (more === undefined ? "" : "  " + JSON.stringify(more)));
}

let calls = 0;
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
  fs.rmSync(f + ".js", { force: true });
  throw new Error("no answer from the window: " + js.slice(0, 80));
}
async function until(fn, ms = 30000) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(300)) {
    const r = await Promise.resolve()
      .then(fn)
      .catch(() => null);
    if (r) return r;
  }
  return null;
}
const page = (js, ms) => until(() => ev(js), ms);
const lines = () => fs.readFileSync(count, "utf8").trim().split("\n");

// the releases folder: each app as the zip a release has, its checksum, and the list
function publish(apps) {
  const list = apps.map(a => {
    const v = version(a),
      name = `Chilli-${v}-mac-arm64.zip`,
      dir = path.join(feed, "v" + v);
    fs.mkdirSync(dir, { recursive: true });
    run("/usr/bin/ditto", "-c", "-k", "--keepParent", "--norsrc", a, path.join(dir, name));
    const sum = crypto
      .createHash("sha256")
      .update(fs.readFileSync(path.join(dir, name)))
      .digest("hex");
    fs.writeFileSync(path.join(dir, "SHA256SUMS.txt"), `${sum}  ${name}\n`);
    return { tag_name: "v" + v, body: "test", assets: [{ name }, { name: "SHA256SUMS.txt" }] };
  });
  fs.writeFileSync(path.join(feed, "releases.json"), JSON.stringify(list));
}

const downloads = path.join(root, "data", "local", "updates");
const held = () => (fs.existsSync(downloads) ? fs.readdirSync(downloads) : []);
const chip = () => ev("document.querySelector('#cUpdate')?.textContent??''");
const toggle = () => ev(`(document.querySelector('[aria-label="Download new versions ahead of time"]').click(),true)`);

// Downloaded ahead of time: only the restart is asked, switched off the file goes, and it comes back.
async function ahead(v, pid) {
  await ev("(openSettings('updates'),Updates.check(true),true)");
  ok("ahead: the chip asks for a restart", !!(await until(async () => (await chip()) === `Restart to update to ${v}`)));
  ok("ahead: one checked file waits", held().join() === `Chilli-${v}-mac-arm64.zip`, held());
  await sleep(3000);
  ok("ahead: nothing restarts by itself", windows()[0]?.pid === pid);
  await toggle();
  ok("ahead: switched off, the file goes", !!(await until(() => !held().length)), held());
  ok("ahead: and the chip is as before", (await chip()) === `Update to ${v}`, await chip());
  await toggle();
  ok("ahead: switched on, it is fetched again", !!(await until(() => held().join().endsWith(".zip"))), held());
  await page("document.querySelector('#cUpdate').textContent.startsWith('Restart')");
}

// Settings > Updates, the button of one version, then the yes: as a user does it
async function install(v) {
  await ev("(openSettings('updates'),true)");
  await page("Updates.state.list.length>0");
  await ev(`(Updates.check(true),true)`);
  await page(`!![...document.querySelectorAll('.uplist details')].find(d=>d.querySelector('b').textContent==='${v}')`);
  await ev(
    `([...document.querySelectorAll('.uplist details')].find(d=>d.querySelector('b').textContent==='${v}').querySelector('button').click(),true)`,
  );
  await page("[...document.querySelectorAll('#cfm button')].some(b=>/^Restart/.test(b.textContent))");
  await ev("([...document.querySelectorAll('#cfm button')].find(b=>/^Restart/.test(b.textContent)).click(),true)");
}
const toast = () => ev("document.body.innerText.match(/The update did not work[^\\n]*/)?.[0]??null");

async function change(v, sid, shell, host, how = install) {
  const before = windows()[0].pid,
    n = lines().length;
  await how(v);
  const gone = await until(() => !processes().some(p => p.pid === before), 90000);
  ok(`${v}: the old window closed`, !!gone, gone ? undefined : await toast().catch(() => null));
  const back = await until(() => windows().find(p => p.pid !== before));
  ok(`${v}: a new window opened`, !!back);
  ok(`${v}: the app at the place is this version`, version(app) === v, version(app));
  run("/usr/bin/codesign", "--verify", "--strict", app);
  ok(`${v}: the session is back`, !!(await page(`tabs.length&&active&&active.id===${sid}`, 60000)));
  ok(`${v}: the same session host`, hosts().length === 1 && hosts()[0].pid === host, hosts());
  await sleep(3000);
  const now = lines();
  ok(
    `${v}: the command ran on in the same shell`,
    now.length > n + 2 && now.every((l, i) => l === `${i} ${shell}`),
    now.slice(-2),
  );
  // the command also asks chilli-cli, which is of the version now in place, and it has to trust the session host
  fs.rmSync(said, { force: true });
  const answer = await until(() => fs.readFileSync(said, "utf8"));
  ok(`${v}: chilli-cli reaches the session host`, !!answer && answer.startsWith("exit 0"), answer?.slice(0, 200));
  ok(`${v}: the window shows the version`, !!(await page(`Updates.state.mine==='${v}'`)));
}

async function main() {
  const a = version(first),
    b = version(second);
  run("/usr/bin/ditto", first, app);
  // a version from before the host copies: no mark in Info.plist
  const older = path.join(root, "older", "Chilli Terminal.app");
  run("/usr/bin/ditto", first, older);
  run("/usr/libexec/PlistBuddy", "-c", "Delete ChilliHostCopy", path.join(older, "Contents/Info.plist"));
  run("/usr/libexec/PlistBuddy", "-c", "Set CFBundleShortVersionString 1.5.0", path.join(older, "Contents/Info.plist"));
  run("/usr/bin/codesign", "-f", "-s", "-", older);
  publish([second, first, older]);
  const win = cp.spawn(exe, ["--cwd", work], { env, stdio: "ignore", windowsHide: true });
  if (!(await page("tabs.length&&active&&active.id", 60000))) throw new Error("the window did not start");
  await sleep(2000);
  const sid = await ev("active.id");
  const loop =
    `i=0; while :; do echo "$i $$" >> '${count}'; r=$("$CHILLI_BIN/chilli-cli" list 2>&1); ` +
    `printf 'exit %s\\n%s' $? "$r" > '${said}.tmp'; mv '${said}.tmp' '${said}'; i=$((i+1)); sleep 1; done`;
  await ev(`(post('I'+active.id+'\\n'+${JSON.stringify(loop)}+'\\r'),true)`);
  await until(() => lines().length > 2);
  const shell = lines()[0].split(" ")[1],
    host = hosts()[0];
  ok("the session host runs from its own copy", !!host && host.line.includes("/data/local/host.noindex/"), host?.line);

  // ---- a host copy takes a window only from the program that started it ----
  const copyIn = path.join(root, "data3", "local", "host.noindex");
  run("/bin/mkdir", "-p", copyIn);
  run("/usr/bin/ditto", path.join(root, "data/local/host.noindex"), copyIn);
  const inside = fs.readdirSync(copyIn)[0];
  const forged = cp.spawnSync(
    path.join(copyIn, inside, "Chilli Terminal.app/Contents/MacOS/Chilli"),
    ["--daemon", "--window=" + exe],
    {
      env: { ...env, CHILLI_PROFILE: "macupdate3", CHILLI_DATA_DIR: path.join(root, "data3") },
      timeout: 20000,
      windowsHide: true,
    },
  );
  ok("a host copy started by another program ends at once", forged.status === 2, forged.status);

  // ---- a download that does not match its checksum ----
  const sums = path.join(feed, "v" + b, "SHA256SUMS.txt"),
    good = fs.readFileSync(sums, "utf8");
  fs.writeFileSync(sums, "0".repeat(64) + good.slice(64));
  await install(b);
  ok("a wrong checksum is refused", !!(await until(toast)), await toast());
  ok("and nothing changed", version(app) === a && windows()[0]?.pid === win.pid);
  fs.writeFileSync(sums, good);
  await sleep(6000);

  await ahead(b, win.pid);
  // the file that waited is changed before the click: it is checked again and fetched anew
  fs.writeFileSync(path.join(downloads, `Chilli-${b}-mac-arm64.zip`), "changed");
  await change(b, sid, shell, host.pid, () => ev("(document.querySelector('#cUpdate').click(),true)"));
  ok("ahead: nothing is left of the download", held().length === 0, held());
  ok("the old session host is offered for later", !!(await page("!!document.querySelector('#cHost')")));
  await change(a, sid, shell, host.pid);
  ok("nothing is left beside the app", !!(await until(() => fs.readdirSync(path.dirname(app)).length === 1)));

  await install("1.5.0");
  ok("an older version that cannot reconnect: refused while a session runs", !!(await until(toast)), await toast());
  ok("and nothing changed", version(app) === a);
  await sleep(6000);

  // ---- a session host that runs from the app itself, as earlier versions start it ----
  const old = cp.spawn(exe, ["--daemon"], {
    env: { ...env, CHILLI_PROFILE: "macupdate2", CHILLI_DATA_DIR: path.join(root, "data2") },
    stdio: "ignore",
    windowsHide: true,
  });
  await sleep(1500);
  await install(b);
  ok("a session host in the app: refused", !!(await until(toast)), await toast());
  ok("and it was not touched", old.exitCode === null && version(app) === a);
  old.kill();
  await sleep(6000);

  // ---- "Finish update": the session host moves to the new version ----
  await change(b, sid, shell, host.pid);
  await ev("(document.querySelector('#cHost').click(),true)");
  await ev("([...document.querySelectorAll('#cfm button')].find(x=>/^Restart/.test(x.textContent)).click(),true)");
  const next = await until(() => hosts().find(p => p.pid !== host.pid));
  ok(
    "a new session host from a copy of the new version",
    !!next && next.line.includes(`/host.noindex/${b}-`),
    next?.line,
  );
  ok(
    "the older copy is removed",
    !!(await until(() => fs.readdirSync(path.join(root, "data/local/host.noindex")).length === 1)),
  );
  ok("no chip any more", !!(await page("!document.querySelector('#cHost')")));

  // ---- the app is moved while the sessions live ----
  await ev("CLOSE").catch(() => {});
  await until(() => !windows().length);
  const moved = path.join(root, "moved", "Chilli Terminal.app"),
    kept = hosts()[0].pid,
    shells = () =>
      run("/bin/ps", "-axo", "pid=,ppid=")
        .split("\n")
        .map(l => l.trim().split(/\s+/))
        .filter(c => +c[1] === kept)
        .map(c => c[0])
        .join(),
    before = shells();
  fs.mkdirSync(path.dirname(moved));
  fs.renameSync(app, moved);
  cp.spawn(path.join(moved, "Contents/MacOS/Chilli"), ["--cwd", work], { env, stdio: "ignore", windowsHide: true });
  const told = await page("document.body.innerText.match(/Could not start the part[^\\n]*/)?.[0]??null", 60000);
  ok("a moved app is told where its sessions are", !!told && told.includes(path.dirname(app)), told);
  await sleep(3000);
  // ("Finish update" ended the counting command: the new host has a new shell)
  ok(
    "and the session host and its shell were left running",
    hosts().some(p => p.pid === kept) && shells() === before && before !== "",
    [before, shells()],
  );
}

main()
  .catch(e => {
    bad++;
    console.log("FAIL " + e.stack);
  })
  .finally(async () => {
    for (let i = 0; i < 2; i++) {
      for (const p of processes())
        try {
          process.kill(p.pid, "SIGKILL");
        } catch {}
      await sleep(1000);
    }
    console.log(`${total - bad}/${total} passed   (${root})`);
    process.exit(bad ? 1 : 0);
  });
