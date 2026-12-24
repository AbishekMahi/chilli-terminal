// Trackpads. The terminal library counts only 30 % of a small movement when a program takes the wheel itself (Claude Code, vim, less),
// so first swipes did nothing. Here one line of finger movement is one line or one step, and the first comes after half a line. Plain
// text follows the finger pixel by pixel (M.glider). A mouse wheel is left to the library. Tested by tests/test-touchwheel.js.
(function () {
  const M = {
    IDLE: 160, // ms without movement, then it is a new swipe
    // A wheel starts with a big step (100 or 120 pixels on Windows), a finger with a small one. It stays what it was, except that a small
    // step is always a finger. s = {finger, seen}
    finger(s, px, now) {
      const a = Math.abs(px);
      if (a < 40) s.finger = true;
      else if (!(now - s.seen <= M.IDLE)) s.finger = false;
      s.seen = now;
      return !!s.finger;
    },
    // s = {rest, at}, px = movement, cell = height of a line, now in ms. Gives whole steps, up is negative.
    steps(s, px, cell, now) {
      if (!(cell > 0) || !isFinite(px) || !px) return 0;
      // a new swipe or direction: nothing is left over
      if (now - s.at > M.IDLE || s.rest * px < 0) s.rest = px > 0 ? 0.5 : -0.5;
      s.at = now;
      s.rest += px / cell;
      const n = Math.trunc(s.rest);
      s.rest -= n;
      return n;
    },
    // g.frac = how much of a line (0 to 1) the text stands higher than line "top". Gives the whole lines to scroll, never past the ends.
    glide(g, px, cell, top, max) {
      if (!(cell > 0) || !isFinite(px)) return 0;
      const p = Math.max(0, Math.min(max, top + g.frac + px / cell)),
        w = Math.floor(p);
      g.frac = p - w;
      return w - top;
    },
    // at most a third of the screen in one frame: a slow program would go on scrolling after the finger stopped
    cap(n, rows) {
      const m = Math.max(3, Math.floor(rows / 3));
      return Math.max(-m, Math.min(m, n));
    },
  };
  if (typeof module !== "undefined") {
    module.exports = M;
    return;
  }
  window.TouchWheel = M;
  // The library draws whole lines only. So lines are scrolled as always and the picture is moved by the rest, both in the same frame.
  // The strip that opens below the last row shows the next line, drawn here. At rest the text is on a whole line again.
  M.glider = function (term, el) {
    const g = { frac: 0 };
    let pend = false,
      rest = 0,
      raf = 0,
      ghost = null,
      moved = false;
    const scr = () => el.querySelector(".xterm-screen"),
      buf = () => term.buffer.active,
      cellH = () => {
        const s = scr();
        return s ? s.clientHeight / term.rows : 0;
      };
    const css = (c, fg) => {
      const k = term._core._themeService.colors,
        rgb = n => "#" + n.toString(16).padStart(6, "0");
      if (fg ? c.isFgRGB() : c.isBgRGB()) return rgb(fg ? c.getFgColor() : c.getBgColor());
      if (fg ? c.isFgPalette() : c.isBgPalette()) {
        let n = fg ? c.getFgColor() : c.getBgColor();
        if (fg && c.isBold() && n < 8 && term.options.drawBoldTextInBrightColors) n += 8;
        return k.ansi[n].css;
      }
      return fg ? k.foreground.css : null;
    };
    // the line below the last row
    const draw = (s, h) => {
      const b = buf(),
        l = b.getLine(b.viewportY + term.rows),
        w = s.clientWidth,
        r = devicePixelRatio || 1;
      if (!ghost || ghost.parentElement !== s) {
        ghost?.remove();
        ghost = document.createElement("canvas");
        ghost.setAttribute("aria-hidden", "true");
        ghost.style.cssText = "position:absolute;left:0;top:100%;pointer-events:none";
        s.appendChild(ghost);
      }
      const W = Math.round(w * r),
        H = Math.round(h * r);
      if (ghost.width !== W || ghost.height !== H) {
        ghost.width = W;
        ghost.height = H;
        ghost.style.width = w + "px";
        ghost.style.height = h + "px";
      }
      const x = ghost.getContext("2d");
      x.setTransform(r, 0, 0, r, 0, 0);
      x.clearRect(0, 0, w, h);
      if (!l) return;
      const cw = w / term.cols,
        o = term.options,
        back = term._core._themeService.colors.background.css;
      x.textBaseline = "middle";
      for (let i = 0; i < term.cols; i++) {
        const c = l.getCell(i);
        if (!c || !c.getWidth()) continue;
        let f = css(c, true),
          k = css(c, false);
        if (c.isInverse()) {
          const t = f;
          f = k || back;
          k = t;
        }
        if (k) {
          x.fillStyle = k;
          x.fillRect(i * cw, 0, cw * c.getWidth() + 0.5, h);
        }
        const t = c.getChars();
        if (!t || t === " " || c.isInvisible()) continue;
        x.globalAlpha = c.isDim() ? 0.5 : 1;
        x.fillStyle = f;
        x.font =
          (c.isItalic() ? "italic " : "") +
          (c.isBold() ? o.fontWeightBold : o.fontWeight) +
          " " +
          o.fontSize +
          "px " +
          o.fontFamily;
        x.fillText(t, i * cw, h / 2);
        x.globalAlpha = 1;
      }
    };
    const place = drawn => {
      const s = scr();
      if (!s) return;
      const b = buf(),
        h = cellH(),
        r = devicePixelRatio || 1;
      if (b.viewportY >= b.baseY) g.frac = 0; // something else went to the end, such as typing
      const off = Math.round(g.frac * h * r) / r;
      if (!off) {
        if (moved) {
          moved = false;
          s.style.transform = "";
          s.parentElement.style.overflow = "";
          if (ghost) ghost.style.display = "none";
        }
        return;
      }
      if (drawn || !moved) {
        draw(s, h);
        ghost.style.display = "";
      }
      if (!moved) {
        moved = true;
        s.parentElement.style.overflow = "hidden";
      }
      s.style.transform = "translate3d(0," + -off + "px,0)";
    };
    const go = n => {
      if (n) {
        pend = true;
        term.scrollLines(n);
      } else if (!pend) place(false);
    };
    term.onRender(() => {
      if (pend || moved) {
        pend = false;
        place(true);
      }
    });
    const settle = () => {
      rest = 0;
      if (!g.frac) return;
      const to = g.frac < 0.5 ? 0 : 1,
        from = g.frac,
        t0 = performance.now();
      const step = t => {
        raf = 0;
        if (!g.frac) return;
        const k = Math.min(1, Math.max(0, (t - t0) / 110)),
          e = 1 - (1 - k) * (1 - k);
        if (k < 1) {
          g.frac = Math.min(0.999, from + (to - from) * e);
          if (!pend) place(false);
          raf = requestAnimationFrame(step);
        } else {
          g.frac = 0;
          go(to);
        }
      };
      raf = requestAnimationFrame(step);
    };
    return {
      by(px) {
        const b = buf();
        if (raf) {
          cancelAnimationFrame(raf);
          raf = 0;
        }
        clearTimeout(rest);
        rest = setTimeout(settle, 90);
        if (term.options.smoothScrollDuration) term.options.smoothScrollDuration = 0;
        go(M.glide(g, px, cellH(), b.viewportY, b.baseY));
      },
    };
  };
  M.attach = function (term, el) {
    const s = { rest: 0, at: -1e9 },
      kind = {};
    let want = 0,
      ev = null,
      raf = 0;
    const flush = () => {
      raf = 0;
      const e = ev,
        c = term._core,
        n = M.cap(want, term.rows);
      want = 0;
      ev = null;
      if (!n || !c) return;
      const mouse = term.modes.mouseTrackingMode !== "none",
        svc = c.coreMouseService;
      if (!mouse) {
        const k = (term.modes.applicationCursorKeysMode ? "\x1bO" : "\x1b[") + (n < 0 ? "A" : "B");
        term.input(k.repeat(Math.abs(n)), true);
        return;
      }
      const r = (el.querySelector(".xterm-screen") || el).getBoundingClientRect(),
        cw = r.width / term.cols,
        ch = r.height / term.rows,
        x = e.clientX - r.left,
        y = e.clientY - r.top;
      const at = {
        x: Math.max(0, Math.floor(x)),
        y: Math.max(0, Math.floor(y)),
        col: Math.max(0, Math.min(term.cols - 1, Math.floor(x / cw))),
        row: Math.max(0, Math.min(term.rows - 1, Math.floor(y / ch))),
      };
      for (let i = Math.abs(n); i > 0; i--)
        svc.triggerMouseEvent({ ...at, button: 4, action: n < 0 ? 0 : 1, ctrl: false, alt: false, shift: false });
    };
    // one line of finger movement is one line in plain text too; a mouse wheel keeps the library's gliding
    const p = { rest: 0, at: -1e9 },
      glider = M.glider(term, el);
    el.addEventListener(
      "wheel",
      e => {
        if (e.deltaMode !== 0 || e.shiftKey || e.altKey || e.ctrlKey || e.metaKey || !e.deltaY) return;
        if (
          term.modes.mouseTrackingMode !== "none" ||
          term.buffer.active.type === "alternate" ||
          !e.target.closest ||
          !e.target.closest(".xterm")
        )
          return;
        const now = performance.now();
        if (!M.finger(kind, e.deltaY, now)) {
          if (term.options.smoothScrollDuration !== smoothMs()) term.options.smoothScrollDuration = smoothMs();
          return;
        }
        // off in Settings > Terminal: line by line
        if (smoothMs() > 0) {
          e.preventDefault();
          e.stopImmediatePropagation();
          glider.by(e.deltaY);
          return;
        }
        const r = el.querySelector(".xterm-screen"),
          n = M.steps(p, e.deltaY, r ? r.clientHeight / term.rows : 0, now);
        e.preventDefault();
        e.stopImmediatePropagation();
        if (n) {
          if (term.options.smoothScrollDuration) term.options.smoothScrollDuration = 0;
          term.scrollLines(n);
        }
      },
      { capture: true, passive: false },
    );
    term.attachCustomWheelEventHandler(e => {
      if (term.modes.mouseTrackingMode === "none" && term.buffer.active.type !== "alternate") return true;
      const now = performance.now();
      if (e.deltaMode !== 0 || e.shiftKey || e.altKey || e.ctrlKey || e.metaKey) return true;
      if (!M.finger(kind, e.deltaY, now)) return true;
      e.preventDefault();
      const r = el.querySelector(".xterm-screen"),
        n = M.steps(s, e.deltaY, r ? r.clientHeight / term.rows : 0, now);
      if (n) {
        if (want * n < 0) want = 0;
        want += n;
        ev = e;
        if (!raf) raf = requestAnimationFrame(flush);
      }
      return false;
    });
  };
})();
