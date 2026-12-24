// The setup program without a window: quiet install, update and uninstall, chilli-cli against the session host of the previous
// version, the commands of the plain zip. Folders, Start menu and registry are redirected as in test-setup-ui.js.
//   node tests/test-setup-quiet.js <old Setup.exe> <new Setup.exe> <zip> <old version> <new version>
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const [s1, s2, zip, V1, V2] = process.argv.slice(2),
  base = path.join(process.env.PUBLIC, "chilli-quiet-test"),
  T = path.join(base, "PC of José தமிழ்"),
  data = path.join(base, "data");
const R = path.join(T, "local", "Programs", "Chilli"),
  S = path.join(R, "Chilli.exe"),
  sleep = ms => new Promise(r => setTimeout(r, ms));
let n = 0,
  bad = 0;
const ok = (name, v, more) => {
  n++;
  if (!v) {
    bad++;
  }
  console.log((v ? "ok   " : "FAIL ") + name + (v || !more ? "" : "\n" + more));
};
const env = {
  ...process.env,
  CHILLI_SETUP_TEST: T,
  CHILLI_PROFILE: "startquiet",
  CHILLI_DATA_DIR: data,
};
const run = (f, a, o = {}) => cp.spawnSync(f, a, { env, encoding: "utf8", windowsHide: true, timeout: 180000, ...o }),
  cli = (dir, ...a) => run("cmd", ["/d", "/c", ".\\chilli-cli.cmd", ...a], { cwd: dir });
const cur = () => {
  try {
    return fs.readFileSync(path.join(R, "current.txt"), "utf8").trim();
  } catch {
    return null;
  }
};
(async () => {
  fs.rmSync(base, { recursive: true, force: true });
  fs.mkdirSync(T, { recursive: true });
  fs.mkdirSync(data, { recursive: true });
  let host;
  try {
    let r = run(s1, ["--quiet"]);
    ok("quiet install", r.status === 0 && cur() === V1, r.stderr);
    host = cp.spawn(path.join(R, "versions", V1, "bin", "Chilli.exe"), ["--daemon"], {
      env,
      stdio: "ignore",
      windowsHide: true,
    });
    await sleep(2500);
    r = run(s2, ["--quiet"]);
    ok(
      "quiet update while the old session host runs",
      r.status === 0 && cur() === V2 && host.exitCode === null,
      r.stderr,
    );
    r = cli(R, "--json", "list");
    ok(
      "chilli-cli of the new version talks to the old session host",
      r.status === 0 && /"ok":\s*true/.test(r.stdout),
      r.stdout + r.stderr,
    );
    fs.renameSync(path.join(R, "current.txt"), path.join(R, "x"));
    r = run(path.join(R, "versions", V2, "bin", "chilli-cli.exe"), ["--json", "list"]);
    ok(
      "without the installation's marker file it is refused",
      r.status !== 0 && /untrusted_host/.test(r.stdout + r.stderr),
      r.stdout + r.stderr,
    );
    fs.renameSync(path.join(R, "x"), path.join(R, "current.txt"));
    // a host without sessions ends by itself after about 10 s: a fresh one for the uninstall steps
    if (host.exitCode === null) host.kill();
    await sleep(800);
    host = cp.spawn(path.join(R, "versions", V2, "bin", "Chilli.exe"), ["--daemon"], {
      env,
      stdio: "ignore",
      windowsHide: true,
    });
    await sleep(1500);
    r = run(S, ["--uninstall", "--quiet"]);
    ok(
      "quiet uninstall refuses while it runs",
      r.status === 1 && fs.existsSync(S) && host.exitCode === null,
      "exit " + r.status + ", host " + host.exitCode + " " + r.stderr,
    );
    for (const d of ["local", "roaming"]) {
      fs.mkdirSync(path.join(T, d, "Chilli"), { recursive: true });
      fs.writeFileSync(path.join(T, d, "Chilli", "a.json"), "{}");
    }
    fs.mkdirSync(path.join(base, "elsewhere"));
    fs.writeFileSync(path.join(base, "elsewhere", "mine.txt"), "x");
    fs.symlinkSync(path.join(base, "elsewhere"), path.join(T, "local", "Chilli", "link"), "junction");
    r = run(S, ["--uninstall", "--quiet", "--end-sessions", "--delete-data"]);
    for (let i = 0; i < 40 && fs.existsSync(R); i++) await sleep(500);
    await sleep(1500);
    ok(
      "quiet uninstall with --end-sessions --delete-data: program, host and settings are gone",
      !fs.existsSync(R) &&
        !fs.existsSync(path.join(T, "local", "Chilli")) &&
        !fs.existsSync(path.join(T, "roaming", "Chilli")) &&
        (host.exitCode !== null || host.signalCode !== null),
    );
    ok("a linked folder inside the settings is not followed", fs.existsSync(path.join(base, "elsewhere", "mine.txt")));
    const Z = path.join(base, "unpacked ஜிப் é");
    fs.mkdirSync(Z);
    run("powershell", ["-NoProfile", "-Command", "Expand-Archive -LiteralPath $env:Z1 -DestinationPath $env:Z2"], {
      env: { ...env, Z1: zip, Z2: Z },
    });
    const top = path.join(Z, fs.readdirSync(Z)[0]),
      names = fs.readdirSync(top);
    ok(
      "zip: few files at the top (" + names.join(", ") + ")",
      names.includes("Chilli.exe") && names.includes("README.txt") && names.length <= 7,
    );
    r = cli(top, "--help");
    ok(
      "zip: chilli-cli.cmd works (Tamil and accents in the path)",
      /chilli-cli/i.test(r.stdout + r.stderr) && !/not recognized|cannot find/i.test(r.stderr),
      r.stdout + r.stderr,
    );
  } finally {
    try {
      host && host.kill();
    } catch {}
    await sleep(800);
    try {
      fs.rmSync(base, { recursive: true, force: true });
    } catch {}
  }
  console.log(`${n - bad}/${n} passed`);
  process.exit(bad ? 1 : 0);
})();
