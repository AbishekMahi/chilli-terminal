/* Working / waiting / finished for any agent: pure logic, no page access (tests/test-agent-status.js).
   Signals, best first: 1 program status reports (OSC 7501)  2 the terminal title  3 the last rows of the screen
   4 terminal notifications (OSC 9 / 777)  5 general signs in app.js (question texts, output that stops).
   Nothing here can answer a question: a program can print any of these signals, so they only decide what is LISTED. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.AgentStatus = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const clean = (s, n) =>
    String(s == null ? "" : s)
      .replace(/[\u0000-\u001f\u007f-\u009f]+/g, " ")
      .replace(/[\u061c\u200b-\u200f\u2028-\u202e\u2060-\u2069\ufeff]/g, "")
      .trim()
      .slice(0, n || 300);

  // ---------- OSC 7501, program status (superlogical.com/rex/docs/build/program-status) ----------
  const STATES = ["idle", "working", "done", "blocked", "error", "clear"],
    KINDS = ["permission", "question", "auth"];
  const REPLY = "\x1b]7501;?:states=idle,working,done,blocked,error:kinds=permission,question,auth\x1b\\";
  // Windows' console layer drops a plain OSC reply on its way to the program; the same characters as key records arrive
  const replyKeys = () => [...REPLY].map(c => "\x1b[0;0;" + c.charCodeAt(0) + ";1;0;1_").join("");
  function text64(v, max) {
    try {
      const bin = atob(v);
      if (bin.length > max) return null;
      const s = new TextDecoder("utf-8", { fatal: true }).decode(Uint8Array.from(bin, c => c.charCodeAt(0)));
      return /[\u0000-\u001f\u007f-\u009f]/.test(s) ? null : s;
    } catch (e) {
      return null;
    }
  }
  // a report that breaks a rule is dropped whole (null)
  function parse(body) {
    body = String(body);
    if (body.length > 4088) return null;
    if (body === "?") return { query: true };
    if (body[0] === "?") return null;
    const r = { id: "" };
    for (const p of body.split(":")) {
      const i = p.indexOf("=");
      if (i < 1) return null;
      const k = p.slice(0, i),
        v = p.slice(i + 1);
      if (k === "state") r.state = v;
      else if (k === "id") {
        if (v.length > 128 || !/^[\w.+-]{1,32}(?:\/[\w.+-]{1,32}){0,7}$/.test(v)) return null;
        r.id = v;
      } else if (k === "kind") r.kind = KINDS.includes(v) ? v : undefined;
      else if (k === "app") {
        if (!/^[\w.+-]{1,32}$/.test(v)) return null;
        r.app = v;
      } else if (k === "title" || k === "msg") {
        const s = text64(v, k === "msg" ? 2048 : 192);
        if (s === null) return null;
        r[k] = clean(s, 300);
      }
    }
    return STATES.includes(r.state) ? r : null;
  }
  // records of one session: Map id -> report
  function apply(map, r) {
    if (r.state === "clear") {
      if (!r.id) map.clear();
      else for (const k of [...map.keys()]) if (k === r.id || k.startsWith(r.id + "/")) map.delete(k);
      return map;
    }
    if (!map.has(r.id) && map.size >= 256) return map;
    map.set(r.id, r);
    return map;
  }
  // back at the shell prompt: the program is gone, so "working" and "waiting" cannot be true any more
  function atPrompt(map) {
    for (const [k, r] of [...map]) if (r.state !== "done" && r.state !== "error") map.delete(k);
    return map;
  }
  function sum(map) {
    if (!map || !map.size) return null;
    const all = [...map.values()],
      pick = s => all.find(r => r.state === s && !r.id) || all.find(r => r.state === s);
    const app = (all.find(r => r.app) || {}).app;
    for (const [s, o] of [
      ["blocked", "waiting"],
      ["working", "working"],
      ["error", "error"],
      ["done", "resting"],
      ["idle", "resting"],
    ]) {
      const r = pick(s);
      if (r) return { state: o, app, kind: r.kind, text: r.msg || r.title || "" };
    }
    return null;
  }

  // ---------- agent definitions ----------
  const rx = v => {
    if (typeof v !== "string" || !v || v.length > 400) return null;
    try {
      return new RegExp(v, "i");
    } catch (e) {
      return null;
    }
  };
  const list = v => (Array.isArray(v) ? v : v ? [v] : []).slice(0, 12).map(rx).filter(Boolean);
  function compile(defs, own) {
    // own: config.json "agents"; an entry with a known id replaces the built-in one, but never gets buttons
    const out = new Map();
    const add = (d, mine) => {
      if (!d || typeof d !== "object" || !/^[\w-]{1,32}$/.test(d.id || "")) return;
      const T = d.title || {},
        S = d.screen || {};
      out.set(d.id, {
        id: d.id,
        name: clean(d.name || d.id, 40),
        buttons: !mine && d.buttons === true,
        process: (Array.isArray(d.process) ? d.process : [])
          .filter(x => /^[\w.+-]{1,40}\.exe$/i.test(x))
          .slice(0, 6)
          .map(x => x.toLowerCase()),
        app: (Array.isArray(d.app) ? d.app : []).map(String).slice(0, 6),
        title: { mine: rx(T.mine), waiting: rx(T.waiting), working: rx(T.working), resting: rx(T.resting) },
        screen: { waiting: list(S.waiting), resting: list(S.resting), limit: list(S.limit), error: list(S.error) },
      });
    };
    for (const d of defs || []) add(d, false);
    for (const d of (Array.isArray(own) ? own : []).slice(0, 20)) add(d, true);
    return [...out.values()];
  }
  // which agent: status reports, then the running program, then the kind of session, then the title
  function find(defs, s) {
    return (
      (s.app && defs.find(d => d.app.includes(s.app))) ||
      (s.process && defs.find(d => d.process.includes(String(s.process).toLowerCase()))) ||
      (s.kind === "claude" && defs.find(d => d.id === "claude")) ||
      defs.find(d => d.title.mine && d.title.mine.test(s.title || "")) ||
      null
    );
  }
  const hit = (res, rows) => (res.length ? rows.find(x => res.some(r => r.test(x))) : undefined);
  // the empty prompt of a Chilli prompt style; the same shapes as UiFence.Styled in app/UiFence.cs
  const STYLED =
    /^(?:(?:~|\/|…|[A-Za-z]:|\\\\)(?:[^\u00a0]{0,160}[^\u00a0 ])?\u00a0›|[\uf179\uf17a\uf17c] [^\u00a0]{1,300}(?:✓|✗(?: -?\d{1,10})?)\u00a0\ue0b0|╰─\u00a0❯)$/;
  // the last line is an empty shell prompt (PowerShell, cmd, user@pc:dir$): the program has ended, a question above it is only
  // history. For the dots and "Needs you" only: the fence that guards typing (app.js FENCE_RE) still counts the old text.
  function atShell(rows) {
    let i = rows.length - 1;
    while (i >= 0 && !rows[i].trim()) i--;
    const x = i < 0 ? "" : rows[i].trim();
    return (
      STYLED.test(x) ||
      /^(?:PS )?[A-Za-z]:\\[^<>|"*?]*>$/.test(x) ||
      /^(?:\([^()]*\) )?[\w.-]+@[\w.-]+:[^$#]*[$#]$/.test(x) ||
      /^(?:\([^()]*\) )?[\w.-]+@[\w.-]+ [^%]{1,200} %$/.test(x)
    ); // the last one: zsh on a Mac (me@mac folder %)
  }
  // Has Claude ended in a session that is marked as Claude? missed = how many lists of running programs in a row had no Claude
  // there; seen = an earlier list had it. Without the shell prompt on screen one more list has to agree, and a session where
  // Claude was never seen stays as it is: Claude may be about to start, or runs under another name.
  // back = the shell has reported a new prompt since Claude was last seen, whatever that prompt looks like.
  const claudeLeft = s =>
    (s.missed >= 2 && ((!!s.seen && !!s.back) || atShell(s.rows || []))) || (!!s.seen && s.missed >= 3 && !s.fresh);
  // rows: the rows of the screen shown now. -> { state: waiting | working | resting | null, limit, error, from }
  function look(def, s) {
    if (s.report)
      return {
        state: s.report.state === "error" ? "resting" : s.report.state,
        from: "report",
        text: s.report.text,
        error: s.report.state === "error" ? s.report.text || "Stopped with an error" : "",
      };
    if (!def) return { state: null };
    const all = (s.rows || []).map(x => clean(x, 400)).filter(Boolean),
      foot = all.slice(-4),
      low = all.slice(-14),
      T = def.title,
      S = def.screen,
      t = s.title || "";
    const from = x => ({ state: x, from: "screen" });
    if (atShell(all)) return { state: null };
    if (T.waiting && T.waiting.test(t)) return { state: "waiting", from: "title" };
    const rest = hit(S.resting, foot);
    if (hit(S.waiting, def.id === "claude" ? foot : low) && !rest) return from("waiting");
    if (T.working && T.working.test(t)) return { state: "working", from: "title" };
    if (rest || (T.resting && T.resting.test(t))) {
      const l = hit(S.limit, low),
        e = l ? "" : hit(S.error, low);
      return { state: rest ? "resting" : null, soft: !rest, from: "screen", limit: l || "", error: e || "" };
    }
    return { state: null };
  }
  // a terminal notification (OSC 9 text, OSC 777 notify;title;body) from a program without a definition
  function notice(code, d) {
    d = String(d);
    if (code === 9) {
      if (/^\d+(?:;|$)/.test(d)) return null;
    } else {
      const p = d.split(";");
      if (p[0] !== "notify") return null;
      d = p.slice(1).join(": ");
    }
    d = clean(d, 200);
    return d
      ? {
          text: d,
          waiting: /approv|permission|waiting|attention|needs? (?:your )?(?:input|answer)|question|confirm/i.test(d),
        }
      : null;
  }
  // one line that says what is asked (for the alert): the question and the first line of the command
  function brief(rows) {
    const L = (rows || []).map(x => clean(x, 200));
    let q = -1;
    for (let i = L.length - 1; i >= 0; i--)
      if (/\?$/.test(L[i]) && !/^[\u276f>]?\s*\d+\./.test(L[i])) {
        q = i;
        break;
      }
    if (q < 0) return "";
    const bad = /pass|secret|token|key|auth|bearer|credential|cookie|[\w+\/=-]{24,}/i; // an alert ends up in the Windows notification history
    const d = L.map((x, i) => (/^\u254c{8,}$/.test(x) && i < q ? i : -1)).filter(i => i >= 0),
      c = d.length > 1 ? L[d[d.length - 2] + 1] : "";
    return (L[q] + (c && !bad.test(c) ? " \u00b7 " + c.replace(/^\u2502\s*/, "") : "")).slice(0, 180);
  }

  // ---------- the list ----------
  // a tab on another machine (t.machine): t.lost = it is not connected any more. Its entries only ever offer "Open session"
  // tabs: {id, asking, askSince, limit, error, done, doneAt, ended, code, seen}  extra: entries from elsewhere (the watcher)
  function entries(tabs, extra) {
    const out = [],
      own = new Set((extra || []).filter(e => e.session).map(e => e.session));
    for (const t of tabs) {
      const add = (type, since, text) =>
        out.push({ key: t.id + ":" + type, id: t.id, type, since: since || 0, text: text || "" });
      if (t.ended) {
        if (!t.seen)
          add(
            t.code ? "error" : "done",
            t.endAt,
            t.code ? "The program stopped with an error (code " + t.code + ")." : "The program ended.",
          );
        continue;
      }
      if (t.machine && t.lost) {
        if (!t.seen) add("lost", t.stopAt, t.lost);
        continue;
      }
      if (t.asking) {
        if (!own.has(t.id)) add("ask", t.askSince);
        continue;
      }
      if (t.busy || t.seen) continue;
      if (t.limit) add("limit", t.stopAt, t.limit);
      else if (t.error) add("error", t.stopAt, t.error);
      else if (t.done) add("done", t.doneAt);
    }
    for (const e of extra || []) out.push(e);
    const rank = { ask: 0, limit: 1, error: 2, lost: 2, done: 3 };
    return out.sort((a, b) => (rank[a.type] || 0) - (rank[b.type] || 0) || a.since - b.since);
  }
  const count = L => ({ need: L.filter(e => e.type !== "done").length, done: L.filter(e => e.type === "done").length });
  function waited(ms) {
    const m = Math.floor(ms / 60000);
    return m < 1 ? "just now" : m < 60 ? m + " min" : Math.floor(m / 60) + " h " + (m % 60) + " min";
  }
  return {
    REPLY,
    replyKeys,
    parse,
    apply,
    atPrompt,
    sum,
    compile,
    find,
    look,
    claudeLeft,
    notice,
    brief,
    entries,
    count,
    waited,
    clean,
    atShell,
  };
});
