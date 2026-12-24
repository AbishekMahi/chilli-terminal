// Stands in for `claude` in the isolated profile "away" only (scripts/test-away.ps1). Writes a transcript in Claude Code's
// shape into the profile's own projects folder; what it does depends on the name of the folder it runs in:
//   setlist-app  tests pass, then two more edits     tour-site  tests fail     encore-api  passes, prints a spinner until <dir>\stop
"use strict";
const fs = require("fs"),
  path = require("path"),
  F = require("./activity-fixtures.js");
const root = process.env.CHILLI_CLAUDE_PROJECTS;
if (!root || !/\.test-profile[\\/]/i.test(root)) {
  console.log("needs CHILLI_CLAUDE_PROJECTS inside .test-profile");
  process.exit(2);
}
const i = process.argv.indexOf("--session-id"),
  sid = i > 0 ? process.argv[i + 1] : "";
if (!/^[0-9a-f-]{36}$/i.test(sid)) process.exit(2);
const cwd = process.cwd(),
  which = path.basename(cwd),
  dir = path.join(root, cwd.replace(/[^A-Za-z0-9]/g, "-"));
fs.mkdirSync(dir, { recursive: true });
let n = 0;
const L = [],
  made = [];
F.session(Date.now() - 100000); // clock: about 100 s ago, every line moves it on
const bash = (command, out, exit) => {
  const id = "aw" + ++n;
  L.push(F.use(id, "Bash", { command }));
  L.push(
    F.res(
      id,
      (exit ? "Exit code " + exit + "\n" : "") + out,
      { isError: !!exit, tur: { stdout: out, stderr: "", interrupted: false } },
      1,
    ),
  );
};
const file = (tool, rel, text) => {
  const id = "aw" + ++n,
    p = path.join(cwd, rel);
  fs.mkdirSync(path.dirname(p), { recursive: true });
  fs.writeFileSync(p, text);
  const at = new Date(Date.parse(F.tick(0.1)));
  fs.utimesSync(p, at, at);
  made.push(p);
  L.push(F.use(id, tool, { file_path: p }));
  L.push(
    F.res(
      id,
      tool === "Write" ? "File created successfully at: " + p : "The file " + p + " has been updated.",
      {},
      0.2,
    ),
  );
};
if (which === "setlist-app") {
  bash("ls src", "export.ts");
  bash("npm install csv-stringify", "added 1 package");
  file("Edit", "src/export.ts", "export const a = 1;\n");
  bash("npm test", "Tests:       14 passed, 14 total");
  file("Edit", "src/cli.ts", "// cli\n");
  file("Write", "notes/encore.md", "# Encore\n\nHarbour Song\n");
  bash("git push origin main", "error: failed to push some refs", 1);
} else if (which === "tour-site") {
  file("Edit", "pages/dates.tsx", "// dates\n");
  bash("npx vitest run", "Tests  2 failed | 11 passed (13)", 1);
} else {
  file("Write", "api/songs-with-a-very-long-file-name-that-needs-to-be-shortened-somewhere.ts", "// songs\n");
  bash("export API_TOKEN=abcd1234efgh5678 && npm run seed", "ok");
  bash("npm test 2>&1 | tail -3", "Tests:       9 passed, 9 total");
}
// creation time = write time, as if the agent had really made them then (node cannot set it)
require("child_process").execFileSync("powershell", [
  "-NoProfile",
  "-c",
  made.map(p => "$f=Get-Item -LiteralPath '" + p + "';$f.CreationTime=$f.LastWriteTime").join(";"),
]);
fs.writeFileSync(path.join(dir, sid + ".jsonl"), L.join("\n") + "\n");
process.stdout.write("\u2733 fake agent in " + which + "\r\n");
const stop = path.join(cwd, "stop");
let k = 0;
setInterval(() => {
  if (which === "encore-api" && !fs.existsSync(stop)) process.stdout.write("\r\u2733 Working\u2026 " + ++k + "   ");
}, 250);
