// The keyboard: which keys are a shortcut, and what each shortcut does.
"use strict";
function combo(ev) {
  let k = ev.key.toLowerCase();
  if (["control", "shift", "alt", "meta"].includes(k)) return "";
  const m = [];
  if (Os.mac) {
    if (ev.metaKey) m.push("cmd");
    // Option and a letter types a special character
    if (ev.altKey && (ev.metaKey || ev.ctrlKey) && /^Key[A-Z]$/.test(ev.code || "")) k = ev.code[3].toLowerCase();
  }
  if (ev.ctrlKey) m.push("ctrl");
  if (ev.altKey) m.push("alt");
  if (ev.shiftKey) m.push("shift");
  m.push(k === "+" ? "+" : k === " " ? "space" : k);
  return m.join("+");
}
function keyHandler(t, ev) {
  if (ev.type !== "keydown") return true;
  const c = combo(ev);
  if (!c) return true;
  const a = KEYMAP[c];
  // in Claude, Ctrl+B sends work to the background
  if (a === "toggleSidebar" && c === "ctrl+b" && t.kind === "claude") return true;
  if (a) {
    ev.preventDefault();
    run(a);
    return false;
  }
  // a new line in Claude's input
  if (c === "shift+enter" && t.kind === "claude") {
    post("I" + t.id + "\n\x1b\r");
    ev.preventDefault();
    return false;
  }
  if (Os.mac) {
    // Ctrl+letter goes to the program
    const f = Os.termKey(c);
    if (f) {
      ev.preventDefault();
      f(t.term);
    }
    return !f;
  }
  if (c === "ctrl+c" && t.term.hasSelection()) {
    navigator.clipboard.writeText(t.term.getSelection());
    t.term.clearSelection();
    ev.preventDefault();
    return false;
  }
  if (c === "ctrl+v") {
    ev.preventDefault();
    pasteInto(t);
    return false;
  }
  return true;
}
function run(a) {
  if (a === "bell") return $("#bBell").click();
  if (a.startsWith("echo:")) {
    const x = a.slice(5);
    active.term.write("\r\n" + x + "\r\n");
    scanImages(active, x);
    return scanAttention(active, x);
  }
  if (a === "notify-test") {
    notify("done", active, "Test notification: Chilli can reach you here.", true);
    return $("#bBell").click();
  }
  if (a === "chat") return openFile(CHATP);
  if (a.startsWith("open:")) return openFile(a.slice(5));
  if (a === "closeAllTabs") {
    for (const t of tabs.slice()) closeTab(t);
    return;
  }
  if (a === "closeOverlays") return closeOverlays();
  if (a === "memFree") {
    const b = document.querySelector("#mpop .mb button");
    if (b) b.click();
    return;
  }
  if (a === "memPanel") return $("#cMem").click();
  if (a === "cardMenu") {
    if (active) cardMenu({ clientX: 60, clientY: 120 }, active);
    return;
  }
  if (a.startsWith("group:")) {
    if (active && window.groupSession) groupSession(active, a.slice(6));
    return;
  }
  if (a.startsWith("settings:")) return openSettings(a.slice(9));
  if (a.startsWith("theme:")) {
    themeName = a.slice(6);
    return applyConfig();
  }
  switch (a) {
    case "newTab":
      return newTab("shell", { cwd: active && active.cwd });
    case "newClaudeTab":
      return newTab("claude", { cwd: active && active.cwd });
    case "closeTab":
      // the panel in front closes, never the session behind it
      if (document.querySelector(".b5dlg,#cfm,#qov")) return;
      if ($("#veil").classList.contains("on")) return closeOverlays();
      return active && (window.askClose ? askClose([active], () => closeTab(active)) : closeTab(active));
    case "nextTab":
      return cycle(1);
    case "prevTab":
      return cycle(-1);
    case "palette":
      return openPalette();
    case "quickOpen":
      return openQuickOpen();
    case "find":
      return openFind();
    case "copy":
      return copy();
    case "paste":
      return pasteInto(active);
    case "zoomIn":
      return bumpZoom(1);
    case "zoomOut":
      return bumpZoom(-1);
    case "zoomReset":
      return bumpZoom(0);
    case "settings":
      return openSettings();
    case "zen":
      return toggleZen();
    case "nextAsking": {
      const n = nextAsking(tabs, active);
      if (n) activate(n);
      else toast("No session is waiting for you");
      return;
    }
    case "needsYou":
      return window.NeedsYou && NeedsYou.toggle(); // only shows the list, answers nothing
    case "richInput":
      // Cmd+G is "find next" on a Mac while the search is open
      if (Os.mac && $("#find").classList.contains("on")) return findStep(1);
      return toggleRich();
    case "voice":
      return speak();
    case "toggleSidebar":
      return toggleSide();
    case "toggleExplorer":
      return toggleExp();
    case "quitAll":
      return J({ t: "quitAll" });
  }
}
addEventListener("keydown", e => {
  if (e.defaultPrevented) return;
  const a = KEYMAP[combo(e)];
  // in a text field Cmd+C and Cmd+V belong to the field
  if (Os.mac && (a === "copy" || a === "paste") && !(e.target.closest && e.target.closest(".term"))) return;
  if (
    a === "toggleSidebar" &&
    combo(e) === "ctrl+b" &&
    active &&
    active.kind === "claude" &&
    e.target.closest &&
    e.target.closest(".term")
  )
    return;
  if (a && !$("#pal").classList.contains("on")) {
    e.preventDefault();
    run(a);
  }
  if (
    e.key === "Escape" &&
    ($("#pal").classList.contains("on") || $("#find").classList.contains("on") || $("#menu").classList.contains("on"))
  )
    closeOverlays();
});
