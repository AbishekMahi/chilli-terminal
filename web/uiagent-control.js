/* What an agent may change and press in the window (chilli-cli ui settings / set / actions / action). Loaded by ui-agent.js on
   first use, and by tests/test-uiagent-control.js in node. Two lists; what is not on a list cannot be reached:
   SETTINGS  every look and behaviour setting of the Settings pages, each with its own check. Set through the same functions the
             pages use. Not on it, on purpose: OWNER, what decides what agents may do or protects the user from mistakes, also
             from an agent's. For those an agent gets the steps for the user and can open the right page.
   ACTIONS   buttons, menus and palette entries that open, close or arrange something. Never one that ends a session, answers a
             question, pastes, or starts a session (split / new do that, with their own limits). */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.UiAgentControl = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const num = (min, max, step) => ({
    type: "number",
    min,
    max,
    step,
    ok: v => typeof v === "number" && isFinite(v) && v >= min && v <= max,
  });
  const yes = { type: "boolean", ok: v => typeof v === "boolean" };
  const onlyOn = { type: "boolean", wants: "true. Only the user turns it off", ok: v => v === true };
  // a short text that the setter reads itself; wants = what the refusal says
  const word = wants => ({ type: "text", wants, ok: v => typeof v === "string" && v.length > 0 && v.length <= 100 });
  // where a person finds each setting: page, and the row on it (the words of the page, checked by tests)
  const WHERE = {
    theme: ["appearance", "Theme"],
    accent: ["appearance", "Accent colour"],
    "font.family": ["appearance", "Terminal font"],
    "font.size": ["appearance", "Font size"],
    "font.weight": ["appearance", "Font weight"],
    "font.lineHeight": ["appearance", "Line height"],
    "font.letterSpacing": ["appearance", "Letter spacing"],
    "cursor.style": ["appearance", "Cursor shape"],
    "cursor.blink": ["appearance", "Blinking cursor"],
    scrollback: ["terminal", "History kept per session"],
    smoothScrollMs: ["terminal", "Smooth wheel scrolling"],
    "engine.renderer": ["terminal", "Renderer"],
    look: ["appearance", "Ready-made looks"],
    "daynight.on": ["appearance", "Follow the system"],
    "daynight.light": ["appearance", "Light theme"],
    "daynight.dark": ["appearance", "Dark theme"],
    "theme.colour": ["appearance", "Your own themes"],
    "theme.save": ["appearance", "Your own themes"],
    "theme.delete": ["appearance", "Your own themes"],
    "look.folder": ["appearance", "Folders and launchers"],
    "effects.panes": ["appearance", "Dim the other panes"],
    "effects.fade": ["appearance", "Colour fade"],
    "effects.retro": ["appearance", "Retro screen"],
    mood: ["appearance", "Moods"],
    background: ["appearance", "Background picture"],
    "picture.on": ["appearance", "Background picture"],
    "picture.strength": ["appearance", "Picture strength"],
    "picture.blur": ["appearance", "Picture blur"],
    "prompt.style": ["appearance", "Prompt style"],
    textFrom: ["terminal", "Text starts at"],
    copyOnSelect: ["terminal", "Copy on select"],
    closeOnExit: ["terminal", "Close a session when its program ends"],
    "tabs.position": ["layout", "Where sessions are listed"],
    "list.arrange": ["layout", "Arrange sessions by"],
    "list.size": ["layout", "Size of the session list"],
    "list.line": ["layout", "Second line of a session"],
    "splits.newSessionAsSplit": ["layout", "New sessions open as"],
    "interface.size": ["layout", "Interface size"],
    "sidebar.width": ["layout", "Sessions panel width"],
    "explorer.width": ["layout", "File explorer width"],
    "window.top": ["layout", "Always on top"],
    "notify.popups": ["notify", "Desktop pop-ups"],
    notifyOnIdle: ["notify", "Tell me when a session finishes"],
    idleSeconds: ["notify", "Finished after"],
    "notify.memory": ["notify", "Warn when memory is nearly full"],
    "keepAwake.on": ["awake", "Stay awake while an agent works"],
    "keepAwake.battery": ["awake", "Also on battery"],
    "preview.openLinks": ["preview", "Open localhost links in"],
    "updates.check": ["updates", "Look for new versions"],
    "updates.ahead": ["updates", "Download new versions ahead of time"],
  };
  // what only the user changes: it decides what agents may do, or protects the user. An agent can open the page and say the steps
  const OWNER = [
    ["agents.control", "system", "Let an agent control the window"],
    ["agents.screenshots", "system", "Let an agent see the window (screenshots)"],
    ["agents.type", "system", "Let an agent type into sessions"],
    ["agents.answer", "system", "Let an agent answer permission questions"],
    ["agents.read", "system", "Let an agent read what is in sessions"],
    ["agents.system", "system", "Let an agent see system usage"],
    ["agents.browser", "preview", "Agents may use the browser in every session"],
    ["preview.sites", "preview", "Files from other sites"],
    ["preview.signins", "preview", "Stay signed in"],
    ["keepAwake.screen", "awake", "Keep the screen on too"],
    ["keepAwake.lid", "awake", "Also with the lid closed"],
    ["closing.ask", "terminal", "Ask before closing a session"],
    ["pasting.ask", "terminal", "Ask before pasting several lines"],
    ["phone", "remote", ""],
    ["machines", "machines", ""],
    ["git.folders", "git", ""],
    ["api.keys", "apikeys", ""],
    ["shortcuts", "keys", ""],
    ["launchers", "launch", ""],
  ];
  const steps = (c, page, row) => ["Settings", c.pageName(page), row].filter(Boolean).join(" > ");
  const pick = f => ({ type: "choice", options: f, ok: v => f().some(o => o === v) });
  // key, what it is called on the page, its check, where it lives: p = a page preference (path), else own get / set in ctx
  function settings(c) {
    const P = (key, name, kind, def, path) => ({
      key,
      name,
      kind,
      get: () => {
        const v = c.cfg(path || key);
        return v === undefined || v === null ? def : v;
      },
      set: v => c.pref(path || key, v),
    });
    return [
      { key: "theme", name: "Theme", kind: pick(c.themes), get: c.theme, set: c.setTheme },
      {
        key: "accent",
        name: "Accent colour",
        kind: { type: "colour", ok: v => typeof v === "string" && /^#[0-9a-fA-F]{6}$/.test(v) },
        get: c.accent,
        set: v => c.pref("accent", v),
      },
      P(
        "font.family",
        "Terminal font",
        { type: "text", ok: v => typeof v === "string" && /^[A-Za-z0-9 _-]{1,60}$/.test(v) },
        "",
      ),
      P("font.size", "Font size", num(9, 30, 1), 14),
      P("font.weight", "Font weight", num(100, 800, 100), 400),
      P("font.lineHeight", "Line height", num(1, 1.8, 0.05), 1.2),
      P("font.letterSpacing", "Letter spacing", num(0, 2, 0.1), 0),
      P(
        "cursor.style",
        "Cursor shape",
        pick(() => ["bar", "block", "underline"]),
        "bar",
      ),
      P("cursor.blink", "Blinking cursor", yes, true),
      P(
        "scrollback",
        "History kept per session",
        pick(() => [1000, 5000, 10000, 25000, 50000]),
        10000,
      ),
      P(
        "smoothScrollMs",
        "Smooth wheel scrolling",
        pick(() => [0, 80, 150]),
        80,
      ),
      P(
        "engine.renderer",
        "Renderer (open sessions change after the window is reopened)",
        pick(() => ["webgl", "dom"]),
        "webgl",
      ),
      {
        key: "mood",
        name: "Mood: colours, text and a drawn background together (null = back to normal; action styleUndo takes it back)",
        kind: pick(c.style.moods),
        get: c.style.mood,
        set: c.style.setMood,
      },
      {
        key: "background",
        name: "Background: none, a scene Chilli draws, or own = the user's picture. For any picture file: chilli-cli ui background FILE",
        kind: pick(c.style.backgrounds),
        get: c.style.background,
        set: c.style.setBackground,
      },
      {
        key: "look",
        name: "Ready-made look (null = back to normal)",
        kind: pick(c.style.looks),
        get: c.style.look,
        set: c.style.setLook,
      },
      {
        key: "daynight.on",
        name: "Follow the system's light and dark",
        kind: yes,
        get: c.style.follows,
        set: c.style.follow,
      },
      ...["light", "dark"].map(k => ({
        key: "daynight." + k,
        name: "Theme when the system is " + k,
        kind: pick(c.themes),
        get: () => c.cfg("daynight." + k) || "",
        set: v => c.pref("daynight." + k, v),
      })),
      {
        key: "theme.colour",
        name: "One colour of your own theme, as name=#rrggbb (names: background, foreground, cursor, selectionBackground, red ...)",
        kind: word("name=#rrggbb"),
        get: () => "",
        set: c.style.colour,
      },
      {
        key: "theme.save",
        name: "Save the colours in use under a name",
        kind: word("a name"),
        get: () => "",
        set: c.style.save,
      },
      {
        key: "theme.delete",
        name: "Delete a theme of your own",
        kind: pick(c.style.ownThemes),
        get: () => "",
        set: c.style.remove,
      },
      {
        key: "look.folder",
        name: "Looks of folders and launchers (read only: they are the owner's warning signs)",
        kind: word("nothing: read only"),
        get: c.style.folders,
        set: c.style.folder,
      },
      P("effects.panes", "Dim the other panes", yes, false),
      P("effects.fade", "Colour fade", yes, false),
      P("effects.retro", "Retro screen", yes, false),
      P(
        "prompt.style",
        "Prompt style (new shells)",
        pick(() => ["arrows", "blocks", "twolines", "clean", "off"]),
        "arrows",
      ),
      P(
        "textFrom",
        "Text starts at",
        pick(() => ["bottom", "top"]),
        "bottom",
      ),
      P("copyOnSelect", "Copy on select", yes, false),
      P("closeOnExit", "Close a session when its program ends", yes, true),
      {
        key: "tabs.position",
        name: "Where sessions are listed",
        kind: pick(() => ["left", "top", "bottom", "right"]),
        get: () => c.cfg("tabs.position") || "left",
        set: v => c.tabPosition(v || "left"),
      },
      ...["arrange", "size", "line"].map((k, i) => ({
        key: ["list", k].join("."),
        name: ["Arrange sessions by", "Size of the session list", "Second line of a session"][i],
        kind: pick(() => c.listOptions(k)),
        get: () => c.list(k),
        set: v => c.setList(k, v),
      })),
      P(
        "splits.newSessionAsSplit",
        "New sessions open as",
        pick(() => ["off", "right", "down"]),
        "off",
      ),
      {
        key: "interface.size",
        name: "Interface size",
        kind: num(0.7, 1.7, 0.05),
        get: () => c.saved("pz") || 1,
        set: v => c.pref("pz", v === 1 ? null : v),
      },
      {
        key: "sidebar.width",
        name: "Sessions panel width",
        kind: num(160, 500, 10),
        get: () => c.width("sw"),
        set: v => c.setWidth("sw", v),
      },
      {
        key: "explorer.width",
        name: "File explorer width",
        kind: num(160, 500, 10),
        get: () => c.width("ew"),
        set: v => c.setWidth("ew", v),
      },
      { key: "window.top", name: "Always on top", kind: yes, get: c.top, set: v => c.setTop(!!v) },
      { key: "notify.popups", name: "Desktop pop-ups", kind: yes, get: c.popups, set: c.setPopups },
      P("notifyOnIdle", "Tell me when a session finishes", yes, true),
      P("idleSeconds", "Finished after (seconds)", num(2, 30, 1), 4),
      {
        key: "notify.memory",
        name: "Warn when memory is nearly full",
        kind: yes,
        get: c.memWarn,
        set: v => c.setMemWarn(v !== false),
      },
      P("keepAwake.on", "Stay awake while an agent works", yes, true),
      P("keepAwake.battery", "Stay awake on battery too", yes, false),
      P(
        "preview.openLinks",
        "Open localhost links in",
        pick(() => ["preview", "browser"]),
        "preview",
      ),
      {
        key: "updates.check",
        name: "Look for new versions (only the user turns it off)",
        kind: onlyOn,
        ...c.updates("check"),
      },
      {
        key: "updates.ahead",
        name: "Download new versions ahead of time (only the user turns it off)",
        kind: onlyOn,
        ...c.updates("ahead"),
      },
      ...(c.picture().on
        ? [
            {
              key: "picture.on",
              name: "Background picture (false = no picture)",
              kind: { type: "boolean", ok: v => v === false },
              get: () => true,
              set: v => (v === false ? c.dropPicture() : undefined),
            },
            {
              key: "picture.strength",
              name: "Picture strength",
              kind: num(0.05, 0.6, 0.05),
              get: () => c.picture().strength,
              set: v => c.setPicture("strength", v),
            },
            {
              key: "picture.blur",
              name: "Picture blur",
              kind: num(0, 20, 1),
              get: () => c.picture().blur,
              set: v => c.setPicture("blur", v),
            },
          ]
        : []),
    ];
  }
  // a setting is opened at its row, so the user sees what to click
  function open(c, p) {
    const own = OWNER.find(o => o[0] === p),
      at = own ? own.slice(1) : Object.hasOwn(WHERE, p || "") ? WHERE[p] : null;
    return at ? c.settings(at[0], at[1]) : c.settings(p);
  }
  // name, what it does, needs: keys = it takes the keyboard (refused while the user types)
  function actions(c) {
    const act = (name, text, fn, keys) => ({ name, text, fn, keys: !!keys });
    return [
      act(
        "settings",
        "Open Settings (arg = the key of a setting, or a page: " + c.pages().join(", ") + ")",
        p => open(c, p),
        true,
      ),
      act("palette", "Open the command palette", () => c.run("palette"), true),
      act("quickOpen", "Open file by name", () => c.run("quickOpen"), true),
      act("find", "Search in the current session", () => c.run("find"), true),
      act("needsYou", "Show or hide the Needs you list", () => c.run("needsYou")),
      act("notifications", "Show or hide the notifications", () => c.click("#bBell")),
      act("list-look", "Open the look of the session list", () => c.listLook()),
      act("memory", "Show or hide the memory panel", () => c.click("#cMem")),
      act("tour", "Start the hands-on tour", () => c.tour(), true),
      act("close", "Close Settings, the palette, search, the look panel or an open menu", () => c.closeAll(), true),
      act("sidebar", "Show or hide the sessions panel", () => c.run("toggleSidebar")),
      act("explorer", "Show or hide the file explorer", () => c.run("toggleExplorer")),
      act("zen", "Hide or show every panel", () => c.run("zen")),
      act("zoomIn", "Bigger", () => c.run("zoomIn")),
      act("zoomOut", "Smaller", () => c.run("zoomOut")),
      act("zoomReset", "Normal size", () => c.run("zoomReset")),
      act("surpriseLook", "A new mix of colours, font and cursor", () => c.style.surprise()),
      act("pictureBack", "Bring back the background picture before this one", () => c.pictureBack()),
      act("styleUndo", "Take back the last change of the look", () => c.style.undo()),
      act("paneZoom", "Zoom the current pane, or show all panes", () => c.pane("zoom")),
      act("equalize", "Make the panes the same size", () => c.pane("equalize")),
      act("writeBox", "Open or close the box for longer messages", () => c.run("richInput"), true),
      act("minimize", "Minimize the window", () => c.minimize()),
    ];
  }
  const fail = (error, message) => ({ ok: false, error, message });
  const show = (s, c) => {
    const o = { key: s.key, name: s.name, value: s.get(), type: s.kind.type, where: steps(c, ...WHERE[s.key]) };
    if (s.kind.options) o.options = s.kind.options();
    if (s.kind.min !== undefined) {
      o.min = s.kind.min;
      o.max = s.kind.max;
    }
    return o;
  };
  async function exec(op, a, c) {
    if (op === "settings")
      return {
        ok: true,
        data: {
          settings: settings(c).map(s => show(s, c)),
          ownerOnly: OWNER.map(([key, page, row]) => ({ key, where: steps(c, page, row) })),
        },
      };
    if (op === "actions") return { ok: true, data: { actions: actions(c).map(x => ({ name: x.name, text: x.text })) } };
    if (op === "set") {
      const s = settings(c).find(x => x.key === a.key);
      const own = OWNER.find(o => o[0] === a.key);
      if (own) return fail("refused", "only the user changes this: " + steps(c, own[1], own[2]));
      if (!s) return fail("bad_request", 'no setting "' + a.key + '" for agents (op settings lists them)');
      // "off" arrives as false from a command line; for a choice it is a word
      if (a.value === false && s.kind.options && s.kind.options().includes("off")) a.value = "off";
      if (a.value !== null && !s.kind.ok(a.value))
        return fail(
          "bad_request",
          "not a value for " +
            s.key +
            ": " +
            (s.kind.options
              ? "one of " + s.kind.options().join(", ")
              : s.kind.min !== undefined
                ? s.kind.min + " to " + s.kind.max
                : s.kind.type === "boolean"
                  ? s.kind.wants || "true or false"
                  : s.kind.type === "colour"
                    ? "#rrggbb"
                    : s.kind.wants || "a font name"),
        );
      const was = s.get(),
        done = s.set(a.value);
      if (done && done.error) return fail("refused", done.error);
      const now = s.get(); // null = back to the default
      return { ok: true, data: { key: s.key, was, value: now } };
    }
    const x = actions(c).find(y => y.name === a.name);
    if (!x) return fail("bad_request", 'no action "' + a.name + '" for agents (op actions lists them)');
    if (x.keys && c.typing()) return fail("refused", "refused: the owner is typing: this would take the keyboard away");
    const r = await x.fn(a.arg);
    if (r && r.error) return fail("refused", r.error);
    return { ok: true, data: { name: x.name, open: c.open() } };
  }
  return { exec, settings, actions, WHERE, OWNER };
});
