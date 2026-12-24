// Split view, loaded when it is first used (panes-boot.js). A pane is a session: a view is a tree (panetree.js) of session ids and each
// session in it has t.view. "active" is the pane with the keyboard, so keys, paste, find and the status bar act on it.
// Wraps activate, closeTab, fitAll and drawCards.
(function () {
  "use strict";
  const T = window.PaneTree,
    HEAD = T.HEAD,
    GAP = T.GAP;
  const link = document.createElement("link");
  link.rel = "stylesheet";
  link.href = "panes.css";
  document.head.appendChild(link);
  const box = document.createElement("div");
  box.id = "panes";
  termsEl.appendChild(box);
  const zone = document.createElement("div");
  zone.className = "pzone";
  let L = null,
    dragging = false,
    noFit = false;
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const I = {
    right: '<svg viewBox="0 0 16 16"><rect x="2" y="3" width="12" height="10" rx="1.5"/><path d="M8 3v10"/></svg>',
    down: '<svg viewBox="0 0 16 16"><rect x="2" y="3" width="12" height="10" rx="1.5"/><path d="M2 8h12"/></svg>',
    zoom: '<svg viewBox="0 0 16 16"><path d="M3 6V3h3M13 6V3h-3M3 10v3h3M13 10v3h-3"/></svg>',
    unzoom: '<svg viewBox="0 0 16 16"><path d="M6 3v3H3M10 3v3h3M6 13v-3H3M10 13v-3h3"/></svg>',
    more: svg("more"),
    close: svg("close"),
    badge: '<svg viewBox="0 0 16 16"><rect x="1.5" y="3" width="13" height="10" rx="1.5"/><path d="M8 3v10"/></svg>',
  };

  const views = () => {
    const s = new Set();
    for (const t of tabs) if (t.view) s.add(t.view);
    return [...s];
  };
  const members = v =>
    T.leaves(v.tree)
      .map(id => byId[id])
      .filter(Boolean);
  function join(t, v) {
    t.view = v;
    if (t._pl) return;
    t._pl = 1;
    // The keyboard follows the click, at once, before app.js gives it back to the pane from before.
    t.el.addEventListener(
      "mousedown",
      () => {
        if (t.view && active !== t) activate(t);
      },
      true,
    );
    const ta = t.term.textarea;
    if (ta)
      ta.addEventListener("focus", () => {
        if (t.view && active !== t && active && active.view === t.view) activate(t);
      });
  }
  function plain(t) {
    t.view = null;
    t._g = "";
    t.el.style.left = t.el.style.top = t.el.style.width = t.el.style.height = "";
    t.el.classList.remove("pane");
  }
  function setTree(v, tree) {
    v.tree = tree;
    const ids = new Set(T.leaves(tree));
    for (const t of tabs) if (t.view === v && !ids.has(t.id)) plain(t);
    if (!tree || ids.size < 2) {
      for (const id of ids) {
        const t = byId[id];
        if (t) plain(t);
      }
      v.tree = null;
    }
  }
  // takes t out of its view; one that is left alone becomes a normal session again
  function detach(t) {
    const v = t.view;
    if (!v) return;
    setTree(v, T.remove(v.tree, t.id));
    plain(t);
  }
  function addTo(target, t, side) {
    if (!target || !t) return;
    if (t === target && !t.view) return;
    if (t.view && t.view !== target.view) detach(t);
    let v = target.view;
    if (!v) {
      v = { tree: { id: target.id }, zoom: false };
      join(target, v);
    }
    if (T.has(v.tree, t.id)) {
      if (t === target) return;
      setTree(v, T.move(v.tree, t.id, target.id, side));
    } else {
      if (T.count(v.tree) >= T.MAX_PANES) return toast("A view holds at most " + T.MAX_PANES + " panes");
      setTree(v, T.split(v.tree, target.id, t.id, side));
    }
    v.zoom = false;
    join(t, v);
    activate(t);
    saveTabs();
  }
  function dissolve(v) {
    if (!v) return;
    for (const t of members(v)) plain(t);
    v.tree = null;
    render();
    if (active) fitTab(active);
    saveTabs();
    drawCards();
  }
  function popOut(t) {
    if (!t || !t.view) return;
    detach(t);
    activate(t);
    saveTabs();
  }
  function grid(list) {
    list = list.filter(t => t && !t.ended && tabs.includes(t));
    if (list.length < 2) return toast("Need at least two open sessions to split");
    if (list.length > T.MAX_PANES) toast("Showing the first " + T.MAX_PANES + " sessions as splits");
    list = list.slice(0, T.MAX_PANES);
    for (const t of list) if (t.view) detach(t);
    const v = { tree: T.grid(list.map(t => t.id)), zoom: false };
    for (const t of list) join(t, v);
    activate(list.includes(active) ? active : list[0]);
    saveTabs();
  }
  const openGroup = ms => grid(ms.slice());
  const openFolder = t => {
    const c = (t.cwd || "").toLowerCase();
    grid([t, ...tabs.filter(x => x !== t && x.cwd && x.cwd.toLowerCase() === c)]);
  };

  // Splits the active pane with a new session in the same folder. A Claude pane asks which kind. Gives the new session, or {error} after
  // the message.
  function split(side, kind, cwd) {
    const a = active;
    if (!a) return;
    if (!kind && a.kind === "claude") return chooser(side);
    kind = kind || "shell";
    const no = m => {
      toast(m);
      return { error: m };
    };
    const p = (L && a.view && L.panes.find(x => x.id === a.id)) || {
      w: termsEl.clientWidth - 10,
      h: termsEl.clientHeight - 6,
    };
    if (!stackMode() && !T.canSplit(p, side)) return no("Not enough room for another pane here");
    if (a.view && T.count(a.view.tree) >= T.MAX_PANES) return no("A view holds at most " + T.MAX_PANES + " panes");
    const nt = newTab(kind, {
      cwd: isLocalDrivePath(cwd) ? cwd : isLocalDrivePath(a.cwd) ? a.cwd : "",
      background: true,
    });
    addTo(a, nt, side);
    return nt;
  }
  function chooser(side) {
    palQuick = false;
    palAsk = null;
    palFiles = [];
    $("#pq").placeholder = "Split " + (side === "down" ? "down" : "right") + ": what should the new pane run?";
    $("#pq").value = "";
    palItems = [
      { label: "New Claude session here (same folder)", hint: short(active.cwd), fn: () => split(side, "claude") },
      { label: "New shell here", hint: short(active.cwd), fn: () => split(side, "shell") },
    ];
    palSel = 0;
    drawPal();
    showPal();
  }

  const stackMode = () => termsEl.clientWidth < 600; // narrow windows: one column
  function area() {
    return { x: 10, y: 6, w: Math.max(0, termsEl.clientWidth - 12), h: Math.max(0, termsEl.clientHeight - 8) };
  }
  function render() {
    const v = active && active.view;
    if (!v || !v.tree) {
      if (termsEl.classList.contains("split")) {
        termsEl.classList.remove("split");
        box.textContent = "";
        L = null;
      }
      return;
    }
    termsEl.classList.add("split");
    const stack = stackMode();
    L = T.layout(v.tree, area(), { zoomId: v.zoom ? active.id : null, stack, gap: GAP });
    L.stack = stack;
    const vis = new Set(L.panes.map(p => p.id)),
      fit = [];
    for (const t of tabs) setShown(t, vis.has(t.id));
    glShown();
    if (!dragging) box.textContent = "";
    for (const p of L.panes) {
      const t = byId[p.id];
      if (!t) continue;
      t.el.classList.add("pane");
      const g = [p.x + 6, p.y + HEAD + 2, p.w - 8, p.h - HEAD - 4].map(n => Math.round(n) + "px");
      const sig = g.join(",");
      if (t._g !== sig) {
        t._g = sig;
        [t.el.style.left, t.el.style.top, t.el.style.width, t.el.style.height] = g;
        if (noFit) t._nf = 1;
        else fit.push(t);
      }
      if (!dragging) box.append(frame(t, p, v));
    }
    if (!dragging && !stack && !v.zoom) for (const d of L.dividers) box.append(divider(d, v));
    if (!dragging) box.append(zone);
    if (fit.length)
      requestAnimationFrame(() =>
        fit.forEach(t => {
          if (tabs.includes(t)) fitTab(t);
        }),
      );
  }
  function frame(t, p, v) {
    const on = t === active,
      f = mk("div", "pf" + (on ? " on" : ""));
    Object.assign(f.style, { left: p.x + "px", top: p.y + "px", width: p.w + "px", height: p.h + "px" });
    f.dataset.id = t.id;
    const h = mk("div", "ph" + (on ? " on" : "") + (t.kind === "claude" ? " claude" : ""));
    h.draggable = true;
    h.title = "Drag onto another pane's edge to move it. Double-click to zoom.";
    const ic = mk("span", "pi");
    ic.innerHTML = svg(sessIcon(t));
    const nm = mk("span", "pn", tabTitle(t)),
      dot = mk("i", "pd");
    h.append(ic, nm, dot);
    const B = (icon, title, fn) => {
      const b = mk("button", "pb");
      b.innerHTML = I[icon];
      b.title = title;
      b.onmousedown = e => e.stopPropagation();
      b.onclick = e => {
        e.stopPropagation();
        fn(e, b);
      };
      h.append(b);
      return b;
    };
    B("right", "Split right (" + keyName(CFG.keys.splitRight || "") + ")", () => {
      activate(t);
      split("right");
    });
    B("down", "Split down (" + keyName(CFG.keys.splitDown || "") + ")", () => {
      activate(t);
      split("down");
    });
    B(
      v.zoom ? "unzoom" : "zoom",
      (v.zoom ? "Show all panes" : "Zoom this pane") + " (" + keyName(CFG.keys.paneZoom || "") + ")",
      () => {
        activate(t);
        zoom();
      },
    );
    B("more", "More", (e, b) => {
      const r = b.getBoundingClientRect();
      paneMenu({ clientX: r.left, clientY: r.bottom + 2 }, t);
    });
    B("close", "Close this pane (ends the session)", () => askClose([t], () => closeTab(t)));
    h.onmousedown = e => {
      if (e.button === 0 && active !== t) activate(t);
    };
    h.ondblclick = e => {
      if (!e.target.closest(".pb")) {
        activate(t);
        zoom();
      }
    };
    h.oncontextmenu = e => {
      e.preventDefault();
      paneMenu(e, t);
    };
    h.ondragstart = e => {
      dragging = true;
      e.dataTransfer.setData("text/x-chilli-pane", String(t.id));
      e.dataTransfer.effectAllowed = "move";
      f.classList.add("drag");
    };
    h.ondragend = () => {
      dragging = false;
      hideZone();
      render();
    };
    dots(t, h);
    f.append(h);
    return f;
  }
  function dots(t, h) {
    h.classList.toggle("busy", !!t.busy);
    h.classList.toggle("ask", !!t.asking);
    h.classList.toggle("done", !!t.done);
    const n = h.querySelector(".pn");
    const want = tabTitle(t);
    if (n && n.textContent !== want) n.textContent = want;
    h.title = (t.cwd || "") + "\nDrag onto another pane's edge to move it. Double-click to zoom.";
  }
  function divider(d, v) {
    const e = mk("div", "pdv " + d.d);
    Object.assign(e.style, { left: d.x + "px", top: d.y + "px", width: d.w + "px", height: d.h + "px" });
    e.title = "Drag to resize. Double-click: equal sizes";
    e.onmousedown = ev => {
      if (ev.button !== 0) return;
      ev.preventDefault();
      e.classList.add("on");
      document.body.classList.add("presize", d.d === "h" ? "ph-h" : "ph-v");
      const tr = termsEl.getBoundingClientRect(),
        minPx = d.d === "h" ? T.MIN_W : T.MIN_H,
        minFrac = minPx / d.extent;
      let raf = 0,
        lastPos = null;
      // panes move with every frame, the programs hear about their size once, at the end
      const mv = me => {
        const c = d.d === "h" ? me.clientX - tr.left : me.clientY - tr.top;
        lastPos = (c - d.start - d.i * GAP - GAP / 2) / d.extent;
        if (raf) return;
        raf = requestAnimationFrame(() => {
          raf = 0;
          v.tree = T.resize(v.tree, d.path, d.i, lastPos, minFrac);
          noFit = true;
          render();
          noFit = false;
        });
      };
      const up = () => {
        removeEventListener("mousemove", mv);
        removeEventListener("mouseup", up);
        document.body.classList.remove("presize", "ph-h", "ph-v");
        if (raf) cancelAnimationFrame(raf);
        if (lastPos != null) v.tree = T.resize(v.tree, d.path, d.i, lastPos, minFrac);
        render();
        for (const t of members(v))
          if (t._nf) {
            t._nf = 0;
            fitTab(t);
          }
        saveTabs();
      };
      addEventListener("mousemove", mv);
      addEventListener("mouseup", up);
    };
    e.ondblclick = () => {
      const s = T.at(v.tree, d.path);
      if (!s || T.isLeaf(s)) return;
      const n = { d: s.d, c: s.c.map(T.clone), r: s.c.map(() => 1 / s.c.length) };
      v.tree = d.path.length ? replaceAt(v.tree, d.path, n) : n;
      render();
      saveTabs();
    };
    return e;
  }
  function replaceAt(tree, path, node) {
    const n = T.clone(tree);
    let p = n;
    for (let k = 0; k < path.length - 1; k++) p = p.c[path[k]];
    p.c[path[path.length - 1]] = node;
    return n;
  }
  function updateHeads() {
    if (!L) return;
    for (const f of box.querySelectorAll(".pf")) {
      const t = byId[+f.dataset.id],
        h = f.querySelector(".ph");
      if (t && h) dots(t, h);
    }
  }

  function paneMenu(e, t) {
    const m = $("#menu");
    m.textContent = "";
    const v = t.view;
    const add = (l, fn, cls, icon) => {
      const d = mk("div", cls || "", l);
      if (icon) d.dataset.icon = icon;
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.appendChild(d);
    };
    add(
      "Split right",
      () => {
        activate(t);
        split("right");
      },
      "",
      "splitR",
    );
    add(
      "Split down",
      () => {
        activate(t);
        split("down");
      },
      "",
      "splitD",
    );
    if (t.kind === "claude") {
      add(
        "Split right: new Claude session here",
        () => {
          activate(t);
          split("right", "claude");
        },
        "",
        "claude",
      );
      add(
        "Split right: new shell here",
        () => {
          activate(t);
          split("right", "shell");
        },
        "",
        "term",
      );
    }
    m.appendChild(mk("div", "msep"));
    add(
      v && v.zoom ? "Show all panes" : "Zoom this pane",
      () => {
        activate(t);
        zoom();
      },
      "",
      "zoom",
    );
    add("Equalize panes", () => equalize(v), "", "grid");
    add("Move out of the split", () => popOut(t), "", "minus");
    add("Close splits (keep the sessions)", () => dissolve(v), "", "minus");
    m.appendChild(mk("div", "msep"));
    add("Close this pane", () => askClose([t], () => closeTab(t)), "danger", "x");
    m.style.bottom = "";
    m.style.left = Math.max(4, Math.min(e.clientX, innerWidth - 250)) + "px";
    m.style.top = Math.max(4, Math.min(e.clientY, innerHeight - 300)) + "px";
    m.classList.add("on");
  }

  // ---- drop places: the header of a pane or a session from the list, onto the edge of a pane
  const kindOf = e => {
    const ty = e.dataTransfer ? Array.from(e.dataTransfer.types || []) : [];
    return ty.includes("text/x-chilli-pane") ? "pane" : ty.includes("text/x-chilli-tab") ? "tab" : "";
  };
  let zoneT = 0,
    hit = null;
  function hitTest(e) {
    if (!active) return null;
    const r = termsEl.getBoundingClientRect(),
      x = e.clientX - r.left,
      y = e.clientY - r.top;
    const ps = L && active.view ? L.panes : [{ id: active.id, ...area() }];
    const p = ps.find(q => x >= q.x && x < q.x + q.w && y >= q.y && y < q.y + q.h);
    if (!p) return null;
    const side = L && L.stack ? (y < p.y + p.h / 2 ? "up" : "down") : T.edgeAt(p, x, y);
    return { p, side };
  }
  function showZone(h) {
    if (!zone.isConnected) box.append(zone);
    const z = T.zoneRect(h.p, h.side);
    Object.assign(zone.style, { left: z.x + "px", top: z.y + "px", width: z.w + "px", height: z.h + "px" });
    zone.classList.add("on");
    zone.textContent = { left: "Left", right: "Right", up: "Top", down: "Bottom" }[h.side];
  }
  function hideZone() {
    zone.classList.remove("on");
    hit = null;
  }
  const main = $("#main");
  main.addEventListener("dragover", e => {
    const k = kindOf(e);
    if (!k) return;
    const h = hitTest(e);
    if (!h) {
      hideZone();
      return;
    }
    e.preventDefault();
    e.dataTransfer.dropEffect = "move";
    hit = h;
    showZone(h);
    clearTimeout(zoneT);
    zoneT = setTimeout(hideZone, 250);
  });
  main.addEventListener("drop", e => {
    const k = kindOf(e);
    if (!k) return;
    e.preventDefault();
    e.stopPropagation();
    const h = hit || hitTest(e);
    hideZone();
    dragging = false;
    const src = byId[+e.dataTransfer.getData(k === "pane" ? "text/x-chilli-pane" : "text/x-chilli-tab")],
      target = h && byId[h.p.id];
    if (!src || !target || src === target) {
      render();
      return;
    }
    addTo(target, src, h.side);
  });

  function zoom() {
    const v = active && active.view;
    if (!v) return;
    v.zoom = !v.zoom;
    render();
    termFocus();
    saveTabs();
  }
  function equalize(v) {
    v = v || (active && active.view);
    if (!v) return;
    v.tree = T.equalize(v.tree);
    render();
    saveTabs();
  }
  function focusDir(dir) {
    const v = active && active.view;
    if (!v) return;
    const lay = T.layout(v.tree, area(), { stack: stackMode(), gap: GAP });
    const n = T.neighbour(lay.panes, active.id, dir);
    if (n && byId[n]) activate(byId[n]);
  }
  function nudge(dir) {
    const v = active && active.view;
    if (!v || v.zoom || stackMode()) return;
    const d = dir === "left" || dir === "right" ? "h" : "v",
      a = area(),
      ext = d === "h" ? a.w : a.h;
    v.tree = T.nudge(
      v.tree,
      active.id,
      d,
      (dir === "right" || dir === "down" ? 1 : -1) * 0.04,
      (d === "h" ? T.MIN_W : T.MIN_H) / Math.max(1, ext),
    );
    render();
    saveTabs();
  }
  function action(a) {
    const m = /^pane(Focus|Resize)(Left|Right|Up|Down)(Alt)?$/.exec(a);
    if (m) return m[1] === "Focus" ? focusDir(m[2].toLowerCase()) : nudge(m[2].toLowerCase());
    if (a === "splitRight") return split("right");
    if (a === "splitDown") return split("down");
    if (a === "paneZoom") return zoom();
  }

  // ---- wrapped functions
  const act0 = window.activate;
  window.activate = function (t) {
    if (t && t.view && !t.view.tree) plain(t);
    if (t && t.view) t.view.focus = t.id;
    act0.apply(this, arguments);
    render();
  };
  const close0 = window.closeTab;
  window.closeTab = function (t) {
    const v = t && t.view;
    if (v && v.tree) {
      const ms = T.leaves(v.tree),
        i = ms.indexOf(t.id);
      detach(t);
      if (active === t) {
        const left = v.tree ? T.leaves(v.tree) : ms.filter(id => id !== t.id);
        const nid = left[Math.min(Math.max(0, i), left.length - 1)];
        if (nid && byId[nid]) act0(byId[nid]);
      }
    }
    const r = close0.apply(this, arguments);
    render();
    return r;
  };
  const fit0 = window.fitAll;
  window.fitAll = function () {
    render();
    return fit0.apply(this, arguments);
  };
  const draw0 = window.drawCards;
  window.drawCards = function () {
    draw0.apply(this, arguments);
    badges();
    updateHeads();
  };
  function badges() {
    const vs = views();
    for (const c of document.querySelectorAll("#cards .card[data-id]")) {
      const t = byId[+c.dataset.id];
      if (!t || !t.view) continue;
      c.classList.add("split");
      // a redraw that was held back keeps the old card, which has its badge already
      c.querySelectorAll(".psb").forEach(x => x.remove());
      const b = mk("span", "psb");
      b.innerHTML = I.badge + (vs.length > 1 ? "<b>" + (vs.indexOf(t.view) + 1) + "</b>" : "");
      b.title =
        "In a split view with " +
        (T.count(t.view.tree) - 1) +
        " other session" +
        (T.count(t.view.tree) > 2 ? "s" : "") +
        ". Click to show the view.";
      const ci = c.querySelector(".ci");
      if (ci) ci.after(b);
      else c.prepend(b);
    }
  }
  // a pane on the screen is in use, so its history is not dropped (idleScrollbackTrim)
  setInterval(() => {
    if (!L || !active || !active.view) return;
    const now = Date.now();
    for (const p of L.panes) {
      const t = byId[p.id];
      if (t) t.leftAt = now;
    }
  }, 30000);

  // ---- saving: "panes" is stored with the first session of the view, "z" = the pane that fills the view
  function saveFor(t) {
    const v = t.view;
    if (!v || !v.tree) return undefined;
    const ids = T.leaves(v.tree);
    if (ids[0] !== t.id) return undefined;
    const s = T.serialise(v.tree);
    if (v.zoom && s && typeof s === "object") {
      const f = active && active.view === v ? active.id : v.focus;
      s.z = ids.includes(f) ? f : ids[0];
    }
    return s;
  }
  function restore(saved) {
    let any = false;
    const live = new Set(tabs.map(t => t.id));
    for (const s of saved || []) {
      if (!s || !s.panes) continue;
      const tree = T.restore(s.panes, live);
      if (!tree) continue;
      const ids = T.leaves(tree).filter(id => byId[id] && !byId[id].view);
      const tr = ids.length === T.count(tree) ? tree : T.restore(T.serialise(tree), new Set(ids));
      if (!tr) continue;
      const z = s.panes.z,
        v = { tree: tr, zoom: Number.isInteger(z) && T.has(tr, z) };
      if (v.zoom) v.focus = z;
      for (const id of T.leaves(tr)) join(byId[id], v);
      any = true;
    }
    if (any) {
      activate(active || tabs[0]);
      saveTabs();
    }
  }

  window.Panes = {
    action,
    split,
    addTo,
    detach,
    dissolve,
    popOut,
    openGroup,
    openFolder,
    equalize,
    zoom,
    restore,
    saveFor,
    render,
    views,
    layout: () => L,
  };
  drawCards();
  render();
})();
