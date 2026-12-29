// The cursor of an AI in the page of the preview: it glides to the place, presses, grabs, types and scrolls, with the name
// Chilli beside it and a glowing frame while it works, in the colour of the user's theme. Only for the eye: it takes no click,
// and the page cannot reach it. app/PreviewCursor.cs runs this in a script world of its own. Styles are set one by one,
// because the rules of a website (CSP) forbid style sheets and HTML text from others.
(() => {
  "use strict";
  if (globalThis.chilliCursor) return;
  const NS = "http://www.w3.org/2000/svg",
    AWAY_MS = 45000, // an agent also thinks between two steps
    // Windows says this for everyone who turned its animations off. The way to the place is still shown, but plainly.
    calm = () => matchMedia("(prefers-reduced-motion: reduce)").matches;
  // The drawing in 24 x 24, and the point of it that touches the page.
  const SHAPES = {
    arrow: {
      d: "M4.6 3.2 L20.2 9.5 C21.3 10 21.2 11.5 20.1 11.8 L13.9 13.7 L11.4 19.8 C10.9 20.9 9.4 20.9 9 19.7 L3.1 4.8 C2.7 3.8 3.6 2.8 4.6 3.2 Z",
      at: [3.2, 3.2],
    },
    grab: {
      d: "M7 11.2 a1.7 1.7 0 0 1 3.2 -1 a1.7 1.7 0 0 1 3.3 -.2 a1.7 1.7 0 0 1 3.2 .6 a1.6 1.6 0 0 1 2.9 1 V15 a6 6 0 0 1 -6 6 h-1.4 a6 6 0 0 1 -5.4 -3.6 L5 13.9 a1.5 1.5 0 0 1 2 -1.9 Z",
      at: [12, 13],
    },
    text: {
      d: "M8.6 3 h2.2 l1.2 .8 l1.2 -.8 h2.2 v2 h-1.6 l-.8 .7 v12.6 l.8 .7 h1.6 v2 h-2.2 l-1.2 -.8 l-1.2 .8 h-2.2 v-2 h1.6 l.8 -.7 V5.7 l-.8 -.7 h-1.6 Z",
      at: [12, 12],
    },
    scroll: { d: "M12 2.5 L17 8.3 H7 Z M12 21.5 L7 15.7 H17 Z M12 10 a2 2 0 1 1 0 4 a2 2 0 1 1 0 -4 Z", at: [12, 12] },
  };
  // the chilli of the logo in its own colours, thicker where it is thin, because it is drawn small
  const CHILLI = [
    [
      "M3.4 24.9C9.6 24.4 16 21 19.6 15.2C21.4 12.6 25.8 12.8 27 15.8C28 20.6 24.4 25.4 19.2 26.8C13.6 28.2 8 27.3 3.4 24.9Z",
      "#e5321f",
      1.6,
    ],
    [
      "M18.8 15.6C19.8 12.8 23.2 11.4 26 12.4C27.8 13.2 28.4 15.2 27.6 17C26.4 15.6 24.8 15.2 23.4 15.6C22.2 14.8 20.4 14.8 18.8 15.6Z",
      "#3f9a2f",
      1.6,
    ],
    ["M24.6 12.4C25.6 10.2 25.4 8.2 24 6.9", "none", 2.6],
  ];
  // "important" also wins over an animation, so what is moved or faded goes without it
  const css = (e, all) => {
    for (const k in all) e.style.setProperty(k, String(all[k]), /^(transform|opacity)$/.test(k) ? "" : "important");
    return e;
  };
  const box = (up, all) => {
    const e = document.createElement("div");
    css(e, all);
    up.appendChild(e);
    return e;
  };
  const drawing = (size, view, d, all) => {
    const svg = document.createElementNS(NS, "svg"),
      p = document.createElementNS(NS, "path");
    svg.setAttribute("viewBox", view);
    css(svg, { width: size + "px", height: size + "px", display: "block", flex: "none", overflow: "visible" });
    p.setAttribute("d", d);
    css(p, { "stroke-linejoin": "round", "stroke-linecap": "round", ...all });
    svg.appendChild(p);
    return svg;
  };
  const chilli = () => {
    const disc = document.createElement("div"),
      svg = drawing(14, "1 4.5 29 25", "", {});
    css(disc, {
      display: "flex",
      "align-items": "center",
      "justify-content": "center",
      flex: "none",
      width: "18px",
      height: "18px",
      "border-radius": "50%",
      background: "#fff",
    });
    svg.replaceChildren(
      ...CHILLI.map(([d, fill, thick]) => {
        const p = document.createElementNS(NS, "path");
        p.setAttribute("d", d);
        return css(p, {
          fill,
          stroke: fill === "none" ? "#3f9a2f" : fill,
          "stroke-width": thick,
          "stroke-linejoin": "round",
          "stroke-linecap": "round",
        });
      }),
    );
    disc.appendChild(svg);
    return disc;
  };
  let host = null,
    frame,
    glow,
    breath = null,
    out = 0,
    mark,
    pic,
    tag,
    words,
    rings,
    kind = "",
    colour = "#cf3f29",
    at = null,
    hidden = false,
    walk = null;

  function build() {
    host = document.createElement("div");
    host.setAttribute("aria-hidden", "true");
    css(host, {
      all: "initial",
      position: "fixed",
      inset: "0",
      width: "100%",
      height: "100%",
      margin: "0",
      padding: "0",
      border: "0",
      background: "transparent",
      overflow: "hidden",
      display: "block",
      "pointer-events": "none",
      "z-index": "2147483647",
    });
    const root = host.attachShadow({ mode: "closed" });
    frame = box(root, { position: "absolute", inset: "0", opacity: "0", transition: "opacity .3s ease" });
    glow = box(frame, { position: "absolute", inset: "0" });
    rings = box(root, { position: "absolute", inset: "0" });
    mark = box(root, {
      position: "absolute",
      left: "0",
      top: "0",
      width: "24px",
      height: "24px",
      opacity: "0",
      transition: "opacity .2s ease",
      "will-change": "transform",
    });
    pic = box(mark, { position: "absolute", inset: "0", filter: "drop-shadow(0 1px 2px rgba(0, 0, 0, .35))" });
    tag = box(mark, {
      position: "absolute",
      display: "flex",
      "align-items": "center",
      gap: "6px",
      "max-width": "260px",
      height: "24px",
      "box-sizing": "border-box",
      padding: "0 10px 0 3px",
      "border-radius": "12px",
      font: "600 12px/24px Inter, system-ui, -apple-system, 'Segoe UI', sans-serif",
      "box-shadow": "0 2px 6px rgba(0, 0, 0, .22)",
    });
  }

  // White words can be read on every colour that comes (web/preview-steps.js).
  function paint(name) {
    if (/^#[0-9a-f]{6}$/i.test(name || "")) colour = name;
    css(frame, { "box-shadow": `inset 0 0 0 2px ${colour}` });
    css(glow, { "box-shadow": `inset 0 0 14px ${colour}b3, inset 0 0 44px ${colour}73` });
    css(tag, { background: colour, color: "#fff" });
    words = box(tag, { overflow: "hidden", "text-overflow": "ellipsis", "white-space": "nowrap" });
    tag.replaceChildren(chilli(), words);
    kind = "";
  }

  // Always the last and highest thing of the page, also above its dialogs.
  function raise() {
    if (!host.isConnected) document.documentElement.appendChild(host);
    if (!host.showPopover) return;
    try {
      host.popover = "manual";
      if (host.matches(":popover-open")) {
        if (!document.querySelector(":modal")) return;
        host.hidePopover();
      }
      host.showPopover();
    } catch {
      // a page in the middle of a change: the z-index is left
    }
  }

  function shape(name) {
    const s = SHAPES[name] || SHAPES.arrow;
    if (kind === name) return s;
    kind = name;
    pic.replaceChildren(
      drawing(24, "0 0 24 24", s.d, { fill: colour, stroke: "#fff", "stroke-width": "1.5", "paint-order": "stroke" }),
    );
    return s;
  }

  const spot = (p, s) => `translate(${p[0] - s.at[0]}px, ${p[1] - s.at[1]}px)`;

  function rest() {
    css(frame, { opacity: "0" });
    css(mark, { opacity: "0" });
    if (breath) breath.cancel();
    breath = null;
  }
  function awake() {
    clearTimeout(out);
    out = setTimeout(rest, AWAY_MS);
    css(frame, { opacity: "1" });
    // only the strength changes, which costs the page nothing to draw
    if (!breath && !calm())
      breath = glow.animate([{ opacity: 1 }, { opacity: 0.45 }], {
        duration: 1600,
        direction: "alternate",
        iterations: Infinity,
        easing: "ease-in-out",
      });
  }

  function label(o) {
    const now = [o.who, o.say].filter(Boolean).join(": ");
    if (now) words.textContent = now;
    // it stays inside the page, also on one as narrow as a phone
    const x = at ? at[0] : 0,
      y = at ? at[1] : 0;
    const room = document.documentElement.clientWidth || innerWidth;
    css(tag, { width: "max-content", "max-width": Math.min(260, room - 16) + "px" });
    css(tag, { left: Math.max(8 - x, Math.min(18, room - 8 - tag.offsetWidth - x)) + "px" });
    css(tag, { top: y > innerHeight - 60 ? "-22px" : "20px" });
  }

  // Like a hand: slow at the start and the end, faster on a long way, in a light bow, and on a long way a little too far and
  // back. given = the time of a drag, where the mouse of the page goes straight.
  function glide(to, s, given) {
    const from = at || middle(),
      dx = to[0] - from[0],
      dy = to[1] - from[1],
      way = Math.hypot(dx, dy);
    at = to;
    if (walk) walk.cancel();
    walk = null;
    css(mark, { transform: spot(to, s), opacity: "1" });
    if (way < 3 || document.hidden) return 0; // nobody sees it, and the clock of a hidden page is slow
    const ms = given || Math.min(950, 320 + way * 0.7),
      plain = !!given || calm(),
      bow = plain ? 0 : Math.min(60, way * 0.14) * (dx < 0 ? -1 : 1),
      over = plain || way < 160 ? 0 : Math.min(7, way * 0.015),
      steps = [];
    for (let i = 0; i <= 30; i++) {
      const t = i / 30,
        // the speed of a hand (minimum jerk); a drag goes evenly
        k = given ? t : t * t * t * (10 - 15 * t + 6 * t * t),
        side = Math.sin(Math.PI * k) * bow,
        far = over * Math.sin(Math.PI * Math.max(0, (t - 0.7) / 0.3));
      steps.push({
        transform: spot(
          [
            from[0] + dx * k + (dx / way) * far + (dy / way) * side,
            from[1] + dy * k + (dy / way) * far - (dx / way) * side,
          ],
          s,
        ),
      });
    }
    walk = mark.animate(steps, { duration: ms, easing: "linear" });
    return ms;
  }

  const middle = () => [innerWidth / 2, innerHeight * 0.45];
  // It is there from the first step on, also while the agent only reads or thinks.
  function stand() {
    at = at || middle();
    at = [Math.max(4, Math.min(at[0], innerWidth - 12)), Math.max(4, Math.min(at[1], innerHeight - 12))];
    css(mark, { transform: spot(at, shape(kind || "arrow")), opacity: "1" });
  }

  function ring(delay) {
    const r = box(rings, {
      position: "absolute",
      left: at[0] - 18 + "px",
      top: at[1] - 18 + "px",
      width: "36px",
      height: "36px",
      "box-sizing": "border-box",
      "border-radius": "50%",
      border: `2px solid ${colour}`,
      background: colour + "33",
      opacity: "0",
    });
    const a = r.animate(
      calm()
        ? [{ opacity: 0.9 }, { opacity: 0 }]
        : [
            { transform: "scale(.25)", opacity: 1 },
            { transform: "scale(1)", opacity: 0 },
          ],
      { duration: 420, delay, easing: "ease-out" },
    );
    a.onfinish = a.oncancel = () => r.remove();
  }
  const nudge = (...frames) =>
    calm() ||
    pic.animate(
      frames.map(transform => ({ transform })),
      { duration: 260, easing: "ease-out" },
    );
  const wait = ms => new Promise(done => setTimeout(done, ms));

  globalThis.chilliCursor = async o => {
    if (o.do === "hide" || o.do === "show") {
      hidden = o.do === "hide";
      if (host) css(host, { visibility: hidden ? "hidden" : "visible" });
      return "ok";
    }
    if (o.do === "off") {
      clearTimeout(out);
      if (!host) return "ok";
      rest();
      host.remove();
      return "ok";
    }
    if (!host) build();
    if (!words || (o.colour && o.colour !== colour)) paint(o.colour);
    raise();
    css(host, { visibility: hidden ? "hidden" : "visible" });
    if (!at && o.from) at = o.from;
    awake();
    if (o.do === "to") {
      const ms = glide([o.x, o.y], shape(o.kind || "arrow"), o.ms);
      label(o);
      if (ms) await wait(ms);
    } else if (o.do === "press" && at) {
      for (let i = 0; i < Math.min(o.times || 1, 2); i++) ring(i * 130);
      nudge("scale(1)", "scale(.84)", "scale(1)");
    } else if (o.do === "scroll") {
      if (!at) at = [o.x, o.y];
      css(mark, { transform: spot(at, shape("scroll")), opacity: "1" });
      label(o);
      nudge("translateY(0)", `translateY(${o.by > 0 ? 10 : -10}px)`, "translateY(0)");
    } else if (o.do === "work") {
      stand();
      label(o);
    }
    return "ok";
  };
})();
