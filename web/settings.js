// The Settings page, more themes, saved preferences, size (Ctrl + and -), zen mode, the right-click menu of the file explorer.
// Loaded after app.js. Preferences live in localStorage ("term.prefs") and sit on top of config.json, so the page never
// rewrites your config file.
(function () {
  "use strict";
  /* ---------- more themes ---------- */
  function mk(bg, fg, acc, sel, a, b, acc2) {
    const n = ["black", "red", "green", "yellow", "blue", "magenta", "cyan", "white"],
      t = { background: bg, foreground: fg, cursor: acc, cursorAccent: bg, selectionBackground: sel };
    n.forEach((k, i) => {
      t[k] = a[i];
      t["bright" + k[0].toUpperCase() + k.slice(1)] = (b && b[i]) || shade(a[i], 0.22);
    });
    if (acc2) t.accent2 = acc2;
    return t;
  }
  Object.assign(THEMES, {
    midnight: mk(
      "#0b1020",
      "#dbe4ff",
      "#4cc9f0",
      "#1d2c55",
      ["#1a2238", "#ff6b81", "#7ee081", "#ffd479", "#5aa9ff", "#c792ea", "#4cc9f0", "#c8d3f5"],
      null,
      "#3a86ff",
    ),
    graphite: mk(
      "#121212",
      "#e4e4e4",
      "#7cc4ff",
      "#2d3a47",
      ["#2a2a2a", "#ff7b72", "#7ee787", "#e3b341", "#79c0ff", "#d2a8ff", "#56d4dd", "#d0d0d0"],
      null,
      "#4a90d9",
    ),
    dracula: mk(
      "#282a36",
      "#f8f8f2",
      "#bd93f9",
      "#44475a",
      ["#21222c", "#ff5555", "#50fa7b", "#f1fa8c", "#bd93f9", "#ff79c6", "#8be9fd", "#f8f8f2"],
      ["#6272a4", "#ff6e6e", "#69ff94", "#ffffa5", "#d6acff", "#ff92df", "#a4ffff", "#ffffff"],
      "#ff79c6",
    ),
    "tokyo-night": mk(
      "#1a1b26",
      "#c0caf5",
      "#7aa2f7",
      "#33467c",
      ["#15161e", "#f7768e", "#9ece6a", "#e0af68", "#7aa2f7", "#bb9af7", "#7dcfff", "#a9b1d6"],
      ["#414868", "#f7768e", "#9ece6a", "#e0af68", "#7aa2f7", "#bb9af7", "#7dcfff", "#c0caf5"],
      "#bb9af7",
    ),
    nord: mk(
      "#2e3440",
      "#d8dee9",
      "#88c0d0",
      "#434c5e",
      ["#3b4252", "#bf616a", "#a3be8c", "#ebcb8b", "#81a1c1", "#b48ead", "#88c0d0", "#e5e9f0"],
      ["#4c566a", "#bf616a", "#a3be8c", "#ebcb8b", "#81a1c1", "#b48ead", "#8fbcbb", "#eceff4"],
      "#5e81ac",
    ),
    gruvbox: mk(
      "#282828",
      "#ebdbb2",
      "#fe8019",
      "#504945",
      ["#282828", "#cc241d", "#98971a", "#d79921", "#458588", "#b16286", "#689d6a", "#a89984"],
      ["#928374", "#fb4934", "#b8bb26", "#fabd2f", "#83a598", "#d3869b", "#8ec07c", "#ebdbb2"],
      "#d65d0e",
    ),
    catppuccin: mk(
      "#1e1e2e",
      "#cdd6f4",
      "#cba6f7",
      "#45475a",
      ["#45475a", "#f38ba8", "#a6e3a1", "#f9e2af", "#89b4fa", "#f5c2e7", "#94e2d5", "#bac2de"],
      ["#585b70", "#f38ba8", "#a6e3a1", "#f9e2af", "#89b4fa", "#f5c2e7", "#94e2d5", "#a6adc8"],
      "#f38ba8",
    ),
    "rose-pine": mk(
      "#191724",
      "#e0def4",
      "#ebbcba",
      "#403d52",
      ["#26233a", "#eb6f92", "#9ccfd8", "#f6c177", "#31748f", "#c4a7e7", "#ebbcba", "#e0def4"],
      ["#6e6a86", "#eb6f92", "#9ccfd8", "#f6c177", "#31748f", "#c4a7e7", "#ebbcba", "#e0def4"],
      "#eb6f92",
    ),
    solarized: mk(
      "#002b36",
      "#93a1a1",
      "#2aa198",
      "#073642",
      ["#073642", "#dc322f", "#859900", "#b58900", "#268bd2", "#d33682", "#2aa198", "#eee8d5"],
      ["#586e75", "#cb4b16", "#93a1a1", "#839496", "#839496", "#6c71c4", "#93a1a1", "#fdf6e3"],
      "#268bd2",
    ),
    // the brand colours of docs/BRANDING.md
    chilli: mk(
      "#0B0D12",
      "#F6F1E9",
      "#FF8A00",
      "#3A1F14",
      ["#1A1F2B", "#FF4D4D", "#6CBF3F", "#FFB347", "#6FB0E8", "#D78BD9", "#5CC8C8", "#E6E1D9"],
      null,
      "#FF4D4D",
    ),
    matrix: mk(
      "#020a04",
      "#b6f5c1",
      "#33ff77",
      "#0f3d1c",
      ["#0a1a0e", "#ff5f56", "#33ff77", "#e6db74", "#4db8ff", "#c792ea", "#2de2c4", "#b6f5c1"],
      null,
      "#0fa84a",
    ),
  });
  const THEME_LABEL = {
    warm: "Chilli",
    chilli: "Chilli Brand",
    coal: "Coal",
    charcoal: "Charcoal",
    light: "Light",
    "gruvbox-dark": "Gruvbox (classic)",
    "solarized-dark": "Solarized (classic)",
    midnight: "Midnight",
    graphite: "Graphite",
    dracula: "Dracula",
    "tokyo-night": "Tokyo Night",
    nord: "Nord",
    gruvbox: "Gruvbox",
    catppuccin: "Catppuccin",
    "rose-pine": "Rosé Pine",
    solarized: "Solarized",
    matrix: "Matrix",
    clean: "Clean",
    neon: "Neon",
    paper: "Paper",
    forest: "Forest night",
    amber: "Retro amber",
    synthwave: "Synthwave",
    phosphor: "Phosphor",
    aurora: "Aurora",
  };

  window.themeLabel = n => THEME_LABEL[n] || n;
  // near-copies of Gruvbox and Solarized stay usable by id, but are listed only for the people who already use them
  const TWINS = ["gruvbox-dark", "solarized-dark"];
  window.themeList = () => {
    const now = curTheme();
    return Object.keys({ ...THEMES, ...(CFG.themes || {}) }).filter(n => !TWINS.includes(n) || n === now);
  };

  /* ---------- preferences on top of config.json ---------- */
  let BASE = null;
  const prefs = () => {
    const p = store.get("prefs", {});
    return p && typeof p === "object" && !Array.isArray(p) ? p : {};
  };
  const savePrefs = p => {
    if (window.StyleBoot) StyleBoot.note(prefs(), p); // for Undo
    store.set("prefs", p);
  };
  // the program starts the shells, so it is told the prompt style chosen here ("" = what config.json says)
  let sentPrompt = null;
  function sendPrompt() {
    const v = (prefs().prompt || {}).style || "";
    if (v !== sentPrompt) J({ t: "promptStyle", v: (sentPrompt = v) });
  }
  window.prefMerge = function (c) {
    BASE = c;
    sendPrompt();
    return merge(c, prefs());
  };
  window.prefTheme = function (t) {
    const p = prefs();
    if (p.accent) {
      t.cursor = p.accent;
      t.accent2 = shade(p.accent, -0.3);
    }
    return t;
  };
  function setPref(path, val) {
    const p = prefs();
    let o = p;
    const k = path.split(".");
    for (let i = 0; i < k.length - 1; i++) o = o[k[i]] = o[k[i]] || {};
    if (val === null || val === undefined) delete o[k[k.length - 1]];
    else o[k[k.length - 1]] = val;
    // a theme chosen by hand is meant to stay, so day and night stops
    if (path === "theme" && val && CFG.daynight && CFG.daynight.on) p.daynight = { ...p.daynight, on: false };
    savePrefs(p);
    reapply();
  }
  window.setPrefExt = setPref;
  // several preferences at once: the Style page and Undo
  window.prefsStore = {
    get: prefs,
    set: p => {
      savePrefs(p);
      reapply();
    },
  };
  function reapply() {
    sendPrompt(); // also after Undo and "Back to normal"
    if (BASE) CFG = merge(BASE, prefs());
    if (prefs().theme) themeName = null;
    applyConfig();
    applyPanelZoom();
    syncPanel();
  }
  function applyPanelZoom() {
    document.documentElement.style.setProperty("--pz", String(prefs().pz || 1));
  }
  /* ---------- Ctrl + / Ctrl - / Ctrl 0: terminal text, sessions panel, folders and file viewer scale together ---------- */
  window.bumpZoom = function (d) {
    const p = prefs();
    const size = (p.font && p.font.size) || CFG.font.size,
      pz = p.pz || 1;
    if (d === 0) {
      if (p.font) delete p.font.size;
      delete p.pz;
    } else {
      p.font = p.font || {};
      p.font.size = Math.max(9, Math.min(30, size + d));
      p.pz = Math.round(Math.max(0.7, Math.min(1.7, pz + d * 0.06)) * 100) / 100;
    }
    savePrefs(p);
    reapply();
    toast("Size " + Math.round((prefs().pz || 1) * 100) + "%  ·  text " + CFG.font.size + "px");
  };
  /* ---------- zen mode ---------- */
  let zen = null;
  window.toggleZen = function () {
    if (zen) {
      showSide = zen.s;
      showExp = zen.e;
      if (zen.v && V.tabs.length) $("#view").classList.add("on");
      zen = null;
      applyLayout();
      return;
    }
    zen = { s: showSide, e: showExp, v: $("#view").classList.contains("on") };
    showSide = false;
    showExp = false;
    $("#view").classList.remove("on");
    applyLayout();
  };
  /* ---------- explorer right-click menu ---------- */
  window.dragPath = function (r, full, isDir) {
    // a file on another machine has its own menu
    if (MPath.is(full)) {
      r.addEventListener("contextmenu", e => {
        e.preventDefault();
        e.stopPropagation();
        Machines.rowMenu(e, full, isDir);
      });
      return;
    }
    r.draggable = true;
    r.addEventListener("dragstart", e => {
      e.dataTransfer.setData("text/plain", Os.quote(full));
      e.dataTransfer.effectAllowed = "copy";
    });
    r.addEventListener("contextmenu", e => {
      e.preventDefault();
      e.stopPropagation();
      const dir = isDir ? full : dirOf(full);
      const here = add => {
        add("New Claude session here", () => newTab("claude", { cwd: dir }));
        add("New shell here", () => newTab("shell", { cwd: dir }));
      };
      if (!isDir) return fileMenu(e, full, here);
      const m = $("#menu");
      m.textContent = "";
      const add = (l, fn) => {
        const d = el("div", "", l);
        d.onclick = () => {
          m.classList.remove("on");
          fn();
        };
        m.appendChild(d);
      };
      here(add);
      add("Add path to session", () => {
        if (active) {
          active.term.paste(Os.quote(full) + " ");
          termFocus();
        }
      });
      add("Copy path", () => {
        navigator.clipboard.writeText(full);
        toast("Path copied", "ok");
      });
      add(osT("Show in Windows Explorer"), () => J({ t: "reveal", path: full }));
      m.style.bottom = "";
      m.style.left = Math.min(e.clientX, innerWidth - 240) + "px";
      m.style.top = Math.max(4, Math.min(e.clientY, innerHeight - 200)) + "px";
      m.classList.add("on");
    });
  };

  /* ---------- settings page ---------- */
  let panel = null,
    nav = "appearance",
    onTop = false;
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt !== undefined) e.textContent = txt;
    return e;
  };
  function row(label, desc, ctrl) {
    const r = el("div", "sr"),
      t = el("div", "stx");
    t.append(el("b", "", label));
    if (desc) t.append(el("small", "", desc));
    r.append(t, ctrl);
    const c = ctrl.matches("button.tg,select") ? ctrl : ctrl.querySelector && ctrl.querySelector("input");
    if (c) c.setAttribute("aria-label", label);
    return r;
  }
  function toggle(on, fn) {
    const b = el("button", "tg" + (on ? " on" : ""));
    b.append(el("i"));
    b.setAttribute("role", "switch");
    b.setAttribute("aria-checked", String(!!on));
    b.onclick = () => {
      on = !on;
      b.classList.toggle("on", on);
      b.setAttribute("aria-checked", String(on));
      fn(on);
    };
    return b;
  }
  function slider(min, max, step, val, fmt, fn) {
    const w = el("div", "sl"),
      i = document.createElement("input");
    i.type = "range";
    i.min = min;
    i.max = max;
    i.step = step;
    i.value = val;
    const o = el("span", "", fmt(val));
    i.oninput = () => {
      o.textContent = fmt(+i.value);
    };
    i.onchange = () => fn(+i.value);
    w.append(i, o);
    return w;
  }
  function select(opts, val, fn) {
    const s = document.createElement("select");
    for (const [v, l] of opts) {
      const o = document.createElement("option");
      o.value = v;
      o.textContent = l;
      if (String(v) === String(val)) o.selected = true;
      s.appendChild(o);
    }
    s.onchange = () => fn(s.value);
    return s;
  }
  (window.styleSections || (window.styleSections = [])).push({
    title: "Prompt",
    build: into =>
      into.append(
        row(
          "Prompt style",
          "For new shells: folder, git branch and last result. A prompt you set up yourself stays as it is",
          select(
            [
              ["arrows", "Arrows (default)"],
              ["blocks", "Blocks"],
              ["twolines", "Two lines"],
              ["clean", "Clean"],
              ["off", "Off: the plain prompt of the system"],
            ],
            (CFG.prompt && CFG.prompt.style) || "arrows",
            v => setPref("prompt.style", v),
          ),
        ),
      ),
  });
  const SECTIONS = [
    ["appearance", "Appearance"],
    ["terminal", "Terminal"],
    ["layout", "Layout & size"],
    ["notify", "Notifications"],
    ["keys", "Shortcuts"],
    ["about", "About"],
  ];
  // what a newcomer needs first, in this order; every other page (also ones added by other scripts) goes under "More"
  const MAIN = ["appearance", "terminal", "layout", "notify", "launch", "machines", "keys", "updates", "about"];
  const mainPages = () => MAIN.map(k => SECTIONS.find(s => s[0] === k)).filter(Boolean),
    advancedPages = () => SECTIONS.filter(s => !MAIN.includes(s[0]));
  // the rarely used rows of a page, folded; it stays open while the page is drawn again
  const unfolded = new Set();
  function more(into, title = "More options") {
    const d = el("details", "smore"),
      key = nav + title;
    d.open = unfolded.has(key);
    d.ontoggle = () => (d.open ? unfolded.add(key) : unfolded.delete(key));
    d.append(el("summary", "", title));
    into.append(d);
    return d;
  }
  /* search: the rows of every page by their words. Pages that ask the network or another computer when they open are found by name. */
  const NAMES_ONLY = ["updates", "remote", "machines"],
    WORDS = {
      updates: "version download release new",
      remote: "phone mobile password code access",
      machines: "ssh server remote computer",
      keys: "keyboard shortcut key",
      about: "version report reset config.json licence",
      help: "tips guide tour",
      launch: "agent start command account",
      git: "repository trust",
      system: "finder explorer agent default terminal permission",
    };
  let index = null,
    query = "",
    moreOpen = false;
  function buildIndex() {
    const was = nav,
      out = [];
    for (const [k, title] of [...mainPages(), ...advancedPages()]) {
      out.push({ k, title, label: title, desc: "", words: WORDS[k] || "" });
      if (NAMES_ONLY.includes(k)) continue;
      nav = k;
      try {
        for (const r of body().querySelectorAll(".sr")) {
          const b = r.querySelector("b"),
            d = r.querySelector("small");
          if (b) out.push({ k, title, label: b.textContent, desc: d ? d.textContent : "", words: "" });
        }
      } catch (e) {
        // a page that cannot be drawn now is still found by its name
      }
    }
    nav = was;
    return out;
  }
  function results() {
    const box = el("div", "sb sfound"),
      words = query.toLowerCase().split(/\s+/).filter(Boolean),
      hit = x => words.every(w => (x.label + " " + x.desc + " " + x.title + " " + x.words).toLowerCase().includes(w)),
      first = x => (x.label.toLowerCase().includes(words[0]) ? 0 : 1),
      found = (index || (index = buildIndex()))
        .filter(hit)
        .sort((a, b) => first(a) - first(b))
        .slice(0, 40);
    if (!found.length) box.append(el("p", "note", "Nothing found. Try another word."));
    for (const x of found) {
      const b = el("button", "sres"),
        t = el("span", "stx");
      t.append(el("b", "", x.label));
      if (x.desc) t.append(el("small", "", x.desc));
      b.append(t, el("span", "swhere", x.label === x.title ? "Page" : x.title));
      b.onclick = () => window.openSettings(x.k, x.label === x.title ? "" : x.label);
      box.append(b);
    }
    return box;
  }
  function showRow(label, quiet, tries = 20) {
    const r = [...panel.querySelectorAll(".sb .sr")].find(x => x.querySelector("b")?.textContent === label);
    if (!r) {
      // the script of the page may still be loading
      if (tries && panel.classList.contains("on")) setTimeout(() => showRow(label, quiet, tries - 1), 100);
      return;
    }
    for (let d = r.closest("details"); d; d = d.parentElement.closest("details")) d.open = true;
    r.scrollIntoView({ block: "center" });
    r.classList.add("hflash");
    setTimeout(() => r.classList.remove("hflash"), 2200);
    // opened by an agent: the next Enter or Space of the user must not press a switch they did not go to themselves
    if (quiet) return panel.querySelector(".sfind").focus({ preventScroll: true });
    const c = r.querySelector("button, select, input");
    if (c) c.focus({ preventScroll: true });
  }
  window.SettingsUi = { el, row, toggle, slider, select, more, close: () => close() };
  window.settingsRefresh = () => syncPanel();
  window.settingsSections = SECTIONS;
  window.settingsPages = {}; // other scripts add a page: settingsSections.splice(...) + settingsPages[key]=()=>element
  function curTheme() {
    return themeId((window.StyleBoot && StyleBoot.followed()) || prefs().theme || CFG.theme);
  }
  function body() {
    const b = el("div", "sb"),
      p = prefs();
    // the page title is already above
    if (window.settingsPages[nav]) {
      const pg = window.settingsPages[nav](),
        h = pg.querySelector("h3");
      b.append(pg);
      if (h && h === pg.firstElementChild && h.textContent === (SECTIONS.find(s => s[0] === nav) || [])[1]) h.remove();
      return b;
    }
    if (nav === "terminal") {
      b.append(
        row(
          "Text starts at",
          "Bottom grows upwards, as in a chat",
          select(
            [
              ["bottom", "Bottom (default)"],
              ["top", "Top"],
            ],
            CFG.textFrom === "top" ? "top" : "bottom",
            v => setPref("textFrom", v),
          ),
        ),
      );
      b.append(
        row(
          "Copy on select",
          "Selecting text copies it straight away",
          toggle(!!CFG.copyOnSelect, v => setPref("copyOnSelect", v)),
        ),
      );
      b.append(
        row(
          "Ask before closing a session",
          "Closing ends the program in it",
          toggle(!store.get("noConfirmClose", false), v => store.set("noConfirmClose", !v)),
        ),
      );
      b.append(
        row(
          "Close a session when its program ends",
          "",
          toggle(CFG.closeOnExit !== false, v => setPref("closeOnExit", v)),
        ),
      );
      const m = more(b);
      m.append(
        row(
          "History kept per session",
          "More lines use more memory",
          select(
            [
              [1000, "1,000 lines"],
              [5000, "5,000 lines"],
              [10000, "10,000 lines"],
              [25000, "25,000 lines"],
              [50000, "50,000 lines"],
            ],
            CFG.scrollback,
            v => setPref("scrollback", +v),
          ),
        ),
      );
      m.append(
        row(
          "Smooth wheel scrolling",
          "Off reacts fastest to the mouse wheel",
          select(
            [
              [0, "Off"],
              [80, "Smooth (default)"],
              [150, "Extra smooth"],
            ],
            CFG.smoothScrollMs == null ? 80 : CFG.smoothScrollMs,
            v => setPref("smoothScrollMs", +v),
          ),
        ),
      );
      m.append(
        row(
          "Ask before pasting several lines",
          "Some shells run each line at once",
          toggle(!store.get("noConfirmPaste", false), v => store.set("noConfirmPaste", !v)),
        ),
      );
      m.append(
        row(
          "Renderer",
          "How text is drawn. Light uses 40 to 90 MB less memory; Sharp draws lines and arrows exactly. Reopen the window to change open sessions",
          select(
            [
              ["webgl", "Sharp (default)"],
              ["dom", "Light"],
            ],
            CFG.engine && CFG.engine.renderer === "dom" ? "dom" : "webgl",
            v => setPref("engine.renderer", v),
          ),
        ),
      );
    } else if (nav === "layout") {
      b.append(
        row(
          "Where sessions are listed",
          "A panel at the side, or tabs above or below the terminal",
          select(
            [
              ["left", "Left panel (default)"],
              ["top", "Tabs on top"],
              ["bottom", "Tabs at the bottom"],
              ["right", "Right panel"],
            ],
            (window.tabPositions || []).includes(CFG.tabs && CFG.tabs.position) ? CFG.tabs.position : "left",
            v => setTabPosition(v),
          ),
        ),
      );
      const lv = k => select(ListView.OPT[k], ListView.get(k), v => ListView.set(k, v));
      b.append(row("Arrange sessions by", "Who needs you, the folder, or your own order and groups", lv("arrange")));
      b.append(row("Size of the session list", "Hexes is a narrow strip of coloured hexagons", lv("size")));
      b.append(
        row(
          "New sessions open as",
          "On their own, or next to the session you are in",
          select(
            [
              ["off", "On their own (default)"],
              ["right", "Split right"],
              ["down", "Split down"],
            ],
            ["right", "down"].includes(CFG.splits && CFG.splits.newSessionAsSplit)
              ? CFG.splits.newSessionAsSplit
              : "off",
            v => setPref("splits.newSessionAsSplit", v),
          ),
        ),
      );
      b.append(
        row(
          "Interface size",
          "Panels and file viewer. " +
            keyName(CFG.keys.zoomIn) +
            " and " +
            keyName(CFG.keys.zoomOut) +
            " also change the terminal text",
          slider(
            0.7,
            1.7,
            0.05,
            p.pz || 1,
            v => Math.round(v * 100) + "%",
            v => setPref("pz", v === 1 ? null : v),
          ),
        ),
      );
      const m = more(b);
      m.append(row("Second line of a session", "What it is doing, its folder, or nothing", lv("line")));
      m.append(
        row(
          "Sessions panel width",
          "Or drag its edge",
          slider(
            160,
            500,
            10,
            store.get("sw", 0) || (CFG.ui && CFG.ui.sidebarWidth) || 250,
            v => v + " px",
            v => {
              store.set("sw", v);
              applyLayout();
            },
          ),
        ),
      );
      m.append(
        row(
          "File explorer width",
          "Or drag its edge",
          slider(
            160,
            500,
            10,
            panelSize.get("ew") || (CFG.ui && CFG.ui.explorerWidth) || 250,
            v => v + " px",
            v => {
              panelSize.set("ew", v);
              applyLayout();
            },
          ),
        ),
      );
      m.append(
        row(
          "Always on top",
          "Keep Chilli above other windows",
          toggle(window.setTop ? !!window.__top : onTop, v => {
            onTop = v;
            if (window.setTop) setTop(v);
            else J({ t: "top", on: v });
          }),
        ),
      );
      m.append(
        row(
          "Zen mode",
          "Hide every panel. " + keyName(CFG.keys.zen || "ctrl+\\"),
          (() => {
            const x = el("button", "pill", "Toggle");
            x.onclick = () => {
              close();
              toggleZen();
            };
            return x;
          })(),
        ),
      );
    } else if (nav === "notify") {
      b.append(
        row(
          "Desktop pop-ups",
          osT("Windows alert when a background session finishes or needs you"),
          toggle(toastOn(), v => store.set("toast", v)),
        ),
      );
      b.append(
        row(
          "Tell me when a session finishes",
          "A session counts as finished when it stops printing",
          toggle(CFG.notifyOnIdle !== false, v => setPref("notifyOnIdle", v)),
        ),
      );
      b.append(
        row(
          "Finished after",
          "Seconds without new output",
          slider(
            2,
            30,
            1,
            CFG.idleSeconds || 4,
            v => v + " s",
            v => setPref("idleSeconds", v),
          ),
        ),
      );
      if (window.PageExtras) b.append(PageExtras.notifyPage());
    } else if (nav === "keys") {
      // the names come from the help data, so a shortcut is called the same here and in Help
      const l = el("div", "kl"),
        fill = H => {
          l.textContent = "";
          for (const [a, k] of Object.entries(CFG.keys)) {
            const r = el("div", "kr");
            r.append(el("span", "", (H && H.KEY_LABELS[a]) || a), el("kbd", "", k ? keyName(k) : "not set"));
            l.append(r);
          }
        };
      if (window.HelpData) fill(HelpData);
      else if (window.withHelp)
        withHelp()
          .then(() => fill(window.HelpData))
          .catch(() => fill(null));
      const all = el("button", "pill", "All shortcuts, also the fixed ones");
      all.onclick = () => {
        window.closeOverlays();
        openHelp("shortcuts");
      };
      const ac = el("div", "acts");
      ac.append(all);
      b.append(l, ac, el("p", "note", 'To change a shortcut, edit "keys" in config.json.'));
    } else {
      const logo = el("img");
      logo.src = "assets/logo-256.png";
      logo.alt = "Chilli Terminal logo";
      logo.width = logo.height = 56;
      logo.style.cssText = "display:block;margin:2px 0 8px";
      b.append(
        logo,
        el("h3", "", "Chilli Terminal"),
        el(
          "p",
          "note",
          osT(
            "A fast, light terminal for Windows that keeps your sessions running. Works with Claude Code and any other program that runs in a terminal.",
          ),
        ),
      );
      if (window.helpAboutExtra) b.append(helpAboutExtra());
      b.append(
        el("p", "note", (window.APPVER ? "Version " + APPVER + ". " : "") + "Made by Abishek Mahi. MIT licence."),
      );
      const x = el("button", "pill", "Open config.json");
      x.onclick = () => J({ t: "settings" });
      const y = el("button", "pill", "Reset appearance to defaults");
      y.onclick = () => {
        themeName = null;
        // your own themes and the looks of folders stay
        const { themes, folderLooks } = prefs();
        savePrefs({ themes, folderLooks });
        store.set("sw", 0);
        store.set("ew", 0);
        store.set("vw", 0);
        store.set("sizes", {});
        reapply();
        applyLayout();
        draw();
      };
      const z = el("div", "acts");
      const rep = el("button", "pill", "Problem report…");
      rep.onclick = () => J({ t: "report" });
      z.append(x, y, rep);
      b.append(
        z,
        el(
          "p",
          "note",
          "The report lists facts about Chilli and its last errors. You see it before you copy it, and nothing is sent.",
        ),
      );
    }
    return b;
  }
  function draw() {
    if (!panel) return;
    const n = panel.querySelector(".sn"),
      c = panel.querySelector(".sc");
    // the search field stays, so typing is not interrupted
    while (n.children.length > 1) n.lastChild.remove();
    c.textContent = "";
    if (!SECTIONS.some(s => s[0] === nav)) nav = "appearance";
    const link = ([k, l]) => {
      const b = el("button", "ni2" + (nav === k && !query ? " on" : ""), l);
      if (nav === k && !query) b.setAttribute("aria-current", "page");
      b.onclick = () => {
        nav = k;
        clearSearch();
        draw();
        const c = panel.querySelector(".ni2.on");
        if (c) c.focus();
      };
      n.append(b);
    };
    mainPages().forEach(link);
    const open = moreOpen || advancedPages().some(s => s[0] === nav),
      fold = el("button", "nadv", "More");
    fold.setAttribute("aria-expanded", String(open));
    fold.onclick = () => {
      moreOpen = fold.getAttribute("aria-expanded") !== "true";
      fold.setAttribute("aria-expanded", String(moreOpen));
    };
    n.append(fold);
    advancedPages().forEach(link); // hidden by the style sheet while "More" is closed
    const h = el("div", "sh");
    h.append(el("span", "", query ? "Search" : SECTIONS.find(s => s[0] === nav)[1]));
    const x = el("button", "ib");
    x.dataset.i = "close";
    x.innerHTML = svg("close");
    x.title = "Close settings (Esc)";
    x.setAttribute("aria-label", "Close settings");
    x.onclick = close;
    h.append(x);
    c.append(h, query ? results() : body());
    // narrow window: the chosen page stays in view
    requestAnimationFrame(() => {
      const on = n.querySelector(".on");
      if (on && n.scrollWidth > n.clientWidth) n.scrollLeft = on.offsetLeft - n.clientWidth / 2 + on.offsetWidth / 2;
    });
  }
  function clearSearch() {
    query = "";
    const i = panel && panel.querySelector(".sfind");
    if (i) i.value = "";
  }
  function syncPanel() {
    index = null;
    if (panel && panel.classList.contains("on")) {
      const sc = panel.querySelector(".sb");
      const top = sc ? sc.scrollTop : 0;
      draw();
      const nb = panel.querySelector(".sb");
      if (nb) nb.scrollTop = top;
    }
  }
  function close() {
    if (panel) panel.classList.remove("on");
    $("#veil").classList.remove("on");
    if (active) termFocus();
  }
  // row: the name of a setting to show on that page
  window.openSettings = function (sec, row, quiet) {
    if (typeof sec === "string" && sec) nav = sec;
    if (!panel) {
      panel = el("div");
      panel.id = "set";
      panel.setAttribute("role", "dialog");
      panel.setAttribute("aria-label", "Settings");
      panel.innerHTML = '<div class="sn"></div><div class="sc"></div>';
      const find = el("input", "sfind");
      find.type = "search";
      find.placeholder = "Search settings";
      find.setAttribute("aria-label", "Search settings");
      find.spellcheck = false;
      find.oninput = () => {
        query = find.value.trim();
        draw();
      };
      find.onkeydown = e => {
        if (e.key === "Enter") panel.querySelector(".sres")?.click();
      };
      panel.firstChild.append(find);
      document.body.appendChild(panel);
    }
    index = null;
    clearSearch();
    draw();
    $("#veil").classList.add("on");
    panel.classList.add("on");
    if (typeof row === "string" && row) showRow(row, quiet === true);
  };
  const oc = window.closeOverlays;
  window.closeOverlays = function () {
    if (panel) panel.classList.remove("on");
    oc();
  };
  document.addEventListener(
    "keydown",
    e => {
      if (e.key === "Escape" && panel && panel.classList.contains("on")) close();
    },
    true,
  );
  reapply();
  $("#veil").onclick = () => window.closeOverlays();
})();
