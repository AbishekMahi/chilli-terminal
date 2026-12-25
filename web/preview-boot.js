// The preview of local web pages, the part that is always loaded: the button in the title bar, palette entries, the shortcuts,
// the "Open preview" chip for localhost addresses printed in a terminal, and the "preview:" pseudo-file in the viewer. Every
// session has its own preview. preview-url.js, preview.js and preview.css load on first use; no browser control exists until
// a preview is opened. User guide: docs/BROWSER.md.
(function () {
  "use strict";
  const REMEMBERED_FOLDERS = 50;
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
        .then(() => Promise.all([loadScript("preview-bar.js"), loadScript("preview.js")]))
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

  // The page the user had open last: of this session, else of its folder. What a terminal prints never takes its place.
  const lastKey = t => ((t && t.cwd) || "").toLowerCase();
  function lastUrl() {
    const m = store.get("preview.last", {});
    return (active && active.pvLast) || (m && m[lastKey(active)]) || "";
  }
  function rememberUrl(u, sid, web) {
    const t = byId[sid];
    if (!t || t.pvLast === u) return;
    t.pvLast = u;
    const m = store.get("preview.last", {}) || {};
    const k = lastKey(t);
    if (!k) return;
    if (web) u = previewPlainUrl(u); // an address can hold a key, so what looks like one is not kept on the disk
    delete m[k];
    m[k] = u;
    const ks = Object.keys(m);
    while (ks.length > REMEMBERED_FOLDERS) delete m[ks.shift()];
    store.set("preview.last", m);
  }
  window.previewRemember = rememberUrl;

  // Opens the preview of this session. Without an address it goes to the page that was open last, else to the one its terminal
  // printed, else it waits for one.
  let askDef = "";
  function openPreview(url, o) {
    const t = active;
    if (V.path !== PVP) openFile(PVP);
    return withPreview()
      .then(async P => {
        if (active !== t) return;
        P.show();
        if (o && o.still) return; // only shows it: an address that an agent printed is not opened by the user's yes
        if (url) return P.go(url, o);
        if (P.isOpen() || P.tabs().length > 1) return;
        P.focusBar();
        const u = await firstAlive([lastUrl(), detected()]);
        if (u && active === t && V.path === PVP && !P.isOpen() && !P.typing()) P.go(u);
      })
      .catch(() => {});
  }
  // The first of these that can be opened now. A page of this PC counts only while its server answers.
  const waiting = new Map(); // address to who waits for the answer
  let lastDead = "";
  async function firstAlive(list) {
    for (const u of list) {
      if (!u) continue;
      if (!isLocalLink(u)) return u;
      const ok = await new Promise(res => {
        waiting.set(u, res);
        J({ t: "preview", op: "alive", sid: active ? active.id : 0, url: u });
        setTimeout(() => res(true), 1500); // no answer from the window: the page itself will say what is wrong
      });
      waiting.delete(u);
      if (ok) return u;
      lastDead = u;
      previewDead(u);
    }
    return "";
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
  function togglePreview() {
    if (V.path === PVP) closeFile(PVP);
    else openPreview();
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
        (askDef = lastUrl() || detected() || "http://localhost:5173/"),
        u => {
          if (u && u.trim()) openPreview(u.trim(), { typed: u.trim() !== askDef });
        },
      ),
    );
    A("Preview: new tab", "preview", () =>
      openPreview("", { still: true }).then(() => window.Preview && Preview.newTab()),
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
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "preview") {
      if (o.ev === "state" && (!o.sid || (active && o.sid === active.id))) {
        const w = window.pvHost;
        window.pvHost = o;
        if (window.settingsRefresh && (!w || w.keep !== o.keep || w.imported !== o.imported || w.busy !== o.busy))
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
      if (had && window.Preview && t && !V.tabs.includes(PVP) && !(name === "closeView" && hide)) Preview.close(t.id);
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
    if (o.ok && lastDead === o.url) lastDead = "";
    if (waiting.has(o.url)) waiting.get(o.url)(o.ok);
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
      news = !!u && !open && active.pvOpened !== u;
    btn.classList.toggle("on", open);
    btn.classList.toggle("has", news);
    btn.setAttribute("aria-pressed", String(open));
    btn.title =
      (open ? "Close the preview" : news ? "Preview " + u : "Preview a page of this PC") +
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
  // what an empty preview offers: the page that was open last, then addresses that sessions printed and that answer
  window.previewSeen = () => {
    const o = [],
      last = lastUrl();
    if (last && last !== lastDead) o.push({ url: last, name: "open last" });
    for (const t of [active, ...tabs])
      if (t && t.pvSeen && !o.some(x => x.url === t.pvSeen))
        o.push({ url: t.pvSeen, name: "printed by " + tabTitle(t) });
    return o.slice(0, 6);
  };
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
      d.title = o.url ? o.title + "\n" + o.url : o.title;
      if (o.loading) d.appendChild(document.createElement("i")).className = "pvspin";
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
