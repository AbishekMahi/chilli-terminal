// Telling the user something: the short message at the bottom (toast) and the list behind the bell.
"use strict";
// kind: "err", "ok" or "" (accent colour), guessed from the text when not given. A click closes it, the mouse over it keeps it.
const toastKind = t =>
  /\b(not saved|not started|cannot|can't|could not|failed|refus|error|denied|blocked|only plain|no such|untrusted|too old|not allowed)/i.test(
    t,
  )
    ? "err"
    : /^(saved|copied|restored|reconnected|connected|opened|done|chilli's background part restarted)|: on$/i.test(t)
      ? "ok"
      : "";
const toast = (t, kind) => {
  const e = $("#toast");
  e.textContent = cleanText(t, 500);
  e.className = ((kind != null ? kind : toastKind(String(t))) + " on").trim();
  clearTimeout(toast.t);
  const hide = () => e.classList.remove("on");
  e.onclick = hide;
  e.onmouseenter = () => clearTimeout(toast.t);
  e.onmouseleave = () => {
    toast.t = setTimeout(hide, 2000);
  };
  toast.t = setTimeout(hide, 4000);
};
const NOTIFS = [];
let unread = 0;
const toastOn = () => store.get("toast", CFG.notify ? CFG.notify.toast !== false : true);
const NOISE =
  /new task\?|\/clear|\/compact|tokens|shift\+tab|auto mode|esc to|ctrl\+|\? for shortcuts|recap:|(Brewed|Saut|Churned|Cooked|Baked|Worked|Cogitated)\w* for|^\W*$|[─│╭╰]/i;
function lastLine(t) {
  try {
    const b = t.term.buffer.active,
      L = [];
    for (let i = b.length - 1; i >= Math.max(0, b.length - 80); i--) {
      const l = b.getLine(i);
      if (l) L.push(l.translateToString(true).trim());
    }
    const r = L.find(x => /^[●•]/.test(x) && x.length > 4);
    // Claude's last reply line
    if (r) return r.replace(/^[●•]\s*/, "").slice(0, 160);
    const o = L.find(x => x.length > 8 && /[A-Za-z]/.test(x) && !NOISE.test(x));
    if (o) return o.slice(0, 160);
  } catch (e) {
    // the screen cannot be read: an alert without text
  }
  return "";
}
// session id and kind -> {at, text}, so that the same alert does not come again and again
const LASTN = {};
const forgetAlerts = id => ["ask", "done", "exit"].forEach(kind => delete LASTN[id + ":" + kind]);
function notify(kind, t, text, force) {
  text = cleanText(text, 300);
  const id = t ? t.id : 0,
    now = Date.now(),
    key = id + ":" + kind,
    prev = LASTN[key],
    norm = (text || "").replace(/[0-9\s]+/g, " ").trim();
  // the same alert of the same session: once in 5 minutes, a question once in 2 minutes unless it is another one
  if (!force) {
    if (prev && now - prev.at < (kind === "ask" ? 120000 : 300000) && (kind !== "ask" || prev.text === norm)) return;
    const ask = LASTN[id + ":ask"];
    // "finished" right after "needs you" is the same moment
    if (kind === "done" && ask && now - ask.at < 30000) return;
    // the user is looking at it
    if (kind === "done" && t === active && document.hasFocus()) return;
  }
  LASTN[key] = { at: now, text: norm };
  const title =
    kind === "done"
      ? tabTitle(t) + " finished"
      : kind === "ask"
        ? tabTitle(t) + " needs you"
        : kind === "exit"
          ? tabTitle(t) + " exited"
          : "Chilli";
  // questions are in the "Needs you" list, the bell keeps finished and ended sessions
  if (kind !== "ask" || !window.NeedsYou) {
    const same = NOTIFS.findIndex(n => n.id === id && n.kind === kind && n.un);
    if (same >= 0) {
      const n = NOTIFS.splice(same, 1)[0];
      n.at = now;
      n.text = text || n.text;
      n.n = (n.n || 1) + 1;
      NOTIFS.unshift(n);
    } else {
      NOTIFS.unshift({ kind, id, title, text: text || "", at: now, un: true, n: 1 });
      if (NOTIFS.length > 40) {
        const g = NOTIFS.pop();
        if (g && g.un) unread = Math.max(0, unread - 1);
      }
      unread++;
    }
    drawBell();
  }
  if (force || (toastOn() && (!document.hasFocus() || t !== active)))
    J({ t: "notify", id, title, text: text || short(t && t.cwd) });
  if ($("#np").classList.contains("on")) drawNP();
}
function drawBell() {
  const b = $("#bBell");
  let g = b.querySelector(".bdg");
  if (!g) {
    g = document.createElement("span");
    g.className = "bdg";
    b.appendChild(g);
  }
  b.classList.toggle("has", unread > 0);
  g.textContent = unread > 99 ? "99+" : unread;
}
function ago(ms) {
  const s = Math.round((Date.now() - ms) / 1000);
  return s < 60 ? "now" : s < 3600 ? Math.floor(s / 60) + "m" : Math.floor(s / 3600) + "h";
}
function drawNP() {
  const p = $("#np");
  p.textContent = "";
  const h = document.createElement("div");
  h.className = "nh";
  const a = document.createElement("span");
  a.textContent = "Notifications";
  const r = document.createElement("span");
  const tg = document.createElement("button");
  tg.textContent = "Desktop pop-ups: " + (toastOn() ? "on" : "off");
  tg.title = osT("Windows pop-up when a background session finishes or needs you");
  tg.onclick = () => {
    store.set("toast", !toastOn());
    drawNP();
  };
  const cl = document.createElement("button");
  cl.textContent = "Clear";
  cl.onclick = () => {
    NOTIFS.length = 0;
    unread = 0;
    drawBell();
    drawNP();
  };
  r.append(tg, cl);
  h.append(a, r);
  p.appendChild(h);
  if (!NOTIFS.length) {
    const n = document.createElement("div");
    n.className = "note";
    n.textContent = 'Nothing yet. Finished and ended sessions are listed here. Questions are in "Needs you".';
    p.appendChild(n);
  }
  for (const n of NOTIFS) {
    const d = document.createElement("div");
    d.className = "ni " + n.kind + (n.un ? " un" : "");
    const i = document.createElement("i");
    const bx = document.createElement("div");
    const tt = document.createElement("div");
    tt.className = "tt";
    tt.textContent = n.title + (n.n > 1 ? "  ×" + n.n : "");
    const ss = document.createElement("div");
    ss.className = "ss";
    ss.textContent = n.text;
    bx.append(tt, ss);
    const tm = document.createElement("time");
    tm.textContent = ago(n.at);
    d.append(i, bx, tm);
    d.onclick = () => {
      const t = byId[n.id];
      $("#np").classList.remove("on");
      if (t) activate(t);
    };
    p.appendChild(d);
  }
}
$("#bBell").onclick = e => {
  e.stopPropagation();
  const p = $("#np");
  if (p.classList.contains("on")) {
    p.classList.remove("on");
    return;
  }
  drawNP();
  p.classList.add("on");
  NOTIFS.forEach(n => (n.un = false));
  unread = 0;
  drawBell();
};
document.addEventListener("click", e => {
  if (!e.target.closest("#np")) $("#np").classList.remove("on");
});
