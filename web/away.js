// "While you were away", page side: notices that you come back (the window gets focus, you touch it after a break, or you open
// a session you have not looked at for a while), asks for the facts (app/AwayHost.cs), lets away-model.js judge them and shows
// one small card. Read only, no polling; the rules and the styles load on first use.
(function () {
  "use strict";
  if (!DEFAULTS.away) DEFAULTS.away = { show: false };
  if (!CFG.away) CFG.away = { ...DEFAULTS.away };
  P.back = '<circle cx="12" cy="12" r="8.5"/><path d="M12 7v5l3.5 2"/>';
  // away: a session you did not look at this long; idle: no touch this long means nobody is at the computer; wait: for an answer
  const T = { away: 3 * 60000, idle: 10 * 60000, wait: 30000 };
  const MARK_EVERY_MS = 5000;
  const FOLDERS_KEPT = 40;
  const DELETED_KEPT = 200;
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  const seen = new Map(),
    busyAsk = new Set();
  let lastInput = Date.now(),
    marked = 0,
    ready = null,
    rid = 1,
    box = null;
  const waits = new Map();
  let items = []; // {id, since, sum}: shown on the card, or waiting behind the chip

  /* ---------- when did you last look at a session ---------- */
  const saved = store.get("away.seen", {}) || {},
    dels = store.get("away.del", {}) || {};
  // Sessions from before this window. Ids start at 1 again, so a new session must not take over the saved time of an old one.
  const kept = new Set();
  function look(t, at) {
    seen.set(t.id, at || Date.now());
  }
  function seenAt(t) {
    if (seen.has(t.id)) return seen.get(t.id);
    const s = kept.has(t.id) ? saved[t.id] : null;
    const at = s && s.cwd0 === (t.cwd || "") && +s.at > 0 ? +s.at : Date.now();
    seen.set(t.id, at);
    return at;
  }
  function save() {
    const o = {};
    for (const t of tabs) if (!t.machine) o[t.id] = { at: seenAt(t), cwd0: t.cwd || "" };
    store.set("away.seen", o);
  }
  const shown = t => t === active || !!(t.el && getComputedStyle(t.el).visibility === "visible");
  const gone = () => Date.now() - lastInput > T.idle;
  const here = () => document.hasFocus() && !gone();
  // what is on the screen now counts as looked at
  function tick(at) {
    marked = Date.now();
    if (!tabs.length) return;
    for (const t of tabs) {
      if (shown(t) && !items.some(i => i.id === t.id) && !busyAsk.has(t.id)) look(t, at || marked);
      else seenAt(t);
    }
    save();
  }
  addEventListener("blur", () => tick(gone() ? lastInput : 0));
  addEventListener("pagehide", () => {
    if (here()) tick();
    else save();
  });
  addEventListener("focus", () => {
    lastInput = Date.now();
    setTimeout(back, 150);
  });
  function touched() {
    if (!document.hasFocus()) return;
    const was = gone(),
      before = lastInput;
    lastInput = Date.now();
    if (was) {
      tick(before);
      back();
    } else if (lastInput - marked > MARK_EVERY_MS) tick();
  }
  for (const k of ["pointerdown", "pointermove", "keydown", "wheel"])
    addEventListener(k, touched, { capture: true, passive: true });
  // live output since you last looked (a session that printed nothing has nothing to report)
  const note0 = window.noteOutput;
  window.noteOutput = function (t) {
    if (t) {
      if (!seen.has(t.id)) seenAt(t);
      if (!t.replay) t.outWall = Date.now();
    }
    return note0.apply(this, arguments);
  };
  const act0 = window.activate;
  window.activate = function (t) {
    const at = here();
    if (at && t !== active) tick();
    const r = t && t !== active && at && due(t);
    const x = act0.apply(this, arguments);
    if (r) ask([t], true);
    else if (t && here() && !items.some(i => i.id === t.id) && !busyAsk.has(t.id)) look(t);
    return x;
  };
  const route0 = window.route;
  window.route = function (o) {
    if (o && (o.t === "away" || o.t === "awayGone")) {
      const w = waits.get(o.rid);
      if (w) {
        waits.delete(o.rid);
        w(o);
      }
      return;
    }
    if (o && o.t === "sessions" && !o.reconnect)
      for (const s of [...(o.list || []).filter(x => x.alive), ...(o.saved || [])]) kept.add(s.id);
    const r = route0.apply(this, arguments);
    if (o && o.t === "sessions" && !o.reconnect)
      setTimeout(() => {
        if (here()) back();
      }, 4000);
    return r;
  };
  function due(t) {
    if (t.machine) return false;
    const s = seenAt(t);
    return Date.now() - s >= T.away && (t.outWall === undefined ? kept.has(t.id) && !!saved[t.id] : t.outWall > s);
  }
  function back() {
    const L = tabs.filter(due);
    if (L.length) ask(L, true);
  }

  /* ---------- facts ---------- */
  function libs() {
    if (!ready) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "away.css";
      document.head.appendChild(css);
      ready = (window.ActivityModel ? Promise.resolve() : loadScript("activity-model.js"))
        .then(() => loadScript("away-model.js"))
        .catch(e => {
          ready = null;
          throw e;
        });
    }
    return ready;
  }
  const call = m =>
    new Promise(res => {
      const id = rid++;
      waits.set(id, res);
      m.rid = id;
      J(m);
      setTimeout(() => {
        if (waits.delete(id)) res(null);
      }, T.wait);
    });
  async function facts(t, since) {
    const o = await call({
      t: "away",
      id: t.id,
      cwd: t.cwd || "",
      ttl: t.title || "",
      claude: t.kind === "claude",
      since,
    });
    if (!o) return null;
    let entries = [],
      partial = !!o.partial;
    for (const x of o.texts || []) {
      const m = ActivityModel.createModel();
      ActivityModel.ingest(m, x);
      if (m.dropped || m.bad) partial = true;
      entries = entries.concat(m.entries);
      await new Promise(r => setTimeout(r, 0));
    }
    const f = o.folder || { ok: false, files: [] },
      key = (t.cwd || "").toLowerCase(),
      known = new Set(dels[key] || []);
    const D = (f.files || []).filter(x => x.s === "D").map(x => x.path);
    f.files = (f.files || []).filter(x => x.s !== "D" || !known.has(x.path)); // a deletion is news once
    const q = { entries, since, session: o.session, partial, folder: f };
    let s = AwayModel.summarise(q);
    const mine = s.files.filter(x => x.by === "session" && x.what !== "deleted").map(x => x.path);
    if (mine.length) {
      const g = await call({ t: "awayGone", paths: mine });
      if (g && g.gone && g.gone.length) {
        q.gone = new Set(g.gone.map(p => p.toLowerCase()));
        s = AwayModel.summarise(q);
      }
    }
    return { s, D, key };
  }
  let chain = Promise.resolve();
  function ask(list, auto) {
    list = list.filter(t => !t.machine && !busyAsk.has(t.id));
    const got = list.map(t => {
      busyAsk.add(t.id);
      const was = items.find(i => i.id === t.id);
      return { t, since: was ? was.since : seenAt(t) };
    });
    return (chain = chain.then(async () => {
      let any = false;
      try {
        await libs();
        for (const { t, since } of got) {
          if (!tabs.includes(t)) continue;
          const r = await facts(t, since);
          if (!r) continue;
          if (AwayModel.worth(r.s)) {
            any = true;
            items = items.filter(i => i.id !== t.id);
            items.push({ id: t.id, since, sum: r.s, D: r.D, key: r.key });
          } else if (auto || shown(t)) look(t);
        }
      } catch (e) {
        if (!auto) toast("The summary could not load. Try again.", "err");
      } finally {
        for (const g of got) busyAsk.delete(g.t.id);
      }
      chip();
      if (any && (!auto || (CFG.away || {}).show === true)) open(!auto);
      return any;
    }));
  }
  function settle(i) {
    const t = byId[i.id];
    if (t) look(t);
    dels[i.key] = i.D.slice(0, DELETED_KEPT);
    const folders = Object.keys(dels);
    if (folders.length > FOLDERS_KEPT) delete dels[folders[0]];
    store.set("away.del", dels);
  }

  /* ---------- card ---------- */
  const clock = ms => {
    const d = new Date(ms),
      p = n => String(n).padStart(2, "0"),
      h = p(d.getHours()) + ":" + p(d.getMinutes());
    return d.toDateString() === new Date().toDateString()
      ? h
      : d.toLocaleDateString(undefined, { day: "numeric", month: "short" }) + " " + h;
  };
  const span = ms => {
    const m = Math.round(ms / 60000);
    if (m < 60) return m + " min";
    if (m < 1440) return Math.floor(m / 60) + " h" + (m % 60 ? " " + (m % 60) + " min" : "");
    return Math.floor(m / 1440) + " d " + Math.floor((m % 1440) / 60) + " h";
  };
  const safe = (s, n) => cleanText(ActivityModel.redact(s).replace(/\s+/g, " "), n || 300);
  const more = new Set(), // lists shown in full, "<id>:<name of the list>"
    opened = new Set(); // sessions unfolded
  function close(refocus) {
    if (box) {
      const had = box.contains(document.activeElement);
      box.remove();
      box = null;
      if ((had || refocus) && active) termFocus();
    }
    chip();
  }
  function dismiss() {
    for (const i of items) settle(i);
    items = [];
    opened.clear();
    more.clear();
    save();
    close(true);
  }
  function open(focus) {
    items = items.filter(i => byId[i.id]);
    if (!items.length) return close();
    const top = box ? box.querySelector(".awl").scrollTop : 0;
    if (box) box.remove();
    box = el("section", "");
    box.id = "away";
    box.setAttribute("role", "region");
    box.setAttribute("aria-label", "While you were away");
    box.addEventListener("keydown", e => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        dismiss();
      }
    });
    const h = el("div", "awh"),
      tt = el("div", "awt");
    tt.append(
      el("b", "", "While you were away"),
      el("small", "", span(Date.now() - Math.min(...items.map(i => i.since)))),
    );
    const x = el("button", "ib");
    x.innerHTML = svg("close");
    x.title = "Close this summary (Esc)";
    x.setAttribute("aria-label", "Close this summary");
    x.onclick = dismiss;
    h.append(tt, x);
    const list = el("div", "awl");
    const rank = i => ({ bad: 0, warn: 1, ok: 2, mute: 3 })[AwayModel.testWords(i.sum.test, clock).tone];
    const L = items.slice().sort((a, b) => rank(a) - rank(b));
    for (const i of L) list.append(card(i, L.length === 1));
    box.append(h, list);
    $("#main").append(box);
    list.scrollTop = top;
    if (focus) x.focus();
    chip();
  }
  function sect(list, id, name, rows, cap) {
    if (!rows.length) return;
    const key = id + ":" + name,
      all = more.has(key);
    const s = el("div", "aws");
    s.append(el("h5", "", name));
    for (const r of all ? rows : rows.slice(0, cap)) s.append(r);
    if (rows.length > cap) {
      const b = el("button", "awm", all ? "Show fewer" : "Show all " + rows.length);
      b.onclick = () => {
        all ? more.delete(key) : more.add(key);
        open();
      };
      s.append(b);
    }
    list.append(s);
  }
  function card(i, single) {
    const t = byId[i.id],
      s = i.sum,
      d = el("div", "awc"),
      un = single || opened.has(i.id);
    const head = el("div", "awn"),
      nm = el("button", "awg", tabTitle(t));
    nm.title = "Go to this session";
    nm.onclick = () => {
      settle(i);
      items = items.filter(x => x !== i);
      close();
      activate(t);
    };
    const st = t.ended ? "ended" : t.asking ? "needs you" : t.busy ? "working" : "";
    head.append(nm);
    if (st) head.append(el("span", "awst " + (t.asking ? "ask" : ""), st));
    d.append(head);
    const w = AwayModel.testWords(s.test, clock),
      p = el("div", "awp " + w.tone);
    p.append(el("i"));
    const pt = el("div");
    pt.append(el("b", "", w.head));
    if (w.sub) pt.append(el("small", "", safe(w.sub, 600)));
    if (s.test.line) {
      const c = el("code", "", safe(s.test.line, 200));
      c.title = safe(s.test.line, 600);
      pt.append(c);
    }
    p.append(pt);
    d.append(p);
    const nf = AwayModel.nf,
      bits = [(s.filesCut ? "at least " : "") + nf(s.fileCount, "file") + " changed"];
    if (s.commits) bits.push(nf(s.commits, "commit"));
    if (s.cmds.length) bits.push(nf(s.cmds.length, "command"));
    if (s.errors.length) bits.push(nf(s.errors.length, "error"));
    if (!s.folderOk && !s.fileCount)
      bits[0] = s.session === "ok" ? "no file changes seen" : "files could not be checked";
    if (!single) {
      const b = el("button", "awsum", (un ? "\u25be " : "\u25b8 ") + bits.join(" \u00b7 "));
      b.setAttribute("aria-expanded", String(un));
      b.onclick = () => {
        un ? opened.delete(i.id) : opened.add(i.id);
        open();
      };
      d.append(b);
    } else d.append(el("div", "awsum", bits.join(" \u00b7 ")));
    if (!un) return d;
    const row = f => {
      const gone = f.what === "deleted",
        r = el(gone ? "div" : "button", "awf");
      const rel = relTo(f.path, t.cwd);
      r.append(
        el("span", "awk " + f.what, f.what),
        el("span", "awpth", cleanText(rel, 300)),
        el("time", "", f.at ? clock(f.at) : ""),
      );
      r.title = cleanText(f.path, 600) + (gone ? "" : "\nOpen in the viewer");
      if (!gone) r.onclick = () => openFile(f.path);
      return r;
    };
    const mine = s.files.filter(f => f.by === "session"),
      oth = s.files.filter(f => f.by !== "session");
    sect(d, i.id, s.session === "ok" ? "Files this session changed" : "Files", mine.map(row), 6);
    sect(
      d,
      i.id,
      s.session === "ok" ? "Also changed in this folder (this or another program)" : "Files changed in this folder",
      oth.map(row),
      mine.length ? 3 : 6,
    );
    const cr = c => {
      const r = el("div", "awx " + c.state);
      r.append(
        el(
          "span",
          "awk",
          c.state === "ok" ? "ok" : c.state === "err" ? "failed" : c.state === "stop" ? "stopped" : "no result",
        ),
        el("code", "", safe(c.text, 300)),
        el("time", "", c.at ? clock(c.at) : ""),
      );
      r.title = safe(c.text, 900);
      return r;
    };
    sect(
      d,
      i.id,
      "Errors",
      s.errors.map(e => {
        const r = cr({ text: e.text, at: e.at, state: "err" });
        if (e.msg) r.append(el("small", "", safe(e.msg, 240)));
        return r;
      }),
      3,
    );
    sect(d, i.id, "Commands", s.cmds.filter(c => c.state !== "err").map(cr), 4);
    if (s.askGit) d.append(el("p", "awq", "Changes: open the Changes panel to allow it."));
    if (s.partial) d.append(el("p", "awq", "This session is very long: only its newest part was read."));
    return d;
  }
  function relTo(p, cwd) {
    const c = (cwd || "").replace(/[\\/]+$/, "") + Os.native("/");
    return cwd && p.toLowerCase().startsWith(c.toLowerCase()) ? p.slice(c.length) : short(p);
  }

  /* ---------- chip, palette, settings ---------- */
  const ch = el("button", "chip none");
  ch.id = "cAway";
  ch.innerHTML = svg("back");
  const cl = el("span", "", "While you were away");
  ch.append(cl);
  ch.title = "What your sessions did since you last looked";
  ch.onclick = () => (box ? close(true) : open(true));
  $("#chips").before(ch);
  function chip() {
    items = items.filter(i => byId[i.id]);
    ch.classList.toggle("none", !items.length || !!box);
    cl.textContent = "While you were away" + (items.length > 1 ? " (" + items.length + ")" : "");
  }
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({ label: "While you were away", hint: "summary of every session", fn: () => manual() });
    return L;
  };
  async function manual() {
    if (items.length) return open(true);
    const L = tabs.filter(t => !t.machine && !shown(t) && t.outWall > seenAt(t));
    if (!L.length || !(await ask(L, false))) toast("Nothing new since you last looked");
  }
  const row = (label, desc, on, fn) => {
    const r = el("div", "sr"),
      t = el("div", "stx");
    t.append(el("b", "", label), el("small", "", desc));
    const s = el("button", "tg" + (on ? " on" : ""));
    s.append(el("i"));
    s.setAttribute("role", "switch");
    s.setAttribute("aria-label", label);
    s.setAttribute("aria-checked", String(on));
    s.title = on ? "Turn off" : "Turn on";
    s.onclick = () => fn(!on);
    r.append(t, s);
    return r;
  };
  settingsSections.splice(
    settingsSections.findIndex(s => s[0] === "keys"),
    0,
    ["away", "While you are away"],
  );
  settingsPages.away = () => {
    const w = el("div"),
      k = CFG.keepAwake || {};
    w.append(
      el("h3", "", "When you come back"),
      row(
        "Show what happened",
        "Opens a card by itself when you come back: files changed, commands, errors, and whether tests really ran. Off: it waits in the status bar.",
        (CFG.away || {}).show === true,
        v => setPrefExt("away.show", v),
      ),
      el("h3", "", osT("Keep the PC awake")),
      row(
        "Stay awake while an agent works",
        osT(
          "Windows does not go to sleep until all agents are finished or wait for you. The screen can still turn off.",
        ),
        k.on !== false,
        v => setPrefExt("keepAwake.on", v),
      ),
      row(
        "Also on battery",
        osT("Uses more battery. Off: the PC may sleep while it is unplugged."),
        k.battery === true,
        v => setPrefExt("keepAwake.battery", v),
      ),
      el(
        "p",
        "note",
        osT(
          "Your Windows power settings are not changed. Closing the laptop lid can still put the PC to sleep, and so can closing the Chilli window.",
        ),
      ),
    );
    return w;
  };
  window.Away = {
    T,
    ask,
    open,
    close,
    dismiss,
    back,
    tick,
    seen,
    get items() {
      return items;
    },
    get box() {
      return box;
    },
  };
})();
