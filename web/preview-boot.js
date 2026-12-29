// The preview of local web pages, the part that is always loaded: the button in the title bar, palette entries, the shortcuts,
// the "Open preview" chip for localhost addresses printed in a terminal, and the "preview:" pseudo-file in the viewer. Every
// session has its own preview. preview-url.js, preview.js and preview.css load on first use; no browser control exists until
// a preview is opened. User guide: docs/BROWSER.md.
(function () {
  "use strict";
  const SCAN_CHARS = 8192;
  const PK = { preview: "ctrl+shift+u", previewMax: "ctrl+shift+m", previewPick: "ctrl+shift+k" }; // the tests read this map
  for (const k in PK) {
    if (!(k in DEFAULTS.keys)) DEFAULTS.keys[k] = PK[k];
    if (CFG.keys && !(k in CFG.keys)) CFG.keys[k] = PK[k];
  }
  Os.fixKeys(DEFAULTS.keys, CFG.keys);
  const PVP = "preview:";
  window.PVP = PVP;
  // the icons of the preview bar (P: the icon map of icons.js)
  Object.assign(P, {
    left: '<path d="M15 6l-6 6 6 6"/>',
    rotate: '<rect x="7" y="3" width="10" height="16" rx="2"/><path d="M3 15a9 9 0 0 0 9 6M3 15l2 3M3 15l3-1"/>',
    fit: '<path d="M4 5v14M20 5v14M7.500 12h9M10 9l-3 3 3 3M14 9l3 3-3 3"/>',
    tablet: '<rect x="5" y="3" width="14" height="18" rx="2"/><path d="M11 18h2"/>',
    desktop: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8.500 20h7M12 16v4"/>',
    grow: '<path d="M9 4H4v5M15 4h5v5M9 20H4v-5M15 20h5v-5"/>',
    incognito: '<path d="M3 11h18M6 11l2-6h8l2 6"/><circle cx="7" cy="16" r="3"/><circle cx="17" cy="16" r="3"/>',
    shrink: '<path d="M4 9h5V4M20 9h-5V4M4 15h5v5M20 15h-5v5"/>',
  });

  let ready = null,
    urlReady = null;
  function withUrl() {
    return (
      urlReady ||
      (urlReady = loadScript("preview-url.js").catch(e => {
        urlReady = null;
        throw e;
      }))
    );
  }
  function withPreview() {
    if (window.Preview) return Promise.resolve(window.Preview);
    if (!ready) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "preview.css";
      document.head.appendChild(css);
      ready = withUrl()
        .then(() =>
          Promise.all([loadScript("preview-bar.js"), loadScript("preview-steps.js"), loadScript("preview.js")]),
        )
        .then(() => window.Preview)
        .catch(e => {
          ready = null;
          toast("The preview could not load: " + e);
          throw e;
        });
    }
    return ready;
  }
  window.withPreview = withPreview;
  let signReady = null;
  function withSignin() {
    return (
      signReady ||
      (signReady = withPreview()
        .then(() => loadScript("preview-signin.js"))
        .then(() => window.PvSign)
        .catch(e => {
          signReady = null;
          toast("This page could not load: " + e);
          throw e;
        }))
    );
  }
  window.withSignin = withSignin;

  // ---- the two choices about the browser: in Settings, on the start page and in the first empty preview ----
  const isOn = kind =>
    kind === "gpu"
      ? !!(CFG.engine && CFG.engine.gpu)
      : kind === "sites"
        ? !(window.pvHost && pvHost.external === false)
        : !!(window.pvHost && pvHost.agentAlways);
  const setAlways = on => J({ t: "preview", op: "agentAlways", on, sid: active ? active.id : 0 });
  // The switch shows what the program says, not what was clicked.
  window.browserSync = () => {
    for (const b of document.querySelectorAll("[data-bsw]")) {
      const on = isOn(b.dataset.bsw);
      b.classList.toggle("on", on);
      b.setAttribute("aria-checked", String(on));
    }
  };
  // The cursor of agents in the page. Kept by the page, because it is only for the eye.
  window.cursorSwitch = function () {
    const b = document.createElement("button"),
      draw = () => {
        const on = store.get("preview.cursor", true) !== false;
        b.className = "tg" + (on ? " on" : "");
        b.setAttribute("aria-checked", String(on));
      };
    b.type = "button";
    b.appendChild(document.createElement("i"));
    b.setAttribute("role", "switch");
    b.setAttribute("aria-label", "Show the cursor of agents");
    b.onclick = () => {
      store.set("preview.cursor", store.get("preview.cursor", true) === false);
      draw();
      if (window.Preview) Preview.measure();
    };
    draw();
    return b;
  };
  window.browserSwitch = function (kind, label) {
    const b = document.createElement("button");
    b.type = "button";
    b.className = "tg" + (isOn(kind) ? " on" : "");
    b.dataset.bsw = kind;
    b.appendChild(document.createElement("i"));
    b.setAttribute("role", "switch");
    b.setAttribute("aria-checked", String(isOn(kind)));
    b.setAttribute("aria-label", label);
    b.onclick = () => {
      if (kind === "gpu") return J({ t: "setgpu", on: !isOn(kind) });
      if (kind === "sites") return J({ t: "preview", op: "sites", on: !isOn(kind), sid: active ? active.id : 0 });
      if (isOn(kind)) return setAlways(false);
      askSafe(
        "Let agents use the browser in every session?",
        "Programs running as you (such as Claude or Codex, through Chilli) can then open any website, pages of this PC and files in the folders you opened in the preview of their session, read them, click, type, send forms and use the tabs, also after a restart. Where you signed in yourself in the preview, they do it as you. Text on a website can try to trick an agent. They never get your cookies or passwords. In incognito tabs that they open themselves they can also run scripts and read cookies; your sign-ins are never there. Every call is logged.",
        [
          ["Cancel", null],
          ["Always allow", "go", () => setAlways(true)],
        ],
      );
    };
    return b;
  };
  // Shown until the user says it is done. Null when there is nothing to choose.
  window.browserSetup = function () {
    if (store.get("preview.setup", 0)) return null;
    if (!window.pvHost) J({ t: "preview", op: "status", sid: active ? active.id : 0 });
    const w = document.createElement("div"),
      put = (to, tag, cls, text) => {
        const e = document.createElement(tag);
        if (cls) e.className = cls;
        if (text) e.textContent = text;
        to.appendChild(e);
        return e;
      };
    w.className = "bsw";
    put(w, "b", "", "Set up the browser");
    put(
      w,
      "small",
      "",
      Os.mac
        ? "The globe at the top opens a browser beside your session. This is off until you choose:"
        : "The globe at the top opens a browser beside your session. Two things are off until you choose:",
    );
    for (const [kind, label, text] of [
      ["always", "Let agents use the browser", "Claude and other agents open websites, read, click and type in it"],
      ["gpu", "Smooth pages", "Pages scroll smoothly. About 190 MB more memory, from the next start of the window"],
    ]) {
      if (kind === "gpu" && Os.mac) continue; // a Mac always draws with it
      const r = put(w, "div", "bswr"),
        t = put(r, "span", "");
      put(t, "b", "", label);
      put(t, "small", "", text);
      r.appendChild(browserSwitch(kind, label));
    }
    const f = put(w, "div", "bswf");
    put(f, "small", "", "Change it any time in Settings > Preview.");
    const done = put(f, "button", "pill", "Done");
    done.type = "button";
    done.onclick = () => {
      store.set("preview.setup", 1);
      document.querySelectorAll(".bsw").forEach(x => x.remove());
    };
    return w;
  };

  // Opens the preview of this session with the tabs it had. A session without any gets an empty one: nothing opens by itself.
  let askDef = "";
  function openPreview(url, o) {
    const t = active;
    if (V.path !== PVP) openFile(PVP);
    if (!url) askAlive(t); // it is offered now, and its server may have ended
    return withPreview()
      .then(P => {
        if (active !== t) return;
        P.show();
        if (o && o.still) return;
        if (url) return P.go(url, o);
        if (!P.isOpen() && P.tabs().length < 2) P.focusBar();
      })
      .catch(() => {});
  }
  // An agent opened a page in the preview of session t. It is shown there, but never in place of what another session shows.
  function agentOpened(t) {
    if (!t) return;
    if (t !== active) {
      const old = (t.vs && t.vs.tabs) || [];
      t.vs = { ...t.vs, path: PVP, line: 0, edit: false, tabs: old.includes(PVP) ? old : [...old, PVP] };
      return;
    }
    if (V.path !== PVP) openFile(PVP);
  }
  // The globe and the shortcut hide the preview and bring it back; only closing its tabs ends them.
  let hiding = false;
  function togglePreview() {
    if (V.path !== PVP) return void openPreview();
    hiding = true;
    try {
      closeFile(PVP);
    } finally {
      hiding = false;
    }
  }
  window.openPreview = openPreview;
  window.togglePreview = togglePreview;
  // app.js selectFile calls this for the pseudo path
  window.showPreview = function () {
    withPreview()
      .then(P => {
        if (V.path === PVP) P.show();
      })
      .catch(() => {});
  };

  const run0 = window.run;
  window.run = function (a) {
    if (a === "preview") return togglePreview();
    if (a === "previewPick") {
      if (window.Preview && V.path === PVP) return Preview.pick(true);
      return void openPreview().then(() => V.path === PVP && window.Preview && Preview.isOpen() && Preview.pick(true));
    }
    if (a === "previewMax") {
      if (window.Preview && V.path === PVP) return Preview.max(!Preview.isMax());
      return void openPreview().then(() => V.path === PVP && window.Preview && Preview.max(true));
    }
    return run0.apply(this, arguments);
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    const A = (label, hint, fn) => L.push({ label, hint, fn });
    A("Preview: import sign-ins from a file…", "cookies.txt or JSON", () =>
      withSignin()
        .then(S => S.askImport())
        .catch(() => {}),
    );
    A("Preview: open a page…", CFG.keys.preview || "", () =>
      ask(
        "Address to open: a site on this PC (5173, localhost:3000) or a website",
        (askDef = detected() || "http://localhost:5173/"),
        u => {
          if (u && u.trim()) openPreview(u.trim(), { typed: u.trim() !== askDef });
        },
      ),
    );
    A("Preview: new tab", "preview", () =>
      openPreview("", { still: true }).then(() => window.Preview && Preview.newTab()),
    );
    A("Preview: new incognito tab", "starts fresh, keeps nothing", () =>
      openPreview("", { still: true }).then(() => window.Preview && Preview.newTab("", { secret: true })),
    );
    if (window.Preview && Preview.isOpen()) {
      A("Preview: fill the window", CFG.keys.previewMax || "", () => run("previewMax"));
      A("Preview: pick a part of the page and ask", CFG.keys.previewPick || "", () => run("previewPick"));
      A("Preview: reload", "preview", () => Preview.nav("reload"));
      A("Preview: close", "preview", () => closeFile(PVP));
      A("Preview: screenshot", "copies a PNG", () => Preview.shot());
      A("Preview: copy console log", "preview", () => Preview.copyLog());
      A("Preview: show console and network", "preview", () => {
        openPreview();
        Preview.panel(true);
      });
    }
    return L;
  };
  // Tabs that were kept for a session that is gone now. Only when the window starts: later a session may be on its way back.
  function dropOldTabs() {
    const kept = store.get("preview.tabs", {});
    let old = false;
    for (const id of Object.keys(kept))
      if (!byId[id]) {
        delete kept[id];
        old = true;
      }
    if (old) store.set("preview.tabs", kept);
  }
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "sessions" && !o.reconnect) {
      const r = route0.apply(this, arguments);
      dropOldTabs();
      return r;
    }
    if (o && o.t === "preview") {
      if (o.ev === "state" && (!o.sid || (active && o.sid === active.id))) {
        const w = window.pvHost;
        window.pvHost = o;
        browserSync();
        if (
          window.settingsRefresh &&
          (!w ||
            w.keep !== o.keep ||
            w.passwords !== o.passwords ||
            w.agentAlways !== o.agentAlways ||
            w.imported !== o.imported ||
            w.busy !== o.busy)
        )
          settingsRefresh();
      }
      if (/^(import|importFailed|imported|signins)$/.test(o.ev)) {
        withSignin()
          .then(S => S.onHost(o))
          .catch(() => {});
        return;
      }
      if (o.ev === "alive") return alive(byId[o.sid], o);
      if (o.ev === "agentOpen") return agentOpened(byId[o.sid]);
      if (o.ev === "closeMe" && !window.Preview) return;
      if ((o.ev === "agentAsk" || o.ev === "agentTab") && !window.Preview)
        return void withPreview().then(
          P => P.onHost(o),
          () => {},
        );
      if (o.ev === "key") {
        if (o.combo === "escape") return void (window.Preview && Preview.max(false));
        const bar = /^(?:ctrl|cmd)\+([ltw])$/.exec(o.combo);
        if (bar) return void (window.Preview && Preview.key(bar[1]));
        const a = KEYMAP[o.combo];
        if (a) run(a);
        return;
      }
      if (window.Preview) Preview.onHost(o);
      return;
    }
    return route0.apply(this, arguments);
  };
  // the viewer shows something else (or closes): the preview is hidden (and suspended by the host), never destroyed
  const leave0 = window.leaveView;
  window.leaveView = function () {
    const r = leave0.apply(this, arguments);
    if (window.Preview) Preview.leave();
    return r;
  };
  // Closing the "Preview" tab, or the viewer with it, ends the preview of this session and frees its process. closeView with
  // hide only makes room for the tabs of another session.
  for (const name of ["closeFile", "closeOtherTabs", "closeView"]) {
    const f0 = window[name];
    window[name] = function (a, hide) {
      const had = V.tabs.includes(PVP),
        t = active;
      const r = f0.apply(this, arguments);
      if (had && !hiding && window.Preview && t && !V.tabs.includes(PVP) && !(name === "closeView" && hide))
        Preview.close(t.id);
      return r;
    };
  }
  const act0 = window.activate;
  window.activate = function (t) {
    const r = act0.apply(this, arguments);
    drawChip();
    askAlive(active);
    return r;
  };
  // a closed session takes its preview with it
  const ct0 = window.closeTab;
  window.closeTab = function (t) {
    const r = ct0.apply(this, arguments);
    if (t && !byId[t.id]) {
      if (window.Preview) Preview.close(t.id);
      const kept = store.get("preview.tabs", {});
      if (kept[t.id]) {
        delete kept[t.id];
        store.set("preview.tabs", kept);
      }
      if (window.PvSteps) PvSteps.gone(t.id);
      J({ t: "preview", op: "gone", sid: t.id }); // an agent may have opened one that this page never showed
    }
    return r;
  };
  // layout changes move the pane: the preview measures its place again
  const fit0 = window.fitAll;
  window.fitAll = function () {
    const r = fit0.apply(this, arguments);
    if (window.Preview) Preview.measure();
    return r;
  };

  // ---- "Open preview" chip: a localhost URL printed in a terminal; it opens nothing by itself ----
  const ANSI = /\x1b\[[0-9;?]*[ -\/]*[@-~]|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|\x1b[@-Z\\-_]/g;
  const LOCAL = /https?:\/\/(?:localhost|127\.0\.0\.1|\[::1\]|[a-z0-9-]+\.localhost)\b/i;
  const sf0 = window.scanFiles;
  window.scanFiles = function (t, data) {
    const r = sf0.apply(this, arguments);
    try {
      if (t && typeof data === "string" && data.indexOf("://") >= 0) {
        const s = (data.length > SCAN_CHARS ? data.slice(-SCAN_CHARS) : data).replace(ANSI, "");
        if (LOCAL.test(s))
          withUrl()
            .then(() => {
              const u = previewFindLocalUrl(s);
              if (u && u !== t.pvSeen && u !== t.pvTry) {
                t.pvTry = u;
                t.pvTries = 0;
                ask1(t, u);
              }
            })
            .catch(() => {});
      }
    } catch (e) {}
    return r;
  };
  // An address counts only while something answers there: a terminal also shows old and invented ones.
  const TRY_AGAIN_MS = [1500, 4000, 10000];
  const ask1 = (t, url) => J({ t: "preview", op: "alive", sid: t.id, url });
  const askAlive = t => t && t.pvSeen && ask1(t, t.pvSeen);
  function alive(t, o) {
    if (!t) return;
    if (o.url === t.pvTry) {
      const wait = TRY_AGAIN_MS[t.pvTries++];
      if (o.ok) {
        t.pvSeen = o.url;
        t.pvHide = false;
        t.pvTry = "";
      } else if (wait) return void setTimeout(() => byId[t.id] === t && t.pvTry === o.url && ask1(t, o.url), wait);
      else t.pvTry = "";
    } else if (o.url === t.pvSeen && !o.ok) t.pvSeen = "";
    if (t === active) drawChip();
  }
  window.previewDead = url => {
    for (const t of tabs) if (t.pvSeen === url) t.pvSeen = "";
    drawChip();
  };
  addEventListener("focus", () => askAlive(active));
  function detected() {
    return (active && active.pvSeen) || "";
  }
  const chip = document.createElement("button");
  chip.className = "chip none";
  chip.id = "cPv";
  const lab = document.createElement("span");
  lab.className = "tx";
  const x = document.createElement("b");
  x.className = "pvx";
  x.textContent = "×";
  x.title = "Hide (until a new URL is printed)";
  lab.style.cssText = "max-width:220px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap";
  x.style.cssText = "margin-left:6px;color:var(--muted);font-weight:400";
  chip.innerHTML = svg("ext");
  chip.append(lab, x);
  chip.onclick = e => {
    if (e.target === x) {
      if (active) active.pvHide = true;
      drawChip();
      return;
    }
    openPreview(detected());
  };
  // The button in the title bar. A dot shows that the session printed an address nobody has opened yet.
  const btn = $("#bPv");
  if (btn) btn.onclick = togglePreview;
  function drawButton() {
    if (!btn) return;
    const u = detected(),
      open = V.path === PVP,
      news = !!u && !open && active.pvOpened !== u,
      agents = !open && !!window.Preview && Preview.agentsIn(); // the label in the pane cannot be seen now
    btn.classList.toggle("on", open);
    btn.classList.toggle("has", news || agents);
    btn.classList.toggle("agents", agents);
    btn.setAttribute("aria-pressed", String(open));
    btn.title =
      (open
        ? "Hide the preview"
        : agents
          ? "Open the preview. Agents can use it"
          : news
            ? "Open the preview: " + u + " is running"
            : "Open the preview") +
      " (" +
      keyName(CFG.keys.preview || PK.preview) +
      ")";
    btn.title = osT(btn.title);
  }
  function drawChip() {
    drawButton();
    const u = detected();
    const on =
      !!u &&
      !(active && active.pvHide) &&
      !(window.Preview && Preview.isOpen() && Preview.url() === u && V.path === PVP);
    chip.classList.toggle("none", !on);
    if (on) {
      lab.textContent = "Preview " + u.replace(/^https?:\/\//, "").replace(/\/$/, "");
      chip.title = "Open " + u + " in the preview pane (" + keyName(CFG.keys.preview || PK.preview) + ")";
    }
  }
  window.drawPreviewChip = drawChip;
  // what an empty preview offers: the server that this session started
  window.previewSeen = () => (detected() ? [{ url: detected(), name: "running in this session" }] : []);
  // The tabs of the preview in the row of the viewer, and the button for a new one.
  window.previewTabs = function (bar) {
    const here = V.path === PVP,
      list = (window.Preview && Preview.tabs()) || [];
    if (!list.length) list.push({ n: 0, title: "New tab", url: "", on: true });
    for (const o of list) {
      const d = document.createElement("div"),
        l = document.createElement("span"),
        x = document.createElement("button"),
        on = here && o.on;
      const show = () => {
        if (o.n && window.Preview) Preview.pickTab(o.n);
        if (V.path !== PVP) selectFile(PVP);
      };
      const close = () => (list.length > 1 ? Preview.closeTab(o.n) : closeFile(PVP));
      d.tabPath = PVP;
      d.pvTab = o.n;
      d.className = "vtab pvt" + (on ? " on" : "");
      d.title = (o.url ? o.title + "\n" + o.url : o.title) + (o.secret && o.title !== "Incognito" ? "\nIncognito" : "");
      if (o.loading) d.appendChild(document.createElement("i")).className = "pvspin";
      else if (o.secret) d.innerHTML = svg("incognito");
      else if (window.PvBar && o.url) d.appendChild(PvBar.iconEl(o.url));
      else d.innerHTML = svg("globe");
      l.textContent = o.title;
      x.className = "vtx";
      x.textContent = "×";
      x.title = "Close tab (middle click also closes)";
      x.setAttribute("aria-label", "Close tab " + o.title);
      d.tabIndex = 0;
      if (on) d.setAttribute("aria-current", "true");
      d.append(l, x);
      d.onclick = e => (e.target === x ? close() : show());
      d.onmousedown = e => e.button === 1 && e.preventDefault();
      d.onauxclick = e => {
        if (e.button !== 1) return;
        e.preventDefault();
        close();
      };
      d.onkeydown = e => {
        if (e.target !== d || (e.key !== "Enter" && e.key !== " ")) return;
        e.preventDefault();
        show();
      };
      d.oncontextmenu = e => {
        e.preventDefault();
        tabMenu(e, PVP, close);
      };
      bar.appendChild(d);
    }
    const add = document.createElement("button");
    add.tabPath = PVP; // stays with the tabs of the preview
    add.className = "vtadd";
    add.innerHTML = svg("plus");
    add.title = osT("New tab in the preview (Ctrl+T)");
    add.setAttribute("aria-label", add.title);
    add.onclick = () =>
      openPreview("", { still: true }).then(() => window.Preview && V.path === PVP && Preview.newTab());
    bar.appendChild(add);
  };
  // Settings > Preview (its content loads when it is opened)
  if (window.settingsSections) {
    settingsSections.splice(
      Math.max(
        0,
        settingsSections.findIndex(s => s[0] === "keys"),
      ),
      0,
      ["preview", "Preview"],
    );
    settingsPages.preview = () => {
      const w = document.createElement("div");
      if (!window.pvHost || !active || pvHost.sid !== active.id)
        J({ t: "preview", op: "status", sid: active ? active.id : 0 });
      if (window.PvSign) PvSign.page(w);
      else
        withSignin()
          .then(S => S.page(w))
          .catch(() => {});
      return w;
    };
  }
  const cwdChip = $("#cCwd");
  if (cwdChip && cwdChip.parentNode) cwdChip.parentNode.insertBefore(chip, cwdChip);
  drawChip();
})();
