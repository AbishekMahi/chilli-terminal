// The C# tests on a Mac:  node scripts/test-mac.js
// The tests spell their folders as C:\work\a. This writes a copy of them below tests/cs/obj with the same places spelled the
// Mac way (/c/work/a), builds that copy with the Mac side of the program and runs it. The tests themselves stay as they are.
// Tests of Windows itself (cmd.exe, short names, device names ...) are named with their reason in tests/cs/mac-skip.txt.
const fs = require("fs"),
  path = require("path"),
  os = require("os"),
  { spawnSync } = require("child_process");
const root = path.join(__dirname, ".."),
  cs = path.join(root, "tests/cs"),
  gen = path.join(cs, "obj/mac-src"),
  out = path.join(cs, "bin/mac");
const drive = (m, d, rest, bs) => "/" + d.toLowerCase() + rest.split(bs).join("/");
function toMac(s, rel) {
  s = s.replace(
    /new (System\.Diagnostics\.)?ProcessStartInfo\("cmd\.exe", "\/c mklink \/J \\"" \+ (\w+) \+ "\\" \\"" \+ (\w+) \+ "\\""\)/g,
    (m, ns, a, b) => `new ${ns || ""}ProcessStartInfo("/bin/ln", "-s \\"" + ${b} + "\\" \\"" + ${a} + "\\"")`,
  );
  s = s.replace(/file:\/\/\/([A-Za-z]):\//g, (m, d) => "file:///" + d.toLowerCase() + "/");
  // "C:\\a\\b" in normal texts, C:\a\b in @"..." texts; the part after the drive goes on until a blank or a sign no path has
  s = s.replace(/(?<![A-Za-z\\])([A-Za-z]):((?:\\\\[^\s\\"'<>|,;()\[\]{}`*?$%&]*)+)/g, (m, d, r) =>
    drive(m, d, r, "\\\\"),
  );
  s = s.replace(/(?<![A-Za-z\\])([A-Za-z]):((?:\\(?!\\?")[^\s\\"'<>|,;()\[\]{}`*?$%&]*)+)/g, (m, d, r, at) =>
    drive(m, d, r, "\\"),
  );
  s = s.replace(/new SecurityIdentifier\("S-1-5-21-[\d-]*?-?(\d+)"\)/g, (m, n) => `new MacUser(${100000 + +n})`); // some other user
  s = s
    .replace(/Path\.Combine\(Environment\.SystemDirectory, "whoami\.exe"\)/g, '"/usr/bin/whoami"')
    .replace(/(sp\.start|root|dir) \+ "\\\\\.\."/g, '$1 + "/.."');
  // is this program keeping the Mac awake? (Windows: the power state)
  s = s.replace(
    /\[System\.Runtime\.InteropServices\.DllImport\("powrprof"\)\]\s+static extern (uint CallNtPowerInformation\([^)]*\));/,
    (m, f) =>
      `static ${f} { using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/pmset", "-g assertions") { RedirectStandardOutput = true })) { state = p.StandardOutput.ReadToEnd().Contains("pid " + Environment.ProcessId + "(") ? 1u : 0u; return 0; } }`,
  );
  if (s.includes("powrprof"))
    throw new Error("The Windows power state is still in a test: its pattern above no longer matches");
  if (rel) s = s.replace(/(?<=")\\\\(?=[\w.])|(?<=[\w.])\\\\(?=[\w.])/g, "/"); // "src\\a.js", root + "\\a.txt"
  return s;
}
const REL = ["GitSafeTests.cs", "RunFilesTests.cs", "WatchRecordTests.cs"];
fs.mkdirSync(gen, { recursive: true });
for (const f of fs.readdirSync(gen)) if (f.endsWith(".cs")) fs.unlinkSync(path.join(gen, f));
for (const f of fs.readdirSync(cs))
  if (f.endsWith(".cs")) {
    const t = fs.readFileSync(path.join(cs, f), "utf8");
    fs.writeFileSync(path.join(gen, f), f === "MacTests.cs" ? t : toMac(t, REL.includes(f)));
  }
const env = { ...process.env, DOTNET_ROLL_FORWARD: "Major" };
const sh = (c, a, o) =>
  spawnSync(c, a, { cwd: root, env, encoding: "utf8", maxBuffer: 1 << 26, windowsHide: true, ...o });
let r = sh("bash", ["app-mac/native/build.sh", out]);
if (r.status) {
  console.log(r.stdout + r.stderr);
  process.exit(1);
}
r = sh("dotnet", [
  "build",
  "tests/cs/SafeTests.csproj",
  "-c",
  "Release",
  "-o",
  out,
  "-nologo",
  "-v",
  "q",
  "-p:MacCopy=1",
]);
if (r.status) {
  console.log([...new Set((r.stdout + r.stderr).split("\n").filter(l => /error/.test(l)))].slice(0, 40).join("\n"));
  process.exit(1);
}
// a temporary folder whose path has no link in it (/var is one) and that the watcher does not take for a public one (/tmp)
const tmp = fs.mkdtempSync(path.join(os.homedir(), "Library/Caches/ct-"));
r = sh("dotnet", [path.join(out, "SafeTests.dll")], {
  env: { ...env, TMPDIR: tmp + "/" },
  timeout: 170000,
  stdio: ["ignore", "pipe", "pipe"],
});
fs.rmSync(tmp, { recursive: true, force: true });
process.stdout.write(r.stdout || "");
process.stderr.write((r.stderr || "").slice(0, 4000));
process.exit(r.status === null ? 1 : r.status);
