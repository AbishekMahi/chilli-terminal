// A question of a program that has ended must not stay in "Needs you" (checkAttention + atShell), and a live one must
// still be seen. Runs without a window: node tests/test-question-ended.js
"use strict";
const vm = require("vm");
const { coreRaw, declaration } = require("./source.js");
const app = coreRaw();
let pass = 0,
  fail = 0;
const ok = (n, c, i) => {
  c ? pass++ : fail++;
  console.log((c ? "PASS " : "FAIL ") + n + (c ? "" : "  " + JSON.stringify(i)));
};
const S = require("../web/agent-status.js"),
  AGENTS = require("../web/agents.js"),
  claude = S.compile(AGENTS).find(d => d.id === "claude");
const told = [],
  sb = {
    rows: [],
    notify: (k, t, x) => told.push(x),
    drawCards() {},
    J() {},
    document: { hasFocus: () => true },
    screenLines: () => sb.rows,
    AgentStatus: S,
  };
sb.window = sb;
vm.createContext(sb);
vm.runInContext(["ATTN_RE", "questionStart", "checkAttention"].map(n => declaration(app, n)).join("\n"), sb);
const TRUST = [
    "Trust this folder?",
    "C:\\work\\a",
    "> No, exit",
    "Yes, I trust this folder",
    "Enter to confirm - Esc to cancel",
  ],
  ENDED = [
    "Claude Code didn't start because this folder isn't trusted.",
    "Run claude again and choose Yes, or run it in another folder.",
  ];
const t = {},
  see = rows => {
    sb.rows = rows;
    sb.checkAttention(t);
    return t.asking === true;
  };
// as needsyou.js does it for a Claude tab: the agent's own signs first
const seeClaude = rows => {
  sb.agentLook = () => {
    const v = S.look(claude, { title: "", rows });
    return v.state ? { waiting: v.state === "waiting", sig: rows.join(""), text: "q" } : null;
  };
  const r = see(rows);
  delete sb.agentLook;
  return r;
};
ok("a live question is seen", seeClaude(TRUST) && told.length === 1, told);
ok(
  "the program ended, PowerShell prompt below: the question is gone",
  !seeClaude([...TRUST, ...ENDED, "PS C:\\work\\a> ", "", ""]),
);
ok(
  "asked again: seen and told again",
  seeClaude([...TRUST, "PS C:\\work\\a> claude", ...TRUST]) && told.length === 2,
  told,
);
for (const p of ["C:\\Users\\me>", "(base) me@pc:~/work$", "root@srv:/etc#"]) {
  ok("asked", seeClaude(TRUST));
  ok("prompt " + p + ": gone", !seeClaude([...TRUST, p]));
}
for (const l of [
  "Overwrite? (y/n)",
  "PS C:\\work> del x (y/n)",
  "Do you want to run C:\\tools\\x.exe>",
  "Password for me@pc:",
]) {
  see(["PS C:\\x>"]);
  ok("still a question: " + l, see(["Allow this", l]));
}
ok(
  "text typed after the prompt is not an empty prompt",
  !S.atShell(["PS C:\\work> npm test"]) && !S.atShell([]) && !S.atShell(["", ""]),
);
see(["Allow this edit? (y/n)"]);
ok("general words, then a prompt: gone", t.asking && !see(["Allow this edit? (y/n)", "PS C:\\x>"]));
const printed = ["Do you want to continue? (y/n)", ...Array(9).fill("text of a file"), "me host ❯"];
see([""]);
ok("shell: a question that a command printed further up is none", !see(printed));
t.agentExe = "some-agent";
ok("agent: the whole screen counts", see(printed));
t.agentExe = "";
ok("shell: a question at the end is seen", see([...printed.slice(1, 9), "Overwrite? (y/n)"]));

// a program that draws without a pause: looked at all the same
{
  let now = 0,
    timer = null,
    seen = 0;
  const box = {
    performance: { now: () => now },
    setTimeout: (f, ms) => (timer = { f, at: now + ms }) && 1,
    clearTimeout: () => (timer = null),
    checkAttention: () => seen++,
    ATTN_SETTLE_MS: 350,
    ATTN_LATEST_MS: 1500,
  };
  vm.createContext(box);
  vm.runInContext(declaration(app, "scanAttention"), box);
  const s = {};
  for (; now < 3200; now += 100) {
    if (timer && timer.at <= now) {
      const f = timer.f;
      timer = null;
      f();
    }
    box.scanAttention(s, "x");
  }
  ok("output without a pause: looked at every 1.5 s", seen === 2, seen);
}
console.log(pass + " passed, " + fail + " failed");
process.exit(fail ? 1 : 0);
