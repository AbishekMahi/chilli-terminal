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
    Object.assign(this, { tag: t, scrollTop: 0, kids: [], attrs: {}, _t: "", isConnected: true });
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
  // a box of 100 high in which a long text needs 500
  get clientHeight() {
    return 100;
  }
  get scrollHeight() {
    return this.textContent.length > 1000 ? 500 : 100;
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
let front = null;
const ctx = {
  addEventListener: (n, f) => (front = f),
  removeEventListener: () => (front = null),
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

sent.length = 0;
show({ ...change, id: "t3", body: "x".repeat(5000) });
now += 5000;
ok("a long text locks the button until it was read", button("Send it").disabled && !button("Don't allow").disabled);
{
  const pre = top().all(k => k.tabIndex === 0)[0];
  pre.scrollTop = 200;
  pre.onscroll();
  ok("the middle is not the end", button("Send it").disabled);
  pre.scrollTop = 400;
  pre.onscroll();
  ok("read to its end, it can be allowed", !button("Send it").disabled);
  front();
  click("Send it");
  ok("the click that brings the window to the front does not count", sent.length === 0);
  now += 5000;
  click("Send it");
  ok("the next one does", sent.length === 1);
  ctx.VaultAsk.answered({ id: "t3", why: null });
}

ok(
  "hidden characters outside the first plane are written out",
  C.plain("a\u{e0041}b\u034f\ufff9\u00a0c") === "a\\ue0041b\\u034f\\ufff9\\u00a0c",
);
ok("line breaks and emoji stay", C.plain("a\nb \u{1f336}") === "a\nb \u{1f336}");
{
  const rows = C.question({
    use: "run",
    names: ["K"],
    folder: "/p",
    command: ["npm", "test"],
    file: "/x/npm",
    in: "/p/web",
  }).rows;
  ok(
    "the question names the program file and the folder",
    rows.some(r => r[1] === "/x/npm") && rows.some(r => r[1] === "/p/web"),
  );
}

/* ---------- a key that a session prepares ---------- */
{
  const prepared = [];
  ctx.vaultPrepare = a => prepared.push(a);
  const setup = {
    id: "s1",
    by: 1,
    use: "setup",
    names: ["UMAMI_API_KEY"],
    service: "other",
    folder: "/work/shop",
    address: "http://umami.example.com/api",
    header: "",
    run: false,
    note: "Settings > API keys",
    seconds: 100,
  };
  sent.length = 0;
  ok("a setup is shown", show(setup).ok);
  const text = top().textContent;
  ok("with the address and the note", /umami\.example\.com\/api/.test(text) && /Settings > API keys/.test(text), text);
  ok("an open address is said", /others in the network/.test(text));
  ok("it has no Always", !button("Always for this project"));
  click("Open settings");
  ok("a click in the first moment opens nothing", !prepared.length);
  now += 5000;
  click("Open settings", { isTrusted: false });
  ok("a click of a script opens nothing", !prepared.length);
  click("Open settings");
  ok("the user's click opens the form", prepared.length === 1 && prepared[0] === setup && !top().isConnected);
  show({ ...setup, id: "s2" });
  now += 5000;
  click("Not now");
  ok("Not now opens nothing", prepared.length === 1 && !top().isConnected);
  ok("only the no is told", sent.length === 1 && sent[0].op === "notNow" && sent[0].id === "s2", sent);
  ok(
    "the server is shown by itself",
    C.question({ ...setup, address: "https://umami.example.com.gateway.evil.example/api" }).rows[1][1] ===
      "umami.example.com.gateway.evil.example" &&
      C.serverOf("umami") === "" &&
      C.serverOf("https://") === "",
  );
}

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
