// A session suggests a launcher or a watcher: the page part (web/suggest.js) with a tiny fake page, and rules checked as text.
//   node tests/test-suggest.js
"use strict";
const vm = require("vm");
const { raw } = require("./source.js");
const { parseLauncherOptions } = require("../web/launcher-opts.js");
const Brief = require("../web/watcher-brief.js");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n, x === undefined ? "" : JSON.stringify(x));
};

let now = 1000,
  dialog = null,
  focused = null,
  open = "",
  typing = false,
  enabled = true,
  problem = "",
  formBusy = false;
const listeners = [],
  added = [],
  toasts = [],
  forms = [];
class El {
  constructor(t) {
    this.tag = t;
    this.kids = [];
    this.attrs = {};
    this._t = "";
    this.className = "";
  }
  set textContent(v) {
    this._t = String(v);
    this.kids = [];
  }
  get textContent() {
    return this._t + this.kids.map(k => k.textContent).join("\n");
  }
  set innerHTML(v) {
    throw new Error("innerHTML is not allowed here: " + v);
  }
  append(...a) {
    this.kids.push(...a);
  }
  setAttribute(k, v) {
    this.attrs[k] = v;
  }
  all(f) {
    return this.kids.flatMap(k => [...(f(k) ? [k] : []), ...k.all(f)]);
  }
  focus() {
    focused = this;
  }
  get isConnected() {
    return dialog === this;
  }
  remove() {
    if (dialog === this) dialog = null;
  }
}
const ctx = {
  document: {
    createElement: t => new El(t),
    head: { appendChild: () => {} },
    body: { appendChild: e => (dialog = e) },
    querySelectorAll: () => [],
    addEventListener: (t, f) => listeners.push(f),
    removeEventListener: (t, f) => listeners.splice(listeners.indexOf(f), 1),
    get activeElement() {
      return focused;
    },
  },
  performance: { now: () => now },
  setTimeout: f => f(),
  $: () => (formBusy ? {} : null),
  inDialog: () => !!dialog,
  byId: { 3: { name: "<b>api" } },
  tabTitle: t => t.name,
  parseLauncherOptions,
  validateClaudePrompt: p => (/\u0007/.test(p) ? "bad prompt" : ""),
  termFocus: () => {},
  toast: t => toasts.push(t),
  loadScript: async () => (ctx.WatcherBrief = Brief),
};
ctx.window = ctx;
ctx.addLauncher = l => added.push(l);
ctx.launcherProblem = () => problem;
ctx.watcherSuggestForm = async pre => forms.push(pre);
vm.createContext(ctx);
vm.runInContext(raw("web/suggest.js"), ctx);

const page = { enabled: () => enabled, busy: () => open, typing: () => typing };
const request = more => ({
  by: 3,
  deadline: Date.now() + 5000,
  name: "<img src=x onerror=alert(1)>",
  kind: "claude",
  folder: "/work/x",
  cmd: "--model opus",
  prompt: "first line\nsecond line",
  group: "g",
  folderMissing: false,
  ...more,
});
const show = (a, op) => ctx.Suggest.show(op || "suggest-launcher", a, page);
const button = text => dialog.all(k => k.tag === "button" && k.textContent === text)[0];
const click = (text, trusted = true) => button(text).onclick({ isTrusted: trusted });
const press = key => [...listeners].forEach(f => f({ key, preventDefault() {}, stopPropagation() {} }));

(async () => {
  let r = await show(request());
  ok("the launcher is shown", r.ok && r.data.shown && !!dialog, r);
  const text = dialog.textContent;
  for (const part of [
    'Session 3, named "<b>api", suggests it',
    "<img src=x onerror=alert(1)>",
    "Claude session",
    "/work/x",
    "--model opus",
    "first line\nsecond line",
    "not started",
  ])
    ok("shown in full, as text: " + part.slice(0, 40), text.includes(part), text);
  ok("no button has the keyboard", focused && focused.tag === "div", focused && focused.tag);
  ok("nothing added by showing it", added.length === 0);
  press("Enter");
  ok("Enter does nothing", added.length === 0 && !!dialog);

  r = await show(request());
  ok("only one at a time", !r.ok && r.error === "window_busy", r);

  click("Add launcher");
  ok("a click in the first half second does not count", added.length === 0 && !!dialog);
  now += 600;
  click("Add launcher", false);
  ok("a click made by a script does not count", added.length === 0 && !!dialog);
  click("Add launcher");
  ok("the user's click adds it", added.length === 1 && !dialog, added);
  const l = added[0];
  ok(
    "the launcher object, without a seal",
    Object.keys(l).join() === "id,name,folder,kind,cmd,prompt,group,account" && l.account === "",
    l,
  );
  ok("the listener is gone", listeners.length === 0, listeners.length);

  await show(request());
  press("Tab");
  ok("Tab does nothing in the first half second", focused.tag === "div");
  now += 600;
  press("l");
  press("Tab");
  ok("nor right after typing", focused.tag === "div");
  now += 600;
  press("Tab");
  ok("Tab reaches Not now first", focused.textContent === "Not now");
  press("Tab");
  press("s");
  click("Add launcher");
  ok("typing restarts the guard", added.length === 1 && !!dialog && focused.tag === "div", added);
  now += 600;
  press("Tab");
  press("Tab");
  button("Add launcher").onclick({ isTrusted: true, detail: 0 });
  ok("Tab, Tab, Enter in one go adds nothing", added.length === 1 && !!dialog);
  now += 1600;
  button("Add launcher").onclick({ isTrusted: true, detail: 0 });
  ok("after a pause the keyboard can add it", added.length === 2 && !dialog);
  added.pop();
  await show(request());
  press("Escape");
  ok("Escape is Not now", !dialog && added.length === 1 && listeners.length === 0);
  await show(request());
  now += 600;
  click("Not now");
  ok("Not now adds nothing", !dialog && added.length === 1);

  await show(request());
  now += 600;
  problem = "A launcher with this name exists.";
  click("Add launcher");
  ok("checked again at the click", added.length === 1 && /not added/.test(toasts.at(-1)), toasts);
  r = await show(request());
  ok("a launcher problem is told, nothing shown", !r.ok && r.message === problem && !dialog, r);
  problem = "";

  const nothing = async (name, set, reset, error, more, op) => {
    set();
    const res = await show(request(more), op);
    ok(name, !res.ok && res.error === error && !dialog && forms.length === 0, res);
    reset();
  };
  const none = () => {};
  for (const op of ["suggest-launcher", "suggest-watcher"]) {
    await nothing(
      op + ": refused while Settings is open",
      () => (open = "Settings is open"),
      () => (open = ""),
      "window_busy",
      {},
      op,
    );
    await nothing(
      op + ": refused while the watcher window is open",
      () => (formBusy = true),
      () => (formBusy = false),
      "window_busy",
      {},
      op,
    );
    await nothing(
      op + ": refused while the user types",
      () => (typing = true),
      () => (typing = false),
      "window_busy",
      {},
      op,
    );
    await nothing(
      op + ": refused when the switch is off",
      () => (enabled = false),
      () => (enabled = true),
      "disabled",
      {},
      op,
    );
    await nothing(op + ": too late", none, none, "window_busy", { deadline: Date.now() - 1 }, op);
  }
  await nothing("skipping permissions is refused", none, none, "bad_request", {
    cmd: "--dangerously-skip-permissions",
  });
  await nothing("an option outside the list is refused", none, none, "bad_request", { cmd: "--settings x.json" });
  const add = ctx.addLauncher;
  await nothing(
    "a window without addLauncher says so",
    () => delete ctx.addLauncher,
    () => (ctx.addLauncher = add),
    "bad_request",
  );

  r = await show(
    { by: 3, name: "n", texts: { goal: "g" }, folders: ["/a"], tasks: "t", template: 2 },
    "suggest-watcher",
  );
  ok("the watcher form opens with the texts", r.ok && forms.length === 1, r);
  ok("and with nothing else", Object.keys(forms[0]).sort().join() === "by,folders,name,tasks,template,texts", forms[0]);

  // the window's checks name the same fields and templates as the form
  const cs = raw("app/UiSuggestCore.cs");
  const keys = /BriefKeys = \{([^}]*)\}/.exec(cs)[1].match(/\w+/g);
  ok("the same brief fields", keys.join() === Brief.FIELDS.map(f => f[0]).join(), keys);
  ok("the same number of templates", +/Templates = (\d+)/.exec(cs)[1] === Brief.TEMPLATES.length);
  // what a suggestion may fill in the form; levels, scope, hours and the never-allowed list stay at their defaults
  const ui = raw("web/watcher-ui.js");
  const prefill = ui.slice(
    ui.indexOf("      if (pre) {\n        // a template"),
    ui.indexOf("// the user's click for git"),
  );
  ok("the form has a prefill", prefill.length > 100);
  ok(
    "the prefill sets only texts and folders",
    !/\b(au|ss|gs|hr|mo|qf|ac|dc|wk|sh|hard|picks)\b/.test(prefill),
    prefill,
  );

  console.log(pass + " passed, " + fail + " failed");
  process.exit(fail ? 1 : 0);
})();
