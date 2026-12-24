// Launcher options, page side (web/launcher-opts.js): node tests/test-launcher-options.js
// The window checks everything again (tests/cs/LauncherOptionsTests.cs); these cases keep the page's inline validation in step.
"use strict";
const L = require("../web/launcher-opts.js");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n + (x !== undefined ? "  " + JSON.stringify(x) : ""));
};
const P = L.parseLauncherOptions;

// allowed
let r = P("--model opus --permission-mode plan --continue");
ok(
  "strict options pass through",
  !r.error && r.strict === "--model opus --permission-mode plan --continue" && !r.skip && !r.dirs.length,
  r,
);
r = P("--dangerously-skip-permissions");
ok("skip parsed, not in strict", !r.error && r.skip && r.strict === "", r);
r = P('--model opus --add-dir "C:\\my work" --add-dir C:\\tour --dangerously-skip-permissions');
ok(
  "two folders (one quoted) + skip",
  !r.error && r.skip && r.dirs.join("|") === "C:\\my work|C:\\tour" && r.strict === "--model opus",
  r,
);
ok("eight folders allowed", !P(Array.from({ length: 8 }, (_, i) => "--add-dir C:\\a" + i).join(" ")).error);
ok("Program Files (x86) allowed", !P('--add-dir "C:\\Program Files (x86)\\x"').error);
ok("empty options", !P("").error && P("").strict === "");

// refused
const bad = [
  "--add-dir",
  "--add-dir --model",
  '--add-dir "C:\\x',
  '--add-dir "C:\\x"y',
  '"C:\\x"',
  "--allowedTools Bash",
  "--mcp-config x.json",
  "--permission-mode bypassPermissions",
  "--add-dir=C:\\x",
  "--model",
  "; calc",
  "--model opus\ncalc",
  "--settings x.json",
  Array.from({ length: 9 }, (_, i) => "--add-dir C:\\a" + i).join(" "),
];
for (const b of bad) ok("refused " + JSON.stringify(b).slice(0, 40), !!P(b).error, P(b));
const badDirs = [
  "\\\\server\\share",
  "//server/share",
  "\\\\?\\C:\\x",
  "\\\\.\\pipe\\x",
  "work",
  ".\\work",
  "..\\work",
  "C:work",
  "\\work",
  "C:\\work\\..\\Windows",
  "C:\\work\\.\\x",
  "C:\\x\\CON",
  "C:\\x\\nul.txt",
  "C:\\x.",
  "C:\\it's",
  "C:\\a\u2019b",
  "C:\\a\u2018b",
  "C:\\a&calc",
  "C:\\a|b",
  "C:\\a<b",
  "C:\\a>b",
  "C:\\a^b",
  "C:\\100%",
  "C:\\a`b",
  "C:\\$(calc)",
  "C:\\a;calc",
  "C:\\a!b",
  "C:\\a\u202Eb",
  "C:\\a:b",
  "C:\\a*",
  "C:\\" + "x".repeat(300),
];
for (const d of badDirs)
  ok(
    "--add-dir refused " + JSON.stringify(d).slice(0, 40),
    !!L.dirProblem(d) && !!P('--add-dir "' + d.replace(/"/g, "") + '"').error,
  );
ok("a double quote in a folder refused", !!L.dirProblem('C:\\a"b'));
ok("the error names the allowed options", /Allowed: --model/.test(P("--verbose").error));

// acknowledgement: only a seal string counts; the old boolean is ignored
ok("skip without seal refused", !!L.launcherStartProblem({ cmd: "--dangerously-skip-permissions" }));
ok(
  "skip with boolean-only ack refused",
  !!L.launcherStartProblem({ cmd: "--dangerously-skip-permissions", ackSkipPermissions: true }),
);
ok(
  "skip with seal accepted by the page (the window verifies the seal)",
  L.launcherStartProblem({ cmd: "--dangerously-skip-permissions", ackSkipPermissionsSeal: "AQAAANCMnd8B" }) === "",
);
ok("--add-dir alone needs no seal", L.launcherStartProblem({ cmd: "--add-dir C:\\work" }) === "");
ok(
  "warning text is the user's wording",
  L.SKIP_WARNING === "Claude will run commands and edit files without asking you. Only use in folders you trust.",
);

console.log(pass + "/" + (pass + fail) + " passed");
process.exitCode = fail ? 1 : 0;
