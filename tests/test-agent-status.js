// Working / waiting / finished for every agent, status reports, the list and its counter (web/agents.js, agent-status.js).
//   node tests/test-agent-status.js
"use strict";
const fs = require("fs"),
  path = require("path"),
  S = require("../web/agent-status.js"),
  A = require("../web/agents.js"),
  defs = S.compile(A);
let pass = 0,
  fail = 0;
const T = (n, ok, info) => {
  if (ok) {
    pass++;
    console.log("PASS " + n);
  } else {
    fail++;
    console.log("FAIL " + n + (info !== undefined ? "  :: " + JSON.stringify(info) : ""));
  }
};
const b64 = s => Buffer.from(s).toString("base64"),
  D = id => defs.find(d => d.id === id);
// Real Claude Code screens
const real = n => {
  const j = JSON.parse(fs.readFileSync(path.join(__dirname, "fixtures", "real-prompts", n + ".json"), "utf8"));
  return j.lines.slice(j.base).map(x => x[1]);
};
for (const f of fs.readdirSync(path.join(__dirname, "fixtures", "real-prompts")).filter(x => x.endsWith(".json"))) {
  const n = f.slice(0, -5),
    v = S.look(D("claude"), { title: "\u2733 A title", rows: real(n) });
  T(
    "Claude screen " + n + " -> " + (n === "bash-lookalike-inside" ? "resting" : "waiting"),
    v.state === (n === "bash-lookalike-inside" ? "resting" : "waiting"),
    v,
  );
}
T(
  "alert text: question and command",
  S.brief(real("bash-fullscreen")) === "Do you want to proceed? \u00b7 echo hello > hello.txt && ls",
  S.brief(real("bash-fullscreen")),
);
T(
  "a command that may hold a secret stays out of the alert",
  S.brief(real("bash-fullscreen").map(x => x.replace("echo hello", "set TOKEN=abc"))) === "Do you want to proceed?",
);
T(
  "alert text of a choice question",
  S.brief(real("ask-question")) === "Which colour should I use?",
  S.brief(real("ask-question")),
);
const box = [
  "\u25cf Done.",
  "\u2500".repeat(60),
  "\u276f ",
  "\u2500".repeat(60),
  "  \u23f8 manual mode on \u00b7 ? for shortcuts",
];
T(
  "Claude title: half circle = working",
  S.look(D("claude"), { title: "\u25d0 Fix the build", rows: box }).state === "working",
);
T(
  "Claude title: star with the input box = resting",
  S.look(D("claude"), { title: "\u2733 Fix the build", rows: box }).state === "resting",
);
T(
  "Claude: usage limit line",
  /limit/.test(
    S.look(D("claude"), {
      title: "\u2733 x",
      rows: ["  \u23bf  You've hit your session limit \u00b7 resets 3:45pm", ...box],
    }).limit,
  ),
);
T(
  "Claude: a reply that talks about limits is not a limit",
  !S.look(D("claude"), {
    title: "\u2733 x",
    rows: ["  I checked what happens when a usage limit reached the user.", ...box],
  }).limit,
);
T(
  "Claude: unknown screen says nothing (general signs decide)",
  S.look(D("claude"), { title: "\u2733 x", rows: ["something new"] }).state === null,
);
// Codex / OpenCode (from their public source)
T(
  "Codex title: Action Required = waiting",
  S.look(D("codex"), { title: "[ ! ] Action Required | demo", rows: [] }).state === "waiting" &&
    S.look(D("codex"), { title: "[ . ] Action Required | demo", rows: [] }).state === "waiting",
);
T("Codex title: spinner = working", S.look(D("codex"), { title: "\u2839 demo", rows: [] }).state === "working");
T(
  "Codex question on screen",
  S.look(D("codex"), {
    title: "demo",
    rows: ["  Would you like to run the following command?", "", "  $ npm test", "  1. Yes, proceed (y)"],
  }).state === "waiting",
);
T("Codex is not taken for Claude by its spinner", S.find(defs, { title: "\u2839 demo", kind: "shell" }).id === "codex");
T(
  "OpenCode question on screen",
  S.look(D("opencode"), {
    title: "OC | demo",
    rows: ["  \u25b3 Permission required", "  # Run tests", "  $ npm test", "  Allow once  Allow always  Reject"],
  }).state === "waiting",
);
T(
  "which agent: report, then program, then title",
  S.find(defs, { app: "opencode", process: "codex.exe" }).id === "opencode" &&
    S.find(defs, { process: "CODEX.EXE", title: "\u2733 x" }).id === "codex" &&
    S.find(defs, { title: "OC | demo" }).id === "opencode" &&
    S.find(defs, { title: "C:\\work" }) === null,
);
T(
  "only Claude Code gets answer buttons",
  defs
    .filter(d => d.buttons)
    .map(d => d.id)
    .join() === "claude",
);
// Status reports
const m = new Map(),
  put = s => {
    const r = S.parse(s);
    if (r && !r.query) S.apply(m, r);
    return S.sum(m);
  };
T("query is a query, a reply is not", S.parse("?").query === true && S.parse("?:states=idle") === null);
T(
  "OpenCode run: working, blocked child, finished",
  put("state=working:app=opencode").state === "working" &&
    put("state=blocked:kind=permission:id=ses_1:app=opencode:msg=" + b64("Allow npm test?")).state === "waiting",
);
T("the report's own message is used", S.sum(m).text === "Allow npm test?" && S.sum(m).kind === "permission");
T(
  "clear of the child, then done",
  (put("state=clear:id=ses_1"), S.sum(m).state === "working") && put("state=done:app=opencode").state === "resting",
);
T(
  "back at the prompt: working and waiting are dropped, an error stays",
  (() => {
    const k = new Map();
    S.apply(k, S.parse("state=blocked:id=a"));
    S.apply(k, S.parse("state=working"));
    S.apply(k, S.parse("state=error:id=b"));
    S.atPrompt(k);
    return k.size === 1 && S.sum(k).state === "error";
  })(),
);
T(
  "broken reports are dropped whole",
  [
    "",
    "state=party",
    "id=a",
    "state=working:id=a b",
    "state=done:msg=***",
    "state=done:msg=" + b64("a\x1b]0;x"),
    "state=done:title=" + b64("x".repeat(300)),
    "state=working:" + "x".repeat(5000),
    "state=done:app=" + "a".repeat(40),
  ].every(x => S.parse(x) === null),
);
T("direction tricks are removed from the text", S.parse("state=blocked:msg=" + b64("a\u202eb")).msg === "ab");
T(
  "at most 256 records",
  (() => {
    const k = new Map();
    for (let i = 0; i < 400; i++) S.apply(k, S.parse("state=working:id=a" + i));
    return k.size === 256;
  })(),
);
T(
  "clear removes the children too",
  (() => {
    const k = new Map();
    for (const i of ["a", "a/b", "ab"]) S.apply(k, S.parse("state=working:id=" + i));
    S.apply(k, S.parse("state=clear:id=a"));
    return [...k.keys()].join() === "ab";
  })(),
);
// Terminal notifications, own definitions
T(
  "OSC 9 text: waiting / finished; progress and folder reports are not messages",
  S.notice(9, "Approval requested: npm test").waiting === true &&
    S.notice(9, "Task complete").waiting === false &&
    S.notice(9, "4;1;50") === null &&
    S.notice(9, "9;C:\\work") === null &&
    S.notice(9, "4") === null,
);
{
  const shell = ["Bye", "me@mac web-shop %"],
    other = ["Bye", "starship >"];
  T("Claude ended: two lists and the shell prompt", S.claudeLeft({ missed: 2, rows: shell }));
  T("Claude ended: one list is not enough", !S.claudeLeft({ missed: 1, seen: true, rows: shell }));
  T("Claude ended: another prompt needs three lists", S.claudeLeft({ missed: 3, seen: true, rows: other }));
  T(
    "Claude ended: two lists and a new prompt of any look",
    S.claudeLeft({ missed: 2, seen: true, back: true, fresh: true, rows: other }) &&
      !S.claudeLeft({ missed: 1, seen: true, back: true, rows: other }) &&
      !S.claudeLeft({ missed: 2, back: true, rows: other }),
  );
  T("Claude never seen and no prompt: it may still start", !S.claudeLeft({ missed: 9, rows: other }));
  T(
    "Claude just changed its title: it is still there",
    !S.claudeLeft({ missed: 3, seen: true, fresh: true, rows: other }),
  );
}
T("OSC 777", S.notice(777, "notify;Agent;needs your input").waiting === true && S.notice(777, "other;x") === null);
const own = S.compile(A, [
  {
    id: "mine",
    name: "My agent",
    process: ["mine.exe", "..\\bad.exe"],
    buttons: true,
    title: { waiting: "^WAIT" },
    screen: { waiting: "continue\\?" },
  },
  { id: "bad id!" },
  { id: "claude", name: "Claude Code", process: ["claude.exe"], buttons: true },
  null,
  { id: "rx", title: { waiting: "(" } },
]);
T(
  "own agent from config.json works, never gets buttons, bad parts are ignored",
  (() => {
    const d = own.find(x => x.id === "mine");
    return (
      d &&
      !d.buttons &&
      d.process.join() === "mine.exe" &&
      S.look(d, { title: "WAIT", rows: [] }).state === "waiting" &&
      S.look(d, { title: "", rows: ["continue?"] }).state === "waiting" &&
      !own.find(x => x.id === "claude").buttons &&
      own.find(x => x.id === "rx").title.waiting === null &&
      !own.some(x => x.id === "bad id!")
    );
  })(),
);
// List and counter
const L = S.entries([
  { id: 1, asking: true, askSince: 50 },
  { id: 2, asking: true, askSince: 10, done: true },
  { id: 3, done: true, doneAt: 5, seen: false },
  { id: 4, done: true, seen: true },
  { id: 5, limit: "You've hit your limit" },
  { id: 6, ended: true, code: 1 },
  { id: 7, ended: true, code: 0, seen: true },
  { id: 8, busy: true, done: true },
  { id: 9 },
]);
T(
  "order: longest waiting first, then limit, error, finished; one entry per session",
  L.map(e => e.key).join() === "2:ask,1:ask,5:limit,6:error,3:done",
  L.map(e => e.key),
);
T("counter: 4 need you, 1 finished", S.count(L).need === 4 && S.count(L).done === 1);
T(
  "nothing: 0 and 0",
  (() => {
    const c = S.count(S.entries([{ id: 1 }]));
    return c.need === 0 && c.done === 0;
  })(),
);
T(
  "a watcher entry replaces that session's own entry, no double count",
  (() => {
    const x = S.entries(
      [{ id: 1, asking: true, askSince: 1 }],
      [{ key: "x:w", session: 1, id: 1, type: "ask", since: 2 }],
    );
    return x.length === 1 && x[0].key === "x:w";
  })(),
);
T(
  "waiting time in words",
  S.waited(1000) === "just now" && S.waited(200000) === "3 min" && S.waited(3900000) === "1 h 5 min",
);
T(
  "the reply is sent as key records, without a line end",
  S.replyKeys().startsWith("\x1b[0;0;27;1;0;1_") && !S.replyKeys().includes(";13;") && !S.replyKeys().includes("\r"),
);
// the prompt styles of Chilli (app/UiFence.cs has the same shapes, tests/cs/PromptTests.cs)
const NB = "\u00a0",
  ARROW = "\ue0b0";
for (const row of [
  "~/work/app (main)" + NB + "\u203a",
  "~" + NB + "\u203a",
  "\uf179  " + ARROW + " ~/work " + ARROW + " \u2713" + NB + ARROW,
  "\uf17a  " + ARROW + " C:\\w " + ARROW + " \u2717 130" + NB + ARROW,
  "\u2570\u2500" + NB + "\u276f",
]) {
  T("an empty styled prompt: " + row.replace(NB, "_"), S.atShell(["Do you want to proceed?", row, ""]));
  T("a styled prompt with a command is not empty: " + row.replace(NB, "_"), !S.atShell([row + " npm test"]));
}
for (const row of [
  "Next \u203a",
  "Read more" + NB + "\u203a",
  "\u2570\u2500 \u276f",
  "status " + ARROW,
  "\u2713" + NB + ARROW,
  NB + "\u203a",
  "Password:",
])
  T("not a styled prompt: " + row.replace(NB, "_"), !S.atShell([row]));
console.log(pass + " passed, " + fail + " failed");
process.exit(fail ? 1 : 0);
