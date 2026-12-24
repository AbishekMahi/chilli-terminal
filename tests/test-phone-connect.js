// Settings > Phone (web/remote-page.js): the ways to connect, the one next step, and what a click sends to the program. The real
// source runs in a sandbox with a very small stand-in for the page. No window, no browser.
"use strict";
const fs = require("fs");
const path = require("path");
const vm = require("vm");
const source = fs.readFileSync(path.join(__dirname, "..", "web", "remote-page.js"), "utf8");

let failed = 0;
const ok = (name, condition, extra) => {
  if (!condition) failed++;
  console.log(
    (condition ? "PASS " : "FAIL ") + name + (condition || extra === undefined ? "" : "  " + JSON.stringify(extra)),
  );
};

class Node {
  constructor(tag) {
    Object.assign(this, { tag, className: "", own: "", kids: [], attributes: {}, isConnected: true, style: {} });
    this.classList = { add: c => (this.className += " " + c) };
  }
  get childElementCount() {
    return this.kids.length;
  }
  get textContent() {
    return this.own + this.kids.map(k => k.textContent).join(" ");
  }
  set textContent(text) {
    this.own = String(text);
    this.kids = [];
  }
  set innerHTML(html) {
    throw new Error("innerHTML is not allowed here");
  }
  append(...kids) {
    this.kids.push(...kids.map(k => (typeof k === "string" ? Object.assign(new Node("#text"), { own: k }) : k)));
  }
  replaceChildren(...kids) {
    this.kids = [];
    this.append(...kids);
  }
  setAttribute(name, value) {
    this.attributes[name] = value;
  }
  focus() {}
  all(match, found = []) {
    for (const k of this.kids) {
      if (match(k)) found.push(k);
      k.all(match, found);
    }
    return found;
  }
  querySelector(selector) {
    if (selector === ".cleft") return this.all(k => k.className === "cleft")[0] || null;
    const value = /value="(\w+)"/.exec(selector);
    return value ? this.all(k => k.tag === "input" && k.value === value[1])[0] || null : null;
  }
}

const OFF = {
  on: false,
  mode: "",
  note: "",
  helper: true,
  token: false,
  open: "",
  kept: false,
  pass: true,
  fetch: -1,
  devices: [],
  connected: [],
  tail: { known: true, here: false, step: "", text: "" },
};

function open(change = {}, prefs = {}) {
  const sent = [];
  const asked = [];
  const opened = [];
  const w = {
    PageExtras: {
      el: (tag, cls, text) => {
        const e = new Node(tag);
        e.className = cls || "";
        if (text != null) e.own = String(text);
        return e;
      },
    },
    PhoneAccess: { state: { ...OFF, ...change }, send: (op, o) => sent.push({ op, ...o }), leftText: s => s + " s" },
    choose: (...a) => asked.push(a),
    open: url => opened.push(url),
  };
  const box = {
    window: w,
    document: { createElement: tag => new Node(tag), createTextNode: t => t, querySelector: () => null },
    store: { get: (k, d) => (k in prefs ? prefs[k] : d), set: (k, v) => (prefs[k] = v) },
    osT: s => s,
    cleanText: (s, n) => String(s).slice(0, n),
    tabTitle: t => t.title,
    tabs: [],
    toast: () => {},
    J: o => sent.push(o),
    ChilliQR: { draw: () => {} },
    setTimeout: () => 0,
  };
  vm.runInNewContext(source, box);
  const page = new Node("div");
  w.PhonePage.open(page);
  const button = label => page.all(k => k.tag === "button" && k.textContent === label)[0];
  const tell = more => {
    const before = w.PhoneAccess.state;
    w.PhoneAccess.state = { ...before, ...more };
    w.PhonePage.changed(before);
  };
  return {
    page,
    sent,
    asked,
    opened,
    prefs,
    button,
    tell,
    ways: () => page.all(k => k.tag === "input" && k.type === "radio"),
  };
}
const tail = (step, here = true) => ({ known: true, here, step, text: "why: " + step });
const starts = p => p.sent.filter(m => m.op === "start");

{
  const p = open();
  ok(
    "without Tailscale the free address comes first and is chosen",
    p
      .ways()
      .map(r => r.value)
      .join() === "quick,tail,funnel,own" && p.ways()[0].checked,
  );
  ok(
    "opening the page runs nothing: it only asks whether Tailscale is installed",
    JSON.stringify(p.sent) === '[{"op":"look","run":false}]',
    p.sent,
  );
  ok("one main button", p.page.all(k => / go$/.test(k.className)).length === 1);
}
{
  const p = open({ tail: tail("") });
  ok(
    "with Tailscale the private way comes first and is chosen",
    p
      .ways()
      .map(r => r.value)
      .join() === "tail,funnel,quick,own" && p.ways()[0].checked,
  );
}
{
  const p = open({ tail: { known: false, here: false, step: "" } });
  ok("nothing is shown before the order is known", p.page.childElementCount === 0);
}
{
  const p = open({}, { phoneMode: "server", phoneHost: "phone.example.com", phoneSsh: "me@example.com" });
  p.button("Connect a phone").onclick();
  const s = starts(p)[0];
  ok(
    "a server chosen in an older version still works",
    s && s.mode === "server" && s.host === "phone.example.com" && s.ssh === "me@example.com" && s.port === 47821,
    s,
  );
}
{
  const p = open({ pass: false });
  ok(
    "without a password there is only the password form",
    !p.ways().length && !p.button("Connect a phone") && !!p.button("Save password"),
  );
}
{
  const p = open();
  p.ways()[1].onchange();
  ok(
    "choosing Tailscale asks its program once, and starts nothing",
    p.sent.filter(m => m.op === "look" && m.run).length === 1 && !starts(p).length,
  );
  p.tell({ tail: tail("looking") });
  ok("while it is asked there is no start button", !p.button("Connect a phone"));
  for (const step of [
    "missing",
    "notrunning",
    "signin",
    "approve",
    "off",
    "starting",
    "old",
    "noname",
    "taken",
    "unclear",
  ]) {
    p.tell({ tail: tail(step, step !== "missing") });
    ok(
      "Tailscale " + step + ": the reason, one way on, no start button",
      p.page.textContent.includes("why: " + step) &&
        !p.button("Connect a phone") &&
        !!p.button("Check again") &&
        p.page.all(k => / go$/.test(k.className)).length === 1,
    );
  }
  p.tell({ tail: tail("ready") });
  p.button("Connect a phone").onclick();
  ok("ready: the click starts the private way", starts(p).length === 1 && starts(p)[0].mode === "tail");
}
{
  const p = open({ helper: false });
  p.button("Connect a phone").onclick();
  ok(
    "the helper is downloaded only after a second click that names it",
    !starts(p).length && p.asked.length === 1 && /cloudflared/.test(p.asked[0][1]),
  );
  p.asked[0][2][1][2]();
  ok("that click starts with the download", starts(p).length === 1 && starts(p)[0].fetch === true);
}
{
  const p = open({ note: "" }, { phoneMode: "tunnel" });
  ok(
    "own tunnel without a token: how to get one, no start button",
    !!p.button("Save token") && !p.button("Connect a phone"),
  );
  p.tell({ token: true });
  ok(
    "with a token it can start; the token itself is never shown",
    !!p.button("Connect a phone") && !!p.button("Forget"),
  );
}
{
  const url = "https://login.tailscale.com/f/funnel?node=n1";
  const p = open({ on: true, mode: "funnel", left: 60, open: url, note: "One step is left", tail: tail("ready") });
  p.button("Open Tailscale").onclick();
  ok("the permission page opens only by a click", p.opened.length === 1 && p.opened[0] === url);
  p.tell({ host: "my-pc.tail1234.ts.net", note: "", open: "" });
  ok(
    "the box goes away when it is done",
    !p.button("Open Tailscale") && /my-pc\.tail1234\.ts\.net/.test(p.page.textContent),
  );
}
{
  const p = open();
  p.button("Connect a phone").onclick();
  p.tell({ on: true, mode: "quick", left: 60 });
  ok("no code before there is an address", !p.sent.some(m => m.op === "pair"));
  p.tell({ host: "a-b.trycloudflare.com" });
  p.tell({ left: 59 });
  ok("the code is asked for once, as soon as there is one", p.sent.filter(m => m.op === "pair").length === 1);
}
console.log(failed ? failed + " failed" : "all passed");
process.exit(failed ? 1 : 0);
