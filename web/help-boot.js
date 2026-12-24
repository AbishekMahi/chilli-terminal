// Help, the part that is always loaded: the ? button, F1, the palette entries, Settings > Help, the hints in empty lists and
// the start of the tour. The panel (help.js, help-data.js, help.css) loads when help is opened for the first time.
// Deep links: run("help:<entry id | category id | shortcuts | whatsnew | about>"), also Chilli.exe --action help:splits.
(function () {
  "use strict";
  const HK = { help: "f1" }; // the tests read this map
  const TOUR_DELAY_MS = 2500;
  if (!("help" in DEFAULTS.keys)) DEFAULTS.keys.help = HK.help;
  if (CFG.keys && !("help" in CFG.keys)) CFG.keys.help = HK.help;
  Os.fixKeys(DEFAULTS.keys, CFG.keys);

  let ready = null;
  function withHelp() {
    if (window.HelpPanel) return Promise.resolve(window.HelpPanel);
    if (!ready) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "help.css";
      document.head.appendChild(css);
      ready = loadScript("help-data.js")
        .then(() => (Os.mac ? loadScript("help-mac.js") : null))
        .then(() => loadScript("help.js"))
        .then(() => loadScript("tour.js"))
        .then(() => window.HelpPanel)
        .catch(e => {
          ready = null;
          toast("Help could not load: " + e);
          throw e;
        });
    }
    return ready;
  }
  window.withHelp = withHelp;
  function openHelp(where) {
    return withHelp()
      .then(P => P.open(where || ""))
      .catch(() => {});
  }
  window.openHelp = openHelp;
  const startTour = again =>
    withHelp()
      .then(P => P.tour(again))
      .catch(() => {}); // withHelp has told the user
  const helpOpen = () => !!(window.HelpPanel && HelpPanel.isOpen());
  const helpKey = () => keyName(CFG.keys.help || HK.help);

  // a full-screen program (htop, mc, vim: the terminal is on its alternate screen) keeps F1 for itself
  const altScreen = t => {
    try {
      return t.term.buffer.active.type === "alternate";
    } catch (e) {
      return false;
    }
  };
  const kh0 = window.keyHandler;
  window.keyHandler = function (t, ev) {
    if (ev.type === "keydown" && KEYMAP[combo(ev)] === "help" && t && altScreen(t)) return true;
    return kh0.apply(this, arguments);
  };
  const run0 = window.run;
  window.run = function (a) {
    if (a === "help") {
      if (helpOpen()) return HelpPanel.close();
      return openHelp();
    }
    if (typeof a === "string" && a.startsWith("help:")) return openHelp(a.slice(5));
    return run0.apply(this, arguments);
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({ label: "Help: features", hint: CFG.keys.help || "", fn: () => openHelp() });
    L.push({ label: "Help: shortcuts", hint: "cheat sheet", fn: () => openHelp("shortcuts") });
    L.push({ label: "Help: what's new", hint: "this version", fn: () => openHelp("whatsnew") });
    L.push({
      label: "Help: tour",
      hint: "learn by doing, 2 minutes",
      fn: () => startTour(true),
    });
    return L;
  };
  const close0 = window.closeOverlays;
  window.closeOverlays = function () {
    if (helpOpen()) HelpPanel.close(true);
    return close0.apply(this, arguments);
  };

  // ? button in the title bar, left of the bell
  const b = document.createElement("button");
  b.className = "ib";
  b.id = "bHelp";
  b.textContent = "?";
  b.style.cssText = "font:600 14px/1 Inter,'Segoe UI',sans-serif";
  const tip = () => {
    b.title = "Help (" + helpKey() + ")";
  };
  b.setAttribute("aria-label", "Help");
  tip();
  b.onclick = e => {
    e.stopPropagation();
    run("help");
  };
  b.onmouseenter = tip; // the shortcut may have changed
  const bell = $("#bBell");
  if (bell && bell.parentNode) bell.parentNode.insertBefore(b, bell);
  // In a narrow window the centred search icon would cover the ? button: hide the name and let the icon take a place in the row.
  const st = document.createElement("style");
  st.textContent =
    "@media (max-width:560px){#title .wm{display:none}#sbox{position:static;transform:none;flex:none;margin:0 2px}}";
  document.head.appendChild(st);

  // Settings > Help, and a button in Settings > About (settings.js calls helpAboutExtra)
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  settingsSections.splice(
    settingsSections.findIndex(s => s[0] === "keys"),
    0,
    ["help", "Help"],
  );
  const btn = (l, fn, go) => {
    const x = el("button", "pill" + (go ? " go" : ""), l);
    x.onclick = () => {
      window.closeOverlays();
      fn();
    };
    return x;
  };
  settingsPages.help = () => {
    const w = el("div");
    w.append(
      el("h3", "", "Help"),
      el(
        "p",
        "note",
        "Chilli Terminal. Every feature, what it does, how to use it, its shortcut and its setting, with a Try it button.",
      ),
    );
    const a = el("div", "acts");
    a.style.cssText = "display:flex;gap:8px;flex-wrap:wrap;margin:8px 0 14px";
    a.append(
      btn("Features & how to use  (" + helpKey() + ")", () => openHelp(), true),
      btn("Shortcuts", () => openHelp("shortcuts")),
      btn("What's new", () => openHelp("whatsnew")),
      btn("Replay the tour", () => startTour(true)),
    );
    w.append(
      a,
      el(
        "p",
        "note",
        osT(
          'Also: the ? button in the title bar, "Help: features" in the command palette, or Chilli.exe --action help:<topic>.',
        ),
      ),
    );
    return w;
  };
  window.helpAboutExtra = () => {
    const w = el("div");
    w.append(btn("Features & how to use", () => openHelp()));
    return w;
  };

  // empty states: palette "No matches" and the session filter's "No matching sessions" point at help
  const hint = () =>
    el("div", "pe", "Not sure where something is? Help: features (" + helpKey() + ") lists everything Chilli can do.");
  const drawPal0 = window.drawPal;
  window.drawPal = function () {
    const r = drawPal0.apply(this, arguments);
    const box = $("#pl"),
      e = box && box.querySelector(".pe");
    if (e && e.textContent === "No matches" && !palAsk) {
      const h = hint();
      h.id = "hHint";
      h.style.paddingTop = "0";
      h.style.cursor = "pointer";
      h.onclick = () => {
        window.closeOverlays();
        openHelp();
      };
      box.appendChild(h);
    }
    return r;
  };
  const cards0 = window.drawCards;
  window.drawCards = function () {
    const r = cards0.apply(this, arguments);
    const box = $("#cards"),
      n = box && box.querySelector(".note");
    if (n && /^No (matching )?sessions$/.test(n.textContent) && !box.querySelector(".hhint")) {
      const h = el("div", "note hhint", "Tip: press " + helpKey() + " for every feature and shortcut.");
      h.style.paddingTop = "0";
      box.insertBefore(h, n.nextSibling);
    }
    return r;
  };

  // first run: a short tour that can be skipped, once (help.tourDone remembers it)
  const route0 = window.route;
  window.route = function (o) {
    const r = route0.apply(this, arguments);
    if (o && o.t === "sessions" && !o.reconnect && !window.__helpTourChecked) {
      window.__helpTourChecked = true;
      setTimeout(() => {
        if (!(CFG.help && CFG.help.tourDone)) startTour(false);
      }, TOUR_DELAY_MS);
    }
    return r;
  };
})();
