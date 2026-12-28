// "Needs you", the part that is always loaded: what each session is doing, and the counter in the title bar.
// Rules: agents.js (data) and agent-status.js (logic). The list is needsyou-panel.js, loaded on the first open.
// Nothing here polls: it runs when a title, a status report or settled output arrives.
// t.av = "working" | "waiting" | "resting" when the agent itself shows it, "" when Chilli has to guess (app.js).
(function () {
  "use strict";
  const S = window.AgentStatus;
  const LIST_ANSWER_MS = 3000; // how long to wait for the list of processes
  const LIST_FRESH_MS = 15000; // how long that list proves which program runs
  const LONG_WORK_MS = 15000; // shorter turns send no notification
  const START_QUIET_MS = 12000; // no notifications right after the start
  const SETTLE_MS = 500;
  const REPLY_EVERY_MS = 5000;
  let defs = null,
    cfgSeen = null;
  const DEFS = () => {
    if (!defs || cfgSeen !== CFG.agents) {
      cfgSeen = CFG.agents;
      defs = S.compile(window.AGENTS, CFG.agents);
    }
    return defs;
  };
  window.agentNames = () => DEFS().reduce((a, d) => a.concat(d.process), []);
  const looking = t => t === active && document.hasFocus();

  /* ---------- which agent runs in a session ---------- */
  const asked = new Map();
  let rid = 0;
  // A program starts or ends right after these moments, so the icon need not wait for the next regular look
  let looks = [];
  const lookSoon = waits => {
    looks.forEach(clearTimeout);
    looks = waits.map(ms => setTimeout(() => J({ t: "kinds", names: agentNames() }), ms));
  };
  // the shell shows its prompt again: the agent that ran there has ended
  let promptAsked = -1e9;
  const promptBack = t => {
    if (t.replay || t._replaying || !(t.agentExe || (t.kind === "claude" && t.claudeSeen))) return;
    t.promptAt = performance.now();
    if (t.promptAt - promptAsked < 1000) return; // a program can print this in a loop
    promptAsked = t.promptAt;
    lookSoon([100, 450]);
  };
  // Enter in a shell without an agent: it may start one
  window.agentEnter = t => {
    if (!t.machine && t.kind !== "claude" && !t.agentExe) lookSoon([300, 1200]);
  };
  window.agentKinds = o => {
    const A = o.agents || {};
    for (const t of tabs) {
      if ((o.ids || []).includes(t.id)) t.promptAt = 0;
      const exe = A[t.id] || "",
        changed = exe !== (t.agentExe || "");
      t.agentExe = exe;
      if (changed) refreshTab(t);
      t.agentSolo = (o.solo || []).includes(t.id);
      t.agentAt = performance.now();
    }
    if (o.rid && asked.has(o.rid)) {
      asked.get(o.rid)();
      asked.delete(o.rid);
    }
  };
  // Claude has ended and the shell is back: icon, state and status bar follow (app.js onKinds)
  window.claudeGone = t => {
    const now = performance.now();
    const gap = t.promptAt && now - t.promptAt < 3000 ? 200 : 3000;
    if (now - (t.claudeMissedAt || -1e9) < gap) return false; // two answers at the same moment count once
    t.claudeMissedAt = now;
    t.claudeMissed = (t.claudeMissed || 0) + 1;
    return S.claudeLeft({
      missed: t.claudeMissed,
      seen: t.claudeSeen,
      back: !!t.promptAt,
      fresh: Date.now() - (t.glyphAt || 0) < 20000,
      rows: t.claudeMissed >= 2 ? rows(t) : [],
    });
  };
  const listNow = () =>
    new Promise(res => {
      const n = ++rid;
      asked.set(n, () => res(true));
      setTimeout(() => {
        if (asked.delete(n)) res(false);
      }, LIST_ANSWER_MS);
      J({ t: "kinds", names: agentNames(), rid: n });
    });
  const def = t =>
    S.find(DEFS(), {
      app: t.ps && t.ps.size ? (S.sum(t.ps) || {}).app : "",
      process: t.agentExe,
      kind: t.kind,
      title: t.rawTitle || "",
    });
  // only the process list proves that a program runs (a title or a report can be printed by anything); "" = not proven, or another
  // program runs beside it in the same shell (that one could have printed the question)
  window.agentRuns = t => {
    if (t.machine || !t.agentExe || !t.agentSolo || performance.now() - (t.agentAt || -1e9) > LIST_FRESH_MS) return "";
    const d = DEFS().find(x => x.process.includes(t.agentExe));
    return d && d.buttons ? d.id : "";
  };
  window.agentCheck = async t => (await listNow()) && agentRuns(t) !== "";
  window.agentName = t => {
    const d = def(t);
    return d ? d.name : "";
  };

  /* ---------- signals ---------- */
  const rows = t => {
    const b = t.term.buffer.active,
      o = [];
    for (let i = b.baseY; i < b.baseY + t.term.rows && i < b.length; i++) {
      const l = b.getLine(i);
      if (l) o.push(l.translateToString(true));
    }
    return o;
  };
  function view(t, r) {
    return S.look(def(t), { report: t.ps && t.ps.size ? S.sum(t.ps) : null, title: t.rawTitle || "", rows: r });
  }
  // app.js checkAttention asks here first (output has settled). null = not a known agent: its general patterns decide.
  window.agentLook = function (t) {
    if (t.machine) return null;
    const r = rows(t),
      v = view(t, r);
    if (t.note && (t.lastOut || 0) > t.note.at + 1500) t.note = null; // the program went on: its notification is old
    if (!v.state && t.note && t.note.waiting) return { waiting: true, sig: "n" + t.note.at, text: t.note.text };
    if (v.soft && (v.limit || v.error)) stop(t, v);
    if (!v.state) {
      set(t, "", v);
      return null;
    }
    set(t, v.state, v);
    if (v.state !== "waiting") return { waiting: false };
    const text = v.text || S.brief(r) || "";
    return {
      waiting: true,
      sig:
        "a" +
        r
          .join("")
          .replace(/[❯>\s]|\d+ more lines?/g, "")
          .slice(-1500),
      text,
    };
  };
  function stop(t, v) {
    const k = v.limit || v.error;
    if (t.stopText === k) return;
    t.stopText = k;
    t.limit = v.limit || "";
    t.error = v.error || "";
    t.stopAt = Date.now();
    t.seen = looking(t);
    changed(t);
  }
  function set(t, state, v) {
    const was = t.av || "";
    t.av = state;
    if (state === "working") {
      t.limit = t.error = t.stopText = "";
      t.note = null;
    }
    if (v && state === "resting" && (v.limit || v.error)) stop(t, v);
    if (was === state) return;
    if (state === "working") {
      t.busy = true;
      t.done = false;
      t.seen = false;
      t.workAt = performance.now();
      drawCards();
      changed(t);
      return;
    }
    if (was === "working") {
      t.busy = false;
      t.burst = 0;
      if (state === "resting") finish(t);
      else if (v && v.soft)
        setTimeout(() => {
          if (!t.asking && !t.av) {
            finish(t);
            drawCards();
          }
        }, 0);
      drawCards();
      changed(t);
    } else {
      if (state && t.busy) t.busy = false;
      if (was === "waiting" && state === "resting") finish(t);
      drawCards();
      changed(t);
    }
  }
  function finish(t) {
    if (t.limit || t.error) return;
    const long = performance.now() - (t.workAt || 0) > LONG_WORK_MS;
    if (!looking(t)) {
      t.done = true;
      agentFinished(t);
    }
    if (long && performance.now() > START_QUIET_MS) {
      if (!document.hasFocus()) J({ t: "flash" });
      notify("done", t, lastLine(t));
    }
  }
  window.agentFinished = t => {
    t.doneAt = Date.now();
    t.seen = false;
    changed(t);
  };
  window.agentEnded = t => {
    t.seen = looking(t);
    changed(t);
  };
  window.agentSeen = t => {
    if (!t.asking) {
      t.seen = true;
      changed(t);
    }
  };
  // the title changes often (a spinner): only a change of its meaning does anything
  window.agentTitle = function (t, raw) {
    t.rawTitle = cleanText(raw, 256);
    if (t.replay || t._replaying) return;
    const d = def(t),
      T = d && d.title;
    if (!T) return;
    const m =
      T.waiting && T.waiting.test(t.rawTitle)
        ? "waiting"
        : T.working && T.working.test(t.rawTitle)
          ? "working"
          : T.resting && T.resting.test(t.rawTitle)
            ? "resting"
            : "";
    if (m === t._tm && m === t.av) return;
    t._tm = m;
    if (t.ps && t.ps.size) return; // status reports say it better
    if (m === "working") set(t, "working");
    else soon(t);
  };
  // the star comes with a question AND with a finished turn: let the screen settle, then look
  function soon(t) {
    clearTimeout(t._soon);
    t._soon = setTimeout(() => {
      if (tabs.includes(t) && !t.ended) checkAttention(t);
    }, SETTLE_MS);
  }
  // The answer to a status report query is typed into the session, so it is given only when a known agent (from the process
  // list, asked now) runs there and nothing asks a question; once per 5 s; never for replayed output. Claude Code is left out:
  // its query always comes too late to use the answer.
  async function reply(t) {
    if (t.machine) return;
    const now = performance.now();
    if (t._replaying || t.ended || now - (t._rep || -1e9) < REPLY_EVERY_MS) return;
    t._rep = now;
    if (!(await listNow())) return;
    const d = DEFS().find(x => x.process.includes(t.agentExe));
    if (!d || d.id === "claude" || t.asking || t._replaying || t.ended || !tabs.includes(t)) return;
    checkAttention(t);
    if (t.asking) return;
    post("I" + t.id + "\n" + S.replyKeys());
  }
  // a tab on another machine gets no hooks: what it prints is not a report of a program on this PC, and nothing is ever typed back
  function hook(t) {
    if (!t || !t.term || t._ny || t.machine) return;
    t._ny = true;
    t.ps = new Map();
    const P = t.term.parser;
    P.registerOscHandler(7501, d => {
      const r = S.parse(d);
      if (!r) return true;
      if (r.query) {
        reply(t);
        return true;
      }
      S.apply(t.ps, r);
      if (t._replaying) return true;
      const s = S.sum(t.ps);
      if (s && s.state === "working") set(t, "working");
      else soon(t);
      return true;
    });
    // at the shell prompt again
    const back = () => {
      promptBack(t);
      if (t.ps.size) S.atPrompt(t.ps);
      t._tm = "";
      t.note = null;
      if (!t.av) return;
      const was = t.av;
      t.av = "";
      if (was === "working") {
        t.busy = false;
        if (!t._replaying) finish(t);
        drawCards();
      }
      soon(t);
    };
    P.registerOscHandler(133, d => {
      if (d[0] === "A") back();
      return false;
    });
    P.registerOscHandler(9, d => {
      if (d.startsWith("9;")) {
        back();
        return false;
      }
      note(t, 9, d);
      return false;
    });
    P.registerOscHandler(777, d => {
      note(t, 777, d);
      return true;
    });
  }
  function note(t, code, d) {
    if (t._replaying) return;
    const n = S.notice(code, d);
    if (!n || def(t)) return;
    t.note = { at: performance.now(), waiting: n.waiting, text: n.text };
    if (n.waiting) soon(t);
    else if (!looking(t)) {
      t.done = true;
      agentFinished(t);
      drawCards();
    }
  }
  const nt0 = window.newTab;
  window.newTab = function () {
    const t = nt0.apply(this, arguments);
    hook(t);
    return t;
  };
  tabs.forEach(hook);

  /* ---------- counter ---------- */
  const extra = new Map();
  let ver = 0,
    panel = null,
    loading = null,
    due = 0,
    last = "";
  const list = () =>
    S.entries(
      tabs,
      [...extra.values()].filter(e => !e.session || byId[e.session]),
    );
  const btn = document.createElement("button");
  btn.id = "bNeeds";
  btn.type = "button";
  btn.style.cssText =
    "display:flex;align-items:center;gap:6px;height:24px;padding:0 8px;border-radius:6px;font-size:12px;color:var(--muted);white-space:nowrap;border:1px solid transparent";
  const lab = document.createElement("span"),
    num = document.createElement("b");
  lab.textContent = "Needs you";
  num.style.cssText =
    'min-width:16px;height:16px;border-radius:8px;padding:0 4px;font:600 11px/16px "JetBrains Mono",monospace;text-align:center';
  btn.append(lab, num);
  {
    const bell = $("#bBell");
    if (bell) bell.parentNode.insertBefore(btn, bell);
  }
  function draw() {
    due = 0;
    const L = list(),
      c = S.count(L),
      sig = c.need + "|" + c.done;
    if (sig !== last) {
      last = sig;
      const on = c.need > 0;
      num.textContent = on || !c.done ? (c.need > 99 ? "99+" : c.need) : c.done > 99 ? "99+" : c.done;
      lab.textContent = on || !c.done ? "Needs you" : "Finished";
      num.style.background = on ? "var(--bad,#ff5a4d)" : "transparent";
      num.style.color = on ? "#140504" : "inherit";
      btn.style.color = on ? "var(--fg)" : "var(--muted)";
      btn.style.borderColor = on ? "var(--line2)" : "transparent";
      const tip =
        (c.need ? c.need + (c.need > 1 ? " sessions need you" : " session needs you") : "Nothing needs you") +
        (c.done ? ", " + c.done + " finished" : "");
      btn.title = tip + " (" + keyName(CFG.keys.needsYou || "ctrl+shift+y") + ")";
      btn.setAttribute("aria-label", btn.title);
    }
    if (panel) panel.update(L);
  }
  function changed() {
    if (!due) due = setTimeout(draw, 60);
  }
  const dropExtra = id => {
    for (const [k, e] of extra) if (e.session === id) extra.delete(k);
  };
  window.agentChanged = t => {
    if (t.asking) t.seen = false;
    else {
      // the question is gone: so is what others said about it
      t.askNote = "";
      dropExtra(t.id);
    }
    changed();
  };
  const ct0 = window.closeTab;
  window.closeTab = function (t) {
    const r = ct0.apply(this, arguments);
    if (t && !byId[t.id]) dropExtra(t.id);
    changed();
    return r;
  };
  btn.onclick = e => {
    e.stopPropagation();
    NeedsYou.toggle();
  };
  // For other parts of the page (the watcher): show an entry in the same list. Page code only, no message or pipe leads here.
  //   NeedsYou.put({key, session, title, where, text, command, since, buttons:[{label, main, fn}]})   NeedsYou.drop(key)
  // `open` (a session number) only gives the entry an "Open session" button. `session` (a session number) replaces that
  // session's own question entry while the entry exists. A button's fn runs only for a real click on it. text and command are
  // shown as plain text.
  window.NeedsYou = {
    list,
    put(e) {
      if (!e || !e.key) return;
      const k = "x:" + String(e.key);
      extra.set(k, {
        key: k,
        id: e.session || e.open || 0,
        note: e.note || "",
        session: e.session || 0,
        type: "ask",
        outside: true,
        ver: ++ver,
        since: e.since || Date.now(),
        title: e.title || "",
        where: e.where || "",
        text: e.text || "",
        command: e.command || "",
        buttons: (e.buttons || []).slice(0, 4),
      });
      changed();
    },
    drop(key) {
      if (extra.delete("x:" + String(key))) changed();
    },
    dismiss(t) {
      t.seen = true;
      t.done = false;
      drawCards();
      changed();
    },
    changed,
    panelClosed() {
      panel = null;
    },
    toggle() {
      if (panel) {
        panel.close();
        return;
      }
      if (!loading)
        loading = loadScript("needsyou-panel.js").catch(e => {
          loading = null;
          toast("The list could not be loaded: " + e, "err");
        });
      loading.then(() => {
        if (window.NeedsYouPanel && !panel) {
          panel = NeedsYouPanel.open(btn);
          panel.update(list());
        }
      });
    },
  };
  draw();
})();
