// The "Features & how to use" panel, loaded on first use by help-boot.js after help-data.js. Everything is built with
// textContent, so no text from the data or the settings can become markup. "Try it" only does what TRY_TARGETS in help-data.js
// allows: open a panel, the palette (you press Enter yourself) or a settings row. It never starts or closes a session.
(function () {
  "use strict";
  const H = window.HelpData;
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const liveKeys = () => CFG.keys || {};
  const keyOf = a => liveKeys()[a];
  const keyText = e => (e.keys || []).map(a => H.prettyKey(keyOf(a)) + " " + (keyOf(a) || "")).join(" ");
  const SEC_LABEL = () => Object.fromEntries((window.settingsSections || []).map(s => [s[0], s[1]]));
  const TARGET_LABEL = {
    palette: "the command palette",
    quickOpen: "quick open",
    find: "find in terminal",
    activity: "Activity",
    files: "Files in this session",
    bell: "notifications",
    memory: "the memory panel",
    explorer: "the file explorer",
    rich: "the rich input box",
    settings: "Settings",
    shortcuts: "the shortcuts sheet",
    whatsnew: "what's new",
    tour: "the tour",
    about: "About",
    preview: "the localhost preview",
  };
  const VIEWS = [
    ["shortcuts", "Shortcuts"],
    ["whatsnew", "What's new"],
    ["about", "About"],
  ];

  let root = null,
    q = null,
    list = null,
    nav = null,
    view = "all",
    sel = -1,
    shown = [],
    lastFocus = null;
  const isOpen = () => !!(root && root.classList.contains("on"));

  // text with the search words wrapped in <mark> (built from ranges, textContent only)
  function hl(tag, cls, text, query) {
    const e = mk(tag, cls);
    const r = query ? H.ranges(text, query) : [];
    let at = 0;
    for (const [a, b] of r) {
      if (a > at) e.appendChild(document.createTextNode(text.slice(at, a)));
      e.appendChild(mk("mark", "", text.slice(a, b)));
      at = b;
    }
    if (at < text.length) e.appendChild(document.createTextNode(text.slice(at)));
    return e;
  }

  function build() {
    root = mk("div", "");
    root.id = "help";
    root.setAttribute("role", "dialog");
    root.setAttribute("aria-label", "Features and how to use");
    const head = mk("div", "hh");
    const t = mk("div", "ht");
    t.append(mk("b", "", "Features & how to use"), mk("small", "", "Chilli Terminal " + H.VERSION));
    q = mk("input", "hq");
    q.type = "search";
    q.placeholder = "Search features, shortcuts, settings…";
    q.spellcheck = false;
    q.setAttribute("aria-label", "Search help");
    const x = mk("button", "ib hx", "×");
    x.title = "Close (Esc)";
    x.onclick = () => close();
    const logo = mk("img");
    logo.src = "assets/logo-small.svg";
    logo.alt = "";
    logo.width = logo.height = 28;
    logo.style.flex = "none";
    head.append(logo, t, q, x);
    nav = mk("nav", "hn");
    list = mk("div", "hl");
    list.tabIndex = -1;
    const body = mk("div", "hb");
    body.append(nav, list);
    root.append(head, body);
    document.body.appendChild(root);
    q.addEventListener("input", () => {
      sel = -1;
      if (q.value.trim() && !["all"].concat(H.CATEGORIES.map(c => c[0])).includes(view)) view = "all";
      draw();
    });
    root.addEventListener("keydown", onKey);
    root.addEventListener("click", e => e.stopPropagation());
  }

  function onKey(e) {
    if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      if (q.value) {
        q.value = "";
        sel = -1;
        draw();
        q.focus();
      } else close();
      return;
    }
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      if (!shown.length) return;
      e.preventDefault();
      sel = e.key === "ArrowDown" ? Math.min(shown.length - 1, sel + 1) : Math.max(0, sel - 1);
      mark(true);
      return;
    }
    if (e.key === "Enter" && document.activeElement === q && sel >= 0 && shown[sel]) {
      e.preventDefault();
      const b = shown[sel].el.querySelector(".htry");
      if (b) b.click();
      return;
    }
    // the help key closes help; any other shortcut closes help and then runs (window listener)
    const a = KEYMAP[combo(e)];
    if (a === "help") {
      e.preventDefault();
      e.stopPropagation();
      close();
      return;
    }
    if (a) close();
  }
  function mark(scroll) {
    shown.forEach((s, i) => s.el.classList.toggle("sel", i === sel));
    if (scroll && shown[sel]) shown[sel].el.scrollIntoView({ block: "nearest" });
  }

  function drawNav() {
    nav.textContent = "";
    const add = (id, label, n) => {
      const b = mk("button", "hni" + (view === id ? " on" : ""));
      b.append(mk("span", "", label));
      if (n != null) b.append(mk("i", "", String(n)));
      b.onclick = () => {
        view = id;
        sel = -1;
        if (id !== "all" && !H.CATEGORIES.some(c => c[0] === id)) q.value = "";
        draw();
        list.scrollTop = 0;
      };
      nav.appendChild(b);
    };
    add("all", "All features", H.ENTRIES.length);
    for (const [id, l] of H.CATEGORIES) add(id, l, H.ENTRIES.filter(e => e.cat === id).length);
    nav.appendChild(mk("div", "hsep"));
    for (const [id, l] of VIEWS) add(id, l);
  }

  function chips(e) {
    const c = mk("div", "hc");
    for (const a of e.keys || []) {
      const k = mk("kbd", "", H.prettyKey(keyOf(a)));
      k.title = "config.json keys." + a + (H.KEY_LABELS[a] ? ": " + H.KEY_LABELS[a] : "");
      c.appendChild(k);
    }
    for (const f of e.fixed || []) c.appendChild(mk("kbd", "fx", f));
    for (const k of e.config || []) {
      const x = mk("code", "", k);
      x.title = "Setting (config.json or the settings page)";
      c.appendChild(x);
    }
    if (e.hidden) c.appendChild(mk("span", "hid", "config / command line only"));
    return c;
  }
  function tryLabel(t) {
    if (t.k === "palette") return "Try it: palette › " + t.q;
    if (t.k === "settings") return "Try it: Settings › " + (SEC_LABEL()[t.sec] || t.sec) + (t.row ? " › " + t.row : "");
    if (t.k === "open") return "Try it: open " + (TARGET_LABEL[t.target] || t.target);
    if (t.k === "help") {
      const x = H.byId(t.id);
      return "See: " + (x ? x.name : t.id);
    }
    return "Try it";
  }
  function card(e, query) {
    const d = mk("article", "he");
    d.id = "h-" + e.id;
    const top = mk("div", "het");
    top.append(hl("h3", "", e.name, query), mk("span", "hcat", H.catLabel(e.cat)));
    d.appendChild(top);
    d.appendChild(hl("p", "hw", e.what, query));
    if (e.how && e.how.length) {
      const ol = mk("ol", "hhow");
      for (const s of e.how) ol.appendChild(hl("li", "", s, query));
      const lab = mk("div", "hlab", "How to use");
      d.append(lab, ol);
    }
    const foot = mk("div", "hf");
    foot.appendChild(chips(e));
    if (e.where) foot.appendChild(hl("span", "hwhere", e.where, query));
    const acts = mk("div", "ha");
    if (e.tryIt) {
      const b = mk("button", "pill go htry", tryLabel(e.tryIt));
      b.onclick = ev => {
        ev.stopPropagation();
        tryIt(e.tryIt);
      };
      acts.appendChild(b);
    }
    if (e.id === "reset-confirmations") {
      const b = mk("button", "pill htry", "Ask again");
      b.title = 'Turn the "Close this session?" and "Paste lines?" questions back on';
      b.onclick = ev => {
        ev.stopPropagation();
        store.set("noConfirmClose", false);
        store.set("noConfirmPaste", false);
        toast("Chilli will ask again before closing a session or pasting several lines");
      };
      acts.appendChild(b);
    }
    const ln = mk("button", "pill hlink", "Copy link");
    ln.title = "help:" + e.id + (Os.mac ? "" : "  (Chilli.exe --action help:" + e.id + ")");
    ln.onclick = ev => {
      ev.stopPropagation();
      try {
        navigator.clipboard.writeText("help:" + e.id);
      } catch (x) {}
      toast("Copied help:" + e.id);
    };
    acts.appendChild(ln);
    foot.appendChild(acts);
    d.appendChild(foot);
    d.onclick = () => {
      const i = shown.findIndex(s => s.el === d);
      if (i >= 0) {
        sel = i;
        mark(false);
      }
    };
    return d;
  }

  function draw() {
    drawNav();
    list.textContent = "";
    shown = [];
    const query = q.value.trim();
    if (view === "shortcuts") return drawKeys();
    if (view === "whatsnew") return drawNew();
    if (view === "about") return drawAbout();
    let es = view === "all" ? H.ENTRIES : H.ENTRIES.filter(e => e.cat === view);
    if (query) es = H.search(es, query, keyText);
    const info = mk(
      "div",
      "hinfo",
      query
        ? es.length +
            " of " +
            (view === "all" ? H.ENTRIES.length : H.ENTRIES.filter(e => e.cat === view).length) +
            ' match "' +
            query +
            '"'
        : view === "all"
          ? "Every feature of Chilli, grouped. Type to search; Up/Down and Enter run Try it."
          : H.catLabel(view),
    );
    list.appendChild(info);
    if (!es.length) {
      list.appendChild(
        mk(
          "div",
          "hnone",
          "Nothing matches. Try fewer words, a shortcut such as " +
            (Os.mac ? "cmd" : "ctrl") +
            "+shift+a, or a setting such as tabs.position.",
        ),
      );
      return;
    }
    let cat = "";
    for (const e of es) {
      if (view === "all" && !query && e.cat !== cat) {
        cat = e.cat;
        list.appendChild(mk("h2", "hcath", H.catLabel(cat)));
      }
      const c = card(e, query);
      list.appendChild(c);
      shown.push({ e, el: c });
    }
    if (sel >= 0) mark(false);
  }

  function drawKeys() {
    list.appendChild(
      mk(
        "div",
        "hinfo",
        'Every shortcut from the key map in use now, including the ones you changed in config.json ("keys"). Change one: add "keys": {"name": "' +
          (Os.mac ? "cmd" : "ctrl") +
          '+shift+x"} and use palette > Reload settings.',
      ),
    );
    const tb = mk("table", "hk"),
      hd = mk("tr");
    ["Shortcut", "Action", "keys name"].forEach(x => hd.appendChild(mk("th", "", x)));
    tb.appendChild(hd);
    for (const r of H.keyRows(liveKeys(), DEFAULTS.keys)) {
      const tr = mk("tr", (r.changed ? "chg" : "") + (r.clash.length ? " clash" : ""));
      const k = mk("td");
      k.appendChild(mk("kbd", "", H.prettyKey(r.key)));
      tr.appendChild(k);
      const a = mk("td", "", r.label);
      if (r.changed) a.appendChild(mk("small", "", " changed by you (default " + H.prettyKey(r.def) + ")"));
      if (r.clash.length)
        a.appendChild(mk("small", "warn", " also used by " + r.clash.map(x => H.KEY_LABELS[x] || x).join(", ")));
      tr.appendChild(a);
      tr.appendChild(mk("td", "code", r.action));
      const ent = H.ENTRIES.find(e => (e.keys || []).includes(r.action));
      if (ent) {
        tr.title = "Open help: " + ent.name;
        tr.onclick = () => goto(ent.id);
      }
      tb.appendChild(tr);
    }
    list.appendChild(tb);
    list.appendChild(mk("h2", "hcath", "Fixed keys"));
    const t2 = mk("table", "hk");
    for (const [k, a] of H.FIXED_KEYS) {
      const tr = mk("tr");
      const c = mk("td");
      c.appendChild(mk("kbd", "", k));
      tr.append(c, mk("td", "", a));
      t2.appendChild(tr);
    }
    list.appendChild(t2);
    list.appendChild(
      mk(
        "p",
        "hnote",
        (Os.mac
          ? "Pane resize and zoom keys only act inside a split."
          : "Pane focus, resize and zoom keys only act inside a split; elsewhere they reach your program.") +
          " F1 goes to a full-screen program (htop, mc, vim) while it runs.",
      ),
    );
  }
  function drawNew() {
    for (const w of H.WHATS_NEW) {
      list.appendChild(mk("h2", "hcath", w.v + "  ·  " + w.date));
      const ul = mk("ul", "hnew");
      for (const i of w.items) ul.appendChild(mk("li", "", i));
      list.appendChild(ul);
    }
    list.appendChild(mk("p", "hnote", "Full history: CHANGELOG.md in the Chilli folder."));
  }
  function drawAbout() {
    const a = mk("div", "habout");
    const logo = mk("img", "hlogo");
    logo.src = "assets/logo-256.png";
    logo.alt = "Chilli Terminal logo";
    logo.width = logo.height = 64;
    logo.style.cssText = "display:block;margin:4px 0 6px";
    a.append(
      logo,
      mk("h2", "hcath", "Chilli Terminal"),
      mk(
        "p",
        "",
        "Version " +
          H.VERSION +
          osT(
            ". A fast, light terminal for Windows that keeps your sessions alive, built for running many Claude Code sessions at once.",
          ),
      ),
      mk(
        "p",
        "",
        H.ENTRIES.length + osT(" features are described in this panel; the same list is in docs\\FEATURES.md."),
      ),
    );
    const r = mk("div", "ha");
    const s = mk("button", "pill", "Settings › About");
    s.onclick = () => {
      close(true);
      openSettings("about");
    };
    const t = mk("button", "pill", "Replay the tour");
    t.onclick = () => {
      close();
      tour(true);
    };
    r.append(s, t);
    a.appendChild(r);
    list.appendChild(a);
  }

  function goto(id) {
    view = "all";
    q.value = "";
    draw();
    const el = document.getElementById("h-" + id);
    if (!el) return;
    const i = shown.findIndex(s => s.el === el);
    sel = i;
    mark(false);
    el.scrollIntoView({ block: "start" });
    el.classList.add("flash");
    setTimeout(() => el.classList.remove("flash"), 1600);
  }

  // "Try it": only the allow-listed kinds (help-data.js); run after this click has finished so popups that close on any
  // document click (bell, memory, menus) stay open
  function tryIt(t) {
    if (t.k === "help") return goto(t.id);
    if (t.k === "open" && VIEWS.some(v => v[0] === t.target)) {
      view = t.target;
      q.value = "";
      return draw();
    }
    close();
    setTimeout(() => {
      if (t.k === "palette") {
        openPalette();
        $("#pq").value = t.q;
        drawPal();
        return;
      }
      if (t.k === "settings") {
        openSettings(t.sec);
        if (t.row)
          setTimeout(() => {
            const r = [...document.querySelectorAll("#set .sr")].find(x => {
              const b = x.querySelector(".stx b");
              return b && b.textContent === t.row;
            });
            if (r) {
              r.scrollIntoView({ block: "center" });
              r.classList.add("hflash");
              setTimeout(() => r.classList.remove("hflash"), 2200);
            }
          }, 60);
        return;
      }
      if (t.k !== "open") return;
      switch (t.target) {
        case "palette":
          return openPalette();
        case "quickOpen":
          return openQuickOpen();
        case "find":
          return active && openFind();
        case "activity":
          if (V.path !== window.ACTP) openFile(window.ACTP);
          return;
        case "files":
          return openFile(CHATP);
        case "bell":
          return $("#bBell").click();
        case "memory":
          return $("#cMem").click();
        case "explorer":
          if (!showExp) toggleExp();
          return;
        case "rich":
          if (!$("#rich").classList.contains("on")) toggleRich();
          return;
        case "settings":
          return openSettings();
        case "tour":
          return tour(true);
        case "preview":
          return window.openPreview && window.openPreview();
      }
    }, 0);
  }

  function open(where) {
    if (!root) build();
    lastFocus = document.activeElement;
    where = String(where || "");
    if (where === "tour") return tour(true);
    const isCategory = id => H.CATEGORIES.some(c => c[0] === id);
    const isView = VIEWS.some(v => v[0] === where);
    if (isView || isCategory(where)) {
      view = where;
      q.value = "";
    } else if (where && !H.byId(where)) {
      view = "all";
      q.value = where;
    } else if (!where && !isCategory(view)) view = "all"; // F1 and ? open the feature list; a category you picked stays
    $("#veil").classList.add("on");
    root.classList.add("on");
    sel = -1;
    draw();
    if (where && !isView && H.byId(where)) goto(where); // an entry id wins over a category with the same id (help:splits)
    setTimeout(() => {
      q.focus();
      q.select();
    }, 0);
  }
  function close(keepVeil) {
    if (!root) return;
    root.classList.remove("on");
    list.textContent = ""; // drawn again when it opens; hundreds of cards are not worth keeping
    shown = [];
    if (!keepVeil) $("#veil").classList.remove("on");
    if (!keepVeil && active && !document.querySelector("#set.on")) termFocus();
  }

  // the hands-on tour is tour.js: it starts practice sessions, which this panel never does
  const tour = m => window.Tour && Tour.start(m),
    endTour = () => window.Tour && Tour.end();
  window.HelpPanel = { open, close, isOpen, tour, endTour, goto };
})();
