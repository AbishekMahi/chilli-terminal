// Settings > System: the page itself (ui-agent.js and watcher-ui.js add their rows to it) and "Open with Chilli": on
// Windows the switch for the right-click menu of Explorer, on a Mac where the entry of Finder is found and switched.
(function () {
  "use strict";
  let on = null; // null = the window was not asked yet
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  settingsSections.splice(
    settingsSections.findIndex(s => s[0] === "keys"),
    0,
    ["system", "System"],
  );
  window.onShellMenu = o => {
    on = !!o.on;
    if (window.settingsRefresh) settingsRefresh();
  };
  // macOS keeps the switch of a service in System Settings and lets no app read or set it: say where, offer no switch
  const finder = () => {
    const w = el("div"),
      r = el("div", "sr"),
      t = el("div", "stx");
    t.append(
      el("b", "", "Open with Chilli in Finder"),
      el(
        "small",
        "",
        'Right-click a folder and choose "Open with Chilli" (under "Services" or at the end of the menu). It opens a shell in that folder. Dropping a folder on the Dock icon does the same.',
      ),
    );
    r.append(t);
    w.append(el("h3", "", "Finder"), r);
    w.append(
      el(
        "p",
        "note",
        "To turn it off or on: System Settings > Keyboard > Keyboard Shortcuts > Services > Files and Folders.",
      ),
    );
    return w;
  };
  if (Os.mac) {
    settingsPages.system = finder;
    return;
  }
  settingsPages.system = () => {
    const w = el("div");
    w.append(el("h3", "", "Windows integration"));
    if (on === null) J({ t: "shellmenu" });
    const r = el("div", "sr"),
      t = el("div", "stx");
    t.append(
      el("b", "", "Open with Chilli in Windows Explorer"),
      el(
        "small",
        "",
        'Adds "Open with Chilli" to the right-click menu of folders and of a folder\'s empty space. It opens a shell in that folder. Windows 11 shows it under "Show more options".',
      ),
    );
    const sw = el("button", "tg" + (on ? " on" : ""));
    sw.setAttribute("role", "switch");
    sw.setAttribute("aria-label", "Open with Chilli in Windows Explorer");
    sw.setAttribute("aria-checked", String(!!on));
    sw.onclick = () => {
      on = !on;
      J({ t: "shellmenu", on });
      sw.classList.toggle("on", on);
      sw.setAttribute("aria-checked", String(on));
    };
    r.append(t, sw);
    w.append(r);
    w.append(
      el(
        "p",
        "note",
        "Only your own Windows account is changed (no administrator rights). Turning it off removes the entries.",
      ),
    );
    return w;
  };
})();
