// The hands-on tour, loaded by help.js. The user does each step for real and the card notices it. It never blocks the window
// and listens to no keys.
(() => {
  "use strict";
  const H = window.HelpData,
    open = (...a) => HelpPanel.open(...a),
    mk = (t, c, x) => {
      const e = document.createElement(t);
      if (c) e.className = c;
      if (x != null) e.textContent = x;
      return e;
    };
  const LOOK_MS = 200;
  const NEXT_STEP_MS = 1100;
  const PALETTE_SHOWN_MS = 1600;
  let tourEl = null,
    ring = null,
    step = 0,
    before = null, // ids of the sessions from before the tour; null while no tour runs
    tick = 0,
    ok = false,
    typed = false,
    opened = false,
    named = "",
    subs = [],
    lastFile = "";
  // practice sessions: only those started in this window during the tour
  const mine = () => tabs.filter(t => before && !before.has(t.id) && !t.machine && !t.adopted);
  const visible = e => (e && e.getClientRects().length && e.offsetWidth > 0 ? e : null);
  const firstVisible = selectors => {
    for (const s of selectors) {
      const e = visible(document.querySelector(s));
      if (e) return e;
    }
    return null;
  };
  const here = () => {
    const m = mine();
    return m.includes(active) ? active : m[m.length - 1];
  };
  const inMenu = re =>
    $("#menu").classList.contains("on") ? [...$("#menu").children].find(d => re.test(d.textContent)) : null;
  // a file row starts with an empty spacer, a folder row with its arrow
  const isFileRow = r => {
    const first = r.firstElementChild;
    return !!r.title && !!first && first.tagName === "SPAN" && !first.firstChild;
  };
  const fileRow = () => [...document.querySelectorAll("#exp .row")].find(r => visible(r) && isFileRow(r));
  const STEP = {
    start: {
      at: () => inMenu(/^New shell/) || firstVisible(["#bNew", "#sPlus"]),
      done: () => mine().length > 0,
      act: () => run("newTab"),
    },
    type: {
      enter() {
        typed = false;
        watch();
      },
      at: () => here() && here().el,
      done: () => typed,
      act: () => {
        const t = here();
        if (!t || t.kind !== "shell" || t.agentExe || t.asking) {
          toast("Only done for you in a practice shell: skip this step or type it yourself");
          return;
        }
        activate(t);
        send(cmd() + "\r");
        typed = true;
      },
    },
    split: {
      at: () => null,
      done: () => mine().some(t => t.view),
      act: () => {
        const t = here();
        if (!t) {
          toast("Start a practice session first, or skip this step");
          return;
        }
        activate(t);
        run("splitRight");
      },
    },
    find: {
      enter() {
        opened = false;
      },
      at: () => null,
      done: () => {
        const on = $("#pal").classList.contains("on");
        if (on) opened = true;
        return opened && !on;
      },
      act: () => {
        openPalette();
        setTimeout(() => {
          if ($("#pal").classList.contains("on")) closeOverlays();
        }, PALETTE_SHOWN_MS);
      },
    },
    file: {
      enter() {
        lastFile = V.path || "";
        if (!showExp) toggleExp();
      },
      at: () => firstVisible(["#exp", "#cExp"]),
      done: () => !!V.path && V.path !== lastFile,
      act: () => {
        if (!showExp) toggleExp();
        const r = fileRow();
        if (r) r.click();
        else toast("This folder has no file to open: skip this step");
      },
    },
    rename: {
      enter() {
        const t = here();
        named = t ? t.name : "";
        if (!showSide) toggleSide();
      },
      at: () => {
        const t = here();
        return t && firstVisible(['[data-id="' + t.id + '"]']);
      },
      done: () => {
        const t = here();
        return !!t && t.custom && t.name !== named;
      },
      act: () => {
        const t = here();
        if (!t) return;
        t.name = "Practice";
        t.custom = true;
        J({ t: "meta", id: t.id, name: t.name });
        refreshTab(t);
        named = "";
      },
    },
    end: { at: () => firstVisible(["#bBell"]), done: () => false },
  };
  const cmd = () => (Os.mac ? "ls" : "dir");
  const SPLIT_KEY = Os.mac ? "cmd+d" : "ctrl+shift+d";
  // fills in {cmd} and {name of an action}: its shortcut
  const words = s =>
    s.replace(/\{(\w+)\}/g, (_, k) =>
      k === "cmd" ? cmd() : keyName(CFG.keys[k] || (k === "splitRight" ? SPLIT_KEY : "")),
    );
  function watch() {
    for (const s of subs) s.dispose();
    subs = mine().map(t =>
      t.term.onData(d => {
        if (d.includes("\r") && H.TOUR[step].id === "type") typed = true;
      }),
    );
  }
  function tour(manual) {
    if (!manual && CFG.help && CFG.help.tourDone) return;
    // shown once, also when it is skipped or the window closes
    if (typeof setPrefExt === "function") setPrefExt("help.tourDone", true);
    if (before) endTour();
    before = new Set(tabs.map(t => t.id));
    if (!tourEl) {
      tourEl = mk("div", "");
      tourEl.id = "htour";
      tourEl.setAttribute("role", "status");
      ring = mk("div", "");
      ring.id = "hring";
      document.body.append(tourEl, ring);
    }
    tourEl.classList.add("on");
    go(0);
    tick = setInterval(look, LOOK_MS);
  }
  function endTour() {
    clearInterval(tick);
    tick = 0;
    for (const s of subs) s.dispose();
    subs = [];
    before = null;
    if (tourEl) {
      tourEl.classList.remove("on");
      ring.classList.remove("on");
    }
  }
  function go(i) {
    step = i;
    ok = false;
    const S = STEP[H.TOUR[i].id];
    if (S.enter) S.enter();
    drawTour();
    look();
  }
  function look() {
    if (!before) return;
    const S = STEP[H.TOUR[step].id],
      e = ok ? null : S.at();
    if (e) {
      const r = e.getBoundingClientRect();
      Object.assign(ring.style, {
        left: Math.max(1, r.left - 3) + "px",
        top: Math.max(1, r.top - 3) + "px",
        width: Math.min(innerWidth - 2, r.right + 3) - Math.max(1, r.left - 3) + "px",
        height: Math.min(innerHeight - 2, r.bottom + 3) - Math.max(1, r.top - 3) + "px",
      });
    }
    ring.classList.toggle("on", !!e);
    ring.classList.toggle("top", $("#menu").classList.contains("on")); // above a menu, otherwise under the card
    if (!ok && S.done()) {
      ok = true;
      ring.classList.remove("on");
      drawTour();
      const at = step;
      setTimeout(() => {
        if (before && step === at && ok) go(at + 1);
      }, NEXT_STEP_MS);
    }
  }
  function drawTour() {
    const c = H.TOUR[step],
      last = step === H.TOUR.length - 1,
      n = H.TOUR.length - 1;
    tourEl.textContent = "";
    tourEl.classList.toggle("ok", ok);
    const top = mk("div", "htt"),
      l = mk("div", "htl"),
      logo = mk("img");
    logo.src = "assets/logo-16.svg";
    logo.alt = "";
    logo.width = logo.height = 16;
    l.append(logo, mk("span", "", last ? "Done" : step + 1 + " / " + n));
    const x = mk("button", "ib");
    x.innerHTML = svg("close");
    x.title = "End the tour";
    x.setAttribute("aria-label", "End the tour");
    x.onclick = endTour;
    top.append(l, x);
    const bar = mk("div", "htd");
    for (let i = 0; i < n; i++)
      bar.appendChild(mk("i", i < step || (i === step && ok) || last ? "on" : i === step ? "now" : ""));
    const row = mk("div", "htb"),
      B = (t, f, go) => {
        const b = mk("button", "pill" + (go ? " go" : ""), t);
        b.onclick = f;
        row.append(b);
        return b;
      };
    if (last) {
      const p = mine().filter(t => t.kind === "shell");
      if (p.length)
        B("Close practice sessions", () => {
          const keep = tabs.filter(t => !p.includes(t));
          endTour();
          if (!keep.length) {
            toast("Kept: these are your only sessions");
            return;
          }
          askClose(p, () => {
            for (const t of p) closeTab(t);
          });
        });
      B("All features", () => {
        endTour();
        open("help");
      });
      row.append(mk("span", "sp"));
      B("Done", endTour, true);
    } else if (ok) row.append(mk("span", "htok", "Done. Next step…"));
    else {
      B("Do it for me", () => STEP[c.id].act());
      B("Learn more", () => open(c.go));
      row.append(mk("span", "sp"));
      B("Skip step", () => go(step + 1));
    }
    tourEl.append(top, mk("b", "", c.t), mk("p", "", words(c.x)), bar, row);
  }
  window.Tour = { start: tour, end: endTour, step: () => (before ? H.TOUR[step].id : "") };
})();
