// scripts/run-window-tests.ps1 and quiet.ps1 without any window: a throw-away folder with fake tests and a fake idle clock
// (a file with the number of seconds).   node tests/test-window-runner.js
"use strict";
const fs = require("fs"),
  os = require("os"),
  path = require("path"),
  cp = require("child_process"),
  root = path.join(__dirname, "..");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log((c ? "PASS " : "FAIL ") + n + (c || x === undefined ? "" : "  " + JSON.stringify(x).slice(0, 600)));
};
const T = fs.mkdtempSync(path.join(os.tmpdir(), "chilli runner ")),
  S = path.join(T, "scripts"),
  idle = path.join(T, "idle.txt"),
  res = path.join(T, "results", "results.txt");
const put = (f, s) => {
  fs.mkdirSync(path.dirname(path.join(T, f)), { recursive: true });
  fs.writeFileSync(path.join(T, f), s);
};
const fake = s =>
  s
    .replace("(Get-FreeGB) -lt $MinFreeGB", "$false")
    .replace(/\[Quiet\.Idle\]::Seconds\(\)/g, "(Get-FakeIdle)")
    .replace(/Local\\Chilli\.WindowTests/, "Local\\Chilli.WindowTests.fake" + process.pid);
const setIdle = n => fs.writeFileSync(idle, String(n));
const ps = (...a) => {
  const r = cp.spawnSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", ...a], {
    windowsHide: true,
    encoding: "utf8",
    timeout: 120000,
  });
  return { code: r.status, out: (r.stdout || "") + (r.stderr || "") };
};
const run = (...a) => ps(path.join(S, "run-window-tests.ps1"), "-Results", res, ...a);
const lines = () =>
  fs.existsSync(res)
    ? fs
        .readFileSync(res, "utf8")
        .split(/\r?\n/)
        .filter(l => /^(PASS|FAIL|STOP)/.test(l))
    : [];
try {
  put(
    "scripts/quiet.ps1",
    fake(fs.readFileSync(path.join(root, "scripts", "quiet.ps1"), "utf8")) +
      `\nfunction Get-FakeIdle { return [double][IO.File]::ReadAllText('${idle}') }\n`,
  );
  put(
    "scripts/run-window-tests.ps1",
    fake(fs.readFileSync(path.join(root, "scripts", "run-window-tests.ps1"), "utf8")),
  );
  const head = '$ErrorActionPreference = "Stop"\n. (Join-Path $PSScriptRoot "quiet.ps1"); Assert-UserAway\n';
  put(
    "scripts/test-start.ps1",
    head + 'Add-Content (Join-Path $PSScriptRoot "..\\ran.txt") start\nWrite-Host "3 passed, 0 failed"; exit 0\n',
  );
  put(
    "scripts/test-awake.ps1",
    head +
      'Add-Content (Join-Path $PSScriptRoot "..\\ran.txt") awake\nWrite-Host "FAIL a thing"; Write-Host "2 passed, 1 failed"; exit 1\n',
  );
  put(
    "scripts/test-help.ps1",
    head +
      'Add-Content (Join-Path $PSScriptRoot "..\\ran.txt") help\ntry { Invoke-Quiet "node.exe" @((Join-Path $PSScriptRoot "slow.js")) } finally { Add-Content (Join-Path $PSScriptRoot "..\\ran.txt") closed }\n',
  );
  put(
    "scripts/slow.js",
    'require("fs").writeFileSync(require("path").join(__dirname,"..","pid.txt"),String(process.pid));console.log("up");setTimeout(()=>{},+(process.env.SLOW||60000));',
  );
  put(
    "scripts/args.js",
    'console.log(JSON.stringify(process.argv.slice(2)));console.error("err line");console.log("தமிழ்");process.exit(7);',
  );
  put(
    "scripts/w.ps1",
    head +
      '$o = Invoke-Quiet "node.exe" @((Join-Path $PSScriptRoot "args.js"), "a b", "--port", 9, "", @("x","y z")); "OUT " + ($o -join "~"); "CODE $LASTEXITCODE"\n',
  );
  put("app/a.txt", "1");
  put("web/a.txt", "1");
  put("tests/a.txt", "1");
  put("out/Chilli.dll", "one");
  const git = (...a) =>
    cp.execFileSync("git", ["-C", T, "-c", "user.name=t", "-c", "user.email=t@example.org", ...a], {
      windowsHide: true,
      stdio: "ignore",
    });
  git("init", "-q");
  git("add", "-A");
  git("commit", "-qm", "x");

  setIdle(5000);
  let r = ps(path.join(S, "w.ps1"));
  ok(
    "node through quiet.ps1: arguments, output, exit code",
    /OUT .*\["a b","--port","9","x","y z"\]/.test(r.out) && /err line/.test(r.out) && /CODE 7/.test(r.out),
    r,
  );
  setIdle(20);
  r = run("-Only", "start,awake,help");
  ok(
    "user at the PC: nothing starts, exit 3",
    r.code === 3 && /NOT RUN/.test(r.out) && !fs.existsSync(path.join(T, "ran.txt")),
    r,
  );
  r = run("-List");
  ok(
    "-List starts nothing and names what is left out",
    r.code === 0 &&
      /to do start/.test(r.out) &&
      /test-needs-you-real/.test(r.out) &&
      !fs.existsSync(path.join(T, "ran.txt")),
    r,
  );
  // the user comes back while the third test runs
  setIdle(5000);
  const p = cp.spawn(
    "powershell",
    [
      "-NoProfile",
      "-ExecutionPolicy",
      "Bypass",
      "-File",
      path.join(S, "run-window-tests.ps1"),
      "-Results",
      res,
      "-Only",
      "start,awake,help",
    ],
    { windowsHide: true, stdio: "ignore" },
  );
  const ended = new Promise(y => p.on("exit", y)),
    sleep = ms => new Promise(y => setTimeout(y, ms)),
    alive = id => {
      try {
        process.kill(id, 0);
        return true;
      } catch (e) {
        return false;
      }
    };
  (async () => {
    for (let i = 0; i < 300 && !fs.existsSync(path.join(T, "pid.txt")); i++) await sleep(200);
    const second = run("-Only", "start");
    ok("a second run at the same time is refused", second.code === 3 && /Another run/.test(second.out), second);
    const pid = +fs.readFileSync(path.join(T, "pid.txt"), "utf8");
    ok("the third test is running", alive(pid));
    setIdle(1);
    const t0 = Date.now(),
      code = await ended;
    const took = Date.now() - t0;
    await sleep(300);
    ok(
      "user back: stopped within 45 s, exit 3, its program is gone, its clean-up ran",
      code === 3 && took < 45000 && !alive(pid) && /closed/.test(fs.readFileSync(path.join(T, "ran.txt"), "utf8")),
      { code, took },
    );
    let l = lines();
    ok(
      "one line per test: PASS, FAIL with the count, STOP",
      l.length === 3 &&
        /^PASS  start .*3 passed, 0 failed/.test(l[0]) &&
        /^FAIL  awake .*2 passed, 1 failed; 1 FAIL lines/.test(l[1]) &&
        /^STOP  help /.test(l[2]),
      l,
    );
    process.env.SLOW = "300";
    setIdle(5000);
    fs.unlinkSync(path.join(T, "ran.txt"));
    r = run("-Only", "start,awake,help");
    ok(
      "started again: only the stopped one runs, exit 1 because one failed",
      r.code === 1 &&
        /^help\r?\nclosed\r?\n$/.test(fs.readFileSync(path.join(T, "ran.txt"), "utf8")) &&
        /2 of 3 passed, 1 failed: awake/.test(r.out),
      r,
    );
    r = run("-Only", "start,awake,help");
    ok("nothing left to do: no test runs", r.code === 1 && lines().length === 4, r);
    r = run("-Only", "awake", "-Retry");
    ok("-Retry runs the failed one again", lines().length === 5, r);
    put("out/Chilli.dll", "two");
    r = run("-Only", "start");
    ok("a new build makes old results void", lines().length === 6 && r.code === 0, r);
    ok("no personal folder in the results", !fs.readFileSync(res, "utf8").includes(os.homedir()));
  })()
    .catch(e => {
      fail++;
      console.log("FAIL", e);
    })
    .finally(end);
} catch (e) {
  fail++;
  console.log("FAIL", e);
  end();
}
function end() {
  try {
    fs.rmSync(T, { recursive: true, force: true, maxRetries: 5 });
  } catch (e) {}
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
}
