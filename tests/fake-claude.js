// Stands in for `claude` in window tests. Writes a transcript for its --session-id line by line, as Claude Code does, so that the
// activity view can be watched filling up. Refuses to run without CHILLI_CLAUDE_PROJECTS, so ~/.claude is never touched.
//   FAKE_CLAUDE_MODE=script (default)  fixture session with a call that asks until <dir>\fake.go exists, then more
//   FAKE_CLAUDE_MODE=copy              copies FAKE_CLAUDE_COPY (a transcript) to this session's file, then waits
"use strict";
const fs = require("fs"),
  path = require("path"),
  os = require("os");
const F = require("./activity-fixtures.js");
const root = process.env.CHILLI_CLAUDE_PROJECTS;
if (!root || !/\.test-profile[\\/]/i.test(root)) {
  console.log("fake-claude: CHILLI_CLAUDE_PROJECTS must point into a .test-profile folder");
  process.exit(2);
}
const a = process.argv;
const si = a.indexOf("--session-id");
const sid = si > 0 ? a[si + 1] : "00000000-0000-4000-8000-000000000000";
if (!/^[0-9a-f-]{36}$/i.test(sid)) process.exit(2);
const cwd = process.cwd(),
  dir = path.join(root, cwd.replace(/[^A-Za-z0-9]/g, "-")),
  file = path.join(dir, sid + ".jsonl");
fs.mkdirSync(dir, { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms));
const out = s => process.stdout.write(s);
const put = l => fs.appendFileSync(file, l + "\n");
(async () => {
  out("\x1b[38;5;209m\u2733 fake Claude\x1b[0m (Chilli activity smoke test)  session " + sid + "\r\n");
  if (process.env.FAKE_CLAUDE_MODE === "copy") {
    const src = process.env.FAKE_CLAUDE_COPY;
    if (src && fs.existsSync(src)) fs.copyFileSync(src, file);
    out("copied a transcript (" + Math.round(fs.statSync(file).size / 1048576) + " MB). Idle.\r\n");
    setInterval(() => {}, 1 << 30);
    return;
  }
  // fixture paths point at the real scratch folder so file links open
  const fix = l => l.split(F.CWD.replace(/\\/g, "\\\\")).join(cwd.replace(/\\/g, "\\\\"));
  const bgDir = path.join(os.tmpdir(), "chilli-activity-fx", "tasks");
  fs.mkdirSync(bgDir, { recursive: true });
  const bgFile = path.join(bgDir, "bk7f2.output");
  fs.writeFileSync(
    bgFile,
    "> setlist-app@1.0.0 dev\n> vite\n\n  VITE v6.0.1  ready in 412 ms\n  \u279c  Local:   http://localhost:5173/\n",
  );
  const t0 = Date.now() - 90000; // recent times, so durations and "running for" read naturally
  const lines = F.session(t0)
    .map(fix)
    .map(l =>
      l
        .split("C:\\\\Users\\\\demo\\\\AppData\\\\Local\\\\Temp\\\\claude\\\\tasks\\\\bk7f2.output")
        .join(bgFile.replace(/\\/g, "\\\\")),
    );
  // sub-agent transcript
  const subDir = path.join(dir, sid, "subagents");
  fs.mkdirSync(subDir, { recursive: true });
  fs.writeFileSync(
    path.join(subDir, "agent-a1b2c3d4e5f60718.jsonl"),
    F.subagent(t0 + 40000)
      .map(fix)
      .join("\n") + "\n",
  );
  F.session(t0); // the lines below continue from the session clock
  fs.writeFileSync(file, "");
  for (const l of lines.slice(0, 10)) {
    put(l);
    out(".");
    await sleep(350);
  }
  // a secret in an output, a big output
  const tok = "ghp_" + "Zx9Kq2Lm4Np6Rs8Tu0Vw1Xy3Za5Bc7De9Fg";
  F.tick(1);
  put(
    F.use("toolu_env", "Bash", {
      command: "Get-ChildItem Env: | Select-String GITHUB",
      description: "Check the CI token is set",
    }),
  );
  put(
    F.res("toolu_env", "GITHUB_TOKEN                   " + tok, {
      tur: { stdout: "GITHUB_TOKEN                   " + tok, stderr: "" },
    }),
  );
  const big = Array.from({ length: 9000 }, (_, i) => "  \u2713 export row " + (i + 1) + "  Harbour Song,3:58").join(
    "\n",
  );
  put(F.use("toolu_big", "Bash", { command: "npm test -- --verbose", description: "Run all tests verbosely" }));
  put(F.res("toolu_big", big, { tur: { stdout: big, stderr: "" } }, 9));
  for (const l of lines.slice(10, 18)) {
    put(l);
    out(".");
    await sleep(300);
  }
  // a call waiting for approval: the prompt text is what Chilli's attention check looks for
  put(
    fix(
      F.use(
        "toolu_wait",
        "Bash",
        { command: "git push origin fix/setlist-export", description: "Push the branch" },
        { timestamp: new Date().toISOString() },
      ),
    ),
  );
  out(
    "\r\n".repeat(80) +
      "  Bash command\r\n    git push origin fix/setlist-export\r\n\r\n  Do you want to proceed?\r\n  \u276f 1. Yes\r\n    2. No, and tell Claude what to do differently\r\n",
  );
  const go = path.join(dir, "fake.go");
  for (let i = 0; i < 600 && !fs.existsSync(go); i++) await sleep(200);
  out("\x1b[2J\x1b[H\u2733 approved\r\n");
  put(
    F.res(
      "toolu_wait",
      "To github.com:demo/setlist-app.git\n * [new branch]      fix/setlist-export -> fix/setlist-export",
      {
        tur: {
          stdout: "To github.com:demo/setlist-app.git\n * [new branch]      fix/setlist-export -> fix/setlist-export",
          stderr: "",
        },
      },
      2,
    ),
  );
  for (const l of lines.slice(18)) {
    put(l);
    out(".");
    await sleep(300);
  }
  // many quick calls (virtual list)
  if (process.env.FAKE_CLAUDE_BULK) {
    let s = "";
    for (let i = 0; i < +process.env.FAKE_CLAUDE_BULK; i++) {
      s +=
        F.use("toolu_r" + i, "Read", { file_path: cwd + "\\src\\song" + i + ".ts" }) +
        "\n" +
        F.res("toolu_r" + i, "1\texport const song" + i + " = 'Northern Lights';", {}, 0.05) +
        "\n";
    }
    fs.appendFileSync(file, s);
  }
  out("\r\n\u2733 done. Idle.\r\n");
  setInterval(() => {}, 1 << 30);
})();
