// The memory panel: a click on the memory chip shows the computer (processor, memory, disks, battery) and what uses RAM
// (Chilli's parts, then the programs of each session) and can free some. Numbers are private memory, what each process really
// owns; Task Manager also counts shared pages and reads higher. Also the notice when the computer is nearly out of memory.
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
  const LIVE_MS = 2000; // only while the panel is open and the window is visible
  const fmt = b => (b >= GB ? (b / GB).toFixed(2) + " GB" : Math.round(b / MB) + " MB");
  const total = rows => (rows || []).reduce((sum, r) => sum + r.b, 0);
  // disks and whole-computer memory: one decimal is enough
  const size = b =>
    b >= 1024 * GB ? (b / GB / 1024).toFixed(1) + " TB" : b >= GB ? (b / GB).toFixed(1) + " GB" : fmt(b);
  const percent = (used, all) => (all > 0 ? Math.min(100, Math.round((100 * used) / all)) : 0);
  let last = null,
    usedBefore = 0,
    note = "",
    trimmed = false,
    live = 0,
    order = [], // sessions keep their row while the panel is open, so that a click does not hit a row that just moved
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
  // one line about the computer: name, bar, value, and what is worth knowing below it
  function computerRow(p, label, frac, value, under) {
    const d = el("div", "mr sys");
    d.append(el("span", "ml", label), frac == null ? el("span") : bar(frac), el("span", "mv", value));
    d.firstChild.title = label;
    p.append(d);
    if (under) p.append(el("div", "msub2", under));
  }
  function usage(p, label, used, all, under) {
    if (used == null || all == null || all <= 0) return;
    computerRow(p, label, used / all, size(used) + " of " + size(all), under);
  }
  function computer(p, s) {
    if (!s) return;
    p.append(section("This computer"));
    const chip = [s.processor, s.cores ? s.cores + " cores" : ""].filter(Boolean).join(" · ");
    if (s.cpu_percent != null) computerRow(p, "Processor", s.cpu_percent / 100, Math.round(s.cpu_percent) + "%", chip);
    const m = s.memory_used_bytes,
      all = s.memory_total_bytes;
    usage(
      p,
      "Memory",
      m,
      all,
      [m != null && all ? percent(m, all) + "% used" : "", s.memory_pressure ? "pressure " + s.memory_pressure : ""]
        .filter(Boolean)
        .join(" · "),
    );
    if (s.swap_total_bytes > 0) usage(p, "Swap", s.swap_used_bytes, s.swap_total_bytes);
    else if (s.swap_used_bytes != null) computerRow(p, "Swap", null, "none");
    usage(p, "Committed memory", s.committed_bytes, s.commit_limit_bytes);
    for (const d of s.disks || []) usage(p, d.name, d.used_bytes, d.total_bytes);
    const b = s.battery;
    if (b) computerRow(p, "Battery", b.percent / 100, b.percent + "%", b.state);
  }
  // the panel is drawn again every two seconds: where the user scrolled to and which button has the keyboard stay
  function draw() {
    const p = ensure(),
      top = p.scrollTop,
      held = p.contains(document.activeElement) ? document.activeElement.textContent : null;
    fill(p);
    p.scrollTop = top;
    if (held) [...p.querySelectorAll("button")].find(b => b.textContent === held)?.focus({ preventScroll: true });
  }
  function fill(p) {
    p.textContent = "";
    if (!last) {
      p.append(el("div", "mnote", "Measuring…"));
      return;
    }
    const rows = last.rows || [],
      sess = (last.sess || [])
        .slice()
        .sort((a, b) => (order.indexOf(a.id) + 1 || 1e9) - (order.indexOf(b.id) + 1 || 1e9) || b.b - a.b);
    order = sess.map(r => r.id);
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
    computer(p, last.sys);
    p.append(section("Chilli itself"));
    for (const r of rows) {
      const d = el("div", "mr");
      d.title = r.d || "";
      d.append(el("span", "ml", r.l), bar(r.b / max), el("span", "mv", fmt(r.b)));
      p.append(d);
    }
    p.append(section("Your sessions, with the programs they run"));
    const cores = last.sys && last.sys.cores;
    if (!sess.length) p.append(el("div", "mnote", "No sessions running."));
    else
      p.append(
        el(
          "div",
          "msub2",
          "Memory, and processor as a share of the whole computer" + (cores ? " (" + cores + " cores)" : ""),
        ),
      );
    for (const r of sess) {
      const t = byId[r.id];
      const d = el("div", "mr link ses");
      d.title = (t && t.cwd) || "";
      const l = el("span", "ml", t ? tabTitle(t) : "Session " + r.id);
      const cpu = el("span", "mv", r.c == null ? "–" : Math.round(r.c) + "%");
      cpu.title =
        r.c == null
          ? "Processor use: not known yet"
          : "Processor: share of the whole computer, all programs of this session";
      d.append(l, bar(r.b / max), el("span", "mv", fmt(r.b)), cpu);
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
      trimmed = false;
      J({ t: "memtrim" });
      draw();
    };
    opt.disabled = note === WORKING;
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
    if (note === WORKING && trimmed) {
      const freed = usedBefore - (o.ws || 0);
      note =
        freed > FREED_MIN
          ? "Freed " + fmt(freed) + ". The number grows again as you use Chilli."
          : "Nothing more to free right now.";
    }
    draw();
  };
  window.onMemTrimmed = () => {
    setTimeout(() => {
      trimmed = true;
      J({ t: "memdetail" });
    }, SETTLE_MS);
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
  // while the panel is open and visible it is measured again; the timer ends itself when the panel is gone
  function tick() {
    if (!pop || !pop.classList.contains("on")) {
      clearInterval(live);
      live = 0;
    } else if (!document.hidden) J({ t: "memdetail" });
  }
  function open(chip) {
    note = "";
    order = [];
    last = null; // old numbers would look like new ones
    draw();
    place(chip);
    J({ t: "memdetail" });
    if (!live) live = setInterval(tick, LIVE_MS);
  }
  const chip = $("#cMem");
  if (chip)
    chip.addEventListener("click", e => {
      try {
        e.stopPropagation();
        if (ensure().classList.contains("on")) pop.classList.remove("on");
        else open(chip);
      } catch (err) {
        try {
          run("echo:memory panel error: " + err.message);
        } catch (_) {}
      }
    });
  // one quiet notice, once per episode (app/SystemStats.cs decides when). It never takes the keyboard and ends nothing.
  window.onLowMem = o => {
    if (!store.get("memWarn", true)) return;
    $("#lowmem")?.remove();
    const box = el("div"),
      t = byId[o.id];
    box.id = "lowmem";
    box.setAttribute("role", "status");
    const who = t ? "“" + tabTitle(t) + "” uses the most (" + fmt(o.b) + ")." : "Close what you do not need.";
    const show = el("button", "pill go", "Show memory");
    show.onclick = e => {
      e.stopPropagation();
      box.remove();
      if (chip) open(chip);
    };
    const shut = el("button", "lmx");
    shut.innerHTML = svg("close");
    shut.title = "Close this notice";
    shut.setAttribute("aria-label", shut.title);
    shut.onclick = () => box.remove();
    box.append(el("span", "", "This computer is nearly out of memory. " + who), show, shut);
    document.body.appendChild(box);
  };
  // the panel redraws on click, so test the original path, not the target that is gone by now
  document.addEventListener("click", e => {
    if (pop && !e.composedPath().includes(pop)) pop.classList.remove("on");
  });
  document.addEventListener("keydown", e => {
    if (e.key === "Escape" && pop) pop.classList.remove("on");
  });
})();
