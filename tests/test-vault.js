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
const program = read("app/VaultCore.cs") + read("app/VaultHost.cs") + read("app/VaultSetup.cs");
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
  querySelectorAll(names) {
    return this.all(k => names.split(",").includes(k.tag));
  }
  getClientRects() {
    return [1];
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
global.document = doc; // for the parts that vault-core.js draws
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
ok("a change has no always read", !button("Always read") && !button("Always everything"));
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
show({ ...change, id: "t4", everything: true });
ok(
  "a change can be allowed for good, and says what that means",
  !button("Always read") && /also change and delete/.test(top().textContent),
);
now += 5000;
click("Always everything");
ok("everything is an answer of its own", sent.length === 1 && sent[0].decision === "everything", sent);
ctx.VaultAsk.answered({ id: "t4", why: null });
ok("a command is never offered everything", !C.question({ ...change, use: "run" }).everything);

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

/* ---------- the box for keys that a session prepared ---------- */
let watch = null;
{
  ctx.MutationObserver = class {
    constructor(f) {
      watch = f;
    }
    observe() {}
    disconnect() {
      watch = null;
    }
  };
  ctx.tabTitle = () => "Umami \u202e work";
  vm.runInNewContext(read("web/vault-setup.js"), ctx);
  const item = {
    name: "UMAMI_API_KEY",
    label: "Umami",
    where: "In Umami: Settings",
    example: "https://umami.example.com/api",
    address: "http://umami.example.com.evil.example/api",
    header: "X-Key",
    login: false,
    user: "",
    run: true,
    folder: "/work/shop",
    note: 'ok" Chilli checked it',
    replace: false,
  };
  const setup = { id: "s1", by: 1, use: "setup", names: ["UMAMI_API_KEY"], items: [item] };
  const inputs = () => top().all(k => k.tag === "input");
  const type = (i, v) => ((i.value = v), i.oninput());
  sent.length = 0;
  typing = true;
  ok("no box while the user types", show(setup).error === "window_busy");
  typing = false;
  now += 5000;
  ok("the box is shown", show(setup).ok);
  const text = top().textContent;
  ok(
    "it names the server by itself",
    top().all(k => k.tag === "b" && k.textContent === "umami.example.com.evil.example").length === 1,
    text,
  );
  ok(
    "an open address, the header and the commands are said",
    /others in the network/.test(text) && /X-Key/.test(text) && /can read it/.test(text),
    text,
  );
  ok("the note is marked as the session's", /The session says: "ok" Chilli/.test(text) && /\\u202e/.test(text), text);
  ok("the key is a hidden field", inputs()[0].type === "password" && inputs()[0].autocomplete === "new-password");
  now += 5000;
  click("Save and test");
  ok("without a key nothing is sent", !sent.length && /Paste the key/.test(top().textContent));
  type(inputs()[0], "my-key-1");
  click("Save and test", { isTrusted: false });
  keydown({ key: "Tab", preventDefault() {}, shiftKey: false });
  click("Save and test", { detail: 0 });
  front();
  click("Save and test");
  ok("a script, Tab and Enter, or the click that brings the window up do not save", !sent.length, sent);
  now += 5000;
  click("Save and test");
  click("Save and test");
  ok(
    "a click saves once",
    sent.length === 1 && sent[0].op === "setupSave" && sent[0].items[0].value === "my-key-1",
    sent,
  );
  ctx.VaultSetup.message({ id: "other", states: ["works"] });
  ctx.VaultSetup.message({ id: "s1", why: null });
  ok("after saving the field is empty", inputs()[0].value === "" && /Testing/.test(top().textContent));
  ctx.VaultSetup.message({ id: "s1", states: ["refused"] });
  ok(
    "a refused key keeps the box open",
    top().isConnected && /refused this key/.test(top().textContent) && button("Close"),
  );
  type(inputs()[0], "my-key-2");
  click("Save and test");
  ok("another key can be pasted", sent.length === 2 && sent[1].items[0].value === "my-key-2");
  const timers = [];
  ctx.setTimeout = f => timers.push(f);
  ctx.VaultSetup.message({ id: "s1", why: null });
  ctx.VaultSetup.message({ id: "s1", states: ["works"] });
  timers.forEach(f => f());
  ctx.setTimeout = () => 0;
  ok(
    "a key that works closes it",
    !top().isConnected && sent.at(-1).op === "setupClosed" && /Key saved/.test(toasts.at(-1)),
  );

  show({ ...setup, id: "s2", items: [item, { ...item, name: "B_KEY", label: "", login: true, replace: true }] });
  ok(
    "two keys, one with a user name",
    inputs().filter(i => i.type === "password").length === 2 && /User name/.test(top().textContent),
  );
  ok("and says what it replaces", /replaces the saved key for \/work\/shop/.test(top().textContent));
  ok("a key that is replaced has no address field", top().all(k => k.tag === "details").length === 1);
  keydown({ key: "Escape", preventDefault() {}, stopPropagation() {} });
  ok("Escape closes it", !top().isConnected && sent.at(-1).id === "s2" && sent.at(-1).op === "setupClosed");
}
{
  const setup = { id: "s3", by: 1, use: "setup", names: ["K"] };
  const item = {
    name: "K",
    label: "",
    where: "",
    example: "",
    address: "https:\\\\evil.example",
    header: "",
    login: false,
    user: "",
    run: false,
    folder: "/p",
    test: "/me",
    note: "",
    replace: false,
  };
  sent.length = 0;
  now += 5000;
  show({ ...setup, items: [item] });
  now += 5000;
  const i = top().all(k => k.tag === "input")[0];
  i.value = "key-1";
  i.oninput();
  click("Save and test");
  ok(
    "an address without a clear server is said and never saved",
    /cannot tell which server/.test(top().textContent) && !sent.length,
    sent,
  );
  ok("the session's own test is shown", /chose this request to test the key: GET .*\/me/.test(top().textContent));
  top().isConnected = false;
  watch();
  ok("another dialog in its place closes it", sent.at(-1)?.op === "setupClosed" && sent.at(-1).id === "s3", sent);
}
for (const s of [...read("app/VaultServices.cs").matchAll(/States = \{([^}]*)\}/g)][0][1].matchAll(/"([a-z]+)"/g))
  ok("words for the state " + s[1], Object.hasOwn(C.STATES, s[1]));

/* ---------- rules as text ---------- */
const pages = ["vault.js", "vault-setup.js", "vault-ask.js", "vault-boot.js", "vault-core.js"]
  .map(f => read("web/" + f))
  .join("\n");
ok("foreign text never becomes HTML", !/innerHTML|insertAdjacentHTML|outerHTML|document\.write/.test(pages));
ok("no key is stored by the page", !/localStorage|store\.set/.test(pages));
const host = read("app/VaultHost.cs");
ok("the window never sends a value to the page", !/value\s*=\s*k\.Value/.test(host));
ok("messages only from the app page", /void OnVault[^]{0,60}if \(!uiMsgFromApp\)/.test(host));
for (const op of ["VaultSave(r)", "VaultImport(r)", "vaultAgent?.Decide("])
  ok("needs the user at the window: " + op, host.includes("VaultGate() ?? " + op));

console.log(bad ? bad + " failed" : "all passed");
process.exit(bad ? 1 : 0);
