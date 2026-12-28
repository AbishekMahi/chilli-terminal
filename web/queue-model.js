/* The rules of the task queue and of "continue after the reset" (no page, no clock of its own: tests/test-queue.js
   runs it in node with a fake clock). web/queue.js reads the screen, shows the panel and does the sending.
   AGENTS            how each agent's input box, usage limit and errors look. A new agent = one more definition.
   read(scr, agent)  one screen -> {st, box, text, para, limit, q}   st = ready | text | working | asking | question | error | limit | unclear
                     scr = {rows:[{s,e}], cur, cols}  s = the row's text, e = the same with dim (hint) cells as spaces
   resetAt(...)      when a limit ends: only a time the agent itself reported (its status numbers or its own message); else null
   step(s, obs, now) one look at a session -> {act, note}   act = {kind:"task", id} | {kind:"continue"} | null
   Rules: unknown never sends; a task is "sent" at most once; anything unclear pauses; nothing here answers a question. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.QueueModel = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const MAX_TASKS = 50,
    MAX_TEXT = 16000,
    MAX_ALL = 100000,
    IDLE_MS = 4000,
    GRACE_MS = 90000,
    UNCLEAR_MS = 20000,
    BLIND_MS = 60000,
    START_MS = 25000,
    RETRY_MS = 60000,
    MIN = 60000,
    H = 3600000;
  const DEFAULT_TEXT = "Continue where you left off.";
  const WHO_FRESH_MS = 1500;
  // May the answer to "which agent runs here" be typed on? Only one that came after the last time it was asked, and just now:
  // the agent may have ended since, and the text would go to a bare shell. w = {got, asked, answered}
  const freshWho = (w, now) => !!(w && w.got && w.answered >= (w.asked || 0) && now - w.answered <= WHO_FRESH_MS);

  /* ---------- the agents ---------- */
  // box: "rules" = a > line between two horizontal lines (or in a ╭╮ box); "bare" = a marker line; "bar" = a line behind ┃
  // builtin: the agent says it will continue by itself -> Chilli sends nothing.   checked: seen on the real program
  const AGENTS = {
    claude: {
      name: "Claude Code",
      checked: true,
      box: "rules",
      marker: /^\s?[❯>](?:\s|$)/,
      echo: /^[❯>]\s\S/,
      working: /\besc to interrupt\b/i,
      limit:
        /^(?:[⎿●■⚠·•*!]\s*)*(?:You['’]ve hit your (session|weekly|opus|sonnet|usage) limit\b|(Usage limit reached)\b|(Your usage limit has reset)\b)/i,
      builtin: /Continuing (?:automatically|shortly)\b/i,
      builtinEnd: /Automatic continue (?:cancelled|stopped)/i,
      window: { session: "five", weekly: "seven" },
      after:
        /\/upgrade|\/usage|\/extra|\/rate-limit|usage credits|limit resets|Continuing|Automatic continue|^[✻✽✢✳✶*·]\s|^\S+ for \d/i,
      error:
        /^(?:[⎿●■⚠·•*!✗]\s*)*(?:API Error|Error:|Request (?:timed out|rejected)|Please run \/login|Not logged in|Invalid API key|OAuth|Credit balance|Prompt is too long|Context limit|Conversation (?:is )?too long|Unable to connect|Connection error|Overloaded|Server is temporarily|Out of usage credits|Claude stopped here|Interrupted\b)/i,
      stale: /\bjump to (?:bottom|latest)\b|-- NORMAL --/i,
      hint: "Claude Code can do this by itself: it waits and continues after the 5-hour reset. Chilli steps in only when Claude Code does not.",
    },
    codex: {
      // from the openai/codex source (error.rs, chat_composer.rs, TUI snapshots), 2026-12-23
      name: "Codex",
      checked: false,
      box: "bare",
      marker: /^›(?:\s|$)/,
      echo: /^›\s\S/,
      hints: /^(?:Ask Codex to do anything|Summarize recent commits)$/,
      working: /\besc to (?:interrupt|stop)\b/i,
      limit: /^(?:[■⚠•*]\s*)*(?:You['’]ve hit your (usage) limit\b|(Usage limit reached)\b)/i,
      after: /try again|\/usage|credits|chatgpt\.com|Upgrade/i,
      error: /^(?:■|⚠|✗|Error:|stream (?:error|disconnected))/i,
      hint: "Not checked with the real program yet.",
    },
    opencode: {
      // from the anomalyco/opencode source and reports of its retry line, 2026-12-23
      name: "OpenCode",
      checked: false,
      box: "bar",
      marker: /^\s*[┃│▌]\s?/,
      echo: /^\s*[┃│▌]\s+\S/,
      hints: /^Ask anything(?:…|\.\.\.).*$/,
      working: /\besc (?:again to )?interrupt\b/i,
      limit:
        /(?:\b(?:Free usage|usage limit|Go usage limit|quota)[^[]*(?:exceeded|reached)[^[]*)\[retrying in ([^\]]+)\]/i,
      builtin: /\[retrying in /i,
      after: /./,
      error: /^\s*[┃│▌]?\s*(?:Error:|\S*Error\b|.*\brate limit)/i,
      hint: "OpenCode waits and tries again by itself. Not checked with the real program yet.",
    },
  };

  /* ---------- one screen ---------- */
  const RULE = /^[─━]{10,}/,
    BOXTOP = /^\s*[╭┌]─{3,}/,
    BOXEND = /^\s*[╰└]─{3,}/,
    BULLET = /^\s*(?:[⎿●•■⚠✻✽✢✳✶❯›>│┃▌└├*✗✓-]|\d+[.)])\s/;
  // a "?" that ends a sentence (not the one in ?a=1 or a?.b)
  const ASKS = /[？؟]|\?[?!"'”’)\]*_`]*(?:\s|$)/,
    ITEM = /^(?:\d+[.)]|[*-])\s/;
  // the last part of a reply: its last 6 paragraphs; the items of a list do not count, so a question above a long list is still seen
  function tail(body) {
    let i = body.length,
      n = 0;
    while (i > 0 && n < 6) if (!ITEM.test(body[--i])) n++;
    return body.slice(i);
  }
  const strip = s => s.replace(/^\s*[│┃]\s?/, "").replace(/\s*[│┃]\s*$/, "");
  const squash = s => String(s).replace(/\s+/g, "");
  // rows -> paragraphs: an agent wraps its own long lines, so a row that starts without a bullet belongs to the one above it
  function paras(rows) {
    const out = [];
    let cur = null;
    for (const r of rows) {
      const t = r.trim();
      if (!t) {
        cur = null;
        continue;
      }
      if (cur !== null && !BULLET.test(r)) out[cur] += " " + t;
      else {
        out.push(t);
        cur = out.length - 1;
      }
    }
    return out;
  }
  // the input box around the cursor: {top, end, text, empty} (row numbers) or null when there is no box to type into
  function findBox(scr, A) {
    const R = scr.rows,
      y = scr.cur;
    if (!(y >= 0 && y < R.length)) return null;
    if (A.box === "rules") {
      let top = -1,
        end = -1;
      for (let i = y - 1; i >= 0 && i >= y - 40; i--)
        if (RULE.test(R[i].s) || BOXTOP.test(R[i].s)) {
          top = i;
          break;
        }
      for (let i = y + 1; i < R.length && i <= y + 40; i++)
        if (RULE.test(R[i].s) || BOXEND.test(R[i].s)) {
          end = i;
          break;
        }
      if (top < 0 || end < 0 || BOXTOP.test(R[top].s) !== BOXEND.test(R[end].s)) return null;
      const boxed = BOXTOP.test(R[top].s),
        get = k => {
          const v = [];
          for (let i = top + 1; i < end; i++) v.push(boxed ? strip(R[i][k]) : R[i][k]);
          return v;
        };
      const s = get("s"),
        e = get("e");
      if (!s.length || !A.marker.test(s[0]) || /^\s*[❯>]\s*\d+\.\s/.test(s[0])) return null;
      const cut = l => l.replace(/^\s?[❯>]/, "");
      return {
        top,
        end,
        text: [cut(s[0]), ...s.slice(1)].join("\n").trim(),
        empty: !squash([cut(e[0]), ...e.slice(1)].join("")),
      };
    }
    if (A.box === "bare") {
      let top = y;
      while (top > 0 && !A.marker.test(R[top].s) && R[top].s.trim() && y - top < 40) top--;
      if (!A.marker.test(R[top].s) || /^›\s*\d+\.\s/.test(R[top].s)) return null;
      let end = top;
      while (end + 1 < R.length && R[end + 1].s.trim()) end++;
      const s = R.slice(top, end + 1)
          .map(x => x.s)
          .join("\n")
          .replace(/^›/, "")
          .trim(),
        e = R.slice(top, end + 1)
          .map(x => x.e)
          .join("")
          .replace(/^›/, "");
      return { top, end, text: s, empty: !squash(e) || A.hints.test(s) };
    }
    if (!A.marker.test(R[y].s)) return null;
    let top = y,
      end = y;
    while (top > 0 && A.marker.test(R[top - 1].s)) top--;
    while (end + 1 < R.length && A.marker.test(R[end + 1].s)) end++;
    // everything from the top of the box down to the cursor counts: a draft can have an empty last line
    const cut = k => R.slice(top, y + 1).map(x => x[k].replace(A.marker, "")),
      s = cut("s").join("\n").trim();
    return { top, end, text: s, empty: !squash(cut("e").join("")) || A.hints.test(s) };
  }
  function limitIn(list, A) {
    for (let i = list.length - 1; i >= 0 && i >= list.length - 6; i--) {
      const m = A.limit.exec(list[i]);
      if (m) {
        if (/wrapping up/i.test(list[i])) return null; // still working: the short extra time Claude Code gives
        const rest = list.slice(i),
          all = rest.join(" · ");
        if (!rest.slice(1).every(x => A.after.test(x) || A.limit.test(x))) return null; // something else came after it: no longer stopped there
        const word = (m[1] || "").toLowerCase();
        return {
          kind: /^(?:session|weekly|opus|sonnet)$/.test(word) ? word : "usage",
          over: !!m[3] && /has reset/i.test(m[3]),
          builtin: !!(A.builtin && A.builtin.test(all)),
          ended: !!(A.builtinEnd && A.builtinEnd.test(all)),
          text: all.slice(0, 400),
        };
      }
      if (!A.after.test(list[i])) return null;
    }
    return null;
  }
  function read(scr, id, fenceAsks) {
    const A = AGENTS[id],
      none = { st: "unclear", box: false, text: "", para: "", limit: null, sig: "" };
    if (!A || !scr || !Array.isArray(scr.rows)) return none;
    const S = scr.rows.map(x => x.s),
      all = S.join("\n"),
      b = findBox(scr, A);
    if (!b) {
      let lim = limitIn(paras(S), A);
      if (!lim && fenceAsks) {
        const x = paras(S)
          .reverse()
          .find(y => A.limit.test(y));
        if (x) lim = limitIn([x], A);
      } // the choices the agent shows at its limit
      return Object.assign({}, none, { st: fenceAsks ? "asking" : "unclear", limit: lim });
    }
    let above = S.slice(0, b.top),
      below = S.slice(b.end + 1);
    // the reply = what stands after the last message of the user
    let from = 0;
    for (let i = above.length - 1; i >= 0; i--)
      if (A.echo.test(above[i])) {
        from = i;
        break;
      }
    if (from || A.echo.test(above[0] || "")) {
      from++;
      while (from < above.length && /^\s+\S/.test(above[from]) && !BULLET.test(above[from])) from++;
    }
    const reply = paras(above.slice(from)),
      foot = paras(below);
    // the limit lines may stand under the reply or under the box
    const lf = limitIn(foot, A),
      lr = limitIn(reply, A),
      limit = lf || lr;
    if (lf && lr && lf.kind === "usage") {
      lf.kind = lr.kind;
      if (!/\d/.test(lf.text)) lf.text += " · " + lr.text;
    }
    if (limit) {
      const more = foot.concat(reply.slice(-4)).join(" ");
      if (A.builtin && A.builtin.test(more)) limit.builtin = true;
    }
    const body = reply.filter(x => !/^[✻✽✢✳✶]\s|^[*·]\s\S+ (?:for|in) \d/.test(x)),
      para = body[body.length - 1] || "";
    const end = tail(body);
    const o = {
      st: "ready",
      box: true,
      text: b.empty ? "" : b.text,
      para: para.slice(0, 300),
      limit,
      sig: squash(above.slice(-30).join("|")).slice(-1500),
    };
    if (A.stale && A.stale.test(all)) o.st = "unclear";
    else if (fenceAsks && !A.checked)
      o.st = "asking"; // an agent whose real screen was never checked: anything like a question stops it
    else if (limit) o.st = "limit";
    else if (A.working.test(foot.join(" ")) || A.working.test(reply.slice(-3).join(" "))) o.st = "working";
    else if (!b.empty) o.st = "text";
    else if (A.error.test(para)) o.st = "error";
    else if (end.some(x => ASKS.test(x))) {
      o.st = "question";
      o.para = end.join("\n");
    } // any question in the last part holds, answered or not: too often is better than a task typed as the answer. "Send next anyway" is for exactly this text
    return o;
  }
  // is the text in the box the task Chilli typed (and nothing else)?
  function holdsTask(boxText, task) {
    const a = squash(boxText),
      t = squash(task);
    if (!a) return false;
    if (a === t) return true;
    if (/^\[Pastedtext#\d+(?:\+\d+lines?)?\]$/i.test(a) || /^\[PastedContent\d+chars\]$/i.test(a)) return true;
    return a.length >= 200 && t.includes(a); // a box that shows only a part of a very long text
  }

  /* ---------- when does the limit end ---------- */
  const MON = "jan feb mar apr may jun jul aug sep oct nov dec".split(" "),
    DAY = "sun mon tue wed thu fri sat".split(" ");
  const clock = (h, m, ap) => {
    h = +h;
    m = +(m || 0);
    if (m > 59) return null;
    if (ap) {
      if (h < 1 || h > 12) return null;
      h = (h % 12) + (/p/i.test(ap) ? 12 : 0);
    } else if (h > 23) return null;
    return [h, m];
  };
  // "3:45pm", "Mon 12:00am", "Dec 24, 2026 3:45 PM", "6h 4m" in the agent's own message -> time, or null when it is not certain
  function parseReset(text, kind, seenAt, zone) {
    const s = String(text || ""),
      d = new Date(seenAt);
    let m = /\[retrying in ((?:\d+\s*[dhms]\s*)+)/i.exec(s);
    if (m) {
      let ms = 0;
      for (const x of m[1].matchAll(/(\d+)\s*([dhms])/gi))
        ms += +x[1] * { d: 24 * H, h: H, m: MIN, s: 1000 }[x[2].toLowerCase()];
      return ms > 0 && ms < 40 * 24 * H ? seenAt + ms : null;
    }
    m = /\b(?:resets?(?: at)?|try again at)\s+(.{3,60})/i.exec(s);
    if (!m) return null;
    const r = m[1],
      z = /^[^·]{0,40}?\(([A-Za-z]+\/[\w\/+-]+|UTC)\)/.exec(r);
    if (z && z[1] !== zone) return null; // another time zone: not guessed
    let t =
      /^(?:([a-z]{3})[a-z]*,?\s+(\d{1,2})(?:st|nd|rd|th)?,?\s+(?:(\d{4}),?\s+)?(?:at\s+)?)(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\b/i.exec(
        r,
      );
    if (t && MON.includes(t[1].toLowerCase())) {
      const c = clock(t[4], t[5], t[6]);
      if (!c || (!t[5] && !t[6])) return null;
      let y = t[3] ? +t[3] : d.getFullYear(),
        x = new Date(y, MON.indexOf(t[1].toLowerCase()), +t[2], c[0], c[1]).getTime();
      if (!t[3] && x < seenAt - 180 * 24 * H)
        x = new Date(y + 1, MON.indexOf(t[1].toLowerCase()), +t[2], c[0], c[1]).getTime();
      return Math.abs(x - seenAt) < 40 * 24 * H ? x : null;
    }
    t = /^([a-z]{3})[a-z]*,?\s+(?:at\s+)?(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\b/i.exec(r);
    if (t && DAY.includes(t[1].toLowerCase())) {
      const c = clock(t[2], t[3], t[4]);
      if (!c || (!t[3] && !t[4])) return null;
      const add = (DAY.indexOf(t[1].toLowerCase()) - d.getDay() + 7) % 7;
      let x = new Date(d.getFullYear(), d.getMonth(), d.getDate() + add, c[0], c[1]).getTime();
      if (x < seenAt - 6 * H) x += 7 * 24 * H;
      return x;
    }
    t = /^(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\b/i.exec(r);
    if (!t || (!t[2] && !t[3])) return null;
    const c = clock(t[1], t[2], t[3]);
    if (!c) return null;
    const at = n => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n, c[0], c[1]).getTime();
    let x = at(0);
    if (kind === "session")
      x = [1, 0, -1].map(at).find(v => v <= seenAt + 5.25 * H); // a 5-hour window never ends later than 5 hours from now
    else if (x < seenAt - 5 * MIN) return null; // a bare time that is already over today: today or tomorrow? not known
    return x;
  }
  const num = v => (typeof v === "number" && isFinite(v) ? v : null);
  // the agent's status numbers win; its message must not contradict them. {at, from} or {at:null}
  function resetAt(limit, usage, agent, seenAt, zone) {
    const A = AGENTS[agent],
      w = A && A.window && usage ? usage[A.window[limit.kind]] : null,
      txt = limit.over ? seenAt : parseReset(limit.text, limit.kind, seenAt, zone);
    if (
      w &&
      num(w.used_percentage) !== null &&
      w.used_percentage < 90 &&
      num(w.resets_at) !== null &&
      w.resets_at * 1000 > seenAt
    )
      return { at: null }; // the agent's own numbers say: not at this limit
    let n =
      w && num(w.used_percentage) !== null && w.used_percentage >= 90 && num(w.resets_at) !== null
        ? w.resets_at * 1000
        : null;
    if (n !== null && (n < seenAt - 8 * 24 * H || n > seenAt + 40 * 24 * H)) n = null;
    if (n !== null && n < seenAt - MIN && txt === null) n = null; // numbers of an older window: not this limit
    if (n !== null && txt !== null && Math.abs(n - txt) > 15 * MIN) return { at: null };
    return n !== null ? { at: n, from: "status" } : txt !== null ? { at: txt, from: "message" } : { at: null };
  }
  function left(ms) {
    if (!(ms > 0)) return "now";
    const m = Math.ceil(ms / MIN);
    if (m < 60) return m + "m";
    if (m < 1440) return Math.floor(m / 60) + "h " + (m % 60) + "m";
    return Math.floor(m / 1440) + "d " + Math.floor((m % 1440) / 60) + "h";
  }

  /* ---------- texts ---------- */
  function textProblem(s) {
    if (typeof s !== "string" || !s.trim()) return "Write a task first.";
    if (s.length > MAX_TEXT) return "This text is too long (at most " + MAX_TEXT.toLocaleString("en") + " characters).";
    if (/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f]/.test(s))
      return "This text has hidden control characters. Type it again or paste it as plain text.";
    if (/[\u061c\u200e\u200f\u202a-\u202e\u2066-\u2069]/.test(s))
      return "This text has hidden characters that can change how it reads. Paste it as plain text.";
    return null;
  }
  const tidy = s =>
    String(s)
      .replace(/\r\n?/g, "\n")
      .replace(/^\s*\n/, "")
      .trimEnd();

  /* ---------- one session's queue ---------- */
  const fresh = () => ({
    on: false,
    why: "",
    tasks: [],
    phase: "idle",
    cur: 0,
    next: 1,
    cont: { on: false, text: DEFAULT_TEXT, sentFor: [], why: "" }, // later also: ses, kept, flying, held, confirmed, sent {at, text, unseen}
    lim: null,
    seen: {},
  });
  const waiting = s => s.tasks.filter(t => t.st === "waiting");
  const tooMuch = (s, text, but) =>
    s.tasks.reduce((n, t) => n + (t === but ? 0 : t.text.length), text.length) > MAX_ALL
      ? "The queue holds too much text. Remove old tasks first."
      : null;
  function add(s, text) {
    text = tidy(text);
    const p = textProblem(text) || tooMuch(s, text);
    if (p) return p;
    if (s.tasks.length >= MAX_TASKS) {
      const i = s.tasks.findIndex(t => t.st !== "waiting" && t.st !== "sending" && t.id !== s.cur);
      if (i < 0) return "The queue is full (" + MAX_TASKS + " tasks).";
      s.tasks.splice(i, 1);
    }
    s.tasks.push({ id: s.next++, text, st: "waiting" });
    return null;
  }
  function edit(s, id, text) {
    const t = s.tasks.find(x => x.id === id);
    if (!t || t.st !== "waiting") return "This task was already sent.";
    text = tidy(text);
    const p = textProblem(text) || tooMuch(s, text, t);
    if (p) return p;
    t.text = text;
    return null;
  }
  function remove(s, id) {
    const i = s.tasks.findIndex(x => x.id === id);
    if (i < 0 || s.tasks[i].st === "sending") return false;
    if (id === s.cur) {
      s.cur = 0;
      s.phase = "idle";
    }
    s.tasks.splice(i, 1);
    return true;
  }
  function move(s, id, d) {
    const w = waiting(s),
      i = w.findIndex(x => x.id === id),
      o = w[i + d];
    if (i < 0 || !o) return false;
    const a = s.tasks.indexOf(w[i]),
      b = s.tasks.indexOf(o);
    [s.tasks[a], s.tasks[b]] = [s.tasks[b], s.tasks[a]];
    return true;
  }
  function pause(s, why) {
    s.on = false;
    s.why = why || "you";
    s.seen = {};
  }
  function resume(s) {
    s.on = true;
    s.why = "";
    s.seen = {};
    s.phase = "idle";
    s.cur = 0;
    s.failAt = 0;
    s.restored = false;
  }
  function setCont(s, on, ended) {
    s.cont.on = !!on;
    s.cont.why = "";
    s.seen = {};
    s.cont.okEnded = !!ended;
    // the switch belongs to the run of the session that is on the screen at the next look
    s.cont.ses = "";
    s.cont.kept = null;
    s.cont.flying = false;
    s.cont.held = false;
  }
  // after a restart the user lets the switch go on with one click
  function release(s) {
    s.cont.held = false;
    s.seen = {};
  }
  // the text of a notice: how long it is, and both ends of it
  function ends(text) {
    const t = String(text).replace(/\s*\n\s*/g, " ⏎ "),
      n = text.length + " characters";
    return t.length <= 120 ? n + ": “" + t + "”" : n + ": “" + t.slice(0, 60) + "” … “" + t.slice(-60) + "”";
  }
  // saved on disk. After a restart of the window the queue waits for the user; "continue after the reset" stays on, but only for
  // the same run of the session (cont.ses), and everything on the screen is checked again before a text goes out
  function save(s) {
    const c = s.cont,
      cont = { on: c.on && !c.flying, text: c.text, sentFor: c.sentFor.slice(-10) };
    if (c.on && c.ses) cont.ses = c.ses;
    if (c.on && c.flying) cont.unsure = true; // being typed right now: after a crash it is not typed again
    if (cont.on) {
      const L = s.lim && s.lim.at !== null ? { key: s.lim.key, at: s.lim.at } : c.kept;
      if (L) cont.lim = L;
    }
    if (c.sent) cont.sent = c.sent;
    return { v: 1, on: s.on, tasks: s.tasks.map(t => ({ text: t.text, st: t.st })), cont };
  }
  function load(d) {
    const s = fresh();
    if (!d || typeof d !== "object") return s;
    for (const t of Array.isArray(d.tasks) ? d.tasks.slice(0, MAX_TASKS) : []) {
      if (!t || textProblem(t.text)) continue;
      s.tasks.push({ id: s.next++, text: t.text, st: ["waiting", "sent", "done"].includes(t.st) ? t.st : "unsure" });
    }
    if (waiting(s).length) {
      s.why = "restart";
      s.restored = true;
    } // the window shows these tasks in full until the user resumes
    const c = d.cont;
    if (c && typeof c === "object") {
      if (Array.isArray(c.sentFor)) s.cont.sentFor = c.sentFor.filter(x => typeof x === "string").slice(-10);
      const textOk = !textProblem(c.text);
      if (textOk) s.cont.text = c.text;
      if (c.sent && num(c.sent.at) !== null && !textProblem(c.sent.text)) {
        s.cont.sent = { at: c.sent.at, text: c.sent.text, unseen: !!c.sent.unseen };
        s.cont.why = "sent";
      }
      if (c.unsure === true) s.cont.why = "unsure";
      else if (c.on === true) {
        // without a known run of the session, or with a text that does not pass, it stays off
        if (textOk && typeof c.ses === "string" && c.ses) {
          s.cont.on = true;
          s.cont.held = true; // the file is not the user's click
          s.cont.why = "";
          s.cont.ses = c.ses;
          if (c.lim && typeof c.lim.key === "string" && num(c.lim.at) !== null)
            s.cont.kept = { key: c.lim.key, at: c.lim.at };
        } else s.cont.why = "restart";
      }
    }
    return s;
  }
  const empty = s =>
    !s.tasks.length && !s.cont.on && !s.cont.why && !s.cont.sent && !s.on && s.cont.text === DEFAULT_TEXT;
  const active = s => s.on || s.cont.on;

  // obs: read() + {ended, known, typing (the user's keys in the last seconds), quiet (ms without output), usage, agent, zone}
  function step(s, obs, now) {
    const out = { act: null, note: null },
      seen = s.seen;
    const gap = seen.last ? now - seen.last : 0;
    seen.last = now;
    if (gap > 60000 || gap < 0) {
      seen.ok = 0;
      seen.blind = seen.unclear = 0;
      if (seen.startAt) seen.startAt = now;
    } // the PC slept or the clock moved: look again first
    const stop = (why, note) => {
      pause(s, why);
      out.act = null;
      out.note = { kind: "ask", text: note };
      return out;
    };
    if (obs.ended) {
      const had = active(s);
      if (s.on && waiting(s).length) stop("ended", "The session has ended. The tasks that are left were not sent.");
      else s.on = false;
      if (s.cont.on) {
        s.cont.on = false;
        s.cont.why = "ended";
      }
      return had ? out : { act: null, note: null };
    }
    // obs.gone: the newest answer says no agent runs here any more
    if (s.cont.on && obs.gone) {
      s.cont.on = false;
      s.cont.why = "gone";
      s.cont.kept = null;
      out.note = { kind: "ask", text: "Continue after the reset is off: the agent no longer runs in this session." };
    }
    if (!obs.known) {
      seen.ok = 0;
      seen.blind = seen.blind || now;
      if (s.on && now - seen.blind > BLIND_MS)
        return stop("unclear", "Task queue paused: Chilli cannot read this session, or no agent runs in it.");
      return out;
    }
    seen.blind = 0;

    // obs.ses names the running session and its agent; "" = not known yet
    if (s.cont.on && obs.ses !== undefined) {
      if (obs.ses && !s.cont.ses) s.cont.ses = obs.ses;
      if (s.cont.held && obs.ses === s.cont.ses) s.cont.confirmed = true;
      if (obs.ses && obs.ses !== s.cont.ses) {
        s.cont.on = false;
        s.cont.why = "other";
        s.cont.kept = null;
        out.note = {
          kind: "ask",
          text: "Continue after the reset is off: another run or agent is in this session now.",
        };
        return out;
      }
    }

    /* the limit */
    if (obs.limit) {
      const key =
        obs.limit.kind +
        "|" +
        squash(obs.limit.text.replace(/\[retrying in[^\]]*\]|Continuing.*$|Automatic continue.*$/i, "")).slice(0, 120);
      if (!s.lim || s.lim.key !== key) s.lim = { key, kind: obs.limit.kind, seenAt: now, at: null, from: "" };
      if (s.lim.at === null) {
        const r = resetAt(obs.limit, obs.usage, obs.agent, s.lim.seenAt, obs.zone);
        if (r.at) {
          s.lim.at = r.at;
          s.lim.from = r.from;
        } else {
          // Codex and OpenCode give a bare time that cannot be read again once it is over: the time read before the restart
          // holds, for the very same message and not for long (a later limit may read the same)
          const K = s.cont.kept,
            A = AGENTS[obs.agent];
          if (K && A && !A.window && K.key === key && now - K.at < 5 * H) {
            s.lim.at = K.at;
            s.lim.from = "kept";
          }
        }
      }
      s.lim.builtin = obs.limit.builtin;
      s.lim.ended = obs.limit.ended;
      s.lim.over = obs.limit.over;
      s.lim.menu = obs.st === "asking";
      seen.nolim = 0;
    } else if (s.lim && obs.st !== "unclear") {
      seen.nolim = (seen.nolim || 0) + 1;
      if (seen.nolim >= 3) {
        s.lim = null;
        if (s.cont.why === "unknown") s.cont.why = "";
      }
    }

    const idle = obs.quiet >= IDLE_MS && !obs.typing && !obs.text;
    if (obs.st === "limit") {
      seen.unclear = 0;
      const L = s.lim;
      if (!s.cont.on && s.cont.why === "sent" && !L.builtin) {
        // it was sent once and is off now; still at the limit after two minutes = tell
        if (now - (s.cont.sentAt || 0) > 120000 && !seen.toldStill) {
          seen.toldStill = 1;
          out.note = {
            kind: "ask",
            text: "Chilli sent the continue text once, but the session is still at its limit.",
          };
          if (s.on) pause(s, "limit");
          s.seen.toldStill = 1;
        }
        seen.ok = 0;
        return out;
      }
      if (s.on && !s.cont.on && !L.builtin)
        return stop(
          "limit",
          "Task queue paused: the usage limit is reached." + (L.at ? "" : " The reset time is unknown."),
        );
      if (!s.cont.on || L.builtin) {
        seen.ok = 0;
        return out;
      } // the agent continues by itself: never send as well
      if (L.ended && /* the user cancelled the agent's own waiting after turning this on */ !s.cont.okEnded) {
        s.cont.on = false;
        s.cont.why = "cancelled";
        out.note = {
          kind: "ask",
          text: "The agent's own waiting was stopped, so Chilli will not continue this session either. Turn it on again if you want that.",
        };
        if (s.on) pause(s, "limit");
        return out;
      }
      if (!L.at) {
        // the status numbers may arrive a little later; then: unknown stays unknown
        if (s.cont.why !== "unknown" && now - L.seenAt > 60000) {
          s.cont.why = "unknown";
          out.note = {
            kind: "ask",
            text: "The usage limit is reached, but the reset time is unknown. Chilli will not continue by itself.",
          };
          if (s.on) pause(s, "limit");
        }
        return out;
      }
      const key = L.kind + ":" + Math.round(L.at / (10 * MIN));
      if (s.cont.sentFor.includes(key)) {
        // once per limit
        s.cont.on = false;
        s.cont.why = "sent";
        return out;
      }
      if (now < L.at + GRACE_MS) {
        seen.ok = 0;
        s.cont.why = "";
        return out;
      }
      if (s.cont.held) {
        seen.ok = 0;
        return out;
      }
      // a restored switch never goes by a screen whose run it could not name
      seen.ok = idle && (obs.ses === undefined || (obs.ses && obs.ses === s.cont.ses)) ? (seen.ok || 0) + 1 : 0;
      if (seen.ok < 3) return out;
      seen.ok = 0;
      out.act = { kind: "continue", key };
      return out;
    }
    if (obs.st === "asking" && obs.limit && s.cont.on && !seen.menu) {
      seen.menu = 1;
      out.note = {
        kind: "ask",
        text: "The agent shows its choices for the usage limit. Pick the one that waits and continues; Chilli never answers it for you.",
      };
      if (s.on) pause(s, "limit");
      return out;
    }
    if (!s.on) {
      seen.ok = 0;
      return out;
    }

    /* the queue */
    if (obs.st === "unclear") {
      seen.ok = 0;
      seen.unclear = seen.unclear || now;
      if (now - seen.unclear > UNCLEAR_MS)
        return stop("unclear", "Task queue paused: Chilli cannot tell what this session is doing.");
      return out;
    }
    seen.unclear = 0;
    if (obs.st === "working") {
      seen.ok = 0;
      if (s.phase === "running") seen.worked = 1;
      return out;
    }
    if (obs.st === "asking" || (obs.st === "question" && s.okAsk !== obs.para)) {
      // stopped until the user has answered; never answered from here
      seen.ok = 0;
      if (s.phase === "running" && obs.st === "question") seen.worked = 1;
      if (obs.st === "question" && obs.quiet < IDLE_MS) return out;
      if (!seen.asked) {
        seen.asked = 1;
        out.note = {
          kind: "ask",
          text:
            obs.st === "asking"
              ? "The session asks something. The next task waits until you have answered."
              : "The session ended with a question. The next task waits for you.",
        };
      }
      s.hold = obs.st;
      return out;
    }
    s.hold = "";
    seen.asked = 0;
    if (obs.st === "error" && obs.quiet >= IDLE_MS && s.okAsk !== obs.para)
      return stop("error", "Task queue paused: the session shows an error.");
    if (obs.st === "text" || !idle) {
      seen.ok = 0;
      return out;
    }
    seen.ok = (seen.ok || 0) + 1;
    if (s.phase === "running") {
      if (seen.sig !== undefined && obs.sig !== seen.sig) seen.changed = 1;
      if (!seen.worked && !seen.changed) {
        if (now - (seen.startAt || (seen.startAt = now)) > START_MS)
          return stop("unclear", "Task queue paused: Chilli cannot tell whether the last task started.");
        return out;
      }
      if (seen.ok < 2) return out;
      const t = s.tasks.find(x => x.id === s.cur);
      if (t) t.st = "done";
      s.phase = "idle";
      s.cur = 0;
      seen.ok = 0;
      seen.worked = seen.changed = 0;
      out.changed = true;
      if (!waiting(s).length) {
        s.on = false;
        s.why = "empty";
        out.note = { kind: "done", text: "All tasks were sent and the session is idle. Check the results." };
      }
      return out;
    }
    if (seen.ok < 2) return out;
    const n = waiting(s)[0];
    if (!n) {
      s.on = false;
      s.why = "empty";
      out.changed = true;
      return out;
    }
    seen.ok = 0;
    out.act = { kind: "task", id: n.id };
    return out;
  }
  // the send, in three marks: started (saved before anything is typed), then what came of it
  function sending(s, act, sig) {
    if (act.kind === "continue") {
      if (s.cont.held) return null;
      s.cont.sentFor.push(act.key);
      s.cont.flying = true;
      return (act.text = s.cont.text); // what was sent, also when the text is changed while it is typed
    }
    const t = s.tasks.find(x => x.id === act.id && x.st === "waiting");
    if (!t || !s.on) return null;
    t.st = "sending";
    s.phase = "sending";
    s.seen.sig = sig;
    return t.text;
  }
  // r: "ok" | "not" (nothing was typed) | "typed" (typed, Enter not pressed) | "?" (no answer)
  function sent(s, act, r, now, why) {
    if (act.kind === "continue") {
      s.cont.flying = false;
      if (r === "ok") {
        s.cont.sent = { at: now, text: act.text, unseen: true };
        s.cont.sentAt = now;
        s.cont.on = false;
        s.cont.why = "sent";
        return null;
      } // one tick of the user = one send
      if (r === "not") {
        s.cont.sentFor = s.cont.sentFor.filter(x => x !== act.key);
        return null;
      }
      s.cont.on = false;
      s.cont.why = "unsure";
      if (s.on) pause(s, "unsure");
      return { kind: "ask", text: "The continue text was typed but maybe not sent. Look at the session." };
    }
    const t = s.tasks.find(x => x.id === act.id);
    if (!t) return null;
    if (r === "ok") {
      t.st = "sent";
      s.phase = "running";
      s.cur = t.id;
      const sig = s.seen.sig;
      s.seen = { sig, startAt: now, last: now };
      s.okAsk = null;
      s.failAt = 0;
      return null;
    }
    s.phase = "idle";
    if (r === "not") {
      t.st = "waiting";
      s.failAt = s.failAt || now;
      if (s.on && now - s.failAt > RETRY_MS) {
        s.failAt = 0;
        pause(s, "refused");
        return {
          kind: "ask",
          text: "Task queue paused: the task could not be typed" + (why ? " (" + why + ")" : "") + ".",
        };
      }
      return null;
    }
    t.st = "unsure";
    pause(s, "unsure");
    return {
      kind: "ask",
      text:
        "A task was typed but maybe not sent" +
        (why ? " (" + why + ")" : "") +
        ". Look at the session, then resume the queue.",
    };
  }
  return {
    AGENTS,
    DEFAULT_TEXT,
    WHO_FRESH_MS,
    freshWho,
    release,
    ends,
    MAX_TASKS,
    MAX_TEXT,
    GRACE_MS,
    read,
    holdsTask,
    parseReset,
    resetAt,
    left,
    textProblem,
    fresh,
    waiting,
    add,
    edit,
    remove,
    move,
    pause,
    resume,
    setCont,
    save,
    load,
    empty,
    active,
    step,
    sending,
    sent,
  };
});
