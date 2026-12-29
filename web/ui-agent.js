/* Window control for agents, the part that is always loaded. Protocol: docs/UI-AGENT-API.txt.
   - fence facts: every session's asking state goes to the window (J uiAsk) the moment it changes. The detection is the
     one that drives the asking dots (checkAttention), plus the same prompt pattern checked after output once the terminal
     has drawn it, for every session (a shell tab can run claude).
   - the switch "Let an agent control the window" (on unless the user switched it off or config.json says false: Settings >
     System, the palette, the chip). It is never reachable through run() / --action strings. While on, a chip shows in the status bar.
   - requests from the window (uiAgent) run in uiagent-model.js (loaded on first use) against the page's own functions. */
(function () {
  "use strict";
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  let ON = false,
    SHOT = false,
    TYPE = false,
    ANSWER = false,
    READ = false, // + the manager switches (each only while ON)
    SYSTEM = false;

  /* ---------- fence facts ---------- */
  const sent = new Map(); // id -> last pushed signature
  // the fence pattern (app.js FENCE_RE, wider than the dots' ATTN_RE) over the screen + last 24 lines of both buffers,
  // wrapped rows joined (app.js screenLines). null = the screen could not be read (reported unknown).
  function fenceAsk(t) {
    try {
      const L = screenLines(t, true);
      return L.some(x => FENCE_RE.test(x)) || fenceSelector(L) || fenceSecret(t);
    } catch (e) {
      return null;
    }
  }
  // The scan that follows output is kept in t.fenceAsk: true, false, or null = not known (output came since). It is only what
  // the window is told and what a list of sessions shows. Whatever types, answers or allows calls fenceAsk itself, on the
  // screen of that moment.
  const SCAN_MS = 100;
  function scanScreen(t) {
    t._scanAt = performance.now();
    t.fenceAsk = fenceAsk(t);
    if (t.fenceAsk !== null) t._wasAsking = t.fenceAsk;
    return t.fenceAsk;
  }
  function scanAndTell(t) {
    clearTimeout(t._scanT);
    t._scanT = 0;
    if (!tabs.includes(t) || t.replay || !t.term) return;
    scanScreen(t);
    if (t.fenceAsk === false) t._answered = null; // a dialog that went away may be answered again
    askGone(t);
    push(t, true);
  }
  // Output is on the screen: scan it at once, or within SCAN_MS when the last scan was just now. While somebody was shown a
  // question or has answered one, every piece is scanned: it could vanish and come back between two scans.
  function outputDrawn(t) {
    if (!tabs.includes(t)) return;
    if (t._phoneAsk || t._answered || !(performance.now() - t._scanAt < SCAN_MS)) return scanAndTell(t);
    t.fenceAsk = null;
    if (!t._scanT) t._scanT = setTimeout(scanAndTell, SCAN_MS, t);
  }
  // one session's fence facts from its last scan s (true / false / null). Fail closed: anything unproven is not known;
  // an ended tab and a session an agent created that the user has not touched yet count as asking.
  function facts(t, s) {
    const shortBusy = !!(t.term && t.term.rows < 8 && (t._pend > 0 || performance.now() - (t.lastOut || 0) < 1000));
    const held = !!t.hq; // output queued while the user scrolls (app.js hold) is not on the screen yet
    const known =
      !held &&
      !t.replay &&
      !!t.term &&
      !(t._pend > 0) &&
      s !== null &&
      s !== undefined &&
      !t.attnErr &&
      !shortBusy &&
      !t.ended;
    let asking = !!(t.asking || s === true || (s === null && t._wasAsking)), // a question stays one until a scan says it is gone
      reason = asking ? "a prompt is on screen" : "";
    if (held) {
      asking = true;
      reason = "output is paused while the owner scrolls";
    } // a stale screen never says "not asking"
    if (t.ended) {
      asking = true;
      reason = "the session has ended";
    }
    if (t.agentCreated) {
      asking = true;
      reason = "new session not yet seen by the owner";
    }
    return { kind: t.kind === "claude" ? "claude" : "shell", known, asking, reason };
  }
  // every appearance of a question is its own. The number goes up when the question a phone was shown leaves the screen
  // (looked at after every piece of output), is answered, or the user types into it: an old "Yes" never fits a later question
  // with the same words. _phoneAsk = {raw,D}: the question a phone was shown last (nothing is looked at without one)
  function nextAsk(t) {
    t._askNo = (t._askNo || 0) + 1;
    t._phoneAsk = null;
  }
  function askGone(t) {
    const a = t._phoneAsk;
    if (!a) return;
    let r = null;
    try {
      r = question(a.D, t);
    } catch (e) {}
    if (!r || r.kind !== "tool" || r.hash !== a.raw) nextAsk(t);
  }
  function push(t, force) {
    if (!t || !t.id) return;
    if (t.replay && t._phoneAsk) nextAsk(t);
    const f = facts(t, t.fenceAsk);
    const sig = f.kind + "|" + f.asking + "|" + f.known;
    const now = Date.now();
    if (sent.get(t.id) === sig && !(force && now - (t._uaAt || 0) >= 1000)) return;
    sent.set(t.id, sig);
    t._uaAt = now;
    J({ t: "uiAsk", id: t.id, kind: f.kind, asking: f.asking, known: f.known });
  }
  function gone(id) {
    if (!sent.has(id)) return;
    sent.delete(id);
    J({ t: "uiAsk", id, gone: true });
  }
  window.uiAgentPush = push;
  const ca0 = window.checkAttention;
  window.checkAttention = function (t) {
    const r = ca0.apply(this, arguments);
    if (t && !t.replay) scanScreen(t);
    push(t);
    return r;
  };
  const sa0 = window.scanAttention;
  window.scanAttention = function (t, data) {
    const r = sa0.apply(this, arguments);
    // told again at least once a second while the session prints: the window treats older facts as unknown
    if (t && !t.replay && t.term) t.term.write("", () => outputDrawn(t));
    return r;
  };
  // during an agent split the window is told the new id before newTab sends the session's "new" message, so the session is
  // fenced from its first byte even when the split's answer comes too late for the pipe
  let agentSplit = false;
  const nt0 = window.newTab;
  window.newTab = function (kind, opts) {
    if (agentSplit && !(opts && opts.id)) J({ t: "uiAgentNew", id: nextId });
    const t = nt0.apply(this, arguments);
    push(t);
    return t;
  };
  const ct0 = window.closeTab;
  window.closeTab = function (t) {
    const r = ct0.apply(this, arguments);
    if (t && !tabs.includes(t)) {
      clearTimeout(t._scanT);
      gone(t.id);
    }
    return r;
  };
  const sk0 = window.setKind;
  window.setKind = function (t) {
    const r = sk0.apply(this, arguments);
    push(t);
    return r;
  };
  J({ t: "uiAskReset" }); // the window drops what an earlier page load reported; every live tab is pushed again
  tabs.forEach(push);

  /* ---------- switch, chip, settings, palette ---------- */
  const css = el("style");
  css.textContent = `#cUiA{background:color-mix(in srgb,var(--accent2) 30%,var(--bar));color:var(--fg);font-weight:600}#cUiA.none{display:none}#cUiA i{display:inline-block;width:7px;height:7px;border-radius:50%;background:#ff6a3d;margin-right:6px;box-shadow:0 0 6px #ff6a3d}
#menu .uon::after{content:"";width:7px;height:7px;border-radius:50%;background:var(--accent);margin-left:auto}#cUiA .s{display:none}#status.f4 #cUiA{padding:0 5px}#status.f4 #cUiA i{display:none}@media (max-width:700px){#cUiA .l{display:none}#cUiA .s{display:inline}}`;
  document.head.appendChild(css);
  const chip = el("button", "chip none");
  chip.id = "cUiA";
  const chipL = el("span", "l"),
    chipS = el("span", "s");
  chip.append(el("i"), chipL, chipS);
  chip.setAttribute("aria-haspopup", "menu");
  chip.onclick = e => {
    e.stopPropagation();
    chipMenu();
  };
  // first in the status bar (right after the logo), so it never scrolls out of a narrow window
  const logo = $("#spark");
  if (logo && logo.parentNode) logo.after(chip);
  else {
    const st = $("#status");
    if (st) st.prepend(chip);
  }
  // the chip lists every capability that is on ("An agent can control, type, answer and read")
  const caps = () =>
    ["control"].concat(SHOT ? ["see"] : [], TYPE ? ["type"] : [], ANSWER ? ["answer"] : [], READ ? ["read"] : []);
  const label = () => {
    const c = caps();
    if (c.length === 1) return "An agent can control this window";
    if (c.length === 2 && SHOT) return "An agent can control and see this window";
    return "An agent can " + c.slice(0, -1).join(", ") + " and " + c[c.length - 1];
  };
  function draw() {
    chip.classList.toggle("none", !ON);
    chipL.textContent = "Agent access";
    chipS.textContent = "Agent";
    chip.title =
      label() +
      " (layout" +
      (SHOT ? ", screenshots that show terminal text and files" : "") +
      (TYPE ? ", typing into sessions" : "") +
      (ANSWER ? ", answering permission questions" : "") +
      (READ ? ", reading session text" : "") +
      (SYSTEM ? ", system usage" : "") +
      "). Click to change it or turn it off.";
    chip.setAttribute("aria-label", label() + ". Click to change it or turn it off.");
    const tb = $("#title");
    if (tb) {
      if (ON) tb.title = label();
      else if (/^An agent can control/.test(tb.title || "")) tb.removeAttribute("title");
    }
    if (window.settingsRefresh) settingsRefresh();
  }
  // the chip opens a menu: one line per switch, then everything off. ON still goes through the consent dialog, OFF works at once
  function chipMenu() {
    const m = $("#menu"),
      had = m.classList.contains("on") && !!m.querySelector(".uaoff");
    if (had) {
      m.classList.remove("on");
      return;
    }
    m.textContent = "";
    const add = (l, fn, cls, icon) => {
      const d = el("div", cls || "", l);
      if (icon) d.dataset.icon = icon;
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.appendChild(d);
    };
    const sw = (l, on, fn, icon) => add(l + (on ? ": on" : ": off"), fn, on ? "uon" : "", icon);
    sw("See the window", SHOT, () => setShot(!SHOT), "eye");
    sw("Type into sessions", TYPE, () => setCap("type", !TYPE), "pencil");
    sw("Answer permission questions", ANSWER, () => setCap("answer", !ANSWER), "chat");
    sw("Read sessions", READ, () => setCap("read", !READ), "term");
    sw("See system usage", SYSTEM, () => setCap("system", !SYSTEM), "gauge");
    m.appendChild(el("div", "msep"));
    add("Turn all agent access off", () => setSwitch(false), "danger uaoff", "x");
    add("Agent settings", () => openSettings("system"), "", "gear");
    const r = chip.getBoundingClientRect();
    m.style.top = "";
    m.style.left = Math.max(4, Math.min(r.left, innerWidth - 270)) + "px";
    m.style.bottom = innerHeight - r.top + 4 + "px";
    m.classList.add("on");
  }
  // turning a switch ON needs a one-time ticket the window issues when the consent dialog opens (used by its Allow only)
  let ticket = null;
  function withTicket(which, go) {
    ticket = { which, go };
    J({ t: "uiAgentNonce", which });
  }
  function setSwitch(on) {
    if (!on) {
      J({ t: "uiAgentSet", on: false });
      return;
    }
    withTicket("control", n =>
      choose(
        "Let an agent control the window?",
        "Programs running as you (an agent such as Claude Code, through chilli-cli) can then see the window layout (sessions, groups, splits, panels, viewer tabs; never terminal text) and split, focus, move, rename, group and close panes, and open files in the viewer. They can also change settings and use the buttons and menus. They cannot type into a session, answer a prompt or read terminal text unless you ALSO turn on those separate switches in Settings > System. A label shows while this is on and every call is logged without names or content. It stays on until you turn it off or close Chilli.",
        [
          ["Cancel", null],
          ["Allow", "go", () => J({ t: "uiAgentSet", on: true, nonce: n })],
        ],
        true,
      ),
    );
  }
  function setShot(on) {
    if (!on) {
      J({ t: "uiAgentSetShot", on: false });
      return;
    }
    withTicket("shot", n =>
      choose(
        "Let an agent see the window?",
        'An agent can see everything visible in the window, including terminal text and files: a screenshot shows your sessions, the file viewer and any secret on screen. Only while "Let an agent control the window" is also on. Every screenshot is logged and its file is deleted after 10 minutes.',
        [
          ["Cancel", null],
          ["Allow screenshots", "go", () => J({ t: "uiAgentSetShot", on: true, nonce: n })],
        ],
        true,
      ),
    );
  }
  // the three manager switches; each turns ON only through its own consent dialog (one-time ticket from the window)
  const CAPS = {
    type: [
      "Let an agent type into sessions?",
      "Programs running as you (an agent such as Claude Code, through chilli-cli) can then TYPE text and keys (Enter, Tab, arrows, Esc, Ctrl+C) into your sessions, just like you at the keyboard. In a shell that can run any command. Chilli refuses while a session is asking a question, while it is busy, while you are typing, and a session can never type into itself. Limits: 10 a minute, 60 an hour. Every call is logged without the text.",
      "Allow typing",
    ],
    answer: [
      "Let an agent answer permission questions?",
      'An agent can approve actions for you without you seeing them. When a Claude session asks "Do you want to proceed?" for a tool (a command, a file edit, a web fetch), an agent in another session may pick the plain "Yes" (never "don\'t ask again") or "No". Never for passwords, logins, folder trust or other questions. A session can never approve itself. You get a pop-up for every answer. Limit: 20 an hour. Needs "Let an agent type into sessions" too.',
      "Allow answers",
    ],
    read: [
      "Let an agent read what is in sessions?",
      "An agent can read the text on screen and the recent history of your sessions. Terminal text can contain secrets (keys, tokens, passwords you typed or printed); Chilli hides common ones but cannot catch everything. Limit: 120 reads an hour. Every read is logged without the text.",
      "Allow reading",
    ],
    system: [
      "Let an agent see system usage?",
      "An agent can read how busy this computer is: processor, memory, disks, battery, and how much each session uses. No names, titles or folders.",
      "Allow",
    ],
  };
  function setCap(cap, on) {
    if (!on) {
      J({ t: "uiAgentSetCap", cap, on: false });
      return;
    }
    const c = CAPS[cap];
    withTicket(cap, n =>
      choose(
        c[0],
        c[1],
        [
          ["Cancel", null],
          [c[2], "go", () => J({ t: "uiAgentSetCap", cap, on: true, nonce: n })],
        ],
        true,
      ),
    );
  }
  window.uiAgentState = () => ({ on: ON, shot: SHOT, type: TYPE, answer: ANSWER, read: READ, system: SYSTEM });
  window.uiAgentTicket = withTicket; // the watcher dialog's consent ticket (web\watcher-ui.js)
  function row(title, id, text, on, fn) {
    const r = el("div", "sr"),
      tx = el("div", "stx");
    tx.append(el("b", "", title), el("small", "", text));
    const sw = el("button", "tg" + (on ? " on" : ""));
    sw.id = id;
    sw.setAttribute("role", "switch");
    sw.setAttribute("aria-checked", String(on));
    sw.setAttribute("aria-label", title);
    sw.append(el("i"));
    sw.onclick = fn;
    r.append(tx, sw);
    return r;
  }
  const sys0 = settingsPages.system;
  settingsPages.system = function () {
    const w = sys0 ? sys0() : el("div");
    w.append(el("h3", "", "Agents"));
    w.append(
      row(
        "Let an agent control the window",
        "uiaToggle",
        "An agent can see the layout, split, move, rename, open files and start sessions. Typing, answering and reading have their own switches below. They can also change settings and use the buttons and menus. Off stays off, and turns off everything below.",
        ON,
        () => setSwitch(!ON),
      ),
    );
    w.append(
      row(
        "Let an agent see the window (screenshots)",
        "uiaShot",
        "An agent can see everything visible in the window, including terminal text and files. Needs the first switch.",
        SHOT,
        () => setShot(!SHOT),
      ),
    );
    // manager mode (one Claude session drives others)
    w.append(
      row(
        "Let an agent type into sessions",
        "uiaType",
        "An agent can type text and keys into your sessions (never into its own, never while a session asks a question or you are typing). In a shell that can run commands. Needs the first switch.",
        TYPE,
        () => setCap("type", !TYPE),
      ),
    );
    w.append(
      row(
        "Let an agent answer permission questions",
        "uiaAnswer",
        'An agent can approve actions for you without you seeing them: the plain "Yes" or "No" of a Claude tool question in ANOTHER session (never "don\'t ask again", passwords, logins or folder trust). You get a pop-up for each. Needs typing too.',
        ANSWER,
        () => setCap("answer", !ANSWER),
      ),
    );
    w.append(
      row(
        "Let an agent read what is in sessions",
        "uiaRead",
        "An agent can read the screen and recent history of your sessions. Terminal text can contain secrets; common ones are hidden but not all. Needs the first switch.",
        READ,
        () => setCap("read", !READ),
      ),
    );
    w.append(
      row(
        "Let an agent see system usage",
        "uiaSystem",
        "An agent can read processor, memory, disk and battery numbers, and what each session uses (chilli-cli system). No names or folders. Needs the first switch.",
        SYSTEM,
        () => setCap("system", !SYSTEM),
      ),
    );
    w.append(
      el(
        "p",
        "note",
        "Every call is logged: time, call, session numbers and result, never names, paths or content (logs" +
          Os.native("/") +
          'ui-agent-audit.log). To start with a switch on, see Help > "Let an agent control the window".',
      ),
    );
    return w;
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({
      label: "Let an agent control the window: on",
      hint: ON ? "is on" : "asks first",
      fn: () => setSwitch(true),
    });
    L.push({ label: "Let an agent control the window: off", hint: ON ? "" : "is off", fn: () => setSwitch(false) });
    return L;
  };

  /* ---------- requests from the window ---------- */
  let M = null;
  const model = () => (M ? Promise.resolve(M) : loadScript("uiagent-model.js").then(() => (M = window.UiAgentModel)));
  const route0 = window.route;
  window.route = function (o) {
    // the window's count of output frames sent for a session, right after that data: parsed once the terminal reaches it
    // while output is held (scrolling) the count waits on the queue: app.js flushHold applies it once that text is parsed
    if (o && o.t === "uiSeq") {
      const t = byId[o.id];
      if (t && t.term) {
        const q = o.seq;
        if (t.hq) {
          if (!(q < (t.hq.seq || 0))) t.hq.seq = q;
          return;
        }
        t.term.write("", () => {
          if (!(q < (t._seqParsed || 0))) t._seqParsed = q;
        });
      }
      return;
    }
    if (o && o.t === "uiAgentMade") {
      const s = new Set(o.ids || []);
      for (const t of tabs) {
        const m = s.has(t.id);
        if (!!t.agentCreated !== m) {
          t.agentCreated = m;
          push(t);
        }
      }
      return;
    }
    if (o && o.t === "uiAgentNonce") {
      if (ticket && ticket.which === o.which && typeof o.nonce === "string") {
        const g = ticket.go;
        ticket = null;
        g(o.nonce);
      }
      return;
    }
    if (o && o.t === "uiAgentSwitch") {
      ON = !!o.on;
      SHOT = !!o.shot;
      TYPE = !!o.type;
      ANSWER = !!o.answer;
      READ = !!o.read;
      SYSTEM = !!o.system;
      draw();
      return;
    } // + type / answer / read
    if (o && o.t === "uiAgent") {
      answer(o);
      return;
    }
    return route0.apply(this, arguments);
  };
  function reply(rid, r) {
    J(Object.assign({ t: "uiAgentRes", rid }, r));
  }
  // fence: fresh on every call, synchronously, without loading anything: the screen is scanned now; known=false while the
  // session replays, has output written but not yet parsed, or its screen cannot be read
  function fence(a) {
    const ids = Array.isArray(a.sessions) ? a.sessions : tabs.filter(t => !t.machine).map(t => t.id);
    return {
      ok: true,
      data: {
        sessions: ids.map(id => {
          const t = Object.prototype.hasOwnProperty.call(byId, id) ? byId[id] : null;
          if (!t || t.machine || !tabs.includes(t)) return { id, kind: null, known: false, asking: false };
          const s = !t.replay && t.term ? scanScreen(t) : null;
          push(t);
          // busy: the page's own "working" state (output still flowing); left out when the screen is not known
          const f = facts(t, s),
            o = { id, kind: f.kind, known: f.known, asking: f.asking, reason: f.reason, seq: t._seqParsed || 0 };
          if (f.known) o.busy = !!(t.busy || t._pend > 0 || (t.lastOut && performance.now() - t.lastOut < 1500));
          return o;
        }),
      },
    };
  }
  window.uiAgentFence = fence;
  // a session created through the agent API stays "asking" for the fence until the user touches it with a real mouse or
  // key event (not the focus op): clicking its pane, its tab in the list, or typing while it is focused
  // Only a real mouse press counts (an agent op can move keyboard focus, so a key press proves nothing). The window keeps
  // the authoritative list (uiAgentMade) and clears an id only on this message.
  function ownerTouch(e) {
    if (!e.isTrusted || e.type !== "mousedown") return;
    const tg = e.target;
    let t = null;
    const card = tg && tg.closest && tg.closest("#cards .card[data-id],#panes .pf[data-id]");
    if (card) t = byId[+card.dataset.id];
    if (!t) t = tabs.find(x => x.el && x.el.contains(tg)) || null;
    if (t && t.agentCreated) {
      t.agentCreated = false;
      J({ t: "uiOwnerTouch", id: t.id });
      push(t);
    }
  }
  document.addEventListener("mousedown", ownerTouch, true);
  let lastOwnerKey = -1e9;
  document.addEventListener(
    "keydown",
    e => {
      if (e.isTrusted) lastOwnerKey = performance.now();
    },
    true,
  );
  // the user's own unsent text: a trusted printable key in the focused session marks it, Enter / Esc / Ctrl+C clear it
  // a real user key / mouse press in a session tells the window (at most once a second per session): it clears
  // "which sessions typed into it", the edges the approve-back rule follows
  const acted = new Map();
  function ownerAct(t) {
    if (!t || !t.id) return;
    const n = Date.now();
    if (n - (acted.get(t.id) || 0) < 1000) return;
    acted.set(t.id, n);
    J({ t: "uiOwnerAct", id: t.id });
  }
  document.addEventListener(
    "mousedown",
    e => {
      if (!e.isTrusted) return;
      const tg = e.target,
        card = tg && tg.closest && tg.closest("#cards .card[data-id],#panes .pf[data-id]");
      const t = card ? byId[+card.dataset.id] : tabs.find(x => x.el && x.el.contains(tg));
      if (t) {
        t._agentFocused = false;
        ownerAct(t);
      }
    },
    true,
  );
  // a key counts as the user's deliberate action in a session only when it lands inside that session's
  // terminal, is not a modifier alone or a Ctrl / Alt / Meta chord (Chilli shortcuts), and the session did not get focus
  // from an agent `focus` op since the user last pressed the mouse in it
  function ownerKey(e, t) {
    const k = e.key;
    return !!(
      t &&
      t.el &&
      e.target &&
      t.el.contains(e.target) &&
      !t._agentFocused &&
      !e.ctrlKey &&
      !e.altKey &&
      !e.metaKey &&
      k &&
      !["Shift", "Control", "Alt", "Meta", "CapsLock", "OS", "AltGraph"].includes(k)
    );
  }
  window.uiOwnerKey = ownerKey;
  // "the user has unsent text" from the terminal's own input path (keys, paste, drag-drop, IME,
  // AltGr), not only from keydown. Data an agent op writes is marked while it is written (term.input / term.paste fire
  // onData synchronously). Only Enter (data ending in CR) or Ctrl+C clears it; Esc does not (a shell keeps its line).
  // The terminal's automatic replies (focus in/out, cursor position, device attributes, mouse, OSC) are not typing.
  // automatic replies: focus in/out, cursor position, device attributes (CSI and DCS forms), mode reports (DECRPM),
  // mouse reports, OSC colour replies
  const AUTO =
    /^(?:\x1b\[[IO]|\x1b\[\d+;\d+R|\x1b\[[?>=]?[\d;]*c|\x1b\[\??[\d;]+\$y|\x1b\[<[\d;]+[Mm]|\x1b\[M[\s\S]{3}|\x1b\][\s\S]*?(?:\x07|\x1b\\)|\x1bP[\s\S]*?\x1b\\)+$/;
  // only data that really submits clears it: Ctrl+C, or a CR not preceded by ESC (Alt+Enter / Shift+Enter
  // "\x1b\r" is a newline in Claude) and not "\\\r" (backslash + Enter = newline in Claude) and not inside a bracketed
  // paste (pasted text with line breaks is not submitted); CSI-u Shift+Enter (\x1b[13;2u) is unsent text too
  function submits(d) {
    if (d === "\x03") return true;
    if (/\x1b\[200~/.test(d)) return false;
    return /(?:^|[^\x1b\\])\r$/.test(d);
  }
  // state across chunks: the user's last character (t._ownerTail; "?" = unknown after cursor / editing
  // keys). A lone CR after a backslash or after an unknown position does not count as a submit (fail closed); an unknown
  // position is forgotten after that CR, so the next Enter clears.
  function ownerData(t, d) {
    if (!t || t._agentWriting || typeof d !== "string" || !d || AUTO.test(d)) return;
    if (t._phoneAsk) nextAsk(t);
    let sub = submits(d);
    const plain = d.replace(/\x1b\[20[01]~/g, "");
    if (sub && d !== "\x03" && /^\r/.test(plain) && (t._ownerTail === "\\" || t._ownerTail === "?")) sub = false;
    t._ownerDirty = !sub;
    if (sub) t._lineUnknown = false;
    t._dirtyAt = performance.now();
    if (sub) t._ownerTail = "";
    else if (/^\r$/.test(plain) && t._ownerTail === "?") t._ownerTail = "";
    else if (/[\x1b\x7f\b]/.test(plain)) t._ownerTail = "?";
    else if (plain) t._ownerTail = plain[plain.length - 1];
  }
  window.uiOwnerData = ownerData;
  function hookData(t) {
    if (!t || !t.term || t._uaData) return;
    t._uaData = true;
    try {
      t.term.onData(d => ownerData(t, d));
    } catch (e) {}
  }
  tabs.forEach(hookData);
  const nt1 = window.newTab;
  window.newTab = function () {
    const t = nt1.apply(this, arguments);
    hookData(t);
    return t;
  };
  // the page's other user write paths that post to the session without onData (tests/test-user-writers.js
  // lists every post("I" ... ) and fails on a new one): send() (snippets, quick actions, status chips, slash buttons) and the
  // rich-input box (its text goes through term.paste = onData, its Enter through post)
  const send0 = window.send;
  window.send = function (text) {
    if (active) ownerData(active, String(text || ""));
    return send0.apply(this, arguments);
  };
  const rich0 = window.sendRich;
  if (rich0)
    window.sendRich = function () {
      const t = active,
        v = ($("#rt") || {}).value || "";
      const r = rich0.apply(this, arguments);
      if (t && v.trim()) setTimeout(() => ownerData(t, "\r"), 80);
      return r;
    };
  // every agent write goes through this: the data it produces is not the user's
  function agentWrite(t, fn) {
    t._agentWriting = true;
    try {
      fn();
    } finally {
      t._agentWriting = false;
    }
  }
  document.addEventListener(
    "keydown",
    e => {
      if (!e.isTrusted || !active) return;
      const k = e.key;
      if (ownerKey(e, active)) ownerAct(active);
      if (
        (k && k.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) ||
        (k === "Enter" && (e.shiftKey || e.altKey))
      ) {
        active._ownerDirty = true;
        active._dirtyAt = performance.now();
      }
    },
    true,
  ); /* Shift / Alt+Enter = a newline in Claude (posted directly, no onData) */ /* clearing happens only in ownerData (Enter / Ctrl+C data) */
  const DRIVE = ["type", "enter", "prompt", "answer", "read", "status", "new"];
  /* settings and actions (web/uiagent-control.js holds the two lists and every check) */
  const at = p => p.split(".").reduce((o, k) => (o == null ? undefined : o[k]), CFG);
  const openNow = () => {
    const L = [],
      on = s => {
        const e = $(s);
        return !!(e && e.classList.contains("on"));
      };
    if (on("#set")) {
      const n = $("#set .ni2.on");
      L.push("settings" + (n ? ": " + n.textContent : ""));
    }
    if (on("#pal")) L.push("palette");
    if (on("#find")) L.push("search");
    if (on("#menu")) L.push("menu");
    if ($("#lview")) L.push("look of the session list");
    if (window.HelpPanel && HelpPanel.isOpen()) L.push("help");
    if (on("#rich")) L.push("message box");
    if ($("#cfm") || document.querySelector(".b5dlg")) L.push("a question for the owner");
    return L;
  };
  const cctx = {
    cfg: at,
    pref: (p, v) => setPrefExt(p, v),
    saved: k => (store.get("prefs", {}) || {})[k],
    themes: () => themeList(),
    get style() {
      return StylePage.agent; // loaded before the settings are asked for
    },
    theme: () => themeId(CFG.theme),
    setTheme: v => {
      themeName = null;
      setPrefExt("theme", v);
      setPrefExt("accent", null);
    },
    accent: () => (store.get("prefs", {}) || {}).accent || "",
    tabPosition: p => setTabPosition(p),
    list: k => ListView.get(k),
    listOptions: k => ListView.OPT[k].map(o => o[0]),
    setList: (k, v) => (v == null ? setPrefExt(["list", k].join("."), null) : ListView.set(k, v)),
    width: k =>
      (k === "ew" ? panelSize.get(k) : store.get(k, 0)) ||
      (CFG.ui && CFG.ui[k === "sw" ? "sidebarWidth" : "explorerWidth"]) ||
      250,
    setWidth: (k, v) => {
      if (k === "ew") panelSize.set(k, v || 0);
      else store.set(k, v || 0);
      applyLayout();
    },
    top: () => !!window.__top,
    setTop: v => setTop(v),
    popups: () => !!toastOn(),
    setPopups: v => store.set("toast", v == null ? true : v),
    pages: () => settingsSections.map(s => s[0]).filter(k => k !== "remote"),
    pageName: k => (settingsSections.find(s => s[0] === k) || [k, k])[1],
    memWarn: () => store.get("memWarn", true),
    setMemWarn: v => store.set("memWarn", v),
    updates: k => ({
      get: () => at("updates." + k) !== false,
      set: v => setPrefExt(["updates", k].join("."), v),
    }),
    picture: () => (window.Wallpaper ? Wallpaper.settings() : {}),
    setPicture: (k, v) =>
      Wallpaper.set({ [k]: v == null ? { strength: Wallpaper.settings().scene ? 0.6 : 0.3, blur: 0 }[k] : v }),
    // Chilli's copy of the user's picture stays: only the user deletes it
    dropPicture: () => Wallpaper.choose(""),
    pictureBack: () =>
      window.Wallpaper && Wallpaper.hasBefore() ? Wallpaper.back() : { error: "there is no picture before this one" },
    settings: (p, row) => {
      if (p === "remote") return { error: "the phone link is the owner's" };
      if (p && !settingsSections.some(s => s[0] === p)) return { error: 'no Settings page "' + p + '"' };
      openSettings(p || settingsSections[0][0], row || undefined, true);
    },
    run: a => {
      run(a);
    },
    click: s => {
      const e = $(s);
      if (!e) return { error: "not there" };
      e.click();
    },
    listLook: () => {
      if (!$("#lview")) ListView.open();
    },
    tour: () =>
      withHelp().then(() => {
        if (!window.Tour) return { error: "the tour is not available" };
        Tour.start();
      }),
    pane: n =>
      P().then(p => {
        if (!active || !active.view) return { error: "the current session is not in a split" };
        p[n]();
      }),
    minimize: () => J({ t: "min" }),
    typing: () => performance.now() - lastOwnerKey < 2000,
    open: openNow,
    closeAll: () => {
      if ($("#lview")) ListView.open();
      closeOverlays();
    },
  };
  window.UiAgentControlCtx = cctx;
  async function control(op, a) {
    if ((op === "set" || op === "action") && !ON)
      return F("disabled", "disabled: the owner turned 'Let an agent control the window' off");
    if (!window.UiAgentControl) await loadScript("uiagent-control.js");
    await StyleBoot.load();
    if (op === "set" || op === "action") {
      const w = busy(),
        mine = /^Settings is|^the command palette/.test(w) && !$("#cfm") && !document.querySelector(".b5dlg"); // what an action opened may be changed or closed again; a question for the user never
      if (w && !(mine && (op === "set" || a.name === "close" || a.name === "settings"))) return F("window_busy", w);
    }
    const r = await UiAgentControl.exec(op, a, cctx);
    if (op === "set" && window.settingsRefresh) settingsRefresh();
    return r;
  }
  const CONTROL2 = ["settings", "actions", "set", "action"];
  function answer(o) {
    if (CONTROL2.includes(o.op)) {
      control(o.op, o.args || {}).then(
        r => reply(o.rid, r),
        e => reply(o.rid, { ok: false, error: "internal", message: String((e && e.message) || e).slice(0, 200) }),
      );
      return;
    }
    if (DRIVE.includes(o.op)) {
      drive(o.op, o.args || {}).then(
        r => reply(o.rid, r),
        e => reply(o.rid, { ok: false, error: "internal", message: String((e && e.message) || e).slice(0, 200) }),
      );
      return;
    } // type
    if (o.op === "check" && [...document.querySelectorAll(".pairbox")].some(x => x.getClientRects().length)) {
      reply(o.rid, {
        ok: false,
        error: "refused",
        message: "the code for connecting a phone is on screen: agents get no picture of it",
      });
      return;
    }
    if (o.op === "check" && window.Machines && Machines.visible()) {
      reply(o.rid, {
        ok: false,
        error: "refused",
        message: "something of another machine is on screen: agents get no picture of it",
      });
      return;
    }
    if (o.op === "fence") {
      let r;
      try {
        r = fence(o.args || {});
      } catch (e) {
        r = { ok: false, error: "internal", message: "fence failed" };
      }
      reply(o.rid, r);
      return;
    }
    if (o.op === "suggest-launcher" || o.op === "suggest-watcher") {
      (window.Suggest ? Promise.resolve() : loadScript("suggest.js"))
        .then(() => Suggest.show(o.op, o.args || {}, suggestCtx))
        .then(
          r => reply(o.rid, r),
          e => reply(o.rid, { ok: false, error: "internal", message: String((e && e.message) || e).slice(0, 200) }),
        );
      return;
    }
    if (o.op === "keys-ask") {
      (window.VaultCore ? Promise.resolve() : loadScript("vault-core.js"))
        .then(() => window.VaultAsk || loadScript("vault-ask.js"))
        .then(() => VaultAsk.show(o.args || {}, suggestCtx))
        .then(
          r => reply(o.rid, r),
          () => reply(o.rid, { ok: false, error: "internal", message: "the question could not be shown" }),
        );
      return;
    }
    model()
      .then(m => m.exec(o.op, o.args || {}, ctx))
      .then(
        r => reply(o.rid, r),
        e => reply(o.rid, { ok: false, error: "internal", message: String((e && e.message) || e).slice(0, 200) }),
      );
  }

  const suggestCtx = {
    enabled: () => ON,
    busy: () => busy(),
    // a real key in the last 2 s: a dialog now would take the keys meant for a session
    typing: () => performance.now() - lastOwnerKey < 2000,
  };
  // a dialog, prompt or inline editor the user is using: control ops wait (window_busy); fence never does
  function busy() {
    if (document.querySelector(".b5dlg")) return "a dialog is open";
    if ($("#cfm")) return "a confirmation dialog is open";
    if ($("#pal") && $("#pal").classList.contains("on")) return "the command palette or a prompt is open";
    const s = $("#set");
    if (s && s.classList.contains("on")) return "Settings is open";
    if (document.querySelector("#cards .tin,#cards .gin")) return "a rename box is open";
    return "";
  }
  const P = () => (window.withPanes ? withPanes() : Promise.reject(new Error("split panes are not available")));
  const viewNo = t => {
    if (!t || !t.view || !t.view.tree || !window.Panes) return null;
    const i = Panes.views()
      .filter(v => v.tree)
      .indexOf(t.view);
    return i < 0 ? null : i + 1;
  };
  const TL = () => window.TabList;
  const ctx = {
    tab: id =>
      Object.prototype.hasOwnProperty.call(byId, id) && tabs.includes(byId[id]) && !byId[id].machine ? byId[id] : null,
    tabs: () => tabs.filter(t => !t.machine), // machine tabs do not exist for agents
    busy,
    enabled: () => ON,
    activate: t => {
      t._agentFocused = true;
      activate(t);
    }, // keys after an agent focus are not the user's action until a mouse press
    // the focus op moves keyboard focus, so the user's next keys go there. Refused while the user is typing
    // (a real key in the last 2 s) and onto a session that is asking, not yet seen by the user, or not known (fail closed).
    focusable: t => {
      if (performance.now() - lastOwnerKey < 2000) return "you are typing in the window: focus waits until you pause";
      let s = null;
      try {
        s = !t.replay && t.term ? fenceAsk(t) : null;
      } catch (e) {
        s = null;
      }
      const f = facts(t, s);
      if (f.asking) return "that session is waiting on a prompt or has not been seen by you yet: focus it yourself";
      if (!f.known) return "the window cannot tell whether that session is waiting on a prompt";
      return "";
    },
    // the new session is marked agentCreated before anything else can write to it (newTab returns it synchronously)
    // keyboard focus goes back to the user's session afterwards (a split must not steal it)
    split: (t, side, kind, cwd) =>
      P().then(p => {
        if (!ON) return { error: "the switch was turned off" };
        const prev = active;
        activate(t);
        let nt;
        agentSplit = true;
        try {
          nt = p.split(side, kind, cwd);
        } finally {
          agentSplit = false;
        }
        if (nt && !nt.error && nt.id) {
          nt.agentCreated = true;
          push(nt);
        }
        if (prev && tabs.includes(prev) && active !== prev) activate(prev);
        return nt;
      }),
    move: (t, target, edge) =>
      P().then(p => {
        p.addTo(target, t, edge);
        return t.view && t.view === target.view ? undefined : { error: "not moved (a view holds at most 9 panes)" };
      }),
    moveIndex: (t, i) => {
      const others = tabs.filter(x => x !== t);
      TL().move(t, i >= others.length ? null : others[i], false);
    },
    setGroup: (t, g) => TL().setGroup(t, g),
    renameGroup: (o, n) => TL().renameGroup(o, n),
    groupNames: () => TL().groupNames(),
    wouldAskClose: t => !t.ended && !store.get("noConfirmClose", false),
    closeTab: t => askClose([t], () => closeTab(t)),
    rename: (t, name) => {
      name = cleanText(name, 120).trim();
      t.name = name;
      t.custom = !!name;
      J({ t: "meta", id: t.id, name: t.name });
      refreshTab(t);
    },
    // by: the session of the agent. When another one is on the screen, the file waits there and nothing here changes.
    openFile: (p, line, mode, dir, by) => {
      const t = by && byId[by];
      if (t && t !== active) {
        if (dir) t.exs = exFresh({ on: true, pin: { path: p, tab: t.id, cwd: t.cwd } });
        else {
          const old = (t.vs && t.vs.tabs) || [];
          t.vs = { ...t.vs, path: p, line, edit: mode === "editor", tabs: old.includes(p) ? old : [...old, p] };
        }
        return;
      }
      if (dir) {
        openFolder(p);
        return;
      }
      if (mode === "editor") editFile(p, line);
      else {
        V.edit.delete(p);
        openFile(p, line);
      }
    },
    panel: (name, on) => {
      if ((name === "explorer" || name === "viewer") && window.Machines && Machines.visible())
        return { error: "something of another machine is open there" }; // an agent never makes Chilli contact a machine
      if (name === "explorer") {
        if (!!showExp !== on) toggleExp();
        return;
      }
      if (name === "help") {
        const open = !!(window.HelpPanel && HelpPanel.isOpen());
        if (open === on) return;
        return on ? openHelp() : HelpPanel.close();
      }
      if (name === "activity") {
        const open = V.path === window.ACTP && $("#view").classList.contains("on");
        if (open !== on) toggleActivity();
        return;
      }
      if (name === "viewer") {
        const open = $("#view").classList.contains("on");
        if (open === on) return;
        if (on) {
          if (!V.tabs.length) return { error: "the viewer has no tabs: use open-file" };
          selectFile(V.tabs[V.tabs.length - 1]);
          return;
        }
        if (V.tabs.some(p => window.Edit && Edit.isDirty(p)))
          return { error: "the viewer has unsaved edits: the window would ask the owner" };
        closeView(true);
        return;
      }
    },
    viewOf: viewNo,
    snapshot: () => {
      const vs = window.Panes ? Panes.views().filter(v => v.tree) : [];
      const key = new Map(vs.map((v, i) => [v, i + 1]));
      const T = TL();
      return {
        activeId: active && !active.machine ? active.id : null,
        tabs: tabs
          .filter(t => !t.machine)
          .map(t => ({
            id: t.id,
            name: tabTitle(t),
            custom: !!t.custom,
            kind: t.kind,
            cwd: t.cwd,
            ended: !!t.ended,
            busy: !!t.busy,
            asking: !!(t.asking || (t.fenceAsk === null && t.term && !t.replay ? scanScreen(t) : t.fenceAsk)),
            group: T ? T.groupOf(t) : "",
            doing: window.ListView ? ListView.state(t)[1] : "",
            agent: t.agentExe || "",
            title: READ && t.title ? t.title : "",
            viewKey: t.view && t.view.tree ? key.get(t.view) : undefined,
          })),
        views: vs.map((v, i) => ({
          key: i + 1,
          tree: v.tree,
          zoom: !!v.zoom,
          focus: v.focus != null ? v.focus : active && active.view === v ? active.id : undefined,
        })),
        collapsed: T ? T.collapsed() : {},
        open: openNow(),
        list: window.ListView
          ? { arrange: ListView.get("arrange"), size: ListView.get("size"), line: ListView.get("line") }
          : null,
        window: {
          theme: (typeof themeName !== "undefined" && themeName) || CFG.theme,
          renderer: CFG.engine && CFG.engine.renderer,
          tabStripPosition: CFG.tabs && CFG.tabs.position,
        },
        panels: {
          explorer: {
            open: !!showExp,
            root: EX.root,
            projects: ((EX.git && gitRepos(EX.root)) || []).map(r => ({
              folder: r.dir,
              allowed: r.ok || r.why === "big" || r.why === "failed" || r.why === "late",
              branch: r.ok ? cleanText(r.branch, 200) : null,
              changes: r.ok ? r.count : null,
            })),
          },
          viewer: { open: $("#view").classList.contains("on"), path: V.path, tabs: V.tabs.slice() },
          activity: { open: V.path === window.ACTP && $("#view").classList.contains("on") },
          preview: { open: V.tabs.includes(window.PVP) },
          help: { open: !!(window.HelpPanel && HelpPanel.isOpen()) },
        },
      };
    },
  };
  window.UiAgentCtx = ctx;

  /* ---------- manager ops (docs/UI-AGENT-API.txt "MANAGER OPS") ----------
   Every check and the write happen in one synchronous step (no await between them). The window has already checked the
   switches, the caller (no self-typing / self-approval), the creator rule and the limits; the page re-checks the
   switches and everything about the screen. Typing goes through xterm's own input path (term.input / term.paste fire
   onData, exactly like the keyboard), so bracketed paste and the session host see what a key press would send. */
  let DL = null;
  const dlg = () =>
    DL
      ? Promise.resolve(DL)
      : (window.ActivityModel ? Promise.resolve() : loadScript("activity-model.js"))
          .then(() => loadScript("uiagent-dialog.js"))
          .then(() => (DL = window.UiAgentDialog));
  const F = (error, message) => ({ ok: false, error, message });
  // the visible screen of the shown buffer as logical lines (wrapped rows joined) + the cursor's line index
  function visible(t) {
    const b = t.term.buffer.active,
      rows = t.term.rows,
      top = b.baseY,
      out = [];
    let cur = -1,
      curRow = b.baseY + b.cursorY,
      s = null;
    let i = top;
    while (i > 0 && b.getLine(i) && b.getLine(i).isWrapped) i--;
    for (; i < top + rows && i < b.length; i++) {
      const l = b.getLine(i);
      if (!l) continue;
      const x = l.translateToString(true);
      if (l.isWrapped && s !== null) s += x;
      else {
        if (s !== null) out.push(s);
        s = x;
      }
      if (i === curRow) cur = out.length;
    }
    if (s !== null) out.push(s);
    return { lines: out, cur };
  }
  // the alternate screen has no scrollback: a clipped dialog could hide its real top, so nothing there counts as fully shown
  const altScreen = t => t.term.buffer.active.type !== "normal";
  // the scrollback above the visible screen, for the recogniser (a dialog may start there)
  function aboveScreen(t) {
    const b = t.term.buffer.active,
      out = [];
    let e = b.baseY;
    while (e > 0 && b.getLine(e) && b.getLine(e).isWrapped) e--;
    for (let i = 0; i < e; i++) {
      const l = b.getLine(i);
      if (l) out.push(l.translateToString(true));
    }
    return out;
  }
  // the last n logical lines of the shown buffer (history + screen)
  function lastLines(t, n) {
    const b = t.term.buffer.active,
      out = [];
    let end = b.length - 1;
    while (end > 0) {
      const l = b.getLine(end);
      if (l && l.translateToString(true).trim()) break;
      end--;
    } /* skip the empty rows below the last text */
    let s = "";
    for (let i = end; i >= 0 && out.length < n; i--) {
      const l = b.getLine(i);
      if (!l) continue;
      s = l.translateToString(true) + s;
      if (!l.isWrapped) {
        out.push(s);
        s = "";
      }
    }
    return out.reverse();
  }
  // the physical rows of the screen, and the question on it: Claude Code's real shape first, then the older shapes.
  // full = everything the question runs is on the screen (the real shape proves its own top, so the alternate screen is fine)
  const rowsOf = t => {
    const b = t.term.buffer.active,
      o = [];
    for (let i = b.baseY; i < b.baseY + t.term.rows && i < b.length; i++) {
      const l = b.getLine(i);
      o.push(l ? l.translateToString(true) : "");
    }
    return o;
  };
  function question(D, t) {
    let r = D.recognizeRows(rowsOf(t), t.term.cols);
    if (r.kind === "none") {
      const v = visible(t);
      r = D.recognize(v.lines, v.cur, t.term.cols, aboveScreen(t));
    }
    if (r.kind === "tool") {
      r.hash = D.hash(t.id + "|" + r.region.join("\n"));
      r.full = r.hidden === false && !D.promptText(r.region).redacted && (r.real === true || !altScreen(t));
    }
    return r;
  }
  // On the agent / watcher path a yes to the real Claude frame is the user's alone. The watcher
  // may read it; a yes needs the window's own check against Claude's record (a.realOk, app\WatchRecord.cs + D.watcherMayYes).
  const quietMs = t => performance.now() - (t.lastOut || 0);
  // the facts every write needs; "" = may write
  function writable(t, a, forAnswer) {
    if (t.ended) return "that session has ended";
    if (t.hq) return "output is paused while the owner scrolls: the window cannot read that session's screen right now"; // held output = a stale screen
    if (t.agentCreated && !a.allowMade) return "that session was started by an agent and you have not opened it yet";
    if (performance.now() - lastOwnerKey < (forAnswer ? 2000 : 5000)) return "the owner is typing in the window";
    if (!forAnswer && t._ownerDirty) return "the owner has unsent text in that session";
    if (t.replay || !t.term || t._pend > 0 || t.attnErr)
      return "the window cannot read that session's screen right now";
    if (typeof a.seq !== "number" || a.seq < 0 || (t._seqParsed || 0) !== a.seq)
      return "output for that session is not drawn yet: try again";
    return "";
  }
  async function drive(op, a) {
    const D = await dlg();
    // ---- everything below runs synchronously (one task) ----
    const t =
      Object.prototype.hasOwnProperty.call(byId, a.session) &&
      tabs.includes(byId[a.session]) &&
      !byId[a.session].machine
        ? byId[a.session]
        : null;
    if (op === "status") {
      if (!t) return F("no_such_session", "no session " + a.session);
      let st;
      if (t.ended) st = "ended";
      else if (t.hq || t.replay || !t.term || t.attnErr) st = "unknown";
      else {
        let s = null;
        try {
          s = fenceAsk(t);
        } catch (e) {
          s = null;
        }
        st = s === null ? "unknown" : s || t.asking ? "asking" : t._pend > 0 || quietMs(t) < 1500 ? "busy" : "idle";
      }
      return {
        ok: true,
        data: {
          session: t.id,
          state: st,
          since: Math.round(quietMs(t)),
          untouched: !!t.agentCreated,
          kind: t.kind === "claude" ? "claude" : "shell",
        },
      };
    }
    if (a.queue)
      return t && window.queueWrite
        ? queueWrite(op, t, a, { writable, agentWrite, F })
        : F("refused", "refused: no such session"); // queue: the user's own task list, own checks (web/queue.js); set only by app\Queue.cs
    if (!ON && !a.owner)
      return F(
        "disabled",
        "disabled: the owner turned 'Let an agent control the window' off",
      ); /* the brief of a watcher the user started (internal only) */
    const why = busy();
    if (why) return F("window_busy", why);
    if (op === "new") {
      if (a.deadline && Date.now() > a.deadline)
        return F("window_busy", "the request arrived too late; nothing was done");
      let nt;
      agentSplit = true;
      try {
        nt = newTab(a.kind === "claude" ? "claude" : "shell", { cwd: a.cwd, background: true });
      } finally {
        agentSplit = false;
      }
      if (nt) nt.adopted = true; // not a practice session of the tour
      if (!nt || !nt.id) return F("refused", "the session was not started");
      nt.agentCreated = true;
      push(nt);
      if (a.name) ctx.rename(nt, a.name);
      return { ok: true, data: { newSession: nt.id } };
    }
    if (!t) return F("no_such_session", "no session " + a.session);
    if (op === "read") {
      if (!READ) return F("disabled", "disabled: 'Let an agent read what is in sessions' is off");
      if (!t.term) return F("refused", "that session has no screen");
      // redaction on the joined text, with 40 extra lines above as context (a key block whose BEGIN is above the window)
      const want = Math.min(200, Math.max(1, a.lines | 0)),
        all = lastLines(t, want + 40),
        R = D.readText(all, 1 << 20),
        keep = R.lines.slice(-want);
      const rt = D.readText(
        keep.map(x => x),
        32768,
      ); // already redacted; this only caps the size
      return { ok: true, data: { session: t.id, lines: rt.lines, bytes: rt.bytes, ended: !!t.ended, paused: !!t.hq } };
    } /* paused: the user is scrolling, newer output is not in this text yet */
    if (op === "prompt") {
      if (!(ANSWER || READ)) return F("disabled", "disabled: 'Let an agent answer permission questions' is off");
      if (t.ended) return { ok: true, data: { kind: "none", ended: true } };
      if (t.hq || t.replay || !t.term || t._pend > 0) return { ok: true, data: { kind: "unknown" } };
      let s = null;
      try {
        s = fenceAsk(t);
      } catch (e) {
        s = null;
      }
      const r = question(D, t);
      if (r.kind !== "tool")
        return { ok: true, data: { kind: s === null ? "unknown" : s || r.kind === "other" ? "other" : "none" } };
      // narrow masks only; redacted=true when anything in the dialog was masked or cut (then answer yes is refused)
      const P = D.promptText(r.region);
      return {
        ok: true,
        data: {
          kind: "tool",
          tool: D.redactNarrow(r.tool),
          question: D.redactNarrow(r.question),
          command: D.promptText(r.detail).lines,
          options: r.options.map(o => ({ n: o.n, label: D.redactNarrow(D.clean(o.label, 120)), role: o.role })),
          yes: r.yes,
          redacted: !(D.agentMayYes(r) || (r.real === true && r.full === true)),
          ...(r.real === true
            ? {
                real: true,
                whole: r.full === true,
                header: D.redactNarrow(r.header),
                about: D.redactNarrow(r.about),
                note: D.redactNarrow(r.note),
                rows: r.full === true ? r.command : [],
              }
            : {}),
          lines: P.lines,
          promptHash: r.hash,
          answered: t._answered === r.hash,
        },
      };
    }
    if (op === "type") {
      if (!TYPE && !a.owner) return F("disabled", "disabled: 'Let an agent type into sessions' is off");
      // a first message: arrow + Enter in the trust question (Claude starts it on "No") leaves the "unsent text" mark on. The field
      // itself says it, read from a drawn screen: really empty = nothing unsent. Every other check stays.
      // Not in the first 5 s: a paste may not be drawn yet, and the field would only look empty
      if (
        a.first === true &&
        t._ownerDirty &&
        !(performance.now() - t._dirtyAt < 5000) &&
        !t.hq &&
        !(t._pend > 0) &&
        a.seq === (t._seqParsed || 0) &&
        typeof window.screenCells === "function"
      ) {
        let b = null;
        try {
          b = phoneBox(t);
        } catch (e) {}
        if (b && b.empty) t._ownerDirty = false;
      }
      let w = writable(t, a, false);
      if (w) return F("refused", "refused: " + w);
      let s = null;
      try {
        s = fenceAsk(t);
      } catch (e) {
        s = null;
      }
      if (s === null) return F("refused", "refused: the window cannot tell whether that session is asking something");
      if (s || t.asking)
        return F(
          "refused",
          "refused: that session is asking a question (answer it with op answer if it is a tool permission, else the owner must)",
        );
      if (quietMs(t) < 1500) return F("refused", "refused: that session is busy (printing); wait until it is idle");
      const text = typeof a.text === "string" ? a.text : "",
        multi = /\n/.test(text),
        br = !!(t.term.modes && t.term.modes.bracketedPasteMode);
      if (multi && !br)
        return F(
          "refused",
          "refused: several lines need a program with bracketed paste (Claude has it; cmd.exe and Windows PowerShell 5 do not)",
        );
      const keys = Array.isArray(a.keys) ? a.keys : [];
      const enter = !!a.enter || keys[keys.length - 1] === "Enter";
      const pre = keys.filter((k, i) => !(k === "Enter" && i === keys.length - 1));
      const app = !!(t.term.modes && t.term.modes.applicationCursorKeysMode);
      const kb = pre.map(k => D.keyBytes(k, app));
      if (kb.some(x => x == null)) return F("bad_request", "unknown key");
      agentWrite(t, () => {
        if (text) {
          if (multi || a.first) t.term.paste(text);
          else t.term.input(text, true);
        }
        for (const k of kb) t.term.input(k, true);
      });
      const bytes = new TextEncoder().encode(text).length;
      // Enter is a second call from the window ~300 ms later (op "enter", a fresh frame count): a program can read text +
      // Enter in one chunk as a paste, and everything must be re-checked right before the Enter
      return { ok: true, data: { session: t.id, bytes, keys: kb.length, enter: false, needEnter: enter } };
    }
    if (op === "enter") {
      if (!TYPE && !a.owner) return F("disabled", "disabled: 'Let an agent type into sessions' is off");
      const w = writable(t, a, false);
      if (w) return F("refused", "the text was typed but Enter was not sent: " + w);
      let s2 = null;
      try {
        s2 = fenceAsk(t);
      } catch (e) {
        s2 = null;
      }
      if (s2 !== false || t.asking)
        return F("refused", "the text was typed but Enter was not sent: the session is asking something now");
      agentWrite(t, () => t.term.input("\r", true));
      return { ok: true, data: { session: t.id, enter: true } };
    }
    if (op === "answer") {
      if (!TYPE || !ANSWER) return F("disabled", "disabled: 'Let an agent answer permission questions' is off");
      const w = writable(t, a, true);
      if (w) return F("refused", "refused: " + w);
      if (t.kind !== "claude")
        return F("refused", "refused: only a Claude session's permission question can be answered");
      const r = question(D, t);
      if (r.kind !== "tool")
        return F(
          "refused",
          "refused: no Claude tool permission question is showing in that session (only those can be answered)",
        );
      const h = r.hash;
      if (h !== a.promptHash) return F("refused", "refused: the prompt changed since op prompt: call prompt again");
      if (t._answered === h) return F("refused", "refused: this question was already answered; wait for it to close");
      let opt;
      if (a.choice === "yes") {
        if (r.yes == null) return F("refused", "refused: the question has no plain 'Yes' option");
        if (!D.agentMayYes(r) && !D.watcherMayYes(r, a))
          return F(
            "refused",
            "refused: this question cannot be approved from here (part of it was hidden, or it is on Claude's full screen): only the owner can approve it",
          );
        if (r.yes > 9) return F("refused", "refused: unexpected option number");
        opt = r.yes;
        t._answered = h;
        nextAsk(t);
        agentWrite(t, () => t.term.input(String(r.yes), true));
      } else {
        const no = r.options.find(o => o.role === "no");
        opt = no ? no.n : 0;
        t._answered = h;
        nextAsk(t);
        agentWrite(t, () => t.term.input("\x1b", true));
      }
      return {
        ok: true,
        data: { session: t.id, choice: a.choice, option: opt, qlen: r.question.length, tool: D.clean(r.tool, 60) },
      };
    }
    return F("bad_request", "unknown op");
  }
  // helpers for web\watcher-ui.js: a session's state (idle / busy / asking / ended) and the user's prompt sample
  window.uiAgentStatusOf = t => {
    if (!t) return "unknown";
    if (t.ended) return "ended";
    if (t.hq || t.replay || !t.term || t.attnErr) return "unknown";
    let s = null;
    try {
      s = fenceAsk(t);
    } catch (e) {
      s = null;
    }
    return s === null ? "unknown" : s || t.asking ? "asking" : t._pend > 0 || quietMs(t) < 1500 ? "busy" : "idle";
  };
  window.uiAgentSample = t =>
    dlg().then(D => {
      const v = visible(t),
        r = question(D, t);
      if (r.kind === "tool") return { kind: "tool", text: D.promptText(r.region).lines.join("\n") };
      const L = v.lines.slice(-40);
      return { kind: "other", text: D.promptText(L).lines.join("\n") };
    });

  /* ---------- the user reads and answers a question in the "Needs you" list (web\needsyou-panel.js) ----------
   Not an agent op: `drive`, the pipe, chilli-cli and --action never call these. ownerAnswer needs the real mouse / key
   event of the click (isTrusted) and uses it up. Buttons exist only for a session whose Claude program is running now
   (process list, asked again at the click) and whose question is complete on the screen. Everything else: "Open session". */
  const readable = t =>
    !!(
      t &&
      !t.machine &&
      tabs.includes(t) &&
      !t.ended &&
      !t.hq &&
      !t.replay &&
      !t._replaying &&
      t.term &&
      !(t._pend > 0) &&
      !t.attnErr
    );
  function ownerLook(D, t) {
    if (!readable(t)) return { kind: "wait" };
    const r = question(D, t);
    if (r.kind !== "tool") return { kind: "open" };
    const can = window.agentRuns && agentRuns(t) === "claude",
      sent = t._answered === r.hash;
    const cmd = r.real ? r.command : r.detail;
    return {
      kind: "tool",
      hash: r.hash,
      tool: r.header || r.tool,
      wrapped: r.wrapped === true || (r.command || []).length > 1,
      about: r.about || "",
      note: r.note || "",
      question: r.question,
      command: cmd,
      full: r.full,
      sent,
      known: !!can,
      options: can && r.full && !sent ? r.options.map(o => ({ n: o.n, label: o.label, role: o.role })) : [],
    };
  }
  window.ownerQuestion = t => dlg().then(D => ownerLook(D, t));
  const usedEv = new WeakSet();
  window.ownerAnswer = async (ev, t, hash, n) => {
    if (!(ev instanceof MouseEvent) || !ev.isTrusted || ev.type !== "click" || usedEv.has(ev) || t.machine) return "no";
    usedEv.add(ev);
    const D = await dlg();
    if (!(await agentCheck(t))) return "changed"; // the program list, fresh from the window
    if (!readable(t)) return "changed";
    await new Promise(r => t.term.write("", r)); // everything received so far is drawn
    // ---- from here to the key press: one step, nothing can come between ----
    const q = ownerLook(D, t),
      o = q.kind === "tool" && q.hash === hash && q.full ? q.options.find(x => x.n === n) : null;
    if (!o) return "changed";
    t._answered = hash;
    nextAsk(t);
    agentWrite(t, () => t.term.input(String(o.n), true));
    return "sent";
  };
  /* ---------- what a paired phone may read and send (called only by web\remote.js, which checks the phone's right) ----------
   Built on the user's "Needs you" code (ownerLook here, agentCheck and agentRuns in needsyou.js). Without it a phone can look
   but never answer. ok() is asked again in the very step that sends: false = the right is gone. */
  const phoneReady = () =>
    typeof ownerLook === "function" &&
    typeof window.screenCells === "function" &&
    typeof window.agentCheck === "function" &&
    typeof window.agentRuns === "function";
  // Claude's own input field is at the bottom of the screen: a line, "\u276f" (on Windows also ">" and a hard space), a line, then only its indented notes. Any other
  // program in front (an editor, the shell after Claude ended) does not look like this. Returns its first and last row, or null.
  function phoneField(L) {
    const rule = /^\u2500{10}/,
      mark = /^(?:\u276f|>(?:\u00a0|$))/; // the hard space tells it from a quote or a menu
    const x = L.map(s => s.replace(/\s+$/, ""));
    while (x.length && !x[x.length - 1]) x.pop();
    let i = x.length - 1;
    while (i >= 0 && (!x[i] || (/^ {2}\S/.test(x[i]) && !/^ {2}[\u276f>]/.test(x[i])))) i--;
    if (i < 2 || !rule.test(x[i]) || x.length - i > 30) return null;
    let j = i - 1;
    while (j > i - 40 && j > 0 && !mark.test(x[j]) && !rule.test(x[j])) j--;
    return mark.test(x[j]) && rule.test(x[j - 1] || "") ? [j, i - 1] : null;
  }
  // what the field holds, without white space. empty: nothing but Claude's own grey hint (dim cells, web\queue.js reads them)
  const bare = s => String(s).replace(/\s+/g, "");
  function phoneBox(t) {
    const R = screenCells(t).rows,
      at = phoneField(R.map(r => r.s));
    if (!at) return null;
    const all = k =>
      bare(
        R.slice(at[0], at[1] + 1)
          .map((r, i) => (i ? r[k] : r[k].replace(/^[\u276f>]/, "")))
          .join(""),
      );
    return { text: all("s"), empty: at[0] === at[1] && !all("e") };
  }
  // is a question on the screen? For a phone. While Claude asks, its input field is gone: with the field in its place only the
  // rows below it count, and words like "Do you want to" in Claude's own reply above it do not. No field: the wide rule.
  function phoneFence(t) {
    const R = screenCells(t).rows.map(r => r.s),
      at = phoneField(R);
    if (!at || (/^[\u276f>]\s*\d+\.\s/.test(R[at[0]]) && fenceAsk(t) !== false)) return fenceAsk(t);
    const L = R.slice(at[1] + 1);
    return L.some(x => FENCE_RE.test(x)) || fenceSelector(L);
  }
  // may a phone send a text right now? "go"; "wait" = in a moment (output on its way, a half-drawn screen, the user types here);
  // "" = no: no Claude, or a question that typed words could answer. A working Claude takes messages too: it queues them itself
  function phoneCan(t) {
    if (
      !t ||
      t.machine ||
      !tabs.includes(t) ||
      t.ended ||
      t.agentCreated ||
      !t.term ||
      agentRuns(t) !== "claude" ||
      t.asking ||
      t.av === "waiting"
    )
      return "";
    if (
      t.hq ||
      t.replay ||
      t._replaying ||
      t._pend > 0 ||
      t.attnErr ||
      (active === t && performance.now() - lastOwnerKey < 1500)
    )
      return "wait";
    let s = null,
      b = null;
    try {
      s = phoneFence(t);
      b = phoneBox(t);
    } catch (e) {}
    return s === true ? "" : s === null || !b ? "wait" : "go";
  }
  // the hash is this session between two permission questions: a message never lands behind a question the phone has not seen
  function phoneIdle(D, t) {
    return phoneCan(t) === "go" ? D.hash(t.id + "|say|" + (t._askNo || 0)) : "";
  }
  // why a Claude cannot be sent a text right now, for the phone: its field stays, and the message goes out by itself. "" = no Claude here
  function phoneWhy(t) {
    return agentRuns(t) !== "claude" && !/claude/i.test(t.agentExe || "") ? "" : "draw";
  }
  // words the user typed and took out again: the field is empty, so the mark goes (the same rule as for agents, see drive)
  function phoneClean(t) {
    if (
      !t._phoneSending &&
      t._ownerDirty &&
      !(performance.now() - t._dirtyAt < 5000) &&
      !t.hq &&
      !(t._pend > 0) &&
      agentRuns(t) === "claude" &&
      t.av === "resting"
    ) {
      let b = null;
      try {
        b = phoneBox(t);
      } catch (e) {}
      if (b && b.empty) t._ownerDirty = false;
    }
  }
  // a phone gets only the plain Yes and the plain No. "Don't ask again", "allow all edits" and the like stay on the PC
  const phonePlain = o =>
    o.role === "yes"
      ? /^Yes$/i.test(o.label)
      : o.role === "no" && /^No(?:, and tell Claude what to do differently\b.*)?$/i.test(o.label);
  function phoneSee(D, t) {
    const r = ownerLook(D, t);
    // a hidden password or key anywhere in it: the phone would not see what it says yes to, so only the PC may answer
    if (r.kind === "tool") {
      const P = D.promptText(r.command),
        raw = P.lines.join("\n"),
        red = D.redact(raw);
      let hid = P.redacted || red !== raw;
      const T = (x, n) => {
        const c = D.clean(x || "", n),
          m = D.redact(c);
        if (m !== c || String(x || "").length > n) hid = true;
        return m;
      };
      const q = {
          kind: "tool",
          hash: D.hash(r.hash + "|" + (t._askNo || 0)),
          tool: T(r.tool, 80),
          about: T(r.about, 300),
          note: T(r.note, 300),
          question: T(r.question, 300),
          command: red.split("\n"),
          sent: !!r.sent,
          known: !!r.known,
        },
        o = r.options.filter(phonePlain).map(o => ({ n: o.n, label: T(o.label, 200), role: o.role }));
      t._phoneAsk = { raw: r.hash, D };
      q.full = !!r.full && !hid;
      q.options = q.full ? o : [];
      q.more = q.options.length > 0 && o.length < r.options.length;
      return q;
    }
    if (r.kind === "open") phoneClean(t);
    const idle = r.kind === "open" ? phoneIdle(D, t) : "";
    return idle ? { kind: "idle", hash: idle } : t.asking ? { kind: "open" } : { kind: "none", why: phoneWhy(t) };
  }
  // the phone never reads, answers or types into a tab on another machine: said here too, not only in remote.js
  window.phoneQuestion = async t => {
    if (!t || t.machine) return { kind: "none" };
    const D = await dlg();
    if (!phoneReady()) return { kind: t.asking ? "open" : "none" };
    if (performance.now() - (t.agentAt || -1e9) > 8000) await agentCheck(t);
    // reading a long session again and again costs time: only when something changed, and never while the agent works
    if (t.av === "working" && !t.asking) {
      const w = t._phoneWork,
        n = performance.now();
      if (w && w.no === t._askNo && n - w.at < 900) return w.q;
      const h = phoneIdle(D, t),
        q = h ? { kind: "idle", hash: h } : { kind: "none", why: phoneWhy(t) };
      t._phoneWork = { no: t._askNo, at: n, q };
      return q;
    }
    const k = [
        t._seqParsed,
        agentRuns(t),
        t._answered,
        t._askNo,
        t.asking,
        t.av,
        t._ownerDirty,
        t._pend > 0,
        t.hq,
      ].join("|"),
      now = performance.now();
    if (t._phoneSeen && t._phoneSeen.k === k && now - t._phoneSeen.at < (t._phoneSeen.q.kind === "none" ? 1000 : 5000))
      return t._phoneSeen.q;
    const q = phoneSee(D, t);
    t._phoneSeen = { k, at: now, q };
    return q;
  };
  const drained = t => new Promise(r => t.term.write("", r));
  window.phoneAnswer = async (t, hash, n, ok) => {
    if (!t || t.machine) return "changed";
    const D = await dlg();
    if (!phoneReady() || !(await agentCheck(t)) || !t.term) return "changed";
    await drained(t);
    // ---- from here to the key press: one step, nothing can come between ----
    const q = phoneSee(D, t),
      o = ok() && q.kind === "tool" && q.hash === hash && !q.sent ? q.options.find(x => x.n === n) : null;
    if (!o || !(o.n >= 1 && o.n <= 9)) return "changed";
    t._answered = t._phoneAsk.raw;
    nextAsk(t);
    agentWrite(t, () => t.term.input(String(o.n), true));
    return "sent";
  };
  window.phoneReply = async (t, hash, text, ok, files) => {
    if (!t || t.machine || t._phoneSending) return "changed";
    t._phoneSending = true;
    try {
      return await phoneType(t, hash, text, ok, files || []);
    } finally {
      t._phoneSending = false;
    }
  }; // two phones never mix their words
  // Esc to a Claude that works right now: never to a question (it would answer it), never twice (that opens Claude's own list of old messages)
  window.phoneHalt = async (t, ok) => {
    if (!t || t.machine || t._phoneSending) return "changed";
    await dlg();
    if (!phoneReady() || !(await agentCheck(t)) || !t.term) return "changed";
    await drained(t);
    let s = null;
    try {
      s = phoneFence(t);
    } catch (e) {}
    // held or undrawn output = a stale screen: a question may already be there. The user's own Esc a moment ago counts too
    if (
      !ok() ||
      s !== false ||
      t.asking ||
      !t.busy ||
      t.av !== "working" ||
      t.hq ||
      t.replay ||
      t._pend > 0 ||
      t.attnErr ||
      performance.now() - lastOwnerKey < 2000 ||
      agentRuns(t) !== "claude" ||
      t._ownerDirty ||
      performance.now() - (t._phoneHalt || -1e9) < 3000
    )
      return "changed";
    t._phoneHalt = performance.now();
    agentWrite(t, () => t.term.input("\x1b", true));
    return "sent";
  };
  // files: paths the PC made itself (app\PhoneFiles.cs). Claude shows a picture's path as [Image #1]: that counts as the path
  const phoneHas = (field, text, files) => {
    const lit = s => bare(s).replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
    return new RegExp(
      "^" +
        lit(text) +
        files
          .map(f =>
            /\.(png|jpe?g|gif|webp)$/i.test(f) ? "(?:" + lit(Os.quote(f)) + "|\\[Image#\\d+\\])" : lit(Os.quote(f)),
          )
          .join("") +
        "$",
    ).test(field);
  };
  async function phoneType(t, hash, text, ok, files) {
    const D = await dlg(),
      nap = ms => new Promise(r => setTimeout(r, ms));
    if (!phoneReady() || typeof text !== "string" || !text || /^[!\/#&]|[\x00-\x1f\x7f-\x9f]/.test(text))
      return "changed"; // "!" would run a command without asking
    // words the user left in the field: Claude's own Ctrl+S puts them aside and brings them back after the next message
    for (let i = 0, put = false; ; i++) {
      if (i === 10 || !(await agentCheck(t)) || !t.term) return "changed";
      await drained(t);
      const c = phoneCan(t);
      if (!ok() || !c) return "changed";
      if (c === "go") {
        if (phoneIdle(D, t) !== hash) return "changed";
        if (phoneBox(t).empty) break;
        // Claude keeps one such text: never over one that is there already
        if (
          !put &&
          performance.now() - (t._dirtyAt || -1e9) > 3000 &&
          !visible(t).lines.some(l => /^\W*Stashed\b/i.test(l))
        ) {
          put = true;
          agentWrite(t, () => t.term.input("\x13", true));
          t._ownerDirty = true;
        }
      }
      await nap(250);
    }
    // ---- from the last look to here: one step, nothing came between ----
    agentWrite(t, () => t.term.paste([text, ...files.map(f => Os.quote(f))].join(" ")));
    // Enter goes separately, after everything was checked once more: a question may have come up in between
    const left = () => {
      t._ownerDirty = true;
      t._dirtyAt = performance.now();
      return "typed";
    }; // the words stay in the session's input line: agents keep off it until the user clears it
    for (let i = 0; ; i++) {
      await nap(i ? 250 : 400);
      if (!(await agentCheck(t))) return left();
      await drained(t);
      const c = phoneCan(t);
      if (!ok() || !c) return left();
      if (c === "go" && phoneHas(phoneBox(t).text, text, files)) break; // the field holds exactly these words and nothing else
      if (i === 8) return left();
    } // a busy session gets a moment to draw them
    agentWrite(t, () => t.term.input("\r", true));
    return "sent";
  }
})();
