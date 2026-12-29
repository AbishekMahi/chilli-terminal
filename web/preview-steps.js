// What agents do in the browser, for the foot of the preview: the step now, the last ones in a menu, Pause, and the message
// when an agent hands the page to the user. The window sends the words (app/PreviewSteps.cs); who has the page is known
// there too (app/PreviewHold.cs). preview.js calls this.
(() => {
  "use strict";
  const KEPT = 30,
    LIVE_MS = 5000, // so long after a step it still counts as working
    NAMES = { codex: "Codex", opencode: "OpenCode", gemini: "Gemini" };
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt !== undefined) e.textContent = txt;
    return e;
  };
  const sets = new Map(); // by session: {list, live: until when, hold, risk, fill}
  const of = sid => {
    let s = sets.get(sid);
    if (!s) sets.set(sid, (s = { list: [], live: 0, hold: null, risk: null, fill: null }));
    return s;
  };
  let els = null,
    timer = 0,
    ctx = null;

  // The name of the agent in a session, for its cursor too.
  function who(t) {
    if (!t) return "AI";
    if (t.kind === "claude") return "Claude";
    const exe = (t.agentExe || "").replace(/\.exe$/i, "").toLowerCase();
    return NAMES[exe] || (exe === "claude" ? "Claude" : exe ? exe[0].toUpperCase() + exe.slice(1, 20) : "AI");
  }

  // The strong colour of the theme as #rrggbb, as dark or light as it must be: white words on it can be read (4.5 : 1), and it
  // is seen on white and on black pages (3 : 1).
  const DARK = 0.13,
    LIGHT = 0.18;
  function solid(rgb) {
    let [r, g, b] = rgb.map(v => (v / 255 <= 0.04045 ? v / 255 / 12.92 : ((v / 255 + 0.055) / 1.055) ** 2.4));
    const bright = 0.2126 * r + 0.7152 * g + 0.0722 * b;
    if (bright > LIGHT) [r, g, b] = [r, g, b].map(v => (v * LIGHT) / bright);
    else if (bright < DARK) [r, g, b] = [r, g, b].map(v => v + ((DARK - bright) / (1 - bright)) * (1 - v));
    const out = v => Math.round(255 * (v <= 0.0031308 ? v * 12.92 : 1.055 * v ** (1 / 2.4) - 0.055));
    return "#" + [r, g, b].map(v => out(v).toString(16).padStart(2, "0")).join("");
  }
  let probe = null,
    was = "",
    hex = "";
  function accent() {
    const css = getComputedStyle(document.documentElement),
      now = (css.getPropertyValue("--accent2") || css.getPropertyValue("--accent")).trim();
    if (now === was) return hex;
    was = now;
    // a theme may write its colours in any way, so the browser reads them
    probe = probe || document.createElement("canvas").getContext("2d", { willReadFrequently: true });
    probe.fillStyle = "#e5482f";
    probe.fillStyle = now;
    probe.fillRect(0, 0, 1, 1);
    return (hex = solid([...probe.getImageData(0, 0, 1, 1).data].slice(0, 3)));
  }
  const cursorOn = () => store.get("preview.cursor", true) !== false;
  const asksFirst = () => store.get("preview.ask", true) !== false;

  function mount(foot, c) {
    ctx = c;
    const now = mk("button", "pvnow");
    now.title = "What the agent did in this browser";
    els = { now, say: mk("span", "t"), stop: mk("button", "pvpause", "Pause") };
    now.append(mk("i"), els.say);
    els.now.onclick = e =>
      ctx.menu(e, add => {
        const { list } = of(ctx.sid());
        for (const x of list.slice(-12)) {
          const d = add(x.say, () => {});
          d.classList.add("pvstepline");
          d.append(mk("span", "when", new Date(x.at).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })));
        }
        add.line();
        add("Turn access off", () => ctx.off());
      });
    els.stop.title = "Agents wait until you click Continue";
    els.stop.onclick = () => hold(true);
    foot.append(els.now, els.stop);
  }

  function hold(on, done) {
    J({ t: "preview", op: "agentHold", sid: ctx.sid(), on, done: !!done });
  }

  // True while the step is shown in place of the sign "Agents can use this browser".
  function draw(may) {
    if (!els) return false;
    clearTimeout(timer);
    const s = of(ctx.sid()),
      left = s.live - Date.now(),
      live = may && !s.hold && left > 0 && s.list.length > 0;
    els.now.hidden = !(may && s.list.length) || !!s.hold;
    els.now.classList.toggle("live", live);
    els.stop.hidden = !live;
    if (s.list.length) {
      const text = live ? who(byId[ctx.sid()]) + ": " + s.list[s.list.length - 1].say : "Last steps";
      if (els.say.textContent !== text) els.say.textContent = text;
      els.now.title = live ? text : "What the agent did in this browser";
    }
    if (live) timer = setTimeout(() => ctx.draw(), left + 50);
    return live;
  }

  const answerRisk = (sid, risk, what) => J({ t: "preview", op: "agentRisk", sid, id: risk.id, what });
  const riskButtons = (sid, risk) => [
    ["Allow once", () => answerRisk(sid, risk, "yes")],
    ["Don't allow", () => answerRisk(sid, risk, "no")],
    ["Allow all on this site", () => answerRisk(sid, risk, "site")],
  ];

  // The line above the page while the user has it, or while an agent waits for a yes.
  function banner() {
    const sid = ctx.sid(),
      { hold: h, risk, fill } = of(sid);
    const name = who(byId[sid]);
    if (!h && risk) return { kind: "hand", text: name + " " + risk.text, btns: riskButtons(sid, risk) };
    if (!h) return null;
    const ask = item => J({ t: "preview", op: "agentFill", sid, item: item || "" });
    return h.byUser
      ? {
          kind: "hand",
          text: "You have the page. " + name + " waits and does not see it.",
          btns: [["Continue", () => hold(false, true)]],
        }
      : {
          kind: "hand",
          text: name + " needs you: " + h.text + (fill && fill.say ? " " + fill.say : ""),
          btns: [
            ["Done", () => hold(false, true)],
            ...((fill && fill.pick) || []).map(x => [cleanText(x.name, 60) || "Sign-in", () => ask(x.id)]),
            ...(h.fill && !(fill && fill.pick) ? [["Fill from 1Password", () => ask()]] : []),
            ["Not now", () => hold(false, false)],
          ],
        };
  }

  function setHold(sid, h) {
    const s = of(sid),
      key = "pv-hold-" + sid,
      t = byId[sid],
      fresh = h && !h.byUser && !(s.hold && s.hold.text === h.text);
    s.hold = h || null;
    if (!h || fresh) s.fill = null;
    if (!window.NeedsYou) return;
    if (!h || h.byUser) return NeedsYou.drop(key);
    if (!fresh || !t) return;
    NeedsYou.put({
      key,
      open: sid,
      title: who(t) + " needs you in the browser",
      where: "Session " + sid + " · " + tabTitle(t),
      text: h.text,
      buttons: [
        {
          label: "Open the page",
          main: true,
          fn: () => {
            NeedsYou.drop(key);
            if (active !== t) activate(t);
            openPreview("", { still: true });
          },
        },
      ],
    });
  }

  function setRisk(sid, risk) {
    const s = of(sid),
      t = byId[sid],
      key = "pv-risk-" + sid,
      fresh = risk && !(s.risk && s.risk.id === risk.id);
    s.risk = risk ? { id: risk.id, text: cleanText(risk.text, 300) } : null;
    if (!window.NeedsYou) return;
    if (!risk) return NeedsYou.drop(key);
    if (!fresh || !t) return;
    NeedsYou.put({
      key,
      open: sid,
      title: who(t) + " asks you first",
      where: "Session " + sid + " · " + tabTitle(t),
      text: who(t) + " " + s.risk.text,
      buttons: riskButtons(sid, s.risk).map(([label, fn], i) => ({ label, main: i === 0, fn })),
    });
  }

  window.PvSteps = {
    who,
    accent,
    solid,
    cursorOn,
    mount,
    draw,
    banner,
    asksFirst,
    setHold,
    setRisk,
    setFill(sid, o) {
      of(sid).fill = { say: cleanText(o.say, 300), pick: Array.isArray(o.pick) ? o.pick.slice(0, 8) : null };
    },
    step(sid, say) {
      const s = of(sid);
      s.list.push({ say: cleanText(say, 160), at: Date.now() });
      if (s.list.length > KEPT) s.list.shift();
      s.live = Date.now() + LIVE_MS;
    },
    // a call has ended: it counts as working for a moment more
    end(sid) {
      const s = of(sid);
      if (s.list.length) s.live = Date.now() + LIVE_MS;
    },
    gone(sid) {
      sets.delete(sid);
      if (window.NeedsYou) for (const k of ["pv-hold-", "pv-risk-"]) NeedsYou.drop(k + sid);
    },
  };
})();
