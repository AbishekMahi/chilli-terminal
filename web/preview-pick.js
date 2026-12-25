// Picking a part of the page in the preview. The window runs this file in a world of its own inside the page: only after the
// user pressed Pick, on every system the same. The page's own code cannot reach it, and it changes nothing that stays.
// What it returns is text from a page, so the window (app/PreviewPick.cs) checks and shortens it again.
// an element of the page with this id would count as set, so only a value of our own does
if (!Object.hasOwn(globalThis, "chilliPick"))
  globalThis.chilliPick = (() => {
    "use strict";
    const HTML_MAX = 1500,
      TEXT_MAX = 300,
      PATH_MAX = 6,
      PARTS_MAX = 8;
    const STYLES = [
      "display",
      "position",
      "margin",
      "padding",
      "gap",
      "flex-direction",
      "justify-content",
      "align-items",
      "grid-template-columns",
      "font-family",
      "font-size",
      "font-weight",
      "line-height",
      "text-align",
      "color",
      "background-color",
      "background-image",
      "border",
      "border-radius",
      "box-shadow",
      "opacity",
      "overflow",
      "z-index",
    ];
    const PLAIN =
      /^(none|normal|auto|static|visible|start|0px|0|1|rgba\(0, 0, 0, 0\)|row|stretch|0px none .*|medium none .*)$/;
    let stop = null,
      last = null; // the part that was picked

    const parentOf = e => e.parentElement || (e.getRootNode() instanceof ShadowRoot ? e.getRootNode().host : null);
    const classes = e => (typeof e.className === "string" ? e.className : "").split(/\s+/).filter(Boolean);
    const short = e =>
      e.localName +
      (e.id ? "#" + e.id : "") +
      classes(e)
        .slice(0, 3)
        .map(c => "." + c)
        .join("");

    // a CSS selector that finds only this element in its document or shadow root
    function selector(e) {
      const root = e.getRootNode();
      const only = s => {
        try {
          const l = root.querySelectorAll(s);
          return l.length === 1 && l[0] === e;
        } catch {
          return false;
        }
      };
      const parts = [];
      for (let x = e; x && parts.length < PARTS_MAX; x = x.parentElement) {
        let s = x.localName;
        const test = x.getAttribute("data-testid");
        if (x.id) s = "#" + CSS.escape(x.id);
        else if (test) s = `[data-testid="${CSS.escape(test)}"]`;
        else {
          const same = x.parentElement ? [...x.parentElement.children].filter(y => y.localName === s) : [];
          if (same.length > 1) s += `:nth-of-type(${same.indexOf(x) + 1})`;
        }
        parts.unshift(s);
        if (only(parts.join(" > "))) break;
      }
      const own = parts.join(" > ");
      return root instanceof ShadowRoot ? selector(root.host) + " >>> " + own : own;
    }

    const SECRET = /token|secret|passw|api-?key|auth|session|csrf|nonce/i;
    // The end of an address can hold a key.
    const cut = s => s.replace(/((?:https?:)?\/\/[^\s"'),?#]*)[?#][^\s"'),]*/gi, "$1");
    const typedIn = e => e.isContentEditable || !!e.querySelector("[contenteditable]:not([contenteditable=false])");

    // The start of the element's HTML, without what the user typed, scripts, and the end of addresses (they can hold keys).
    function html(top) {
      let out = "";
      const add = s => {
        if (out.length < HTML_MAX) out += s;
      };
      (function walk(n) {
        if (out.length >= HTML_MAX) return;
        if (n.nodeType === 3) return add(n.data.replace(/\s+/g, " "));
        if (n.nodeType !== 1) return;
        const tag = n.localName;
        add("<" + tag);
        for (const { name, value } of n.attributes) {
          if (/^(value|nonce|srcdoc|integrity|content|on.*)$/i.test(name)) continue;
          let v = value;
          if (SECRET.test(name)) v = "…";
          else if (/^data:/i.test(v)) v = "data:…";
          else {
            v = cut(v);
            if (/(href|src|url|action|poster)$/i.test(name)) v = v.replace(/[?#].*$/, "");
            else if (/srcset$/i.test(name)) v = v.replace(/[?#][^\s,]*/g, "");
          }
          add(" " + name + (v ? '="' + (v.length > 200 ? v.slice(0, 200) + "…" : v) + '"' : ""));
        }
        add(">");
        if (/^(script|style|textarea|noscript)$/.test(tag) || n.isContentEditable) add(n.firstChild ? "…" : "");
        else for (const c of n.childNodes) walk(c);
        add("</" + tag + ">");
      })(top);
      return out.length >= HTML_MAX ? out.slice(0, HTML_MAX) + "…" : out;
    }

    function describe(e) {
      const r = e.getBoundingClientRect(),
        cs = getComputedStyle(e),
        up = [];
      for (let x = parentOf(e); x && x.localName !== "html" && up.length < PATH_MAX; x = parentOf(x))
        up.unshift(short(x));
      const field = /^(input|textarea|select)$/.test(e.localName);
      return {
        element: short(e),
        selector: selector(e),
        inside: up.join(" > "),
        text: field || typedIn(e) ? "" : (e.innerText || e.textContent || "").trim().slice(0, TEXT_MAX),
        name: ["aria-label", "alt", "title", "placeholder"].map(a => e.getAttribute(a)).find(Boolean) || "",
        styles: STYLES.map(k => [k, cs.getPropertyValue(k)])
          .filter(([, v]) => v && !PLAIN.test(v))
          .map(([k, v]) => k + ": " + cut(v).slice(0, 120))
          .join("; "),
        html: html(e),
        x: r.left,
        y: r.top,
        w: r.width,
        h: r.height,
        vw: innerWidth,
        vh: innerHeight,
      };
    }

    // Styles are set one by one, because the page's own rules (CSP) may forbid a style sheet.
    const css = (e, o) => {
      for (const k in o) e.style.setProperty(k, o[k], "important");
      return e;
    };
    // The outline with its name, above everything in the page. held: only a mark, the page works as always.
    function layer(held) {
      const cover = css(document.createElement("div"), {
        all: "initial",
        position: "fixed",
        inset: "0",
        width: "100vw",
        height: "100vh",
        "z-index": "2147483647",
        cursor: "crosshair",
        "pointer-events": held ? "none" : "auto",
      });
      const root = cover.attachShadow({ mode: "closed" });
      const box = css(document.createElement("div"), {
        position: "fixed",
        "box-sizing": "border-box",
        border: "2px solid #ff5a36",
        background: held ? "transparent" : "rgba(255, 90, 54, 0.14)",
        "box-shadow": held ? "0 0 0 200vmax rgba(12, 8, 6, 0.28)" : "none",
        "border-radius": "3px",
        display: "none",
      });
      const tag = css(document.createElement("div"), {
        position: "fixed",
        display: "none",
        "max-width": "90vw",
        overflow: "hidden",
        "text-overflow": "ellipsis",
        "white-space": "nowrap",
        padding: "3px 7px",
        "border-radius": "5px",
        background: held ? "#ff5a36" : "#1b1613",
        color: held ? "#1b0c06" : "#fff",
        font: "12px system-ui, sans-serif",
      });
      root.append(box, tag);
      document.documentElement.appendChild(cover);
      try {
        cover.popover = "manual"; // above open dialogs of the page
        cover.showPopover();
      } catch {
        // an older engine: the highest z-index has to do
      }
      const draw = el => {
        const r = el.getBoundingClientRect();
        css(box, {
          display: "block",
          left: r.left + "px",
          top: r.top + "px",
          width: r.width + "px",
          height: r.height + "px",
        });
        tag.textContent =
          (held ? "Selected: " : "") + short(el) + "  " + Math.round(r.width) + " × " + Math.round(r.height);
        css(tag, { display: "block", left: "0px", top: "0px" });
        const t = tag.getBoundingClientRect();
        css(tag, {
          left: Math.max(4, Math.min(r.left, innerWidth - t.width - 4)) + "px",
          top:
            Math.max(
              4,
              r.top - t.height - 4 > 0 ? r.top - t.height - 4 : Math.min(r.bottom + 4, innerHeight - t.height - 4),
            ) + "px",
        });
      };
      return { cover, draw };
    }

    // Marks the picked part until stop(). It follows the part when the page scrolls or changes.
    function hold() {
      if (stop) stop();
      const el = last;
      if (!el || !el.isConnected) return;
      const l = layer(true);
      let was = "";
      const look = () => {
        if (!el.isConnected) return end();
        const r = el.getBoundingClientRect(),
          now = [r.left, r.top, r.width, r.height, innerWidth, innerHeight].join();
        if (now !== was) l.draw(el);
        was = now;
      };
      const timer = setInterval(look, 200); // a part can also move without a scroll
      const end = () => {
        if (stop === end) stop = null;
        clearInterval(timer);
        removeEventListener("scroll", look, true);
        l.cover.remove();
      };
      addEventListener("scroll", look, { capture: true, passive: true });
      stop = end;
      look();
    }

    // Resolves with the description as JSON, or "" when it was stopped.
    function start() {
      if (stop) stop();
      return new Promise(done => {
        const l = layer(false),
          cover = l.cover;
        let el = null, // what is outlined
          from = null, // what the pointer is on
          frame = 0;
        const under = (x, y) => {
          const at = r => r.elementsFromPoint(x, y).find(e => e !== cover);
          let e = at(document);
          while (e && e.shadowRoot) {
            const i = at(e.shadowRoot);
            if (!i || i === e || !e.shadowRoot.contains(i)) break;
            e = i;
          }
          return e || document.body;
        };
        const draw = () => {
          frame = 0;
          if (el) l.draw(el);
        };
        const show = e => {
          el = e;
          if (!frame) frame = requestAnimationFrame(draw);
        };
        const end = e => {
          if (stop !== cancel) return;
          stop = null;
          for (const [n, f] of on) removeEventListener(n, f, true);
          cancelAnimationFrame(frame);
          cover.remove();
          if (!e || !e.isConnected) return done("");
          last = e;
          const text = JSON.stringify(describe(e));
          // the picture is taken next, so the outline must be off the screen
          const go = () => done(text);
          requestAnimationFrame(() => requestAnimationFrame(go));
          setTimeout(go, 300);
        };
        const cancel = () => end(null);
        const eat = ev => {
          ev.preventDefault();
          ev.stopImmediatePropagation();
        };
        const move = ev => {
          eat(ev);
          if (!ev.isTrusted) return;
          const e = under(ev.clientX, ev.clientY);
          if (e === from) return;
          from = e;
          show(e);
        };
        const on = [
          ["pointermove", move],
          [
            "click",
            ev => {
              eat(ev);
              // a click that the page made itself does not count
              if (!ev.isTrusted) return;
              const e = under(ev.clientX, ev.clientY);
              end(el && from === e ? el : e);
            },
          ],
          [
            "wheel",
            ev => {
              for (let e = under(ev.clientX, ev.clientY); e; e = parentOf(e)) {
                const max = e.scrollHeight - e.clientHeight;
                if (max <= 0 || !/auto|scroll/.test(getComputedStyle(e).overflowY)) continue;
                if (ev.deltaY < 0 ? e.scrollTop <= 0 : e.scrollTop >= max - 1) continue;
                e.scrollTop += ev.deltaY;
                eat(ev);
                return;
              }
            },
          ],
          ["scroll", () => el && show(el)],
          [
            "keydown",
            ev => {
              if (!ev.isTrusted) return;
              if (ev.key === "Escape") cancel();
              else if (ev.key === "Enter" && el) end(el);
              else if (ev.key === "ArrowUp" && el && parentOf(el) && parentOf(el).localName !== "html")
                show(parentOf(el));
              else if (ev.key === "ArrowDown" && el && from && el !== from) {
                let e = from;
                while (parentOf(e) && parentOf(e) !== el) e = parentOf(e);
                show(e);
              } else if (ev.ctrlKey || ev.metaKey || ev.altKey) return;
              eat(ev);
            },
          ],
        ];
        for (const n of [
          "pointerdown",
          "pointerup",
          "mousedown",
          "mouseup",
          "mousemove",
          "dblclick",
          "auxclick",
          "contextmenu",
        ])
          on.push([n, eat]);
        for (const [n, f] of on) addEventListener(n, f, { capture: true, passive: false });
        stop = cancel;
      });
    }
    return { start, hold, stop: () => stop && stop() };
  })();
