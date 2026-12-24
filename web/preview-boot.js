// The preview of local web pages, the part that is always loaded: palette entries, the shortcut, the "Open preview" chip for
// localhost addresses printed in a terminal, and the "preview:" pseudo-file in the viewer. preview-url.js, preview.js and
// preview.css load on first use; no browser control exists until a preview is opened. User guide: docs/BROWSER.md.
(function () {
  "use strict";
  const REMEMBERED_FOLDERS = 50;
  const SCAN_CHARS = 8192;
  const PK = { preview: "ctrl+shift+u" }; // the tests read this map
  for (const k in PK) {
    if (!(k in DEFAULTS.keys)) DEFAULTS.keys[k] = PK[k];
    if (CFG.keys && !(k in CFG.keys)) CFG.keys[k] = PK[k];
  }
  Os.fixKeys(DEFAULTS.keys, CFG.keys);
  const PVP = "preview:";
  window.PVP = PVP;
  // two extra icons for the preview bar (P: the icon map of app.js)
  if (!P.left) P.left = '<path d="M15 6l-6 6 6 6"/>';
  if (!P.rotate)
    P.rotate = '<rect x="7" y="3" width="10" height="16" rx="2"/><path d="M3 15a9 9 0 0 0 9 6M3 15l2 3M3 15l3-1"/>';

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
        .then(() => loadScript("preview.js"))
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

  // the last URL of each session folder
  const lastKey = () => ((active && active.cwd) || "").toLowerCase();
  function lastUrl() {
    const m = store.get("preview.last", {});
    return (m && m[lastKey()]) || "";
  }
  function rememberUrl(u) {
    const m = store.get("preview.last", {}) || {};
    const k = lastKey();
    if (!k) return;
    delete m[k];
    m[k] = u;
    const ks = Object.keys(m);
    while (ks.length > REMEMBERED_FOLDERS) delete m[ks.shift()];
    store.set("preview.last", m);
  }
  window.previewRemember = rememberUrl;

  // open the pane (and, with a URL, the page); without one: the URL bar gets the detected / last URL, nothing loads yet
  let askDef = "";
  function openPreview(url, o) {
    if (V.path !== PVP) openFile(PVP);
    withPreview()
      .then(P => {
        P.show();
        if (url) P.go(url, o);
        else P.focusBar(detected() || lastUrl());
      })
      .catch(() => {});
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
    A("Preview: open localhost…", CFG.keys.preview || "", () =>
      ask(
        "URL to preview (localhost, 127.0.0.1, [::1], or a port like 5173)",
        (askDef = detected() || lastUrl() || "http://localhost:5173/"),
        u => {
          if (u && u.trim()) openPreview(u.trim(), { typed: u.trim() !== askDef });
        },
      ),
    );
    if (window.Preview && Preview.isOpen()) {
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
      if (o.ev === "state") {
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
      if (o.ev === "agentOpen") {
        openPreview(o.url, { agent: true });
        return;
      }
      if (o.ev === "key") {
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
  // closing the "Preview" viewer tab destroys the preview (frees its process)
  const close0 = window.closeFile;
  window.closeFile = function (p, ok) {
    const r = close0.apply(this, arguments);
    if (p === PVP && window.Preview && !V.tabs.includes(PVP)) Preview.close();
    return r;
  };
  // switching sessions keeps a shown preview in view (like the activity view)
  const act0 = window.activate;
  window.activate = function (t) {
    if (t && active && t !== active && V.path === PVP) {
      const vs = t.vs || { path: "", tabs: [] };
      const tb = vs.tabs.filter(x => x !== PVP);
      tb.push(PVP);
      t.vs = { path: PVP, tabs: tb };
    }
    const r = act0.apply(this, arguments);
    drawChip();
    return r;
  };
  // a closed session that held the preview tab: close the preview when no other session (nor the viewer) holds it
  const ct0 = window.closeTab;
  window.closeTab = function (t) {
    const r = ct0.apply(this, arguments);
    if (
      window.Preview &&
      Preview.isOpen() &&
      !V.tabs.includes(PVP) &&
      !tabs.some(x => x.vs && x.vs.tabs && x.vs.tabs.includes(PVP))
    )
      Preview.close();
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
              if (u && u !== t.pvSeen) {
                t.pvSeen = u;
                t.pvHide = false;
                if (t === active) drawChip();
              }
            })
            .catch(() => {});
      }
    } catch (e) {}
    return r;
  };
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
  function drawChip() {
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
  // addresses that sessions printed, newest session first (the empty preview offers them)
  window.previewSeen = () => {
    const o = [];
    for (const t of [active, ...tabs])
      if (t && t.pvSeen && !o.some(x => x.url === t.pvSeen)) o.push({ url: t.pvSeen, name: tabTitle(t) });
    return o.slice(0, 6);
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
      if (!window.pvHost) J({ t: "preview", op: "status" });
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
})();
