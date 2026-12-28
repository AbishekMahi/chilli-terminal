// Home (web/start.js): the title bar button, the open sessions and the links, run with a small stand-in for the page.
// node tests/test-home.js
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm");
let n = 0,
  bad = 0;
const ok = (name, v) => {
  n++;
  if (!v) bad++;
  console.log((v ? "ok   " : "FAIL ") + name);
};

let doc;
class El {
  constructor(tag) {
    Object.assign(this, { tag, children: [], parent: null, className: "", id: "", dataset: {}, attrs: {}, on: {} });
    this.value = "";
    this.text = "";
    this.html = "";
    const list = () => this.className.split(" ").filter(Boolean);
    this.classList = {
      contains: c => list().includes(c),
      add: c => this.classList.toggle(c, true),
      remove: c => this.classList.toggle(c, false),
      toggle: (c, on = !list().includes(c)) => {
        this.className = [...list().filter(x => x !== c), ...(on ? [c] : [])].join(" ");
      },
    };
  }
  set textContent(v) {
    this.children = [];
    this.text = String(v);
  }
  get textContent() {
    return this.text + this.children.map(c => c.textContent).join("");
  }
  set innerHTML(v) {
    this.html = v;
  }
  get firstChild() {
    return this.children[0] || null;
  }
  append(...all) {
    for (const c of all) {
      c.parent = this;
      this.children.push(c);
    }
  }
  setAttribute(k, v) {
    this.attrs[k] = v;
  }
  addEventListener(type, fn) {
    (this.on[type] = this.on[type] || []).push(fn);
  }
  all() {
    return this.children.flatMap(c => [c, ...c.all()]);
  }
  contains(e) {
    return e === this || this.all().includes(e);
  }
  matches(sel) {
    const m = /^([a-z]*)(#[\w-]+)?((?:\.[\w-]+)*)(\[data-(\w+)(?:="([^"]*)")?\])?$/.exec(sel);
    if (!m) return false;
    const [, tag, id, cls, data, key, value] = m;
    return (
      (!tag || this.tag === tag) &&
      (!id || this.id === id.slice(1)) &&
      cls
        .split(".")
        .filter(Boolean)
        .every(c => this.classList.contains(c)) &&
      (!data || (key in this.dataset && (value === undefined || String(this.dataset[key]) === value)))
    );
  }
  querySelectorAll(sel) {
    const parts = sel.split(" "),
      last = parts.pop();
    return this.all().filter(e => {
      if (!e.matches(last)) return false;
      let up = e.parent;
      for (let i = parts.length - 1; i >= 0; i--, up = up.parent) {
        while (up && !up.matches(parts[i])) up = up.parent;
        if (!up) return false;
      }
      return true;
    });
  }
  querySelector(sel) {
    return this.querySelectorAll(sel)[0] || null;
  }
  focus() {
    doc.activeElement = this;
    for (const fn of doc.on.focusin || []) fn({ target: this });
  }
}

const tabs = [],
  byId = {},
  calls = [];
const body = new El("body"),
  main = new El("main"),
  bHome = new El("button"),
  termsEl = new El("div");
main.id = "main";
bHome.id = "bHome";
body.append(bHome, main);
doc = {
  body,
  hidden: false,
  activeElement: body,
  on: {},
  createElement: t => new El(t),
  addEventListener: (type, fn) => (doc.on[type] = doc.on[type] || []).push(fn),
};
const g = {
  document: doc,
  Os: { mac: true, slashEnd: p => p },
  P: {},
  CFG: { keys: {} },
  HOME: "/home/x",
  tabs,
  byId,
  termsEl,
  active: null,
  showSide: false,
  showExp: false,
  store: { get: (k, d) => d, set() {} },
  $: s => (s === "#tq" ? new El("input") : body.querySelector(s)),
  svg: name => "<svg " + name + "></svg>",
  sessIcon: () => "term",
  cleanText: (s, max) =>
    String(s)
      .replace(/[\u0000-\u001f\u202e]/g, "")
      .slice(0, max),
  tabTitle: t => g.cleanText(t.name, 256),
  leaf: p => String(p).split("/").pop(),
  short: p => g.cleanText(p || "", 4096),
  isLocalDrivePath: () => true,
  osT: s => s,
  keyName: k => k,
  NARROW: () => false,
  ListView: { state: t => t.st },
  localModels: { open() {}, models: () => calls.push("models") },
  settingsSections: [["remote", "Phone"]],
  openSettings: s => calls.push("settings " + (s || "")),
  openHelp: () => calls.push("help"),
  J() {},
  requestAnimationFrame: fn => fn(),
  setTimeout: fn => fn(),
  addEventListener() {},
  applyLayout: () => calls.push("layout"),
  fitAll() {},
  termFocus: () => calls.push("termFocus"),
  drawCards() {},
  route() {},
  run() {},
  items: () => [],
  plusMenu() {},
  activate: t => {
    g.active = t;
    calls.push("activate " + t.id);
  },
};
g.window = g;
vm.createContext(g);
vm.runInContext(fs.readFileSync(path.join(__dirname, "..", "web", "start.js"), "utf8"), g);

const S = g.startPage,
  page = () => main.querySelector("#start"),
  rows = () => page().querySelectorAll(".sses"),
  names = () => rows().map(r => r.querySelector("b").textContent),
  add = (name, st, extra) => {
    const t = { id: tabs.length + 1, name, st, kind: "shell", cwd: "/w/" + name, ...extra };
    tabs.push(t);
    byId[t.id] = t;
    return t;
  };

ok(
  "the logo in the title bar is the button",
  /<button id="bHome"[^>]*>\s*<img class="brand"[^>]*><span class="wm">/.test(
    require("fs").readFileSync(require("path").join(__dirname, "..", "web", "index.html"), "utf8"),
  ),
);
bHome.onclick();
ok("it opens Home", S.isOpen() && bHome.attrs["aria-pressed"] === "true" && page().attrs["aria-label"] === "Home");
ok("no sessions: no such part", !page().textContent.includes("Open sessions") && !rows().length);
ok("no sessions: no close button", !page().querySelector(".sclose"));
bHome.onclick();
ok("pressed again with no session it stays", S.isOpen());
S.close(true);
ok("closing releases the button", bHome.attrs["aria-pressed"] === "false" && !bHome.classList.contains("on"));

const hostile = "<img src=x onerror=1>\u202e\u0007";
add("quiet one", ["quiet", "Ready"], { kind: "claude" });
add("done one", ["done", "Finished"], { agentExe: "codex.exe" });
add(hostile, ["work", "Working"], { agentExe: "constructor" });
add("waits", ["need", "Waiting for you"]);
g.active = tabs[0];
bHome.onclick();
ok(
  "those that need you, then working, then the rest",
  names().join("|") === "waits|<img src=x onerror=1>|quiet one|done one",
);
ok(
  "names are text, never markup",
  rows().every(r => r.all().every(e => !e.html.includes("onerror"))),
);
ok(
  "state in words, agent and folder",
  rows()[0].textContent.includes("Waiting for you") &&
    rows()[2].textContent.includes("Claude Code · /w/quiet one") &&
    rows()[3].textContent.includes("Codex") &&
    rows()[1].textContent.includes("constructor"),
);
ok("focus starts on the first session", doc.activeElement === rows()[0]);

const before = rows()[0];
g.drawCards();
ok("nothing changed: nothing rebuilt", rows()[0] === before);
rows()[2].focus();
tabs[0].st = ["need", "Stopped with an error"];
g.drawCards();
ok("a change redraws and keeps the focused session", names()[0] === "quiet one" && doc.activeElement === rows()[0]);
doc.hidden = true;
tabs[0].st = ["work", "Working"];
g.drawCards();
ok("nothing while the window is hidden", rows()[0].textContent.includes("Stopped with an error"));
doc.hidden = false;
(doc.on.visibilitychange || []).forEach(fn => fn());
ok("up to date when it shows again", names()[0] === "waits");
page().querySelector("#homeSes").onpointerdown();
tabs[0].st = ["need", "Waiting for you"];
g.drawCards();
ok("no redraw under a pressed mouse button", names()[0] === "waits");
doc.on.pointerup.forEach(fn => fn());
ok("redrawn after it is let go", names()[0] === "quiet one");

rows()[1].onclick();
ok("a click goes to the session", calls.includes("activate 4") && !S.isOpen());

for (let i = 0; i < 40; i++) add("n".repeat(500) + i, ["quiet", "Shell"]);
bHome.onclick();
const all = page().querySelector("#stAll");
ok("at most 8, then Show all", rows().length === 8 && all.textContent === "Show all 44 sessions");
all.onclick();
ok("Show all goes to the session list", !S.isOpen() && g.showSide === true && calls.includes("layout"));

bHome.onclick();
const link = id => page().querySelector('[data-l="' + id + '"]');
for (const id of ["models", "phone", "settings", "help"]) link(id).onclick();
ok(
  "links to the four places",
  ["models", "settings remote", "settings ", "help"].every(c => calls.includes(c)),
);
link("settings").focus();
termsEl.parent = null;
const hiddenTerm = new El("textarea");
termsEl.append(hiddenTerm);
hiddenTerm.focus();
ok("focus returns to where it was, not to the hidden session", doc.activeElement === link("settings"));
calls.length = 0;
bHome.onclick();
ok("pressed again it goes back to the session", !S.isOpen() && calls.includes("termFocus"));
ok(
  "the list of commands has Home",
  g.items().some(i => i.label === "Home"),
);

console.log(`${n - bad}/${n} passed`);
process.exit(bad ? 1 : 0);
