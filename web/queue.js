/* The page part of the task queue and of "continue after the reset". The rules are in queue-model.js.
   - looks once a second at the sessions the user turned something on for (nothing runs while all is off)
   - queueWrite: the last check, in the same step as each write. A write needs the ticket this file made for exactly this text
   - only real clicks and keys (isTrusted) add tasks or turn something on. No window action, command-line or agent path does
   - everything shown is textContent; typed text is never logged */
(function () {
  "use strict";
  const M = window.QueueModel,
    el = (t, c, x) => {
      const e = document.createElement(t);
      if (c) e.className = c;
      if (x != null) e.textContent = x;
      return e;
    };
  // by session id
  const Q = new Map(), // its queue
    SAVED = new Map(), // its saved list, not opened yet
    WHO = new Map(), // {agent, at, got}: which agent runs there
    LAST = new Map(); // the last look at its screen
  const TYPING_MS = 5000; // a key of the user this recently: nothing is sent
  const QUIET_MS = 1500; // a session that printed this recently is still busy
  const TICKET_MS = 30000;
  const WHO_EVERY_MS = 10000;
  const USAGE_EVERY_MS = 30000;
  let ready = false,
    timerOn = false,
    TK = null, // the ticket of the one write that is allowed right now
    dlg = null,
    lastKey = -1e9;
  document.addEventListener(
    "keydown",
    e => {
      if (e.isTrusted) lastKey = performance.now();
    },
    true,
  );
  const zone = (() => {
    try {
      return Intl.DateTimeFormat().resolvedOptions().timeZone;
    } catch (e) {
      return "";
    }
  })();
  const of = t => {
    let s = Q.get(t.id);
    if (!s) {
      s = M.load(SAVED.get(t.id));
      SAVED.delete(t.id);
      Q.set(t.id, s);
    }
    return s;
  };
  const has = t => Q.has(t.id) || SAVED.has(t.id);

  /* ---------- saved on disk ---------- */
  function save() {
    if (!ready) return;
    const o = {};
    for (const [id, d] of SAVED) o[id] = d;
    for (const [id, s] of Q) if (byId[id] && !M.empty(s)) o[id] = M.save(s);
    J({ t: "queueSave", data: JSON.stringify(o) });
  }
  function loaded(text) {
    let o = null;
    try {
      o = text ? JSON.parse(text) : {};
    } catch (e) {
      o = {};
    }
    const go = () => {
      if (!tabsReady) {
        setTimeout(go, 300);
        return;
      }
      let n = 0;
      for (const k of Object.keys(o || {})) {
        const id = +k;
        // opened before this answer came: the entry is still empty and takes what was saved, so the dialog shows it
        if (byId[id] && !byId[id].machine && (!Q.has(id) || M.empty(Q.get(id)))) {
          let s = Q.get(id);
          if (s) Object.assign(s, M.load(o[k]));
          else {
            SAVED.set(id, o[k]);
            s = of(byId[id]);
          }
          if (M.waiting(s).length || (s.cont.why && s.cont.why !== "sent")) n++;
        }
      }
      ready = true;
      save();
      timer();
      draw();
      if (n)
        toast(
          "Task queue: " +
            n +
            " session" +
            (n > 1 ? "s are" : " is") +
            " paused after the restart. Resume in Task queue.",
        );
    };
    go();
  }
  function stopAll(why) {
    for (const s of Q.values()) {
      if (s.on) M.pause(s, why);
      if (s.cont.on) {
        s.cont.on = false;
        s.cont.why = why;
      }
      for (const t of s.tasks) if (t.st === "sending") t.st = "unsure";
    }
    TK = null;
    save();
    draw();
  }

  /* ---------- reading a session's screen ---------- */
  function screen(t) {
    const b = t.term.buffer.active,
      R = [],
      n = t.term.cols;
    let c;
    for (let y = 0; y < t.term.rows; y++) {
      const l = b.getLine(b.baseY + y);
      if (!l) {
        R.push({ s: "", e: "" });
        continue;
      }
      let s = "",
        e = "";
      for (let x = 0; x < n; x++) {
        c = l.getCell(x, c);
        if (!c) break;
        if (!c.getWidth()) continue;
        const ch = c.getChars() || " ";
        s += ch;
        let dim = !!c.isDim();
        if (!dim && c.isInverse() && x + 1 < n) {
          const d = l.getCell(x + 1);
          dim = !!(d && d.isDim());
        } // the drawn cursor on the first letter of a hint
        e += dim ? " " : ch;
      }
      R.push({ s: s.trimEnd(), e: e.trimEnd() });
    }
    return { rows: R, cur: b.cursorY, cols: n };
  }
  window.screenCells = screen; // also read by the phone code (ui-agent.js)
  const readable = t => !!(t.term && !t.hq && !t.replay && !(t._pend > 0) && !t.attnErr);
  const answered = w => !!(w && w.got && w.answered >= (w.asked || 0));
  function look(t) {
    const w = WHO.get(t.id),
      agent = w ? w.agent : "";
    const o = {
      ended: !!t.ended,
      known: false,
      typing: performance.now() - lastKey < TYPING_MS,
      quiet: performance.now() - (t.lastOut || 0),
      usage: t.usage && t.usage.exact ? t.usage : null,
      agent,
      // only the answer to the newest question names the run, or says that no agent is there
      ses: agent && answered(w) && w.ses ? w.ses + "/" + agent : "",
      gone: !agent && answered(w),
      zone,
      st: "unclear",
      limit: null,
      text: "",
      para: "",
      sig: "",
    };
    if (o.ended || !agent || !readable(t)) return o;
    const scr = screen(t),
      L = scr.rows.map(r => r.s),
      r = M.read(scr, agent, !!t.asking || fenceSelector(L) || L.some(x => FENCE_RE.test(x)));
    // its words sound like a question to the user
    if (r.box && t.asking && (r.st === "ready" || r.st === "error")) {
      r.st = "question";
      r.para = r.para || cleanText(t.attnSig || "?", 300);
    }
    return Object.assign(o, r, { known: true });
  }

  // For the other scripts that type on their own (claude-name.js, preview-ask.js, git-ask.js): the session counts as known only
  // with a fresh answer about its agent. Without one it is asked again and they wait; with none in time they type nothing.
  // What this file types itself is checked by the program right before each write (app/Queue.cs).
  const ASK_AGAIN_MS = 1000;
  function lookToType(t) {
    const o = look(t),
      w = WHO.get(t.id),
      now = performance.now();
    if (M.freshWho(w, now)) return o;
    if (!w || !(now - w.asked < ASK_AGAIN_MS)) J({ t: "queueWho", id: t.id });
    return Object.assign(o, { known: false, box: false, st: "unclear" });
  }
  // every question about the agent, whoever asks it, makes the answer that was there too old
  // each question gets a number, and only the answer with the newest one is taken
  let asks = 0;
  const request0 = MPath.request;
  MPath.request = function (o) {
    if (o && o.t === "queueWho") {
      o.seq = ++asks;
      WHO.set(o.id, Object.assign({ agent: "", at: 0 }, WHO.get(o.id), { asked: performance.now(), seq: o.seq }));
    }
    return request0.apply(this, arguments);
  };
  window.SessionLook = { look: lookToType, holds: M.holdsTask };

  /* ---------- once a second, only while something is on ---------- */
  function timer() {
    const on = !!dlg || tabs.some(t => Q.has(t.id) && M.active(Q.get(t.id)));
    if (on !== timerOn) {
      timerOn = on;
      J({ t: "queueTimer", on });
    }
  }
  function tick() {
    const now = Date.now();
    if (TK && now > TK.until) settle(null);
    for (const t of tabs.slice()) {
      const s = Q.get(t.id);
      if (!s || !(M.active(s) || (dlg && dlg.t === t))) continue;
      if (TK && TK.id === t.id) continue;
      const w = WHO.get(t.id);
      if (!w || now - w.at > WHO_EVERY_MS) {
        WHO.set(t.id, Object.assign({ agent: "" }, w, { at: now }));
        J({ t: "queueWho", id: t.id });
      }
      if (!w || !w.got) continue;
      const o = look(t);
      LAST.set(t.id, o);
      if ((s.cont.on || s.lim) && t.kind === "claude" && now - (t._qUsage || 0) > USAGE_EVERY_MS) {
        t._qUsage = now;
        J({ t: "usage", id: t.id, cwd: t.cwd, ttl: t.title || "" });
      }
      const was = JSON.stringify(M.save(s)) + s.why + s.cont.why,
        r = M.step(s, o, now);
      if (r.act && !TK) begin(t, s, r.act, o);
      if (r.note) tell(t, r.note);
      else if (TOLD.has(t.id) && s.on && !s.hold) untell(t.id);
      if (was !== JSON.stringify(M.save(s)) + s.why + s.cont.why) save();
    }
    timer();
    draw();
  }
  // a queue that waits for the user is an entry in "Needs you". A question on the screen has its own entry already. The entry
  // goes when the queue moves again, its window is opened or the session is closed
  const TOLD = new Set(),
    untell = id => {
      if (TOLD.delete(id) && window.NeedsYou) NeedsYou.drop("queue:" + id);
    };
  function tell(t, n) {
    notify(n.kind, t, n.text);
    if (n.kind !== "ask" || !window.NeedsYou || t.asking || (dlg && dlg.t === t)) return;
    TOLD.add(t.id);
    NeedsYou.put({
      key: "queue:" + t.id,
      open: t.id,
      title: tabTitle(t),
      where: "Task queue",
      text: n.text,
      buttons: [
        {
          label: "Open task queue",
          main: true,
          fn: () => {
            NeedsYou.toggle();
            activate(t);
            open(t);
          },
        },
        { label: "Mark as read", fn: () => untell(t.id) },
      ],
    });
  }

  /* ---------- sending: one ticket at a time ---------- */
  function begin(t, s, act, o) {
    const text = M.sending(s, act, o.sig);
    if (!text) return;
    const r = new Uint8Array(16);
    crypto.getRandomValues(r);
    TK = {
      token: [...r].map(x => x.toString(16).padStart(2, "0")).join(""),
      id: t.id,
      act,
      text,
      stage: 0,
      until: Date.now() + TICKET_MS,
    };
    save(); // on disk before anything is typed: after a crash it is "maybe sent", never sent again
    // for a continue after the limit the program also checks that this is still the same run of the session
    const run = act.kind === "continue" ? String(s.cont.ses || "").split("/")[0] : "";
    J({ t: "queueSend", id: t.id, token: TK.token, text, agent: o.agent, run });
  }
  function settle(why) {
    const k = TK;
    TK = null;
    if (!k) return;
    const s = Q.get(k.id),
      t = byId[k.id];
    if (!s) return;
    const n = M.sent(
      s,
      k.act,
      k.stage === 2 ? "ok" : k.stage === 1 ? "typed" : "not",
      Date.now(),
      why ? cleanText(why.replace(/^(?:refused: |the text was typed but Enter was not sent: )+/, ""), 120) : "",
    );
    if (n && t) tell(t, n);
    else if (k.act.kind === "continue" && k.stage === 2 && t) {
      const words = "Sent after the usage limit, at " + clockOf(s.cont.sent.at) + ": " + short(s.cont.sent.text);
      toast(tabTitle(t) + ": " + words);
      // the desktop notification is seen by anyone at the screen and kept by the system: no text of the user in it
      notify("done", t, "Sent your continue text after the usage limit.");
    }
    save();
    draw();
  }
  // called by ui-agent.js for a write that carries a ticket. Synchronous: nothing can change between the check and the write
  window.queueWrite = function (op, t, a, h) {
    const no = w => h.F("refused", (op === "enter" ? "the text was typed but Enter was not sent: " : "refused: ") + w);
    if (t.machine) return no("that session runs on another machine");
    const k = TK,
      s = Q.get(t.id);
    if (!k || typeof a.queue !== "string" || a.queue !== k.token || k.id !== t.id || Date.now() > k.until || !s)
      return no("no valid ticket");
    const cont = k.act.kind === "continue",
      task = cont ? null : s.tasks.find(x => x.id === k.act.id);
    if (cont ? !s.cont.on : !(s.on && task && task.st === "sending" && task.text === k.text))
      return no("it was paused or changed");
    const o = look(t);
    if (cont && (s.cont.held || (s.cont.ses && o.ses !== s.cont.ses)))
      return no("another run or agent is in this session");
    // the user's "unsent text" mark stays on after a menu was answered with one key. The box itself says it: seen empty = nothing unsent
    if (
      op === "type" &&
      o.known &&
      o.box &&
      !o.text &&
      !o.typing &&
      M.AGENTS[o.agent].checked &&
      !(performance.now() - t._dirtyAt < TYPING_MS)
    )
      t._ownerDirty = false;
    const w = h.writable(t, a, false);
    if (w) return no(w);
    if (!(t.term.modes && t.term.modes.bracketedPasteMode)) return no("the agent is not ready for text");
    if (op === "type") {
      if (k.stage !== 0 || a.text !== k.text) return no("no valid ticket");
      if (!o.known || !o.box || o.text) return no("the input is not empty");
      if (
        cont
          ? !(o.st === "limit" && o.limit && !o.limit.builtin)
          : !(o.st === "ready" || ((o.st === "question" || o.st === "error") && s.okAsk === o.para))
      )
        return no("the session is not waiting for a task");
      if (o.quiet < QUIET_MS) return no("the session is still printing");
      k.stage = 1;
      h.agentWrite(t, () => t.term.paste(k.text));
      return { ok: true, data: { session: t.id, needEnter: true } };
    }
    if (op === "enter") {
      if (k.stage !== 1) return no("no valid ticket");
      if (!o.known || !o.box) return no("the session shows something else now");
      if (!o.text) return no("the text is not drawn yet");
      if (!M.holdsTask(o.text, k.text)) return no("the input holds other text");
      if (o.st !== "text" && !(cont && o.st === "limit")) return no("the session is not waiting for a task");
      k.stage = 2;
      h.agentWrite(t, () => t.term.input("\r", true));
      return { ok: true, data: { session: t.id, enter: true } };
    }
    return no("no such step");
  };

  /* ---------- words ---------- */
  const clockOf = ms => {
    const d = new Date(ms),
      x = d.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" });
    return d.toDateString() === new Date().toDateString()
      ? x
      : d.toLocaleDateString(undefined, { weekday: "short", day: "numeric", month: "short" }) + ", " + x;
  };
  const short = x => "“" + (x.length > 80 ? x.slice(0, 80) + "…" : x) + "”";
  const WHY = {
    you: "Paused.",
    restart: "Paused after the restart. Read the tasks below: nothing is sent until you resume.",
    reconnect: "Paused because the session was reconnected.",
    ended: "The session has ended.",
    unclear: "Paused: Chilli could not tell what the session is doing.",
    limit: "Paused: usage limit reached.",
    error: "Paused: the session shows an error.",
    unsure: "Paused: a text was typed but maybe not sent. Look at the session first.",
    refused: "Paused: the task could not be typed.",
    disk: "Paused: the list could not be saved on disk.",
    empty: "All tasks were sent.",
  };
  function stateText(s, o) {
    const n = M.waiting(s).length;
    if (!s.on) return WHY[s.why] || (n ? "Not started." : "");
    if (o && o.st === "limit") return "Waiting for the usage limit.";
    if (s.hold === "asking") return "Waiting: the session asks something. Answer it there.";
    if (s.hold === "question") return "Waiting: the session ended with a question.";
    if (s.phase === "running") return "A task is running." + (n ? " " + n + " more to send." : "");
    if (o && o.text) return "Waiting: there is unsent text in the session.";
    return "On. The next task goes out when the session is idle.";
  }
  function limitText(s) {
    const L = s.lim;
    if (!L) return "No usage limit on the screen.";
    const now = Date.now();
    if (L.at === null) return "Limit reached. Reset time: unknown.";
    return L.at <= now
      ? "Limit reached. The reset time is over."
      : "Limit reached. Resets in " + M.left(L.at - now) + " (" + clockOf(L.at) + ").";
  }
  const CWHY = {
    sent: "The continue text was sent once. Tick it again for the next limit.",
    other: "Off: another run or agent is in this session now.",
    gone: "Off: the agent no longer runs in this session.",
    unknown: "Reset time unknown, so Chilli will not continue by itself.",
    cancelled: "Off: the agent's own waiting was stopped.",
    restart: "Off after the restart. Turn it on again if you still want it.",
    reconnect: "Off because the session was reconnected.",
    ended: "Off: the session has ended.",
    unsure: "Off: the text was typed but maybe not sent. Look at the session.",
  };
  const TST = {
    waiting: "waiting",
    sending: "sending…",
    sent: "sent",
    done: "sent, agent went idle",
    unsure: "maybe sent",
  };

  /* ---------- a switch that came from the saved file waits for one click ---------- */
  const HIDDEN = new Set(); // notices the user closed; their switch stays paused
  let box = null,
    boxSig = "";
  function goOn(s) {
    M.release(s);
    timer();
    draw();
  }
  function notice() {
    const held = tabs.filter(t => {
      const s = Q.get(t.id);
      return s && s.cont.on && s.cont.held && s.cont.confirmed && !HIDDEN.has(t.id);
    });
    const sig = JSON.stringify(held.map(t => [t.id, tabTitle(t), Q.get(t.id).cont.text]));
    if (sig === boxSig) return;
    boxSig = sig;
    if (box) box.remove();
    box = null;
    if (!held.length) return;
    box = el("div");
    box.id = "qhold";
    box.setAttribute("role", "region");
    box.setAttribute("aria-label", "Continue after the usage limit is paused");
    const button = (words, cls, fn) => {
      const x = el("button", cls, words);
      x.onclick = e => {
        if (e.isTrusted) fn();
      };
      return x;
    };
    box.append(
      el("b", "", "Continue after the usage limit is paused since the restart"),
      el("p", "", "Nothing is typed until you say so."),
    );
    for (const t of held) {
      const s = Q.get(t.id),
        row = el("div", "qr");
      row.append(
        el("b", "", tabTitle(t)),
        el("p", "", M.ends(s.cont.text)),
        button("Go on", "pill go", () => goOn(s)),
        button("Turn off", "pill", () => {
          M.setCont(s, false);
          save();
          timer();
          draw();
        }),
      );
      box.append(row);
    }
    box.append(
      button("Close", "pill", () => {
        held.forEach(t => HIDDEN.add(t.id));
        draw();
      }),
    );
    document.body.append(box);
  }

  /* ---------- chip in the status bar (only when used) ---------- */
  const css = el("style");
  css.textContent = `#cQue.none{display:none}#cQue.hot{color:var(--bad,#ff5a4d)}
#qov{position:fixed;inset:0;z-index:60;display:grid;place-items:center;background:color-mix(in srgb,var(--bg) 55%,transparent)}
#qov .qb{width:min(560px,94vw);max-height:min(760px,92vh);display:flex;flex-direction:column;background:var(--panel);color:var(--fg);border:1px solid var(--line2);border-radius:10px;box-shadow:0 18px 50px rgba(0,0,0,.45);font:13px/1.5 Inter,sans-serif}
#qov .qh{display:flex;align-items:center;gap:8px;padding:12px 12px 8px 16px}#qov .qh h4{margin:0;font:600 15px Inter,sans-serif;flex:none}#qov .qh span{flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;color:var(--muted);font-size:12px}
#qov .ib{width:28px;height:28px;flex:none;display:grid;place-items:center;border-radius:6px;color:var(--muted)}#qov .ib:hover{background:var(--hover);color:var(--fg)}#qov .ib svg{width:16px;height:16px}#qov .ib[disabled]{opacity:.35;pointer-events:none}
#qov .qs{overflow:auto;padding:4px 16px 12px;min-height:0}#qov .qst{display:flex;align-items:center;gap:8px;padding:0 16px 8px;min-height:28px}#qov .qst span{flex:1;min-width:0}#qov .qst .pill{flex:none}
#qov textarea{width:100%;box-sizing:border-box;min-height:60px;max-height:30vh;resize:vertical;padding:8px;background:var(--bg);color:var(--fg);border:1px solid var(--line2);border-radius:6px;font:12.5px/1.5 "JetBrains Mono",monospace}
#qov textarea:focus-visible,#qov button:focus-visible,#qov input:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
#qov .rw{display:flex;gap:8px;align-items:center;justify-content:flex-end;margin:8px 0}#qov .rw .er{flex:1;color:var(--bad,#ff5a4d);font-size:12px}
#qov ol{list-style:none;margin:8px 0 0;padding:0}#qov li{display:flex;gap:8px;align-items:flex-start;padding:8px 0;border-top:1px solid var(--line)}#qov li .n{width:20px;flex:none;color:var(--muted);font:12px/1.6 "JetBrains Mono",monospace;text-align:right}
#qov li .tx{flex:1;min-width:0}#qov li .tt{white-space:pre-wrap;overflow-wrap:anywhere;max-height:4.5em;overflow:hidden}#qov li.full .tt{max-height:none}#qov li small{color:var(--muted);font-size:11px}#qov li.past .tt{color:var(--muted)}#qov li .bs{display:flex;flex:none}
#qov .sec{border-top:1px solid var(--line2);margin-top:12px;padding-top:12px}#qov h5{margin:0 0 4px;font:600 13px Inter,sans-serif}#qov p{margin:0 0 8px;color:var(--muted);font-size:12px}#qov label.sw{display:flex;gap:8px;align-items:center;margin:8px 0;cursor:pointer}#qov label.sw input{width:16px;height:16px;accent-color:var(--accent)}
#qov .none{display:none}
#qhold{position:fixed;right:8px;bottom:40px;z-index:55;width:min(420px,calc(100vw - 16px));max-height:60vh;overflow:auto;box-sizing:border-box;padding:12px;background:var(--panel);color:var(--fg);border:1px solid var(--line2);border-radius:10px;box-shadow:0 12px 36px rgba(0,0,0,.4);font:13px/1.5 Inter,sans-serif}
#qhold p{margin:2px 0 6px;color:var(--muted);font-size:12px;overflow-wrap:anywhere}#qhold .qr{border-top:1px solid var(--line);padding:8px 0}#qhold .qr .pill{margin-right:8px}#qhold button:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
@media (max-width:600px){#qov li:not(.past){flex-wrap:wrap}#qov li:not(.past) .bs{width:100%;justify-content:flex-end}}`;
  document.head.appendChild(css);
  const chip = el("button", "chip none");
  chip.id = "cQue";
  chip.title = "Task queue";
  {
    const l = $("#cLim");
    if (l) l.after(chip);
    else {
      const s = $("#status");
      if (s) s.append(chip);
    }
  }
  chip.onclick = () => {
    const has = x => x && Q.has(x.id) && !M.empty(Q.get(x.id)),
      news = x => has(x) && !!(Q.get(x.id).cont.sent || {}).unseen;
    const t = news(active) ? active : tabs.find(news) || (has(active) ? active : tabs.find(has) || active);
    if (t) open(t);
  };
  function draw() {
    let n = 0,
      on = 0,
      stop = 0,
      wait = null,
      armed = 0,
      held = 0,
      sentAt = 0;
    for (const t of tabs) {
      const s = Q.get(t.id);
      if (!s) continue;
      const w = M.waiting(s).length;
      n += w;
      if (s.on) on++;
      if ((!s.on && w) || (s.hold && s.on)) stop++;
      if (s.cont.on && !s.cont.held && s.lim && s.lim.at > Date.now() && (wait === null || s.lim.at < wait))
        wait = s.lim.at;
      if (s.cont.on) armed++;
      if (s.cont.on && s.cont.held) held++;
      if (s.cont.sent && s.cont.sent.unseen) sentAt = Math.max(sentAt, s.cont.sent.at);
    }
    const show = n > 0 || on > 0 || armed > 0 || sentAt > 0;
    chip.classList.toggle("none", !show);
    if (show) {
      const tx = [
        n || on ? "Queue " + n + (stop ? " waits" : "") : "",
        wait !== null ? "continues in " + M.left(wait - Date.now()) : held ? "" : armed ? "continue on" : "",
        held ? "continue paused" : "",
        sentAt ? "continued " + clockOf(sentAt) : "",
      ]
        .filter(Boolean)
        .join(" · ");
      if (chip.textContent !== tx) chip.textContent = tx;
      chip.classList.toggle("hot", stop > 0);
      chip.title = "Task queue: " + n + " to send" + (stop ? ", paused or waiting for you" : "");
    }
    notice();
    if (dlg) dlg.draw();
  }

  /* ---------- the window "Task queue" ---------- */
  const DRAFT = new Map();
  function open(t) {
    if (dlg) dlg.close();
    if (!t || !byId[t.id]) return;
    if (t.machine) return toast(osT("The task queue works for sessions on this PC"));
    untell(t.id);
    const s = of(t),
      back = document.activeElement;
    if (s.cont.sent && s.cont.sent.unseen) {
      s.cont.sent.unseen = false;
      save();
    }
    const w = el("div");
    w.id = "qov";
    const b = el("div", "qb");
    b.setAttribute("role", "dialog");
    b.setAttribute("aria-modal", "true");
    b.setAttribute("aria-label", "Task queue");
    w.append(b);
    const ib = (icon, title, fn) => {
      const x = el("button", "ib"); // svg() only has Chilli's own fixed icons
      x.innerHTML = svg(icon);
      x.title = title;
      x.setAttribute("aria-label", title);
      x.onclick = e => {
        if (e.isTrusted) fn(e);
      };
      return x;
    };
    const h = el("div", "qh");
    h.append(
      el("h4", "", "Task queue"),
      el("span", "", tabTitle(t)),
      ib("close", "Close (Esc)", () => close()),
    );
    const sc = el("div", "qs"),
      st = el("div", "qst"),
      stx = el("span"),
      go = el("button", "pill", "Start"),
      any = el("button", "pill none", "Send next anyway");
    any.title = "The question stays unanswered. The next task is sent as it is.";
    st.append(stx, any, go);
    const ta = el("textarea");
    ta.placeholder = "Write a task. It is sent when the session is idle.";
    ta.setAttribute("aria-label", "New task");
    ta.value = DRAFT.get(t.id) || "";
    ta.oninput = () => {
      DRAFT.set(t.id, ta.value);
      er.textContent = "";
    };
    const rw = el("div", "rw"),
      er = el("span", "er"),
      cancel = el("button", "pill none", "Cancel"),
      addB = el("button", "pill go", "Add task");
    addB.title = osT("Ctrl+Enter");
    er.setAttribute("role", "status");
    rw.append(er, cancel, addB);
    const ol = el("ol"),
      note = el(
        "p",
        "",
        "Tasks go out one by one, each when the session is idle again. Idle does not mean the work is right: check the results. Questions are never answered for you.",
      );
    const sec = el("div", "sec"),
      lt = el("p"),
      lab = el("label", "sw"),
      cb = el("input"),
      ct = el("textarea"),
      hint = el("p"),
      cwhy = el("p"),
      crw = el("div", "rw"),
      cer = el("span", "er"),
      cs = el("button", "pill none", "Save text"),
      on = el("button", "pill go none", "Go on");
    cb.type = "checkbox";
    ct.setAttribute("aria-label", "Text that is sent after the reset");
    ct.value = s.cont.text;
    ct.style.minHeight = "36px";
    ct.rows = 1;
    lab.append(cb, el("span", "", "Continue this session after the reset"));
    crw.append(cer, on, cs);
    on.onclick = e => {
      if (e.isTrusted) goOn(s);
    };
    sec.append(el("h5", "", "Usage limit"), lt, lab, cwhy, ct, crw, hint);
    sc.append(ta, rw, note, ol, sec);
    b.append(h, st, sc);
    document.body.append(w);
    let editing = 0,
      sig = "";
    const err = m => {
      er.textContent = m || "";
    };
    function submit(e) {
      if (!e.isTrusted) return;
      const p = editing ? M.edit(s, editing, ta.value) : M.add(s, ta.value);
      if (p) {
        err(p);
        return;
      }
      // the first task of a new list starts it; a paused list stays paused
      if (!editing && !s.on && (!s.why || s.why === "empty") && M.waiting(s).length === 1) M.resume(s);
      editing = 0;
      ta.value = "";
      DRAFT.delete(t.id);
      err("");
      save();
      timer();
      draw();
      ta.focus();
    }
    addB.onclick = submit;
    ta.onkeydown = e => {
      if (e.key === "Enter" && Os.mod(e)) {
        e.preventDefault();
        submit(e);
      }
    };
    cancel.onclick = () => {
      editing = 0;
      ta.value = "";
      DRAFT.delete(t.id);
      err("");
      draw();
    };
    const okNow = () => {
      const o = LAST.get(t.id);
      if (o && (o.st === "question" || o.st === "error")) s.okAsk = o.para;
    };
    go.onclick = e => {
      if (!e.isTrusted) return;
      if (s.on) M.pause(s, "you");
      else {
        M.resume(s);
        const o = LAST.get(t.id);
        if (o && o.st === "error") s.okAsk = o.para;
      }
      save();
      timer();
      draw();
    };
    any.onclick = e => {
      if (!e.isTrusted) return;
      okNow();
      draw();
    };
    cb.onclick = e => {
      if (!e.isTrusted) {
        e.preventDefault();
        return;
      }
      if (cb.checked) {
        const p = M.textProblem(ct.value);
        if (p) {
          cer.textContent = p;
          cb.checked = false;
          return;
        }
        s.cont.text = ct.value.trim();
      }
      M.setCont(s, cb.checked, !!(s.lim && s.lim.ended));
      J({ t: "queueWho", id: t.id }); // the switch belongs to what runs there now
      save();
      timer();
      draw();
    };
    ct.oninput = () => {
      cer.textContent = "";
      cs.classList.toggle("none", ct.value === s.cont.text);
    };
    cs.onclick = e => {
      if (!e.isTrusted) return;
      const p = M.textProblem(ct.value);
      if (p) {
        cer.textContent = p;
        return;
      }
      s.cont.text = ct.value.trim();
      ct.value = s.cont.text;
      cs.classList.add("none");
      save();
    };
    function draw() {
      if (!byId[t.id]) {
        close();
        return;
      }
      const o = LAST.get(t.id),
        n = M.waiting(s).length,
        A = M.AGENTS[(WHO.get(t.id) || {}).agent];
      const seen = WHO.get(t.id);
      stx.textContent = (seen && seen.got && !A ? "No agent runs in this session right now. " : "") + stateText(s, o);
      st.style.display = stx.textContent || s.on || n ? "" : "none";
      go.classList.toggle("none", !s.on && !n);
      go.textContent = s.on ? "Pause" : s.why ? "Resume" : "Start";
      any.classList.toggle("none", !(s.on && s.hold === "question"));
      addB.textContent = editing ? "Save task" : "Add task";
      cancel.classList.toggle("none", !editing);
      lt.textContent =
        limitText(s) + (s.lim && s.lim.builtin ? " The agent continues by itself, so Chilli sends nothing." : "");
      hint.textContent = A
        ? A.hint
        : "Works with Claude Code. Codex and OpenCode are prepared but not checked with the real programs yet.";
      cb.checked = s.cont.on;
      const last = s.cont.sent;
      on.classList.toggle("none", !(s.cont.on && s.cont.held));
      cwhy.textContent =
        s.cont.held && s.cont.on
          ? "Paused since the restart. Read the text below, then press Go on."
          : s.cont.on && !s.cont.why
            ? "Sent once, shortly after the reset, and only if the session still stands at the limit with an empty input."
            : s.cont.why === "sent" && last
              ? "Sent once at " + clockOf(last.at) + ": " + short(last.text) + ". Tick it again for the next limit."
              : CWHY[s.cont.why] || "";
      cwhy.classList.toggle("none", !cwhy.textContent);
      const ns = editing + (s.restored ? "r" : "") + JSON.stringify(s.tasks);
      if (ns === sig) return;
      sig = ns;
      const f = document.activeElement,
        fk = f && f.dataset && f.dataset.k;
      ol.textContent = "";
      let i = 0;
      for (const x of M.waiting(s).concat(s.tasks.filter(t => t.st !== "waiting"))) {
        const full = s.restored && x.st === "waiting",
          li = el("li", full ? "full" : x.st === "waiting" ? "" : "past"),
          tx = el("div", "tx"),
          tt = el("div", "tt", x.text.length > 400 && !full ? x.text.slice(0, 400) + "…" : x.text),
          bs = el("div", "bs");
        tt.title = x.text.length > 150 && !full ? x.text.slice(0, 600) : "";
        tx.append(tt, el("small", "", editing === x.id ? "editing above" : TST[x.st]));
        const B = (k, ic, ti, fn, off) => {
            const q = ib(ic, ti, fn);
            q.dataset.k = k + x.id;
            if (off) q.disabled = true;
            bs.append(q);
            return q;
          },
          wt = M.waiting(s),
          wi = wt.indexOf(x);
        if (wi >= 0) {
          const up = B(
            "u",
            "down",
            "Move up",
            () => {
              M.move(s, x.id, -1);
              save();
              draw();
            },
            wi === 0,
          );
          up.style.transform = "rotate(180deg)";
          B(
            "d",
            "down",
            "Move down",
            () => {
              M.move(s, x.id, 1);
              save();
              draw();
            },
            wi === wt.length - 1,
          );
          B("e", "edit", "Edit task", () => {
            editing = x.id;
            ta.value = x.text;
            err("");
            draw();
            ta.focus();
          });
        }
        if (x.st !== "sending")
          B("r", "trash", "Remove task", () => {
            if (editing === x.id) {
              editing = 0;
              ta.value = "";
            }
            M.remove(s, x.id);
            save();
            draw();
          });
        li.append(el("span", "n", x.st === "waiting" ? String(++i) : ""), tx, bs);
        ol.append(li);
      }
      if (fk) {
        const g = ol.querySelector('[data-k="' + fk + '"]');
        if (g) g.focus();
      }
    }
    function close() {
      document.removeEventListener("keydown", key, true);
      w.remove();
      dlg = null;
      timer();
      if (back && back.isConnected && back !== document.body) back.focus();
      else if (active && active.term) termFocus();
    }
    const key = e => {
      if (!w.isConnected) return;
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        close();
      } else if (e.key === "Tab") {
        const f = [...b.querySelectorAll("button,textarea,input")].filter(x => !x.disabled && x.offsetParent);
        const a = document.activeElement,
          i = f.indexOf(a);
        if (i < 0 || (e.shiftKey ? i === 0 : i === f.length - 1)) {
          e.preventDefault();
          f[e.shiftKey ? f.length - 1 : 0].focus();
        }
      }
    };
    document.addEventListener("keydown", key, true);
    w.onmousedown = e => {
      if (e.target === w) close();
    };
    dlg = { t, draw, close };
    if (!WHO.has(t.id) || !WHO.get(t.id).got) {
      WHO.set(t.id, { agent: "", at: Date.now() });
      J({ t: "queueWho", id: t.id });
    }
    timer();
    draw();
    ta.focus();
  }
  window.queueOpen = open;
  window.queueLeft = list => {
    const n = list.reduce((a, t) => a + (Q.has(t.id) ? M.waiting(Q.get(t.id)).length : 0), 0);
    return n
      ? " " +
          n +
          " task" +
          (n > 1 ? "s" : "") +
          " in the queue " +
          (n > 1 ? "were" : "was") +
          " not sent and will be removed."
      : "";
  };

  /* ---------- wiring ---------- */
  if (!P.trash) P.trash = '<path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13"/>';
  if (!P.down) P.down = '<path d="M12 5v14M6 13l6 6 6-6"/>';
  const route0 = window.route;
  window.route = function (o) {
    switch (o.t) {
      case "queueTick":
        tick();
        return;
      case "queueData":
        loaded(typeof o.data === "string" ? o.data : "");
        return;
      case "queueWho": {
        const id = +o.id;
        if (byId[id] && WHO.has(id) && o.seq === WHO.get(id).seq) {
          WHO.set(id, {
            agent:
              typeof o.agent === "string" && Object.prototype.hasOwnProperty.call(M.AGENTS, o.agent) ? o.agent : "",
            ses: typeof o.ses === "string" ? o.ses : "",
            at: Date.now(),
            got: true,
            seq: o.seq,
            asked: WHO.get(id).asked,
            answered: performance.now(),
          });
          if (dlg) dlg.draw();
        }
        return;
      }
      case "queueSent":
        if (TK && o.token === TK.token) settle(o.ok ? "" : o.why);
        return;
      case "queueSaveFailed":
        for (const s of Q.values()) {
          if (s.on) M.pause(s, "disk");
          s.cont.on = false;
        }
        timer();
        draw();
        toast("The task queue could not be saved on disk, so it is paused. Remove some tasks, then resume.", "err");
        return;
    }
    return route0.apply(this, arguments);
  };
  const hb0 = window.onHostBack;
  window.onHostBack = function () {
    stopAll("reconnect");
    return hb0.apply(this, arguments);
  };
  const ct0 = window.closeTab;
  window.closeTab = function (t) {
    const r = ct0.apply(this, arguments);
    if (t && !tabs.includes(t)) {
      untell(t.id);
      const had = has(t);
      if (TK && TK.id === t.id) TK = null;
      for (const m of [Q, SAVED, WHO, LAST, DRAFT]) m.delete(t.id);
      if (had) save();
      timer();
      draw();
    }
    return r;
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    if (active && !active.machine)
      L.push({
        label: "Task queue",
        hint: "send tasks one by one, continue after the usage limit",
        fn: () => open(active),
      });
    return L;
  };
  J({ t: "queueLoad" });
})();
