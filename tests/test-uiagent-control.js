// What an agent may change and press (web/uiagent-control.js), and the live terminal's text filter (web/terminals.js).
"use strict";
const C = require("../web/uiagent-control.js"),
  { raw, declaration } = require("./source.js");
let ok = 0,
  bad = 0;
const T = (n, v) => {
  v ? ok++ : (bad++, console.log("FAIL " + n));
};
const calls = [],
  CFG = { font: { size: 14 }, cursor: {}, tabs: { position: "left" } };
let typing = false;
const ctx = {
  cfg: p => p.split(".").reduce((o, k) => (o == null ? undefined : o[k]), CFG),
  pref: (p, v) => {
    calls.push([p, v]);
    const k = p.split(".");
    let o = CFG;
    for (const x of k.slice(0, -1)) o = o[x] = o[x] || {};
    if (v == null) delete o[k.at(-1)];
    else o[k.at(-1)] = v;
  },
  saved: () => 0,
  themes: () => ["warm", "light"],
  style: {
    moods: () => ["rain", "city"],
    mood: () => "",
    setMood: v => calls.push(["mood", v]),
    backgrounds: () => ["none", "city"],
    background: () => "none",
    setBackground: v => calls.push(["background", v]),
    looks: () => ["clean", "paper"],
    look: () => "",
    setLook: () => {},
    follows: () => false,
    follow: () => {},
    colour: v => (v === "foreground=#000000" ? { error: "refused: unreadable" } : undefined),
    save: () => {},
    ownThemes: () => [],
    remove: () => {},
    folders: () => "",
    folder: () => {},
    surprise: () => calls.push(["surprise"]),
    undo: () => ({ error: "nothing to undo" }),
  },
  theme: () => CFG.theme || "warm",
  setTheme: v => {
    CFG.theme = v;
  },
  accent: () => CFG.accent || "",
  tabPosition: p => {
    CFG.tabs.position = p;
  },
  list: () => "mine",
  listOptions: () => ["mine", "need"],
  setList: () => {},
  width: () => 250,
  setWidth: () => {},
  top: () => false,
  setTop: () => {},
  popups: () => true,
  setPopups: () => {},
  pages: () => ["appearance"],
  pageName: k => k,
  memWarn: () => true,
  setMemWarn: v => calls.push(["memWarn", v]),
  updates: k => ({ get: () => true, set: v => calls.push(["updates." + k, v]) }),
  picture: () => ({ on: true, strength: 0.3, blur: 0 }),
  setPicture: (k, v) => calls.push(["picture." + k, v]),
  dropPicture: () => calls.push(["dropPicture"]),
  settings: (p, row) => {
    calls.push(["settings", p, row]);
    return p === "nope" ? { error: "no page" } : undefined;
  },
  run: a => calls.push(["run", a]),
  click: s => calls.push(["click", s]),
  listLook() {},
  tour() {},
  pane() {},
  minimize() {},
  typing: () => typing,
  open: () => [],
  closeAll() {},
};
const X = (op, a) => C.exec(op, a || {}, ctx);
(async () => {
  T(
    "style: a refusal of a setter is a refusal",
    (await X("set", { key: "theme.colour", value: "foreground=#000000" })).error === "refused",
  );
  T("style: another colour is taken", (await X("set", { key: "theme.colour", value: "red=#ff0000" })).ok);
  T("style: a long text is not taken", !(await X("set", { key: "theme.save", value: "x".repeat(101) })).ok);
  T("style: only a ready-made look can be chosen", !(await X("set", { key: "look", value: "/etc/passwd" })).ok);
  T(
    "style: a mood and a background by name",
    (await X("set", { key: "mood", value: "rain" })).ok &&
      (await X("set", { key: "background", value: "city" })).ok &&
      JSON.stringify(calls).includes('["mood","rain"],["background","city"]'),
  );
  T(
    "style: no other mood, and no path as a background",
    !(await X("set", { key: "mood", value: "storm" })).ok &&
      !(await X("set", { key: "background", value: "/etc/passwd" })).ok,
  );
  T("style: undo with nothing to take back says so", (await X("action", { name: "styleUndo" })).error === "refused");
  const L = (await X("settings")).data.settings;
  T(
    "settings: each has a key, a name, a value and a type",
    L.length >= 24 && L.every(s => s.key && s.name && s.value !== undefined && s.type),
  );
  const words = require("fs")
    .readdirSync(__dirname + "/../web")
    .filter(f => f.endsWith(".js") && f !== "uiagent-control.js" && f !== "help-data.js")
    .map(f => raw("web/" + f))
    .join("\n");
  for (const s of L) {
    const at = C.WHERE[s.key];
    T("settings: " + s.key + " says where it is by hand", at && s.where === "Settings > " + at.join(" > "));
    T("settings: the page has the row of " + s.key, at && words.includes('"' + at[1] + '"'));
  }
  T(
    "settings: no steps for a setting that is gone",
    Object.keys(C.WHERE).every(k => L.some(s => s.key === k)),
  );
  for (const [key, page, row] of C.OWNER) {
    const r = await X("set", { key, value: true });
    T(
      "owner only: " + key + " is refused with the steps",
      r.error === "refused" && r.message.includes("Settings > " + page),
    );
    T("owner only: the page has the row of " + key, !row || words.includes('"' + row + '"'));
  }
  await X("action", { name: "settings", arg: "closing.ask" });
  T("a setting opens at its row", calls.at(-1).join() === "settings,terminal,Ask before closing a session");
  T("off is a word for a choice", (await X("set", { key: "prompt.style", value: false })).data?.value === "off");
  T("updates: an agent can turn them on", (await X("set", { key: "updates.check", value: true })).ok);
  T("updates: and never off", /Only the user/.test((await X("set", { key: "updates.check", value: false })).message));
  T("a picture can only be removed", !(await X("set", { key: "picture.on", value: true })).ok);
  T("settings: names are unique", new Set(L.map(s => s.key)).size === L.length);
  for (const k of [
    "noConfirmClose",
    "noConfirmPaste",
    "agent.uiControl",
    "agent.uiAnswer",
    "claude.command",
    "claude.args",
    "shell",
    "keys.copy",
    "__proto__",
    "constructor",
    "remote",
  ])
    T("cannot be set: " + k, (await X("set", { key: k, value: true })).error === "bad_request");
  for (const [k, v] of [
    ["font.size", 99],
    ["font.size", "15"],
    ["font.size", NaN],
    ["prompt.style", "fancy"],
    ["theme", "nope"],
    ["accent", "red;x"],
    ["accent", "url(x)"],
    ["font.family", "a;b{"],
    ["cursor.style", "x"],
    ["scrollback", 7],
    ["copyOnSelect", "yes"],
    ["textFrom", "middle"],
    ["tabs.position", "middle"],
  ])
    T("bad value refused: " + k + "=" + v, (await X("set", { key: k, value: v })).error === "bad_request");
  T(
    "set works and says old and new",
    (r => r.ok && r.data.was === 14 && r.data.value === 16)(await X("set", { key: "font.size", value: 16 })),
  );
  T(
    "null goes back to the default",
    (r => r.ok && r.data.value === 14)(await X("set", { key: "font.size", value: null })),
  );
  T(
    "the prompt style can be chosen",
    (r => r.ok && r.data.was === "off" && r.data.value === "arrows")(
      await X("set", { key: "prompt.style", value: "arrows" }),
    ),
  );
  const A = (await X("actions")).data.actions.map(a => a.name);
  for (const n of [
    "quitAll",
    "closeTab",
    "closeAllTabs",
    "paste",
    "copy",
    "newTab",
    "newClaudeTab",
    "bell",
    "chat",
    "open:/etc/passwd",
    "echo:x",
  ])
    T("not an action for agents: " + n, !A.includes(n) && (await X("action", { name: n })).error === "bad_request");
  T("an action runs", (await X("action", { name: "zen" })).ok && calls.some(c => c[0] === "run" && c[1] === "zen"));
  typing = true;
  T(
    "nothing takes the keyboard while the user types",
    (await X("action", { name: "palette" })).error === "refused" && (await X("action", { name: "zoomIn" })).ok,
  );
  typing = false;
  T("an unknown page is refused", (await X("action", { name: "settings", arg: "nope" })).error === "refused");
  // the terminal text filter
  const src = raw("web/terminals.js"),
    run = (...names) =>
      new Function(names.map(name => declaration(src, name)).join("\n") + ";return{" + names.join() + "}")(),
    { safe } = run("safe");
  T("colours and progress stay", safe("\x1b[32mok\x1b[0m 10%\r20%\x1b[K\n") === "\x1b[32mok\x1b[0m 10%\r20%\x1b[K\n");
  for (const [n, s] of [
    ["title", "\x1b]0;x\x07"],
    ["clipboard", "\x1b]52;c;aGk=\x07"],
    ["link", "\x1b]8;;http://x\x1b\\"],
    ["mode", "\x1b[?1049h"],
    ["mouse", "\x1b[?1003h"],
    ["report", "\x1b[6n"],
    ["device", "\x1b[c"],
    ["dcs", "\x1bPq#0\x1b\\"],
    ["reset", "\x1bc"],
    ["8-bit", "\x9d0;x"],
  ])
    T("taken out: " + n, !/[\x1b\x90-\x9f]/.test(safe(s + "a")));
  for (const [n, s] of [
    ["nul before link", "\x1b\x00]8;;http://evil\x1b\x00\\"],
    ["nul before title", "\x1b\x00]0;x\x07"],
    ["nul before reset", "\x1b\x00c"],
    ["nul before mode", "\x1b\x00[?1049h"],
    ["nested", "\x1b\x1b[?1h]8;;http://x\x1b\\"],
    ["nested 2", "\x1b[?1\x1b[?25hh"],
    ["lone", "\x1b"],
  ]) {
    const r = safe(s + "a");
    T("taken out: " + n + " " + JSON.stringify(r), !/\x1b/.test(r));
  }
  const { mask, early } = run("mask", "early"),
    red = require("../web/activity-model.js").redact,
    M = (...p) => {
      const st = { key: false, pre: "" };
      return p.map(x => mask(x, st, red)).join("|");
    };
  const G = "ghp_abcdefghijklmnopqrstuvwxyz0123456789";
  T("mask: a coloured token", !M("\x1b[32m" + G + "\x1b[0m\n").includes("abcdefgh"));
  T("mask: colours stay on other lines", M("\x1b[32mok\x1b[0m\n") === "\x1b[32mok\x1b[0m\n");
  T(
    "mask: a private key in pieces",
    (r => !/MIIabc|MIIdef/.test(r) && r.includes("after"))(
      M("-----BEGIN RSA PRIVATE KEY-----\nMIIabc\n", "MIIdef\n", "-----END RSA PRIVATE KEY-----\nafter\n"),
    ),
  );
  T(
    "mask: a token in two pieces of one line",
    (r => !r.split("|")[1].includes("hijklmnop"))(M(G.slice(0, 7), G.slice(7) + "\n")),
  );
  T("early: dots yes, half a secret no", early("..... 40%") && !early("token=ab") && !early("ghp_abcdefg"));
  // the squares of an edited file
  const w = {};
  const sq = new Function(declaration(raw("web/feed.js"), "squares") + "return squares")();
  for (const [a, d, e] of [
    [128, 15, "4,0,1"],
    [3, 0, "3,0,2"],
    [2, 2, "2,2,1"],
    [0, 40, "0,5,0"],
    [40, 0, "5,0,0"],
    [1, 900, "1,4,0"],
    [0, 0, "0,0,5"],
  ])
    T("squares " + a + "/" + d + " = " + e + " got " + sq(a, d), sq(a, d).join() === e);
  console.log(ok + " passed, " + bad + " failed");
  process.exit(bad ? 1 : 0);
})();
