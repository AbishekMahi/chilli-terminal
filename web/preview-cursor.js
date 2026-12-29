// The cursor of an AI in the page of the preview: it glides to the place, presses, grabs, types and scrolls, with the name of
// the AI beside it and a thin frame while it works, in the colour of the user's theme. Only for the eye: it takes no click,
// and the page cannot reach it. app/PreviewCursor.cs runs this in a script world of its own. Styles are set one by one,
// because the rules of a website (CSP) forbid style sheets and HTML text from others.
(() => {
  "use strict";
  if (globalThis.chilliCursor) return;
  const NS = "http://www.w3.org/2000/svg",
    IDLE_MS = 6000,
    EASE = "cubic-bezier(.32, .08, .16, 1)",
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
  // the chilli of the logo, in one colour
  const MARK =
    "M1 13.6 C6 13 10.4 10.6 12.9 6.6 C14.2 4.7 17.4 4.8 18.2 7 C19 10.6 16.4 13.8 12.6 14.8 C8.6 15.8 4.4 15.2 1 13.6 Z M16 3.6 C16.9 2.4 16.8 1.5 16.2 .8";
  const css = (e, all) => {
    for (const k in all) e.style.setProperty(k, String(all[k]), "important");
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
  let host = null,
    frame,
    mark,
    pic,
    tag,
    words,
    rings,
    kind = "",
    colour = "#cf3f29",
    at = null,
    hidden = false,
    idle = 0;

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
      padding: "0 10px 0 8px",
      "border-radius": "12px",
      font: "600 12px/24px Inter, system-ui, -apple-system, 'Segoe UI', sans-serif",
      "box-shadow": "0 2px 6px rgba(0, 0, 0, .22)",
    });
  }

  // White words can be read on every colour that comes (web/preview-steps.js).
  function paint(name) {
    if (/^#[0-9a-f]{6}$/i.test(name || "")) colour = name;
    css(frame, { "box-shadow": `inset 0 0 0 2px ${colour}, inset 0 0 18px ${colour}40` });
    css(tag, { background: colour, color: "#fff" });
    words = box(tag, { overflow: "hidden", "text-overflow": "ellipsis", "white-space": "nowrap" });
    tag.replaceChildren(drawing(13, "0 0 20 17", MARK, { fill: "#fff", stroke: "#fff", "stroke-width": "1.6" }), words);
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

  function awake() {
    clearTimeout(idle);
    idle = setTimeout(() => {
      css(frame, { opacity: "0" });
      css(mark, { opacity: "0" });
    }, IDLE_MS);
    css(frame, { opacity: "1" });
  }

  function label(o) {
    const now = [o.who, o.say].filter(Boolean).join("  ");
    if (now) words.textContent = now;
    // it stays inside the page at the right and lower edge
    const x = at ? at[0] : 0,
      y = at ? at[1] : 0;
    css(tag, x > innerWidth - 290 ? { left: "auto", right: "20px" } : { left: "18px", right: "auto" });
    css(tag, { top: y > innerHeight - 60 ? "-22px" : "20px" });
  }

  // A light bow instead of a straight line, longer for a longer way.
  function glide(to, s, given) {
    const from = at || [innerWidth / 2, innerHeight / 2],
      dx = to[0] - from[0],
      dy = to[1] - from[1],
      way = Math.hypot(dx, dy);
    at = to;
    css(mark, { transform: spot(to, s), opacity: "1" });
    if (way < 3 || calm()) return 0;
    const ms = given || Math.min(450, 180 + way * 0.35),
      bow = given ? 0 : Math.min(32, way * 0.1),
      mid = [from[0] + dx * 0.5 - (dy / way) * bow, from[1] + dy * 0.5 + (dx / way) * bow];
    mark.animate([{ transform: spot(from, s) }, { transform: spot(mid, s) }, { transform: spot(to, s) }], {
      duration: ms,
      easing: given ? "linear" : EASE,
    });
    return ms;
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
      clearTimeout(idle);
      if (host) host.remove();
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
    } else if (o.do === "work") label(o); // it reads or waits: the frame, and the words if the cursor is there
    return "ok";
  };
})();
