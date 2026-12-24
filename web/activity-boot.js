// Activity view, the part that is always loaded: the chip, the palette entries and the shortcut. The view itself
// (activity-model.js, activity.js, terminals.js, activity.css) loads when it is opened for the first time.
(function () {
  "use strict";
  const AK = { activity: "ctrl+shift+a" }; // the tests read this map
  if (!("activity" in DEFAULTS.keys)) DEFAULTS.keys.activity = AK.activity;
  if (CFG.keys && !("activity" in CFG.keys)) CFG.keys.activity = AK.activity;
  Os.fixKeys(DEFAULTS.keys, CFG.keys);
  const ACTP = "activity:view"; // the path that stands for this view in the viewer
  window.ACTP = ACTP;

  let ready = null;
  function withActivity() {
    if (window.Activity) return Promise.resolve(window.Activity);
    if (!ready) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "activity.css";
      document.head.appendChild(css);
      ready = loadScript("activity-model.js")
        .then(() => loadScript("activity.js"))
        .then(() => loadScript("terminals.js"))
        .then(() => window.Activity)
        .catch(e => {
          ready = null;
          toast("Activity could not load: " + e);
          throw e;
        });
    }
    return ready;
  }
  window.withActivity = withActivity;
  // called by selectFile in app.js
  window.showActivity = function () {
    withActivity()
      .then(A => {
        if (V.path === ACTP) A.show();
      })
      .catch(() => {});
  };
  function toggleActivity() {
    if (V.path === ACTP) closeFile(ACTP);
    else openFile(ACTP);
  }
  window.toggleActivity = toggleActivity;

  const run0 = window.run;
  window.run = function (a) {
    if (a === "activity") return toggleActivity();
    return run0.apply(this, arguments);
  };
  const showOnly = kind => {
    openFile(ACTP);
    withActivity()
      .then(A => A.preset(kind))
      .catch(() => {}); // withActivity has told the user
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({
      label: "Activity",
      hint: CFG.keys.activity || "",
      fn: () => {
        if (V.path !== ACTP) openFile(ACTP);
      },
    });
    L.push({ label: "Activity: commands only", hint: "activity view", fn: () => showOnly("cmd") });
    L.push({ label: "Activity: errors only", hint: "activity view", fn: () => showOnly("err") });
    return L;
  };
  const route0 = window.route;
  window.route = function (o) {
    if (o && (o.t === "activity" || o.t === "activityBg" || o.t === "activityLive")) {
      if (window.Activity) Activity.onHost(o);
      return;
    }
    return route0.apply(this, arguments);
  };
  // switching sessions (tabs, top strip, split panes) keeps Activity or Files open and shows those of the new session
  const act0 = window.activate;
  window.activate = function (t) {
    if (t && active && t !== active && (V.path === ACTP || V.path === CHATP)) {
      const viewTabs = t.vs ? t.vs.tabs.slice() : [];
      for (const path of [CHATP, ACTP]) if (V.tabs.includes(path) && !viewTabs.includes(path)) viewTabs.push(path);
      t.vs = { path: V.path, tabs: viewTabs };
    }
    return act0.apply(this, arguments);
  };
  const leave0 = window.leaveView;
  window.leaveView = function () {
    const r = leave0.apply(this, arguments);
    if (window.Activity) Activity.leave();
    return r;
  };

  // chip next to "Files" (shown for Claude sessions)
  const chip = document.createElement("button");
  chip.className = "chip none";
  chip.id = "cAct";
  chip.innerHTML = svg("term");
  const lab = document.createElement("span");
  lab.textContent = "Activity";
  chip.appendChild(lab);
  const tip = () => {
    chip.title =
      "Activity: the commands running in this session and their output, live (" +
      keyName(CFG.keys.activity || AK.activity) +
      ")";
  };
  tip();
  chip.onclick = toggleActivity;
  const files = $("#cChat");
  if (files && files.parentNode) files.parentNode.insertBefore(chip, files.nextSibling);
  const ctx0 = window.drawCtx;
  window.drawCtx = function () {
    const r = ctx0.apply(this, arguments);
    chip.classList.toggle("none", !(active && active.kind === "claude") && V.path !== ACTP);
    chip.classList.toggle("on", V.path === ACTP);
    tip();
    return r;
  };
})();
