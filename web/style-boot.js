// Styling, the part that is always there: Undo, the theme that follows the system, the looks of folders and launchers, and
// loading the Style page (web/style.js) when it is first opened. Loaded after settings.js and launchers.js.
(function () {
  "use strict";
  const history = StyleModel.history(),
    dark = matchMedia("(prefers-color-scheme: dark)");
  let undoing = false;
  // which launcher a session came from, so its look is still there after the window is opened again
  const fromLauncher = (() => {
    const v = store.get("sessionLaunchers", {});
    return v && typeof v === "object" && !Array.isArray(v) ? v : {};
  })();
  let generation = 0; // counts changes of the settings: each session works its look out again

  const exists = id => !!(THEMES[themeId(id)] || (CFG.themes && CFG.themes[id]));
  const followed = () => StyleModel.followed(CFG.daynight, dark.matches, exists);

  dark.addEventListener("change", () => {
    if (!CFG.daynight || CFG.daynight.on !== true) return;
    applyConfig();
    window.settingsRefresh && settingsRefresh();
  });

  /* ---------- looks of folders and launchers ---------- */
  function apply(t) {
    if (!t || !t.term) return;
    const at = generation + "\n" + (t.machine ? "" : t.cwd || "");
    if (t.lookAt === at) return;
    t.lookAt = at;
    const rule = StyleModel.ruleFor(
      CFG.folderLooks,
      { cwd: t.machine ? "" : t.cwd, launcher: fromLauncher[t.id] },
      HOME,
    );
    if (!rule && !t.look) return;
    const base = theme(),
      own = rule && rule.theme && exists(rule.theme) && (THEMES[themeId(rule.theme)] || CFG.themes[rule.theme]),
      colours = own ? { ...own } : base;
    if (rule && rule.accent) colours.cursor = rule.accent;
    t.look = rule ? { colour: rule.accent || colours.cursor, name: rule.folder ? leaf(rule.folder) : t.name } : null;
    t.term.options.theme = colours;
    t.term.options.minimumContrastRatio = lum(colours.background) >= 0.5 ? 4.5 : 1;
    t.el.classList.toggle("looked", !!rule);
    t.el.style.background = rule ? colours.background : "";
    if (rule) t.el.style.setProperty("--look", t.look.colour);
    else t.el.style.removeProperty("--look");
  }
  const wrap = (name, make) => {
    const inner = window[name];
    window[name] = make(inner);
  };
  /* ---------- effects: each off until chosen; plain CSS on top, the text is drawn as before ---------- */
  let effectsCss = false;
  function effects() {
    const on = CFG.effects || {};
    for (const name of ["panes", "fade", "retro"]) document.body.classList.toggle("fx-" + name, on[name] === true);
    if (effectsCss || !(on.panes === true || on.fade === true || on.retro === true)) return;
    effectsCss = true;
    const css = document.createElement("link");
    css.rel = "stylesheet";
    css.href = "effects.css";
    document.head.appendChild(css);
  }
  // in a split, the pane with the keyboard (web/effects.css dims the others)
  const current = () => tabs.forEach(x => x.el.classList.toggle("fx-current", x === active));
  wrap(
    "activate",
    inner =>
      function () {
        const r = inner.apply(this, arguments);
        current();
        return r;
      },
  );
  wrap(
    "applyConfig",
    inner =>
      function () {
        generation++;
        const r = inner.apply(this, arguments);
        effects();
        current();
        const had = tabs.some(t => t.look);
        tabs.forEach(apply);
        // the list and the status bar were drawn before the looks were worked out
        if (had || tabs.some(t => t.look)) {
          drawCards();
          drawStatus();
        }
        return r;
      },
  );
  wrap(
    "refreshTab",
    inner =>
      function (t) {
        apply(t);
        return inner.apply(this, arguments);
      },
  );
  wrap(
    "newTab",
    inner =>
      function (kind, opts = {}) {
        // a number can be used again after the window was opened again
        if (!opts.id && fromLauncher[nextId]) delete fromLauncher[nextId];
        const t = inner.apply(this, arguments);
        apply(t);
        return t;
      },
  );
  wrap(
    "drawCards",
    inner =>
      function () {
        const r = inner.apply(this, arguments);
        for (const card of document.querySelectorAll("#cards .card[data-id]")) {
          const t = byId[+card.dataset.id],
            look = t && t.look;
          card.classList.toggle("looked", !!look);
          if (look) card.style.setProperty("--look", look.colour);
        }
        return r;
      },
  );
  wrap(
    "drawStatus",
    inner =>
      function () {
        const r = inner.apply(this, arguments);
        const chips = $("#chips");
        if (chips && active && active.look) {
          const chip = document.createElement("button");
          chip.className = "chip lookchip";
          chip.id = "cLook";
          chip.textContent = "look: " + cleanText(active.look.name || "launcher", 40);
          chip.title = "This session has its own look. Click to change it.";
          chip.style.setProperty("--look", active.look.colour);
          chip.onclick = () => openSettings("appearance");
          chips.prepend(chip);
        }
        return r;
      },
  );

  /* ---------- the Style page and its parts, loaded on first use ---------- */
  let loading = null;
  function load() {
    if (window.StyleData && window.StylePage) return Promise.resolve();
    if (loading) return loading;
    const css = document.createElement("link");
    css.rel = "stylesheet";
    css.href = "style.css";
    document.head.appendChild(css);
    loading = withWallpaper()
      .then(() => loadScript("style.js"))
      .catch(e => {
        loading = null;
        toast("The Style page could not load. Close Settings and open it again.", "err");
        throw e;
      });
    return loading;
  }
  settingsPages.appearance = function () {
    if (window.StylePage) return StylePage.page();
    load()
      .then(() => window.settingsRefresh && settingsRefresh())
      .catch(() => {});
    const waiting = document.createElement("div");
    waiting.className = "note";
    waiting.textContent = "Loading…";
    return waiting;
  };

  /* ---------- the background picture (web/wallpaper.js), loaded only when there is one ---------- */
  let wallReady = null;
  function withWallpaper() {
    return (
      wallReady ||
      (wallReady = (window.StyleData ? Promise.resolve() : loadScript("style-data.js"))
        .then(() => loadScript("scenes.js"))
        .then(() => loadScript("wallpaper.js"))
        .catch(e => {
          wallReady = null;
          throw e;
        }))
    );
  }
  // a picture that an agent chose, before the code for it was needed
  const routeWall = window.route;
  window.route = function (o) {
    if (o && o.t === "wall" && !window.Wallpaper)
      return void withWallpaper()
        .then(() => window.route(o))
        .catch(() => {});
    return routeWall.apply(this, arguments);
  };
  const wall = store.get("wall", null);
  if ((wall && wall.on === true) || CFG.scene) withWallpaper().catch(() => {});

  window.StyleBoot = {
    withWallpaper,
    followed,
    load,
    // settings.js calls this before preferences are stored
    note(before, after) {
      if (!undoing) history.note(before, after);
    },
    canUndo: () => history.size() > 0,
    // would Undo change the look of a folder or launcher? (an agent's Undo must not)
    undoChangesFolderLooks() {
      const now = prefsStore.get(),
        next = history.peek(now);
      return !!next && StyleModel.changesFolderLooks(now, next, CFG.folderLooks);
    },
    undo() {
      const p = history.back(prefsStore.get());
      if (!p) return false;
      undoing = true;
      try {
        themeName = null;
        prefsStore.set(p);
      } finally {
        undoing = false;
      }
      return true;
    },
    reset() {
      themeName = null;
      prefsStore.set(StyleModel.clearLook(prefsStore.get()));
    },
    // launchers.js: a session was started from this launcher
    launched(t, l) {
      if (!t || !Number.isSafeInteger(l.id)) return;
      fromLauncher[t.id] = l.id;
      for (const id of Object.keys(fromLauncher)) if (!byId[id]) delete fromLauncher[id];
      store.set("sessionLaunchers", fromLauncher);
      t.lookAt = "";
      refreshTab(t);
      drawCards();
      if (t === active) drawStatus();
    },
  };
  applyConfig();
})();
