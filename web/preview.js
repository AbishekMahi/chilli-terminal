// The preview pane, loaded on first use by preview-boot.js. The page shown is not in this document: the window places a separate
// browser control (own profile, allow-list) over the .pvframe box and is told where that box is (ResizeObserver, no polling).
// The control draws above everything here, so while a menu, dialog or panel overlaps the box (MutationObserver) a picture of the
// page takes its place.
// Every session has its own preview with one or more tabs, and every tab its own state (S is the one on the screen).
// Everything shown here comes from the window as data and is put in the page with textContent only.
(function () {
  "use strict";
  const fresh = (sid, n) => ({
    sid,
    n: n || 1, // the number of the tab in its session
    was: "", // the site that its picture is of
    open: false,
    creating: false,
    asleep: false,
    waiting: false,
    fail: "",
    http: 0,
    cert: null,
    url: "",
    title: "",
    back: false,
    fwd: false,
    loading: false,
    loadMs: -1,
    blocked: 0,
    blockedHosts: [],
    blockedSome: false,
    external: true,
    web: false, // it shows a website
    before: "", // the page of this PC that led to it
    pick: null, // {info: what was picked, q: the question, pic: with the picture}
    agent: false,
    act: false,
    agentWeb: false, // they may use the whole browser of this session: websites and tabs too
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
    still: 0, // the number of the picture that is awaited; the page stays until it is here. -1: asked, not awaited any more
    shown: false,
    banner: null,
    note: null,
    blank: false,
    keep: false,
    imported: false,
    signed: false,
    signGen: 0,
    secret: false, // incognito
    lab: false, // incognito, and an agent opened it: it can read everything in it
    paused: false,
    lastRect: "",
    errN: 0,
  });
  const MAX_TABS = 8,
    TAB_PAUSE_MS = 700; // a page that opens many at once gets one
  const groups = new Map(); // by session: {list: its tabs, cur: the one in front, next: the number of the next one}
  function groupOf(id) {
    let g = groups.get(id);
    if (!g) {
      const s = fresh(id);
      groups.set(id, (g = { list: [s], cur: s, next: 2 }));
      bringBack(id, g);
    }
    return g;
  }
  // The tabs of the last time. They sleep until they are looked at, so this costs no memory.
  function bringBack(id, g) {
    const kept = store.get("preview.tabs", {})[id];
    if (!kept || !Array.isArray(kept.tabs) || (typeof byId !== "undefined" && !byId[id])) return;
    const list = kept.tabs
      .filter(x => x && typeof x.u === "string" && previewCheck(x.u, allowHosts(), !!x.w).ok)
      .slice(0, MAX_TABS)
      .map((x, i) =>
        Object.assign(fresh(id, i + 1), { url: x.u, web: !!x.w, title: String(x.t || "").slice(0, 120), asleep: true }),
      );
    if (!list.length) return;
    g.list = list;
    g.cur = list[kept.cur] || list[0];
    g.next = list.length + 1;
    for (const s of list) J({ t: "preview", op: "later", sid: id, tab: s.n, url: s.url, web: s.web });
  }
  // Never an incognito tab, one with imported sign-ins, or a key in an address.
  const KEYS_IN =
    /[?&#;](?:[^=&#]*(?:token|code|key|secret|sess|sid|jwt|bearer|auth|sig|pass|state|ticket|nonce|otp|reset|invite)[^=&#]*=|[^=&#]*=[^&#]{24})/i;
  const LONG_URL = 2048;
  let keepT = 0;
  function keepTabs() {
    if (!keepT) keepT = setTimeout(keepNow, 400);
  }
  function keepNow() {
    clearTimeout(keepT);
    keepT = 0;
    const all = store.get("preview.tabs", {}),
      was = JSON.stringify(all);
    for (const [id, g] of groups) {
      const list = g.list.filter(s => s.url && !s.secret && !s.imported);
      if (list.length)
        all[id] = {
          cur: Math.max(0, list.indexOf(g.cur)),
          tabs: list.map(s => ({
            u: s.url.length > LONG_URL || KEYS_IN.test(s.url) ? previewPlainUrl(s.url) : s.url,
            w: s.web ? 1 : 0,
            t: s.url.includes(s.title) ? "" : String(s.title || "").slice(0, 120), // no title yet: the address, which may hold a key
          })),
        };
      else delete all[id];
    }
    if (JSON.stringify(all) !== was) store.set("preview.tabs", all);
  }
  addEventListener("pagehide", keepNow);
  let S = fresh(0),
    quiet = false, // S is a session that is not on the screen, so nothing is drawn
    maxed = false;
  const PRESETS = {
    fit: null,
    phone: { w: 400, h: 860, l: "Phone" },
    tablet: { w: 820, h: 1180, l: "Tablet" },
    desktop: { w: 1440, h: 900, l: "Desktop" },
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
  const send = o => J(Object.assign({ t: "preview", sid: S.sid, tab: S.n }, o));
  const plain = u => u.replace(/^https?:\/\//, "").replace(/\/$/, "");

  // ---------------- build ----------------
  function mount() {
    const b = $("#vb");
    b.textContent = "";
    b.classList.add("full");
    b.style.overflow = "hidden";
    root = mk("div", "pv");
    els = {};
    const bar = mk("div", "pvbar");
    els.back = ib("left", "Back", () => (S.back ? P.nav("back") : P.go(S.before, { typed: true })));
    els.fwd = ib("right", "Forward", () => P.nav("forward"));
    els.rel = ib("refresh", "Reload (F5 in the page)", () => P.nav(S.loading ? "stop" : "reload"));
    els.box = mk("div", "pvbox");
    els.site = mk("button", "pvst");
    els.site.title = "About this page";
    els.site.onclick = siteMenu;
    els.url = mk("input", "pvurl");
    els.url.spellcheck = false;
    els.url.placeholder = "Search or address";
    els.url.setAttribute("aria-label", "Address");
    typed = false;
    els.sug = PvBar.attach(els.url, els.box, (u, own) => P.go(u, own ? { typed: true, bar: true } : {}));
    els.url.oninput = () => {
      typed = true;
      els.sug.open();
    };
    // like every browser: short while it is only read, whole and selected when it is clicked
    els.url.onfocus = () => {
      if (!typed) els.url.value = S.url;
      els.url.select();
    };
    els.url.onpointerdown = e => {
      if (document.activeElement === els.url) return;
      e.preventDefault();
      els.url.focus();
    };
    els.url.onblur = () => {
      els.sug.close();
      if (!els.url.value.trim()) typed = false;
      drawBar();
    };
    els.url.onkeydown = e => {
      if (els.sug.key(e)) return void (e.preventDefault(), e.stopPropagation());
      if (e.key === "Enter") {
        e.preventDefault();
        els.sug.close();
        P.go(els.url.value, { typed, bar: true });
      } else if (e.key === "Escape") {
        e.preventDefault();
        typed = false;
        els.url.blur();
      }
    };
    els.dev = ib("fit", "Page size", sizeMenu);
    els.dev.classList.add("pvdev");
    els.pick = ib("pick", "", () => P.pick(!(S.pick && !S.pick.info)));
    els.rot = ib("rotate", "Turn the page sideways", () => {
      S.rot = !S.rot;
      store.set("preview.rot", S.rot);
      layout();
    });
    els.max = ib("grow", "", () => P.max(!maxed));
    els.dbg = ib("term", "Console and network (errors are counted here)", () => P.panel(!S.panel));
    els.dbgN = mk("i", "pvn");
    els.dbg.appendChild(els.dbgN);
    els.more = ib("more", "More", e => moreMenu(e));
    els.box.append(els.site, els.url);
    bar.append(els.back, els.fwd, els.rel, els.box, els.dbg, els.pick, els.rot, els.dev, els.max, els.more);
    els.msg = mk("div", "pvmsg");
    els.ask = mk("div", "pvask");
    els.ask.hidden = true;
    els.stage = mk("div", "pvstage");
    els.frame = mk("div", "pvframe");
    els.ph = mk("div", "pvph");
    els.ph.setAttribute("role", "status");
    els.phH = mk("div", "h");
    els.phT = mk("div", "t");
    els.phL = mk("div", "pvseen");
    els.start = mk("div", "pvstart");
    els.ph.append(els.phH, els.phT, els.phL, els.start);
    els.still = mk("img", "pvstill");
    els.still.alt = "";
    els.still.hidden = true;
    els.frame.append(els.ph, els.still);
    els.info = mk("div", "pvinfo");
    els.stage.append(els.frame, els.info);
    els.dbgBox = mk("div", "pvdbg");
    const foot = (els.foot = mk("div", "pvfoot"));
    els.blk = mk("button", "pvblk", "Blocked requests");
    els.blk.onclick = () => {
      P.panel(true);
      setTab("network");
    };
    els.ag = mk("button", "pvag", "Agent access");
    els.ag.onclick = () => setAgent(!(S.agent || agentsAll()));
    els.eng = mk("span", "pveng");
    foot.append(els.blk, els.eng, mk("span", "sp"));
    PvSteps.mount(foot, {
      sid: () => S.sid,
      menu: menuAt,
      off: () => setAgent(false),
      draw: () => drawBar(),
    });
    foot.append(els.ag);
    root.append(bar, els.msg, els.stage, els.ask, els.dbgBox, foot);
    b.appendChild(root);
    $("#view").classList.add("pvon");
    $("#view").addEventListener("keydown", onKeys);
    // the console, a message or a dragged edge leaves less room: a phone or tablet is scaled again
    ro = new ResizeObserver(() => !quiet && layout());
    ro.observe(els.stage);
    ro.observe(document.body);
    watchOverlays();
    drawBar();
    drawPanel();
    layout();
    drawMax();
    drawPick();
  }
  function unmount() {
    if (maxed) P.max(false);
    if (ro) {
      ro.disconnect();
      ro = null;
    }
    if (mo) {
      mo.disconnect();
      mo = null;
    }
    if (els.sug) els.sug.close();
    if (els.url) els.url.onblur = null;
    $("#view").classList.remove("pvon");
    $("#view").removeEventListener("keydown", onKeys);
    if (root) root.remove();
    root = null;
    els = {};
  }

  // The keys of every browser, while the preview has the keyboard. In the page itself the window sends them (preview-boot.js).
  function onKeys(e) {
    if (e.altKey || e.shiftKey || !Os.mod(e)) return;
    const k = e.key.toLowerCase();
    if (k !== "l" && k !== "t" && k !== "r") return; // closing a tab is a key of the whole viewer
    e.preventDefault();
    e.stopPropagation();
    P.key(k);
  }
  P.key = k => {
    if (k === "l") P.focusBar();
    else if (k === "t") P.newTab();
    else if (k === "r") P.nav("reload");
    else if (k === "w") P.closeTab(S.n);
  };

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

  // ---------------- fill the window: only the pane grows, the terminals behind it keep their size and run on ----------------
  function drawMax() {
    if (!els.max) return;
    const l = maxed ? "Back to the pane (Esc)" : "Fill the window (" + keyName(CFG.keys.previewMax || "") + ")";
    els.max.innerHTML = svg(maxed ? "shrink" : "grow");
    els.max.title = l;
    els.max.setAttribute("aria-label", l);
    els.max.setAttribute("aria-pressed", String(maxed));
  }
  function onEsc(e) {
    if (e.key !== "Escape" || e.target === els.url || $("#menu").classList.contains("on") || S.overlay) return;
    e.preventDefault();
    e.stopPropagation();
    P.max(false);
  }
  P.max = function (on) {
    on = !!on && !!root;
    if (on === maxed) return;
    maxed = on;
    if (on) $("#view").style.setProperty("--pvtop", Math.round($("#body").getBoundingClientRect().top) + "px");
    document.body.classList.toggle("pvmax", on);
    document[on ? "addEventListener" : "removeEventListener"]("keydown", onEsc, true);
    drawMax();
    layout();
    sendRect(true); // Esc in the page has to know
  };
  P.isMax = () => maxed;

  // ---------------- pick a part of the page and ask about it ----------------
  const withAsk = () =>
    window.PvAsk ? Promise.resolve() : loadScript("preview-ask.js").catch(() => toast("This part could not load"));
  function drawPick() {
    if (!els.pick || quiet) return;
    const on = !!S.pick,
      l = "Pick a part of the page and ask about it (" + keyName(CFG.keys.previewPick || "") + ")";
    els.pick.classList.toggle("on", on);
    els.pick.title = l;
    els.pick.setAttribute("aria-label", l);
    els.pick.setAttribute("aria-pressed", String(on));
    if (window.PvAsk)
      PvAsk.draw(els.ask, S, { send, close: () => P.pick(false), again: () => P.pick(true), draw: drawPick });
    P.measure();
  }
  P.pick = function (on) {
    if (on && (!S.open || S.blank || S.fail)) return toast("Open a page first, then pick a part of it");
    const s = S,
      q = s.pick ? s.pick.q : "";
    s.pick = on ? { info: null, q, pic: true, why: "", busy: false } : null;
    send({ op: "pick", on: !!on });
    withAsk().then(() => s === S && drawPick());
  };

  // ---------------- device presets (host viewport size + zoom; nothing is injected into the page) ----------------
  function dims() {
    let d = S.preset === "custom" ? { w: S.custom.w, h: S.custom.h, l: "custom" } : PRESETS[S.preset];
    if (!d) return null;
    return S.rot ? { w: d.h, h: d.w, l: d.l } : d;
  }
  function setPreset(v) {
    S.preset = v;
    store.set("preview.preset", v);
    layout();
  }
  const SIZES = { fit: "Fit the pane", phone: "Phone", tablet: "Tablet", desktop: "Desktop", custom: "Custom size" };
  P.size = setPreset;
  function sizeMenu(e) {
    menuAt(e, add => {
      for (const k of ["fit", "phone", "tablet", "desktop"]) {
        const d = PRESETS[k];
        add(SIZES[k] + (d ? "  " + d.w + " × " + d.h : ""), () => setPreset(k), S.preset === k);
      }
      add("Custom size…", () => askCustom(), S.preset === "custom");
    });
  }
  function askCustom() {
    ask("Width x height in CSS pixels (for example 375x667)", S.custom.w + "x" + S.custom.h, v => {
      const m = /^\s*(\d{2,4})\s*[x×*, ]\s*(\d{2,5})\s*$/i.exec(v || "");
      if (!m) {
        toast("Type a size like 375x667");
        return;
      }
      S.custom = { w: Math.min(3840, Math.max(200, +m[1])), h: Math.min(10000, Math.max(200, +m[2])) };
      store.set("preview.custom", S.custom);
      setPreset("custom");
    });
  }
  function layout() {
    if (!root || quiet) return;
    const d = dims(),
      l = "Page size: " + (d ? SIZES[S.preset] + ", " + d.w + " × " + d.h : "as wide as this pane");
    els.dev.innerHTML = svg({ fit: "fit", custom: "desktop" }[S.preset] || S.preset);
    els.dev.title = l;
    els.dev.setAttribute("aria-label", l);
    els.dev.classList.toggle("on", !!d);
    const st = els.stage;
    const aw = Math.max(50, st.clientWidth - 16),
      ah = Math.max(50, st.clientHeight - 44);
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

  // ---------------- a picture of the page while something of Chilli lies over it ----------------
  const STILL_WAIT_MS = 400;
  let stillN = 0,
    stillT = 0;
  function askStill() {
    const s = S,
      n = (s.still = ++stillN);
    send({ op: "still", n });
    clearTimeout(stillT);
    stillT = setTimeout(() => s.still === n && endStill(s), STILL_WAIT_MS);
  }
  function endStill(s) {
    s.still = -1; // asked once for each menu, else a page without a picture would stay above it
    if (s === S) sendRect();
  }
  async function onStill(o) {
    const s = S,
      img = els.still;
    if (quiet || !img || !o.picture || s.still !== o.n) return;
    img.src = o.picture;
    await img.decode().catch(() => {});
    if (s.still !== o.n) return;
    img.hidden = false;
    endStill(s);
  }
  // The page is back above it, so it is not seen going.
  function dropStill() {
    const img = els.still;
    if (!img || img.hidden) return;
    setTimeout(() => {
      if (S.shown) img.hidden = true;
      if (S.shown) img.removeAttribute("src");
    }, 250);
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
    if (!root || !els.frame || quiet) return;
    const r = els.frame.getBoundingClientRect();
    const viewOn = $("#view").classList.contains("on") && V.path === PVP;
    // the browser control covers the page, so the toast and the tour card move left of the viewer while it shows; in a narrow
    // window there is no room for that, and the tour hides the preview until it is closed
    const vl = $("#view").getBoundingClientRect().left,
      side = viewOn && S.open && vl >= 360;
    document.body.classList.toggle("pvside", side);
    if (side) document.body.style.setProperty("--pvr", Math.round(innerWidth - vl) + "px");
    S.overlay = viewOn && overlayOver(r);
    const page = viewOn && S.open && !S.blank && !S.fail && !S.waiting && r.width > 4 && r.height > 4;
    if (!page || !S.overlay) S.still = 0;
    else if (S.shown && !S.still && els.still.hidden) askStill();
    const show = page && (!S.overlay || S.still > 0);
    if (!page) els.still.hidden = true;
    else if (!S.overlay) dropStill();
    if (show !== S.shown) {
      S.shown = show;
      drawPh();
    }
    // in the steps in which the system places a page, so that it does not round the width once more: a Mac takes whole points only
    const dots = devicePixelRatio || 1,
      step = window.CHILLI_OS === "mac" ? 1 : dots,
      snap = v => Math.round(v * step) / step;
    const msg = {
      op: "rect",
      x: snap(r.left),
      y: snap(r.top),
      w: snap(r.width),
      h: snap(r.height),
      dpr: dots,
      // from the box as it is drawn: the interface size of Chilli makes it smaller or larger too
      // a hair less, because a width of 399.99 counts as 399
      zoom: S.cw ? (snap(r.width) - 0.02) / S.cw : 1,
      show,
      away: !viewOn,
      max: maxed,
      accent: PvSteps.accent(),
      cursor: PvSteps.cursorOn(),
      ask: PvSteps.asksFirst(),
      cw: S.cw || Math.round(r.width),
      ch: S.ch || Math.round(r.height),
    };
    const key = JSON.stringify(msg);
    if (key !== S.lastRect || force) {
      S.lastRect = key;
      send(msg);
    }
  }
  // What Chilli shows in place of a page that did not open. {a} is the address.
  const RETRY = "Chilli keeps looking and opens the page when it is up.";
  const FAILS = {
    down: ["Nothing answers at {a}", "Start your dev server.", true],
    slow: ["{a} takes too long to answer", "Something runs there but has not sent a page yet.", true],
    broken: ["{a} did not send a page", "The server closed the connection, or it does not speak http here.", true],
    cert: ["The certificate of {a} is not trusted", "This is normal for your own dev server with https."],
    name: ["There is no site called {a}", "Check the address."],
    missing: ["This file could not be opened", "It may have been moved or deleted."],
    stopped: ["Loading was stopped", ""],
    crashed: ["The page stopped working", "Your sessions are not affected."],
    other: ["The page did not open", ""],
  };
  function failCard() {
    const f = FAILS[S.fail] || FAILS.other,
      web = /^https?:/.test(S.url),
      a = web ? plain(S.url).replace(/[/?#].*$/, "") : S.url,
      c = web ? previewCheck(S.url, allowHosts()) : null,
      waits = f[2] && c && c.ok && c.cls === "loopback";
    const btns = [];
    if (S.fail === "cert" && S.cert) btns.push(["Trust it until Chilli closes…", () => trust(S.cert)]);
    else
      btns.push([S.fail === "crashed" || S.fail === "stopped" ? "Load it again" : "Try again", () => P.nav("reload")]);
    if (S.fail === "broken" && /^http:/.test(S.url))
      btns.push(["Try https", () => P.go(S.url.replace(/^http:/, "https:"))]);
    if (web) btns.push(["Open in your browser", () => send({ op: "external", url: S.url })]);
    return [f[0].replace("{a}", a), [f[1], waits ? RETRY : ""].filter(Boolean).join(" "), btns];
  }
  function trust(o) {
    const sid = S.sid;
    choose(
      "Trust this certificate?",
      "Only do this for your own local dev server. The certificate of " +
        o.key +
        " (SHA-256 " +
        o.fp.slice(0, 16) +
        "…) will be accepted until Chilli closes.",
      [
        ["Cancel", null],
        ["Trust", "danger", () => send({ op: "trustCert", key: o.key, fp: o.fp, sid })],
      ],
    );
  }
  function drawPh() {
    if (!els.ph || quiet) return;
    let head = "",
      text = "",
      btns = [],
      fill = false;
    if (S.none) text = "The preview is not on the Mac yet.\nOpen the address in your browser instead.";
    else if (S.creating || S.asleep) text = "Opening " + (S.url ? plain(S.url) : "the preview") + "…";
    else if (S.fail) [head, text, btns] = failCard();
    else if (!S.open || S.blank) {
      fill = true;
    } else if (S.waiting) text = "Opening " + plain(S.url) + "…";
    // the same card is not drawn twice, so a button keeps the focus and a screen reader says it once
    els.ph.classList.toggle("new", fill);
    const key = JSON.stringify([S.sid, head, text, btns.map(b => b[0]), fill && [S.secret, previewSeen()]]);
    if (els.ph.dataset.key === key) return;
    els.ph.dataset.key = key;
    els.phH.textContent = head;
    els.phT.textContent = text;
    els.phL.textContent = "";
    els.start.textContent = "";
    if (fill)
      PvBar.start(
        els.start,
        u => P.go(u),
        S.secret,
        () => P.newTab("", { secret: true }),
      );
    for (const [l, fn, tip] of btns) {
      const b = mk("button", "pill", l);
      if (tip) b.title = tip;
      b.onclick = fn;
      els.phL.appendChild(b);
    }
  }

  // ---------------- tabs: drawn in the row of the viewer (preview-boot.js) ----------------
  const cur = () => (active && groups.get(active.id) && groups.get(active.id).cur) || null;
  let tabsKey = "";
  P.tabs = () => {
    const g = active && groups.get(active.id);
    return g
      ? g.list.map(s => ({
          n: s.n,
          loading: !!(s.loading || s.creating),
          icon: PvBar.iconOf(s.url),
          on: s === g.cur,
          title: s.title || (s.url ? plain(s.url) : s.secret ? "Incognito" : "New tab"),
          url: s.url,
          secret: s.secret,
        }))
      : [];
  };
  function drawTabs() {
    keepTabs();
    const key = JSON.stringify([S.sid, P.tabs()]);
    if (key === tabsKey || V.path !== PVP) return;
    tabsKey = key;
    drawVTabs();
  }
  // Another tab, or another session, comes to the front.
  function front(s) {
    if (S === s) return;
    const max = maxed && S.sid === s.sid,
      had = !!root;
    if (had) P.leave();
    S = s;
    groupOf(s.sid).cur = s;
    if (!had) return;
    P.show();
    if (max) P.max(true);
  }
  let tabAt = 0;
  // Without an address it is an empty one and waits for it.
  P.newTab = function (url, o) {
    if (!active) return;
    const g = groupOf(active.id);
    if (g.list.length >= MAX_TABS) {
      if (url) return P.go(url, o);
      return toast("There are " + MAX_TABS + " tabs already. Close one first");
    }
    const s = fresh(active.id, g.next++);
    if (o && o.secret) {
      s.secret = true;
      J({ t: "preview", op: "secret", sid: s.sid, tab: s.n });
    }
    g.list.splice(g.list.indexOf(g.cur) + 1, 0, s);
    front(s);
    if (url) P.go(url, o);
    else P.focusBar();
  };
  // numbers: the tabs from left to right
  P.orderTabs = function (numbers) {
    const g = active && groups.get(active.id);
    if (!g) return;
    g.list.sort((a, b) => numbers.indexOf(a.n) - numbers.indexOf(b.n));
    tabsKey = JSON.stringify([S.sid, P.tabs()]);
    keepTabs();
  };
  P.pickTab = function (n) {
    const g = active && groups.get(active.id),
      s = g && g.list.find(x => x.n === n);
    if (s) front(s);
  };
  P.closeTab = function (n) {
    const g = active && groups.get(active.id),
      i = g ? g.list.findIndex(x => x.n === n) : -1;
    if (i < 0) return;
    if (g.list.length < 2) return closeFile(PVP);
    const s = g.list[i];
    if (g.cur === s) front(g.list[i + 1] || g.list[i - 1]);
    g.list.splice(i, 1);
    J({ t: "preview", op: "close", sid: s.sid, tab: n, front: g.cur.n });
    drawTabs();
  };

  function dropTab(g, s, bring, before) {
    const i = g.list.indexOf(s);
    if (g.cur === s) bring((before && g.list[i - 1]) || g.list[i + 1] || g.list[i - 1]);
    g.list.splice(i, 1);
    J({ t: "preview", op: "close", sid: s.sid, tab: s.n, front: g.cur.n });
  }
  // A page that opened as a window of another one (a sign-in) closes itself: back to where it came from.
  function closeMe(sid, n) {
    const g = groups.get(sid),
      s = g && g.list.find(x => x.n === n);
    if (!s || g.list.length < 2) return;
    const from = g.list.find(x => x.n === s.from);
    dropTab(g, s, x => ((x = from || x), active && active.id === sid ? front(x) : (g.cur = x)), true);
    if (active && active.id === sid) drawTabs();
  }

  // An agent that may use the whole browser asks for the tabs of its session, or changes them. The session may not be on the screen.
  function agentTab(o, sid) {
    const answer = (g, why, d) =>
      J({
        t: "preview",
        op: "agentTab",
        sid,
        id: o.id,
        why: why || "",
        front: g ? g.cur.n : 0,
        tabs: g ? g.list.map(s => s.n) : [],
        w: d ? d.w : 0,
        h: d ? d.h : 0,
      });
    if (!byId[sid]) return answer(null, "no such session");
    if (o.what === "max" || o.what === "ask") {
      // the window belongs to what the user looks at
      if (!active || active.id !== sid)
        return answer(null, "the user is looking at another session, so this is not possible now");
      if (o.what === "max" && o.on === false) {
        P.max(false);
        return answer(groupOf(sid));
      }
      if (o.what === "ask" && !P.isOpen()) return answer(null, "no preview is open");
      if (V.path !== PVP) openFile(PVP);
      P.show();
      if (o.what === "max") P.max(true);
      else P.pick(true);
      return answer(groupOf(sid));
    }
    if (o.what === "closeAll") {
      if (active && active.id === sid && V.tabs.includes(PVP)) closeFile(PVP);
      else {
        const t = byId[sid];
        if (t.vs && t.vs.tabs) {
          const tabs = t.vs.tabs.filter(x => x !== PVP);
          t.vs = { ...t.vs, tabs, path: t.vs.path === PVP ? tabs[tabs.length - 1] || "" : t.vs.path };
        }
      }
      if (groups.has(sid)) P.close(sid);
      return answer(null);
    }
    const g = groupOf(sid),
      bring = s => (active && active.id === sid ? front(s) : (g.cur = s)),
      s = o.n ? g.list.find(x => x.n === o.n) : g.cur;
    if (o.what === "size") {
      // only this tab; what the user chose for new ones stays
      s.preset = o.size;
      s.rot = false;
      if (o.size === "custom") s.custom = { w: o.w, h: o.h };
      if (s === S && root && !quiet) layout();
      const d = o.size === "custom" ? s.custom : PRESETS[o.size];
      return answer(g, "", d);
    }
    if (o.what === "new") {
      if (g.list.length >= MAX_TABS) return answer(g, "there are " + MAX_TABS + " tabs already, close one first");
      const made = fresh(sid, g.next++);
      made.secret = !!o.secret;
      made.lab = !!(o.secret && o.lab);
      made.from = o.from;
      g.list.splice(g.list.indexOf(g.cur) + 1, 0, made);
      bring(made);
    } else if (o.what !== "list") {
      if (!s) return answer(g, "there is no tab " + o.n);
      if (o.what === "pick") bring(s);
      else {
        if (g.list.length < 2) return answer(g, "the last tab stays open");
        dropTab(g, s, bring);
      }
    }
    answer(g);
    if (active && active.id === sid) drawTabs();
  }

  // ---------------- bar / banners / footer ----------------
  function drawBar() {
    if (!root || quiet) return;
    els.back.disabled = !S.back && !(S.web && S.before);
    els.fwd.disabled = !S.fwd;
    els.rel.innerHTML = svg(S.loading ? "close" : "refresh");
    els.rel.title = S.loading ? "Stop" : "Reload";
    root.classList.toggle("load", !!(S.loading || S.creating));
    if (document.activeElement !== els.url && S.url) typed = false; // on an empty tab the words stay
    if (!typed) {
      const v = document.activeElement === els.url ? S.url : PvBar.short(S.url);
      if (els.url.value !== v) els.url.value = v;
    }
    const [icon, word] = !S.url
      ? ["search", "No page is open"]
      : /^https:/.test(S.url)
        ? S.fail === "cert"
          ? ["info", "The connection is not safe"]
          : ["lock", "Safe connection"]
        : /^http:/.test(S.url)
          ? S.web
            ? ["info", "Not a safe connection: others in the network can read along"]
            : ["desktop", "A page of this computer"]
          : ["file", "A file of this computer"];
    els.site.innerHTML = svg(icon);
    els.site.title = word;
    els.site.setAttribute("aria-label", word);
    els.site.disabled = !S.url;
    els.box.classList.toggle("bad", icon === "info");
    els.dbgN.textContent = S.errN ? String(S.errN > 99 ? "99+" : S.errN) : "";
    els.dbg.classList.toggle("on", S.panel);
    els.dbg.hidden = !S.panel && (S.web || !S.errN); // else in the … menu
    els.blk.hidden = !S.blocked;
    els.blk.textContent = S.blocked + (S.blockedSome ? "+" : "") + " request" + (S.blocked > 1 ? "s" : "") + " blocked";
    els.blk.title =
      S.web || S.external
        ? "Blocked, to protect this computer and your network: " + S.blockedHosts.join(", ")
        : "Files from other sites were blocked: " + S.blockedHosts.join(", ") + ". Allow them in the … menu.";
    if (S.blockedSome)
      els.blk.title += " Counted are pictures, scripts and styles: macOS does not tell about the others.";
    els.eng.textContent = S.open
      ? (S.lab
          ? "Incognito of an agent, it sees everything here"
          : S.secret
            ? "Incognito: nothing is kept"
            : S.web
              ? (S.agent ? "Website" : "Website, agents cannot see it") + (S.keep ? " · stays signed in" : "")
              : S.keep
                ? "Stays signed in"
                : S.imported
                  ? "Signed in until you close it"
                  : "Not signed in") +
        (S.external || S.web ? "" : " · other sites blocked") +
        (S.watch ? " · auto-reload" : "") +
        (S.suspended ? " · paused" : "") +
        (S.loadMs >= 0 ? " · loaded in " + S.loadMs + " ms" : "")
      : "";
    els.eng.title = els.eng.textContent;
    const live = PvSteps.draw(S.agent);
    els.ag.hidden = live || !!PvSteps.banner() || (!S.agent && (S.web || !S.paused));
    els.ag.classList.toggle("off", !S.agent && !agentsAll());
    els.ag.textContent = agentsAll()
      ? "Agents can use this browser"
      : S.act
        ? "Agents can use this preview"
        : S.agent
          ? "Agents can see this preview"
          : S.agentWeb
            ? "Agents cannot see this signed-in page"
            : "Agents blocked: signed in";
    els.ag.title =
      S.agent || agentsAll()
        ? "Agents (Claude and others, through Chilli) can read this preview" +
          (S.act ? ", click and type in it" : "") +
          (S.agentWeb ? ", open websites and use its tabs" : "") +
          ". Click to turn it off."
        : "The preview is signed in, so agents cannot see it. Click to allow it until you close the preview.";
    const none = !live && els.ag.hidden && els.blk.hidden && !(S.keep || S.imported || S.secret) && !S.watch;
    // it does not go while a page loads: the count of blocked requests starts again then, and the page would change its size twice
    if (!none || !S.loading) els.foot.classList.toggle("none", none);
    $("#vt").textContent = S.title ? "Preview: " + S.title : "Preview";
    drawTabs();
    drawPh();
    drawBanner();
  }
  function banner(kind, text, btns, ttl) {
    const s = S;
    s.banner = { kind, text, btns: btns || [] };
    drawBanner();
    clearTimeout(s.bt);
    if (ttl)
      s.bt = setTimeout(() => {
        s.banner = null;
        if (s === S) drawBanner();
      }, ttl);
  }
  // A server's own error page is shown, but it can be empty, so the number is said too.
  const httpNote = () =>
    S.http && S.http !== S.httpSeen && !S.fail
      ? {
          kind: "warn",
          text:
            "The server answered with error " +
            S.http +
            (S.http === 404 ? " (there is no such page)." : S.http >= 500 ? " (the server has a problem)." : "."),
          btns: [["Reload", () => P.nav("reload")]],
        }
      : null;
  // On the sign-in page of a website, before the user signs in for nothing: the preview would forget it.
  const SIGN_IN =
    /^https?:\/\/(?:(?:accounts?|login|signin|auth|sso)\.|[^?#]*\/(?:log[-_]?in|sign[-_]?in|sso)(?:[/.?#]|$))/i;
  let signLater = false; // until Chilli starts again
  const signNote = () =>
    S.web &&
    !S.keep &&
    !S.secret &&
    !S.imported &&
    !S.fail &&
    !signLater &&
    SIGN_IN.test(S.url) &&
    !store.get("preview.signAsk")
      ? {
          kind: "info",
          text: "The preview forgets this sign-in when you close it. Do you want to stay signed in?",
          btns: [
            [
              "Stay signed in…",
              () =>
                withSignin()
                  .then(x => x.askKeep(true, true))
                  .catch(() => {}),
            ],
            [
              "Don't ask again",
              () => {
                store.set("preview.signAsk", "no");
                drawBanner();
              },
            ],
          ],
        }
      : null;
  function drawBanner() {
    if (!root || quiet) return;
    const m = els.msg;
    m.textContent = "";
    const held = PvSteps.banner();
    const b =
      held ||
      S.banner ||
      (S.error
        ? { kind: "err", text: S.error, btns: [["Reload", () => P.nav("reload")]] }
        : S.note || signNote() || httpNote());
    m.hidden = !b;
    if (!b) return P.measure();
    m.className = "pvmsg " + b.kind;
    const t = mk("span", "t", b.text);
    m.appendChild(t);
    for (const [l, fn] of b.btns) {
      const x = mk("button", "pill" + (held && fn === held.btns[0][1] ? " go" : ""), l);
      x.onclick = fn;
      m.appendChild(x);
    }
    if (held) return P.measure(); // only an answer ends it
    const c = mk("button", "pvc", "×");
    c.title = "Dismiss";
    c.setAttribute("aria-label", "Dismiss");
    c.onclick = () => {
      if (!S.banner && !S.error) {
        if (S.note) S.note = null;
        else if (signNote()) signLater = true;
        else S.httpSeen = S.http;
      }
      S.banner = null;
      S.error = "";
      drawBanner();
    };
    m.appendChild(c);
    P.measure();
  }
  function openExternal(url) {
    choose("Open in your browser?", "Open this address in your default browser?\n\n" + url, [
      ["Cancel", null],
      ["Open in browser", "go", () => send({ op: "external", url })],
    ]);
  }
  // The menu under a button; fill(add) puts its lines in.
  function menuAt(e, fill, fromLeft) {
    const m = $("#menu"),
      r = e.currentTarget.getBoundingClientRect();
    m.textContent = "";
    const add = (l, fn, on) => {
      const d = mk("div", null, (on === undefined ? "" : on ? "✓ " : "   ") + l);
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.appendChild(d);
      return d;
    };
    // something that is on or off: the row says which
    add.sw = (l, fn, on, icon) => {
      const d = add(l, fn);
      if (icon) d.dataset.icon = icon;
      d.setAttribute("role", "menuitemcheckbox");
      d.setAttribute("aria-checked", String(!!on));
      d.append(mk("span", "pvsw" + (on ? " on" : ""), on ? "On" : "Off"));
    };
    add.line = () => m.appendChild(mk("div", "msep"));
    fill(add);
    m.style.top = r.bottom + 4 + "px";
    m.style.bottom = "";
    m.style.left = "4px";
    m.classList.add("on");
    // placed once its icons are in: they widen it
    queueMicrotask(() => {
      const w = m.offsetWidth;
      m.style.left = Math.max(4, Math.min(fromLeft ? r.left : r.right - w, innerWidth - w - 8)) + "px";
    });
    e.stopPropagation();
  }
  // What the picture in front of the address says, in words.
  function siteMenu(e) {
    menuAt(
      e,
      add => {
        const m = $("#menu"),
          i = mk("p", "pvsite1");
        i.append(
          mk("b", null, PvBar.hostOf(S.url) || "File"),
          mk("span", null, els.site.title + ". " + els.eng.textContent + "."),
        );
        m.appendChild(i);
        add("Copy the address", () =>
          navigator.clipboard.writeText(S.url).then(
            () => toast("Address copied"),
            () => toast("Could not copy"),
          ),
        );
        if (/^https?:/.test(S.url)) add("Open in your browser", () => send({ op: "external", url: S.url }));
      },
      true,
    );
  }
  const moreMenu = e => menuAt(e, moreItems);
  function moreItems(add) {
    add("New tab", () => P.newTab());
    add("New incognito tab", () => P.newTab("", { secret: true })).dataset.icon = "incognito";
    add("Open in your browser", () => {
      if (/^https?:/.test(S.url || "")) send({ op: "external", url: S.url });
      else toast("Nothing to open");
    });
    add("Screenshot (copy PNG)", () => P.shot());
    add("Copy console log", () => P.copyLog());
    add.line();
    add.sw("Console and network", () => P.panel(!S.panel), S.panel);
    add.sw("Auto-reload on file changes", () => setWatch(!S.watch), S.watch);
    if (!S.web)
      add.sw(
        "Files from other sites",
        () => {
          send({ op: "sites", on: !S.external });
          if (S.url) P.nav("reload");
        },
        S.external,
        "globe",
      );
    add.sw("Let agents use the browser", () => setAgent(!agentsOn()), agentsOn(), "agent");
    if (!S.secret) {
      const sg = f => () =>
        withSignin()
          .then(f)
          .catch(() => {});
      add.sw(
        "Stay signed in",
        sg(x => x.askKeep(!S.keep)),
        S.keep,
        "lock",
      );
      add.line();
      if (!S.web)
        add(
          "Import sign-ins from a file…",
          sg(x => x.askImport()),
        ).dataset.icon = "file";
      if (S.keep || S.imported)
        add(
          S.keep ? "Delete saved sign-ins…" : "Forget imported sign-ins…",
          sg(x => x.askForget()),
        ).dataset.icon = "trash";
    }
    add.line();
    add("Close the preview", () => closeFile(PVP));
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
  // One switch for everything: websites, tabs, reading, clicking and typing. A signed-in page of this PC needs a yes of its own.
  // agentsOn: they have some access here. agentsAll: nothing is left to ask for.
  const agentsOn = () => S.agentWeb || S.agent;
  const agentsAll = () => S.agentWeb && (!S.url || S.web || S.act);
  function setAgent(on) {
    if (!on) return send({ op: "agent", on: false });
    // the answer is for the session of the question, also when another one is on the screen by then
    const sid = S.sid,
      gen = S.signGen,
      tab = S.n,
      signed = S.signed && !S.web && !!S.url,
      yes = always =>
        send(
          Object.assign(
            always ? { op: "agentAlways", on: true } : { op: "agent", on: true, act: true, web: true },
            { sid, tab },
            signed ? { gen } : {},
          ),
        );
    askSafe(
      "Let agents use the browser?",
      "Session " +
        sid +
        " (" +
        (byId[sid] ? tabTitle(byId[sid]) : "") +
        "): Claude and other programs running as you can then open any website here, pages of this PC and files in the folders you opened, read them, take pictures, click, type, send forms and use the tabs. Where you are signed in, they do it as you. " +
        (signed
          ? "This preview is signed in: they can also use this tab with your sign-ins, including other pages of this PC, until you close it. A page that an agent wrote itself could show it the sign-in. "
          : "") +
        "Text on a website can try to trick an agent, so sign in only where that is fine. Chilli never gives them your cookies or passwords. In incognito tabs that they open themselves they can also run scripts and read cookies; your sign-ins are never there. A label shows while this is on, and every call is logged. Allow counts for this session. Always allow counts for every session, also after a restart, until you turn it off in Settings > Preview.",
      [
        ["Cancel", null],
        ["Always allow", "", () => yes(true)],
        ["Allow", "go", () => yes(false)],
      ],
    );
  }

  // ---------------- debug panel: console / network / page ----------------
  function setTab(t) {
    S.tab = t;
    drawPanel();
  }
  function drawPanel() {
    if (!root || quiet) return;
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
    if (!l || quiet) return;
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
          S.engine === "webkit"
            ? "WebKit of macOS"
            : S.engine === "separate"
              ? "own WebView2 engine"
              : "shared WebView2 engine, separate renderer",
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
    const sid = o.sid || S.sid;
    if (o.ev === "agentTab") return agentTab(o, sid);
    if (o.ev === "closeMe") return closeMe(sid, o.tab);
    if (sid === S.sid && (!o.tab || o.tab === S.n)) return onHost(o);
    if (typeof byId !== "undefined" && !byId[sid]) return;
    const g = groupOf(sid);
    let s = o.tab ? g.list.find(x => x.n === o.tab) : g.cur;
    if (!s) {
      if (o.tab < g.next) return; // it was closed
      g.list.push((s = fresh(sid, o.tab)));
      g.next = o.tab + 1;
    }
    // a tab in the background, or the preview of another session
    const shown = S;
    S = s;
    quiet = true;
    try {
      onHost(o);
    } finally {
      S = shown;
      quiet = false;
    }
    if (sid === S.sid) drawTabs();
  };
  function onHost(o) {
    switch (o.ev) {
      case "state": {
        const was = S.url;
        S.open = !!o.open;
        S.creating = !!o.creating;
        S.asleep = !!o.asleep;
        S.waiting = !!o.waiting;
        S.fail = o.fail || "";
        S.http = o.http || 0;
        if (!S.http) S.httpSeen = 0;
        S.cert = o.cert || null;
        S.blank = !!o.blank;
        S.keep = !!o.keep;
        S.keepWeb = o.keepWeb;
        S.imported = !!o.imported;
        S.signed = !!o.signed;
        S.signGen = o.signGen;
        S.secret = S.secret || !!o.secret; // for as long as the tab is there
        S.lab = S.lab || !!o.lab;
        S.paused = !!o.agentPaused;
        S.url = o.blank ? "" : o.url || "";
        S.title = o.title || "";
        S.back = o.back;
        S.fwd = o.fwd;
        S.loading = o.loading;
        S.loadMs = o.loadMs;
        S.blocked = o.blocked;
        S.blockedHosts = o.blockedHosts || [];
        S.blockedSome = !!o.blockedSome;
        S.external = o.external !== false;
        if (o.web && !S.web) S.before = was;
        S.web = !!o.web;
        S.agent = o.agent;
        S.act = !!o.act;
        S.agentWeb = !!o.agentWeb;
        if ("agentHold" in o) PvSteps.setHold(S.sid, o.agentHold);
        if ("agentRisk" in o) PvSteps.setRisk(S.sid, o.agentRisk);
        if (agentsAll() && window.NeedsYou) NeedsYou.drop("pv-agent-" + S.sid);
        S.engine = o.engine;
        S.watch = o.watch;
        S.error = o.error || "";
        S.suspended = o.suspended;
        if (quiet) keepTabs();
        if (S.url && !S.fail && !S.loading && S.loadMs >= 0 && !S.imported && !S.secret)
          PvBar.visited(previewPlainUrl(S.url), S.title);
        if (S.fail === "down" && window.previewDead) previewDead(S.url);
        // it gave its memory back while it was hidden
        if (S.asleep && !quiet && root && !o.busy && !S.fail) send({ op: "wake" });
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
      case "picked":
        if (!S.pick) break;
        S.pick.info = { ...o, size: S.preset === "fit" ? "" : S.preset };
        S.pick.pic = !o.signed; // a page that is signed in shows more than its owner may think of
        drawPick();
        break;
      case "pickEnd":
        if (S.pick && !S.pick.info) S.pick = null;
        drawPick();
        break;
      case "pickSaved":
        if (S.pick && S.pick.saved) S.pick.saved(o.path || "");
        break;
      case "icon":
        if (PvBar.keepIcon(o.url || "", o.picture || "") && !quiet) drawTabs();
        break;
      case "still":
        onStill(o);
        break;
      case "newTab": {
        // the user clicked a link that wants a window of its own
        if (quiet) break;
        const now = performance.now(),
          open = now - tabAt < TAB_PAUSE_MS ? P.go : P.newTab;
        tabAt = now;
        open(o.url, o.web ? { typed: true, web: true } : { link: true });
        break;
      }
      case "blockedNav":
        banner(
          "warn",
          (o.popup ? "A new window was blocked: " : o.redirect ? "A redirect was blocked: " : "Blocked: ") +
            previewPlainUrl(o.url) + // the rest can hold a key
            " (" +
            o.why +
            ")",
          o.external && !o.url.endsWith("…") // a cut address opens the wrong page
            ? [
                // a website does not get a one-click way to a page of this PC
                ...(S.web ? [] : [["Open here", () => P.go(o.url, { typed: true })]]),
                ["Open in your browser", () => openExternal(o.url)],
              ]
            : [],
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
      case "agentAsk": {
        // an agent of this session needs a switch that is off; only a click on the card changes it
        const t = byId[S.sid],
          key = "pv-agent-" + S.sid,
          sid = S.sid;
        if (!t || !window.NeedsYou) break;
        const open = () => {
          NeedsYou.drop(key);
          if (active !== t) activate(t);
          openPreview("", { still: true }).then(() => S.sid === sid && setAgent(true));
        };
        NeedsYou.put({
          key,
          open: sid,
          title: "An agent wants to use the browser",
          where: "Session " + sid + " · " + tabTitle(t),
          text: "It wants to open web pages in the preview of this session, read them, click and type there.",
          buttons: [
            { label: "Allow…", main: true, fn: open },
            { label: "Not now", fn: () => NeedsYou.drop(key) },
          ],
        });
        break;
      }
      case "agentStep":
        PvSteps.step(S.sid, o.say || "");
        if (!quiet && root) {
          drawBar();
          P.measure();
        }
        break;
      case "agentHold":
        PvSteps.setHold(S.sid, o.hold);
        if (!quiet && root) drawBar();
        break;
      case "agentRisk":
        PvSteps.setRisk(S.sid, o.risk);
        if (!quiet && root) drawBar();
        break;
      case "agentFill":
        PvSteps.setFill(S.sid, o);
        if (!quiet && root) drawBar();
        break;
      case "agentCall":
        PvSteps.end(S.sid);
        if (els.ag && !quiet) {
          els.ag.classList.add("flash");
          clearTimeout(flashT);
          flashT = setTimeout(() => els.ag && els.ag.classList.remove("flash"), 1200);
        }
        break;
    }
  }

  // ---------------- API used by preview-boot.js / the palette ----------------
  P.show = function () {
    if (!active) return;
    const s = groupOf(active.id).cur;
    if (S !== s) {
      unmount();
      S = s;
    }
    if (!root || !document.body.contains(root)) mount();
    send({ op: "keys", list: Object.keys(KEYMAP) });
    layout();
    sendRect(true);
    send({ op: "status" });
    if (S.panel) send({ op: "logs" });
  };
  P.typing = () => !!root && typed && !!els.url.value;
  P.focusBar = function () {
    if (!root) return;
    setTimeout(() => {
      if (!els.url) return;
      els.url.focus();
      els.url.select();
    }, 0);
  };
  // o: {typed} the user wrote the address or said yes to its port, {link} a page asked for a new tab, {agent} an agent asked for it
  P.go = function (raw, o) {
    const o0 = o;
    const u = previewFromInput(raw);
    if (!u) return;
    let r = previewCheck(u, allowHosts());
    const bar = o && o.bar;
    if (bar) o = { typed: o.typed };
    const words = !r.ok && bar && previewSearch(raw);
    if (words) {
      r = previewCheck(words, [], true);
      o = { typed: true, web: true };
    }
    if (!r.ok) {
      // a website: "example.org" means https, like in every browser
      const w = previewCheck(/^\s*http:/i.test(raw) ? u : u.replace(/^http:/, "https:"), [], true);
      if (w.ok) {
        r = w;
        o = { typed: true, web: true };
      }
    }
    if (!r.ok) {
      banner(
        "err",
        "Not opened: " + r.why,
        /^https?:\/\//i.test(u) && !/@/.test(u) ? [["Open in your browser", () => openExternal(u)]] : [],
      );
      return;
    }
    // the agent sees everything in its own tab, so what the user opens never lands there
    if (S.lab) {
      if (groups.get(S.sid).list.length >= MAX_TABS)
        return toast("There are " + MAX_TABS + " tabs already. Close one first");
      toast("Opened in a normal tab, the other one belongs to an agent");
      return P.newTab(raw, o0);
    }
    S.banner = null;
    const t = typeof byId !== "undefined" && byId[S.sid];
    if (t) t.pvOpened = t.pvSeen;
    if (!S.open) {
      S.creating = true;
      S.url = r.url;
    }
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
    tabsKey = "";
    unmount();
    S.shown = false;
    send({ op: "rect", x: 0, y: 0, w: 0, h: 0, dpr: 1, zoom: 1, show: false, away: true });
    S.lastRect = "";
    // the window has them, and they are asked for again
    S.cons = [];
    S.net = [];
    $("#vb").classList.remove("full");
  };
  P.close = function (id) {
    if (!groups.has(id)) return;
    if (S.sid === id) {
      unmount();
      S = fresh(0);
    }
    groups.delete(id);
    const kept = store.get("preview.tabs", {});
    if (kept[id]) {
      delete kept[id];
      store.set("preview.tabs", kept);
    }
    J({ t: "preview", op: "close", sid: id });
    window.drawPreviewChip && drawPreviewChip();
  };
  P.agentsIn = () => {
    const g = active && groups.get(active.id);
    return !!g && g.list.some(s => s.agent || s.agentWeb);
  };
  P.isOpen = () => {
    const s = cur();
    return !!s && (s.open || s.creating || s.asleep);
  };
  P.url = () => (cur() || {}).url || "";
  window.Preview = P;
})();
