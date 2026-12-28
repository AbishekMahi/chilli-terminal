// Window control for agents: web/uiagent-model.js (state, tree, actions) and what web/ui-agent.js tells the window about
// sessions that ask, with fixture data and stand-in page functions.
"use strict";
const vm = require("vm");
const source = require("./source.js");
const M = require("../web/uiagent-model.js");
let pass = 0,
  fail = 0;
const ok = (name, c, x) => {
  if (c) pass++;
  else {
    fail++;
    console.log("FAIL " + name + (x !== undefined ? "  " + JSON.stringify(x) : ""));
  }
};
const eq = (a, b) => JSON.stringify(a) === JSON.stringify(b);

// Tree fold
ok("leaf", eq(M.treeOut({ id: 3 }), { type: "pane", session: 3 }));
ok(
  "two panes right",
  eq(M.treeOut({ d: "h", c: [{ id: 1 }, { id: 2 }], r: [0.3, 0.7] }), {
    type: "split",
    dir: "right",
    share: 0.3,
    a: { type: "pane", session: 1 },
    b: { type: "pane", session: 2 },
  }),
);
const three = M.treeOut({ d: "v", c: [{ id: 1 }, { id: 2 }, { id: 3 }], r: [0.5, 0.25, 0.25] });
ok(
  "three panes fold into nested binary splits (shares renormalised)",
  three.dir === "down" &&
    three.share === 0.5 &&
    three.b.type === "split" &&
    three.b.share === 0.5 &&
    three.b.b.session === 3,
  three,
);
const mixed = M.treeOut({
  d: "h",
  c: [{ id: 1 }, { d: "v", c: [{ id: 2 }, { id: 3 }], r: [0.5, 0.5] }],
  r: [0.5, 0.5],
});
ok("mixed tree", mixed.dir === "right" && mixed.b.dir === "down" && mixed.b.a.session === 2);
ok("null tree", M.treeOut(null) === null);

// State builder
const snap = {
  activeId: 2,
  tabs: [
    {
      id: 1,
      name: "api\u202e server",
      custom: true,
      kind: "shell",
      cwd: "C:\\work\\api",
      ended: false,
      busy: true,
      asking: false,
      group: "Backend",
      viewKey: 1,
    },
    {
      id: 2,
      name: "Claude Code",
      custom: false,
      kind: "claude",
      cwd: "\\\\host\\share",
      ended: false,
      busy: false,
      asking: true,
      group: "Backend",
      viewKey: 1,
    },
    {
      id: 3,
      name: "x".repeat(400),
      custom: false,
      kind: "weird",
      cwd: "relative\\dir",
      ended: true,
      busy: false,
      asking: false,
      group: "",
      viewKey: undefined,
    },
  ],
  views: [{ key: 1, tree: { d: "h", c: [{ id: 1 }, { id: 2 }], r: [0.5, 0.5] }, zoom: false, focus: 2 }],
  collapsed: { Backend: true },
  window: { theme: "warm", renderer: "dom", tabStripPosition: "top" },
  panels: {
    explorer: { open: true, root: "C:\\work" },
    viewer: { open: true, path: "C:\\work\\a.md", tabs: ["chat:view", "C:\\work\\a.md", "\\\\h\\s\\b.txt"] },
    activity: { open: false },
    preview: { open: false },
    help: { open: false },
  },
};
const st = M.buildState(snap);
ok(
  "state: 3 tabs in order",
  eq(
    st.tabs.map(t => t.id),
    [1, 2, 3],
  ),
);
ok("state: active tab", st.activeTab === 2);
ok("state: a name the user typed is shown, cleaned (bidi)", st.tabs[0].name === "api server");
ok(
  "state: a program-set title is not shown (kind + folder name only)",
  st.tabs[1].name === "Claude" && st.tabs[2].name === "Shell" && !JSON.stringify(st).includes("xxxx"),
);
ok(
  "state: user name capped",
  M.buildState({ tabs: [{ id: 1, name: "y".repeat(400), custom: true, kind: "shell", cwd: "C:\\a\\proj" }] }).tabs[0]
    .name.length === 120,
);
ok(
  "state: default name = kind + folder leaf",
  M.buildState({ tabs: [{ id: 1, name: "secret title", custom: false, kind: "claude", cwd: "C:\\a\\proj" }] }).tabs[0]
    .name === "Claude - proj",
);
ok(
  "state: a group named __proto__ / constructor is just a name",
  (() => {
    const c = Object.create(null);
    const s2 = M.buildState({
      tabs: [
        { id: 1, group: "constructor" },
        { id: 2, group: "__proto__" },
      ],
      collapsed: c,
    });
    return s2.groups.length === 2 && s2.groups.every(g => g.collapsed === false);
  })(),
);
ok(
  "state: cwd only plain local drive paths",
  st.tabs[0].cwd === "C:\\work\\api" && st.tabs[1].cwd === "" && st.tabs[2].cwd === "",
);
ok("state: kind normalised", st.tabs[2].kind === "shell" && st.tabs[1].kind === "claude");
ok(
  "state: alive / busy / asking / pinned",
  !st.tabs[2].alive && st.tabs[0].busy && st.tabs[1].asking && st.tabs[0].pinned === false,
);
ok(
  "state: split membership",
  st.tabs[0].inSplit && st.tabs[0].viewId === 1 && !st.tabs[2].inSplit && st.tabs[2].viewId === null,
);
ok(
  "state: one group with members and collapsed",
  eq(st.groups, [{ name: "Backend", collapsed: true, tabIds: [1, 2] }]),
);
ok(
  "state: one view with focus and tree",
  st.views.length === 1 &&
    st.views[0].focusedSession === 2 &&
    st.views[0].zoomed === null &&
    st.views[0].tree.dir === "right",
);
ok("state: window", eq(st.window, { theme: "warm", renderer: "dom", tabStripPosition: "top" }));
ok(
  "state: viewer tabs (files kind, file path, network path hidden)",
  st.panels.viewer.active === 1 &&
    st.panels.viewer.tabs[0].kind === "files" &&
    st.panels.viewer.tabs[1].path === "C:\\work\\a.md" &&
    st.panels.viewer.tabs[1].name === "a.md" &&
    st.panels.viewer.tabs[2].path === undefined,
);
ok("state: explorer root guarded", st.panels.explorer.open && st.panels.explorer.root === "C:\\work");
ok(
  "state: never terminal text keys",
  !JSON.stringify(st).includes("buffer") && !JSON.stringify(st).includes("scrollback"),
);
ok(
  "state: zoomed view reports the focused pane",
  M.buildState({
    tabs: [
      { id: 1, viewKey: 1 },
      { id: 2, viewKey: 1 },
    ],
    views: [{ key: 1, tree: { d: "v", c: [{ id: 1 }, { id: 2 }], r: [0.5, 0.5] }, zoom: true, focus: 2 }],
  }).views[0].zoomed === 2,
);

// Action executor with fake page functions
function page(opts) {
  opts = opts || {};
  const log = [];
  const T = [1, 2, 3].map(id => ({
    id,
    kind: id === 2 ? "claude" : "shell",
    ended: id === 3,
    view: null,
    cwd: "C:\\w",
  }));
  const groups = { Backend: [1] };
  const ctx = {
    tab: id => T.find(t => t.id === id) || null,
    tabs: () => T,
    busy: () => opts.busy || "",
    activate: t => log.push("activate " + t.id),
    focusable: t => (opts.typing ? "you are typing" : t.asking ? "asking" : ""),
    split: async (t, side, kind, cwd) => {
      log.push("split " + t.id + " " + side + " " + kind + " " + cwd);
      if (opts.full) return { error: "A view holds at most 9 panes" };
      const n = { id: 9, kind };
      T.push(n);
      return n;
    },
    move: async (t, tg, edge) => {
      log.push("move " + t.id + " " + tg.id + " " + edge);
    },
    moveIndex: (t, i) => {
      log.push("index " + t.id + " " + i);
      T.splice(T.indexOf(t), 1);
      T.splice(i, 0, t);
    },
    setGroup: (t, g) => log.push("group " + t.id + " " + JSON.stringify(g)),
    renameGroup: (o, n) => {
      log.push("rg " + o + " " + n);
      return true;
    },
    groupNames: () => Object.keys(groups),
    wouldAskClose: t => !t.ended && !opts.noConfirm,
    closeTab: t => {
      log.push("close " + t.id);
      T.splice(T.indexOf(t), 1);
    },
    rename: (t, n) => log.push("rename " + t.id + " " + n),
    openFile: (p, l, m, d) => log.push("open " + [p, l, m, d].join(" ")),
    panel: async (n, o) => {
      log.push("panel " + n + " " + o);
      return n === "viewer" && !o && opts.dirty ? { error: "unsaved" } : undefined;
    },
    viewOf: t => 1,
    snapshot: () => snap,
  };
  return { ctx, log, T };
}
(async () => {
  let p = page();
  let r = await M.exec("focus", { session: 2 }, p.ctx);
  ok("focus activates through the UI function", r.ok && p.log[0] === "activate 2");
  r = await M.exec("focus", { session: 77 }, p.ctx);
  ok("focus unknown session", !r.ok && r.error === "no_such_session");
  {
    const q = page();
    q.T[0].asking = true;
    const x = await M.exec("focus", { session: 1 }, q.ctx);
    ok("focus onto an asking session is refused, keyboard not moved", !x.ok && x.error === "refused" && !q.log.length);
  }
  {
    const q = page({ typing: true });
    const x = await M.exec("focus", { session: 2 }, q.ctx);
    ok("focus while the user types is refused", !x.ok && x.error === "refused" && !q.log.length);
  }
  {
    const q = page();
    delete q.ctx.focusable;
    const x = await M.exec("focus", { session: 2 }, q.ctx);
    ok("no focus check available -> refused (fail closed)", !x.ok && x.error === "refused" && !q.log.length);
  }
  r = await M.exec("split", { session: 1, side: "down", kind: "claude", cwd: "C:\\w" }, p.ctx);
  ok(
    "split returns the new session and view",
    r.ok && r.data.newSession === 9 && r.data.view === 1 && p.log.includes("split 1 down claude C:\\w"),
  );
  r = await M.exec(
    "split",
    { session: 1, side: "down", kind: "claude", cwd: "C:\\w\\sub\\deep", deadline: Date.now() + 3000 },
    p.ctx,
  );
  ok("split before its deadline runs (the folder rule is the window's, in C#)", r.ok);
  {
    const q = page();
    r = await M.exec("split", { session: 1, side: "down", kind: "claude", deadline: Date.now() - 1 }, q.ctx);
    ok(
      "split that arrives after its deadline is not run (the pipe already said window_busy)",
      r.error === "window_busy" && !q.log.some(x => x.startsWith("split")),
    );
  }
  {
    const q = page();
    q.ctx.enabled = () => false;
    r = await M.exec("focus", { session: 1 }, q.ctx);
    ok(
      "the switch turned off while a request was in flight = disabled, nothing done",
      r.error === "disabled" && q.log.length === 0,
    );
  }
  r = await M.exec("split", { session: 3, side: "right", kind: "shell" }, p.ctx);
  ok("split of an ended session refused", r.error === "refused");
  p = page({ full: true });
  r = await M.exec("split", { session: 1, side: "right", kind: "shell" }, p.ctx);
  ok("split refused by the UI guard keeps its reason", r.error === "refused" && /9 panes/.test(r.message));
  p = page();
  r = await M.exec("move", { session: 1, target: 2, edge: "bottom" }, p.ctx);
  ok("move edge bottom = panetree down", r.ok && p.log.includes("move 1 2 down"));
  r = await M.exec("move", { session: 1, target: 1, edge: "left" }, p.ctx);
  ok("move onto itself", r.error === "bad_request");
  r = await M.exec("move", { session: 1, target: 50, edge: "left" }, p.ctx);
  ok("move onto an unknown target", r.error === "no_such_session");
  r = await M.exec("move", { session: 1, index: 2 }, p.ctx);
  ok("move index", r.ok && r.data.index === 2);
  r = await M.exec("move", { session: 1, group: "Backend" }, p.ctx);
  ok("move to group", r.ok && p.log.includes('group 1 "Backend"'));
  r = await M.exec("group", { session: 2, group: null }, p.ctx);
  ok("group null removes", r.ok && p.log.includes('group 2 ""'));
  r = await M.exec("rename-group", { group: "Nope", name: "X" }, p.ctx);
  ok("rename-group unknown", r.error === "no_such_group");
  r = await M.exec("rename-group", { group: "Backend", name: "Backend" }, p.ctx);
  ok("rename-group onto an existing name", r.error === "refused");
  r = await M.exec("rename-group", { group: "Backend", name: "Server" }, p.ctx);
  ok("rename-group", r.ok && p.log.includes("rg Backend Server"));
  r = await M.exec("rename", { session: 2, name: "Docs" }, p.ctx);
  ok("rename", r.ok && r.data.custom && p.log.includes("rename 2 Docs"));
  r = await M.exec("close-pane", { session: 1 }, p.ctx);
  ok(
    "close-pane of a running session refused (would ask)",
    r.error === "refused" && !p.log.some(x => x.startsWith("close")),
  );
  r = await M.exec("close-pane", { session: 3 }, p.ctx);
  ok("close-pane of an ended session closes", r.ok && p.log.includes("close 3"));
  p = page({ noConfirm: true });
  r = await M.exec("close-pane", { session: 1 }, p.ctx);
  ok("close-pane with 'don't ask again' set closes", r.ok);
  p = page({ noConfirm: true });
  p.T.splice(1);
  r = await M.exec("close-pane", { session: 1 }, p.ctx);
  ok("close-pane of the last session refused", r.error === "refused" && /last session/.test(r.message));
  p = page();
  r = await M.exec("open-file", { path: "C:\\w\\a.md", line: 4, mode: "editor" }, p.ctx);
  ok("open-file", r.ok && p.log.includes("open C:\\w\\a.md 4 editor false"));
  r = await M.exec("open-file", { path: "C:\\w", dir: true }, p.ctx);
  ok("open-file folder", r.ok && r.data.opened === "folder");
  r = await M.exec("panel", { name: "explorer", open: true }, p.ctx);
  ok("panel", r.ok && p.log.includes("panel explorer true"));
  p = page({ dirty: true });
  r = await M.exec("panel", { name: "viewer", open: false }, p.ctx);
  ok("panel viewer off with unsaved edits refused", r.error === "refused");
  p = page({ busy: "a confirmation dialog is open" });
  for (const op of M.CONTROL) {
    r = await M.exec(
      op,
      { session: 1, side: "right", kind: "shell", name: "x", group: "g", path: "C:\\x", open: true, index: 0 },
      p.ctx,
    );
    ok("busy window: " + op + " = window_busy", r.error === "window_busy");
  }
  ok("busy window: nothing was done", p.log.length === 0, p.log);
  r = await M.exec("state", {}, p.ctx);
  ok("state still answers while a dialog is open", r.ok && r.data.tabs.length === 3);
  r = await M.exec("sessions", {}, p.ctx);
  ok("sessions lists ids", eq(r.data.ids, [1, 2, 3]));
  r = await M.exec("type", {}, p.ctx);
  ok("no typing op", r.error === "bad_request");

  // Fence facts (web/ui-agent.js in a sandbox)
  const appSrc = source.coreRaw();
  const sent = [];
  const mkEl = () => {
    const e = {
      style: {},
      classList: { toggle() {}, add() {}, remove() {}, contains: () => false },
      append() {},
      appendChild() {},
      setAttribute() {},
      removeAttribute() {},
      parentNode: null,
    };
    return e;
  };
  const sb = {
    console,
    performance,
    J: o => sent.push(o),
    setTimeout: (fn, ms, ...args) => fn(...args), // every piece is scanned at once here; the limit has its own test (test-fence-scan.js)
    clearTimeout() {},
    tabs: [],
    byId: {},
    settingsPages: {},
    CFG: {},
    store: { get: (k, d) => d },
    document: {
      createElement: mkEl,
      head: { appendChild() {} },
      querySelector: () => null,
      listeners: {},
      addEventListener(type, fn) {
        (this.listeners[type] = this.listeners[type] || []).push(fn);
      },
      activeElement: null,
    },
    $: () => null,
    checkAttention(t) {
      /* app.js: asking = the pattern on the bottom 24 lines */ t.asking = t.lines
        .slice(-24)
        .some(l => sb.ATTN_RE.test(l));
    },
    scanAttention(t) {},
    newTab(kind, o) {
      const t = { id: o.id || sb.nextId++, kind, replay: !!o.restore, lines: [], term: null };
      t.term = fakeTerm(t);
      sb.tabs.push(t);
      sb.byId[t.id] = t;
      return t;
    },
    closeTab(t) {
      sb.tabs.splice(sb.tabs.indexOf(t), 1);
      delete sb.byId[t.id];
    },
    setKind(t, k) {
      t.kind = k;
    },
    items: () => [],
    route: () => {},
    loadScript: () => Promise.resolve(),
  };
  // lines: strings; a line that starts with "\u0001" is a wrapped continuation of the previous one (xterm isWrapped)
  function fakeTerm(t) {
    const term = { rows: 24, write: (d, cb) => cb && cb() };
    const altBuf = {
      get length() {
        return (t.alt || []).length;
      },
      baseY: 0,
      getLine: i => {
        const s = (t.alt || [])[i];
        return s == null ? undefined : { isWrapped: false, translateToString: () => s };
      },
    };
    term.buffer = {
      get alternate() {
        return t.alt ? altBuf : undefined;
      },
      active: {
        get length() {
          return t.lines.length;
        },
        get baseY() {
          return Math.max(0, t.lines.length - term.rows);
        },
        get cursorY() {
          return Math.max(0, Math.min(term.rows, t.lines.length) - 1);
        },
        getLine: i => {
          if (t.broken) throw new Error("renderer gone");
          const s = t.lines[i];
          return s == null
            ? undefined
            : { isWrapped: s[0] === "\u0001", translateToString: () => s.replace(/^\u0001/, "") };
        },
      },
    };
    return term;
  }
  vm.createContext(sb);
  sb.window = sb;
  // the real screenLines + checkAttention from app.js (drive the asking dots and the fence facts)
  const fnSrc = name => source.declaration(appSrc, name);
  sb.notify = () => {};
  sb.drawCards = () => {};
  sb.document.hasFocus = () => true;
  vm.runInContext(
    [
      "ATTN_RE",
      "FENCE_RE",
      "FENCE_SECRET",
      "screenLines",
      "questionStart",
      "checkAttention",
      "fenceSelector",
      "fenceSecret",
    ]
      .map(fnSrc)
      .join("\n"),
    sb,
  );
  ok("app.js checkAttention is loaded from the real source", /screenLines\(t\)/.test(String(sb.checkAttention)));
  vm.runInContext(source.raw("web/ui-agent.js"), sb);
  ok("ui-agent: resets the window's cache on load", sent[0] && sent[0].t === "uiAskReset");
  const sh = sb.newTab("shell", { id: 5 });
  ok(
    "ui-agent: a new tab is reported not known until its screen was scanned",
    eq(sent[sent.length - 1], { t: "uiAsk", id: 5, kind: "shell", asking: false, known: false }),
  );
  sb.scanAttention(sh, "x");
  ok(
    "ui-agent: after its first scan it is known, not asking",
    eq(sent[sent.length - 1], { t: "uiAsk", id: 5, kind: "shell", asking: false, known: true }),
  );
  sh.lines.push(
    "PS C:\\work> claude",
    "Bash command",
    "  rm -rf build",
    "Do you want to proceed?",
    "> 1. Yes",
    "  2. No",
  );
  sb.scanAttention(sh, "x");
  ok(
    "ui-agent: a SHELL tab running claude that shows a permission prompt is asking (per chunk)",
    sent[sent.length - 1].asking === true && sent[sent.length - 1].kind === "shell",
  );
  sh.lines.push("", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "done");
  sb.scanAttention(sh, "x");
  sb.checkAttention(sh);
  ok("ui-agent: prompt answered -> not asking", sent[sent.length - 1].asking === false);
  const rs = sb.newTab("claude", { id: 6, restore: true });
  ok("ui-agent: a restored tab replaying its history is not known yet", sent[sent.length - 1].known === false);
  rs.lines.push("Allow this edit?");
  rs.replay = false;
  sb.checkAttention(rs);
  ok(
    "ui-agent: after replay a waiting prompt is asking + known",
    sent[sent.length - 1].asking === true && sent[sent.length - 1].known === true,
  );
  const n0 = sent.length;
  sb.scanAttention(sh, "x");
  sb.scanAttention(sh, "x");
  ok("ui-agent: unchanged state is not re-sent", sent.length === n0);
  sb.closeTab(sh);
  ok(
    "ui-agent: a closed tab is removed from the window's cache",
    eq(sent[sent.length - 1], { t: "uiAsk", id: 5, gone: true }),
  );
  // fence is FRESH: the screen is scanned when asked
  const F = id => sb.uiAgentFence({ sessions: [id] }).data.sessions[0];
  const tall = sb.newTab("shell", { id: 30 });
  tall.term.rows = 60;
  tall.lines.push("PS C:\\w> claude", "Do you want to create notes.md?");
  for (let i = 0; i < 58; i++) tall.lines.push("   ");
  ok(
    "fence: tall terminal (60 rows), prompt at the TOP of the screen = asking",
    F(30).asking === true && F(30).known === true,
  );
  tall.asking = false;
  tall.attnSig = "";
  sb.checkAttention(tall);
  ok(
    "asking dots (app.js checkAttention): prompt at the top of a tall screen followed by blank rows = asking",
    tall.asking === true,
  );
  const blank = sb.newTab("shell", { id: 37 });
  blank.lines.push("Do you want to proceed?");
  for (let i = 0; i < 30; i++) blank.lines.push("");
  blank.term.rows = 40;
  sb.checkAttention(blank);
  ok("asking dots: prompt followed by 30 blank rows = asking", blank.asking === true && F(37).asking === true);
  const wrapA = sb.newTab("shell", { id: 38 });
  wrapA.lines.push("Would you like", "\u0001 to proceed?");
  sb.checkAttention(wrapA);
  ok("asking dots: wrapped prompt joined", wrapA.asking === true);
  const brk = sb.newTab("shell", { id: 39 });
  brk.lines.push("x");
  brk.broken = true;
  sb.checkAttention(brk);
  ok("asking dots: unreadable screen = fence known false", F(39).known === false);
  const sp = sb.newTab("claude", { id: 40 });
  sp.term.rows = 4;
  sp.lines.push(
    "older output",
    "Do you want to proceed?",
    " > 1. Yes",
    "   2. Yes, and don't ask again",
    "   3. No",
    "Esc to cancel",
  );
  sp.asking = false;
  sp.attnSig = "";
  sb.checkAttention(sp);
  ok(
    "short pane (4 rows), the question one line ABOVE the screen, options visible = asking (dots and fence)",
    sp.asking === true && F(40).asking === true,
  );
  {
    const m = sb.newTab("claude", { id: 41 });
    m.lines.push("Which model?", " \u276f 3. Opus");
    ok("fence: a marker in front of any numbered option = asking", F(41).asking === true);
  }
  {
    const m = sb.newTab("shell", { id: 42 });
    m.lines.push("1. first");
    for (let i = 0; i < 10; i++) m.lines.push("text " + i);
    m.lines.push("2. second");
    ok("fence: '1.' and '2.' 10 lines apart (searched to the end of the screen) = asking", F(42).asking === true);
  }
  {
    const m = sb.newTab("shell", { id: 43 });
    m.lines.push("PS C:\\w> ssh-add", "Enter passphrase for C:\\k\\id (will not echo)");
    ok("fence: passphrase on the cursor line, no colon = asking", F(43).asking === true);
  }
  {
    const m = sb.newTab("shell", { id: 44 });
    m.lines.push("PS C:\\w> x", "PIN: ****");
    ok("fence: PIN with mask characters on the last line = asking", F(44).asking === true);
  }
  {
    const m = sb.newTab("shell", { id: 45 });
    m.lines.push("Reset your password in Settings > Account", "PS C:\\w> ");
    ok(
      "fence: 'password' further up in normal output, idle prompt below = not asking",
      F(45).asking === false && F(45).known === true,
    );
  }
  sp.lastOut = sb.performance.now();
  ok("short pane while its screen is changing = known false", F(40).known === false);
  sp.lastOut = sb.performance.now() - 5000;
  ok("short pane, quiet = known", F(40).known === true);
  for (const id of [37, 38, 39, 40]) sb.closeTab(sb.byId[id]);
  // Claude's first-run screens and selectors are fenced (wider FENCE_RE), never lighting the dots
  const tr = sb.newTab("shell", { id: 41 });
  tr.lines.push(
    "PS C:\\x> claude",
    " Do you trust the files in this folder?",
    "",
    " ❯ 1. Yes, proceed",
    "   2. No, exit",
    "",
    " Enter to confirm · Esc to cancel",
  );
  sb.checkAttention(tr);
  ok("fence: folder-trust screen = asking (fence pattern)", F(41).asking === true && F(41).known === true);
  ok("dots: the folder-trust screen does not raise the 'needs you' dots (old pattern kept for them)", !tr.asking);
  const sel = sb.newTab("claude", { id: 42 });
  sel.lines.push("Select theme", " ❯ 1. Dark mode", "   2. Light mode");
  ok("fence: a numbered selector (1. then 2.) = asking", F(42).asking === true);
  const pw = sb.newTab("shell", { id: 43 });
  pw.lines.push("[sudo] password for me:");
  ok("fence: a password prompt = asking", F(43).asking === true);
  // (c) normal Claude replies are not fenced by the noisy words any more
  const calm = sb.newTab("claude", { id: 49 });
  calm.lines.push(
    "● I updated the password reset flow and the navigate() helper; sudo is not needed.",
    "",
    "Steps:",
    "1. Run the tests",
    "",
    "",
    "",
    "then deploy.",
  );
  ok(
    "fence: a reply that mentions password / navigate / sudo and has a lone '1.' is not asking",
    F(49).asking === false,
  );
  calm.lines.push("Enter your password:");
  ok("fence: a real password prompt line (ends in ':') is asking", F(49).asking === true);
  const nav = sb.newTab("claude", { id: 50 });
  nav.lines.push("↑/↓ to navigate · Enter to select");
  ok("fence: a selector footer is asking", F(50).asking === true);
  // (a) PowerShell confirm prompts, as PowerShell 5.1 and 7 print them
  const ps51 = sb.newTab("shell", { id: 51 });
  ps51.lines.push(
    "Confirm",
    "Are you sure you want to perform this action?",
    'Performing the operation "Remove File" on target "C:\\w\\a.txt".',
    '[Y] Yes  [A] Yes to All  [N] No  [L] No to All  [S] Suspend  [?] Help (default is "Y"):',
  );
  ok("fence: PowerShell 5.1 confirm = asking", F(51).asking === true);
  const ps7 = sb.newTab("shell", { id: 52 });
  ps7.lines.push(
    "Confirm",
    "Are you sure you want to perform this action?",
    'Performing the operation "Remove Directory" on target "C:\\w\\b".',
    '[Y] Yes  [A] Yes to All  [N] No  [L] No to All  [S] Suspend  [?] Help (default is "Y"): ',
  );
  ok("fence: PowerShell 7 confirm (trailing space) = asking", F(52).asking === true);
  const ps3 = sb.newTab("shell", { id: 53 });
  ps3.lines.push("[Y]   Yes   [N]  No");
  ok("fence: PowerShell choice line with any spacing = asking", F(53).asking === true);
  ok("fence: 'busy' is given only when the screen is known", F(52).busy === false && F(33).busy === undefined);
  // (4) an agent split tells the window the new id before the session's own start message
  sb.route({ t: "uiAgentSwitch", on: true, shot: false });
  sb.nextId = 70;
  sb.activate = () => {};
  sb.active = null;
  sb.withPanes = () => Promise.resolve({ split: (side, kind) => sb.newTab(kind, {}) });
  const nidx = sent.length;
  const made = await sb.UiAgentCtx.split(sb.byId[52], "right", "shell", "");
  ok(
    "split: 'uiAgentNew' (the predicted id) is sent before the new session exists",
    made && sent.slice(nidx).findIndex(o => o.t === "uiAgentNew" && o.id === 70) === 0 && made.agentCreated === true,
  );
  for (const id of [49, 50, 51, 52, 53]) sb.closeTab(sb.byId[id]);
  if (made && sb.byId[made.id]) sb.closeTab(made);
  const yn = sb.newTab("shell", { id: 44 });
  yn.lines.push("Overwrite existing file? [y/N]");
  ok("fence: [y/N] = asking", F(44).asking === true);
  const alt = sb.newTab("claude", { id: 45 });
  alt.alt = ["Do you want to proceed?"];
  ok("fence: a prompt in the ALTERNATE screen buffer = asking", F(45).asking === true);
  const dead = sb.newTab("claude", { id: 46 });
  dead.ended = true;
  ok("fence: an ended tab = known false, asking true", F(46).known === false && F(46).asking === true);
  const er = sb.newTab("claude", { id: 47 });
  er.attnErr = true;
  ok("fence: the dots' scan failed = known false", F(47).known === false);
  // H1(b): a session created through the agent API is asking until the user touches it
  const ag = sb.newTab("shell", { id: 48 });
  ag.el = { contains: x => x === ag.el };
  ag.agentCreated = true;
  ok(
    "fence: an agent-created session = asking ('not yet seen by the user')",
    F(48).asking === true && /not yet seen/.test(F(48).reason),
  );
  const fire = (type, ev) => sb.document.listeners[type].forEach(fn => fn(ev));
  fire("mousedown", { isTrusted: false, target: ag.el });
  ok("fence: a synthetic click does not clear it", F(48).asking === true);
  sb.active = ag;
  sb.document.activeElement = ag.el;
  (sb.document.listeners.keydown || []).forEach(fn => fn({ isTrusted: true, type: "keydown", target: ag.el }));
  ok("fence: a real key press while an agent op had focused it does not clear it", F(48).asking === true);
  sb.route({ t: "uiAgentMade", ids: [] });
  ok("the window's list is authoritative: an id it no longer lists is cleared", ag.agentCreated === false);
  sb.route({ t: "uiAgentMade", ids: [48] });
  ok("a page reload restores the flag from the window's list", ag.agentCreated === true && F(48).asking === true);
  const sentBefore = sent.length;
  fire("mousedown", { isTrusted: true, type: "mousedown", target: ag.el });
  ok(
    "fence: the user's real click on its pane clears it and tells the window",
    F(48).asking === false &&
      ag.agentCreated === false &&
      sent.slice(sentBefore).some(o => o.t === "uiOwnerTouch" && o.id === 48),
  );
  for (const id of [41, 42, 43, 44, 45, 46, 47, 48]) sb.closeTab(sb.byId[id]);
  const wr = sb.newTab("shell", { id: 31 });
  wr.lines.push("Do you wa", "\u0001nt to proceed?", "> 1. Yes");
  ok("fence: a prompt split over wrapped rows is joined and found", F(31).asking === true);
  const wr2 = sb.newTab("shell", { id: 32 });
  wr2.term.rows = 3;
  wr2.lines.push("x", "Do you wa", "\u0001nt to ", "\u0001proceed?", "a");
  ok("fence: the screen starts inside a wrapped prompt line: read from its start", F(32).asking === true);
  const br = sb.newTab("claude", { id: 33 });
  br.lines.push("x");
  br.broken = true;
  ok("fence: screen unreadable = known false (never a plain asking:false)", F(33).known === false);
  const pd = sb.newTab("claude", { id: 34 });
  pd._pend = 1;
  ok("fence: output written but not parsed yet = known false", F(34).known === false);
  pd._pend = 0;
  ok("fence: parsed = known again", F(34).known === true);
  const rp = sb.newTab("claude", { id: 35, restore: true });
  rp.lines.push("Allow this edit?");
  ok("fence: replaying = known false", F(35).known === false);
  const lv = sb.newTab("claude", { id: 36 });
  ok("fence: idle claude tab = known, not asking", F(36).known && !F(36).asking);
  lv.lines.push("Do you want to run this command?");
  ok("fence: a prompt line that just arrived is seen at once (no debounce)", F(36).asking === true);
  ok("fence: echoes 0 parsed frames before any count arrived", F(36).seq === 0);
  sb.route({ t: "uiSeq", id: 36, seq: 4 });
  ok("fence: echoes the frame count once the terminal has parsed up to it", F(36).seq === 4);
  sb.route({ t: "uiSeq", id: 36, seq: 3 });
  ok("fence: a late older count never moves the echo back", F(36).seq === 4);
  ok("fence: unknown id = known false", eq(F(999), { id: 999, kind: null, known: false, asking: false }));
  // host reconnect (app.js onHostBack): replay starts -> the window's cache says unknown immediately
  const before = sent.length;
  lv.replay = true;
  sb.uiAgentPush(lv);
  ok(
    "reconnect: replay start is pushed as known false",
    sent.length === before + 1 && sent[sent.length - 1].known === false && sent[sent.length - 1].id === 36,
  );
  for (const id of [30, 31, 32, 33, 34, 35, 36]) sb.closeTab(sb.byId[id]);
  // Output held while the user scrolls (app.js flushHold / dropHold, the real source)
  // held text is not on the screen: fence known=false and asking=true (a stale screen never says "not asking"); the
  // window's frame count (uiSeq) that arrives while held is applied only after the held text is parsed
  {
    const acks = [];
    sb.post = m => acks.push(m);
    sb.ScrollHold = require("../web/scrollhold.js");
    sb.SCROLLFIX = { altPass: true };
    const hsrc = ["flushHold", "dropHold"].map(fnSrc).join("\n");
    vm.runInContext("let wheelTab=null;" + hsrc + "\nthis.flushHold=flushHold;this.dropHold=dropHold;", sb);
    const h = sb.newTab("claude", { id: 60 });
    h.lines.push("● Working on it", "> ");
    ok("hold: idle session before the wheel = known, not asking", F(60).known === true && F(60).asking === false);
    sb.route({ t: "uiSeq", id: 60, seq: 5 });
    ok("hold: a count before the hold is applied as usual", F(60).seq === 5);
    // the "O" hold branch: queue + tell the window at once
    h.hq = sb.ScrollHold.push(null, "\r\nDo you want to proceed?\r\n> 1. Yes\r\n  2. No", 0);
    sb.uiAgentPush(h);
    const lastAsk = sent.filter(o => o.t === "uiAsk" && o.id === 60).pop();
    ok(
      "hold: the window's cache hears known=false, asking=true when the hold starts",
      lastAsk && lastAsk.known === false && lastAsk.asking === true,
      lastAsk,
    );
    const f1 = F(60);
    ok("hold: fence while output is held = known false", f1.known === false, f1);
    ok(
      "hold: fence while output is held never says asking=false (the screen shows no prompt yet)",
      f1.asking === true && /scroll/.test(f1.reason),
      f1,
    );
    ok("hold: no 'busy' while not known", f1.busy === undefined);
    sb.route({ t: "uiSeq", id: 60, seq: 9 });
    ok(
      "hold: a frame count that arrives while held is not echoed yet (kept on the queue)",
      F(60).seq === 5 && h.hq.seq === 9,
    );
    sb.route({ t: "uiSeq", id: 60, seq: 8 });
    ok("hold: an older count never lowers the queued one", h.hq.seq === 9);
    // The manager ops see a held session as unknown: nothing is typed, answered or called idle
    {
      sb.UiAgentDialog = require("../web/uiagent-dialog.js");
      sb.route({ t: "uiAgentSwitch", on: true, shot: false, type: true, answer: true, read: true });
      const D = async (op, a) => {
        const rid = 9000 + sent.length;
        sb.route({ t: "uiAgent", rid, op, args: Object.assign({ session: 60 }, a) });
        for (let i = 0; i < 20; i++) {
          await new Promise(r => setImmediate(r));
          const m = sent.find(o => o.t === "uiAgentRes" && o.rid === rid);
          if (m) return m;
        }
        return null;
      };
      const ty = await D("type", { text: "x", seq: h._seqParsed }),
        en = await D("enter", { seq: h._seqParsed }),
        an = await D("answer", { choice: "yes", promptHash: "00000000", seq: h._seqParsed });
      ok(
        "hold: type refused while held",
        ty && ty.ok === false && /paused while the owner scrolls/.test(ty.message),
        ty,
      );
      ok(
        "hold: the separate Enter refused while held",
        en && en.ok === false && /paused while the owner scrolls/.test(en.message),
        en,
      );
      ok(
        "hold: answer refused while held",
        an && an.ok === false && /paused while the owner scrolls/.test(an.message),
        an,
      );
      const st = await D("status", {}),
        pr = await D("prompt", {});
      ok("hold: wait's status = unknown while held (never idle)", st && st.ok && st.data.state === "unknown", st);
      ok("hold: prompt = unknown while held", pr && pr.ok && pr.data.kind === "unknown", pr);
      ok("hold: the watcher's state source = unknown while held", sb.uiAgentStatusOf(h) === "unknown");
    }
    // flush with the terminal still parsing (callbacks deferred, like xterm's async parser)
    const pendCb = [];
    const w0 = h.term.write;
    h.term.write = (d, cb) => {
      if (d) h.lines.push("Do you want to proceed?", "> 1. Yes", "  2. No");
      if (cb) pendCb.push(cb);
    };
    sb.flushHold(h);
    ok(
      "hold: flushed but not parsed yet = still known false (_pend)",
      h.hq === null && h._pend === 1 && F(60).known === false && F(60).seq === 5,
    );
    ok(
      "hold: the host is not acknowledged before the terminal parsed the text",
      !acks.some(a => a.startsWith("A60\n")),
    );
    pendCb.splice(0).forEach(cb => cb());
    h.term.write = w0;
    ok(
      "hold: after the flush is parsed: acknowledged with the summed length",
      acks.includes("A60\n" + "\r\nDo you want to proceed?\r\n> 1. Yes\r\n  2. No".length),
      acks,
    );
    const f2 = F(60);
    ok(
      "hold: after flush = known again, the held count is echoed, the real prompt is seen",
      f2.known === true && f2.seq === 9 && f2.asking === true && !/scroll/.test(f2.reason),
      f2,
    );
    h.lines.push("", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "> ");
    h.asking = false;
    ok(
      "hold: after flush, an idle screen = known, not asking (normal again)",
      F(60).known === true && F(60).asking === false,
    );
    // dropped queue (session closed / live re-attach): acknowledged, count not applied (fail closed: lower echo = unknown)
    h.hq = sb.ScrollHold.push(null, "abc", 0);
    sb.route({ t: "uiSeq", id: 60, seq: 12 });
    sb.dropHold(h);
    ok(
      "hold: a dropped queue is acknowledged to the host and its count is not echoed",
      acks.includes("A60\n3") && h.hq === null && F(60).seq === 9,
    );
    // After a host reconnect held text is written without an ack (the new connection's count starts at 0)
    const nAck = acks.length;
    h.hq = sb.ScrollHold.push(null, "after-reconnect", 0);
    sb.flushHold(h, true);
    ok(
      "hold: reconnect flush (noAck) writes but sends no acknowledgement",
      acks.length === nAck && h.hq === null && h._pend === 0,
    );
    const hostBack = source.dense(fnSrc("onHostBack"));
    ok(
      "hold: onHostBack never acknowledges held output (alive: dropped quietly; restarted: flushHold(t,true))",
      /attach=alive\.has\((\w+)\.id\)\|\|missed;if\(attach\)\1\.hq=null;else flushHold\(\1,true\)/.test(hostBack) &&
        !/dropHold/.test(hostBack),
    );
    sb.closeTab(h);
  }
  // load: 10 tabs producing output, prompts appearing and going
  for (let i = 10; i < 20; i++) sb.newTab(i % 2 ? "claude" : "shell", { id: i });
  const t0 = process.hrtime.bigint();
  for (let k = 0; k < 2000; k++) {
    const t = sb.byId[10 + (k % 10)];
    t.lines.push(k % 7 === 0 ? "Do you want to make this edit?" : "output line " + k);
    if (t.lines.length > 200) t.lines.splice(0, 100);
    sb.scanAttention(t, "x");
  }
  const ms = Number(process.hrtime.bigint() - t0) / 1e6;
  ok("ui-agent: 10 busy tabs, 2000 chunks scanned in under 500 ms (" + Math.round(ms) + " ms)", ms < 500);
  const last = {};
  for (const o of sent) if (o.t === "uiAsk" && o.id >= 10) last[o.id] = o.asking;
  const truth = {};
  for (let i = 10; i < 20; i++) truth[i] = sb.byId[i].lines.slice(-24).some(l => /Do you want/.test(l));
  ok("ui-agent: after the burst the window's cache matches every tab's screen", eq(last, truth), { last, truth });

  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})();
