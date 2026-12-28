// New sessions open as a split beside the active pane when the setting "splits.newSessionAsSplit" is "right" or "down" (default "off"),
// or when chilli.cmd --split asks for it. Restored sessions never do. Without room it becomes a normal tab and a message says so.
(function () {
  "use strict";
  const SIDES = ["right", "down"];
  const side = s => (SIDES.includes(s) ? s : null);
  const pref = () => side(CFG.splits && CFG.splits.newSessionAsSplit);
  const full = v => {
    const T = window.PaneTree;
    return !!(v && v.tree && T && T.count(v.tree) >= T.MAX_PANES);
  };
  const tabInstead = why => toast(why + ": opened on its own");

  // opts as for newTab, s = "right" or "down" for this one time. Gives the session.
  function openNew(kind, opts, s) {
    opts = Object.assign({}, opts || {});
    s = side(s) || pref();
    const a = active;
    if (!s || !a || !tabs.includes(a)) return newTab(kind, opts);
    if (full(a.view)) {
      tabInstead("This split already has the most panes");
      return newTab(kind, opts);
    }
    // a launcher with options is tied to its own folder: with another one the program refuses the options
    if (!opts.cwd && !opts.lopts && isLocalDrivePath(a.cwd)) opts.cwd = a.cwd;
    const t = newTab(kind, Object.assign({}, opts, { background: true })); // now, because launchers need the session at once
    const asTab = why => {
      if (why) tabInstead(why);
      if (tabs.includes(t)) activate(t);
    };
    withPanes(P => {
      if (!tabs.includes(t)) return;
      if (!tabs.includes(a)) return asTab("");
      if (full(a.view)) return asTab("This split already has the most panes");
      const T = window.PaneTree,
        L = P.layout(),
        p = (L && a.view && L.panes.find(x => x.id === a.id)) || {
          w: termsEl.clientWidth - 10,
          h: termsEl.clientHeight - 6,
        };
      // narrow windows show panes one under another (stackMode in panes.js)
      if (termsEl.clientWidth >= 600 && !T.canSplit(p, s)) return asTab("Not enough room for another pane here");
      P.addTo(a, t, s);
    }).catch(() => asTab(""));
    return t;
  }
  window.openNew = openNew;

  // "Split right / down: choose what to run" asks for the kind of session
  function chooser(s) {
    palQuick = false;
    palAsk = null;
    palFiles = [];
    $("#pq").placeholder = "Split " + s + ": what should the new pane run?";
    $("#pq").value = "";
    const cwd = active && active.cwd;
    palItems = [
      { label: "Claude session in the new pane", hint: short(cwd || ""), fn: () => openNew("claude", { cwd }, s) },
      { label: "Shell in the new pane", hint: short(cwd || ""), fn: () => openNew("shell", { cwd }, s) },
    ];
    palSel = 0;
    drawPal();
    showPal();
  }

  const run0 = window.run;
  window.run = function (a, s) {
    if ((a === "newTab" || a === "newClaudeTab") && (side(s) || pref()))
      return openNew(a === "newTab" ? "shell" : "claude", { cwd: active && active.cwd }, s);
    return run0.apply(this, arguments);
  };
  // from chilli.cmd
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "newTab" && !o.handed) {
      if (o.initial && tabs.length) return;
      openNew(o.kind === "claude" ? "claude" : "shell", { cwd: o.cwd, name: o.name, args: o.args }, o.split);
      return;
    }
    if (o && o.t === "action" && side(o.split) && (o.name === "newTab" || o.name === "newClaudeTab"))
      return run(o.name, o.split);
    return route0.apply(this, arguments);
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({
      label: "Split right: choose what to run",
      hint: "Claude session or shell",
      was: "New session as split right",
      fn: () => chooser("right"),
    });
    L.push({
      label: "Split down: choose what to run",
      hint: "Claude session or shell",
      was: "New session as split down",
      fn: () => chooser("down"),
    });
    return L;
  };
})();
