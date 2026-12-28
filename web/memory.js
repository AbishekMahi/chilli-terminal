// The memory panel: a click on the memory chip shows what uses RAM (Chilli's parts, then the programs of each session) and
// can free some. Numbers are private memory, what each process really owns; Task Manager also counts shared pages and reads higher.
(function () {
  "use strict";
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const MB = 1048576,
    GB = 1024 * MB;
  const WORKING = "Working…";
  const GPU_WORTH_SAVING = 60 * MB;
  const FREED_MIN = 2 * MB;
  const SETTLE_MS = 2500; // the system needs a moment before the numbers show what was freed
  const fmt = b => (b >= GB ? (b / GB).toFixed(2) + " GB" : Math.round(b / MB) + " MB");
  const total = rows => (rows || []).reduce((sum, r) => sum + r.b, 0);
  let last = null,
    usedBefore = 0,
    note = "",
    pop = null;
  function ensure() {
    if (pop) return pop;
    pop = el("div");
    pop.id = "mpop";
    document.body.appendChild(pop);
    return pop;
  }
  function bar(frac) {
    const b = el("div", "mbar"),
      i = el("i");
    i.style.width = Math.max(2, Math.round(frac * 100)) + "%";
    b.append(i);
    return b;
  }
  function section(t) {
    return el("div", "mh", t);
  }
  function draw() {
    const p = ensure();
    p.textContent = "";
    if (!last) {
      p.append(el("div", "mnote", "Measuring…"));
      return;
    }
    const rows = last.rows || [],
      sess = (last.sess || []).slice().sort((a, b) => b.b - a.b);
    const chilli = total(rows),
      shells = total(sess),
      max = Math.max(1, ...rows.map(r => r.b), ...sess.map(r => r.b));
    const head = el("div", "mt");
    head.append(el("b", "", "Chilli uses"), el("span", "", fmt(chilli)));
    p.append(head);
    p.append(
      el(
        "div",
        "msub",
        sess.length ? "The programs in your sessions use another " + fmt(shells) + "." : "No sessions running.",
      ),
    );
    p.append(section("Chilli itself"));
    for (const r of rows) {
      const d = el("div", "mr");
      d.title = r.d || "";
      d.append(el("span", "ml", r.l), bar(r.b / max), el("span", "mv", fmt(r.b)));
      p.append(d);
    }
    p.append(section("Your sessions, with the programs they run"));
    if (!sess.length) p.append(el("div", "mnote", "No sessions running."));
    for (const r of sess) {
      const t = byId[r.id];
      const d = el("div", "mr link");
      d.title = (t && t.cwd) || "";
      const l = el("span", "ml", t ? tabTitle(t) : "Session " + r.id);
      d.append(l, bar(r.b / max), el("span", "mv", fmt(r.b)));
      const sub = el(
        "div",
        "msub2",
        (r.top || "").replace(/\.exe$/i, "") +
          (r.n > 1 ? " and " + (r.n - 1) + " more process" + (r.n > 2 ? "es" : "") : ""),
      );
      d.onclick = () => {
        if (t) activate(t);
        pop.classList.remove("on");
      };
      p.append(d, sub);
    }
    const row = el("div", "mb");
    const opt = el("button", "pill", "Free memory");
    opt.title = "Gives memory Chilli does not need right now back to Windows. Nothing is closed or lost.";
    opt.onclick = () => {
      usedBefore = last.ws || 0;
      note = WORKING;
      opt.disabled = true;
      J({ t: "memtrim" });
      draw();
    };
    const clr = el("button", "pill", "Clear background history");
    clr.title = "Forgets the older lines of sessions you are not looking at. What is on their screen stays.";
    clr.onclick = () => {
      let n = 0;
      for (const t of tabs)
        if (t !== active) {
          try {
            t.term.clear();
            n++;
          } catch (e) {}
        }
      note = "Cleared history of " + n + " background session" + (n === 1 ? "" : "s") + ".";
      J({ t: "memtrim" });
      setTimeout(() => J({ t: "memdetail" }), SETTLE_MS);
      draw();
    };
    // no "Free memory" on a Mac: macOS offers nothing a button could do there (numbers in app/Mem.cs)
    row.append(...(Os.mac ? [clr] : [opt, clr]));
    p.append(row);
    const gpuRow = rows.find(r => r.l === "Graphics (GPU)");
    if (gpuRow && gpuRow.b > GPU_WORTH_SAVING) {
      const g = el("button", "pill", "Turn off graphics acceleration (saves about " + fmt(gpuRow.b) + ")");
      g.title = "Uses less memory; fast scrolling can look a little less smooth. Starts when you reopen the window.";
      g.onclick = () => {
        J({ t: "setgpu", on: false });
        note = "Graphics acceleration is off once you close and reopen the window. Your sessions keep running.";
        draw();
      };
      const gr = el("div", "mb");
      gr.append(g);
      p.append(gr);
    }
    if (note) p.append(el("div", "mnote", note));
    p.append(el("div", "mnote small", "To free more, close sessions you no longer need."));
  }
  window.onMemDetail = o => {
    last = o;
    const c = $("#cMem .tx");
    if (c) c.textContent = fmt(total(o.rows)); // the same number as in the panel
    if (!pop || !pop.classList.contains("on")) return;
    if (note === WORKING) {
      const freed = usedBefore - (o.ws || 0);
      note =
        freed > FREED_MIN
          ? "Freed " + fmt(freed) + ". The number grows again as you use Chilli."
          : "Nothing more to free right now.";
    }
    draw();
  };
  window.onMemTrimmed = () => {
    setTimeout(() => J({ t: "memdetail" }), SETTLE_MS);
  };
  function place(chip) {
    const r = chip.getBoundingClientRect(),
      p = ensure();
    p.classList.add("on");
    p.style.left = "0px";
    p.style.bottom = innerHeight - r.top + 8 + "px";
    p.style.top = "";
    p.style.left = Math.max(8, Math.min(r.left, innerWidth - p.offsetWidth - 8)) + "px";
    p.style.maxHeight = Math.max(220, r.top - 24) + "px";
  }
  const chip = $("#cMem");
  if (chip)
    chip.addEventListener("click", e => {
      try {
        e.stopPropagation();
        const p = ensure();
        if (p.classList.contains("on")) {
          p.classList.remove("on");
          return;
        }
        note = "";
        draw();
        place(chip);
        J({ t: "memdetail" });
      } catch (err) {
        try {
          run("echo:memory panel error: " + err.message);
        } catch (_) {}
      }
    });
  // the panel redraws on click, so test the original path, not the target that is gone by now
  document.addEventListener("click", e => {
    if (pop && !e.composedPath().includes(pop)) pop.classList.remove("on");
  });
  document.addEventListener("keydown", e => {
    if (e.key === "Escape" && pop) pop.classList.remove("on");
  });
})();
