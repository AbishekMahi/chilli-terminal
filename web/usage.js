// The meters in the status bar: context window and plan usage (Claude's own numbers), and the memory Chilli uses.
"use strict";
const fmtN = n => (n >= 1e6 ? (n / 1e6).toFixed(2) + "M" : n >= 1e3 ? Math.round(n / 1e3) + "k" : "" + n);
let LIMITS = null;
function parseStatus(raw) {
  try {
    const j = JSON.parse(raw),
      cw = j.context_window || {},
      cu = cw.current_usage || {};
    const used = (cu.input_tokens || 0) + (cu.cache_creation_input_tokens || 0) + (cu.cache_read_input_tokens || 0);
    return {
      exact: true,
      pct: Math.round(cw.used_percentage || 0),
      size: cw.context_window_size || 200000,
      used: used || cw.total_input_tokens || 0,
      input: cu.input_tokens || 0,
      cacheRead: cu.cache_read_input_tokens || 0,
      cacheWrite: cu.cache_creation_input_tokens || 0,
      output: cu.output_tokens || 0,
      model: (j.model && j.model.display_name) || "",
      cost: j.cost && j.cost.total_cost_usd,
      name: j.session_name || "",
      effort: j.effort && j.effort.level,
      five: j.rate_limits && j.rate_limits.five_hour,
      seven: j.rate_limits && j.rate_limits.seven_day,
    };
  } catch (e) {
    return null;
  }
}
function ctxInfo(u) {
  if (u.exact) return { pct: u.pct, size: u.size, used: u.used, est: false };
  const w =
      (CFG.claude && CFG.claude.contextWindow) ||
      (/1m/i.test(u.model) || u.input + u.cacheRead + u.cacheWrite > 200000 ? 1000000 : 200000),
    used = u.input + u.cacheRead + u.cacheWrite + u.output;
  return { pct: Math.min(100, Math.round((used / w) * 100)), size: w, used, est: true };
}
const lvl = p => (p >= 90 ? "hot" : p >= 70 ? "warn" : "");
function drawCtx() {
  $("#cChat").classList.toggle("none", !active);
  const c = $("#cCtx"),
    u = active && active.kind === "claude" ? active.usage : null;
  c.classList.toggle("none", !u);
  if (u) {
    const i = ctxInfo(u);
    c.querySelector(".bar i").style.width = i.pct + "%";
    c.querySelector(".tx").textContent = (i.est ? "≈ " : "") + i.pct + "%  " + fmtN(i.used) + " / " + fmtN(i.size);
    c.classList.toggle("warn", i.pct >= 60 && i.pct < 85);
    c.classList.toggle("hot", i.pct >= 85);
    c.title = i.est ? "How full the context window is (estimate)" : "How full the context window of this session is";
  }
  const l = $("#cLim"),
    L = LIMITS;
  const has = L && ((L.five && L.five.used_percentage != null) || (L.seven && L.seven.used_percentage != null));
  l.classList.toggle("none", !has);
  if (has) {
    const f = L.five ? Math.round(L.five.used_percentage) : null,
      s = L.seven ? Math.round(L.seven.used_percentage) : null;
    l.querySelector(".tx").textContent = [f !== null ? "5h " + f + "%" : "", s !== null ? "7d " + s + "%" : ""]
      .filter(Boolean)
      .join(" · ");
    // time until the reset, only from numbers the agent reported
    l.title =
      "Plan usage" +
      (L.five
        ? "\n5-hour limit: " + (f == null || isNaN(f) ? "unknown" : f + "% used") + ", " + resetIn(L.five.resets_at)
        : "") +
      (L.seven
        ? "\nWeekly limit: " + (s == null || isNaN(s) ? "unknown" : s + "% used") + ", " + resetIn(L.seven.resets_at)
        : "");
    const lw = f >= 90 ? L.five : s >= 90 ? L.seven : null;
    if (lw) l.querySelector(".tx").textContent += " · " + resetIn(lw.resets_at);
    l.classList.remove("warn", "hot");
    const m = Math.max(f || 0, s || 0);
    if (lvl(m)) l.classList.add(lvl(m));
  }
}
const mb = n => (n >= 1073741824 ? (n / 1073741824).toFixed(2) + " GB" : Math.round(n / 1048576) + " MB");
// In the background only the early warning is looked after; a hidden window asks nothing.
function pollMem() {
  if (document.hidden || scrolling()) return;
  const warn = store.get("memWarn", true);
  if (document.hasFocus()) J({ t: "mem", warn });
  else if (warn) J({ t: "memwatch" });
}
setInterval(pollMem, 5000);
setTimeout(pollMem, 2500);
function onMem(o) {
  const t = o.host + o.web + o.dmn;
  const c = $("#cMem");
  c.querySelector(".tx").textContent = mb(t);
  c.title = "Memory Chilli uses. Click for details";
}
/* Codex: its limits come from its own records (app/CodexUsage.cs). Asked only while such a session is open and the window
   is visible; what a record does not say is "unknown" */
let CODEX = null, // {reading} once an answer came; reading null = no numbers found
  codexAsked = 0;
const CODEX_EVERY_MS = 30000;
const codexOpen = () => tabs.some(t => !t.ended && !t.machine && t.agentExe === "codex.exe");
function codexPart(w) {
  const over = w && w.resets > 0 && w.resets * 1000 <= Date.now();
  return w && typeof w.used === "number" && !over ? Math.round(w.used) : null;
}
const codexWords = p => (p === null ? "unknown" : p + "%");
function drawCodex() {
  const l = $("#cCodex"),
    on = !!CODEX && codexOpen();
  l.classList.toggle("none", !on);
  if (!on) return;
  const R = CODEX.reading || {},
    f = codexPart(R.five),
    s = codexPart(R.week);
  l.querySelector(".tx").textContent =
    f === null && s === null ? "Codex unknown" : "Codex 5h " + codexWords(f) + " · 7d " + codexWords(s);
  l.title =
    "Codex plan usage" +
    "\n5-hour limit: " +
    codexWords(f) +
    (f === null ? "" : " used, " + resetIn(R.five.resets)) +
    "\nWeekly limit: " +
    codexWords(s) +
    (s === null ? "" : " used, " + resetIn(R.week.resets));
  l.classList.remove("warn", "hot");
  const m = Math.max(f || 0, s || 0);
  if (lvl(m)) l.classList.add(lvl(m));
}
function pollCodex() {
  if (!codexOpen()) {
    CODEX = null;
    codexAsked = 0;
  } else if (document.visibilityState === "visible" && Date.now() - codexAsked >= CODEX_EVERY_MS) {
    codexAsked = Date.now();
    J({ t: "codexUsage" });
  }
  drawCodex();
}
setInterval(pollCodex, 5000);
function onCodexUsage(o) {
  CODEX = { reading: o.reading || null };
  drawCodex();
  if ($("#pop").classList.contains("on")) drawPop();
}
function pollUsage() {
  if (!active || active.kind !== "claude" || !document.hasFocus() || scrolling()) return;
  J({ t: "usage", id: active.id, cwd: active.cwd, ttl: active.title || "" });
}
setInterval(pollUsage, 5000);
function onUsage(o) {
  const t = byId[o.id];
  if (!t) return;
  if (o.exact) {
    const u = parseStatus(o.status);
    if (u) {
      u.updated = o.updated;
      if (u.name && !t.custom && t.title !== u.name) {
        t.title = u.name;
        refreshTab(t, true);
      }
      t.usage = u;
      if (u.five || u.seven) LIMITS = { five: u.five, seven: u.seven };
    }
  } else t.usage = o.ok ? o : null;
  if (t === active || LIMITS) drawCtx();
  if ($("#pop").classList.contains("on")) drawPop();
}
function resetIn(ts) {
  if (!(ts > 0)) return "reset time unknown";
  const ms = ts * 1000 - Date.now();
  if (ms <= 0) return "reset time is over, new numbers come with the next reply";
  const m = Math.round(ms / 60000);
  if (m < 60) return "resets in " + m + "m";
  if (m < 1440) return "resets in " + Math.floor(m / 60) + "h " + (m % 60) + "m";
  return (
    "resets " +
    new Date(ts * 1000).toLocaleDateString(undefined, { weekday: "short" }) +
    " " +
    new Date(ts * 1000).toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit" })
  );
}
function drawPop() {
  const p = $("#pop");
  p.textContent = "";
  const u = active && active.kind === "claude" ? active.usage : null;
  const sec = t => {
    const h = document.createElement("h4");
    h.textContent = t;
    p.appendChild(h);
  };
  const bar = pct => {
    const b = document.createElement("div");
    b.className = "big";
    const i = document.createElement("i");
    i.style.width = Math.min(100, pct) + "%";
    i.style.background = pct >= 90 ? "var(--bad)" : pct >= 70 ? "var(--work)" : "var(--ok)";
    b.appendChild(i);
    p.appendChild(b);
  };
  const kv = (a, b) => {
    const r = document.createElement("div");
    r.className = "kv";
    const x = document.createElement("span");
    x.textContent = a;
    const y = document.createElement("span");
    y.textContent = b;
    r.append(x, y);
    p.appendChild(r);
  };
  if (LIMITS && (LIMITS.five || LIMITS.seven)) {
    sec("Plan usage");
    if (LIMITS.five) {
      const v = Math.round(LIMITS.five.used_percentage);
      kv("5-hour limit, " + resetIn(LIMITS.five.resets_at), v + "% used");
      bar(v);
    }
    if (LIMITS.seven) {
      const v = Math.round(LIMITS.seven.used_percentage);
      kv("Weekly limit, " + resetIn(LIMITS.seven.resets_at), v + "% used");
      bar(v);
    }
  }
  if (CODEX && codexOpen()) {
    sec("Codex plan usage");
    const R = CODEX.reading || {};
    for (const [name, w] of [
      ["5-hour limit", R.five],
      ["Weekly limit", R.week],
    ]) {
      const v = codexPart(w);
      kv(name + (v === null ? "" : ", " + resetIn(w.resets)), v === null ? "unknown" : v + "% used");
      if (v !== null) bar(v);
    }
    const n = document.createElement("div");
    n.className = "note";
    n.style.padding = "4px 0";
    n.textContent = R.at
      ? "From the newest Codex record on this computer, written " +
        new Date(R.at * 1000).toLocaleString(undefined, { weekday: "short", hour: "2-digit", minute: "2-digit" }) +
        "."
      : "From the newest Codex record on this computer, if there is one.";
    p.appendChild(n);
  }
  if (u) {
    const i = ctxInfo(u);
    const h2 = document.createElement("h4");
    h2.textContent = "Context window" + (i.est ? " (estimate)" : "");
    h2.style.marginTop = "12px";
    p.appendChild(h2);
    bar(i.pct);
    kv("Used", i.pct + "%  (" + i.used.toLocaleString() + " of " + i.size.toLocaleString() + ")");
    kv("Left", Math.max(0, i.size - i.used).toLocaleString() + " tokens");
    kv("Model", (u.model || "?") + (u.effort ? " · " + u.effort : ""));
    if (u.cost != null) kv("Session cost", "$" + Number(u.cost).toFixed(2));
    kv("Updated", u.updated || "");
  }
  if (!LIMITS && !u && !(CODEX && codexOpen())) {
    const n = document.createElement("div");
    n.className = "note";
    n.style.padding = "4px 0";
    n.textContent = "The numbers appear after the first reply in a Claude session.";
    p.appendChild(n);
  }
  if ((u && u.exact === undefined) || (u && !u.exact)) {
    const n = document.createElement("div");
    n.className = "note";
    n.style.padding = "8px 0 0";
    n.textContent =
      "This is an estimate. Sessions you start with + or a launcher show the exact numbers and your plan limits.";
    p.appendChild(n);
  }
  if (!active || active.kind !== "claude") return; // these are commands of Claude Code
  const acts = document.createElement("div");
  acts.className = "acts";
  for (const [l, tx] of [
    ["/context", "/context\r"],
    ["/usage", "/usage\r"],
    ["/cost", "/cost\r"],
    ["/compact", "/compact\r"],
  ]) {
    const b = document.createElement("button");
    b.className = "pill";
    b.textContent = l;
    b.title = "Send " + l + " to this session";
    b.onclick = () => {
      $("#pop").classList.remove("on");
      send(tx);
    };
    acts.appendChild(b);
  }
  p.appendChild(acts);
}
function openPop(e) {
  e.stopPropagation();
  const p = $("#pop");
  if (p.classList.contains("on")) {
    p.classList.remove("on");
    return;
  }
  pollUsage();
  drawPop();
  const r = e.currentTarget.getBoundingClientRect();
  p.style.bottom = innerHeight - r.top + 8 + "px";
  p.style.top = "";
  p.style.left = "0px";
  p.classList.add("on");
  p.style.left = Math.max(8, Math.min(r.left, innerWidth - p.offsetWidth - 8)) + "px";
}
$("#cCtx").onclick = openPop;
$("#cLim").onclick = openPop;
$("#cCodex").onclick = openPop;
document.addEventListener("click", e => {
  if (!e.target.closest("#pop")) $("#pop").classList.remove("on");
});
