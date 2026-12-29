// The page code that reads and answers for a phone (web/ui-agent.js) and the phone's own screen view
// (web/remote-phone/phone.js), in a sandbox with a stand-in terminal. No window, no browser.
"use strict";
const vm = require("vm"),
  { raw, dense, coreRaw, declaration } = require("./source.js"),
  D = require("../web/uiagent-dialog.js");
const src = f => raw("web/" + f),
  wait = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n + (x !== undefined ? "  " + JSON.stringify(x).slice(0, 400) : ""));
};
const W = 100,
  RULE = "─".repeat(W);
// a Claude screen: the question it asks, or its input field. A part in ~tildes~ is grey (Claude's own hint)
const YES = "Yes",
  MORE = "Yes, and don't ask again for npm run lint",
  NO = "No";
const ask = (cmd, o = [YES, MORE, NO]) => [
  "● I'll do that now.",
  "",
  RULE,
  " Bash command",
  " Claude's short description",
  "",
  "╌".repeat(W),
  " " + cmd,
  "╌".repeat(W),
  "",
  " Do you want to proceed?",
  ...o.map((x, i) => (i ? "   " : " ❯ ") + (i + 1) + ". " + x),
  "",
  " tab to amend · esc to cancel",
];
const rest = (text, said = "All 12 checks passed.") => [
  "● " + said,
  "",
  RULE,
  ...("❯ " + (text || "")).split("\n"),
  RULE,
  "  ? for shortcuts",
];

function world(opt = {}) {
  const app = coreRaw();
  const el = () => ({
    style: {},
    classList: { toggle() {}, add() {}, remove() {}, contains: () => false },
    append() {},
    appendChild() {},
    setAttribute() {},
    removeAttribute() {},
  });
  const sent = [],
    sb = {
      console,
      performance: { now: () => performance.now() + 1e6 },
      setTimeout,
      clearTimeout,
      TextEncoder,
      J(o) {
        sent.push(o);
      },
      tabs: [],
      byId: {},
      settingsPages: {},
      CFG: {},
      store: { get: (k, d) => d },
      active: null,
      nextId: 1,
      UiAgentDialog: D,
      Os: { quote: x => x },
      loadScript: async () => {},
      document: {
        createElement: el,
        head: el(),
        body: el(),
        querySelector: () => null,
        addEventListener() {},
        activeElement: null,
        hasFocus: () => true,
      },
      $: () => null,
      notify() {},
      drawCards() {},
      route() {},
      items: () => [],
      cleanText: s => String(s),
      checkAttention(t) {
        t.asking = !!t.fenceNow;
      },
      scanAttention() {},
      newTab() {
        return null;
      },
      closeTab() {},
      setKind() {},
      send() {},
    };
  vm.createContext(sb);
  sb.window = sb;
  vm.runInContext(
    ["FENCE_RE", "ATTN_RE", "FENCE_SECRET", "screenLines", "fenceSelector", "fenceSecret"]
      .map(name => declaration(app, name))
      .join("\n"),
    sb,
  );
  const q = dense(src("queue.js"));
  vm.runInContext(
    q.slice(q.indexOf("function screen(t)"), q.indexOf("window.screenCells=")) + "window.screenCells=screen;",
    sb,
  );
  vm.runInContext(src("ui-agent.js"), sb);
  sb.agentRuns = t => t.agent;
  sb.agentCheck = async t => {
    if (sb.onCheck) await sb.onCheck(t);
    return t.agent !== "";
  };
  const t = { id: 1, kind: "shell", agent: "claude", rowsNow: [], keys: [], av: "resting", _seqParsed: 1 };
  const line = i => {
    const raw = t.rowsNow[i];
    if (raw === undefined) return undefined;
    const cells = [];
    let dim = false;
    for (const ch of raw)
      if (ch === "~") dim = !dim;
      else cells.push([ch, dim]);
    const s = cells.map(c => c[0]).join("");
    return {
      isWrapped: false,
      translateToString: r => (r ? s.trimEnd() : s),
      getCell: x =>
        x >= W
          ? undefined
          : {
              getWidth: () => 1,
              getChars: () => (cells[x] || [""])[0],
              isDim: () => !!(cells[x] || [])[1],
              isInverse: () => 0,
            },
    };
  };
  const typed = d => {
    t.keys.push(d);
    for (const f of t.data) f(d);
    if (t.claude) t.claude(d);
  };
  t.data = [];
  t.term = {
    rows: 40,
    cols: W,
    write: (d, cb) => cb && cb(),
    onData: f => t.data.push(f),
    paste: typed,
    input: typed,
    buffer: {
      active: {
        type: "alternate",
        baseY: 0,
        get cursorY() {
          return Math.max(0, t.rowsNow.length - 1);
        },
        get length() {
          return t.rowsNow.length;
        },
        getLine: line,
      },
    },
  };
  t.term.onData(d => sb.uiOwnerData(t, d));
  sb.tabs.push(t);
  sb.byId[1] = t;
  // one piece of output: the screen is now this
  t.draw = rows => {
    t.rowsNow = rows;
    t._seqParsed++;
    t.asking = !opt.calm && rows.some(x => /Do you want/.test(x));
    t.lastOut = 0;
    sb.scanAttention(t, "x");
  };
  // Claude's field: shows what is typed; Enter empties it
  t.claude = d => {
    if (opt.deaf) return;
    if (/^[1-9]$/.test(d) && t.asking) return t.draw(rest("", "Working"));
    if (d === "\r") {
      t.box = "";
      return t.draw(rest("", "On it."));
    }
    t.box = (t.box || "") + d;
    setTimeout(() => t.draw(rest((opt.draw || (x => x))(t.box))), opt.slow || 5);
  };
  return {
    sb,
    t,
    sent,
    look: () => sb.phoneQuestion(t),
    yes: (h, n = 1, live = () => true) => sb.phoneAnswer(t, h, n, live),
    say: (h, x, live = () => true) => sb.phoneReply(t, h, x, live),
  };
}
(async () => {
  let w = world(),
    t = w.t,
    q,
    q2,
    r;
  t.draw(ask("mysql -u root -pS3cZq9 -e status"));
  q = await w.look();
  ok(
    "a password in the command: hidden on the phone, and only the PC may answer",
    q.kind === "tool" && !JSON.stringify(q).includes("Zq9") && !q.full && !q.options.length,
    q,
  );
  w = world();
  t = w.t;
  t.draw(ask("npm run lint"));
  q = await w.look();
  ok(
    "a complete question: only Yes and No, with their own numbers, and a word about the rest",
    q.kind === "tool" && q.full && q.options.map(o => o.n + o.label).join() === "1Yes,3No" && q.more === true,
    q,
  );
  ok(
    "'don't ask again' is refused on the PC side too",
    (await w.yes(q.hash, 2)) === "changed" && !t.keys.length,
    t.keys,
  );
  for (const n of [0, 4, 9, 10, 1.5, "1", undefined, null])
    if (n !== undefined && (await w.yes(q.hash, n)) !== "changed") ok("option " + n + " refused", false);
  ok("no invented option was typed", !t.keys.length, t.keys);
  ok("Yes sends 1", (await w.yes(q.hash)) === "sent" && t.keys.join() === "1", t.keys);
  // the same question again
  t.draw(ask("npm run lint"));
  r = await w.yes(q.hash);
  ok("the same question again: the old Yes does not fit", r === "changed" && t.keys.length === 1, t.keys);
  q2 = await w.look();
  ok(
    "it has a new name and can be answered",
    q2.kind === "tool" &&
      q2.hash !== q.hash &&
      !q2.sent &&
      (await w.yes(q2.hash, 3)) === "sent" &&
      t.keys.join() === "1,3",
    [q2, t.keys],
  );

  w = world();
  t = w.t;
  t.draw(ask("a"));
  q = await w.look();
  const same = (await w.look()).hash === q.hash;
  t.draw(ask("a"));
  ok("only drawn again: still the same question", same && (await w.look()).hash === q.hash);
  t.draw(["● Claude withdrew it. Do you want to know why?"]);
  t.draw(ask("a"));
  ok(
    "gone for one piece of output (other words like a question stay on screen), then the same again: another one",
    (await w.yes(q.hash)) === "changed" && !t.keys.length,
  );
  q = await w.look();
  t.claude = null;
  t.term.input("1", true);
  t.keys.length = 0;
  ok(
    "answered on the PC, not yet redrawn: an old Yes is refused",
    (await w.yes(q.hash)) === "changed" && !t.keys.length,
    t.keys,
  );
  q = await w.look();
  t.replay = true;
  w.sb.uiAgentPush(t);
  t.replay = false;
  ok("the session was connected again: refused", (await w.yes(q.hash)) === "changed" && !t.keys.length);
  q = await w.look();
  ok(
    "the right is gone or the time is over at the key press: refused",
    (await w.yes(q.hash, 1, () => false)) === "changed" && !t.keys.length,
  );
  q = await w.look();
  w.sb.onCheck = () => {
    w.sb.onCheck = null;
    t.draw(rest(""));
    t.draw(ask("a"));
  };
  ok("replaced by its twin while the PC was checking: refused", (await w.yes(q.hash)) === "changed" && !t.keys.length);

  for (const [name, o, want] of [
    ["edit question", [YES, "Yes, and switch to accept edits (auto-approve file edits)", NO], "1Yes,3No"],
    ["auto mode", [YES, "Yes, and switch to auto mode · auto mode handles these prompts for you", NO], "1Yes,3No"],
    [
      "web page question",
      [YES, "Yes, and don't ask again for example.com", "No, and tell Claude what to do differently"],
      "1Yes,3No, and tell Claude what to do differently",
    ],
    ["two choices", [YES, NO], "1Yes,2No"],
    ["an unknown kind of No", [YES, "No, and never ask again"], "1Yes"],
  ]) {
    w = world();
    w.t.draw(ask("x", o));
    q = await w.look();
    ok(name + ": " + want, q.kind !== "tool" || q.options.map(o => o.n + o.label).join() === want, q);
    if (q.kind !== "tool") ok(name + " is recognised", false, q);
  }

  // Claude on Windows draws ">" and a hard space
  const win = rows => rows.map(x => x.replace(/^\u276f /, ">\u00a0"));
  w = world({ draw: x => x });
  t = w.t;
  {
    const plain = t.draw;
    t.draw = rows => plain(win(rows));
  }
  t.draw(rest('~Try "fix the export"~'));
  q = await w.look();
  ok("the field of Claude on Windows: a message is possible", q.kind === "idle", q);
  ok(
    "it is typed and sent there",
    (await w.say(q.hash, "go on")) === "sent" && JSON.stringify(t.keys) === '["go on","\\r"]',
    t.keys,
  );
  t.av = "working";
  t.draw(rest(""));
  q = await w.look();
  ok(
    "while it works too",
    q.kind === "idle" && (await w.say(q.hash, "one more")) === "sent" && t.keys.slice(-2).join("|") === "one more|\r",
    [q, t.keys],
  );
  t.av = "resting";
  t.keys.length = 0;
  t.draw(rest("my own words"));
  q = await w.look();
  await w.say(q.hash, "from the phone");
  ok("words of the user in it: put aside first, never mixed", t.keys[0] === "\x13", t.keys);
  for (const calm of [0, 1]) {
    w = world({ calm });
    t = w.t;
    t.draw(ask("npm run lint").map(x => x.replace(" ❯ 1.", " > 1.")));
    q = await w.look();
    r = await w.say(q.hash || "", "go on");
    ok("a question with that sign: nothing is typed", q.kind !== "idle" && r === "changed" && !t.keys.length, [q, r]);
    ok(
      "but Yes and No are offered and work",
      q.kind === "tool" && q.options.map(o => o.label).join() === "Yes,No" && (await w.yes(q.hash)) === "sent",
      q,
    );
  }
  for (const [name, rows] of [
    ["an old message", ["> go on", "", "\u25cf Done."]],
    ["a quote below one line", [RULE, "> a quote", "text"]],
    ["a menu", [RULE, "> 1. Yes", "  2. No", RULE, "  Enter to confirm"]],
    ["a menu below the field", [RULE, "> ", RULE, "  > 1. Yes", "    2. No"]],
    ["a list with lines around it", [RULE, "> Yes", "  No", RULE, "  up and down to choose"]],
    ["a search with lines around it", [RULE, "> ~Search~", RULE, "  one", "  two"]],
    ["a shell", ["PS C:\\x> "]],
  ]) {
    w = world();
    w.t.draw(rows);
    q = await w.look();
    ok("not taken for the field: " + name, q.kind !== "idle", q);
  }

  // messages
  w = world();
  t = w.t;
  t.draw(rest('~Try "fix the export"~'));
  q = await w.look();
  ok("empty field with a grey hint: a message is possible", q.kind === "idle", q);
  ok(
    "the message, then Enter",
    (await w.say(q.hash, "go on  with the tests")) === "sent" &&
      JSON.stringify(t.keys) === '["go on  with the tests","\\r"]',
    t.keys,
  );
  for (const said of [
    "Do you want to keep it? I am waiting for your input.",
    "1. Fix the export\n2. Add a test",
    "It printed: Overwrite (y/n)",
  ]) {
    w = world({ calm: 1 });
    t = w.t;
    t.draw(rest("", said).flatMap(x => x.split("\n")));
    t.asking = false;
    t.box = "";
    q = await w.look();
    ok(
      "words like a question in Claude's reply, its field empty: a message goes out",
      q.kind === "idle" && (await w.say(q.hash, "Do you want to go on")) === "sent",
      [said, q, t.keys],
    );
  }
  w = world();
  t = w.t;
  t.draw([...rest("", "Done."), "  Esc to cancel"]);
  t.asking = false;
  ok("a question below the field: no message", (await w.look()).kind === "none");
  w = world();
  t = w.t;
  t.draw(rest('~Try "fix the export"~'));
  q = await w.look();
  await w.say(q.hash, "go on  with the tests");
  // the user's half-written words: Ctrl+S puts them aside first (Claude brings them back itself); when it does not, nothing is typed
  w = world();
  t = w.t;
  const c0 = t.claude;
  t.claude = d => (d === "\x13" ? ((t.box = ""), t.draw(rest(""))) : c0(d));
  t.box = "half a sentence";
  t.draw(rest(t.box));
  q = await w.look();
  ok(
    "words already in the field: put aside, then the message goes",
    q.kind === "idle" &&
      (await w.say(q.hash, "go on")) === "sent" &&
      JSON.stringify(t.keys) === '["\\u0013","go on","\\r"]',
    t.keys,
  );
  w = world();
  t = w.t;
  t.claude = null;
  t.draw(rest("half a sentence"));
  q = await w.look();
  ok(
    "they cannot be put aside: nothing is typed into them",
    (await w.say(q.hash, "go on")) === "changed" && t.keys.join() === "\x13",
    t.keys,
  );
  // a working Claude takes messages: it queues them itself
  w = world();
  t = w.t;
  t.av = "working";
  t.busy = true;
  t.draw(rest("", "Working"));
  q = await w.look();
  setTimeout(() => t.draw(rest(t.box, "Still working")), 100);
  ok(
    "while Claude works: the message goes at once",
    q.kind === "idle" && (await w.say(q.hash, "also the docs")) === "sent" && t.keys.join() === "also the docs,\r",
    [q, t.keys],
  );
  w = world();
  t = w.t;
  t.av = "working";
  t.draw(rest("", "Working"));
  q = await w.look();
  t.draw(ask("npm test"));
  ok(
    "a permission question came up: nothing is typed",
    (await w.say(q.hash, "go on")) === "changed" && !t.keys.length,
    t.keys,
  );
  await w.look();
  t.draw(ask("npm test 2"));
  await w.look();
  t.draw(rest(""));
  t.asking = false;
  ok(
    "a message from before a question does not fit after it",
    (await w.say(q.hash, "go on")) === "changed" && !t.keys.length,
    t.keys,
  );
  w = world({ deaf: 1 });
  t = w.t;
  t.draw(rest(""));
  q = await w.look();
  setTimeout(() => t.draw(ask("rm x")), 200);
  ok(
    "a question between the words and Enter: no Enter",
    (await w.say(q.hash, "go on")) === "typed" && !t.keys.includes("\r"),
    t.keys,
  );
  w = world();
  t = w.t;
  t.draw(["● Done", "", RULE, "something else", "", RULE, "❯ ", RULE, "$ "]);
  ok("a program below the field: no message", (await w.look()).kind === "none");
  t.draw(["❯ x", RULE, "  text", RULE, "  ? for shortcuts"]);
  ok("rows between two lines without the field's sign: no message", (await w.look()).kind === "none");

  const bad = async (name, opt, prep) => {
    const w = world(opt),
      t = w.t;
    t.draw(rest(""));
    const q = await w.look();
    if (prep) prep(w);
    const r = await w.say(q.hash, "go on");
    ok(name + ": typed, but no Enter", r === "typed" && !t.keys.includes("\r") && t._ownerDirty === true, [r, t.keys]);
  };
  await bad("the field holds more than the message", { draw: x => x + " and delete all" });
  await bad("the field holds less", { draw: x => x.slice(0, -1) });
  await bad("the field shows a stand-in for the text", { draw: () => "[Pasted text #1]" });
  await bad("the field shows grey words behind it", { draw: x => x + "~ with the plan~" });
  await bad("nothing arrives in the field", { deaf: true });
  await bad("a question comes up after the paste", {}, w => {
    w.t.claude = () => w.t.draw(ask("rm x"));
  });
  w = world({ slow: 700 });
  w.t.draw(rest(""));
  q = await w.look();
  ok(
    "a slow session gets a moment",
    (await w.say(q.hash, "go on")) === "sent" && w.t.keys.join() === "go on,\r",
    w.t.keys,
  );
  const long = "word ".repeat(100).trim();
  w = world({ draw: x => x.match(/.{1,70}(?: |$)/g).join("\n  ") });
  w.t.draw(rest(""));
  q = await w.look();
  ok("500 letters over several rows", (await w.say(q.hash, long)) === "sent", w.t.rowsNow.slice(0, 5));

  // The phone's own view
  const P = dense(src("remote-phone/phone.js")),
    part = P.slice(P.indexOf("let num=0;"), P.indexOf('$("pairBtn").onclick=')),
    msg = /if\(m\.t==="screen"\)\{([^{}]*)\}/.exec(P)[1];
  const mk = () => {
      let text = "";
      const e = {
        kids: [],
        hidden: false,
        value: "",
        disabled: false,
        scrollTop: 0,
        scrollHeight: 0,
        clientHeight: 0,
        append(...x) {
          e.kids.push(...x);
        },
        get textContent() {
          return text;
        },
        set textContent(v) {
          text = String(v);
          e.kids = [];
        },
      };
      return e;
    },
    els = {},
    $ = id => (els[id] = els[id] || mk()),
    out = [];
  let now = 1e6,
    keys = [],
    cleared = 0;
  const ctx = {
    held: null,
    tried: null,
    talk: null,
    sid: "",
    att: [],
    state: "",
    mode: "chat",
    chatAsked: false,
    askChat() {},
    live: () => ({}),
    paint() {},
    fit() {},
    quiet() {},
    setTimeout() {},
    ready: () => keys,
    clearFiles() {
      cleared++;
      keys = [];
    },
    $,
    JSON,
    String,
    Date: { now: () => now },
    el: (g, c, x) => {
      const e = mk();
      if (x != null) e.textContent = x;
      return e;
    },
    status: x => {
      $("status").textContent = x || "";
    },
    line: { send: m => out.push(m) },
  };
  vm.createContext(ctx);
  vm.runInContext(
    "let cur=1,can=true,sending=false,asked='',talking=null;" + part + ";this.screen=m=>{" + msg + "};this.done=done;",
    ctx,
  );
  const Q = {
    kind: "tool",
    hash: "h1",
    tool: "Bash",
    question: "Do you want to proceed?",
    command: ["npm test"],
    full: true,
    known: true,
    sent: false,
    more: true,
    options: [
      { n: 1, label: "Yes", role: "yes" },
      { n: 3, label: "No", role: "no" },
    ],
  };
  const scr = (s, q, id = 1) => ctx.screen({ can: true, s, screen: { id, title: "x", lines: ["hi"], q } }),
    last = () => out[out.length - 1],
    btn = () => $("opts").kids;
  scr(7, Q);
  now += 1000;
  scr(8, Q);
  btn()[0].onclick();
  ok(
    "phone: the answer names the newest screen",
    last().t === "answer" && last().s === 8 && last().hash === "h1" && last().n === 1,
    last(),
  );
  const n0 = out.length;
  btn()[0].onclick();
  ok("phone: a second tap waits", out.length === n0);
  ctx.done({ id: 1, res: "late" });
  ok(
    "phone: too late is said plainly, the old buttons go, the screen is asked again",
    /^Too late/.test($("status").textContent) &&
      /nothing was sent/.test($("status").textContent) &&
      !btn().length &&
      last().t === "screen",
    $("status").textContent,
  );
  scr(9, Q);
  ok(
    "phone: the question of now is drawn again, the text stays",
    btn().length === 2 &&
      /^Too late/.test($("status").textContent) &&
      /other choices are only on the PC/.test($("askNote").textContent),
    $("askNote").textContent,
  );
  const n1 = out.length;
  btn()[0].onclick();
  ok("phone: a tap meant for the old one does not count", out.length === n1);
  now += 1000;
  btn()[0].onclick();
  ok("phone: a new tap does", out.length === n1 + 1 && last().s === 9);
  ctx.done({ id: 1, res: "sent" });
  scr(10, { kind: "idle", hash: "i1" });
  scr(99, Q, 2);
  $("text").value = "go";
  $("text").oninput();
  scr(11, { kind: "idle", hash: "i2" });
  $("reply").onsubmit({ preventDefault() {} });
  ok(
    "phone: a message names the newest screen of this session",
    last().t === "reply" && last().s === 11 && last().hash === "i2",
    last(),
  );
  let c = out.length;
  ctx.done({ id: 1, res: "late" });
  scr(12, { kind: "idle", hash: "i3" });
  ok(
    "phone: too late: kept, and sent again by itself",
    $("text").value === "go" &&
      out.slice(c).filter(m => m.t === "reply").length === 1 &&
      last().s === 12 &&
      last().hash === "i3",
    last(),
  );
  ctx.done({ id: 1, res: "sent" });
  ok("phone: sent: the field is empty", $("text").value === "");
  scr(13, Q);
  $("text").value = "then test";
  $("text").oninput();
  c = out.length;
  $("reply").onsubmit({ preventDefault() {} });
  ok(
    "phone: a question is open: the message is kept, the field stays",
    out.length === c && !$("reply").hidden && $("text").value === "then test",
  );
  now += 1000;
  btn()[0].onclick();
  ctx.done({ id: 1, res: "sent" });
  ok("phone: a tapped Yes or No keeps the message", $("text").value === "then test");
  scr(14, { kind: "none", why: "draw" });
  c = out.length;
  scr(15, { kind: "idle", hash: "i5" });
  ok(
    "phone: it goes out after the answer, once",
    out.length === c + 1 && last().t === "reply" && last().text === "then test" && last().hash === "i5",
    last(),
  );
  ctx.done({ id: 1, res: "sent" });
  const L0 = ctx.line,
    wait1 = (sid0, sid1) => {
      ctx.line = L0;
      ctx.talk = L0;
      ctx.sid = sid0;
      scr(15, Q);
      $("text").value = "after the break";
      $("text").oninput();
      $("reply").onsubmit({ preventDefault() {} });
      ctx.line = { send: L0.send };
      c = out.length;
      scr(15, { kind: "idle", hash: "n" });
      const early = out.slice(c).some(m => m.t === "reply");
      ctx.talk = ctx.line;
      ctx.sid = sid1;
      scr(15, { kind: "idle", hash: "n" });
      const went = out.slice(c).some(m => m.t === "reply");
      if (went) ctx.done({ id: 1, res: "sent" });
      return [early, went];
    };
  ok(
    "phone: after a new connection: only once the conversation is known, and only the same one",
    wait1("a", "a").join() === "false,true" &&
      wait1("a", "b").join() === "false,false" &&
      wait1("", "b").join() === "false,false",
  );
  ctx.line = L0;
  scr(15, { kind: "idle", hash: "i5" });
  $("text").value = "x";
  $("text").oninput();
  $("reply").onsubmit({ preventDefault() {} });
  c = out.length;
  ctx.done({ id: 1, res: "unsure" });
  scr(15, { kind: "idle", hash: "i5" });
  ok(
    "phone: perhaps sent already: never sent again by itself",
    !out.slice(c).some(m => m.t === "reply") && /may have gone out/.test($("status").textContent),
  );
  $("reply").onsubmit({ preventDefault() {} });
  c = out.length;
  let k = 16;
  for (; k < 40; k++) {
    ctx.done({ id: 1, res: "changed" });
    scr(k, { kind: "idle", hash: "i" + k });
  }
  ok(
    "phone: it does not try for ever, and says so",
    out.slice(c).filter(m => m.t === "reply").length === 6 && /nothing was sent/.test($("status").textContent),
    $("status").textContent,
  );
  scr(40, { kind: "idle", hash: "i40" });
  $("text").value = "look";
  $("text").oninput();
  keys = null;
  const n2 = out.length;
  $("reply").onsubmit({ preventDefault() {} });
  ok(
    "phone: nothing goes while a file is still on its way",
    out.length === n2 && /Wait until every file/.test($("status").textContent),
  );
  keys = ["k1"];
  $("text").value = "a\n b";
  $("reply").onsubmit({ preventDefault() {} });
  ok(
    "phone: a message names its files, new lines become spaces",
    last().files.join() === "k1" && last().text === "a b",
    last(),
  );
  const c1 = cleared;
  ctx.done({ id: 1, res: "changed" });
  ok("phone: not sent: the files stay", cleared === c1 && keys.length === 1);
  scr(41, { kind: "idle", hash: "i41" });
  ctx.done({ id: 1, res: "sent" });
  ok("phone: sent: they go", cleared === c1 + 1);
  // files behind a message: the field must hold exactly the words and these paths, a picture may show as [Image #1]
  const F = ["/Users/me/Library/Caches/x/phone-files/ab-cat.jpg", "/Users/me/x/cd-a.pdf"],
    sendF = async draw => {
      const w = world({ draw }),
        t = w.t;
      t.draw(rest(""));
      const q = await w.look();
      return [await w.sb.phoneReply(t, q.hash, "look", () => true, F), t.keys];
    };
  r = await sendF();
  ok("files: text and paths, then Enter", r[0] === "sent" && r[1][0] === "look " + F.join(" ") && r[1][1] === "\r", r);
  r = await sendF(x => x.replace(F[0], "[Image #1]"));
  ok("files: a picture shown as [Image #1]", r[0] === "sent", r);
  r = await sendF(x => x.replace(F[1], "[Image #2]"));
  ok("files: another file is never taken for a picture", r[0] === "typed" && !r[1].includes("\r"), r);
  r = await sendF(x => x.replace(F[0], "[Image #1] rm"));
  ok("files: other words between them: no Enter", r[0] === "typed" && !r[1].includes("\r"), r);
  // the first message of a new session (ui-agent.js, op "type" with first): arrow + Enter in the trust question must not block it
  const first = async (rows, more = {}) => {
    const w = world(),
      t = w.t;
    t.kind = "claude";
    t.draw(rest('~Try "x"~'));
    t.term.input("\x1b[B", true);
    t.term.input("\r", true);
    t.keys.length = 0;
    t.asking = false;
    if (rows) t.draw(rows);
    t.claude = null;
    t.lastOut = -1e9;
    w.sent.length = 0;
    const marked = t._ownerDirty === true;
    if (!more.fresh) t._dirtyAt -= 6000;
    delete more.fresh;
    w.sb.route({
      t: "uiAgent",
      op: "type",
      rid: 7,
      args: {
        session: 1,
        text: "run the tests",
        enter: true,
        allowMade: true,
        owner: true,
        first: true,
        seq: t._seqParsed,
        ...more,
      },
    });
    await wait(30);
    return { marked, keys: t.keys, r: w.sent.find(o => o.rid === 7) };
  };
  let f = await first(rest('~Try "x"~'));
  ok("first message: typed when the field is really empty", f.marked && f.keys.join() === "run the tests", f);
  f = await first(rest('~Try "x"~'), { fresh: true });
  ok(
    "first message: not right after input, a paste may not be drawn yet",
    f.marked && !f.keys.length && /unsent text/.test(JSON.stringify(f.r)),
    f,
  );
  f = await first(rest("the user is writing"));
  ok(
    "first message: never into words the user has typed",
    f.marked && !f.keys.length && /unsent text/.test(JSON.stringify(f.r)),
    f,
  );
  f = await first(rest('~Try "x"~'), { first: undefined });
  ok(
    "any other typing still waits for the user's next Enter",
    !f.keys.length && /unsent text/.test(JSON.stringify(f.r)),
    f,
  );
  f = await first(rest('~Try "x"~'), { seq: 0 });
  ok("first message: not on a screen that is not drawn yet", !f.keys.length, f);
  f = await first(ask("npm test"));
  ok("first message: never into a question", !f.keys.length, f);
  console.log(`phone page: ${pass}/${pass + fail} passed`);
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.log("FAIL runner", e);
  process.exit(1);
});
