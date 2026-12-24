// The rules for scripts that open test windows, checked as text (nothing is started).   node tests/test-window-scripts.js
// Hidden windows come from the app itself (app/TestWindow.cs); scripts/quiet.ps1 waits until nobody uses the PC.
"use strict";
const fs = require("fs"),
  path = require("path"),
  root = path.join(__dirname, "..");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n + (x ? "  " + x : ""));
};
const dirs = ["scripts", "tests", "tests/readme-shots"],
  list = e =>
    dirs.flatMap(d =>
      fs
        .readdirSync(path.join(root, d))
        .filter(f => f.endsWith(e))
        .map(f => d + "/" + f),
    );
const { raw: read, read: readCode, calls, ui: windowSource } = require("./source.js");
const TOOLS = new Set([
  "scripts/test-instance.ps1",
  "scripts/test-window.ps1",
  "scripts/window-shot.ps1",
  "scripts/quiet.ps1",
  "scripts/window-test.ps1",
  "scripts/cli-test.ps1",
  "scripts/run-window-tests.ps1",
  "tests/win-text.ps1",
]); // win-text: puts the setup program's window (started hidden) off-screen   // used by the others, or guarded by their own code
const runner = read("scripts/run-window-tests.ps1");
for (const f of list(".ps1")) {
  const s = read(f)
      .split(/\r?\n/)
      .filter(l => !/^\s*#/.test(l))
      .join("\n"),
    name = path.basename(f);
  ok(f + ": starts nothing minimised (a hidden test window has no taskbar to go to)", !/WindowStyle Minimized/.test(s));
  if (!TOOLS.has(f)) {
    ok(
      f + ": does not place windows itself",
      !/SetWindowPos|MoveWindow|SetForegroundWindow|test-window\.ps1[^\n]*(-X|-Y|-Bottom|-Top)\b/.test(s),
    );
    // Every script that can start a window, directly, through the shared library or through a test that starts its own.
    if (
      /window-test\.ps1|test-window\.ps1|test-instance\.ps1|test-(start|setup)-ui|Start-(TestWindow|Process\s+(-FilePath\s+)?\$[Ee]xe)/.test(
        s,
      )
    ) {
      ok(f + ": waits until nobody uses the PC", /^Assert-UserAway$/m.test(s) && /(quiet|window-test)\.ps1/.test(s));
      const entry = name.replace(/^test-|\.ps1$/g, "");
      ok(
        f + ": is in the runner's list or named there with a reason",
        runner.includes('"' + name + '"') || runner.includes('New-TestEntry "' + entry + '"'),
      );
    }
  }
  for (const l of s.split("\n")) {
    if (!/Start-Process\s/.test(l) || /Start-Process calc/.test(l)) continue;
    ok(
      f + ": no visible console",
      /WindowStyle Hidden|-NoNewWindow/.test(l) || /Start-Process\s+(-FilePath\s+)?\$(Test\.)?[Ee]xe/.test(l),
      l.trim().slice(0, 120),
    );
  }
  if (/ProcessStartInfo/.test(s)) ok(f + ": ProcessStartInfo without a window", /CreateNoWindow = \$true/.test(s));
}
for (const f of list(".js")) {
  if (/fake-/.test(f)) continue;
  const code = readCode(f);
  for (const name of ["spawn", "spawnSync", "execFile", "execFileSync"])
    for (const [start, end] of calls(code, name)) {
      const call = code.slice(start, end);
      ok(f + ": child programs without a console window", /\bwindowsHide:true\b/.test(call), call.slice(0, 160));
    }
}
const files = [
  ...[...runner.matchAll(/^ {2}"([\w-]+\.ps1)" =/gm)].map(m => m[1]),
  ...[...runner.matchAll(/New-TestEntry "([\w-]+)"/g)].map(m => "test-" + m[1] + ".ps1"),
];
const lost = files.filter(f => !dirs.some(d => fs.existsSync(path.join(root, d, f))));
ok("every file the runner names exists", files.length > 25 && !lost.length, lost.join());
// the app side: everything that could show something on a screen goes through app/TestWindow.cs
const cs = fs
  .readdirSync(path.join(root, "app"))
  .filter(f => f.endsWith(".cs") && f !== "TestWindow.cs")
  .map(f => ["app/" + f, readCode("app/" + f)]);
for (const [f, s] of cs) {
  ok(f + ": programs outside Chilli only through ShellOpen", !/Process\.Start\([^;]*UseShellExecute = true/.test(s));
  ok(f + ": dialogs only through AskDialog", !/\.ShowDialog\(|MessageBox\.Show/.test(s));
}
const ui = windowSource();
ok(
  "moving, tray, flashing, raising and 'on top' ask first",
  /KeepTestWindowOff\(ref m\)/.test(ui) &&
    /void Toast\([^)]*\)\s*\{\s*if \(TestHidden\) return;/.test(ui) &&
    /ActiveForm != null \|\| TestHidden/.test(ui) &&
    /if \(TestHidden\) return;.{0,200}(?:Show\(\); Activate\(\)|SetForegroundWindow\(Handle\))/.test(ui) &&
    /case "top": if \(!TestHidden\)/.test(ui),
);
// a window test with a typing error would only be noticed in the long run with the user away
for (const f of list(".js")) {
  let e = "";
  try {
    new (require("vm").Script)(require("module").wrap(read(f).replace(/^#!.*/, "")), { filename: f });
  } catch (x) {
    e = String(x.message) + " " + String(x.stack).split("\n")[0];
  }
  ok(f + ": no typing error", !e, e);
}
console.log(pass + "/" + (pass + fail) + " passed");
process.exit(fail ? 1 : 0);
