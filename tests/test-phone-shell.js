// The phone page with plain shells and its connection: the pure rules (web/remote-phone/core.js) and the whole page
// (web/remote-phone/phone.js) on a stand-in document, clock and line. No window, no browser.
"use strict";
const vm = require("vm"),
  fs = require("fs"),
  path = require("path"),
  C = require("../web/remote-phone/core.js");
const PAGE = path.join(__dirname, "..", "web", "remote-phone"),
  read = f => fs.readFileSync(path.join(PAGE, f), "utf8");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n + (x !== undefined ? "  " + JSON.stringify(x).slice(0, 400) : ""));
};

function world() {
  let now = 1e6,
    ids = 0;
  const timers = new Map(),
    all = [],
    els = {},
    lines = [];
  const mk = () => {
    let text = "";
    const e = {
      kids: [],
      hidden: false,
      value: "",
      disabled: false,
      className: "",
      style: {},
      dataset: {},
      scrollTop: 0,
      scrollHeight: 0,
      clientHeight: 0,
      offsetHeight: 0,
      isConnected: true,
      classList: {
        set: new Set(),
        add(c) {
          this.set.add(c);
        },
        remove(c) {
          this.set.delete(c);
        },
        contains(c) {
          return this.set.has(c);
        },
        toggle(c, on = !this.set.has(c)) {
          on ? this.set.add(c) : this.set.delete(c);
          return on;
        },
      },
      append(...x) {
        e.kids.push(...x);
      },
      replaceChildren(...x) {
        text = "";
        e.kids = x;
      },
      remove() {},
      setAttribute() {},
      removeAttribute() {},
      addEventListener() {},
      focus() {},
      select() {},
      click() {},
      requestSubmit() {},
      get children() {
        return e.kids;
      },
      get childElementCount() {
        return e.kids.length;
      },
      get textContent() {
        return text + e.kids.map(k => (typeof k === "string" ? k : k.textContent)).join("");
      },
      set textContent(v) {
        text = String(v);
        e.kids = [];
      },
    };
    e.firstElementChild = { onclick: null };
    all.push(e);
    return e;
  };
  const $ = id => (els[id] = els[id] || mk());
  for (const id of ["pair", "list", "shell", "next", "latest", "sheet", "big", "passForm"]) $(id).hidden = true;
  const timer = (fn, ms, every) => {
    timers.set(++ids, { fn, at: now + (ms || 0), every: every ? ms : 0 });
    return ids;
  };
  const me = { id: "d1", key: {}, pc: "pin" };
  const document = {
      hidden: false,
      title: "",
      activeElement: null,
      body: mk(),
      documentElement: { scrollHeight: 0, style: { setProperty() {} } },
      getElementById: $,
      createElement: () => mk(),
      createDocumentFragment: () => mk(),
      addEventListener() {},
    },
    sb = {
      console,
      document,
      __dial: (pin, first, onMsg, onClose) => {
        const l = {
          sent: [],
          open: true,
          send: m => l.sent.push(m),
          close() {
            if (!l.open) return;
            l.open = false;
            onClose("mine");
          },
          hear: m => onMsg(m),
        };
        lines.push(l);
        return l;
      },
      setTimeout: (f, ms) => timer(f, ms),
      setInterval: (f, ms) => timer(f, ms, true),
      clearTimeout: i => timers.delete(i),
      clearInterval: i => timers.delete(i),
      Date: class extends Date {
        static now() {
          return now;
        }
      },
      location: { hash: "", pathname: "/", protocol: "https:", host: "h", origin: "https://h" },
      history: { state: null, pushState() {}, replaceState() {}, back() {} },
      navigator: { language: "en", userAgent: "" },
      localStorage: { getItem: () => null, setItem() {}, removeItem() {} },
      crypto: { subtle: {} },
      isSecureContext: true,
      indexedDB: {
        open() {
          const req = {},
            db = {
              close() {},
              transaction() {
                const t = { objectStore: () => ({ get: () => ({ result: me }), put() {}, delete() {} }) };
                queueMicrotask(() => t.oncomplete && t.oncomplete());
                return t;
              },
            };
          queueMicrotask(() => {
            req.result = db;
            req.onsuccess();
          });
          return req;
        },
      },
      ResizeObserver: class {
        observe() {}
      },
      URL,
      TextEncoder,
      TextDecoder,
      addEventListener() {},
      scrollTo() {},
      innerHeight: 800,
      scrollY: 0,
      confirm: () => true,
    };
  sb.window = sb;
  sb.self = sb;
  vm.createContext(sb);
  vm.runInContext(read("text.js"), sb);
  vm.runInContext(read("core.js"), sb);
  const src = read("phone.js"),
    at = "function dial(pin, first, onMsg, onClose) {";
  if (!src.includes(at)) throw new Error("dial moved");
  vm.runInContext(src.replace(at, at + " return __dial(pin, first, onMsg, onClose);"), sb);
  const settle = async () => {
    for (let i = 0; i < 20; i++) await Promise.resolve();
  };
  const w = {
    $,
    document,
    sandbox: sb,
    els,
    settle,
    get line() {
      return lines[lines.length - 1];
    },
    lines,
    // moves the clock, running what falls due
    async pass(ms) {
      const end = now + ms;
      for (;;) {
        let next = null;
        for (const [i, t] of timers) if (t.at <= end && (!next || t.at < next[1].at)) next = [i, t];
        if (!next) break;
        const [i, t] = next;
        now = Math.max(now, t.at);
        if (t.every) t.at += t.every;
        else timers.delete(i);
        t.fn();
        await settle();
      }
      now = end;
    },
    async hear(m) {
      await w.line.hear(m);
      await settle();
    },
    hello: (can = true) => w.hear({ t: "hello", can }),
    screen: (q, more = {}, shell) =>
      w.hear({
        t: "screen",
        can: true,
        s: 7,
        shell,
        screen: { id: 1, title: "one", lines: ["hi"], state: "", q, ...more },
      }),
    async open() {
      await w.hear({ t: "list", can: true, list: [{ id: 1, title: "one", state: "", cwd: "~/x" }] });
      const b = $("sessions").kids[0].kids[0];
      now += 2000;
      b.onclick();
      await settle();
    },
    sent: t => w.line.sent.filter(m => m.t === t),
    // every word on the page
    words: () =>
      Object.values(els)
        .filter(e => !e.hidden)
        .map(e => e.textContent + " " + (e.placeholder || ""))
        .join(" "),
  };
  return w;
}
const fresh = async () => {
  const w = world();
  await w.settle();
  await w.hello();
  return w;
};
const SH = (state = "prompt", on = true, name = "zsh") => ({ state, on, name });
const NONE = { kind: "none", why: "" },
  YES = {
    kind: "tool",
    hash: "h",
    question: "Go?",
    command: ["ls"],
    full: true,
    known: true,
    options: [{ n: 1, label: "Yes", role: "yes" }],
  };
const type = (w, id, v) => {
  w.$(id).value = v;
  w.$(id).oninput();
};
const submit = (w, id) => w.$(id).onsubmit({ preventDefault() {} });

async function main() {
  /* ---- pure rules ---- */
  ok(
    "kind of shell",
    C.shellKind(SH()) === "on" && C.shellKind(SH("program", false)) === "off" && !C.shellKind(SH("agent")),
  );
  ok("what is expected", C.expect(SH()) === "" && C.expect(SH("program", true, "vim")) === "vim");
  ok("lines", C.lines("a\r\nb\n\n").join("|") === "a|b");
  ok("icons out", C.stripIcons("\ue0b0 main \uf07b \udb80\udc01x €") === " main  x €");
  ok("history order and search", C.history(["b", "a"], ["a", "gc"], "").join() === "b,a,gc");
  ok("history search", C.history([], ["git log", "ls"], "GIT").join() === "git log");
  ok("waited", C.waited(0) === "" && C.waited(250) === "waiting 4 min" && C.waited(30) === "waiting under 1 min");
  const L = [
    { id: 1, state: "needs you", waited: 5 },
    { id: 2, state: "needs you", waited: 90 },
  ];
  ok("next that needs you", C.nextNeed(L, 0).id === 2 && C.nextNeed(L, 2).id === 1 && !C.nextNeed([], 1));
  ok(
    "newest own message",
    C.newestIs(
      [
        { k: "me", x: "a  b\nFile: c" },
        { k: "ai", x: "z" },
      ],
      "a b",
      x => x,
    ),
  );
  ok(
    "not an older one",
    !C.newestIs(
      [
        { k: "me", x: "go" },
        { k: "me", x: "no" },
      ],
      "go",
      x => x,
    ),
  );

  /* ---- a plain shell ---- */
  let w = await fresh();
  await w.open();
  await w.screen(NONE, {}, SH("prompt", false));
  ok("switch off: says what to do", !w.$("ro").hidden && w.$("ro").textContent === C.OFF && w.$("shell").hidden);
  ok("switch off: no word about Claude", !/claude/i.test(w.words()), w.words());
  await w.screen(NONE, {}, SH());
  ok("switch on: the command box", !w.$("shell").hidden && w.$("ro").hidden && w.$("reply").hidden);
  ok("switch on: no word about Claude", !/claude/i.test(w.words()), w.words());
  ok("the header says where", /ready · ~\/x/.test(w.$("sub").textContent), w.$("sub").textContent);
  await w.screen(NONE, { model: "qwen-7b" }, SH());
  ok("the header names a local model", /local model: qwen-7b/.test(w.$("sub").textContent));
  type(w, "shIn", "ls");
  submit(w, "shell");
  let m = w.sent("shell")[0];
  ok(
    "a command names screen, number and what it saw",
    m.op === "run" && m.text === "ls" && m.s === 7 && m.n === 1 && m.expect === "",
    m,
  );
  submit(w, "shell");
  ok("one command at a time", w.sent("shell").length === 1);
  await w.hear({ t: "shell", id: 1, n: m.n, res: "sent" });
  ok("sent: the box is empty", w.$("shIn").value === "");
  w.$("shHist").onclick();
  await w.hear({ t: "history", id: 1, res: "ok", lines: ["make", "ls"] });
  const rowsOf = () => w.$("sheetB").kids[2].kids;
  ok(
    "recent: mine first, no doubles",
    rowsOf()
      .map(b => b.textContent)
      .join() === "ls,make",
    w.$("sheetB").textContent,
  );
  const n = w.sent("shell").length;
  rowsOf()[1].onclick();
  ok("a tap puts it in the box and runs nothing", w.$("shIn").value === "make" && w.sent("shell").length === n);
  type(w, "shIn", "a\nb");
  submit(w, "shell");
  ok("several lines: shown first", w.sent("shell").length === n && /Run 2 lines/.test(w.$("sheetT").textContent));
  w.$("sheetB").kids[1].onclick();
  m = w.sent("shell").pop();
  ok("then sent as confirmed", m.many === true && m.text === "a\nb");
  await w.hear({ t: "shell", id: 1, n: m.n, res: "changed" });
  ok("a refusal is said, the text stays", /changed/.test(w.$("shNote").textContent) && w.$("shIn").value === "a\nb");
  w.$("keys").kids[2].onclick();
  m = w.sent("shell").pop();
  ok("a key goes by name", m.op === "key" && m.key === "ctrl-c" && m.n > 2);
  await w.screen(NONE, {}, SH("program", true, "python3"));
  ok(
    "a running program is named",
    /python3 is running/.test(w.$("shNote").textContent) && /python3 is running/.test(w.$("sub").textContent),
  );
  type(w, "shIn", "secret-answer");
  submit(w, "shell");
  m = w.sent("shell").pop();
  await w.hear({ t: "shell", id: 1, n: m.n, res: "sent" });
  w.$("shHist").onclick();
  ok(
    "an answer to a program is not remembered",
    m.expect === "python3" && !/secret-answer/.test(w.$("sheetB").textContent),
  );

  w = await fresh();
  await w.open();
  await w.screen(NONE, { agent: "codex", state: "working" });
  ok("codex working: no field for Claude", w.$("reply").hidden && !/claude/i.test(w.words()), w.words());

  /* ---- the five faults ---- */
  w = await fresh();
  w.document.hidden = true;
  w.line.sent.length = 0;
  for (let i = 0; i < 8; i++) {
    await w.pass(1000);
    await w.hear({ t: "list", can: true, list: [] });
  }
  ok("1: a hidden page still asks for the list", w.sent("list").length >= 2, w.line.sent);

  w = await fresh();
  await w.open();
  await w.screen(YES);
  await w.pass(1000);
  const yes = w.$("opts").kids[0];
  w.$("lock").onclick();
  const before = w.lines.length;
  w.$("status").textContent = "";
  yes.onclick();
  ok("2: no live line: a tap sends nothing and nothing stays sending", w.$("status").textContent !== "Sending…");
  ok("2: and no new line by itself", w.lines.length === before);

  w = await fresh();
  await w.open();
  await w.screen(YES);
  await w.pass(1000);
  w.$("opts").kids[0].onclick();
  w.$("lock").onclick();
  w.$("pass").value = "secret1";
  submit(w, "passForm");
  await w.settle();
  await w.hello();
  await w.open();
  await w.screen(YES);
  await w.pass(1000);
  w.$("opts").kids[0].onclick();
  ok("2: after a new hello the buttons work", w.sent("answer").length === 1, w.line.sent);

  w = await fresh();
  await w.open();
  await w.screen({ kind: "idle", hash: "i" });
  type(w, "text", "go on please");
  submit(w, "reply");
  w.line.close();
  ok(
    "3: the line broke before the answer: it may have gone out",
    !w.$("held").hidden && /may have gone out/.test(w.$("held").textContent),
    w.$("held").textContent,
  );
  await w.pass(1000);
  await w.hello();
  await w.hear({ t: "chat", id: 1, chat: { id: 1, ver: "v", items: [{ k: "me", x: "go on please" }] } });
  ok("3: the chat has it: the box is emptied", w.$("text").value === "" && w.$("held").hidden);

  w = world();
  await w.settle();
  await w.pass(11500);
  ok("4: a line that never says hello is ended", !w.lines[0].open && w.lines.length > 1, w.lines.length);
  w = world();
  await w.settle();
  await w.hear({ t: "pass" });
  await w.pass(30000);
  ok("4: but not while the password is asked for", w.lines[0].open && w.lines.length === 1);

  /* ---- the whole chat ---- */
  const it = (a, x, more) => ({ k: "ai", a, i: 0, x, more });
  ok(
    "blocks: the newest takes the place of the end, older items stay",
    C.joinNewest([it(1, "a"), it(2, "b")], 1, [it(2, "b"), it(3, "c")], 2)
      .items.map(i => i.x)
      .join() === "a,b,c",
  );
  ok("blocks: a gap starts over", C.joinNewest([it(1, "a")], 0, [it(9, "z")], 9).items.length === 1);
  const many = Array.from({ length: C.KEEP }, (_, n) => it(1000 + n, "m"));
  const j = C.joinOlder(many, 1000, [it(1, "old")]);
  ok("blocks: the page keeps a limited number", j.items.length === C.KEEP && j.items[0].x === "old" && j.detached);

  w = await fresh();
  const SID = "0f0f0f0f-1111-2222-3333-444444444444";
  let y = 0;
  Object.defineProperty(w.document.documentElement, "scrollHeight", { get: () => w.$("chat").kids.length * 100 });
  w.sandbox.scrollTo = (a, b) => (y = b);
  await w.open();
  const block = (items, from) => ({ t: "chat", id: 1, chat: { id: 1, ver: "v" + from, sid: SID, from, items } });
  await w.hear(block([it(500, "newer one", true), it(600, "newest")], 500));
  const texts = () => w.$("chat").kids.map(k => k.textContent);
  ok("chat: says that there is more", texts()[0] === "Show earlier messages", texts());
  w.$("chat").kids[0].onclick();
  const ask = w.sent("older")[0];
  ok("chat: asks for what is before", ask && ask.before === 500 && ask.sid === SID, ask);
  w.sandbox.scrollY = 40;
  await w.hear({
    t: "older",
    id: 1,
    a: 500,
    chat: { id: 1, sid: SID, from: 0, items: [it(0, "first"), it(100, "second")] },
  });
  ok(
    "chat: older messages above, the start marked",
    texts().join("|").startsWith("Start of the conversation|first|second|newer one"),
    texts(),
  );
  ok("chat: the reading place does not jump", y === 40 + 100 * 2, y);
  await w.hear(block([it(500, "newer one", true), it(600, "newest"), it(700, "live")], 500));
  ok("chat: a refresh keeps the older ones", texts().includes("first") && texts().includes("live"), texts());
  w.$("chat")
    .kids.find(k => k.textContent === "Show all")
    .onclick();
  const full = w.sent("full")[0];
  ok("chat: show all asks for that item", full && full.a === 500 && full.i === 0 && full.sid === SID, full);
  await w.hear({ t: "full", id: 1, a: 500, i: 0, chat: { id: 1, sid: SID, x: "the whole long text" } });
  ok("chat: the whole text", texts().includes("the whole long text") && !texts().includes("Show all"), texts());
  await w.hear({ t: "older", id: 1, a: 0, chat: { id: 1, changed: true } });
  ok("chat: another conversation starts from its newest", /changed/.test(w.$("status").textContent));

  w = await fresh();
  await w.open();
  await w.hear({ t: "chat", id: 1, chat: { id: 1, ver: "v", sid: SID, items: [{ k: "ai", x: "old window" }] } });
  ok("chat: a window without positions still shows the newest", w.$("chat").textContent === "old window");

  /* ---- my own words ---- */
  w = await fresh();
  await w.open();
  const mine = (a, x, wait) => ({ k: "me", a, i: 0, x, w: wait });
  await w.hear(block([it(10, "hello")], 0));
  await w.screen({ kind: "idle", hash: "i" });
  type(w, "text", "also the footer");
  submit(w, "reply");
  const last = () => w.$("chat").kids[w.$("chat").kids.length - 1].textContent;
  ok("own words: shown at once", last() === "also the footerSending…", texts());
  await w.hear({ t: "done", id: 1, res: "sent" });
  ok("own words: still there until the record has them", last() === "also the footerSent", texts());
  await w.hear(block([it(10, "hello"), mine(20, "also the footer", true)], 0));
  ok(
    "own words: one copy, waiting for Claude",
    texts()
      .filter(t => t.startsWith("also the footer"))
      .join() === "also the footerQueued: Claude is still working",
    texts(),
  );
  await w.hear(block([it(10, "hello"), it(30, "working on it"), mine(40, "also the footer")], 0));
  ok(
    "own words: delivered, once, without a sign",
    texts()
      .filter(t => t.startsWith("also the footer"))
      .join() === "also the footer",
    texts(),
  );
  await w.screen({ kind: "idle", hash: "j" });
  type(w, "text", "and the header");
  submit(w, "reply");
  await w.hear({ t: "done", id: 1, res: "changed" });
  await w.screen({ kind: "none" });
  ok(
    "own words: a failed send is said and the text kept",
    /Not sent|Sending…/.test(last()) && w.$("text").value === "and the header",
    [last(), w.$("text").value],
  );

  /* ---- pictures ---- */
  w = await fresh();
  await w.open();
  await w.hear(block([{ k: "pic", a: 1, i: 0, p: "raaaaaaaa-0", x: "Picture Claude looked at" }], 0));
  await w.screen({ kind: "idle", hash: "p" });
  const asked = w.sent("pic")[0];
  ok("pictures: asked for small first", asked && asked.small === true && asked.key === "raaaaaaaa-0", asked);
  await w.hear({ t: "pic", id: 1, key: "raaaaaaaa-0", data: null });
  const box = w.$("chat").kids.find(k => k.dataset.p === "raaaaaaaa-0");
  ok("pictures: a failure says so and can be tried again", /Try again/.test(box.textContent) && !box.disabled);
  box.onclick();
  ok("pictures: try again asks once more", w.sent("pic").length === 2);

  /* ---- trouble ---- */
  w = await fresh();
  w.line.close();
  for (let i = 0; i < 4; i++) {
    await w.pass(16000);
  }
  ok(
    "after several tries: what may be wrong, the old list grey",
    w.$("status").textContent === C.AWAY && w.$("list").className === "stale",
    w.$("status").textContent,
  );
  await w.hello();
  ok("back again", w.$("list").className === "");
  await w.hear({ t: "bye", why: "stopped" });
  w.line.close();
  ok("switched off is said", /switched off/.test(w.$("status").textContent), w.$("status").textContent);

  console.log("phone shell: " + pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
}
main();
