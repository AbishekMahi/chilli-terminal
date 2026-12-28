// Unit tests for web/activity-model.js (transcript -> tool call list). node tests/test-activity.js
//   [--real <copy of a transcript>]  also parses a real file and prints only counts and timing (never its content).
"use strict";
const fs = require("fs"),
  path = require("path");
const M = require("../web/activity-model.js");
const F = require("./activity-fixtures.js");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n + (x !== undefined ? "  " + JSON.stringify(x) : ""));
};
const load = lines => {
  const m = M.createModel();
  M.ingest(m, lines.join("\n") + "\n");
  return m;
};

// 1. a whole session
{
  const m = load(F.session()),
    E = id => m.byId.get(id);
  ok("12 main calls + 1 inline sidechain", m.entries.length === 13, m.entries.length);
  ok(
    "api-request-blob duplicate ignored",
    m.entries.filter(e => e.id === "toolu_01").length === 1 && E("toolu_01").cmd === "git status --short",
  );
  ok(
    "bash: command, cwd, ok, exit 0, duration",
    E("toolu_01").state === "ok" &&
      E("toolu_01").exit === 0 &&
      E("toolu_01").cwd === F.CWD &&
      E("toolu_01").end - E("toolu_01").start > 0,
  );
  ok("bash: stdout used", E("toolu_01").out.includes("src/export.ts"));
  ok(
    "read: path + range",
    E("toolu_02").path.endsWith("export.ts") &&
      E("toolu_02").range === "from line 10, 40 lines" &&
      E("toolu_02").kind === "file",
  );
  ok(
    "parallel calls both paired",
    E("toolu_03").state === "ok" &&
      E("toolu_04").state === "ok" &&
      E("toolu_03").out.includes("cli.ts") &&
      E("toolu_04").out.includes("songs.test"),
  );
  ok("parallel: order by call, not by result", m.entries.indexOf(E("toolu_03")) < m.entries.indexOf(E("toolu_04")));
  ok(
    "grep summary has pattern and folder",
    E("toolu_03").sum.startsWith("toCsv") && E("toolu_03").sum.includes("(*.ts)") && E("toolu_03").kind === "search",
  );
  ok("failing PowerShell: err, exit 1", E("toolu_05").state === "err" && E("toolu_05").exit === 1);
  ok(
    "ANSI colours stripped, stderr appended",
    !E("toolu_05").out.includes("\x1b") &&
      E("toolu_05").out.startsWith("FAIL src/export.test.ts") &&
      E("toolu_05").out.endsWith("npm ERR! Test failed."),
  );
  ok(
    "duration of the failing run ~6.8 s (6.4 s + line gap)",
    Math.abs(E("toolu_05").end - E("toolu_05").start - 6800) < 50,
    E("toolu_05").end - E("toolu_05").start,
  );
  ok("tool_use_error is an error", E("toolu_06").state === "err" && E("toolu_07").state === "ok");
  ok(
    "background command: bg state with task id and path",
    E("toolu_08").state === "bg" && E("toolu_08").bg.task === "bk7f2" && E("toolu_08").bg.path.endsWith("bk7f2.output"),
  );
  ok(
    "agent: agent id kept, finished",
    E("toolu_09").agent === "a1b2c3d4e5f60718" &&
      E("toolu_09").state === "ok" &&
      E("toolu_09").kind === "agent" &&
      E("toolu_09").sum === "Check other CSV exports",
  );
  ok("inline sidechain marked", E("toolu_s1").side === true && E("toolu_s1").state === "ok" && !E("toolu_01").side);
  ok(
    "webfetch kind + url summary",
    E("toolu_10").kind === "web" && E("toolu_10").sum === "https://example.com/csv-spec",
  );
  ok("no pending call at the end", M.pendingCall(m) === null);
}
// 2. live: lines arriving one by one, partial last line while writing
{
  const lines = F.session(),
    m = M.createModel();
  let all = lines.join("\n") + "\n",
    ok1 = true;
  for (let i = 0; i < all.length; i += 37) M.ingest(m, all.slice(i, i + 37));
  ok(
    "byte-by-37 feed gives the same 13 calls",
    m.entries.length === 13 && m.byId.get("toolu_12").state === "ok" && m.partial === "",
    m.entries.length,
  );
  const m2 = M.createModel();
  const u = F.use("toolu_x", "Bash", { command: "npm run build" });
  M.ingest(m2, u + "\n");
  ok(
    "running call is pending",
    M.pendingCall(m2) && M.pendingCall(m2).id === "toolu_x" && m2.byId.get("toolu_x").state === "run",
  );
  const r = F.res("toolu_x", "done", {});
  M.ingest(m2, r.slice(0, 50));
  ok("half a result line: still running", m2.byId.get("toolu_x").state === "run");
  M.ingest(m2, r.slice(50) + "\n");
  ok("rest of the line: finished", m2.byId.get("toolu_x").state === "ok" && M.pendingCall(m2) === null);
  ok1 = ok1;
}
// 3. malformed lines, odd shapes
{
  const m = M.createModel();
  M.ingest(
    m,
    'not json\n{"type":"user"\n[1,2]\nnull\n' +
      JSON.stringify({ type: "user", message: { content: "plain text" } }) +
      "\n" +
      JSON.stringify({
        type: "assistant",
        message: {
          content: [
            { type: "tool_use" },
            null,
            5,
            { type: "tool_use", id: "toolu_ok", name: "Bash", input: "not an object" },
          ],
        },
      }) +
      "\n",
  );
  ok("malformed lines counted, not fatal", m.bad >= 2 && m.entries.length === 1 && m.byId.get("toolu_ok").cmd === "");
  M.ingest(m, F.res("toolu_missing", "result of a call we never saw", {}) + "\n");
  ok(
    "result without its call: kept as an earlier call",
    m.byId.get("toolu_missing").orphan === true && m.byId.get("toolu_missing").state === "ok",
  );
  const n = m.entries.length;
  M.ingest(m, F.res("toolu_ok", "x", {}) + "\n" + F.res("toolu_ok", "y", {}) + "\n");
  ok("duplicate result ignored", m.entries.length === n && m.byId.get("toolu_ok").out === "x");
  M.ingest(m, F.use("toolu_ok", "Bash", { command: "again" }) + "\n");
  ok("duplicate call ignored", m.byId.get("toolu_ok").cmd === "");
  const h = M.createModel();
  M.ingest(h, F.use("toolu_h", "Bash", { command: "a\u202Eb\u0007c\x1b[2Jd" }) + "\n");
  ok(
    "control, bidi and escape chars removed from commands",
    h.byId.get("toolu_h").cmd === "abcd",
    h.byId.get("toolu_h").cmd,
  );
  const t = M.createModel();
  M.ingest(t, F.use("toolu_t", "Bash", { command: "<img src=x onerror=alert(1)>" }) + "\n");
  ok("html kept as text (rendered with textContent)", t.byId.get("toolu_t").cmd === "<img src=x onerror=alert(1)>");
}
// 4. caps: big output, many entries, oversize stub, interrupted, image result
{
  const m = M.createModel();
  const big = "line of build output\n".repeat(20000);
  M.ingest(
    m,
    F.use("toolu_b", "Bash", { command: "npm run build" }) +
      "\n" +
      F.res("toolu_b", big, { tur: { stdout: big, stderr: "" } }) +
      "\n",
  );
  const e = m.byId.get("toolu_b");
  ok(
    "output capped at 200 KB, cut flag, full length kept",
    e.out.length === M.OUT_CAP && e.cut && e.outLen === big.length,
  );
  const long = M.createModel(),
    secret = "sk-ant-" + "a1B2".repeat(30),
    part = "word one\n" + "word ".repeat(394) + secret + "\n" + "more text\n".repeat(15000); // the secret stands where the start ends
  for (let i = 0; i < 100; i++)
    M.ingest(long, F.use("toolu_l" + i, "Bash", { command: "x" }) + "\n" + F.res("toolu_l" + i, part) + "\n");
  const kept = long.entries.reduce((n, x) => n + x.out.length, 0),
    old = long.byId.get("toolu_l0"),
    last = long.byId.get("toolu_l99");
  ok(
    "a long session keeps a limited amount of output, the newest whole",
    long.entries.length === 100 && kept < M.OUT_ALL + 300000 && last.out.length === part.length && !last.cut,
    kept,
  );
  ok(
    "old output keeps its start and says that it was cut",
    old.cut && old.out.startsWith("word") && old.outLen === part.length,
  );
  const flat = M.createModel();
  for (let i = 0; i < 100; i++)
    M.ingest(
      flat,
      F.use("toolu_f" + i, "Bash", { command: "x" }) + "\n" + F.res("toolu_f" + i, "x".repeat(150000)) + "\n",
    );
  ok("old output of one long line says that it is gone", /no longer kept/.test(flat.byId.get("toolu_f0").out));
  ok("no half secret is left in it", old.out.length > 0 && !old.out.includes("sk-ant"), old.out.slice(-60));
  const m2 = M.createModel();
  let s = "";
  for (let i = 0; i < 2300; i++) s += F.use("toolu_n" + i, "Read", { file_path: "C:\\x\\" + i + ".ts" }) + "\n";
  M.ingest(m2, s);
  ok(
    "entries capped at 2000, oldest dropped",
    m2.entries.length === M.MAX_ENTRIES && !m2.byId.has("toolu_n0") && m2.byId.has("toolu_n2299") && m2.dropped === 300,
  );
  const m3 = M.createModel();
  M.ingest(
    m3,
    F.use("toolu_big", "Bash", { command: "cat huge.log" }) +
      "\n" +
      JSON.stringify({
        type: "chilli-big",
        bytes: 3145728,
        results: ["toolu_big"],
        is_error: true,
        text: "head of it",
        timestamp: "2026-12-20T10:09:00.000Z",
      }) +
      "\n",
  );
  const b = m3.byId.get("toolu_big");
  ok(
    "oversize stub finishes the call as error, cut",
    b.state === "err" && b.cut && b.out === "head of it" && b.outLen === 3145728 && b.big === 3072,
  );
  M.ingest(
    m3,
    JSON.stringify({
      type: "chilli-big",
      bytes: 2000000,
      uses: [{ id: "toolu_w", name: "Write" }],
      file_path: "C:\\x\\big.json",
    }) + "\n",
  );
  ok(
    "oversize stub of a call",
    m3.byId.get("toolu_w").name === "Write" &&
      m3.byId.get("toolu_w").path === "C:\\x\\big.json" &&
      m3.byId.get("toolu_w").state === "run",
  );
  const m4 = M.createModel();
  M.ingest(
    m4,
    F.use("toolu_i", "Bash", { command: "sleep 100" }) +
      "\n" +
      F.res("toolu_i", "Interrupted", { tur: { stdout: "", stderr: "", interrupted: true } }) +
      "\n",
  );
  ok("interrupted state", m4.byId.get("toolu_i").state === "stop");
  M.ingest(
    m4,
    F.use("toolu_im", "Read", { file_path: "C:\\x\\shot.png" }) +
      "\n" +
      F.res("toolu_im", [{ type: "image", source: { type: "base64", data: "AAAA" } }], {}) +
      "\n",
  );
  ok("image result shown as a marker, no base64", m4.byId.get("toolu_im").out === "[image]");
  const m5 = M.createModel();
  M.ingest(
    m5,
    F.use("toolu_ag", "Agent", { description: "Long job", prompt: "x" }) +
      "\n" +
      F.res("toolu_ag", "Async agent launched", {
        tur: { agentId: "abc123", status: "async_launched", isAsync: true },
      }) +
      "\n",
  );
  ok(
    "async agent stays running in background",
    m5.byId.get("toolu_ag").state === "bg" && m5.byId.get("toolu_ag").agent === "abc123",
  );
  const m6 = M.createModel();
  M.ingest(
    m6,
    F.use("toolu_ev", "Agent", { description: "x" }) +
      "\n" +
      F.res("toolu_ev", "ok", { tur: { agentId: "..\\..\\evil" } }) +
      "\n",
  );
  ok("odd agent id refused", m6.byId.get("toolu_ev").agent === "");
}
// 5. sub-agent file parses the same way
{
  const m = load(F.subagent());
  ok("sub-agent transcript: 2 calls", m.entries.length === 2 && m.entries.every(e => e.side && e.state === "ok"));
}
// Blanks and a second @ in a password
for (const x of [
  "git clone https://bob:pa ss@Zq9Secret@host/x",
  "postgres://u:Zq9Secret@Zq9Secret@db/x",
  "curl -u user:'pass Zq9Secret' http://x",
  "curl -u 'user:pass Zq9Secret' http://x",
  'curl -u "user:pa\'ss Zq9Secret" http://x',
  "curl -u user:'a b'Zq9Secret x",
  "PASSWORD = abc Zq9Secret",
  "export DB_PASSWORD=abc Zq9Secret",
  "password: abc Zq9Secret",
  "a\n  $env:MY_SECRET = abc Zq9Secret\nb",
])
  ok("masked: " + x.split("\n")[0], !M.redact(x).includes("Zq9Secret"), M.redact(x));
for (const x of ["http://localhost:3000/a mail b@c.d", "curl -u bob: x", "Password reset done: yes"])
  ok("left alone: " + x, M.redact(x) === x, M.redact(x));
for (const x of ["https://a:b ", "a://b:c@", "PASSWORD = a b ", "curl -u a:'b ", 'curl -u "a:']) {
  const t0 = Date.now();
  M.redact(x.repeat(Math.ceil((200 * 1024) / x.length)));
  ok("masking stays fast: " + x, Date.now() - t0 < 1500, Date.now() - t0);
}
/* More masking; all values are made up */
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
  const long = "error: " + "x".repeat(200) + " postgres://admin:Zq9Secret" + "y".repeat(40) + "@host/db";
  ok("a secret far into a long line is masked", !/Zq9/.test(mk(long)), mk(long));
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
// 6. redaction (one masking function for everything the page shows of a record)
{
  // the work may grow with the length of the output, not with its square. Compared with itself, so a slow computer does not matter
  const cpuTime = work => {
    const start = process.cpuUsage();
    work();
    return process.cpuUsage(start).user / 1000;
  };
  const mask = kb => {
    for (const x of ["https://", "echo ", "login ", "key", "mysql -"])
      M.redact(x.repeat(Math.ceil((kb * 1024) / x.length)));
  };
  const best = kb => Math.min(...[1, 2, 3].map(() => cpuTime(() => mask(kb))));
  mask(25);
  const small = best(25),
    large = best(100);
  ok(
    "masking a worst-case output four times as long takes less than eight times as long",
    large < 8 * Math.max(small, 16),
    [small, large],
  );
}
{
  const x = M.redact("Authorization: ApiKey Zq9Secret\nhttps://ghtoken0123456789abcdef:x-oauth-basic@github.com/a");
  ok("api key header and a token used as the user name masked", !/Zq9Secret|ghtoken0/.test(x), x);
}
{
  const gh = "ghp_" + "A1b2C3d4E5f6G7h8I9j0K1l2M3n4O5p6Q7r8",
    sk = "sk-ant-api03-" + "abcdefghijklmnopqrstuvwxyz0123",
    aws = "AKIA" + "IOSFODNN7EXAMPLE";
  const s = `token ${gh}\nexport KEY=${sk}\ncurl -H "Authorization: Bearer abcdefghijklmnop1234" x\n${aws}\npassword=hunter2hunter\nDB=postgres://app:s3cretpw@db:5432/x\n"api_key": "zz-top-secret"`;
  const r = M.redact(s);
  ok("github token masked", !r.includes(gh) && r.includes("ghp_\u2022"));
  ok("anthropic key masked", !r.includes(sk));
  ok("bearer masked", !r.includes("abcdefghijklmnop1234") && r.includes("Bearer \u2022"));
  ok("aws key masked", !r.includes(aws));
  ok("password= masked", !r.includes("hunter2hunter") && r.includes("password=\u2022"));
  ok("url credentials masked", !r.includes("s3cretpw") && r.includes("postgres://app:\u2022"));
  ok("json api_key masked", !r.includes("zz-top-secret"));
  ok(
    "normal text untouched",
    M.redact("npm test -- --runInBand && git status") === "npm test -- --runInBand && git status",
  );
  const m = M.createModel();
  M.ingest(m, F.use("toolu_s", "Bash", { command: "echo " + gh }) + "\n");
  ok(
    "search does not match a hidden secret unless revealed",
    !M.matches(m.byId.get("toolu_s"), { q: gh.slice(4, 14) }) &&
      M.matches(m.byId.get("toolu_s"), { q: gh.slice(4, 14), reveal: true }),
  );
}
// 7. filters
{
  const m = load(F.session()),
    all = m.entries;
  ok("commands only", all.filter(e => M.matches(e, { commands: true })).length === 5);
  ok(
    "errors only",
    all
      .filter(e => M.matches(e, { errors: true }))
      .map(e => e.id)
      .join() === "toolu_05,toolu_06",
  );
  ok("kind chips", all.filter(e => M.matches(e, { kinds: new Set(["file"]) })).length === 4);
  ok("text search in output", all.filter(e => M.matches(e, { q: "northern lights" })).length === 1);
}
// 8. virtual window
{
  const hs = Array.from({ length: 1000 }, (_, i) => (i % 10 === 0 ? 200 : 30));
  const w = M.windowRange(hs, 5000, 600, 100);
  const sum = (a, b) => hs.slice(a, b).reduce((x, y) => x + y, 0);
  ok("window: spacers add up", w.top === sum(0, w.start) && w.bottom === sum(w.end, 1000) && w.total === sum(0, 1000));
  ok("window: covers the viewport", w.top <= 4900 && w.top + sum(w.start, w.end) >= 5700 && w.end - w.start < 60, w);
  ok("window: empty", M.windowRange([], 0, 500).end === 0);
  const z = M.windowRange(hs, 1e9, 600, 100);
  ok("window: past the end is safe", z.start <= z.end && z.end === 1000);
}
ok(
  "fmtDur",
  M.fmtDur(400) === "0.4 s" &&
    M.fmtDur(6400) === "6.4 s" &&
    M.fmtDur(42000) === "42 s" &&
    M.fmtDur(185000) === "3 m 05 s" &&
    M.fmtDur(3725000) === "1 h 02 m",
);

// optional: a real transcript copy (counts only)
const ri = process.argv.indexOf("--real");
if (ri > 0) {
  const p = process.argv[ri + 1],
    buf = fs.readFileSync(p, "utf8"),
    t0 = process.hrtime.bigint(),
    m = M.createModel();
  const tail = buf.length > 3 * 1024 * 1024 ? buf.slice(buf.indexOf("\n", buf.length - 3 * 1024 * 1024) + 1) : buf;
  M.ingest(
    m,
    tail
      .split("\n")
      .filter(l => /"type":"tool_(use|result)"/.test(l) && !/"type":"api-request/.test(l))
      .join("\n") + "\n",
  );
  const ms = Number(process.hrtime.bigint() - t0) / 1e6,
    by = {};
  for (const e of m.entries) by[e.kind + ":" + e.state] = (by[e.kind + ":" + e.state] || 0) + 1;
  console.log(
    "REAL transcript copy: " +
      (tail.length / 1048576).toFixed(1) +
      " MB parsed in " +
      ms.toFixed(0) +
      " ms; calls " +
      m.entries.length +
      ", malformed " +
      m.bad +
      ", earlier-call results " +
      m.entries.filter(e => e.orphan).length +
      ", by kind:state " +
      JSON.stringify(by),
  );
  ok("real: parsed some calls", m.entries.length > 0);
}
console.log(pass + "/" + (pass + fail) + " passed");
process.exit(fail ? 1 : 0);
