// Settings > System: the page itself (ui-agent.js and watcher-ui.js add their rows to it) and "Open with Chilli": on
// Windows the switch for the right-click menu of Explorer, on a Mac where the entry of Finder is found and switched,
// and there also "Default terminal".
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
  let term = null; // Mac: what the program said about the default terminal
  window.onDefaultTerminal = o => {
    term = o;
    if (window.settingsRefresh) settingsRefresh();
  };
  const defaultTerminal = w => {
    if (term === null) J({ t: "defTerm", do: "state" });
    if (term && term.state === "unavailable") return;
    const r = el("div", "sr"),
      t = el("div", "stx"),
      yes = term && term.state === "yes";
    const now = !term
      ? "Looking…"
      : yes
        ? "Chilli is the default terminal."
        : term.state === "part"
          ? "Chilli opens only some of these now."
          : "Another app opens these now.";
    t.append(
      el("b", "", "Default terminal"),
      el(
        "small",
        "",
        now +
          " This is for .command and .tool files, programs without a file ending, and ssh links. Chilli asks before it runs or connects.",
      ),
    );
    r.append(t);
    const action = (label, what) => {
      const b = el("button", "pill", label);
      b.onclick = () => J({ t: "defTerm", do: what });
      r.append(b);
    };
    if (term && !yes) action("Make Chilli the default", "make");
    if (term && term.state !== "no") action("Go back to " + term.before, "back");
    w.append(el("h3", "", "Terminal of this Mac"), r);
    if (term && term.error) w.append(el("p", "note", "macOS did not change it: " + term.error));
    w.append(
      el(
        "p",
        "note",
        "Programs that call Apple's Terminal by name, such as some installers and editors, still open that one. Shell scripts (.sh) keep opening in your editor.",
      ),
    );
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
    defaultTerminal(w);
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
