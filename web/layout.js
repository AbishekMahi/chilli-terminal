// The frame of the window: panels and their edges, title bar, buttons of the status bar.
"use strict";
// Each session keeps the width of its file explorer ("ew") and of its viewer with files, pictures and Activity ("vw").
// 0 = by itself. The last width that was dragged is the one a new session starts with.
const panelSize = {
  get(key) {
    const own = active && (store.get("sizes", {})[active.id] || {})[key];
    return own === undefined || own === null ? store.get(key, 0) : own;
  },
  set(key, px) {
    const old = store.get("sizes", {}),
      all = {};
    // the other open sessions keep what they have now; those that are gone are forgotten
    for (const t of tabs) all[t.id] = { [key]: store.get(key, 0), ...old[t.id] };
    if (active) all[active.id] = { ...all[active.id], [key]: px };
    store.set("sizes", all);
    store.set(key, px);
  },
  explorer() {
    const px = panelSize.get("ew") || (CFG.ui && CFG.ui.explorerWidth) || 250;
    document.documentElement.style.setProperty("--ew", px + "px");
  },
};
window.panelSize = panelSize;
function applyLayout() {
  const ui = CFG.ui || {};
  document.documentElement.style.setProperty("--sw", (store.get("sw", 0) || ui.sidebarWidth || 250) + "px");
  panelSize.explorer();
  setTips();
  if (showSide === null) showSide = NARROW() ? false : ui.sidebar !== false;
  if (showExp === null) showExp = NARROW() ? false : ui.explorer !== false;
  $("#side").classList.toggle("off", !showSide);
  $("#exp").classList.toggle("off", !showExp);
  // only one + at a time: this one while the list with its own + is hidden
  $("#sPlus").classList.toggle("none", showSide);
  $("#bSide").classList.toggle("on", showSide);
  $("#bExp").classList.toggle("on", showExp);
  $("#cExp").classList.toggle("on", showExp);
  $("#body").classList.toggle("narrow", NARROW());
  // a hidden explorer watches no folders
  if (showExp) MPath.quiet(exReload);
  else
    try {
      exWatch();
    } catch (e) {
      // at the start the explorer is not ready yet
    }
  if (window.refitView) refitView();
  requestAnimationFrame(fitAll);
}
function toggleSide() {
  showSide = !showSide;
  if (NARROW() && showSide) showExp = false;
  store.set("side", showSide);
  applyLayout();
}
function toggleExp() {
  showExp = !showExp;
  if (NARROW() && showExp) showSide = false;
  store.set("exp", showExp);
  applyLayout();
}

const KEYNAMES = { escape: "Esc", arrowleft: "Left", arrowright: "Right", arrowup: "Up", arrowdown: "Down" },
  keyName = k =>
    Os.mac
      ? Os.keyText(k)
      : String(k || "")
          .split("+")
          .map(x => KEYNAMES[x.toLowerCase()] || (x ? x[0].toUpperCase() + x.slice(1) : x))
          .join("+");
function setTips() {
  const K = CFG.keys,
    T = (id, txt, key) => {
      const e = $(id);
      if (e) e.title = txt + (key ? "  (" + keyName(key) + ")" : "");
    };
  T("#bSide", "Sessions panel", K.toggleSidebar);
  T("#bExp", "File explorer", K.toggleExplorer);
  T("#cExp", "Show / hide the file explorer", K.toggleExplorer);
  T("#cRich", "Write a long message in a bigger box", K.richInput);
  T("#sbox", "Search sessions, files and commands", K.palette);
  T("#bNew", "New session or launcher", K.newClaudeTab);
  T("#sPlus", "New session or launcher", K.newClaudeTab);
  T("#fp", "Previous match", "shift+enter");
  T("#fn", "Next match", "enter");
  T("#fx", "Close", "escape");
  T("#sSet", "Settings", K.settings);
  T("#eX", "Close the file explorer", K.toggleExplorer);
  T("#vX", "Close all tabs (closes the viewer)");
}
// the list of sessions is one for all of them
const saveWidth = (key, px) => (key === "ew" ? panelSize.set(key, px) : store.set(key, px));
// drag the edge of a panel to change its width, double-click for the default
$$(".grip").forEach(g => {
  g.addEventListener("mousedown", e => {
    e.preventDefault();
    const key = g.dataset.w,
      el = g.parentElement;
    g.classList.add("on");
    document.body.style.userSelect = "none";
    const left = el.getBoundingClientRect().left;
    let width = 0;
    const mv = ev => {
      width = Math.max(160, Math.min(600, ev.clientX - left));
      document.documentElement.style.setProperty("--" + key, width + "px");
    };
    const up = () => {
      if (width) saveWidth(key, Math.round(width));
      removeEventListener("mousemove", mv);
      removeEventListener("mouseup", up);
      g.classList.remove("on");
      document.body.style.userSelect = "";
      fitAll();
    };
    addEventListener("mousemove", mv);
    addEventListener("mouseup", up);
  });
  g.addEventListener("dblclick", () => {
    saveWidth(g.dataset.w, 0);
    applyLayout();
  });
});
function drawStatus() {
  const c = $("#chips");
  c.textContent = "";
  const claude = active && active.kind === "claude";
  if (claude)
    for (const a of CFG.statusChips || []) {
      const b = document.createElement("button");
      b.className = "chip q";
      b.textContent = a.label;
      b.onclick = () => send(a.text);
      c.appendChild(b);
    }
  $("#cExp").classList.toggle("on", !!showExp);
}
$("#cExp").onclick = toggleExp;
$("#sSet").onclick = () => openSettings();
$("#sPlus").onclick = e => plusMenu(e.currentTarget);
$("#cCwd").onclick = () => {
  if (active && active.machine) return Machines.files(active.machine.mid);
  if (active && active.cwd) J({ t: "reveal", path: active.cwd });
};
$("#bSide").onclick = toggleSide;
$("#bExp").onclick = toggleExp;
$("#eX").onclick = toggleExp;

$("#wMin").onclick = () => J({ t: "min" });
$("#wMax").onclick = () => J({ t: "maxToggle" });
$("#wX").onclick = () => J({ t: "quit" });
// A double click is counted here: the window drag that starts on mousedown swallows the browser's own dblclick.
let lastDown = { t: 0, x: 0, y: 0 };
$("#title").addEventListener("mousedown", e => {
  if (e.button !== 0 || e.target.closest("button,#sbox")) return;
  const now = performance.now(),
    dbl = now - lastDown.t < 450 && Math.abs(e.screenX - lastDown.x) < 6 && Math.abs(e.screenY - lastDown.y) < 6;
  lastDown = { t: dbl ? 0 : now, x: e.screenX, y: e.screenY };
  if (dbl) {
    J({ t: "maxToggle" });
    return;
  }
  J({ t: "drag" });
});
$("#title").addEventListener("dblclick", e => {
  if (!e.target.closest("button,#sbox")) J({ t: "maxToggle" });
});
$("#sbox").onclick = () => openPalette();
