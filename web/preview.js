// The preview pane, loaded on first use by preview-boot.js. The page shown is not in this document: the window places a separate
// browser control (own profile, allow-list) over the .pvframe box and is told where that box is (ResizeObserver, no polling).
// The control draws above everything here, so it is hidden while a menu, dialog or panel overlaps the box (MutationObserver).
// Everything shown here comes from the window as data and is put in the page with textContent only.
(function () {
  "use strict";
  const S = {
    open: false,
    creating: false,
    url: "",
    title: "",
    back: false,
    fwd: false,
    loading: false,
    loadMs: -1,
    blocked: 0,
    blockedHosts: [],
    external: false,
    agent: false,
    engine: "",
    watch: false,
    error: "",
    suspended: false,
    panel: false,
    tab: "console",
    cons: [],
    net: [],
    q: "",
    lvl: "all",
    preset: store.get("preview.preset", "fit"),
    rot: !!store.get("preview.rot", false),
    custom: store.get("preview.custom", { w: 1280, h: 800 }),
    overlay: false,
    shown: false,
    banner: null,
    note: null,
    blank: false,
    keep: false,
    imported: false,
    signed: false,
    signGen: 0,
    paused: false,
    lastRect: "",
    errN: 0,
  };
  const PRESETS = {
    fit: null,
    phone: { w: 400, h: 860, l: "400 phone" },
    tablet: { w: 820, h: 1180, l: "820 tablet" },
    desktop: { w: 1440, h: 900, l: "1440 desktop" },
    custom: null,
  };
  const ZOOM_MIN = 0.25; // WebView2 cannot zoom further out
  const CONSOLE_KEPT = 1000,
    CONSOLE_SHOWN = 400,
    NET_KEPT = 500,
    NET_SHOWN = 300;
  const NOTICE_MS = 8000;
  const P = {};
  let root = null,
    els = {},
    ro = null,
    mo = null,
    raf = 0,
    flashT = 0,
    typed = false; // the user changed the address by hand (a prefilled one counts like a click on a link)
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  // svg() only has Chilli's own fixed icons
  const ib = (icon, title, fn) => {
    const b = mk("button", "ib");
    b.title = title;
    b.innerHTML = svg(icon);
    b.onclick = fn;
    return b;
  };
  const allowHosts = () => (CFG.preview && Array.isArray(CFG.preview.allowHosts) ? CFG.preview.allowHosts : []);
  const send = o => J(Object.assign({ t: "preview" }, o));

  // ---------------- build ----------------
  function mount() {
    const b = $("#vb");
    b.textContent = "";
    b.classList.add("full");
    b.style.overflow = "hidden";
    root = mk("div", "pv");
    els = {};
    const bar = mk("div", "pvbar");
    els.back = ib("left", "Back", () => P.nav("back"));
    els.fwd = ib("right", "Forward", () => P.nav("forward"));
    els.rel = ib("refresh", "Reload (F5 in the page)", () => P.nav(S.loading ? "stop" : "reload"));
    els.url = mk("input", "pvurl");
    els.url.spellcheck = false;
    els.url.placeholder = "localhost:5173";
    els.url.title = "Address of a page on this computer";
    els.url.setAttribute("aria-label", "Address");
    typed = false;
    els.url.oninput = () => {
      typed = true;
    };
    els.url.onkeydown = e => {
      if (e.key === "Enter") {
        e.preventDefault();
        P.go(els.url.value, { typed });
      } else if (e.key === "Escape") {
        e.preventDefault();
        els.url.value = S.url;
        els.url.blur();
      }
    };
    els.dev = mk("select", "pvdev");
    els.dev.title = "Page size";
    els.dev.setAttribute("aria-label", "Page size");
    for (const [k, l] of [
      ["fit", "Fit pane"],
      ["phone", "400 phone"],
      ["tablet", "820 tablet"],
      ["desktop", "1440 desktop"],
      ["custom", "Custom…"],
    ]) {
      const o = mk("option", null, l);
      o.value = k;
      els.dev.appendChild(o);
    }
    els.dev.value = S.preset;
    els.dev.onchange = () => {
      const v = els.dev.value;
      if (v === "custom") return askCustom();
      setPreset(v);
    };
    els.rot = ib("rotate", "Rotate (swap width and height)", () => {
      S.rot = !S.rot;
      store.set("preview.rot", S.rot);
      layout();
    });
    els.dbg = ib("term", "Console and network (errors are counted here)", () => P.panel(!S.panel));
    els.dbgN = mk("i", "pvn");
    els.dbg.appendChild(els.dbgN);
    els.more = ib("more", "More", e => moreMenu(e));
    bar.append(els.back, els.fwd, els.rel, els.url, els.dev, els.rot, els.dbg, els.more);
    els.msg = mk("div", "pvmsg");
    els.stage = mk("div", "pvstage");
    els.frame = mk("div", "pvframe");
    els.ph = mk("div", "pvph");
    els.phT = mk("div", "t");
    els.phL = mk("div", "pvseen");
    els.ph.append(els.phT, els.phL);
    els.frame.appendChild(els.ph);
    els.info = mk("div", "pvinfo");
    els.stage.append(els.frame, els.info);
    els.dbgBox = mk("div", "pvdbg");
    const foot = mk("div", "pvfoot");
    els.blk = mk("button", "pvblk", "Blocked requests");
    els.blk.onclick = () => {
      P.panel(true);
      setTab("network");
    };
    els.ag = mk("button", "pvag", "Agent access");
    els.ag.onclick = () => setAgent(!S.agent);
    els.eng = mk("span", "pveng");
    foot.append(els.blk, els.eng, mk("span", "sp"), els.ag);
    root.append(bar, els.msg, els.stage, els.dbgBox, foot);
    b.appendChild(root);
    ro = new ResizeObserver(() => P.measure());
    ro.observe(els.stage);
    ro.observe(document.body);
    watchOverlays();
    drawBar();
    drawPanel();
    layout();
  }
  function unmount() {
    if (ro) {
      ro.disconnect();
      ro = null;
    }
    if (mo) {
      mo.disconnect();
      mo = null;
    }
    root = null;
    els = {};
  }

  // ---------------- overlays: hide the browser control while a menu, dialog or panel covers the box ----------------
  const IGNORE = new Set(["app", "toast"]);
  function watchOverlays() {
    if (mo) mo.disconnect();
    mo = new MutationObserver(muts => {
      for (const m of muts)
        for (const n of m.addedNodes || [])
          if (n.nodeType === 1) mo.observe(n, { attributes: true, attributeFilter: ["class", "style", "hidden"] });
      P.measure();
    });
    mo.observe(document.body, { childList: true });
    for (const c of document.body.children)
      if (!IGNORE.has(c.id) && c.tagName !== "SCRIPT" && c.tagName !== "LINK")
        mo.observe(c, { attributes: true, attributeFilter: ["class", "style", "hidden"] });
  }
  function overlayOver(r) {
    for (const c of document.body.children) {
      if (IGNORE.has(c.id) || c.tagName === "SCRIPT" || c.tagName === "LINK" || c.tagName === "STYLE") continue;
      const cs = getComputedStyle(c);
      if (cs.display === "none" || cs.visibility === "hidden" || +cs.opacity === 0) continue;
      const q = c.getBoundingClientRect();
      if (q.width < 2 || q.height < 2) continue;
      if (q.right > r.left && q.left < r.right && q.bottom > r.top && q.top < r.bottom) return true;
    }
    return false;
  }

  // ---------------- device presets (host viewport size + zoom; nothing is injected into the page) ----------------
  function dims() {
    let d = S.preset === "custom" ? { w: S.custom.w, h: S.custom.h, l: "custom" } : PRESETS[S.preset];
    if (!d) return null;
    return S.rot ? { w: d.h, h: d.w, l: d.l } : d;
  }
  function setPreset(v) {
    S.preset = v;
    store.set("preview.preset", v);
    if (els.dev) els.dev.value = v;
    layout();
  }
  function askCustom() {
    ask("Width x height in CSS pixels (for example 375x667)", S.custom.w + "x" + S.custom.h, v => {
      const m = /^\s*(\d{2,4})\s*[x×*, ]\s*(\d{2,5})\s*$/i.exec(v || "");
      if (!m) {
        toast("Type a size like 375x667");
        if (els.dev) els.dev.value = S.preset;
        return;
      }
      S.custom = { w: Math.min(3840, Math.max(200, +m[1])), h: Math.min(10000, Math.max(200, +m[2])) };
      store.set("preview.custom", S.custom);
      setPreset("custom");
    });
  }
  function layout() {
    if (!root) return;
    const d = dims();
    const st = els.stage;
    const aw = Math.max(50, st.clientWidth - 16),
      ah = Math.max(50, st.clientHeight - 30);
    els.rot.hidden = !d;
    if (!d) {
      els.frame.style.cssText = "";
      els.frame.classList.remove("dev");
      S.scale = 1;
      S.cw = 0;
      S.ch = 0;
      els.info.textContent = "";
    } else {
      let sc = Math.min(1, aw / d.w, ah / d.h);
      // a pane narrower than a quarter of the device width shows a slightly narrower page and says so
      let ew = d.w,
        eh = d.h;
      if (sc < ZOOM_MIN) {
        sc = ZOOM_MIN;
        ew = Math.floor(Math.min(d.w * ZOOM_MIN, aw) / ZOOM_MIN);
        eh = Math.floor(Math.min(d.h * ZOOM_MIN, ah) / ZOOM_MIN);
      }
      const fw = Math.max(1, Math.floor(ew * sc));
      if (sc < 1) sc = Math.max(ZOOM_MIN, fw / ew); // exact ratio of the drawn box, so the page lays out at exactly ew
      S.scale = sc;
      S.cw = ew;
      S.ch = eh;
      els.frame.classList.add("dev");
      els.frame.style.width = fw + "px";
      els.frame.style.height = Math.floor(eh * sc) + "px";
      els.info.textContent =
        d.w +
        " × " +
        d.h +
        (sc < 0.999 ? " · " + Math.round(sc * 100) + "%" : "") +
        (ew < d.w || eh < d.h ? " · shown at " + ew + " × " + eh + " (widen the pane for the full size)" : "");
    }
    P.measure();
  }

  // ---------------- rectangle to the host ----------------
  P.measure = function () {
    if (raf) return;
    raf = requestAnimationFrame(() => {
      raf = 0;
      sendRect();
    });
  };
  function sendRect(force) {
    if (!root || !els.frame) return;
    const r = els.frame.getBoundingClientRect();
    const viewOn = $("#view").classList.contains("on") && V.path === PVP;
    // the browser control covers the page, so the toast and the tour card move left of the viewer while it shows; in a narrow
    // window there is no room for that, and the tour hides the preview until it is closed
    const vl = $("#view").getBoundingClientRect().left,
      side = viewOn && S.open && vl >= 360;
    document.body.classList.toggle("pvside", side);
    if (side) document.body.style.setProperty("--pvr", Math.round(innerWidth - vl) + "px");
    S.overlay = viewOn && overlayOver(r);
    const show = viewOn && !S.overlay && S.open && !S.blank && r.width > 4 && r.height > 4;
    if (show !== S.shown) {
      S.shown = show;
      drawPh();
    }
    const msg = {
      op: "rect",
      x: r.left,
      y: r.top,
      w: r.width,
      h: r.height,
      dpr: devicePixelRatio || 1,
      zoom: S.scale || 1,
      show,
      away: !viewOn,
      cw: S.cw || Math.round(r.width),
      ch: S.ch || Math.round(r.height),
    };
    const key = JSON.stringify(msg);
    if (key !== S.lastRect || force) {
      S.lastRect = key;
      send(msg);
    }
  }
  function drawPh() {
    if (!els.ph) return;
    if (S.none) {
      els.phT.textContent = "The preview is not on the Mac yet.\nOpen the address in your browser instead.";
      els.phL.textContent = "";
      return;
    }
    const empty = !S.creating && (!S.open || S.blank),
      L = empty && window.previewSeen ? previewSeen() : [];
    els.phT.textContent = S.creating
      ? "Starting the preview…"
      : empty
        ? L.length
          ? "Open one of these, or type an address above."
          : osT(
              "Type the address of a site on this PC above, for example 5173 or localhost:3000.\nAddresses that your sessions print appear here.",
            )
        : S.overlay
          ? "Preview hidden while a menu or dialog is open"
          : "";
    els.phL.textContent = "";
    for (const x of L) {
      const b = mk("button", "pill", x.url.replace(/^https?:\/\//, "").replace(/\/$/, ""));
      b.title = "Open " + x.url + " (printed by " + x.name + ")";
      b.onclick = () => P.go(x.url);
      els.phL.appendChild(b);
    }
  }

  // ---------------- bar / banners / footer ----------------
  function drawBar() {
    if (!root) return;
    els.back.disabled = !S.back;
    els.fwd.disabled = !S.fwd;
    els.rel.innerHTML = svg(S.loading ? "close" : "refresh");
    els.rel.title = S.loading ? "Stop" : "Reload";
    if (document.activeElement !== els.url) {
      els.url.value = S.url;
      typed = false;
    }
    els.dbgN.textContent = S.errN ? String(S.errN > 99 ? "99+" : S.errN) : "";
    els.dbg.classList.toggle("on", S.panel);
    els.blk.hidden = !S.blocked;
    els.blk.textContent = S.blocked + " request" + (S.blocked > 1 ? "s" : "") + " blocked";
    els.blk.title = "Files from other sites were blocked: " + S.blockedHosts.join(", ") + ". Allow them in the … menu.";
    els.eng.textContent = S.open
      ? (S.keep ? "Stays signed in" : S.imported ? "Signed in until you close it" : "Not signed in") +
        (S.external ? " · other sites allowed" : "") +
        (S.watch ? " · auto-reload" : "") +
        (S.suspended ? " · paused" : "") +
        (S.loadMs >= 0 ? " · loaded in " + S.loadMs + " ms" : "")
      : "";
    els.eng.title = els.eng.textContent;
    els.ag.hidden = !S.agent && !S.paused;
    els.ag.classList.toggle("off", !S.agent);
    els.ag.textContent = S.agent ? "Agents can see this preview" : "Agents blocked: signed in";
    els.ag.title = S.agent
      ? "Agents (Claude and others, through Chilli) can read this preview. Click to turn it off."
      : "The preview is signed in, so agents cannot see it. Click to allow it until you close the preview.";
    $("#vt").textContent = S.title ? "Preview: " + S.title : "Preview";
    drawPh();
    drawBanner();
  }
  function banner(kind, text, btns, ttl) {
    S.banner = { kind, text, btns: btns || [] };
    drawBanner();
    clearTimeout(S.bt);
    if (ttl)
      S.bt = setTimeout(() => {
        S.banner = null;
        drawBanner();
      }, ttl);
  }
  function drawBanner() {
    if (!root) return;
    const m = els.msg;
    m.textContent = "";
    const b =
      S.banner || (S.error ? { kind: "err", text: S.error, btns: [["Reload", () => P.nav("reload")]] } : S.note);
    m.hidden = !b;
    if (!b) return P.measure();
    m.className = "pvmsg " + b.kind;
    const t = mk("span", "t", b.text);
    m.appendChild(t);
    for (const [l, fn] of b.btns) {
      const x = mk("button", "pill", l);
      x.onclick = fn;
      m.appendChild(x);
    }
    const c = mk("button", "pvc", "×");
    c.title = "Dismiss";
    c.setAttribute("aria-label", "Dismiss");
    c.onclick = () => {
      if (!S.banner && !S.error) S.note = null;
      S.banner = null;
      S.error = "";
      drawBanner();
    };
    m.appendChild(c);
    P.measure();
  }
  function openExternal(url) {
    choose(
      "Open in your browser?",
      "This address is not a local one, so it is not opened in the preview. Open it in your default browser?\n\n" + url,
      [
        ["Cancel", null],
        ["Open in browser", "go", () => send({ op: "external", url })],
      ],
    );
  }
  function moreMenu(e) {
    const m = $("#menu");
    m.textContent = "";
    const add = (l, fn, on) => {
      const d = mk("div", null, (on === undefined ? "" : on ? "✓ " : "   ") + l);
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.appendChild(d);
    };
    add("Open in your browser", () => {
      if (/^https?:/.test(S.url || "")) send({ op: "external", url: S.url });
      else toast("Nothing to open");
    });
    add("Screenshot (copy PNG)", () => P.shot());
    add("Copy console log", () => P.copyLog());
    add("Auto-reload on file changes", () => setWatch(!S.watch), S.watch);
    add("Allow files from other sites for now", () => send({ op: "allowExternal", on: !S.external }), S.external);
    if (!Os.mac) {
      // not in the Mac version yet
      add("Let agents see this preview", () => setAgent(!S.agent), S.agent);
      const sg = f => () =>
        withSignin()
          .then(f)
          .catch(() => {});
      add(
        "Stay signed in",
        sg(x => x.askKeep(!S.keep)),
        S.keep,
      );
      add(
        "Import sign-ins from a file…",
        sg(x => x.askImport()),
      );
      if (S.keep || S.imported)
        add(
          S.keep ? "Delete saved sign-ins…" : "Forget imported sign-ins…",
          sg(x => x.askForget()),
        );
    }
    add("Close the preview", () => closeFile(PVP));
    const r = e.currentTarget.getBoundingClientRect();
    m.style.top = r.bottom + 4 + "px";
    m.style.bottom = "";
    m.style.left = "4px";
    m.classList.add("on");
    // placed once its icons are in: they widen it
    queueMicrotask(() => {
      const w = m.offsetWidth;
      m.style.left = Math.max(4, Math.min(r.right - w, innerWidth - w - 8)) + "px";
    });
    e.stopPropagation();
  }
  function setWatch(on) {
    const dir = /^file:/.test(S.url)
      ? Os.mac
        ? decodeURIComponent(S.url.slice(7).replace(/[?#].*$/, "")).replace(/\/[^\/]*$/, "") || "/"
        : decodeURIComponent(S.url.slice(8).replace(/[?#].*$/, ""))
            .replace(/\//g, "\\")
            .replace(/\\[^\\]*$/, "")
      : (active && active.cwd) || "";
    if (on && !isLocalDrivePath(dir)) return toast(osT("Auto-reload needs a session folder on a local drive"));
    send({ op: "watch", on, dir });
    if (on) toast("Auto-reload: watching " + dir);
  }
  function setAgent(on) {
    if (!on) return send({ op: "agent", on: false });
    if (S.signed) {
      const gen = S.signGen;
      return askSafe(
        "Let agents see the signed-in preview?",
        "Agents are blocked because this preview is signed in as you" +
          (S.keep ? " and keeps its sign-ins" : " with sign-ins you imported") +
          osT(
            ". If you allow it, they can see everything these pages show you, and open other pages on this PC while signed in. Chilli never gives them cookies or passwords, but a page that an agent wrote itself could show it the sign-in. It ends when you close the preview.",
          ),
        [
          ["Cancel", null],
          ["Allow until I close it", "danger", () => send({ op: "agent", on: true, gen })],
        ],
      );
    }
    askSafe(
      "Let agents see this preview?",
      "Programs running as you (such as Claude, through Chilli) can then read this preview's address, page text, console and failed requests, take screenshots, reload it and open other local addresses in it. They cannot run script in the page or reach other sites. A label shows while this is on; every call is logged (without content). Turn it off any time.",
      [
        ["Cancel", null],
        ["Allow", "go", () => send({ op: "agent", on: true })],
      ],
    );
  }

  // ---------------- debug panel: console / network / page ----------------
  function setTab(t) {
    S.tab = t;
    drawPanel();
  }
  function drawPanel() {
    if (!root) return;
    const box = els.dbgBox;
    box.hidden = !S.panel;
    root.classList.toggle("dbgon", S.panel);
    if (!S.panel) {
      P.measure();
      return;
    }
    box.textContent = "";
    const tabs = mk("div", "pvtabs");
    for (const [k, l] of [
      ["console", "Console"],
      ["network", "Network"],
      ["page", "Page"],
    ]) {
      const b = mk("button", "pvtab" + (S.tab === k ? " on" : ""), l);
      b.onclick = () => setTab(k);
      tabs.appendChild(b);
    }
    const q = mk("input", "pvq");
    q.placeholder = "Filter";
    q.setAttribute("aria-label", "Filter the list");
    q.value = S.q;
    q.oninput = () => {
      S.q = q.value;
      drawList();
    };
    const lv = mk("select", "pvlv");
    lv.setAttribute("aria-label", "Which messages");
    for (const [k, l] of [
      ["all", "All"],
      ["error", "Errors"],
      ["warn", "Warnings"],
    ]) {
      const o = mk("option", null, l);
      o.value = k;
      lv.appendChild(o);
    }
    lv.value = S.lvl;
    lv.onchange = () => {
      S.lvl = lv.value;
      drawList();
    };
    const clr = mk("button", "pill", "Clear");
    clr.onclick = () => {
      S.cons = [];
      S.net = [];
      S.errN = 0;
      send({ op: "clear" });
      drawList();
      drawBar();
    };
    const cp = mk("button", "pill", "Copy");
    cp.onclick = () => P.copyLog();
    if (S.tab !== "page") tabs.append(mk("span", "sp"), q);
    if (S.tab === "console") tabs.append(lv);
    if (S.tab !== "page") tabs.append(clr);
    if (S.tab === "console") tabs.append(cp);
    els.list = mk("div", "pvlist");
    box.append(tabs, els.list);
    drawList();
    P.measure();
  }
  function drawList() {
    const l = els.list;
    if (!l) return;
    l.textContent = "";
    const q = S.q.toLowerCase();
    if (S.tab === "page") {
      const rows = [
        ["Title", S.title || "—"],
        ["Address", S.url || "—"],
        [
          "Viewport",
          (S.cw || "fit") +
            (S.ch ? " × " + S.ch : "") +
            (S.scale && S.scale < 1 ? " at " + Math.round(S.scale * 100) + "%" : ""),
        ],
        ["Load time", S.loadMs >= 0 ? S.loadMs + " ms" : "—"],
        [
          "Engine",
          S.engine === "separate" ? osT("own WebView2 engine") : osT("shared WebView2 engine, separate renderer"),
        ],
        [
          "Sign-ins",
          S.keep
            ? osT("Kept on this PC, separate from Chilli and your browsers")
            : S.imported
              ? "Imported from a file; forgotten when you close the preview"
              : "None from Chilli or your browsers; forgotten when you close the preview",
        ],
        ["Blocked requests", S.blocked ? S.blocked + " (" + S.blockedHosts.join(", ") + ")" : "none"],
        ["Agent access", S.agent ? "on" : S.paused ? "blocked while signed in" : "off"],
      ];
      for (const [k, v] of rows) {
        const r = mk("div", "pvrow kv");
        r.append(mk("b", null, k), mk("span", null, v));
        l.appendChild(r);
      }
      return;
    }
    if (S.tab === "console") {
      const list = S.cons
        .filter(
          e =>
            (S.lvl === "all" || e.level === S.lvl) &&
            (!q || e.text.toLowerCase().includes(q) || e.url.toLowerCase().includes(q)),
        )
        .slice(-CONSOLE_SHOWN);
      if (!list.length)
        l.appendChild(mk("div", "pvnone", S.cons.length ? "Nothing matches" : "No console messages yet"));
      for (const e of list) {
        const r = mk("div", "pvrow " + e.level);
        r.append(mk("span", "tm", e.time), mk("span", "tx", e.text));
        if (e.url) r.appendChild(mk("span", "src", e.url.replace(/^.*\//, "") + ":" + e.line));
        r.title = e.url ? e.url + ":" + e.line : "";
        l.appendChild(r);
      }
    } else {
      const list = S.net.filter(e => !q || e.url.toLowerCase().includes(q)).slice(-NET_SHOWN);
      if (!list.length)
        l.appendChild(mk("div", "pvnone", S.net.length ? "Nothing matches" : "No failed, blocked or slow requests"));
      for (const e of list) {
        const r = mk("div", "pvrow " + (e.blocked ? "warn" : e.error || e.status >= 400 ? "error" : "info"));
        r.append(
          mk("span", "tm", e.time),
          mk("span", "st", e.blocked ? "blocked" : e.error ? "failed" : String(e.status || "")),
          mk("span", "mt", e.method),
          mk("span", "tx", e.url),
          mk("span", "src", (e.error ? e.error + " · " : "") + (e.ms ? e.ms + " ms" : "")),
        );
        r.title = e.url;
        l.appendChild(r);
      }
    }
    l.scrollTop = l.scrollHeight;
  }

  // ---------------- host events ----------------
  P.onHost = function (o) {
    switch (o.ev) {
      case "state": {
        const was = S.url;
        S.open = o.open;
        S.creating = o.creating;
        S.blank = !!o.blank;
        S.keep = !!o.keep;
        S.imported = !!o.imported;
        S.signed = !!o.signed;
        S.signGen = o.signGen;
        S.paused = !!o.agentPaused;
        S.url = o.blank ? "" : o.url || "";
        S.title = o.title || "";
        S.back = o.back;
        S.fwd = o.fwd;
        S.loading = o.loading;
        S.loadMs = o.loadMs;
        S.blocked = o.blocked;
        S.blockedHosts = o.blockedHosts || [];
        S.external = o.external;
        S.agent = o.agent;
        S.engine = o.engine;
        S.watch = o.watch;
        S.error = o.error || "";
        S.suspended = o.suspended;
        if (S.url && S.url !== was && previewCheck(S.url, allowHosts()).ok)
          window.previewRemember && previewRemember(S.url);
        drawBar();
        if (S.panel && S.tab === "page") drawList();
        window.drawPreviewChip && drawPreviewChip();
        sendRect(true);
        break;
      }
      case "refused":
        banner(
          "err",
          "Not opened: " + o.why + " (" + o.url + ")",
          /^https?:/i.test(o.url) ? [["Open in your browser", () => openExternal(o.url)]] : [],
        );
        break;
      case "blockedNav":
        banner(
          "warn",
          (o.popup ? "A new window was blocked: " : o.redirect ? "A redirect was blocked: " : "Blocked: ") +
            o.url +
            " (" +
            o.why +
            ")",
          o.external ? [["Open in your browser", () => openExternal(o.url)]] : [],
        );
        break;
      case "askPort":
        askSafe(
          "Open port " + o.port + " in the signed-in preview?",
          "You have not opened " +
            o.host +
            ":" +
            o.port +
            osT(
              " since Chilli started. The preview is signed in, and a sign-in for this PC goes to every port on it. Open it only if you know what runs there.",
            ),
          [
            ["Cancel", null],
            ["Open port " + o.port, "go", () => P.go(o.url, { typed: true })],
          ],
        );
        break;
      case "certError":
        banner(
          "err",
          "The certificate of " + o.key + " is not trusted (" + o.status + "). The page shows the browser's error.",
          [
            [
              "Trust for this session",
              () =>
                choose(
                  "Trust this certificate?",
                  "Only do this for your own local dev server. The certificate of " +
                    o.key +
                    " (SHA-256 " +
                    o.fp.slice(0, 16) +
                    "…) will be accepted until Chilli closes.",
                  [
                    ["Cancel", null],
                    ["Trust", "danger", () => send({ op: "trustCert", key: o.key, fp: o.fp })],
                  ],
                ),
            ],
          ],
        );
        break;
      case "unavailable":
        // the program has no preview (yet)
        S.none = true;
        S.open = S.creating = S.loading = false;
        drawBar();
        break;
      case "notice":
        banner("info", o.text, [], NOTICE_MS);
        break;
      case "log": {
        if (o.reset) {
          S.cons = [];
          S.net = [];
        }
        S.cons = S.cons.concat(o.console || []);
        if (S.cons.length > CONSOLE_KEPT) S.cons = S.cons.slice(-CONSOLE_KEPT);
        S.net = S.net.concat(o.net || []);
        if (S.net.length > NET_KEPT) S.net = S.net.slice(-NET_KEPT);
        S.errN =
          S.cons.filter(e => e.level === "error").length +
          S.net.filter(e => !e.blocked && (e.error || e.status >= 400)).length;
        drawBar();
        if (S.panel) drawList();
        break;
      }
      case "agentCall":
        if (els.ag) {
          els.ag.classList.add("flash");
          clearTimeout(flashT);
          flashT = setTimeout(() => els.ag && els.ag.classList.remove("flash"), 1200);
        }
        break;
    }
  };

  // ---------------- API used by preview-boot.js / the palette ----------------
  P.show = function () {
    if (!root || !document.body.contains(root)) mount();
    send({ op: "keys", list: Object.keys(KEYMAP) });
    layout();
    sendRect(true);
  };
  P.focusBar = function (prefill) {
    if (!root) return;
    if (!S.open && prefill && !els.url.value) {
      els.url.value = prefill;
      typed = false;
    }
    setTimeout(() => {
      els.url.focus();
      els.url.select();
    }, 0);
  };
  // o: {typed} the user wrote the address or said yes to its port, {agent} an agent asked for it
  P.go = function (raw, o) {
    const u = previewFromInput(raw);
    if (!u) return;
    const r = previewCheck(u, allowHosts());
    if (!r.ok) {
      banner(
        "err",
        "Not opened: " + r.why,
        /^https?:\/\//i.test(u) && !/@/.test(u) ? [["Open in your browser", () => openExternal(u)]] : [],
      );
      return;
    }
    S.banner = null;
    if (!S.open) S.creating = true;
    drawBar();
    send(Object.assign({ op: "open", url: r.url }, o));
    if (els.url) els.url.blur();
  };
  // stays until dismissed (the "delete the file" reminder)
  P.remind = function (text, btns) {
    S.note = { kind: "warn", text, btns };
    S.banner = null;
    drawBanner();
  };
  P.nav = dir => send({ op: "nav", dir });
  P.shot = () => {
    if (!S.open) return toast("Open a preview first");
    send({ op: "shot" });
  };
  P.copyLog = () => {
    if (!S.open) return toast("Open a preview first");
    send({ op: "copyLog" });
  };
  P.panel = function (on) {
    S.panel = !!on;
    send({ op: "panel", on: S.panel });
    drawPanel();
    drawBar();
  };
  P.leave = function () {
    if (!root) return;
    S.shown = false;
    send({ op: "rect", x: 0, y: 0, w: 0, h: 0, dpr: 1, zoom: 1, show: false, away: true });
    S.lastRect = "";
    $("#vb").classList.remove("full");
    unmount();
  };
  P.close = function () {
    send({ op: "close" });
    S.open = false;
    S.url = "";
    S.title = "";
    S.cons = [];
    S.net = [];
    S.errN = 0;
    S.panel = false;
    S.banner = null;
    S.blank = false;
    S.lastRect = "";
    unmount();
    window.drawPreviewChip && drawPreviewChip();
  };
  P.isOpen = () => S.open || S.creating;
  P.url = () => S.url;
  window.Preview = P;
})();
