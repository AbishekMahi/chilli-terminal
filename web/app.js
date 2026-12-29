// The sessions: opening, showing, sizing and closing a terminal, and the messages the program sends to the page.
// Loaded last of the core scripts.
"use strict";
// The symbols of styled prompts (Nerd Fonts) come with Chilli, behind your own font. They join the list when the first one is
// written: a session without them never loads the font, and the change makes every terminal draw them again.
const SYMBOL = /[\uE000-\uF8FF\uDB80-\uDB86]/;
let symbols = "",
  symbolsAsked = false;
function seeSymbols(data) {
  if (symbolsAsked || !SYMBOL.test(data)) return;
  symbolsAsked = true;
  document.fonts.load('14px "Chilli Symbols"', "\ue0b0\uf07b").then(
    () => {
      symbols = '"Chilli Symbols",';
      for (const t of tabs) t.term.options.fontFamily = fontFamily();
    },
    () => (symbolsAsked = false),
  );
}
const fontFamily = () =>
  `"${CFG.font.family}",${symbols}"JetBrains Mono",${Os.mac ? "Menlo" : "Consolas"},"Cascadia Mono",monospace`;
// A name the user typed wins, then the title Claude gives its session, then the name from a launcher. Programs choose titles, so
// hidden characters are removed.
const tabTitle = t =>
  cleanText(t.custom ? t.name : t.kind === "claude" ? t.title || t.name || "Claude Code" : t.name || "Shell", 256);

function termOptions() {
  const t = theme();
  return {
    linkHandler: termLinks.linkHandler,
    fontFamily: fontFamily(),
    fontSize: Math.max(8, CFG.font.size),
    fontWeight: CFG.font.weight,
    fontWeightBold: "bold",
    lineHeight: CFG.font.lineHeight,
    letterSpacing: CFG.font.letterSpacing || 0,
    cursorStyle: CFG.cursor.style,
    cursorBlink: CFG.cursor.blink,
    scrollback: CFG.scrollback,
    theme: t,
    minimumContrastRatio: lum(t.background) >= 0.5 ? 4.5 : 1,
    allowProposedApi: true,
    scrollOnUserInput: true,
    fastScrollModifier: "shift",
    windowsPty: Os.mac ? {} : { backend: "conpty", buildNumber: OSBUILD || 26000 },
    rightClickSelectsWord: false,
    drawBoldTextInBrightColors: true,
    smoothScrollDuration: smoothMs(),
  };
}
// Rows of the screen that are in use, counted from the top: up to the cursor, or to text or colour below it.
function rowsInUse(term) {
  const b = term.buffer.active;
  for (let y = term.rows - 1; y > b.cursorY; y--) {
    const l = b.getLine(b.baseY + y);
    if (!l) continue;
    const c = l.getCell(0);
    if (l.translateToString(true).trim() || (c && !c.isBgDefault())) return y + 1;
  }
  return b.cursorY + 1;
}
// Text grows from the bottom, as in a chat: the picture is moved down by its empty rows. The program sees the same screen as ever.
// Programs that own the whole screen (vim) and a look back into the history stay where they are.
function settle(term) {
  const s = term.element && term.element.querySelector(".xterm-screen");
  if (!s) return;
  const b = term.buffer.active,
    still = CFG.textFrom === "top" || b.type === "alternate" || b.viewportY !== b.baseY,
    free = still ? 0 : term.rows - rowsInUse(term),
    r = devicePixelRatio || 1,
    to = free ? "0 " + Math.round(((s.clientHeight * free) / term.rows) * r) / r + "px" : "";
  if (s.style.translate !== to) s.style.translate = to;
}
// how long a turn of the wheel glides, in ms; 0 = jump at once
const smoothMs = () => {
  const v = +CFG.smoothScrollMs;
  return v >= 0 && v <= 300 ? v : 80;
};

let webglP = null;
// a big script, loaded only when engine.renderer is "webgl"
const loadWebgl = () => webglP || (webglP = window.WebglAddon ? Promise.resolve() : loadScript("lib/addon-webgl.js"));
function applyConfig() {
  if (CFG.engine && CFG.engine.renderer === "webgl") loadWebgl().catch(() => {});
  KEYMAP = {};
  for (const [a, k] of Object.entries(CFG.keys)) if (k || !Os.mac) KEYMAP[Os.norm(k)] = a;
  Os.moreKeys(KEYMAP, CFG.keys);
  if (CFG.keys.zoomIn === "ctrl+=") {
    KEYMAP["ctrl++"] = "zoomIn";
    KEYMAP["ctrl+shift++"] = "zoomIn";
    KEYMAP["ctrl+_"] = "zoomOut";
    KEYMAP["ctrl+shift+_"] = "zoomOut";
  }
  applyTheme();
  const o = termOptions();
  tabs.forEach(t => {
    for (const k of [
      "fontFamily",
      "fontSize",
      "fontWeight",
      "lineHeight",
      "letterSpacing",
      "cursorStyle",
      "cursorBlink",
      "scrollback",
      "theme",
      "minimumContrastRatio",
      "smoothScrollDuration",
    ])
      t.term.options[k] = o[k];
    settle(t.term);
  });
  applyLayout();
  drawStatus();
  drawCards();
}

// Shift+wheel scrolls fast. This xterm would scroll sideways, which moves nothing. Two times fastScrollSensitivity lines for each
// notch; the rest of a line is kept for touchpads. A program that reads the mouse (vim, htop) gets the wheel itself.
function fastWheel(term, el) {
  let rest = 0;
  const onWheel = e => {
    if (!e.shiftKey || e.altKey || e.ctrlKey || e.metaKey) return;
    const m = term.modes;
    if (m && m.mouseTrackingMode && m.mouseTrackingMode !== "none") return;
    const d = e.deltaY || e.deltaX;
    if (!d) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    const px = e.deltaMode === 1 ? d * 33 : e.deltaMode === 2 ? d * 800 : d;
    rest += (px / 50) * (+term.options.fastScrollSensitivity || 5);
    const n = rest < 0 ? Math.ceil(rest) : Math.floor(rest);
    rest -= n;
    if (n) term.scrollLines(n);
  };
  el.addEventListener("wheel", onWheel, { capture: true, passive: false });
}
// opts: id (a session from before), cwd, name + hard (typed by the user), restore (it still runs, only attach), background,
// machine ({mid, slot, state}: a terminal on another machine, which the window owns and not the session host)
function newTab(kind, opts = {}) {
  const id = opts.id || nextId++;
  if (id >= nextId && !opts.machine) nextId = id + 1; // sessions on machines have their own numbers
  const el = document.createElement("div");
  el.className = "term";
  termsEl.appendChild(el);
  const term = new Terminal(termOptions());
  const fit = new FitAddon.FitAddon(),
    search = new SearchAddon.SearchAddon();
  term.loadAddon(fit);
  term.loadAddon(search);
  try {
    const u = new Unicode11Addon.Unicode11Addon();
    term.loadAddon(u);
    term.unicode.activeVersion = "11";
  } catch (e) {
    // without it only the width of rare letters differs
  }
  term.loadAddon(new WebLinksAddon.WebLinksAddon(termLinks.plain, termLinks.plainOptions));
  const t = {
    leftAt: Date.now(),
    shots: [],
    images: new Set(), // paths of pictures that were already looked for
    usage: null,
    id,
    kind,
    term,
    fit,
    search,
    el,
    cwd: opts.cwd || "",
    name: opts.name || "",
    custom: !!(opts.name && opts.hard),
    busy: false,
    done: false,
    burst: 0,
    lastOut: 0,
    ended: false,
    replay: !!opts.restore,
    _replaying: !!opts.restore,
    _lineUnknown: !!opts.restore, // text may stand in its line since before this window: known again after Enter or Ctrl+C
  };
  if (opts.local) t.local = {}; // a local model: local-boot.js fills in the details
  if (opts.machine) t.machine = opts.machine;
  tabs.push(t);
  byId[id] = t;
  saveTabs();
  if (kind === "claude") setTimeout(() => J({ t: "usage", id, cwd: t.cwd, ttl: t.title || "" }), 4000);
  term.open(el);
  termLinks.watch(el, term);
  term.onRender(() => settle(term)); // in the frame that draws the text, so nothing jumps
  if (window.TouchWheel && TouchWheel.attach) TouchWheel.attach(term, el);
  fastWheel(term, el);
  // it takes a drawing surface when it is shown (activate), not before
  if (CFG.engine.renderer === "webgl" && !window.WebglAddon)
    loadWebgl()
      .then(() => {
        glShown();
        if (t.gl)
          try {
            fit.fit();
          } catch (e) {
            // no size yet: the next resize sets it
          }
      })
      .catch(() => {});
  sizeTab(t);
  term.onData(d => {
    if (t.machine && Machines.key(t, d) && !t.ended) return;
    if (t.ended) {
      if (/^[\r\n q\x03\x04]$/.test(d)) closeTab(t);
      return;
    }
    post("I" + id + "\n" + d);
    if (d.endsWith("\r") && window.agentEnter) agentEnter(t);
  });
  term.onResize(({ cols, rows }) => post("R" + id + "\n" + cols + "," + rows));
  term.parser.registerOscHandler(9, d => {
    if (t.machine) return true;
    if (d.startsWith("9;")) {
      const c = d.slice(2);
      if (!isLocalDrivePath(c)) return true; // a network or device folder is never stored or touched
      t.cwd = c;
      J({ t: "meta", id, cwd: t.cwd });
      refreshTab(t);
      return true;
    }
    return false;
  });
  term.onTitleChange(raw => {
    if (t.machine) return;
    if (window.agentTitle) agentTitle(t, raw);
    // Claude Code gives the topic of the conversation as the title, with a sign in front that changes about ten times a second
    raw = cleanText(raw, 256);
    if (/^[✳✴✠-❧◐-◓⠂⠐]/.test(raw)) {
      t.glyphAt = Date.now();
      if (t.kind !== "claude") setKind(t, "claude");
    }
    if (t.kind !== "claude") return;
    const clean = raw.replace(/^[\s\u2733\u2734\u2720-\u2767\u25d0-\u25d3\u2800-\u28ff\u00b7\u2022*]+/, "").trim();
    const nt =
      clean && !/^(claude( code)?|[a-z]:\\.*\.(exe|cmd))$/i.test(clean) && !(Os.mac && /^\/\S*\/claude$/.test(clean))
        ? clean
        : "";
    if (SCROLLFIX.titleDedup && nt === t.title && t.kind === "claude") return;
    t.title = nt;
    claudeTitle(t);
    refreshTab(t, true);
  });
  term.onSelectionChange(() => {
    if (CFG.copyOnSelect && term.hasSelection()) navigator.clipboard.writeText(term.getSelection());
  });
  term.attachCustomKeyEventHandler(ev => keyHandler(t, ev));
  if (!t.machine) registerLinks(t); // a path printed by another machine is not a file of this one
  el.addEventListener("contextmenu", e => {
    e.preventDefault();
    if (e.shiftKey && term.hasSelection()) {
      e.stopPropagation(); // the click that opens the menu must not close it
      activate(t);
      selectionMenu(e, t);
    } else if (term.hasSelection()) {
      navigator.clipboard.writeText(term.getSelection());
      term.clearSelection();
    } else pasteInto(t);
  });
  if (t.machine) {
    if (!opts.background) setTimeout(() => Machines.open(t), 0);
  } else if (opts.restore) J({ t: "attach", id, cols: term.cols, rows: term.rows });
  else {
    t.newMsg = {
      t: "new",
      id,
      kind,
      agent: opts.agent || "",
      typed: opts.typed || "",
      cwd: opts.cwd || "",
      cols: term.cols,
      rows: term.rows,
      cmd: opts.cmd || "",
      args: opts.args || "",
      name: opts.name || "",
      restart: !!opts.id, // the program keeps the folder this id started in
    };
    // Mac: the program runs what you said yes to (a handed file or ssh link)
    if (opts.handed) t.newMsg.handed = opts.handed;
    if (opts.byItself) t.newMsg.byItself = true; // the program looks at its settings once more (app/Schedule.cs)
    // options of a launcher, only from runLauncher (launchers.js)
    if (kind === "claude" && opts.lopts && typeof opts.lopts === "object") t.newMsg.lopts = opts.lopts;
    if (opts.local) t.newMsg.local = opts.local;
    // the account folder of a launcher; the program checks it and keeps it for the tab
    if (opts.account) Object.assign(t.newMsg, { account: opts.account, accountFor: opts.accountFor });
    J(t.newMsg);
  }
  if (opts.restore && opts.skipInfo && window.markLauncherSession) markLauncherSession(t, opts.skipInfo);
  if (!opts.background) activate(t);
  else drawCards();
  return t;
}

// Setting "idleScrollbackTrim", in minutes, 0 = off: a hidden session that was quiet and not looked at for so long gives up its
// history here. The session host keeps it.
setInterval(() => {
  const m = +(CFG.idleScrollbackTrim || 0);
  if (!(m > 0)) return;
  const now = Date.now();
  for (const t of tabs) {
    if (t === active || t.busy || t.asking || t.ended || t.trimmed) continue;
    if (now - (t.leftAt || now) > m * 60000) {
      try {
        t.term.clear();
        t.trimmed = true;
      } catch (e) {
        // tried again a minute later
      }
    }
  }
}, 60000);
let tabsReady = false,
  saveT = 0;
let savedTabs = "";
let savedTabsAt = 0;
const SAVE_AGAIN_MS = 300000; // also when nothing changed: the program may have failed to write the file
const CLAUDE_WORKED_MS = 60000;
function saveTabs() {
  if (!tabsReady) return;
  clearTimeout(saveT);
  saveT = setTimeout(sendTabs, 700);
}
function sendTabs() {
  const entry = t => ({
    id: t.id,
    kind: t.kind,
    cwd: t.cwd,
    name: t.name || "",
    hard: !!t.custom,
    local: t.local ? true : undefined,
    panes: window.panesFor ? noMach(panesFor(t)) : undefined,
  });
  const message = { t: "savetabs", list: tabs.filter(t => !t.machine).map(entry) };
  const text = JSON.stringify(message);
  const now = performance.now();
  if (text === savedTabs && now - savedTabsAt < SAVE_AGAIN_MS && !claudeWorked()) return;
  savedTabs = text;
  savedTabsAt = now;
  J(message);
}
// The program adds the conversation to each entry once Claude has written its file, which happens with the first message.
// So the list is also sent while Claude sessions print, although nothing in it changed here.
const claudeWorked = () =>
  tabs.some(t => t.kind === "claude" && t.lastOut && performance.now() - t.lastOut < CLAUDE_WORKED_MS);
// a split with a session on a machine in it is not saved; the ids of those start with 19
const noMach = n => (n && JSON.stringify(n).match(/\b19\d{8}\b/) ? undefined : n);
setInterval(saveTabs, 10000);
// Several sessions can get a new title at the same moment: the list is drawn once for all of them. A timer and not a frame,
// because a window that is covered gets no frames, and other files take each drawing as the sign that something changed.
const CARDS_WAIT_MS = 16;
let cardsTimer = 0;
function drawCardsSoon() {
  if (cardsTimer) return;
  cardsTimer = setTimeout(() => {
    cardsTimer = 0;
    drawCards();
  }, CARDS_WAIT_MS);
}
function refreshTab(t, soon) {
  t.dom = 1;
  saveTabs();
  if (t === active) {
    J({ t: "title", text: cleanText(tabTitle(t) + (t.cwd ? " - " + leaf(t.cwd) : "") + " - Chilli", 300) });
    $("#cwdT").textContent = t.machine ? Machines.nameOf(t.machine.mid) : short(t.cwd) || "~";
    exSync();
  }
  if (soon) drawCardsSoon();
  else drawCards();
}
// The browser engine keeps at most 16 drawing surfaces and takes the oldest away, which leaves a white terminal for seconds. So at
// most 12 sessions have one. The hidden session used longest ago gives its own up and gets one again when it is shown.
const GL_MAX = 12;
// The ones used last stay ready, because making a surface again takes about 50 ms. Each of them costs about 30 MB.
const GL_KEEP = 3;
const GL_TRIM_MS = 2000;
let glRestMs = 60000; // so long out of sight before the window gives up all its surfaces
let glRestTimer = 0;
let glRests = false; // the surfaces were given up: a size measured now would be a little wrong
let glUse = 0;
let glTrimTimer = 0;
function dropGl(t) {
  const w = t.gl;
  t.gl = null;
  if (w)
    try {
      w.dispose();
    } catch (e) {
      // its surface is gone already
    }
}
// leaves at most max surfaces; sessions on screen always keep theirs
function trimGl(max) {
  const all = tabs.filter(x => x.gl);
  const hidden = all.filter(x => x !== active && !x.el.classList.contains("on")).sort((a, b) => a.glAt - b.glAt);
  hidden.slice(0, Math.max(0, all.length - max)).forEach(dropGl);
}
function addGl(t) {
  t.glAt = ++glUse;
  if (t.gl || !window.WebglAddon || !tabs.includes(t)) return;
  trimGl(GL_MAX - 1);
  try {
    const w = new WebglAddon.WebglAddon();
    w.onContextLoss(() => {
      if (t.gl === w) dropGl(t);
    });
    t.term.loadAddon(w);
    t.gl = w;
    if (outOfSight()) glRestLater(); // a session opened from the phone, for example
  } catch (e) {
    // the terminal goes on with the light renderer
  }
  clearTimeout(glTrimTimer);
  glTrimTimer = setTimeout(trimGl, GL_TRIM_MS, GL_KEEP); // later, so that switching does not wait for it
}
const glShown = () => {
  if (CFG.engine && CFG.engine.renderer === "webgl") for (const t of tabs) if (t.el.classList.contains("on")) addGl(t);
};
// A window out of sight draws nothing: without surfaces it needs about 80 MB less. They come back before it is seen again.
let windowAway = false; // minimized, as the program on Windows says
const outOfSight = () => document.hidden || windowAway;
function glRestLater() {
  clearTimeout(glRestTimer);
  if (!outOfSight()) return;
  glRestTimer = setTimeout(() => {
    if (!outOfSight()) return;
    glRests = true;
    for (const t of tabs) if (t.gl) dropGl(t);
  }, glRestMs);
}
function sightChanged() {
  glRestLater();
  if (outOfSight() || !glRests) return;
  glRests = false;
  glShown();
  fitAll(); // the window may have another size now
}
document.addEventListener("visibilitychange", sightChanged);
// xterm notices only after the next frame that a terminal came into view and would show an old picture until then.
// Told at once, it draws in the same frame. The names belong to xterm's inside: without them it is just that frame late.
function setShown(t, on) {
  if (t.el.classList.contains("on") === on) return;
  t.el.classList.toggle("on", on);
  const render = t.term._core && t.term._core._renderService;
  if (render && render._handleIntersectionChange) render._handleIntersectionChange({ isIntersecting: on });
}
function activate(t) {
  if (!t) return;
  if (active && active !== t) active.leftAt = Date.now();
  if (active && active !== t && typeof V !== "undefined")
    active.vs = { path: V.path, tabs: V.tabs.slice(), row: V.row };
  const vsw = active !== t;
  if (vsw) exLeave(active);
  active = t;
  if (vsw) panelSize.explorer(); // before the viewer, whose room depends on it
  if (vsw && typeof V !== "undefined") restoreView(t);
  if (vsw) exEnter(t);
  if (typeof V !== "undefined" && V.path === CHATP) startChat();
  store.set("active", t.id);
  drawShots();
  drawCtx();
  if (t.kind === "claude") J({ t: "usage", id: t.id, cwd: t.cwd, ttl: t.title || "" });
  tabs.forEach(x => setShown(x, x === t));
  if (window.agentSeen) agentSeen(t);
  t.busy = t.av === "working";
  t.done = false;
  t.burst = 0;
  refreshTab(t);
  drawStatus();
  glShown();
  fitTab(t);
  if (!inDialog()) termFocus(t);
  if (NARROW()) {
    showSide = false;
    applyLayout();
  }
}
// A hidden session takes the size of the one on screen. Measured by itself it could get other columns, because the two
// renderers have slightly different letter widths, and its program would be resized for nothing.
function sizeTab(t) {
  if (glRests && !t.gl && t.el.classList.contains("on")) return; // measured when the window is seen again
  const alone = x => !x.view && x.el.classList.contains("on") && (x.gl || glRests || CFG.engine.renderer !== "webgl");
  const shown = !t.view && !t.el.classList.contains("on") && tabs.find(alone);
  try {
    if (shown) t.term.resize(shown.term.cols, shown.term.rows);
    else t.fit.fit();
  } catch (e) {
    // no size yet: the next resize sets it
  }
}
function fitTab(t) {
  t.quietUntil = performance.now() + 2000;
  sizeTab(t);
}
function fitAll() {
  const isShown = t => t.el.classList.contains("on");
  tabs.filter(isShown).forEach(fitTab); // first, the others may take their size
  tabs.filter(t => !isShown(t)).forEach(fitTab);
}
function closeTab(t) {
  dropHold(t);
  setTimeout(saveTabs, 50);
  const i = tabs.indexOf(t);
  if (i < 0) return;
  clearTimeout(t.attnT);
  clearTimeout(t.ftimer);
  if (t.machine) Machines.send("close", { id: t.id });
  else J({ t: "close", id: t.id });
  tabs.splice(i, 1);
  delete byId[t.id];
  forgetAlerts(t.id);
  if (wheelTab === t) wheelTab = null;
  if (t.machine) Machines.closed(t);
  t.el.remove();
  try {
    t.term.dispose();
  } catch (e) {
    // its surface is gone already
  }
  if (!tabs.length) {
    savedTabs = "";
    J({ t: "savetabs", list: [] });
    return J({ t: "quit" });
  }
  if (active === t) activate(tabs[Math.min(i, tabs.length - 1)]);
  else drawCards();
}
// the next or previous session in the order of the list
function cycle(d) {
  if (tabs.length < 2) return;
  const L = window.ListView ? ListView.order() : tabs;
  activate(L[(L.indexOf(active) + d + L.length) % L.length]);
}
function rename(t) {
  ask("Rename session", t.custom ? t.name : tabTitle(t), v => {
    t.name = v.trim();
    t.custom = !!t.name;
    J({ t: "meta", id: t.id, name: t.name });
    refreshTab(t);
    sessionRenamed(t);
  });
}
function send(text) {
  if (!active) return;
  post("I" + active.id + "\n" + text);
  termFocus();
}

// drawCards and cardMenu are in tabs.js, plusMenu in launchers.js, startChat in feed.js. The empty one is for settings.js, which
// applies the settings once while the page loads, before tabs.js
var drawCards = () => {};
$("#tq").addEventListener("input", () => drawCards());
$("#bNew").onclick = e => plusMenu(e.currentTarget);

function setKind(t, k) {
  if (t.kind === k) return;
  t.kind = k;
  refreshTab(t);
  if (t === active && k === "claude") J({ t: "usage", id: t.id, cwd: t.cwd, ttl: t.title || "" });
  drawCtx();
}
function onKinds(o) {
  // a Codex conversation changed: the program adds it when the tabs are sent, so they are sent again
  if (o.resave) ((savedTabs = ""), saveTabs());
  if (window.agentKinds) agentKinds(o);
  const set = new Set(o.ids || []);
  for (const t of tabs) {
    if (set.has(t.id)) {
      t.claudeSeen = true;
      t.claudeMissed = 0;
      if (t.kind !== "claude") setKind(t, "claude");
    } else if (t.kind === "claude" && !t.machine && !t.ended && window.claudeGone && claudeGone(t)) {
      t.title = "";
      t.claudeSeen = false;
      setKind(t, "shell");
    }
  }
}
// which program runs in each session. Every second time without focus: the answers count for 15 s (needsyou.js)
let kindsTurn = 0;
setInterval(() => {
  if (++kindsTurn % 2 && !document.hasFocus()) return;
  if (tabs.some(t => !t.machine && !t.ended)) J({ t: "kinds", names: window.agentNames ? agentNames() : [] });
}, 4000);
// Messages wait until the fonts are there: a terminal measures its letters once, when it opens.
let fontsOk = false;
const backlog = [];
Promise.all([document.fonts.load('14px "JetBrains Mono"'), document.fonts.load('13px "Inter"')])
  .catch(() => {})
  .then(() => {
    fontsOk = true;
    backlog.splice(0).forEach(handle);
  });
host.addEventListener("message", e => {
  if (typeof e.data !== "string") return;
  fontsOk ? handle(e.data) : backlog.push(e.data);
});

// "O" = output, "Y" = output from before that is shown again, "Z" = the end of that; the rest is JSON
function handle(m) {
  const c = m[0];
  if (c === "O" || c === "Y") {
    const nl = m.indexOf("\n"),
      id = +m.slice(1, nl),
      t = byId[id];
    if (!t) return;
    const data = m.slice(nl + 1);
    seeSymbols(data);
    if (c === "O" && SCROLLFIX.hold && ScrollHold.shouldHold(performance.now(), wheelAt, t.hq, holdPass(t))) {
      // the wheel moves: holdTick writes it later
      const first = !t.hq;
      t.hq = ScrollHold.push(t.hq, data, performance.now());
      if (!holdT) holdT = setInterval(holdTick, 50);
      noteOutput(t, data.length);
      if (!t.machine) scanFiles(t, data);
      if (first && window.uiAgentPush) uiAgentPush(t); // the program must know at once that this screen is not up to date
      return;
    }
    flushHold(t); // held output goes first, so the order never changes
    if (c === "O") {
      t._pend = (t._pend || 0) + 1; // written, but not yet read by the terminal
      t.term.write(data, () => {
        t._pend--;
        post("A" + id + "\n" + data.length);
      });
      noteOutput(t, data.length);
      if (!t.machine) scanFiles(t, data);
      scanAttention(t, data);
    } else t.term.write(data);
    return;
  }
  if (c === "Z") {
    const t = byId[+m.slice(1, m.indexOf("\n"))];
    if (t) {
      flushHold(t);
      t.replay = false;
      t.term.scrollToBottom();
      if (t.overCode !== undefined) {
        // it ended while no page showed it: now that the history is in, say so as for one that ends now
        route({ t: "exit", id: t.id, code: t.overCode, quiet: true });
        delete t.overCode;
      }
      t.term.write("", () => {
        t._replaying = false;
        if (!t.ended) checkAttention(t); // it may have been waiting for an answer all along
      });
    }
    return;
  }
  if (c === "{") {
    let o;
    try {
      o = JSON.parse(m);
    } catch (x) {
      return;
    }
    route(o);
  }
}

// The window lost its session host and connected again. Sessions the host still has are re-attached (screen cleared
// first so the replayed history is not shown twice). Sessions it no longer has (the host had stopped) are started again
// in the same tab and folder, the way Chilli restores tabs at start-up; Claude sessions resume their conversation.
function onHostBack(list, saved) {
  const alive = new Set(list.filter(s => s.alive).map(s => s.id)),
    over = new Map(list.filter(s => !s.alive).map(s => [s.id, s.code]));
  let again = 0,
    back = 0;
  for (const s of list) if (!byId[s.id]) J({ t: "close", id: s.id });
  for (const t of [...tabs]) {
    if (t.machine) continue;
    // its end was not heard of: the host still has what it printed, so it is shown, not started again
    const missed = over.has(t.id) && !t.ended;
    if (missed && CFG.closeOnExit && over.get(t.id) === 0) {
      closeTab(t);
      continue;
    }
    if (missed) markOver(t, over.get(t.id));
    const attach = alive.has(t.id) || missed;
    if (attach)
      t.hq = null; // held output comes again with the history
    else flushHold(t, true);
    if (attach) {
      try {
        t.term.reset();
      } catch (e) {
        // the history is then drawn below the old text
      }
      t.replay = t._replaying = true;
      if (window.uiAgentPush) uiAgentPush(t); // nothing is known about this screen until it is drawn again
      J({ t: "attach", id: t.id, cols: t.term.cols, rows: t.term.rows });
      back++;
      continue;
    }
    if (t.ended) continue;
    const sv = saved.find(x => x.id === t.id) || {};
    t.term.write("\r\n\x1b[2m[Chilli's background part restarted: starting this session again]\x1b[0m\r\n");
    J({
      t: "new",
      id: t.id,
      kind: t.kind,
      cwd: isLocalDrivePath(t.cwd) ? t.cwd : "",
      cols: t.term.cols,
      rows: t.term.rows,
      cmd: "",
      args: t.kind === "claude" && sv.sid ? "--resume " + sv.sid : "",
      name: t.name || "",
      restart: true,
      local: t.local ? true : undefined,
    });
    again++;
  }
  toast(
    again
      ? "Chilli's background part restarted: " +
          again +
          " session" +
          (again > 1 ? "s" : "") +
          " started again" +
          (back ? ", " + back + " reconnected" : "")
      : "Reconnected. Your sessions kept running.",
  );
}
// a session that ended without this page hearing of it; its history is on the way, the line about the end follows it
function markOver(t, code) {
  t.ended = true;
  t.code = t.overCode = code;
}
function showReport(text) {
  const box = make("textarea", "report");
  box.readOnly = true;
  box.value = text;
  box.setAttribute("aria-label", "Problem report");
  showDialog(
    "Problem report",
    [make("p", "", "Nothing is sent. Copy it and paste it where you report the problem."), box],
    [["Close"], ["Copy", "go"]],
    1,
    i => {
      if (i !== 1) return;
      J({ t: "copy", text });
      toast("Report copied", "ok");
    },
  );
}
function route(o) {
  switch (o.t) {
    case "report":
      showReport(o.text || "");
      break;
    case "config": {
      const c = merge(DEFAULTS, o.cfg);
      Os.fixKeys(c.keys);
      CFG = prefMerge(c);
      OSBUILD = o.os || 0;
      window.APPVER = o.ver || "";
      HOME = o.home || HOME;
      applyConfig();
      window.browserSync && browserSync();
      break;
    }
    case "sessions": {
      // the window connects to sessions that kept running while the window was closed
      const list = (o.list || []).sort((a, b) => a.id - b.id);
      let any = false;
      // a page that was loaded again while reconnecting has no tabs yet: it takes the list like a new window
      if (o.reconnect && tabs.length) {
        onHostBack(list, o.saved || []);
        break;
      }
      for (const s of list) {
        if (byId[s.id]) continue;
        // one that ended well is not kept; one that failed, or every one without "closeOnExit", is shown with its output
        if (!s.alive && CFG.closeOnExit && s.code === 0) {
          J({ t: "close", id: s.id });
          continue;
        }
        any = true;
        const t = newTab(s.kind, {
          id: s.id,
          cwd: isLocalDrivePath(s.cwd) ? s.cwd : "",
          name: s.name,
          hard: !!((o.saved || []).find(x => x.id === s.id) || {}).hard,
          restore: true,
          background: true,
          local: (o.saved || []).some(x => x.id === s.id && x.local === true),
          skipInfo: s.skip || (s.dirs && s.dirs.length) ? { skip: s.skip === true, dirs: s.dirs } : null,
        });
        if (!s.alive) markOver(t, s.code);
      }
      if (!tabs.length && Array.isArray(o.saved) && o.saved.length) {
        // the session host was restarted (update, crash, reboot): reopen the saved tabs, Claude ones resume their conversation
        for (const s of o.saved) {
          newTab(s.kind, {
            id: s.id,
            cwd: isLocalDrivePath(s.cwd) ? s.cwd : "",
            name: s.name,
            hard: s.hard,
            args: s.sid ? "--resume " + s.sid : "",
            background: true,
            local: s.local === true,
          });
          any = true;
        }
      }
      tabsReady = true;
      const want = store.get("active", 0);
      activate(byId[want] || tabs[tabs.length - 1]);
      // nothing was left running (PC restart, or the session host stopped): say so once, and leave it up long enough to read
      if (any && !list.some(s => s.alive)) {
        toast("Your sessions are back in their folders. Anything that was running in them has ended.", "ok");
        clearTimeout(toast.t);
        toast.t = setTimeout(() => $("#toast").classList.remove("on"), 12000);
      } else if (any) toast("Restored " + tabs.length + " session" + (tabs.length > 1 ? "s" : ""));
      break;
    }
    case "newTab":
      if (o.initial && tabs.length) break;
      newTab(o.kind, { cwd: o.cwd, name: o.name, args: o.args, handed: o.handed });
      break;
    case "started": {
      const t = byId[o.id];
      if (t && window.markLauncherSession) markLauncherSession(t, { skip: o.skip === true, dirs: o.dirs });
      if (t && !t.cwd) {
        t.cwd = o.cwd;
        J({ t: "meta", id: t.id, cwd: t.cwd });
        refreshTab(t);
      }
      break;
    }
    case "exit": {
      const t = byId[o.id];
      if (!t) break;
      flushHold(t);
      if (o.error) t.term.write("\r\n\x1b[31m" + o.error + "\x1b[0m\r\n");
      if (CFG.closeOnExit && o.code === 0) closeTab(t);
      else {
        t.ended = true;
        t.code = o.code;
        t.endAt = Date.now();
        t.asking = t.busy = false;
        if (window.agentEnded) agentEnded(t);
        t.term.write("\r\n\x1b[2m[process exited with code " + o.code + " - press Enter to close]\x1b[0m");
        if (!o.quiet) notify("exit", t, "Exit code " + o.code);
      }
      break;
    }
    case "mem":
      onMem(o);
      break;
    case "memdetail":
      onMemDetail(o);
      break;
    case "shellmenu":
      onShellMenu(o);
      break;
    case "lowmem":
      onLowMem(o);
      break;
    case "defTerm":
      onDefaultTerminal(o);
      break;
    case "windowAway":
      windowAway = !!o.away;
      sightChanged();
      break;
    case "memtrimmed":
      onMemTrimmed();
      break;
    case "kinds":
      onKinds(o);
      break;
    case "onDisk":
      onDisk(o);
      break;
    case "exists":
      onExists(o);
      break;
    case "paste": {
      const t = byId[o.id];
      if (t && o.text && o.box && t === active && $("#rich").classList.contains("on")) {
        const b = $("#rt");
        b.setRangeText(
          (/\S$/.test(b.value.slice(0, b.selectionStart)) ? " " : "") + o.text,
          b.selectionStart,
          b.selectionEnd,
          "end",
        );
        b.focus();
        break;
      }
      if (t && o.text) guardedPaste(t, o.text);
      break;
    }
    case "ls": {
      // a machine that is not connected: the explorer shows a button to connect
      if (o.kind === "ask") {
        if (o.path === EX.root || (EX.root && o.path.startsWith(EX.root))) {
          EX.root = "";
          exRender();
        }
        break;
      }
      if (window.Gallery) Gallery.listed(o);
      const j = JSON.stringify(o.items),
        same = EX.cache[o.path] && EX.sig[o.path] === j;
      EX.sig[o.path] = j;
      EX.cache[o.path] = o.items;
      EX.err[o.path] = o.error || "";
      EX.more[o.path] = !!o.more;
      if (o.kind === "changed") Machines.fail(MPath.parse(o.path).mid, o);
      if (!same || o.error) {
        exRender();
        if (EX.panel !== "search" && EX.root) exGit();
      }
      break;
    }
    case "git":
      onGitState(o);
      break;
    case "search":
      if (o.rid === palRid) {
        palFiles = o.items.slice(0, 30).map(it => ({
          label: it.p,
          hint: it.d ? "folder" : "file",
          kind: "Files",
          fn: () => openFile(joinP(exRoot(), it.p)),
        }));
        drawPal();
      } else if (EX.sRid === undefined || o.rid === EX.sRid) {
        EX.res = o.items;
        if (EX.panel === "search") {
          const keep = $("#fsq");
          const v = keep ? keep.value : "";
          exRender();
          const n = $("#fsq");
          if (n) {
            n.value = v;
            n.focus();
          }
        }
      }
      break;
    case "file":
      // a folder never stays a tab of the viewer
      if (o.rid === V.rid && o.kind === "dir") {
        folderFromViewer(o.path);
        break;
      }
      if (o.rid === V.rid)
        showFile(o).then(() => {
          if (o.part && o.rid === V.rid) partBanner(o);
        });
      break;
    case "thumb":
      onThumb(o);
      break;
    case "focusTab": {
      const t = byId[o.id];
      if (t) activate(t);
      break;
    }
    case "codexUsage":
      onCodexUsage(o);
      break;
    case "usage":
      onUsage(o);
      break;
    case "toast":
      toast(o.text);
      break;
    case "action":
      run(o.name);
      break;
    case "saved":
      if (window.Edit) Edit.onSaved(o);
      break;
    case "watching":
      onWatching(o);
      break;
    case "watchErr":
      (EX.poll = EX.poll || new Set()).add((EX.want || []).find(p => lowP(p) === lowP(o.path)) || o.path);
      break;
    case "confirmQuit": {
      const all = !!o.all,
        dirty = window.Edit ? Edit.dirtyPaths() : [];
      const quit = () => J({ t: all ? "quitAll" : "quit", force: true });
      const machines = () =>
        o.mach
          ? choose(
              "End work on a machine?",
              "A session on a machine without tmux is open. Closing Chilli ends what runs in it.",
              [
                ["Cancel", null],
                ["Close Chilli", "danger", quit],
              ],
            )
          : quit();
      const go = () =>
        o.notes
          ? choose(
              "A note is not saved yet",
              "The disk does not take it: it may be full. Cancel, make room or copy the note, and Chilli saves it by itself.",
              [
                ["Cancel", null],
                ["Close anyway", "danger", machines],
              ],
            )
          : machines();
      if (!dirty.length) {
        go();
        break;
      }
      askUnsaved(dirty, go);
      break;
    }
  }
}

let fitTimer = 0;
new ResizeObserver(() => {
  clearTimeout(fitTimer);
  fitTimer = setTimeout(fitAll, 40);
}).observe(termsEl);
addEventListener("resize", () => {
  $("#body").classList.toggle("narrow", NARROW());
  refitView();
});
termsEl.addEventListener("mousedown", () => setTimeout(() => active && termFocus(), 0));
addEventListener("focus", () => {
  if (active && !inDialog()) termFocus();
  // coming back to the window never connects to a machine by itself
  if (showExp && !MPath.is(exRoot())) exReload();
});
