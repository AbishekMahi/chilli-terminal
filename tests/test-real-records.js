// What the page hands to the watcher gate for every real screen (tests/fixtures/real-prompts), written to
// tests/fixtures/real-records/screens.json for the C# tests (tests/cs/WatchRecordTests.cs). Fails when the file is old.
//   node tests/test-real-records.js [--write]        + the page's own last rule (watcherMayYes)
"use strict";
const fs = require("fs"),
  path = require("path"),
  D = require("../web/uiagent-dialog.js"),
  P = path.join(__dirname, "fixtures", "real-prompts"),
  F = path.join(__dirname, "fixtures", "real-records", "screens.json");
let fail = 0,
  pass = 0;
const T = (n, ok, info) => {
  ok ? pass++ : fail++;
  console.log((ok ? "PASS " : "FAIL ") + n + (ok ? "" : " :: " + JSON.stringify(info)));
};
const out = {},
  R = {};
for (const f of fs
  .readdirSync(P)
  .filter(x => x.endsWith(".json"))
  .sort()) {
  const j = JSON.parse(fs.readFileSync(path.join(P, f), "utf8")),
    r = D.recognizeRows(
      j.lines.slice(j.base).map(x => x[1]),
      j.cols,
    ),
    n = f.slice(0, -5);
  r.full = r.kind === "tool" && r.hidden === false && !D.promptText(r.region).redacted;
  R[n] = r;
  out[n] =
    r.kind === "tool"
      ? {
          kind: "tool",
          real: true,
          whole: r.full,
          tool: r.tool,
          header: r.header,
          about: r.about,
          note: r.note,
          question: r.question,
          rows: r.full ? r.command : [],
          options: r.options,
          command: D.promptText(r.detail).lines,
          redacted: !r.full,
          promptHash: "00112233445566",
        }
      : { kind: r.kind };
}
const text = JSON.stringify(out, null, 1) + "\n";
if (process.argv.includes("--write")) fs.writeFileSync(F, text);
T(
  "screens.json is what the page reads today",
  fs.existsSync(F) && fs.readFileSync(F, "utf8").replace(/\r\n/g, "\n") === text,
);
const ok = R["bash-fullscreen"];
T(
  "the page: yes only with the window's own check",
  D.watcherMayYes(ok, { realOk: true }) &&
    !D.watcherMayYes(ok, {}) &&
    !D.watcherMayYes(ok, null) &&
    !D.watcherMayYes(ok, { realOk: "true" }) &&
    !D.watcherMayYes(ok, { ownerOk: true }) &&
    !D.agentMayYes(ok),
);
T(
  "the page: never for a cut, masked, noted or non-tool question, whatever the window says",
  [
    { ...ok, full: false },
    { ...ok, hidden: true },
    { ...ok, note: "x" },
    { ...ok, real: false },
    { ...ok, yes: 2 },
    { ...ok, options: ok.options.map(o => ({ ...o, role: o.role === "other" ? "yes" : o.role })) },
    R["ask-question"],
    R["bash-long-fullscreen"],
    R["bash-lookalike-inside"],
    null,
  ].every(r => !D.watcherMayYes(r, { realOk: true })),
);
const ui = require("./source.js").read("web/ui-agent.js");
T(
  "the page sends option 1 for yes and re-reads the question first",
  /const (\w+)=question\(D,\w+\);.{0,400}if\(\w+!==a\.promptHash\)return.{0,600}!D\.agentMayYes\(\1\)&&!D\.watcherMayYes\(\1,a\)\)return/.test(
    ui,
  ),
);
console.log(pass + " passed, " + fail + " failed");
process.exit(fail ? 1 : 0);
