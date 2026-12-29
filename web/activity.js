// Activity view: a log of every tool call of the active Claude session, read piece by piece from its transcript
// (app/ActivityHost.cs). The transcript is untrusted: it reaches the page only through textContent, secrets are masked unless
// "Show secrets" is on, and nothing in it is ever run.
(function () {
  "use strict";
  const M = window.ActivityModel;
  const REPLY_LIMIT_MS = 8000; // ask again when no answer came by then
  const SUB_REFRESH_MS = 5000;
  const BG_REFRESH_MS = 2000;
  const BG_TEXT_CAP = 64 * 1024;
  const TICK_MS = 250;
  const SUB_ROWS = 200;
  const HEIGHTS_CAP = 4000;
  const KEPT_SESSIONS = 6; // the others are read again when their panel is shown
  const ST = new Map(); // tab id -> {model, file, offset, loaded, why, subs: Map(agent -> {...}), bg: Map(path -> {...})}
  const UI = {
    chip: "all",
    q: "",
    reveal: false,
    follow: true,
    mounted: false,
    timer: 0,
    last: 0,
    busy: false,
    sent: 0,
    tid: 0,
    heights: new Map(),
    open: new Set(),
    full: new Set(),
    scrollFn: null,
    raf: 0,
    remeasure: 0,
    lastAsk: null,
  };
  const cfg = () => {
    const c = (typeof CFG !== "undefined" && CFG.activity) || {};
    return {
      preview: Math.max(2, Math.min(50, +c.previewLines || 8)),
      poll: Math.max(500, Math.min(5000, +c.pollMs || 1000)),
    };
  };
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const shown = s => (UI.reveal ? String(s || "") : M.redact(s));
  const pad = n => String(n).padStart(2, "0");
  const clock = ms => {
    if (!ms) return "";
    const d = new Date(ms);
    return pad(d.getHours()) + ":" + pad(d.getMinutes()) + ":" + pad(d.getSeconds());
  };
  const GLYPH = { run: "", bg: "◷", ok: "✓", err: "✗", stop: "■" };
  const STATE_TXT = {
    run: "running",
    bg: "running in the background",
    ok: "finished",
    err: "failed",
    stop: "interrupted",
  };
  const CHIPS = [
    ["all", "All"],
    ["cmd", "Commands"],
    ["err", "Errors"],
    ["file", "Files"],
    ["search", "Search"],
    ["web", "Web"],
    ["agent", "Agents"],
    ["other", "Other"],
  ];
  function chipFilter(chip) {
    if (chip === "all") return {};
    if (chip === "cmd") return { commands: true };
    if (chip === "err") return { errors: true };
    return { kinds: new Set(chip === "other" ? ["other", "task", "mcp"] : [chip]) };
  }
  function state(id) {
    let s = ST.get(id);
    if (!s) {
      s = { model: M.createModel(), file: "", offset: 0, loaded: false, why: "", subs: new Map(), bg: new Map() };
      ST.set(id, s);
    }
    return s;
  }
  // called for the session on screen: the ones shown longest ago go
  function keepFew(id) {
    const s = state(id);
    ST.delete(id);
    ST.set(id, s);
    for (const old of [...ST.keys()].slice(0, -KEPT_SESSIONS)) forget(old);
  }
  function forget(id) {
    const s = ST.get(id);
    if (!s) return;
    for (const e of s.model.entries) for (const kept of [UI.open, UI.full, UI.heights]) kept.delete(e.id);
    ST.delete(id);
  }
  const closeTab0 = window.closeTab;
  window.closeTab = function (t) {
    const r = closeTab0.apply(this, arguments);
    if (t && !byId[t.id]) forget(t.id);
    return r;
  };
  const isClaude = t => !!(t && t.kind === "claude");
  const isShown = () => UI.mounted && V.path === window.ACTP;
  // lines of output, counted once per output
  function lineCount(e) {
    if (e._n == null || e._o !== e.out) {
      e._o = e.out;
      let n = 1,
        i = -1;
      while ((i = e.out.indexOf("\n", i + 1)) >= 0) n++;
      e._n = e.out ? n : 0;
    }
    return e._n;
  }
  function firstLines(s, n) {
    let i = -1;
    for (let k = 0; k < n; k++) {
      i = s.indexOf("\n", i + 1);
      if (i < 0) return s;
    }
    return s.slice(0, i);
  }

  /* ---------- polling, only while the view is shown ---------- */
  function poll(force) {
    const t = active;
    if (!isShown() || !isClaude(t) || !t.cwd) return;
    if (!force && (isTerm() ? document.hidden : !document.hasFocus())) return; // a build is watched while you work in another window
    keepFew(t.id);
    const s = state(t.id);
    if (!(UI.busy && performance.now() - UI.sent < REPLY_LIMIT_MS)) {
      UI.busy = true;
      UI.sent = performance.now();
      UI.tid = t.id;
      J({ t: "activity", id: t.id, cwd: t.cwd, ttl: t.title || "", file: s.file, offset: s.offset });
    }
    // opened sub-agents and background commands: their own small reads
    for (const e of s.model.entries) {
      if (!UI.open.has(e.id)) continue;
      if (e.agent && s.file) {
        const sub = s.subs.get(e.agent) || {
          model: M.createModel(),
          file: "",
          offset: 0,
          busy: 0,
          loaded: false,
          why: "",
        };
        s.subs.set(e.agent, sub);
        if (
          !(sub.busy && performance.now() - sub.busy < REPLY_LIMIT_MS) &&
          (e.state === "run" || e.state === "bg" || !sub.loaded || performance.now() - (sub.at || 0) > SUB_REFRESH_MS)
        ) {
          sub.busy = performance.now();
          J({
            t: "activity",
            id: t.id,
            cwd: t.cwd,
            ttl: t.title || "",
            file: s.file,
            offset: s.offset,
            agent: e.agent,
            subFile: sub.file,
            subOffset: sub.offset,
          });
        }
      }
      if (e.bg && e.bg.path && isLocalDrivePath(e.bg.path)) {
        const b = s.bg.get(e.bg.path) || { text: "", size: 0, at: 0, ok: true };
        s.bg.set(e.bg.path, b);
        if (performance.now() - b.at > BG_REFRESH_MS) {
          b.at = performance.now();
          J({ t: "activity", id: t.id, bg: e.bg.path });
        }
      }
    }
  }

  function onHost(o) {
    if (!byId[o.id] || !ST.has(o.id)) return; // closed or given up while the answer was on its way
    const s = state(o.id);
    if (o.t === "activityLive") {
      window.Terminals && Terminals.onHost(o, s);
      return;
    }
    if (o.t === "activityBg") {
      const b = s.bg.get(o.path);
      if (b) {
        b.ok = !!o.ok;
        b.text = o.ok ? M.cleanOut(String(o.text || "")).slice(-BG_TEXT_CAP) : "";
        b.size = +o.size || 0;
        b.loaded = true;
      }
      return softRender(o.id);
    }
    if (o.agent) {
      const sub = s.subs.get(o.agent);
      if (!sub) return;
      sub.busy = 0;
      sub.at = performance.now();
      sub.loaded = true;
      if (!o.ok) {
        sub.why = o.why || "none";
        return softRender(o.id);
      }
      sub.why = "";
      if (o.reset) sub.model = M.createModel();
      sub.file = String(o.subFile || "");
      sub.offset = +o.offset || 0;
      M.ingest(sub.model, String(o.text || ""));
      if (o.more) {
        sub.at = -Infinity; // the rest at once
        setTimeout(() => poll(true), 0);
      }
      return softRender(o.id);
    }
    if (o.id === UI.tid) {
      UI.busy = false;
      if (UI.lastAsk && !UI.askReady && --UI.askWait <= 0) {
        UI.askReady = true;
        if (!o.more) setTimeout(() => softRender(o.id), 0);
      }
    }
    if (!o.ok) {
      s.loaded = true;
      s.why = o.why || "none";
      return softRender(o.id);
    }
    s.why = "";
    const first = !s.loaded;
    s.loaded = true;
    if (o.reset) {
      s.model = M.createModel();
      UI.heights.clear();
    }
    s.file = String(o.file || "");
    s.offset = +o.offset || 0;
    const ch = M.ingest(s.model, String(o.text || ""));
    if (o.more) setTimeout(() => poll(true), 0);
    if (ch || o.reset || first) softRender(o.id);
  }
  const isTerm = () => store.get("act.view", "term") !== "log";
  function view(v) {
    store.set("act.view", v);
    if (V.path === window.ACTP) show();
  }
  // the two views of the panel: what runs, and everything Claude did
  function switcher() {
    const w = mk("div", "actsw");
    w.setAttribute("role", "tablist");
    for (const [k, l] of [
      ["term", "Terminals"],
      ["log", "All steps"],
    ]) {
      const on = (k === "term") === isTerm();
      const x = mk("button", on ? "on" : "", l);
      x.type = "button";
      x.setAttribute("role", "tab");
      x.setAttribute("aria-selected", String(on));
      x.onclick = () => view(k);
      w.append(x);
    }
    return w;
  }
  function softRender(id) {
    if (isShown() && active && active.id === id) render();
  }

  /* ---------- open and leave ---------- */
  function show() {
    const b = $("#vb");
    if (!b) return;
    leave(true);
    b.textContent = "";
    b.classList.add("actv");
    UI.mounted = true;
    UI.follow = true;
    b.classList.toggle("actt", isTerm());
    const t = active,
      vt = $("#vt");
    vt.textContent = "Activity";
    vt.appendChild(mk("small", "", t ? tabTitle(t) : ""));
    UI.timer = setInterval(tick, TICK_MS);
    UI.last = 0;
    if (isTerm()) {
      Terminals.mount(b, { state, switcher, shown, short });
      Terminals.render();
      poll(true);
      return;
    }
    const root = mk("div", "act");
    root.id = "act";
    const head = mk("div", "acth");
    const top = mk("div", "atop");
    top.append(switcher(), mk("span", "actcount", ""));
    head.appendChild(top);
    const bar = mk("div", "actbar");
    const q = mk("input", "actq");
    q.type = "search";
    q.placeholder = "Filter commands, paths, output";
    q.value = UI.q;
    q.spellcheck = false;
    q.oninput = () => {
      UI.q = q.value;
      UI.follow = true;
      render();
    };
    q.onkeydown = e => {
      if (e.key === "Escape") {
        if (q.value) {
          q.value = "";
          UI.q = "";
          render();
        } else active && termFocus();
        e.stopPropagation();
      }
    };
    const chips = mk("div", "actchips");
    for (const [k, l] of CHIPS) {
      const c = mk("button", "actchip" + (UI.chip === k ? " on" : ""), l);
      c.dataset.k = k;
      c.onclick = () => {
        UI.chip = k;
        chips.querySelectorAll(".actchip").forEach(x => x.classList.toggle("on", x.dataset.k === k));
        UI.follow = true;
        render();
      };
      chips.appendChild(c);
    }
    const rv = mk("label", "actrev");
    const cb = document.createElement("input");
    cb.type = "checkbox";
    cb.checked = UI.reveal;
    cb.onchange = () => {
      UI.reveal = cb.checked;
      UI.heights.clear();
      render();
    };
    rv.title = "Tokens, keys, passwords and bearer values are hidden by default in what is shown, searched and copied";
    rv.append(cb, mk("span", "", "Show secrets"));
    bar.append(q, rv, chips);
    head.appendChild(bar);
    root.appendChild(head);
    const list = mk("div", "actlist");
    list.append(mk("div", "actsp"), mk("div", "actrows"), mk("div", "actsp"));
    root.appendChild(list);
    const jump = mk("button", "actjump", "Jump to latest ↓");
    jump.onclick = () => {
      UI.follow = true;
      render();
      stick();
    };
    root.appendChild(jump);
    b.appendChild(root);
    UI.scrollFn = () => {
      const atEnd = b.scrollHeight - b.scrollTop - b.clientHeight < 40;
      UI.follow = atEnd;
      root.classList.toggle("paused", !atEnd);
      schedule();
    };
    b.addEventListener("scroll", UI.scrollFn, { passive: true });
    render();
    poll(true);
  }
  function leave(quiet) {
    if (UI.timer) {
      clearInterval(UI.timer);
      UI.timer = 0;
    }
    const b = $("#vb");
    if (b) {
      b.classList.remove("actv", "actt");
      if (window.Terminals) Terminals.leave();
      if (UI.scrollFn) b.removeEventListener("scroll", UI.scrollFn);
    }
    UI.scrollFn = null;
    UI.mounted = false;
    UI.busy = false;
    if (!quiet && UI.raf) {
      cancelAnimationFrame(UI.raf);
      UI.raf = 0;
    }
  }
  function tick() {
    if (!UI.mounted) return;
    if (V.path !== window.ACTP) return leave();
    if (document.hidden) return;
    const now = performance.now();
    if (now - UI.last >= cfg().poll) {
      UI.last = now;
      poll(false);
    }
    if (isTerm()) {
      Terminals.tick();
      return;
    }
    // a prompt just appeared: read the transcript first, so the call it is about is in the list before one is marked
    const ask = !!(active && active.asking);
    if (ask !== UI.lastAsk) {
      UI.lastAsk = ask;
      UI.askReady = false;
      if (ask) {
        UI.askWait = UI.busy ? 2 : 1;
        UI.busy = false;
        poll(true);
      }
      render();
      return;
    }
    document.querySelectorAll("#act [data-run]").forEach(el => {
      el.textContent = M.fmtDur(Date.now() - +el.dataset.run);
    });
  }
  function schedule() {
    if (UI.raf) return;
    UI.raf = requestAnimationFrame(() => {
      UI.raf = 0;
      render(true);
    });
  }
  // following = the view is at its end; scrolling away from the end pauses it (a programmatic jump lands at the end anyway)
  function stick() {
    const b = $("#vb");
    if (!b) return;
    b.scrollTop = b.scrollHeight;
  }
  const selecting = () => {
    const s = getSelection();
    return s && !s.isCollapsed && s.anchorNode && $("#act") && $("#act").contains(s.anchorNode);
  };

  /* ---------- drawing: only the rows near the viewport exist ---------- */
  const ROW_PX = 30,
    OPEN_ROW_PX = 124,
    LINE_PX = 16,
    MORE_BUTTON_PX = 24;
  // height of a row that was not drawn yet; corrected once it is measured
  function estimate(e) {
    if (!UI.open.has(e.id)) return ROW_PX;
    const preview = cfg().preview,
      n = lineCount(e);
    const visible = UI.full.has(e.id) ? n : Math.min(n, preview);
    return OPEN_ROW_PX + visible * LINE_PX + (n > preview ? MORE_BUTTON_PX : 0);
  }
  // The calls that pass the filter. Kept until something changes: scrolling asks for them on every frame, and searching masks
  // the whole output.
  let filtered = { key: "", model: null, list: [] };
  function matching(model) {
    const key = [model.version, UI.chip, UI.reveal, UI.q].join("|");
    if (filtered.model !== model || filtered.key !== key) {
      const f = Object.assign({ q: UI.q, reveal: UI.reveal }, chipFilter(UI.chip));
      filtered = { key, model, list: model.entries.filter(e => M.matches(e, f)) };
    }
    return filtered.list;
  }
  function emptyText(t, s) {
    if (!t) return "No session.";
    if (!isClaude(t)) return "This is a shell tab. Open a Claude session to see every command and tool call it makes.";
    if (!s.loaded) return "Reading this session's transcript…";
    if (s.why === "none") return "No transcript found for this session yet. It appears once Claude starts working.";
    if (s.why) return "Could not read this session's transcript.";
    if (s.model.entries.length) return "Nothing matches this filter.";
    return "No tool calls yet. Commands Claude runs, files it reads or edits, searches and sub-agents will show up here as they happen.";
  }
  function sigOf(e, w, ask) {
    return (
      e.state + "|" + UI.open.has(e.id) + UI.full.has(e.id) + "|" + e.out.length + "|" + UI.reveal + "|" + w + "|" + ask
    );
  }
  function render(fromScroll) {
    if (isTerm()) {
      if (UI.mounted) Terminals.render();
      return;
    }
    const root = $("#act"),
      b = $("#vb");
    if (!root || !b || !UI.mounted) return;
    if (fromScroll !== true && selecting()) return;
    const t = active,
      s = t ? state(t.id) : null,
      rows = root.querySelector(".actrows"),
      sps = root.querySelectorAll(".actsp");
    const all = s ? s.model.entries : [];
    const L = s ? matching(s.model) : [];
    const nErr = all.filter(e => e.state === "err").length,
      nRun = all.filter(e => e.state === "run" || e.state === "bg").length;
    root.querySelector(".actcount").textContent =
      (L.length !== all.length ? L.length + " of " : "") +
      all.length +
      " call" +
      (all.length === 1 ? "" : "s") +
      (nErr ? " · " + nErr + " failed" : "") +
      (nRun ? " · " + nRun + " running" : "") +
      (s && s.model.dropped ? " · oldest " + s.model.dropped + " not kept" : "");
    const note = root.querySelector(".actnote");
    if (note) note.remove();
    if (!isClaude(t) || !L.length) {
      rows.textContent = "";
      sps[0].style.height = "0";
      sps[1].style.height = "0";
      root.querySelector(".actlist").before(mk("div", "actnote", emptyText(t, s)));
      root.classList.remove("paused");
      return;
    }
    const w = Math.round(b.clientWidth / 40),
      ask = !!(t && t.asking) && UI.askReady,
      pend = ask ? M.pendingCall(s.model) : null;
    const hs = L.map(e => {
      const c = UI.heights.get(e.id);
      return c && c.sig === sigOf(e, w, pend === e) ? c.h : estimate(e);
    });
    const list = root.querySelector(".actlist"),
      rel = Math.max(0, b.scrollTop - list.offsetTop);
    const rg = M.windowRange(
      hs,
      UI.follow ? Math.max(0, hs.reduce((a, x) => a + x, 0) - b.clientHeight) : rel,
      b.clientHeight,
      600,
    );
    rows.textContent = "";
    const made = [];
    for (let i = rg.start; i < rg.end; i++) {
      const el = row(L[i], s, t, pend === L[i]);
      rows.appendChild(el);
      made.push([L[i], el, i]);
    }
    sps[0].style.height = rg.top + "px";
    sps[1].style.height = rg.bottom + "px";
    let changed = false;
    for (const [e, el, i] of made) {
      const h = el.offsetHeight;
      if (h && Math.abs(h - hs[i]) > 1) changed = true;
      UI.heights.set(e.id, { sig: sigOf(e, w, pend === e), h: h || hs[i] });
    }
    if (UI.heights.size > HEIGHTS_CAP) UI.heights.clear();
    root.classList.toggle("paused", !UI.follow);
    if (UI.follow) stick();
    if (changed && UI.remeasure < 3) {
      UI.remeasure++;
      schedule();
    } else UI.remeasure = 0;
  }

  function btn(label, title, fn) {
    const x = mk("button", "actbtn", label);
    if (title) x.title = title;
    x.onclick = e => {
      e.stopPropagation();
      fn();
    };
    return x;
  }
  function copy(text, what) {
    const raw = String(text || ""),
      out = shown(raw);
    navigator.clipboard
      .writeText(out)
      .then(() => toast(what + " copied" + (out !== raw ? " (secrets hidden: turn on Show secrets to copy them)" : "")))
      .catch(() => toast("Could not copy"));
  }
  // file name first (the part that matters), its folder dimmed after it; full path in the tooltip
  function pathEl(p) {
    const w = mk("span", "actpathw"),
      a = mk("span", "actpath", cleanText(leaf(p) || p, 512)),
      dir = dirOf(p);
    w.title = cleanText(p, 4096);
    w.appendChild(a);
    if (dir && dir !== p) w.appendChild(mk("span", "actdim actdir", " " + short(dir)));
    if (isPlainFilePath(p)) {
      a.classList.add("link");
      a.onclick = e => {
        e.stopPropagation();
        openFile(p);
      };
      w.oncontextmenu = e => {
        e.preventDefault();
        e.stopPropagation();
        fileMenu(e, p);
      };
    }
    return w;
  }
  function outBlock(e, text, cutNote) {
    const preview = cfg().preview,
      n = text ? (text === e.out ? lineCount(e) : text.split("\n").length) : 0,
      full = UI.full.has(e.id);
    const wrap = mk("div", "actout");
    const pre = mk("pre", "actpre");
    pre.textContent = shown(full || n <= preview ? text : firstLines(text, preview));
    linkLocals(pre);
    wrap.appendChild(pre);
    if (n > preview)
      wrap.appendChild(
        btn(full ? "Show less" : "Show all " + n + " lines", "", () => {
          full ? UI.full.delete(e.id) : UI.full.add(e.id);
          render();
        }),
      );
    if (cutNote) wrap.appendChild(mk("div", "actdim", cutNote));
    return wrap;
  }
  function row(e, s, t, pending) {
    const r = mk("div", "actrow k-" + e.kind + " s-" + e.state + (e.side ? " side" : "") + (pending ? " ask" : ""));
    r.dataset.id = e.id;
    const h = mk("div", "actrh");
    const spin = e.state === "run" || e.state === "bg";
    const g = mk("span", "actg" + (spin ? " spin" : ""), spin ? "" : GLYPH[e.state] || "");
    g.title = STATE_TXT[e.state] || "";
    h.append(g, mk("time", "actt", clock(e.start || e.end)));
    h.appendChild(mk("span", "actn", e.orphan ? "result" : e.name));
    if (e.kind === "cmd") {
      const c = mk("span", "actcmd");
      const cmdText = UI.open.has(e.id) ? e.cmd || e.sum : e.desc || (e.cmd || e.sum).split("\n")[0],
        lines = cmdText.split("\n");
      c.title = shown(e.cmd || e.sum || "").slice(0, 2000);
      if (!UI.open.has(e.id)) c.classList.add("one");
      if (e.desc && !UI.open.has(e.id)) c.classList.add("desc");
      c.textContent = shown(
        UI.full.has(e.id) || lines.length <= 4
          ? cmdText
          : lines.slice(0, 4).join("\n") + "\n… (" + (lines.length - 4) + " more lines)",
      );
      h.appendChild(c);
    } else if (e.path && (e.kind === "file" || e.kind === "search")) {
      const c = mk("span", "actsum");
      c.appendChild(pathEl(e.path));
      if (e.kind === "search" && e.sum) c.appendChild(mk("span", "actdim", " " + shown(e.sum.split("  in ")[0])));
      if (e.range) c.appendChild(mk("span", "actdim", " " + e.range));
      if (e.big) c.appendChild(mk("span", "actdim", " (" + e.big + " KB)"));
      h.appendChild(c);
    } else {
      const c = mk("span", "actsum", shown(e.sum || e.desc || ""));
      c.title = shown(e.sum || "").slice(0, 2000);
      h.appendChild(c);
    }
    const d = mk("span", "actd");
    if (e.state === "run" || (e.state === "bg" && !e.end)) {
      if (e.start) {
        d.dataset.run = String(e.start);
        d.textContent = M.fmtDur(Date.now() - e.start);
      }
    } else if (e.state === "bg") d.textContent = "in background";
    else if (e.start && e.end) d.textContent = M.fmtDur(e.end - e.start);
    h.appendChild(d);
    if (e.kind === "cmd" && e.exit != null)
      h.appendChild(mk("span", "actx" + (e.exit ? " bad" : ""), "exit " + e.exit));
    r.appendChild(h);
    // second line: folder, description, notes
    const meta = [];
    if (e.kind === "cmd" && e.cwd) meta.push(short(e.cwd));
    if (e.desc && e.kind !== "agent") meta.push(e.desc);
    if (e.note) meta.push(e.note);
    if (e.side) meta.push("sub-agent");
    if (e.orphan)
      meta.push("result of an earlier call (its start is before the part of the transcript that was loaded)");
    if (meta.length && (e.orphan || UI.open.has(e.id))) r.appendChild(mk("div", "actm", shown(meta.join("  ·  "))));
    // a closed sub-agent row shows the end of its result, or its latest tool call while it runs
    if (e.kind === "agent" && !UI.open.has(e.id)) {
      let tail = "";
      if (e.out) {
        const ls = String(e.out)
          .split("\n")
          .map(x => x.trim())
          .filter(Boolean);
        tail = ls.slice(-2).join("  ·  ");
      } else if (e.agent) {
        const sub = s.subs.get(e.agent);
        const es = sub && sub.loaded && !sub.why ? sub.model.entries : [];
        const x = es[es.length - 1];
        if (x) tail = "latest: " + x.name + " " + (x.sum || x.path || "");
      }
      if (tail) r.appendChild(mk("div", "actm acttail", shown(cleanText(tail, 300))));
    }
    if (pending) {
      const a = mk("div", "actask");
      a.append(
        mk("span", "", "Waiting for your approval in the terminal"),
        btn("Go to the terminal", "", () => {
          if (active) {
            if (typeof NARROW === "function" && NARROW()) closeFile(window.ACTP);
            termFocus();
          }
        }),
      );
      r.appendChild(a);
    }
    const open = UI.open.has(e.id);
    // output: commands show a preview; other calls show theirs when opened (click the line)
    const cut = e.cut
      ? "Output cut: showing " +
        Math.round(e.out.length / 1024) +
        " KB of " +
        Math.max(1, Math.round(e.outLen / 1024)) +
        " KB."
      : "";
    if (e.kind === "cmd" && (open || (e.state === "err" && e.out))) {
      if (e.out) r.appendChild(outBlock(e, e.out, cut));
      else if (e.state === "ok" || e.state === "err") r.appendChild(mk("div", "actdim actnone", "(no output)"));
    } else if (open && e.out) r.appendChild(outBlock(e, e.out, cut));
    h.classList.add("tog");
    h.title = open ? "Hide details" : "Show details";
    h.onclick = () => {
      open ? UI.open.delete(e.id) : UI.open.add(e.id);
      render();
      if (!open) poll(true);
    };
    // background command: output so far
    if (open && e.bg && e.bg.path) {
      const b = s.bg.get(e.bg.path);
      r.appendChild(
        btn("Hide output so far", "Reads the end of " + e.bg.path, () => {
          UI.open.delete(e.id);
          render();
          poll(true);
        }),
      );
      if (!b || !b.loaded) r.appendChild(mk("div", "actdim", "Reading…"));
      else if (!b.ok)
        r.appendChild(mk("div", "actdim", "Its output file is not there any more (or is not in the temp folder)."));
      else
        r.appendChild(
          outBlock(
            { id: e.id + "#bg", out: b.text },
            b.text,
            b.size > BG_TEXT_CAP ? "Showing the last 64 KB of " + Math.round(b.size / 1024) + " KB." : "",
          ),
        );
    }
    // sub-agent: its own tool calls
    if (e.agent) {
      const sub = s.subs.get(e.agent);
      if (e.kind === "agent" && !open)
        r.appendChild(
          btn("Show sub-agent activity", "The tool calls this sub-agent made", () => {
            UI.open.add(e.id);
            render();
            poll(true);
          }),
        );
      if (open) {
        const box = mk("div", "actsub");
        if (!sub || !sub.loaded) box.appendChild(mk("div", "actdim", "Reading the sub-agent's transcript…"));
        else if (sub.why) box.appendChild(mk("div", "actdim", "No transcript found for this sub-agent."));
        else {
          const es = sub.model.entries;
          if (!es.length) box.appendChild(mk("div", "actdim", "No tool calls yet."));
          if (es.length > SUB_ROWS)
            box.appendChild(mk("div", "actdim", es.length - SUB_ROWS + " earlier calls not shown"));
          for (const x of es.slice(-SUB_ROWS)) box.appendChild(row(x, s, t, false));
        }
        r.appendChild(box);
      }
    }
    // actions
    const acts = mk("div", "acta");
    if (e.kind === "cmd" && e.cmd) {
      acts.append(btn("Copy command", "", () => copy(e.cmd, "Command")));
      acts.append(
        btn(
          "Copy and open a shell",
          "Copies the command and opens a shell tab in its folder. Nothing is run: paste it there yourself if you want to run it again.",
          () => runAgain(e),
        ),
      );
    }
    if (e.out) acts.append(btn("Copy output", "", () => copy(e.out, "Output")));
    if (acts.children.length && open) r.appendChild(acts);
    return r;
  }
  // "run again" never runs anything: the command goes to the clipboard and a shell opens in the same folder
  function runAgain(e) {
    const cwd = isLocalDrivePath(e.cwd) ? e.cwd : active && isLocalDrivePath(active.cwd) ? active.cwd : "";
    const raw = e.cmd,
      out = shown(raw);
    navigator.clipboard
      .writeText(out)
      .then(() => {
        newTab("shell", { cwd });
        toast(
          osT("Command copied, NOT run. Paste it in the new shell (Ctrl+V) to run it") +
            (e.name === "Bash" ? osT(" (Claude ran it with bash; this shell may be PowerShell)") : "") +
            (out !== raw ? ". Secrets were hidden in the copy." : "."),
        );
      })
      .catch(() => toast("Could not copy"));
  }
  function preset(k) {
    if (isTerm()) view("log");
    UI.chip = k;
    UI.follow = true;
    const c = $("#act .actchips");
    if (c) c.querySelectorAll(".actchip").forEach(x => x.classList.toggle("on", x.dataset.k === k));
    render();
  }

  window.Activity = { view, runAgain, copy, show, leave, onHost, preset, render, _state: ST, _ui: UI };
})();
