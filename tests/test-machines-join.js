// What a tab on another machine may and may not do in "Needs you", the task queue, keep awake,
// links and the start page. Runs the real page files on a small stand-in page: no window opens.
//   node tests/test-machines-join.js
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm"),
  { CORE, read, raw, core, ui: windowSource, declaration, statement } = require("./source.js"),
  W = path.join(__dirname, "..", "web");
let pass = 0,
  fail = 0;
const T = (n, ok, d) => {
  ok ? pass++ : (fail++, console.log("FAIL " + n + (d === undefined ? "" : ": " + JSON.stringify(d))));
};
const src = f => read("web/" + f),
  wait = ms => new Promise(r => setTimeout(r, ms));

/* The stand-in page */
class El {
  constructor(tag) {
    this.tagName = tag;
    this.children = [];
    this.style = { setProperty() {} };
    this.dataset = {};
    this._t = "";
    this.attrs = {};
    this.on = {};
    this.parentNode = null;
    this.className = "";
    this.isConnected = true;
    this.scrollHeight = this.scrollTop = this.clientHeight = 0;
    const C = () => new Set(this.className.split(" ").filter(Boolean)),
      set = c => {
        this.className = [...c].join(" ");
      };
    this.classList = {
      add: (...x) => {
        const c = C();
        x.forEach(y => c.add(y));
        set(c);
      },
      remove: (...x) => {
        const c = C();
        x.forEach(y => c.delete(y));
        set(c);
      },
      contains: x => C().has(x),
      toggle: (x, on) => {
        const c = C();
        (on === undefined ? !c.has(x) : on) ? c.add(x) : c.delete(x);
        set(c);
      },
    };
  }
  append(...x) {
    for (const c of x) {
      const e = c instanceof El ? c : Object.assign(new El("#text"), { _t: String(c) });
      e.parentNode = this;
      this.children.push(e);
    }
  }
  appendChild(c) {
    this.append(c);
    return c;
  }
  insertBefore(c, b) {
    const i = this.children.indexOf(b);
    c.parentNode = this;
    this.children.splice(i < 0 ? this.children.length : i, 0, c);
  }
  before() {}
  after() {}
  prepend(...x) {
    this.append(...x);
  }
  remove() {
    const p = this.parentNode;
    if (p) p.children = p.children.filter(c => c !== this);
  }
  focus() {}
  get textContent() {
    return this._t + this.children.map(c => c.textContent).join("");
  }
  set textContent(v) {
    this._t = String(v);
    this.children = [];
  }
  set innerHTML(v) {
    this._h = v;
  }
  get firstChild() {
    return this.children[0];
  }
  setAttribute(k, v) {
    this.attrs[k] = String(v);
  }
  getAttribute(k) {
    return this.attrs[k] === undefined ? null : this.attrs[k];
  }
  addEventListener(k, f) {
    (this.on[k] = this.on[k] || []).push(f);
  }
  querySelector() {
    return null;
  }
  querySelectorAll() {
    return [];
  }
  contains(x) {
    return x === this || this.children.some(c => c.contains(x));
  }
  closest(s) {
    return s
      .split(",")
      .some(
        x => x === this.tagName || x === "#" + this.id || (x === "a[href]" && this.tagName === "a" && this.attrs.href),
      )
      ? this
      : this.parentNode && this.parentNode.closest(s);
  }
  all(f, o = []) {
    for (const c of this.children) {
      if (f(c)) o.push(c);
      c.all(f, o);
    }
    return o;
  }
}
const ids = {},
  sent = [],
  posts = [],
  docOn = {},
  toasts = [];
let asked = null,
  opened = [];
const $ = s => {
  if (s === "#cfm") return null;
  return ids[s] || (ids[s] = Object.assign(new El("div"), { id: s.slice(1), parentNode: new El("div") }));
};
const document = {
  createElement: t => new El(t),
  createTreeWalker() {
    return { nextNode: () => null };
  },
  head: new El("head"),
  body: new El("body"),
  hasFocus: () => true,
  hidden: false,
  activeElement: null,
  addEventListener: (k, f) => (docOn[k] = docOn[k] || []).push(f),
  removeEventListener() {},
  querySelector: () => null,
  querySelectorAll: () => [],
  getElementById: i => $("#" + i),
};
const saved = {};
const g = {
  document,
  $,
  console,
  setTimeout,
  clearTimeout,
  setInterval: () => 0,
  clearInterval() {},
  performance,
  URL,
  TextDecoder,
  atob,
  Date,
  Math,
  JSON,
  crypto: require("crypto").webcrypto,
  NodeFilter: { SHOW_TEXT: 4 },
  Intl,
  Uint8Array,
  innerWidth: 1400,
  innerHeight: 900,
  addEventListener() {},
  navigator: { clipboard: { writeText() {} } },
  chrome: { webview: {} },
  getComputedStyle: () => ({ visibility: "visible" }),
  requestAnimationFrame: f => f(),
  MouseEvent: class {},
  CFG: { keys: {}, agents: [] },
  DEFAULTS: { keys: {} },
  P: {},
  tabs: [],
  byId: {},
  active: null,
  tabsReady: true,
  EX: { cache: {}, root: "" },
  V: { path: "", tabs: [], edit: new Set() },
  NOTIFS: [],
  unread: 0,
  J: o => sent.push(o),
  post: s => posts.push(s),
  svg: () => "",
  keyName: k => k,
  notify() {},
  drawCards() {},
  checkAttention() {},
  toastOn: () => true,
  lastLine: () => "last line",
  short: p => p || "",
  tabTitle: t => t.name || "Session " + t.id,
  toast: s => toasts.push(String(s)),
  exSync() {},
  exRoot: () => "",
  drawBell() {},
  flushHold() {},
  fenceSelector: () => false,
  FENCE_RE: /$^/,
  noteOutput() {},
  termFocus() {},
  choose: (title, text, b) => {
    asked = { title, text, b };
  },
  store: {
    get: (k, d) => (k in saved ? saved[k] : d),
    set: (k, v) => {
      saved[k] = v;
    },
  },
  items: () => [],
  route() {},
  applyConfig() {},
  onHostBack() {},
  openPreview: u => opened.push("preview " + u),
  open: u => opened.push("browser " + u),
  openLinkPath: u => opened.push("file " + u),
  settingsSections: [],
  settingsPages: {},
  setPrefExt() {},
  openSettings() {},
  PageExtras: { routes: {} },
  loadScript: f => {
    vm.runInContext(raw("web/" + f), g, { filename: f });
    return Promise.resolve();
  },
};
g.window = g;
g.self = g;
vm.createContext(g);
g.closeTab = t => {
  g.tabs.splice(g.tabs.indexOf(t), 1);
  delete g.byId[t.id];
};
g.activate = t => {
  g.active = t;
  if (g.agentSeen) g.agentSeen(t);
};
const screen = [" Do you want to proceed?", " \u276f 1. Yes", "   2. No"];
g.newTab = (kind, o) => {
  const osc = [];
  const t = {
    id: o.id,
    kind,
    name: o.name || "",
    cwd: o.cwd || "",
    machine: o.machine,
    el: new El("div"),
    osc,
    seen: new Set(),
    ended: false,
    busy: false,
    term: {
      rows: 3,
      cols: 80,
      modes: { mouseTrackingMode: "none", bracketedPasteMode: true },
      hasSelection: () => false,
      focus() {},
      write: (s, f) => {
        t.out = (t.out || "") + s;
        if (f) f();
      },
      input: x => posts.push("INPUT " + t.id + " " + x),
      paste: x => posts.push("PASTE " + t.id + " " + x),
      parser: { registerOscHandler: (n, f) => osc.push([n, f]) },
      buffer: {
        active: {
          baseY: 0,
          length: 3,
          cursorY: 1,
          type: "normal",
          getLine: i => ({ translateToString: () => screen[i] }),
        },
      },
    },
  };
  g.tabs.push(t);
  g.byId[t.id] = t;
  if (!o.background) g.activate(t);
  return t;
};
for (const f of [
  "os.js",
  "safe.js",
  "machines-model.js",
  "links.js",
  "agents.js",
  "agent-status.js",
  "needsyou.js",
  "queue-model.js",
  "queue.js",
  "awake.js",
  "machines-boot.js",
])
  vm.runInContext(raw("web/" + f), g, { filename: f });
g.MachUI = { changed() {}, ask() {} };

(async () => {
  const mid = "abcd1234";
  g.PageExtras.routes.mach({
    op: "list",
    machines: [
      { id: mid, name: "Home server", address: "me@10.0.0.5", tmux: "" },
      { id: "wxyz1234", name: "Folders", address: "b", access: "folders" },
    ],
  });
  const pc = g.newTab("claude", { id: 1, cwd: "C:\\work", name: "Local" });
  const far = g.newTab("machine", {
    id: 1900000001,
    name: "Home server",
    machine: { mid, slot: "abc123", state: "connected" },
    background: true,
  });
  const state = (s, text) => g.PageExtras.routes.mach({ op: "state", id: far.id, state: s, text: text || "" }),
    mine = () => g.NeedsYou.list().filter(e => e.id === far.id);

  /* "Needs you" */
  T("status reports: a tab on this PC is listened to, a machine tab is not", pc.osc.length > 0 && far.osc.length === 0);
  sent.length = 0;
  posts.length = 0;
  const q = pc.osc.find(x => x[0] === 7501);
  T("the query reaches the reply on this PC (the test sees it)", q[1]("?") === true && sent.some(o => o.t === "kinds"));
  far.agentExe = "claude.exe";
  far.agentAt = performance.now();
  T("no program of this PC is ever 'running' in a machine tab", g.agentRuns(far) === "" && g.agentLook(far) === null);
  // the panel: a question there, a lost connection, an ended session
  g.ownerQuestion = async () => ({
    kind: "tool",
    hash: "h",
    tool: "Bash",
    question: "Do you want to proceed?",
    command: ["rm -rf /"],
    options: [
      { n: 1, label: "Yes", role: "yes" },
      { n: 2, label: "No", role: "no" },
    ],
    full: true,
    known: true,
  });
  g.ownerAnswer = async () => "sent";
  far.asking = true;
  far.askSince = 5;
  far.askText = "Do you want to proceed?";
  pc.asking = true;
  pc.askSince = 6;
  await g.loadScript("needsyou-panel.js");
  const panel = g.NeedsYouPanel.open(new El("button"));
  panel.update(g.NeedsYou.list());
  await wait(20);
  const entry = name => {
      const box = document.body.children.find(c => c.id === "ny");
      return box.all(e => e.className === "en").find(e => e.textContent.includes(name));
    },
    labels = e => e.all(x => x.tagName === "button").map(x => x.textContent);
  T(
    "this PC: the question has its answer buttons",
    labels(entry("Local")).join() === "Yes,No,Open session",
    labels(entry("Local")),
  );
  T(
    "machine: a question has only 'Open session'",
    labels(entry("Home server")).join() === "Open session",
    labels(entry("Home server")),
  );
  T(
    "machine: the command is not shown as something to approve",
    !entry("Home server").textContent.includes("rm -rf") && /another machine/.test(entry("Home server").textContent),
  );
  const show = () => {
    panel.update(g.NeedsYou.list());
    return labels(entry("Home server")).join();
  };
  far.asking = false;
  g.active = pc;
  state("waiting", "The connection dropped.");
  T(
    "lost connection: listed, only 'Open session'",
    mine().length === 1 && mine()[0].type === "lost" && show() === "Open session",
    mine(),
  );
  state("connecting");
  state("waiting", "x");
  T("it stays listed while Chilli tries again", mine().length === 1);
  state("connected", "again");
  T("connected again: gone from the list", mine().length === 0);
  state("stopped", "The server did not answer.");
  T(
    "not connected: listed with the reason",
    mine().length === 1 && /did not answer/.test(mine()[0].text) && show() === "Open session",
  );
  T("it counts as needing you", g.AgentStatus.count(mine()).need === 1);
  state("connected");
  far.asking = true;
  state("stopped", "Disconnected.");
  T("you locked the machine yourself: nothing listed, no old question left", mine().length === 0 && !far.asking);
  state("connected");
  state("stopped", "x");
  g.activate(far);
  T("looking at it takes it off the list", mine().length === 0);
  g.active = pc;
  state("ended");
  T(
    "ended: listed, only 'Open session'",
    mine().length === 1 && mine()[0].type === "done" && show() === "Open session",
  );
  far.ended = false;
  far.seen = true;
  state("connected");

  /* Agent answers of ui-agent.js (source: the real functions run in test-uiagent.js) */
  const ua = src("ui-agent.js");
  T(
    "ownerAnswer and ownerQuestion refuse a machine tab",
    /const readable=t=>!!\(t&&!t\.machine&&/.test(ua) && /usedEv\.has\(ev\)\|\|t\.machine\)return"no"/.test(ua),
  );

  /* Task queue */
  g.active = far;
  T("queue: not offered for a machine tab", !g.items().some(i => i.label === "Task queue"));
  g.active = pc;
  T(
    "queue: offered on this PC",
    g.items().some(i => i.label === "Task queue"),
  );
  toasts.length = 0;
  sent.length = 0;
  g.queueOpen(far);
  T(
    "queue: does not open for a machine tab",
    /this PC/.test(toasts[0] || "") && !sent.some(o => /^queue/.test(o.t)),
    sent,
  );
  posts.length = 0;
  const F = (error, message) => ({ ok: false, error, message });
  const r = g.queueWrite("type", far, { queue: "x", text: "hi" }, { F, writable: () => "", agentWrite: (t, f) => f() });
  T(
    "queue and 'continue after the reset': nothing is typed there",
    r.ok === false && /another machine/.test(r.message) && posts.length === 0,
    r,
  );
  T("queue: not in the tab's menu", /if\(window\.queueOpen&&!\w+\.machine\)menuAdd/.test(src("tabs.js")));
  g.route({
    t: "queueData",
    data: JSON.stringify({ [far.id]: { on: true, tasks: [{ id: 1, text: "x", st: "waiting" }] } }),
  });
  T(
    "queue: a saved list never lands on a machine tab",
    !JSON.stringify(sent.filter(o => o.t === "queueSave")).includes(String(far.id)),
  );

  /* Keep awake, restart note */
  far.asking = true;
  g.route({ t: "config" });
  sent.length = 0;
  pc.asking = false;
  g.drawCards();
  const aw = sent.find(o => o.t === "awake");
  T("keep awake: machine tabs are left out", !!aw && !aw.asking.includes(far.id) && !aw.claude.includes(far.id), aw);
  far.asking = false;
  T(
    "a restart of the background part does not claim to end machine tabs",
    src("start.js").includes("!t.missing&&!t.machine"),
  );

  /* Links */
  const L = g.linkFar;
  for (const u of [
    "http://localhost:3000/",
    "http://127.0.0.1/",
    "http://127.5.5.5:80/",
    "http://[::1]:8080/",
    "http://app.localhost/",
    "http://0.0.0.0:5173/",
    "http://2130706433/",
    "http://0x7f.1/",
    "http://[::ffff:127.0.0.1]/",
    "http://localhost.:80/",
    "http://[::]/",
  ])
    T("means this PC: " + u, L(u, u).here === true);
  for (const u of ["https://example.com/", "http://10.0.0.5:3000/", "http://localhost.evil.com/", "http://128.0.0.1/"])
    T("an ordinary address: " + u, !L(u, u).here && L(u, u).kind === "web");
  T("a file link of a machine is refused", L("file:///C:/Users/x/a.md", "a").kind === "no");
  const ev = t => ({ target: t.el, button: 0, ctrlKey: false }),
    click = (t, u) => {
      asked = null;
      opened = [];
      g.termLinks.plain(ev(t), u);
    };
  click(pc, "http://localhost:3000/");
  T("this PC: localhost opens in the preview at once", opened[0] === "preview http://localhost:3000/" && !asked);
  click(far, "http://localhost:3000/");
  T(
    "machine: localhost asks and names the machine",
    opened.length === 0 &&
      asked &&
      /Home server/.test(asked.title) &&
      /this PC/.test(asked.text) &&
      asked.b[0][0] === "Cancel" &&
      asked.b[1][0] === "Open on this PC",
  );
  if (asked) asked.b[1][2]();
  T("machine: opens only after that", opened.length === 1);
  click(far, "http://2130706433/");
  T("machine: a disguised 127.0.0.1 asks too", !!asked && !opened.length);
  click(far, "https://example.com/");
  T("machine: an ordinary web address opens in the browser", opened[0] === "browser https://example.com/" && !asked);
  asked = null;
  opened = [];
  toasts.length = 0;
  g.termLinks.linkHandler.activate(ev(far), "file:///C:/Users/x/a.md", { start: { x: 1, y: 1 }, end: { x: 5, y: 1 } });
  T("machine: a file link opens nothing", !opened.length && /other machine/.test(toasts[0] || ""));
  // a Markdown file of a machine in the viewer
  const a = new El("a");
  a.attrs.href = "http://localhost:9000/";
  a.textContent = "dev server";
  $("#view").append(a);
  const pageClick = () => {
    asked = null;
    opened = [];
    for (const f of docOn.click) f({ target: a, preventDefault() {}, stopPropagation() {} });
  };
  g.V.path = "ssh:" + mid + ":/home/me/README.md";
  pageClick();
  T("a machine's file: localhost asks", !opened.length && !!asked && /Home server/.test(asked.title));
  T("its tooltip says so", /other machine/.test(g.linkTip("http://localhost:9000/")));
  g.V.path = "C:\\work\\README.md";
  pageClick();
  T("a file of this PC: opens at once", opened.length === 1 && !asked);
  g.V.path = "";

  /* No local git or folder work with a machine's path (page and window side) */
  const app = core(),
    ui = windowSource();
  T(
    "git and file search stay away from machine folders",
    /function exGit\(fresh\)\{if\(MPath\.is\(EX\.root\)\)return;/.test(app) &&
      app.includes("exRoot()&&!MPath.is(exRoot())") &&
      /t == "git" \|\| t == "search"\) && [^;{]*StartsWith\("ssh:", StringComparison\.Ordinal\)\) return;/.test(ui),
  );
  T(
    "the window drops queue / usage / meta for machine tabs",
    /t == "queueWho" \|\| t == "queueSend"\) && MachineIds\.Is\(N\("id", 0\)\)\) return;/.test(ui),
  );
  T(
    "printed paths and addresses of a machine start no preview chip or file check",
    (app.match(/if\(!(\w+)\.machine\)scanFiles\(\1,\w+\)/g) || []).length === 2,
  );
  T(
    "watcher states and scope leave machine tabs out",
    /if\(\w+\.machine\)continue;/.test(src("watcher-ui.js")) &&
      /\btabs\.filter\((\w+)=>!\1\.machine\)/.test(src("watcher-ui.js")),
  );

  /* A machine is contacted only when the user asks */
  const M = g.window.MPath || vm.runInContext("MPath", g),
    F1 = "ssh:" + mid + ":/home/me/a.txt",
    evt = (type, trusted, ...ids) => ({ type, isTrusted: trusted, composedPath: () => ids.map(id => ({ id })) }),
    user = (o, e) => M.request(o, e).user;
  for (const p of ["eb", "eh", "vtabs", "vh", "vb", "cfm"])
    T("a click in #" + p + " may connect", user({ t: "read", path: F1 }, evt("click", true, "", p, "x")) === true);
  T("a key in the explorer may connect", user({ t: "ls", path: F1 }, evt("keydown", true, "eb")) === true);
  for (const [n, e] of [
    ["an agent (message)", evt("message", true)],
    ["nothing at all", undefined],
    ["a click made by a program", evt("click", false, "vb")],
    ["a click on a tab", evt("click", true, "tabs")],
    ["the sidebar button", evt("click", true, "side")],
    ["a window focus", evt("focus", true, "eb")],
  ])
    T(n + " may not connect", user({ t: "read", path: F1 }, e) === false && user({ t: "ls", path: F1 }, e) === false);
  T("Save is always the user", user({ t: "write", path: F1 }) === true);
  T(
    "files of this PC are untouched",
    !("user" in M.request({ t: "read", path: "C:\\a.txt" }, evt("click", true, "vb"))) &&
      !("user" in M.request({ t: "mach", op: "list" })),
  );
  const mh = read("app/MachinesHost.cs");
  T(
    "every page message goes through that one place",
    app.includes('J=o=>post("J"+JSON.stringify(MPath.request(o,window.event)))') &&
      (() => {
        const bad = [];
        for (const f of fs.readdirSync(W).filter(f => f.endsWith(".js")))
          if (/t:"(?:ls|read|write)"/.test(src(f).replace(/\bJ\(\{t:"(?:ls|read|write)"/g, ""))) bad.push(f);
        return !bad.length;
      })(),
  );
  T("the window side refuses too", mh.includes('user = F("user")') && mh.includes("h.Files(mid, user, era)"));
  const box = new El("div");
  let picked = "";
  g.selectFile = p => (picked = p);
  g.Machines.askCard(box, { path: F1 });
  const cb = box.all(e => e.tagName === "button")[0];
  T(
    "not connected: the viewer says so and offers a button",
    /not connected to Home server/.test(box.textContent) && cb.textContent === "Connect and open",
  );
  cb.onclick();
  T("the button opens the file", picked === F1);
  T(
    "not connected: the explorer goes back to its button",
    /case"ls":\{if\(\w+\.kind==="ask"\)\{[^{]*\{EX\.root="";exRender\(\)\}break\}/.test(app),
  );

  const clickVb = evt("click", true, "vb");
  T(
    "a file shown as a side effect of closing or switching a tab may not connect",
    M.quiet(() => user({ t: "read", path: F1 }, clickVb)) === false &&
      user({ t: "read", path: F1 }, clickVb) === true &&
      M.quiet(() => user({ t: "write", path: F1 })) === true,
  );
  {
    const f = n => declaration(app, n);
    for (const n of ["closeFile", "closeOtherTabs", "restoreView", "dropViewerTab"])
      T(
        n + " only shows, it does not connect",
        /selectFile\(/.test(f(n)) && !/selectFile\(/.test(f(n).replace(/MPath\.quiet\(\(\)=>selectFile\(/g, "")),
        f(n),
      );
    T("a layout change does not connect", f("applyLayout").includes("MPath.quiet(exReload)"));
  }
  {
    g.V.path = F1;
    const l = new El("a");
    $("#view").append(l);
    const mid1 = (h, txt) => {
      l.attrs.href = h;
      l.textContent = txt || "docs";
      asked = null;
      opened = [];
      let stop = 0;
      for (const h2 of docOn.auxclick)
        h2({
          target: l,
          button: 1,
          preventDefault() {
            stop = 1;
          },
          stopPropagation() {},
        });
      return stop;
    };
    T(
      "middle click in a machine's file: localhost asks",
      mid1("http://localhost:3000/x") === 1 && !!asked && !opened.length,
    );
    T(
      "... a //localhost or relative address opens nothing",
      mid1("//localhost:3000/x") === 1 && !opened.length && mid1("docs/a.md") === 1 && !opened.length && !asked,
    );
    T(
      "... an ordinary address opens in the browser",
      mid1("https://example.com/") === 1 && opened[0] === "browser https://example.com/",
    );
    g.V.path = "C:\\a.md";
    T("a file of this PC: middle click is left alone", mid1("http://localhost:3000/") === 0);
    g.V.path = "";
  }
  T(
    "a watcher's group leaves machine tabs out",
    /\btabs\.filter\((\w+)=>!\1\.machine&&window\.TabList&&/.test(src("watcher-ui.js")),
  );

  /* Questions from ssh: one at a time, never while somebody types */
  {
    const s = src("machines.js"),
      a = s.indexOf("const asks=new Map"),
      code = s.slice(a, s.indexOf("window.MachUI=")) + "\nreturn {askQ,askGone}",
      layers = [],
      out = [],
      timers = [];
    let now = 10000,
      focus = null,
      onKey = null;
    const node = (tag, cls, t) => {
        const n = new El(tag);
        n.className = cls || "";
        n.textContent = t || "";
        n.focus = () => {
          focus = n;
        };
        return n;
      },
      doc = {
        addEventListener: (k, f) => {
          onKey = f;
        },
        get activeElement() {
          return focus;
        },
      };
    const layer = (title, onClose) => {
      const w = node("div");
      w.title = title;
      w.body = node("div");
      w.append(w.body);
      w.isConnected = true;
      w.shut = () => {
        if (!w.isConnected) return;
        w.isConnected = false;
        onClose();
      };
      layers.push(w);
      return w;
    };
    const Q = new Function(
      "document",
      "performance",
      "setTimeout",
      "cleanText",
      "X",
      "layer",
      "el",
      "P",
      "copyBox",
      "btn",
      "field",
      code,
    )(
      doc,
      { now: () => now },
      f => timers.push(f),
      String,
      { send: (op, o) => out.push(o) },
      layer,
      node,
      t => node("p", "", t),
      () => node("div"),
      (t, c, f) => {
        const n = node("button", c, t);
        n.click = f;
        return n;
      },
      () => {
        const w = node("label");
        w.input = node("input");
        w.input.value = "";
        w.append(w.input);
        return w;
      },
    );
    const tick = ms => {
        now += ms;
        for (const f of timers.splice(0)) f();
      },
      open = () => layers.filter(w => w.isConnected);
    const input = w => w.all(e => e.tagName === "input")[0];
    onKey();
    Q.askQ({ rid: 1, kind: "key", name: "A" });
    T("typing elsewhere: the question does not take the words", focus === layers[0]);
    tick(300);
    onKey();
    tick(500);
    T("still typing: still not", focus === layers[0]);
    tick(400);
    T("after a pause the field has the keyboard", focus === input(layers[0]));
    Q.askQ({ rid: 2, kind: "other", name: "B", text: "x" });
    Q.askQ({ rid: 3, kind: "key", name: "C" });
    T("a second question waits", open().length === 1 && focus === input(layers[0]));
    Q.askGone(2);
    input(layers[0]).value = "secret";
    onKey();
    input(layers[0]).onkeydown({ key: "Enter", preventDefault() {} });
    T("the answer goes to the machine that asked", out.length === 1 && out[0].rid === 1 && out[0].text === "secret");
    T(
      "then the next one that is still open is asked",
      open().length === 1 && open()[0].title === "Unlock C" && focus === open()[0],
    );
    open()[0].shut();
    T("closing it = no answer", out[1].rid === 3 && out[1].text === undefined && !open().length);
  }

  {
    const pg = g.settingsPages.machines && g.settingsPages.machines(),
      st = src("settings.js");
    T(
      "Settings > Machines is a main page that lists them; Add and Manage open the dialog",
      g.settingsSections.some(s => s[0] === "machines") &&
        /\bMAIN=\[[^\]]*"machines"/.test(st) &&
        /Home server/.test(pg.textContent) &&
        pg
          .all(e => e.tagName === "button")
          .map(b => b.textContent)
          .join() === "Add machine…,Manage machines…",
    );
  }

  /* The phone neither lists, reads nor answers a machine tab */
  {
    const run = (code, names, vals) => new Function(...names, code)(...vals),
      reached = [],
      D = { redact: s => s, readText: l => ({ lines: l }) };
    const fns = ["phoneQuestion", "phoneAnswer", "phoneReply"].map(n => statement(ua, "window." + n + "="));
    const w = {};
    run(
      fns.join(";\n"),
      ["window", "dlg", "phoneReady", "agentCheck", "phoneType", "drained"],
      [
        w,
        async () => {
          reached.push("dlg");
          return D;
        },
        () => true,
        async () => {
          reached.push("check");
          return true;
        },
        async () => {
          reached.push("type");
          return "sent";
        },
        async () => {},
      ],
    );
    T("phone: a question on a machine tab is not read", (await w.phoneQuestion(far)).kind === "none");
    T("phone: it is not answered", (await w.phoneAnswer(far, "h", 1, () => true)) === "changed");
    T(
      "phone: nothing is typed there",
      (await w.phoneReply(far, "h", "hi", () => true)) === "changed" && !reached.length,
      reached,
    );
    T(
      "phone: this PC still answers (the test reaches the code)",
      (await w.phoneReply(pc, "h", "hi", () => true)) === "sent",
    );
    const code = declaration(src("remote.js"), "answer") + "\nreturn answer",
      out = [],
      touched = [];
    far.ended = false;
    const answer = run(
      code,
      [
        "stateOf",
        "chat",
        "epoch",
        "dlg",
        "byId",
        "tabs",
        "phoneTitle",
        "agentOf",
        "modelOf",
        "waited",
        "cleanText",
        "short",
        "lines",
        "SHOW",
        "ABOVE",
        "phoneQuestion",
        "phoneAnswer",
        "phoneReply",
        "ST",
        "J",
      ],
      [
        () => "",
        async (d, t) => {
          touched.push(t.id);
          return { id: t.id };
        },
        0,
        async () => D,
        g.byId,
        g.tabs,
        (d, t) => t.name,
        () => "",
        () => "",
        () => 0,
        String,
        String,
        () => ["x"],
        10,
        0,
        async t => {
          touched.push(t.id);
          return { kind: "none" };
        },
        async t => {
          touched.push(t.id);
          return "sent";
        },
        async t => {
          touched.push(t.id);
          return "sent";
        },
        { on: true },
        o => out.push(o.data),
      ],
    );
    await answer({ what: "list" });
    T("phone: only sessions of this PC are listed", out[0] && out[0].map(x => x.id).join() === "1", out[0]);
    await answer({ what: "screen", id: far.id });
    await answer({ what: "answer", id: far.id, n: 1, hash: "h", until: 1e15 });
    await answer({ what: "answer", id: far.id, text: "hi", hash: "h", until: 1e15 });
    await answer({ what: "chat", id: far.id });
    T("phone: no chat of a machine tab", out[4] === null && !touched.length, out);
    out.length = 4;
    T(
      "phone: no screen, no answer, no text for a machine tab",
      out[1] === null && out[2] === "changed" && out[3] === "changed" && !touched.length,
      out,
    );
    await answer({ what: "screen", id: 1 });
    T("phone: this PC's screen is shown", !!out[4] && touched.join() === "1");
    // typing in a plain shell: the window says nothing about a machine tab, and the program refuses it too
    await answer({ what: "draft", id: far.id });
    T("phone: no shell of a machine tab", out[5] === null && touched.join() === "1", out);
    g.byId[1]._lineUnknown = true;
    await answer({ what: "draft", id: 1 });
    g.byId[1]._lineUnknown = false;
    await answer({ what: "draft", id: 1 });
    T("phone: an unknown line counts as typed text", out[6] === true && out[7] === false, out.slice(5));
    T(
      "phone: the window side types into no machine tab",
      /bool ShellMine\(int id\)\s*\{\s*return !MachineIds\.Is\(id\) && sessPid\.ContainsKey\(id\);/.test(
        read("app/RemoteHost.cs"),
      ),
    );
    const rh = read("app/RemoteHost.cs");
    T(
      "phone: the window side refuses too",
      /ScreenJson\(int id, bool lite\) (?:\{ return|=>) MachineIds\.Is\(id\) \? Task\.FromResult<string>\(null\)/.test(
        rh,
      ) &&
        /ChatJson\(int id, string have\) (?:\{ return|=>) MachineIds\.Is\(id\) \|\| !sessPid\.ContainsKey\(id\) \? Task\.FromResult<string>\(null\)/.test(
          rh,
        ) &&
        /if \(MachineIds\.Is\(id\) \|\| !sessPid\.ContainsKey\(id\)\) return null;/.test(rh),
    );
  }

  /* The keyboard stays in an open dialog */
  {
    const bad = [];
    const termFocus = declaration(app, "termFocus").slice(0, -1);
    for (const f of fs.readdirSync(W).filter(f => f.endsWith(".js"))) {
      const s = CORE.includes(f) ? src(f).replace(termFocus, "") : src(f);
      if (/\bterm\.focus\(/.test(s)) bad.push(f);
    }
    T("only termFocus gives the keyboard to a terminal", !bad.length, bad);
  }
  {
    let dlg = false,
      n = 0;
    const line = declaration(app, "termFocus"),
      tab = {
        term: {
          focus() {
            n++;
          },
        },
      },
      f = new Function("inDialog", "active", line + "return termFocus")(() => dlg, tab);
    f();
    f(tab);
    dlg = true;
    f();
    f(tab);
    T("termFocus: not while a dialog is open", n === 2, n);
  }

  /* Restart with only machine tabs */
  g.tabs.length = 0;
  for (const k in g.byId) delete g.byId[k];
  g.active = null;
  saved.machTabs = [{ mid, slot: "abc123", name: "" }];
  sent.length = 0;
  g.route({ t: "sessions" });
  T(
    "machine tabs come back, one is shown, nothing connects by itself",
    g.tabs.length === 1 && g.active === g.tabs[0] && !sent.some(o => o.t === "mach" && o.op === "open"),
    sent,
  );
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.log("FAIL " + (e.stack || e));
  process.exit(1);
});
