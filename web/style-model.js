/* The rules of styling that are needed from the start: which preferences are the look, Undo step by step, the light and dark
   theme that follow the system, and the looks of folders and launchers. No page code; tests/test-style.js runs it in node. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.StyleModel = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  // page preferences that change how Chilli looks; Undo takes them back
  const LOOK_KEYS = [
    "theme",
    "accent",
    "font",
    "cursor",
    "daynight",
    "themes",
    "folderLooks",
    "pz",
    "prompt",
    "effects",
    "scene", // a background that Chilli draws, web/scenes.js
  ];
  // "Back to normal" keeps the user's own themes, the looks of folders and the size of the panels
  const RESET_KEYS = ["theme", "accent", "font", "cursor", "daynight", "prompt", "effects", "scene"];
  const UNDO_STEPS = 50,
    MAX_RULES = 40,
    MAX_FOLDER = 1024;
  const COLOUR = /^#[0-9a-f]{6}$/i;

  const slice = prefs => JSON.stringify(LOOK_KEYS.map(k => (prefs && prefs[k] !== undefined ? prefs[k] : null)));
  function restore(prefs, saved) {
    const out = { ...prefs },
      values = JSON.parse(saved);
    LOOK_KEYS.forEach((k, i) => {
      if (values[i] === null) delete out[k];
      else out[k] = values[i];
    });
    return out;
  }
  function clearLook(prefs) {
    const out = { ...prefs };
    for (const k of RESET_KEYS) delete out[k];
    return out;
  }
  // Changes made in one go (a ready-made look sets many things) are one step
  function history(later = fn => setTimeout(fn, 0)) {
    const steps = [];
    let open = false;
    return {
      note(before, after) {
        const was = slice(before);
        if (was === slice(after) || open) return;
        open = true;
        later(() => (open = false));
        steps.push(was);
        if (steps.length > UNDO_STEPS) steps.shift();
      },
      // the preferences one step back, or null when there is none
      back(prefs) {
        const saved = steps.pop();
        return saved === undefined ? null : restore(prefs, saved);
      },
      // what back() would give, without taking the step
      peek: prefs => (steps.length ? restore(prefs, steps[steps.length - 1]) : null),
      size: () => steps.length,
    };
  }
  // the theme that follows the system, or null when that is not switched on or the theme is gone
  function followed(daynight, systemDark, exists) {
    if (!daynight || daynight.on !== true) return null;
    const id = systemDark ? daynight.dark : daynight.light;
    return typeof id === "string" && exists(id) ? id : null;
  }
  const rules = list =>
    (Array.isArray(list) ? list : [])
      .filter(
        r =>
          r &&
          typeof r === "object" &&
          ((typeof r.folder === "string" && r.folder && r.folder.length <= MAX_FOLDER) ||
            Number.isSafeInteger(r.launcher)) &&
          ((typeof r.theme === "string" && r.theme) || COLOUR.test(r.accent || "")),
      )
      .slice(0, MAX_RULES);
  // Would going from one set of preferences to another change the look of a folder or launcher? Those are the owner's
  // warning signs, so an agent may not do it, also not through Undo or through a theme that such a look uses.
  function changesFolderLooks(before, after, effective) {
    const was = before || {},
      next = after || {},
      list = p => JSON.stringify(p.folderLooks || null),
      used = [...rules(effective), ...rules(was.folderLooks)].map(r => r.theme).filter(Boolean),
      colours = (p, name) => JSON.stringify((p.themes && p.themes[name]) || null);
    return list(was) !== list(next) || used.some(name => colours(was, name) !== colours(next, name));
  }
  // both systems ignore case in folder names, and Windows takes both slashes
  function normalFolder(path, home) {
    let p = String(path || "").replace(/\\/g, "/");
    if (home && (p === "~" || p.startsWith("~/"))) p = String(home).replace(/\\/g, "/") + p.slice(1);
    return p.replace(/\/+$/, "").toLowerCase() || (p ? "/" : "");
  }
  // the look of a session: its launcher's, else that of the deepest folder it is in
  function ruleFor(list, session, home) {
    const all = rules(list),
      own = session.launcher !== undefined && all.find(r => r.launcher === session.launcher);
    if (own) return own;
    const at = normalFolder(session.cwd, home);
    if (!at) return null;
    let best = null,
      length = 0;
    for (const r of all) {
      if (!r.folder) continue;
      const f = normalFolder(r.folder, home),
        inside = at === f || at.startsWith(f.endsWith("/") ? f : f + "/");
      if (inside && f.length > length) {
        best = r;
        length = f.length;
      }
    }
    return best;
  }
  return {
    LOOK_KEYS,
    UNDO_STEPS,
    MAX_RULES,
    slice,
    restore,
    clearLook,
    history,
    followed,
    rules,
    normalFolder,
    ruleFor,
    changesFolderLooks,
  };
});
