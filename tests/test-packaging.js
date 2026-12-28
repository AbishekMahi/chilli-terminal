// packaging/make-packages.js: the Homebrew cask and the winget manifests of a release, and what it refuses.
//   node tests/test-packaging.js
"use strict";
const fs = require("fs"),
  os = require("os"),
  path = require("path"),
  cp = require("child_process"),
  crypto = require("crypto");
const { makePackages } = require("../packaging/make-packages.js");
const read = file => fs.readFileSync(path.join(__dirname, "..", file), "utf8");

let n = 0,
  bad = 0;
const ok = (name, v) => {
  n++;
  if (!v) bad++;
  console.log((v ? "ok   " : "FAIL ") + name);
};
const refuses = (name, version, sums, why) => {
  let said = "";
  try {
    makePackages(version, sums);
  } catch (e) {
    said = e.message;
  }
  ok("refuses " + name, why.test(said));
};

const V = "12.3.4",
  [MAC, SETUP, ZIP] = [`Chilli-${V}-mac-arm64.zip`, `Chilli-${V}-Setup.exe`, `Chilli-${V}-win-x64.zip`];
const sum = c => c.repeat(64),
  line = (c, name) => `${sum(c)}  ${name}\n`;
const good = line("a", SETUP) + line("b", ZIP) + line("c", MAC);

const made = makePackages(V, good),
  names = Object.keys(made),
  file = end => made[names.find(x => x.endsWith(end))] || "";
const cask = file(".rb"),
  installer = file(".installer.yaml"),
  locale = file(".locale.en-US.yaml");

ok(
  "one cask and three winget manifests, in the folders of a tap and of winget-pkgs",
  names.length === 4 &&
    names.includes("homebrew/Casks/chilli-terminal.rb") &&
    names.includes(`winget/manifests/a/AbishekMahi/Chilli/${V}/AbishekMahi.Chilli.yaml`),
);
ok(
  "checksum lines of Windows PowerShell and of sha256sum -b are read",
  !!makePackages(V, good.replace(/\n/g, "\r\n").replace("  ", " *")),
);
ok("the cask has the checksum of the Mac file", cask.includes(`sha256 "${sum("c")}"`));
ok("the cask says that the app updates itself", /^ {2}auto_updates true$/m.test(cask));
ok(
  "the cask refuses while Chilli runs, also from inside Chilli",
  /uninstall_preflight_steps/.test(cask) && /pgrep -a -f/.test(cask),
);
ok("the cask says what macOS shows the first time", cask.includes('click "Open Anyway"'));
ok(
  "nothing switches off a protection of the system",
  !names.some(x => /quarantine|xattr|spctl|--no-verify|SmartScreen/i.test(made[x])),
);
ok(
  "uninstall deletes only the app and ends no program; settings go only with zap",
  !/^ {2}uninstall |terminate_process|pkill|killall/m.test(cask) && /^ {2}zap trash: \[$/m.test(cask),
);
ok(
  "winget installs the Setup file, for one user, with its checksum",
  installer.includes(`/v${V}/${SETUP}`) &&
    installer.includes(`InstallerSha256: ${sum("A")}`) &&
    /^Scope: user$/m.test(installer),
);
ok(
  "winget: an upgrade of all programs leaves Chilli to its own updater",
  /^RequireExplicitUpgrade: true$/m.test(installer),
);

// the names winget relies on are those of the setup program
const setup = read("tools/setup/Setup.cs");
const switches = [...installer.matchAll(/^ {2}Silent\w*: (\S+)$/gm)].map(m => m[1]);
ok(
  "the silent switches are ones Setup reads",
  switches.length === 2 && switches.every(s => setup.includes(`args.Contains("${s}")`)),
);
const product = installer.match(/^ProductCode: (.+)$/m)[1];
ok("the product code is the uninstall entry of Setup", setup.includes(`CurrentVersion\\Uninstall\\${product}";`));
ok(
  "name and publisher are those of the uninstall entry",
  setup.includes(`"DisplayName", "${locale.match(/^PackageName: (.+)$/m)[1]}"`) &&
    setup.includes(`"Publisher", "${locale.match(/^Publisher: (.+)$/m)[1]}"`),
);
ok("the publisher is the one in LICENSE", read("LICENSE").includes("2026 " + locale.match(/^Publisher: (.+)$/m)[1]));
const workflow = read(".github/workflows/release.yml");
// every name the release puts into SHA256SUMS.txt is accepted; a fixed name is a copy, so it has the same checksum
const command = workflow.replace(/\\\r?\n\s*/g, "").match(/sha256sum (.+) > SHA256SUMS\.txt/)[1];
const listed = command.match(/[^\s"]+/g).map(name => name.replace("$version", V));
const same = name => (/Setup/.test(name) ? "a" : /win|portable/.test(name) ? "b" : "c");
let fromRelease = "";
try {
  fromRelease = makePackages(V, listed.map(name => line(same(name), name)).join(""))[
    "homebrew/Casks/chilli-terminal.rb"
  ];
} catch (e) {
  console.log(e.message);
}
ok(
  "the checksum list of release.yml is read",
  fromRelease === cask && [MAC, SETUP, ZIP].every(name => listed.includes(name)),
);

const copies =
  line("a", "Chilli-Windows-Setup.exe") + line("b", "Chilli-Windows-portable.zip") + line("c", "Chilli-Mac.zip");
const withCopies = makePackages(V, good + copies);
ok(
  "copies with fixed names are accepted, and the packages keep the names with the version",
  JSON.stringify(withCopies) === JSON.stringify(made) && !/Chilli-(Windows|Mac)/.test(JSON.stringify(made)),
);
refuses("a copy that is another file", V, good + line("d", "Chilli-Mac.zip"), /not the same file/);
refuses("copies without the files with the version", V, copies, /No checksum/);

refuses("a version with a v", "v" + V, good, /not a version/);
refuses("a version that is a path", "../1.2", good, /not a version/);
refuses("the checksums of another version", "12.3.5", good, /not a download/);
refuses("a missing checksum", V, line("a", SETUP) + line("c", MAC), /No checksum/);
refuses("an empty file", V, "", /Not a checksum line/);
refuses("a short checksum", V, good.replace(sum("b"), "b".repeat(63)), /Not a checksum line/);
refuses("a placeholder of zeros", V, good.replace(sum("b"), sum("0")), /placeholder/);
refuses("a file listed twice", V, good + line("d", ZIP), /twice/);
refuses("another file in the list", V, good + line("d", "other.exe"), /not a download/);
refuses("text that is no checksum", V, good + "hello\n", /Not a checksum line/);
refuses("the same checksum for two files", V, good.replace(sum("b"), sum("a")), /same checksum/);

// the command: files beside the checksum list are checked against it, and nothing is written when one differs
const dir = fs.mkdtempSync(path.join(os.tmpdir(), "chilli-packaging-"));
try {
  const content = { [SETUP]: "setup", [ZIP]: "zip", [MAC]: "mac" };
  for (const [name, text] of Object.entries(content)) fs.writeFileSync(path.join(dir, name), text);
  fs.writeFileSync(
    path.join(dir, "SHA256SUMS.txt"),
    Object.entries(content)
      .map(([name, text]) => `${crypto.createHash("sha256").update(text).digest("hex")}  ${name}\n`)
      .join(""),
  );
  const run = out =>
    cp.spawnSync(
      process.execPath,
      [path.join(__dirname, "..", "packaging", "make-packages.js"), V, path.join(dir, "SHA256SUMS.txt"), "--out", out],
      { encoding: "utf8", windowsHide: true },
    );
  let r = run(path.join(dir, "out"));
  ok(
    "the command writes the files",
    r.status === 0 && fs.existsSync(path.join(dir, "out", "homebrew", "Casks", "chilli-terminal.rb")),
  );
  fs.writeFileSync(path.join(dir, ZIP), "changed");
  r = run(path.join(dir, "out2"));
  ok(
    "the command refuses a download that does not match",
    r.status === 1 && r.stderr.includes("does not match") && !fs.existsSync(path.join(dir, "out2")),
  );
} finally {
  fs.rmSync(dir, { recursive: true, force: true });
}

console.log(`${n - bad}/${n} passed`);
process.exit(bad ? 1 : 0);
