// The small part of the split view that is always there: shortcuts, commands and menu entries. It loads panetree.js, panes.js and
// panes.css at the first split, at the first drag of a session over the terminal, or when saved sessions had a split.
(function () {
  "use strict";
  // Any of them can be changed in config.json "keys". Moving the focus has two sets, because some graphics drivers turn the screen with
  // Ctrl+Alt+arrows.
  const PK = {
    splitRight: "ctrl+shift+d",
    splitDown: "ctrl+shift+o",
    paneZoom: "ctrl+shift+z",
    paneFocusLeft: "alt+shift+arrowleft",
    paneFocusRight: "alt+shift+arrowright",
    paneFocusUp: "alt+shift+arrowup",
    paneFocusDown: "alt+shift+arrowdown",
    paneFocusLeftAlt: "ctrl+alt+arrowleft",
    paneFocusRightAlt: "ctrl+alt+arrowright",
    paneFocusUpAlt: "ctrl+alt+arrowup",
    paneFocusDownAlt: "ctrl+alt+arrowdown",
    paneResizeLeft: "ctrl+alt+shift+arrowleft",
    paneResizeRight: "ctrl+alt+shift+arrowright",
    paneResizeUp: "ctrl+alt+shift+arrowup",
    paneResizeDown: "ctrl+alt+shift+arrowdown",
  };
  for (const k in PK) {
    if (!(k in DEFAULTS.keys)) DEFAULTS.keys[k] = PK[k];
    if (CFG.keys && !(k in CFG.keys)) CFG.keys[k] = PK[k];
  }
  Os.fixKeys(DEFAULTS.keys, CFG.keys);

  let P = null,
    loading = null,
    pending = null;
  // fn gets the Panes API
  function withPanes(fn) {
    if (P) {
      fn && fn(P);
      return Promise.resolve(P);
    }
    if (!loading)
      loading = (window.PaneTree ? Promise.resolve() : loadScript("panetree.js"))
        .then(() => loadScript("panes.js"))
        .then(() => {
          P = window.Panes;
          if (pending) {
            const s = pending;
            pending = null;
            P.restore(s);
          }
          return P;
        })
        .catch(e => {
          loading = null;
          toast("Split panes could not load: " + e);
          throw e;
        });
    return loading.then(p => {
      fn && fn(p);
      return p;
    });
  }
  window.withPanes = withPanes;
  // the saved split is kept also while the split code has not loaded yet
  window.panesFor = t =>
    P ? P.saveFor(t) : (pending && (pending.find(s => s && s.id === t.id && s.panes) || {}).panes) || undefined;

  const isPane = a => typeof a === "string" && /^(split|pane)[A-Z]/.test(a);
  // outside a split these keys go to the program
  const paneOnly = a => typeof a === "string" && /^pane(Focus|Resize|Zoom)/.test(a);
  const noView = () => !(active && active.view);
  const run0 = window.run;
  window.run = function (a) {
    if (isPane(a)) {
      if (paneOnly(a) && noView()) return;
      withPanes(p => p.action(a));
      return;
    }
    return run0.apply(this, arguments);
  };
  const kh0 = window.keyHandler;
  window.keyHandler = function (t, ev) {
    if (ev.type === "keydown" && paneOnly(KEYMAP[combo(ev)]) && noView()) return true;
    return kh0.apply(this, arguments);
  };

  // at the start and after the session host came back
  const route0 = window.route;
  window.route = function (o) {
    const r = route0.apply(this, arguments);
    if (o && o.t === "sessions" && !o.reconnect && Array.isArray(o.saved) && o.saved.some(s => s && s.panes)) {
      if (P) P.restore(o.saved);
      else {
        pending = o.saved;
        withPanes();
      }
    }
    return r;
  };

  const inSplit = () => !!(active && active.view);
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    const A = (label, hint, a) => L.push({ label, hint, fn: () => run(a) });
    const K = CFG.keys;
    A("Split right", K.splitRight, "splitRight");
    A("Split down", K.splitDown, "splitDown");
    L.push({
      label: "Split right: new Claude session here",
      hint: "same folder",
      fn: () => withPanes(p => p.split("right", "claude")),
    });
    L.push({
      label: "Split right: new shell here",
      hint: "same folder",
      fn: () => withPanes(p => p.split("right", "shell")),
    });
    if (active && active.cwd)
      L.push({
        label: "Open the sessions in this folder as splits",
        hint: short(active.cwd),
        fn: () => withPanes(p => p.openFolder(active)),
      });
    if (inSplit()) {
      A(active.view.zoom ? "Restore all panes" : "Zoom this pane", K.paneZoom, "paneZoom");
      L.push({ label: "Equalize panes", hint: "same size", fn: () => withPanes(p => p.equalize()) });
      L.push({
        label: "Move this pane out of the split",
        hint: "keeps the session",
        fn: () => withPanes(p => p.popOut(active)),
      });
      L.push({
        label: "Close splits (keep the sessions)",
        hint: "",
        fn: () => withPanes(p => p.dissolve(active.view)),
      });
      L.push({ label: "Close this pane", hint: CFG.keys.closeTab, fn: () => run("closeTab") });
    }
    return L;
  };

  // the menu of a session: before "Close session"
  const card0 = window.cardMenu;
  window.cardMenu = function (e, t) {
    card0.apply(this, arguments);
    const m = $("#menu"),
      last = m.lastElementChild;
    const add = (l, fn, icon) => {
      const d = document.createElement("div");
      d.textContent = l;
      if (icon) d.dataset.icon = icon;
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.insertBefore(d, last);
    };
    if (active && t !== active && !(t.view && t.view === active.view))
      add("Split with the current session", () => withPanes(p => p.addTo(active, t, "right")), "grid");
    if (t.cwd && tabs.filter(x => x.cwd && x.cwd.toLowerCase() === t.cwd.toLowerCase()).length > 1)
      add("Open the sessions in this folder as splits", () => withPanes(p => p.openFolder(t)), "grid");
    if (t.view) {
      add("Move out of the split", () => withPanes(p => p.popOut(t)), "minus");
      add("Close splits (keep the sessions)", () => withPanes(p => p.dissolve(t.view)), "minus");
    }
    if (last && m.children.length > 1) {
      const s = document.createElement("div");
      s.className = "msep";
      m.insertBefore(s, last);
    }
    m.style.top = Math.max(4, Math.min(parseFloat(m.style.top) || 0, innerHeight - m.offsetHeight - 4)) + "px";
  };
  // the menu of a group (called by tabs.js)
  window.paneGroupMenu = function (m, g, members, add) {
    add("Open this group as splits", () => withPanes(p => p.openGroup(members)));
    if (members.some(t => t.view))
      add("Close splits", () => withPanes(p => members.forEach(t => t.view && p.dissolve(t.view))));
  };

  // the drop places need the split code
  const main = $("#main");
  main.addEventListener("dragenter", e => {
    const ty = e.dataTransfer && Array.from(e.dataTransfer.types || []);
    if (ty && ty.includes("text/x-chilli-tab") && !P) withPanes();
  });
})();
