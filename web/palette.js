// The command list (also "go to file" and one-line questions), and finding text in a terminal.
"use strict";
let palItems = [],
  palSel = 0,
  palAsk = null,
  palList = [],
  palFiles = [],
  palRid = 0;
function items() {
  const L = [];
  const A = (label, hint, fn, kind) => L.push({ label, hint, fn, kind });
  for (const t of tabs) A(tabTitle(t) + " — " + short(t.cwd), "session", () => activate(t), "Sessions");
  A("New shell", CFG.keys.newTab, () => run("newTab"));
  A("New Claude session", CFG.keys.newClaudeTab, () => run("newClaudeTab"));
  A("Claude with another account…", "work and personal side by side", () => anotherAccount());
  for (const p of CFG.projects || []) {
    A("Claude in " + p.name, p.path, () => newTab("claude", { cwd: p.path }));
    A("Shell in " + p.name, p.path, () => newTab("shell", { cwd: p.path }));
  }
  for (const s of CFG.snippets || []) A("Send: " + s.name, "snippet", () => send(s.text));
  for (const q of CFG.quickActions || []) A("Send " + q.label, "quick action", () => send(q.text));
  A("Send a test notification", "", () => run("notify-test"));
  A("Files and images in this session", "", () => openFile(CHATP));
  A("Rich input", CFG.keys.richInput, () => run("richInput"));
  A("Copy clean", "the selection, without indent and trailing spaces", () => copyClean(false));
  A("Copy as one paragraph", "the selection, wrapped lines joined", () => copyClean(true));
  A("Speak a message", "", speak);
  A("Toggle sessions panel", CFG.keys.toggleSidebar, toggleSide);
  A("Tab strip: left", "sessions panel", () => setTabPosition("left"));
  A("Tab strip: top", "tabs above the terminal", () => setTabPosition("top"));
  A("Tab strip: bottom", "tabs below the terminal", () => setTabPosition("bottom"));
  A("Tab strip: right", "sessions panel on the right", () => setTabPosition("right"));
  A("Toggle file explorer", CFG.keys.toggleExplorer, toggleExp);
  A("Attach files to the session", "", attachFiles);
  L[L.length - 1].was = "Attach files to the session";
  A("Go to file", CFG.keys.quickOpen, () => run("quickOpen"));
  A("Find in terminal", CFG.keys.find, () => run("find"));
  A("Rename session", "", () => rename(active));
  A("Go to the next session that needs you", CFG.keys.nextAsking, () => run("nextAsking"));
  A("Needs you: sessions waiting for you", CFG.keys.needsYou, () => run("needsYou"));
  A("Close session", CFG.keys.closeTab, () => run("closeTab"));
  A("Always on top", "", () => {
    window.__top = !window.__top;
    J({ t: "top", on: window.__top });
    toast(window.__top ? "Always on top: on" : "Always on top: off");
  });
  A("Zoom in", CFG.keys.zoomIn, () => run("zoomIn"));
  A("Zoom out", CFG.keys.zoomOut, () => run("zoomOut"));
  A("Reset zoom", CFG.keys.zoomReset, () => run("zoomReset"));
  for (const n of themeList())
    A("Theme: " + themeLabel(n), "", () => {
      themeName = null;
      setPrefExt("theme", n);
      setPrefExt("accent", null);
    });
  A("Settings", CFG.keys.settings, () => run("settings"));
  A("Zen mode (hide all panels)", CFG.keys.zen, () => run("zen"));
  A("Open config.json", "", () => J({ t: "settings" }));
  A("Reload settings", "", () => J({ t: "reloadConfig" }));
  // also a folder, "~" or "file:line"
  A("Open file…", "by its full path", () =>
    ask(osT("Full path of a file or folder, like C:\\work\\notes.txt"), "", p => {
      const r = resolveLinkPath((p || "").trim(), "", HOME);
      if (!r) return toast(osT("Type a full path on a local drive, like C:\\work\\notes.txt or C:\\work"));
      openFile(r.path, r.line);
    }),
  );
  if (V.path && ViewHdr.isFileTab(V.path)) {
    const p = V.path;
    A("Edit this file in Chilli", leaf(p), () => editFile(p));
    A("Open this file in external editor", leaf(p), () => J({ t: "openWith", mode: "external", path: p }));
    A(defaultAppLabel(p).replace("Open with", "Open this file with"), leaf(p), () =>
      J({ t: "openWith", mode: "default", path: p }),
    );
    A("Show this file in Windows Explorer", leaf(p), () => J({ t: "openWith", mode: "reveal", path: p }));
    A("Copy this file's path", leaf(p), () => navigator.clipboard.writeText(p));
  }
  A("Quit and end all sessions", "", () => run("quitAll"));
  return L;
}
function fuzzy(q, s) {
  q = q.toLowerCase();
  s = s.toLowerCase();
  let i = 0;
  for (const c of s) if (c === q[i]) i++;
  return i === q.length;
}
// How well a label fits: 5 starts with it, 4 a word starts with it, 3 contains it, 2 has every typed word, 1 has the letters in order, 0 no.
function palScore(q, s) {
  q = q.toLowerCase();
  const l = s.toLowerCase(),
    at = l.indexOf(q);
  if (at === 0) return 5;
  if (at > 0) return /[\s:(>\\/-]/.test(l[at - 1]) ? 4 : 3;
  if (q.includes(" ") && q.split(/\s+/).every(w => l.includes(w))) return 2;
  return fuzzy(q, l) ? 1 : 0;
}
// the order before anything is typed: sessions, everyday commands, the rest, and last the rarely used
const PAL_FIRST = [
  "New Claude session",
  "New shell",
  "Go to the next session that needs you",
  "Go to file",
  "Open file…",
  "Close session",
  "Rename session",
  "Split right",
  "Split down",
  "Find in terminal",
  "Attach files to the session",
  "Rich input",
  "Files and images in this session",
  "Activity",
  "Settings",
  "Help: features",
];
const PAL_LAST =
  /^(Theme: |Tab strip: |Layout: |Save current layout|Let an agent |Start watcher|Watcher panel|Save the current prompt|Split \w+: choose|Send a test|Open config|Reload settings|Activity: |Quit and end)/;
function palOrder(L) {
  if (Os.mac) for (const i of L) if (i.label === "Show this file in Windows Explorer") i.label = osT(i.label);
  const r = i => {
    if (i.kind === "Sessions") return 0;
    const k = PAL_FIRST.indexOf(i.label);
    return k >= 0 ? 1 + k : PAL_LAST.test(i.label) ? 200 : 100;
  };
  return L.map((i, n) => [r(i), n, i])
    .sort((a, b) => a[0] - b[0] || a[1] - b[1])
    .map(x => x[2]);
}
const isKey = h => /^((ctrl|alt|shift|meta|cmd)\+.+|f\d{1,2})$/i.test(h || "");
function openPalette() {
  palQuick = false;
  palAsk = null;
  palFiles = [];
  $("#pq").placeholder = "Search sessions, files and commands…";
  $("#pq").value = "";
  palItems = palOrder(items());
  palSel = 0;
  drawPal();
  showPal();
}
let palQuick = false;
function openQuickOpen() {
  palAsk = null;
  palFiles = [];
  palQuick = true;
  $("#pq").placeholder = "Go to file (type part of a name)…";
  $("#pq").value = "";
  const cut = p => {
    const i = Math.max(p.lastIndexOf("\\"), p.lastIndexOf("/"));
    return i < 0 ? ["", p] : [p.slice(0, i), p.slice(i + 1)];
  };
  palItems = V.tabs
    .slice()
    .reverse()
    .map(p => ({ label: cut(p)[1], hint: short(cut(p)[0]), fn: () => openFile(p) }));
  palSel = 0;
  drawPal();
  showPal();
}
function ask(label, initial, cb) {
  palAsk = cb;
  $("#pq").placeholder = label;
  $("#pq").value = initial || "";
  const pl = $("#pl");
  pl.textContent = "";
  $("#pq").removeAttribute("aria-activedescendant");
  for (const x of [label, "Enter to confirm, Esc to cancel"]) {
    const d = document.createElement("div");
    d.className = "pe";
    d.textContent = x;
    pl.appendChild(d);
  }
  pl.firstChild.style.cssText = "color:var(--fg);padding-bottom:0";
  showPal();
}
function showPal() {
  $("#veil").classList.add("on");
  $("#pal").classList.add("on");
  $("#pq").focus();
  $("#pq").select();
}
function drawPal() {
  const q = $("#pq").value.trim();
  const l = (
    q
      ? palItems
          .map((i, n) => [Math.max(palScore(q, i.label), i.was ? palScore(q, i.was) - 0.5 : 0), n, i])
          .filter(x => x[0])
          .sort((a, b) => b[0] - a[0] || a[1] - b[1])
          .map(x => x[2])
      : palItems
  ).concat(palFiles);
  palSel = Math.min(palSel, Math.max(0, l.length - 1));
  palList = l;
  const box = $("#pl");
  box.textContent = "";
  $("#pq").removeAttribute("aria-activedescendant");
  if (!l.length) {
    const e = document.createElement("div");
    e.className = "pe";
    e.textContent = q || !palQuick ? "No matches" : "Type a part of a file name.";
    box.appendChild(e);
    return;
  }
  l.forEach((it, n) => {
    const d = document.createElement("div");
    d.className = "pi" + (n === palSel ? " sel" : "");
    d.dataset.n = n;
    d.id = "pi" + n;
    d.setAttribute("role", "option");
    d.setAttribute("aria-selected", String(n === palSel));
    const a = document.createElement("span");
    a.className = "l";
    a.textContent = it.label;
    const b = document.createElement("span");
    b.className = "h";
    b.textContent = isKey(it.hint) ? keyName(it.hint) : it.hint || "";
    d.append(a, b);
    box.appendChild(d);
  });
  $("#pq").setAttribute("aria-activedescendant", "pi" + palSel);
}
$("#pq").addEventListener("input", () => {
  palSel = 0;
  if (palAsk) return;
  drawPal();
  const q = $("#pq").value.trim();
  palFiles = [];
  if (q.length >= (palQuick ? 1 : 2) && exRoot() && !MPath.is(exRoot())) {
    palRid = EX.rid++;
    J({ t: "search", rid: palRid, root: exRoot(), q });
  }
});
$("#pq").addEventListener("keydown", e => {
  if (e.key === "Enter") {
    e.preventDefault();
    if (palAsk) {
      const f = palAsk,
        v = $("#pq").value;
      closeOverlays();
      f(v);
    } else {
      const i = palList[palSel];
      closeOverlays();
      if (i) i.fn();
    }
  } else if (e.key === "ArrowDown") {
    e.preventDefault();
    palMove(1);
  } else if (e.key === "ArrowUp") {
    e.preventDefault();
    palMove(-1);
  }
});
function palMove(step) {
  palSel = Math.max(0, Math.min(palSel + step, palList.length - 1));
  const old = $("#pl .sel"),
    now = $('#pl .pi[data-n="' + palSel + '"]');
  if (old) {
    old.classList.remove("sel");
    old.setAttribute("aria-selected", "false");
  }
  if (!now) return;
  now.classList.add("sel");
  now.setAttribute("aria-selected", "true");
  $("#pq").setAttribute("aria-activedescendant", now.id);
  now.scrollIntoView({ block: "nearest" });
}
$("#pl").addEventListener("click", e => {
  const d = e.target.closest(".pi");
  if (!d) return;
  const i = palList[+d.dataset.n];
  closeOverlays();
  if (i) i.fn();
});
$("#veil").onclick = closeOverlays;
function closeOverlays() {
  $("#veil").classList.remove("on");
  $("#pal").classList.remove("on");
  $("#find").classList.remove("on");
  $("#menu").classList.remove("on");
  if (active) termFocus();
}

function openFind() {
  $("#find").classList.add("on");
  $("#fq").focus();
  $("#fq").select();
}
$("#fq").addEventListener("input", () => active.search.findNext($("#fq").value, { incremental: true }));
$("#fq").addEventListener("keydown", e => {
  if (e.key === "Enter") {
    e.preventDefault();
    e.shiftKey ? active.search.findPrevious($("#fq").value) : active.search.findNext($("#fq").value);
  }
});
$("#fn").onclick = () => active.search.findNext($("#fq").value);
$("#fp").onclick = () => active.search.findPrevious($("#fq").value);
$("#fx").onclick = closeOverlays;

document.addEventListener("click", e => {
  if (!e.target.closest("#menu")) $("#menu").classList.remove("on");
});
