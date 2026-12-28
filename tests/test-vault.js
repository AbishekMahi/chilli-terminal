// Project API keys, page side: texts (web/vault-core.js), the question (web/vault-ask.js) with a tiny fake page, and rules
// checked as text.   node tests/test-vault.js
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm");
const read = f => fs.readFileSync(path.join(__dirname, "..", f), "utf8");
const C = require("../web/vault-core.js");
let bad = 0;
const ok = (name, pass, got) => {
  if (!pass) bad++;
  console.log((pass ? "ok   " : "FAIL ") + name + (pass ? "" : "  " + JSON.stringify(got)));
};

/* ---------- texts ---------- */
const program = read("app/VaultCore.cs") + read("app/VaultHost.cs");
const codes = new Set([...program.matchAll(/(?:return |: |\?\? )"([a-z]+)"(?=[;)])/g)].map(m => m[1]));
for (const no of ["other", "coolify", "posthog"]) codes.delete(no);
for (const c of codes) ok("a sentence for " + c, Object.hasOwn(C.PROBLEMS, c), c);
ok("the codes were found", codes.size >= 10, [...codes]);
ok("a sentence of the window stays", C.problemText("Click the button yourself.") === "Click the button yourself.");
ok("a strange code is no text of an object", C.problemText("constructor") === "constructor");
ok(
  "http is said, but not inside this computer",
  C.openAddress("http://10.0.0.5:8000/x") &&
    C.openAddress("http://localhost.evil.example/") &&
    !C.openAddress("http://localhost:8000/x") &&
    !C.openAddress("https://x.example"),
);

/* ---------- what the question shows ---------- */
const change = {
  id: "t1",
  by: 1,
  use: "change",
  names: ["COOLIFY_TOKEN"],
  folder: "/work/shop",
  method: "DELETE",
  address: "https://c.example/api/v1/x",
  body: '{"a":"\u202etxt"}',
  always: false,
  seconds: 100,
};
const q = C.question(change),
  all = JSON.stringify(q);
ok(
  "a change shows method, address and body",
  /DELETE https:\/\/c\.example\/api\/v1\/x/.test(all) && /\\\\u202etxt/.test(all),
  all,
);
ok("an unknown use counts as a change", /can change something/.test(C.question({ ...change, use: "x" }).title));
ok("reading says so", /read/.test(C.question({ ...change, use: "read" }).title));
ok(
  "a command shows where its arguments end",
  C.commandText(["npm", "a b", 'c"d', "x\u200by"]) === 'npm "a b" "c\\"d" "x\\u200by"',
  C.commandText(["npm", "a b", 'c"d', "x\u200by"]),
);

/* ---------- the question on the page ---------- */
class El {
  constructor(t) {
    Object.assign(this, { tag: t, kids: [], attrs: {}, _t: "", isConnected: true });
  }
  set textContent(v) {
    this._t = String(v);
    this.kids = [];
  }
  get textContent() {
    return this._t + this.kids.map(k => k.textContent).join(" ");
  }
  append(...a) {
    this.kids.push(...a);
  }
  appendChild(a) {
    this.kids.push(a);
  }
  setAttribute(k, v) {
    this.attrs[k] = v;
  }
  focus() {
    doc.activeElement = this;
  }
  remove() {
    this.isConnected = false;
  }
  all(f) {
    return this.kids.flatMap(k => [...(f(k) ? [k] : []), ...k.all(f)]);
  }
}
let now = 1000,
  keydown = null,
  dialog = false,
  typing = false,
  busy = "";
const sent = [],
  toasts = [];
const doc = {
  createElement: t => new El(t),
  head: new El("head"),
  body: new El("body"),
  activeElement: null,
  querySelectorAll: () => [],
  hasFocus: () => true,
  addEventListener: (n, f) => (keydown = f),
  removeEventListener: () => (keydown = null),
};
const ctx = {
  document: doc,
  performance: { now: () => now },
  Date,
  J: o => sent.push(o),
  $: () => null,
  inDialog: () => dialog,
  byId: { 1: { id: 1 } },
  tabTitle: () => "<b>x</b> says yes",
  termFocus: () => {},
  toast: t => toasts.push(t),
  setTimeout: () => 0,
  clearTimeout: () => {},
  VaultCore: C,
};
ctx.window = ctx;
vm.runInNewContext(read("web/vault-ask.js"), ctx);
const page = { busy: () => busy, typing: () => typing };
const show = a => ctx.VaultAsk.show(a, page);
const top = () => doc.body.kids[doc.body.kids.length - 1];
const button = text => top().all(k => k.tag === "button" && k.textContent === text)[0];
const click = (text, e = {}) => button(text).onclick({ isTrusted: true, detail: 1, ...e });

dialog = true;
ok("not over another dialog", show(change).error === "window_busy");
dialog = false;
typing = true;
ok("not while the user types", show(change).error === "window_busy");
typing = false;
busy = "Settings is open";
ok("not over the settings", show(change).error === "window_busy");
busy = "";
ok("not when it comes too late", show({ ...change, deadline: 1 }).error === "window_busy");

ok("it is shown", show(change).ok);
ok("a change has no always", !button("Always for this project"));
click("Send it");
ok("a click in the first moment does not count", sent.length === 0);
now += 5000;
click("Send it", { isTrusted: false });
ok("a click of a script does not count", sent.length === 0);
keydown({ key: "x" });
click("Send it");
ok("typing starts the wait again", sent.length === 0);
now += 5000;
keydown({ key: "Tab", preventDefault() {} });
now += 100;
click("Send it", { detail: 0 });
ok("Tab and Enter meant for a shell do not count", sent.length === 0);
now += 5000;
click("Send it");
click("Send it");
ok(
  "the user's click is sent once",
  sent.length === 1 && sent[0].op === "answer" && sent[0].decision === "once" && sent[0].id === "t1",
  sent,
);
ctx.VaultAsk.answered({ id: "t1", why: "Click the button yourself, with the Chilli window in front." });
ok("a refused click keeps the question", top().isConnected && /yourself/.test(top().textContent));
ctx.VaultAsk.answered({ id: "other" });
ok("the answer to another question changes nothing", top().isConnected);
ctx.VaultAsk.answered({ id: "t1", why: null });
ok("then it closes", !top().isConnected);

sent.length = 0;
show({ ...change, id: "t2", use: "read", always: true });
now += 5000;
keydown({ key: "Escape", preventDefault() {}, stopPropagation() {} });
ok("Escape is a no", sent.length === 1 && sent[0].decision === "no", sent);

/* ---------- rules as text ---------- */
const pages = ["vault.js", "vault-ask.js", "vault-boot.js", "vault-core.js"].map(f => read("web/" + f)).join("\n");
ok("foreign text never becomes HTML", !/innerHTML|insertAdjacentHTML|outerHTML|document\.write/.test(pages));
ok("no key is stored by the page", !/localStorage|store\.set/.test(pages));
const host = read("app/VaultHost.cs");
ok("the window never sends a value to the page", !/value\s*=\s*k\.Value/.test(host));
ok("messages only from the app page", /void OnVault[^]{0,60}if \(!uiMsgFromApp\)/.test(host));
for (const op of ["VaultSave(r)", "VaultImport(r)", "vaultAgent?.Decide("])
  ok("needs the user at the window: " + op, host.includes("VaultGate() ?? " + op));

console.log(bad ? bad + " failed" : "all passed");
process.exit(bad ? 1 : 0);
