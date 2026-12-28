// Small additions to the page: search in a session (all matches, count, match case, whole word), always on top, "Open" in the
// notification list, the size of the terminal in the status bar, sessions started with chilli-cli. It wraps functions of
// app.js, and offers window.PageExtras (element helper, message routes, palette entries) to workspaces.js, remote.js and machines.
(function () {
  "use strict";
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt !== undefined) e.textContent = txt;
    return e;
  };

  /* ---------- find in terminal: every match highlighted, "n of N", match case, whole word ---------- */
  const fq0 = $("#fq");
  const fq = fq0.cloneNode(true);
  fq0.replaceWith(fq); // drops the listeners of app.js, which search without highlights
  const FOPT = { caseSensitive: false, wholeWord: false };
  const optBtn = (txt, title, key) => {
    const b = el("button", "fopt", txt);
    b.title = title;
    b.type = "button";
    b.setAttribute("aria-pressed", "false");
    b.onclick = () => {
      FOPT[key] = !FOPT[key];
      b.classList.toggle("on", FOPT[key]);
      b.setAttribute("aria-pressed", String(FOPT[key]));
      try {
        active && active.search.clearDecorations();
      } catch (e) {} // the addon caches results per search text: start over with the new option
      go(1, true);
      fq.focus();
    };
    return b;
  };
  const bCase = optBtn("Aa", "Match case", "caseSensitive"),
    bWord = optBtn("W", "Whole word", "wholeWord");
  const cnt = el("span", "fcnt", "");
  cnt.setAttribute("aria-live", "polite");
  fq.after(bCase, bWord, cnt);
  fq.setAttribute("aria-label", "Find in terminal");
  const DECO = {
    matchBackground: "#6b5524",
    matchBorder: "#a8873a",
    matchOverviewRuler: "#e5c07b",
    activeMatchBackground: "#ff9a55",
    activeMatchBorder: "#ffd2b0",
    activeMatchColorOverviewRuler: "#ff9a55",
  };
  function hook(t) {
    if (!t || !t.search || t.__fr) return;
    t.__fr = true;
    try {
      t.search.onDidChangeResults(r => {
        if (t !== active) return;
        showCount(r.resultIndex, r.resultCount);
      });
    } catch (e) {}
  }
  function showCount(i, n) {
    const q = fq.value;
    if (!q) {
      cnt.textContent = "";
      cnt.classList.remove("none");
      return;
    }
    cnt.classList.toggle("none", n === 0);
    cnt.textContent =
      n === 0 ? "No results" : (i >= 0 ? i + 1 + " of " + n : n) + (n >= 1000 ? "+" : "") + (i < 0 ? " matches" : "");
  }
  let lastT = null;
  function go(dir, incremental) {
    const t = active;
    if (!t || !t.search) return;
    hook(t);
    if (lastT && lastT !== t)
      try {
        lastT.search.clearDecorations();
      } catch (e) {}
    lastT = t;
    const q = fq.value;
    if (!q) {
      try {
        t.search.clearDecorations();
        t.term.clearSelection();
      } catch (e) {}
      showCount(-1, 0);
      return;
    }
    const o = {
      caseSensitive: FOPT.caseSensitive,
      wholeWord: FOPT.wholeWord,
      incremental: !!incremental,
      decorations: DECO,
    };
    let ok = false;
    try {
      ok = dir < 0 ? t.search.findPrevious(q, o) : t.search.findNext(q, o);
    } catch (e) {}
    if (!ok) showCount(-1, 0);
  }
  window.findStep = go;
  fq.addEventListener("input", () => go(1, true));
  fq.addEventListener("keydown", e => {
    if (e.key === "Enter") {
      e.preventDefault();
      go(e.shiftKey ? -1 : 1);
    } else if (Os.mac && e.metaKey && e.shiftKey && e.key.toLowerCase() === "g") {
      e.preventDefault();
      go(-1);
    }
  });
  $("#fn").onclick = () => go(1);
  $("#fp").onclick = () => go(-1);
  const openFind0 = window.openFind;
  window.openFind = function () {
    const t = active;
    // a short one-line selection becomes the search text, like other terminals
    try {
      if (t && t.term.hasSelection()) {
        const s = t.term.getSelection();
        if (s && s.length < 200 && !/\n/.test(s)) fq.value = s;
      }
    } catch (e) {}
    openFind0.apply(this, arguments);
    if (fq.value) go(1, true);
  };
  const close0 = window.closeOverlays;
  window.closeOverlays = function () {
    if ($("#find").classList.contains("on")) {
      for (const t of tabs)
        try {
          t.search.clearDecorations();
        } catch (e) {}
      cnt.textContent = "";
    }
    return close0.apply(this, arguments);
  };
  const act0 = window.activate;
  window.activate = function (t) {
    const was = active;
    const r = act0.apply(this, arguments);
    drawSize();
    if (was !== active && $("#find").classList.contains("on") && fq.value) {
      try {
        was && was.search.clearDecorations();
      } catch (e) {}
      go(1, true);
    }
    return r;
  };

  /* ---------- always on top: one setting for the palette and Settings, remembered ---------- */
  window.setTop = function (on) {
    window.__top = !!on;
    store.set("top", !!on);
    J({ t: "top", on: !!on });
  };
  if (store.get("top", false)) setTimeout(() => window.setTop(true), 300);

  /* ---------- notifications: "Open" button on each entry (jumps to the tab), test from Settings ---------- */
  const np0 = window.drawNP;
  window.drawNP = function () {
    const r = np0.apply(this, arguments);
    const rows = $$("#np .ni");
    rows.forEach((d, i) => {
      const n = NOTIFS[i];
      if (!n) return;
      const t = byId[n.id];
      if (!t || t === active) return;
      const b = el("button", "nopen", "Open");
      b.title = "Go to " + tabTitle(t);
      b.onclick = e => {
        e.stopPropagation();
        $("#np").classList.remove("on");
        activate(t);
      };
      d.appendChild(b);
    });
    return r;
  };
  const run0 = window.run;
  window.run = function (a) {
    if (a === "notify-test") {
      notify("done", active, "Test notification: Chilli can reach you here.", true);
      return $("#bBell").click();
    }
    return run0.apply(this, arguments);
  };

  /* ---------- status bar: terminal size chip (columns x rows of the focused pane) ---------- */
  const size = el("button", "chip size");
  size.id = "cSize";
  size.title = "Terminal size (columns x rows) of the focused pane";
  size.setAttribute("aria-label", "Terminal size");
  const cwdChip = $("#cCwd");
  if (cwdChip && cwdChip.parentNode) cwdChip.parentNode.insertBefore(size, cwdChip);
  let sizeSig = "";
  function drawSize() {
    const t = active;
    const s = t && t.term ? t.term.cols + "×" + t.term.rows : "";
    if (s === sizeSig) return;
    sizeSig = s;
    size.textContent = s;
    size.classList.toggle("none", !s);
  }
  function hookSize(t) {
    if (t && t.term) t.term.onResize(() => t === active && drawSize());
    return t;
  }
  tabs.forEach(hookSize);
  const newTab0 = window.newTab;
  window.newTab = function () {
    return hookSize(newTab0.apply(this, arguments));
  };
  const ds0 = window.drawStatus;
  window.drawStatus = function () {
    const r = ds0.apply(this, arguments);
    drawSize();
    return r;
  };

  /* ---------- Settings additions (Notifications: test button) ---------- */
  const notifyPage = () => {
    const b = el("div");
    b.append(el("h3", "", "Test"));
    const r = el("div", "sr"),
      tx = el("div", "stx");
    tx.append(
      el("b", "", "Send a test notification"),
      el("small", "", osT("Shows a Windows pop-up and an entry in the bell list")),
    );
    const x = el("button", "pill", "Send test");
    x.onclick = () => run("notify-test");
    r.append(tx, x);
    b.append(r);
    b.append(el("h3", "", "Memory"));
    b.append(
      row(
        "Warn when memory is nearly full",
        "One notice, naming the session that uses the most. Chilli never closes anything by itself.",
        "memWarn",
      ),
    );
    return b;
  };
  // a switch row whose value the page keeps (store), on until switched off
  function row(title, hint, key) {
    const r = el("div", "sr"),
      tx = el("div", "stx"),
      sw = el("button", "tg");
    tx.append(el("b", "", title), el("small", "", hint));
    const show = () => {
      const on = store.get(key, true);
      sw.classList.toggle("on", on);
      sw.setAttribute("aria-checked", String(on));
    };
    sw.setAttribute("role", "switch");
    sw.setAttribute("aria-label", title);
    sw.append(el("i"));
    sw.onclick = () => {
      store.set(key, !store.get(key, true));
      show();
    };
    show();
    r.append(tx, sw);
    return r;
  }
  window.PageExtras = { notifyPage, el };

  /* ---------- palette: entries that other scripts put in PageExtras.palette ---------- */
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    const i = L.findIndex(x => x.label === "Always on top");
    if (i >= 0)
      L[i] = {
        label: "Always on top: " + (window.__top ? "turn off" : "turn on"),
        hint: "",
        fn: () => {
          window.setTop(!window.__top);
          toast(window.__top ? "Always on top: on" : "Always on top: off");
        },
      };
    for (const x of window.PageExtras.palette || []) L.push(x);
    return L;
  };
  window.PageExtras.palette = [];

  /* ---------- sessions started from the command line (chilli-cli new) show up as tabs ---------- */
  const CLI_ID_BASE = 1000000; // sessions from the command line count from here; the page's own counter never goes there
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "adopt") {
      const id = +o.id;
      if (!(id > 0) || byId[id]) return;
      const keep = nextId;
      newTab(o.kind === "claude" ? "claude" : "shell", {
        id,
        cwd: isLocalDrivePath(o.cwd) ? o.cwd : "",
        name: cleanText(o.name || "", 256),
        restore: true,
        background: true,
      });
      if (byId[id]) byId[id].adopted = true;
      if (id >= CLI_ID_BASE) nextId = keep;
      toast("New session from the command line: " + tabTitle(byId[id] || { name: "" }));
      return;
    }
    if (o && o.t && window.PageExtras.routes && window.PageExtras.routes[o.t]) return window.PageExtras.routes[o.t](o);
    const r = route0.apply(this, arguments);
    // restored command-line sessions keep the page's own ids low
    if (o && o.t === "sessions" && nextId > CLI_ID_BASE) {
      let highest = 0;
      for (const t of tabs) if (t.id < CLI_ID_BASE && t.id > highest) highest = t.id;
      nextId = highest + 1;
    }
    return r;
  };
  window.PageExtras.routes = {};
})();
