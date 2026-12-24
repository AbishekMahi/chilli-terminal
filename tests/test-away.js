// "While you were away": rules (web/away-model.js) on transcript lines in Claude Code's shape.   node tests/test-away.js
"use strict";
const M = require("../web/activity-model.js"),
  A = require("../web/away-model.js"),
  F = require("./activity-fixtures.js");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n + (x !== undefined ? "  " + JSON.stringify(x) : ""));
};
const CWD = F.CWD,
  T0 = Date.parse("2026-12-20T10:00:00.000Z"),
  clock = ms => new Date(ms).toISOString().slice(11, 16);
// steps: ["Bash", cmd, output, {err,tur,ps}] | ["Edit"|"Write", file]
let n = 0;
function lines(steps) {
  F.session(T0);
  const L = [];
  for (const [tool, a, out, o0] of steps) {
    const o = o0 || {},
      id = "t" + ++n;
    if (tool === "Bash" || tool === "PowerShell") {
      L.push(F.use(id, tool, Object.assign({ command: a }, o.input)));
      if (out !== null)
        L.push(
          F.res(
            id,
            (o.exit ? "Exit code " + o.exit + "\n" : "") + out,
            {
              isError: !!o.exit || !!o.isError,
              tur: Object.assign({ stdout: out, stderr: "", interrupted: false }, o.tur),
            },
            5,
          ),
        );
    } else {
      L.push(F.use(id, tool, { file_path: CWD + "\\" + a }));
      if (out !== null)
        L.push(
          F.res(
            id,
            out || (tool === "Write" ? "File created successfully at: " : "The file has been updated: ") + a,
            { isError: !!o.isError },
            1,
          ),
        );
    }
  }
  return L;
}
const load = L => {
  const m = M.createModel();
  M.ingest(m, L.join("\n") + "\n");
  return m;
};
const NOFILES = { ok: true, files: [] };
const sum = (steps, o) =>
  A.summarise(Object.assign({ entries: load(lines(steps)).entries, since: 0, session: "ok", folder: NOFILES }, o));
const JEST_OK = "Tests:       14 passed, 14 total",
  JEST_BAD = "Tests:       1 failed, 13 passed, 14 total";
const st = (cmd, out, o, tool) => sum([[tool || "Bash", cmd, out, o]]).test;

/* The asked cases */
{
  const s = sum([
      ["Edit", "src\\a.ts"],
      ["Bash", "npm test", JEST_OK],
    ]),
    w = A.testWords(s.test, clock);
  ok(
    "passed",
    s.test.state === "passed" && s.test.after.length === 0 && w.tone === "ok" && /^Tests passed at/.test(w.head),
    [s.test, w],
  );
}
{
  const s = sum([["Bash", "npm test", JEST_BAD, { exit: 1 }]]),
    w = A.testWords(s.test, clock);
  ok("failed", s.test.state === "failed" && w.tone === "bad" && w.sub.includes("1 failed, 13 passed"), w);
}
{
  const s = sum([
      ["Edit", "src\\a.ts"],
      ["Bash", 'git commit -m "npm test passes"', "ok"],
    ]),
    w = A.testWords(s.test, clock);
  ok(
    "never run (a commit message is not a run)",
    s.test.state === "none" && w.tone === "warn" && /^No test run seen/.test(w.head),
    w,
  );
}
{
  const s = sum([
      ["Bash", "npm test", JEST_OK],
      ["Edit", "src\\a.ts"],
      ["Write", "src\\b.ts"],
    ]),
    w = A.testWords(s.test, clock);
  ok(
    "edited after the run: warning, 2 files",
    s.test.state === "passed" &&
      s.test.after.length === 2 &&
      w.tone === "warn" &&
      w.head.includes("files changed after that") &&
      w.sub.startsWith("2 files changed. Run"),
    w,
  );
}
{
  const t = st("npm test | tail -5", "...\n" + JEST_OK),
    w = A.testWords(t, clock);
  ok(
    "cut-off output (| tail): unknown, never passed",
    t.state === "unknown" && /tail/.test(t.why) && w.head === "Test result unknown" && w.sub.includes("14 passed"),
    w,
  );
}
ok("cut-off output that shows a failure: failed", st("npm test 2>&1 | tail -5", JEST_BAD).state === "failed");
{
  const big = JSON.stringify({
    type: "chilli-big",
    bytes: 3e6,
    uses: [],
    results: ["tb"],
    text: "lots",
    timestamp: "2026-12-20T10:09:00.000Z",
  });
  const m = load([F.use("tb", "Bash", { command: "npm test" }), big]);
  const s = A.summarise({ entries: m.entries, since: 0, session: "ok", folder: NOFILES });
  ok("record too long to read whole: unknown", s.test.state === "unknown" && /too long/.test(s.test.why), s.test);
}
{
  const t = st("bash scripts/run-tests.sh", "all good");
  ok(
    "unknown runner (own script), own exit code 0: passed by exit code only",
    t.state === "passed" && t.why === "exit code 0" && t.shown === "",
    t,
  );
}
ok("unknown runner, exit 3: failed", st("./scripts/check-test.sh", "x", { exit: 3 }).state === "failed");
ok("unknown runner in a pipe: unknown", st("node tests/test-x.js | grep FAIL", "").state === "unknown");
ok("a tool nobody knows is not a test run", st("zorb verify-all", "14 passed").state === "none");

/* Hidden exit codes are never "passed" */
for (const c of [
  "npm test; echo done",
  "npm test || true",
  "npm test &",
  "npm test | tee out.txt",
  "for i in 1 2; do npm test; done",
  "if npm test; then echo ok; fi",
  "npm test\necho finished",
  "npm run test:unit; npm run test:e2e",
  "! npm test",
  "(npm test) || exit 0",
]) {
  const r = st(c, JEST_OK);
  ok("hidden exit: " + JSON.stringify(c), r.state === "unknown", r);
}
ok(
  "faked text after a masked run stays unknown",
  st("npm test > /dev/null; echo '" + JEST_OK + "'", JEST_OK).state === "unknown",
);
ok("echo of a result is not a run", st("echo '" + JEST_OK + "'", JEST_OK).state === "none");
ok("exit code 0 but failures printed: failed", st("npm test", JEST_BAD).state === "failed");
/* Exit code that does count */
for (const c of [
  "npm test",
  "cd app && npm test",
  "CI=1 npx vitest run",
  "npm test && npm run build",
  "npm run lint && pytest -q",
  "set -o pipefail && npm test | tail -5",
  "timeout 60 go test ./...",
  'bash -c "cd x && npm test"',
  "npm test 2>&1",
  "ls\nnpm test",
  "uv run pytest",
  "python -m pytest tests",
  "dotnet test",
  "cargo test --all",
  "./gradlew test",
  "mvn -q verify",
  "node --test",
  "pnpm run test:unit",
  "yarn jest",
  "bun test",
])
  ok("own exit 0 = passed: " + JSON.stringify(c), st(c, "").state === "passed", st(c, ""));
ok(
  "PowerShell: & call operator and backslash paths",
  st("& .\\scripts\\test-all.ps1", "", {}, "PowerShell").state === "passed",
);
ok("PowerShell: pipe hides", st("npm test | Select-Object -Last 5", JEST_OK, {}, "PowerShell").state === "unknown");
ok(
  "chain failed, nothing printed by the tests: unknown",
  st("cd nope && npm test", "no such dir", { exit: 1 }).state === "unknown",
);
/* Did not really test */
for (const [c, o] of [
  ["npx jest", "No tests found, exiting with code 0"],
  ["pytest", "collected 0 items"],
  ["go test ./...", "?   \tdemo\t[no test files]"],
])
  ok("found no tests: " + c, st(c, o).state === "unknown");
for (const c of [
  "npm test -- --listTests",
  "jest --version",
  "pytest --collect-only",
  "npm run test:watch",
  "npm install jest",
  "cat tests/test-x.js",
  "git add tests/test-x.js",
  "grep -r 'npm test' .",
  "code tests/test-a.js",
  "cat > run.sh <<'EOF'\nnpm test\nEOF",
  "vitest list",
])
  ok("not a run: " + JSON.stringify(c), st(c, "").state === "none", st(c, ""));
ok("stopped by the user: unknown", st("npm test", "", { tur: { interrupted: true } }).state === "unknown");
ok("timed out: unknown", st("npm test", "", { exit: 143, tur: { timedOutAfterMs: 120000 } }).state === "unknown");
ok("in the background: unknown", st("npm test", "", { tur: { backgroundTaskId: "b1" } }).state === "unknown");
ok("still running", st("npm test", null).state === "running");
ok("command not found: unknown", st("pytest", "bash: pytest: command not found", { exit: 127 }).state === "unknown");
ok(
  "refused by the user: unknown",
  st("npm test", "The user doesn't want to proceed with this tool use.", { isError: true }).state === "unknown",
);
ok("quote never closes: no crash, no run", st("npm test 'x", "").state === "none");
/* Runner outputs */
for (const [o, f, p] of [
  ["test result: FAILED. 3 passed; 2 failed; 0 ignored", 2, 3],
  ["=== 2 failed, 5 passed, 1 error in 0.12s ===", 3, 5],
  ["5 passed in 0.10s", 0, 5],
  ["Failed!  - Failed:     1, Passed:     4, Skipped: 0", 1, 4],
  ["  7 passing (12ms)\n  1 failing", 1, 7],
  ["# pass 4\n# fail 1", 1, 4],
  ["FAILED (failures=2, errors=1)", 3, 0],
  ["10 examples, 1 failure", 1, 9],
  ["1753/1755 passed", 2, 1753],
  ["Tests run: 5, Failures: 1, Errors: 1", 2, 3],
  ["0 failed\n 5 passed (3.1s)", 0, 5],
  ["fixed 3 failed logins", 0, 0],
  ["Tests  2 failed | 8 passed (10)", 2, 8],
]) {
  const c = A.counts(o);
  ok("counts: " + JSON.stringify(o.slice(0, 40)), c.fail === f && c.pass === p, c);
}

/* Files */
{
  const L = lines([
    ["Write", "a.md"],
    ["Edit", "b.ts"],
    ["Edit", "c.ts", "<tool_use_error>no</tool_use_error>", { isError: true }],
    ["Write", "tmp.txt"],
  ]);
  const e = load(L).entries;
  const s = A.summarise({
    entries: e,
    since: 0,
    session: "ok",
    gone: new Set([(CWD + "\\tmp.txt").toLowerCase()]),
    folder: {
      ok: true,
      files: [
        { path: CWD + "\\b.ts", s: "M", at: T0 },
        { path: CWD + "\\old.ts", s: "D", at: T0 + 9e6 },
        { path: CWD + "\\before.ts", s: "M", at: -5 },
      ],
    },
  });
  const w = Object.fromEntries(s.files.map(f => [f.path.split("\\").pop(), f.what + "/" + f.by]));
  ok(
    "created, edited, deleted; failed edit and old change left out",
    JSON.stringify(w) ===
      JSON.stringify({
        "tmp.txt": "deleted/session",
        "b.ts": "edited/session",
        "a.md": "created/session",
        "old.ts": "deleted/folder",
      }),
    w,
  );
}
{
  const e = load(
      lines([
        ["Edit", "a.ts"],
        ["Bash", "npm test", JEST_OK],
      ]),
    ).entries,
    end = e[1].end;
  const f = at => ({ ok: true, files: [{ path: CWD + "\\gen.ts", s: "M", at }] });
  ok(
    "file changed by a shell command after the run (git source) warns",
    A.summarise({ entries: e, since: 0, session: "ok", folder: f(end + 5000) }).test.after.length === 1,
  );
  ok(
    "a file written during the run does not",
    A.summarise({ entries: e, since: 0, session: "ok", folder: f(end - 1000) }).test.after.length === 0,
  );
  const s = A.summarise({ entries: e, since: 0, session: "ok", folder: { ok: false, files: [] } });
  ok("folder not checked: says so", A.testWords(s.test, clock).sub.includes("could not check"));
  const later = A.summarise({ entries: e, since: end + 1000, session: "ok", folder: NOFILES });
  ok(
    "nothing new since the last look: not worth showing, old run still known",
    !A.worth(later) && later.test.state === "passed" && !later.test.fresh,
    later,
  );
}
/* git-only sessions */
{
  const s = A.summarise({
      entries: [],
      since: 100,
      session: "none",
      folder: { ok: true, commits: 2, files: [{ path: CWD + "\\x.go", s: "A", at: 500 }] },
    }),
    w = A.testWords(s.test, clock);
  ok(
    "git-only: files listed, tests unknown (never 'not run')",
    s.fileCount === 1 &&
      s.files[0].what === "created" &&
      s.commits === 2 &&
      A.worth(s) &&
      w.head === "Tests: unknown" &&
      w.tone === "mute",
    w,
  );
}
ok(
  "stale record: commands of an old conversation are not used",
  (() => {
    const s = A.summarise({
      entries: load(lines([["Bash", "npm test", JEST_OK]])).entries,
      since: 0,
      session: "stale",
      folder: NOFILES,
    });
    return s.test.state === "unseen" && !s.cmds.length;
  })(),
);
ok(
  "partly read: 'no test run' is limited to what was read",
  A.testWords(sum([["Edit", "a.ts"]], { partial: true }).test, clock).head.includes("in the part"),
);
/* Commands and errors */
{
  const s = sum([
    ["Bash", "ls -la", ""],
    ["Bash", "git status && git diff", ""],
    ["Bash", "npm install zod", "ok"],
    ["Bash", "git push origin main", "denied", { exit: 1 }],
    ["Bash", "npm run build", "Error: x", { exit: 2 }],
    ["Bash", "npm run build", "ok"],
    ["Bash", "sed -i s/a/b/ f", ""],
  ]);
  ok(
    "only commands that do something",
    s.cmds.map(c => c.text).join("|") ===
      "sed -i s/a/b/ f|npm run build|npm run build|git push origin main|npm install zod" && s.otherCmds === 2,
    s.cmds,
  );
  ok(
    "an error that worked on retry is dropped",
    s.errors.length === 1 && s.errors[0].text.startsWith("git push") && s.errors[0].msg === "denied",
    s.errors,
  );
}
{
  const s = sum([
    ["Bash", "npm run e2e", "x", { exit: 1 }],
    ["Bash", "npm test", JEST_OK],
  ]);
  ok(
    "another failed test run that was not repeated is named",
    s.test.state === "passed" && s.test.failedBefore && A.testWords(s.test, clock).tone === "warn",
    s.test,
  );
}
{
  const m = load(F.session(T0));
  const s = A.summarise({ entries: m.entries, since: 0, session: "ok", folder: NOFILES });
  ok(
    "whole recorded session: passed on the second run, 2 files",
    s.test.state === "passed" && s.test.after.length === 0 && s.fileCount === 2 && !s.test.failedBefore === false,
    s.test,
  );
}
{
  const t = Date.now();
  for (let i = 0; i < 200; i++) A.analyse("a".repeat(8000) + " && npm test " + "'x' ".repeat(500), false);
  A.counts(("1 passed, ".repeat(39) + "\n").repeat(3000));
  ok("hostile long input stays fast", Date.now() - t < 3000, Date.now() - t);
}
/* Masking on the card; all values are made up */
const mk = M.redact;
for (const x of [
  "tool --password Zq9Secret",
  "tool --password=Zq9Secret",
  "tool --db-pass 'Zq9Secret x'",
  "curl -u bob:Zq9Secret https://example.org",
  'curl --user "bob:Zq9Secret" https://example.org',
  "mysql -u root -pZq9Secret app",
  "sshpass -p Zq9Secret ssh host",
  "docker login -u bob -p Zq9Secret",
  "echo Zq9Secret | docker login --password-stdin",
  "SECRET_KEY=Zq9Secret node a.js",
  "DB_PASS=Zq9Secret npm start",
  "export GITHUB_PAT=Zq9Secret",
  "AccountName=a;AccountKey=Zq9Secret+/a==;Suffix=b",
  "npm config set //registry.example.org/:_authToken Zq9Secret",
  "sk_live_Zq9Secret0000",
  "git push https://Zq9Secret@github.com/a/b",
  "redis://:Zq9Secret@host:6379",
  "postgres://bob:ab/Zq9Secret@db/x",
  '{\\"password\\":\\"Zq9Secret\\"}',
  '{"db_pass": "Zq9Secret"}',
  "curl -H 'Authorization: ApiKey Zq9Secret'",
  "GET https://example.org/f?a=1&sig=Zq9Secret",
  '$env:MY_TOKEN = "Zq9Secret"',
  "ConvertTo-SecureString Zq9Secret -AsPlainText",
  'curl -H "Cookie: sid=Zq9Secret; b=Zq9Secret"',
  "redis-cli -h x -a Zq9Secret ping",
  "gh auth login --with-token <<< Zq9Secret",
  "gh secret set NAME --body Zq9Secret",
  "aws configure set aws_secret_access_key Zq9Secret",
  "setx OPENAI_API_KEY Zq9Secret",
  "Set-Item env:GH_TOKEN Zq9Secret",
  '[Environment]::SetEnvironmentVariable("API_KEY","Zq9Secret")',
  "curl -sSu bob:Zq9Secret https://example.org",
  "zip -P Zq9Secret a.zip b",
  "net use \\\\srv\\share Zq9Secret /user:bob",
  "net user bob Zq9Secret /add",
  "htpasswd -b file bob Zq9Secret",
  "kubectl create secret generic a --from-literal=db=Zq9Secret",
  '"Zq9Secret" | docker login --password-stdin',
  "curl https://hooks.slack.com/services/T0/B0/Zq9Secret",
  "curl https://discord.com/api/webhooks/12/Zq9Secret",
  "curl https://api.example.org/bot123456:Zq9Secret/send",
  "sb_secret_Zq9Secret0000",
  "re_12Zq9Secret0000",
  "dp.st.prd.Zq9Secret0000",
  "Server=a;Password=two Zq9Secret;Db=b",
  "Pwd={a;Zq9Secret};x=1",
  'PASS="a\\"Zq9Secret" x',
  "curl -d password=a&Zq9Secret http://x",
  "first line\nexport API_KEY='Zq9Secret'\nlast",
])
  ok("masked: " + x.slice(0, 40), !/Zq9Secret/.test(mk(x)), mk(x));
for (const x of [
  "npm test -- --runInBand",
  "npx jest --passWithNoTests src",
  'git commit -m "Add login page"',
  "npm error 404 https://registry.npmjs.org/@types/nope - Not found",
  "Tests: 14 passed, 14 total",
  "passed=14 failed=0",
  "PATH=/usr/bin make",
  "TypeError: Cannot read properties of undefined (reading 'key')",
  'git commit --author="A B"',
  "mkdir -p src/login",
  "docker run -p 80:80 web",
  "git config set core.autocrlf true",
  "npm run set version",
  "net use",
  "re_export_all_names",
])
  ok("left alone: " + x.slice(0, 40), mk(x) === x, mk(x));
{
  const long = "error: " + "x".repeat(200) + " postgres://admin:Zq9Secret" + "y".repeat(40) + "@host/db",
    e = sum([["Bash", "npm run seed", long, { exit: 1 }]]).errors[0];
  ok("a secret at the cut of an error line is masked, not cut in half", !/Zq9/.test(mk(e.msg).slice(0, 240)), e.msg);
}
{
  const t0 = Date.now();
  for (const x of [
    "--password ",
    "key",
    "a-",
    "https://",
    "login ",
    "mysql -",
    "echo ",
    "x".repeat(8),
    '"key',
    "pass-",
    "-eyJ",
    "net use \\\\a ",
    "set key ",
    '"a" ',
    "zip -",
    "pwd=",
  ])
    mk(x.repeat(Math.ceil(8192 / x.length)));
  const ms = Date.now() - t0;
  ok("masking worst-case lines of 8 KB takes under 1 s (" + ms + " ms)", ms < 1000);
  console.log("note: masking worst cases " + ms + " ms");
}
ok(
  "errors are capped",
  sum(Array.from({ length: 260 }, (_, i) => ["Bash", "node s" + i + ".js", "error: x", { exit: 1 }])).errors.length ===
    200,
);

console.log(pass + "/" + (pass + fail) + " passed");
process.exit(fail ? 1 : 0);
