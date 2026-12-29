// Settings > Appearance, the Style page: a sample terminal that changes with every choice, ready-made looks, day and night,
// themes of your own, theme files and the looks of folders. Loaded on first use (web/style-boot.js). What it offers and
// checks is in web/style-data.js; everything is stored as page preferences on top of config.json, which is never rewritten.
(function () {
  "use strict";
  const D = StyleData,
    C = { contrast },
    { el, row, toggle, slider, select } = SettingsUi;
  const ACCENTS = [
    ["#ff9a55", "Chilli"],
    ["#ffb454", "Amber"],
    ["#ff6b5e", "Red"],
    ["#f472b6", "Rose"],
    ["#c792ea", "Violet"],
    ["#6fa8ff", "Blue"],
    ["#4cc9f0", "Cyan"],
    ["#5fd38d", "Green"],
  ];
  const RED = ACCENTS[2][0],
    SURPRISE = "Surprise mix",
    COLOUR_NAMES = {
      background: "Background",
      foreground: "Text",
      cursor: "Cursor",
      selectionBackground: "Selection",
    };
  let draft = null, // the theme being made: { original, name, theme }
    focusKey = ""; // the control that had the keyboard, to give it back after the page is drawn again

  const keyed = (element, key) => ((element.dataset.k = key), element);
  const button = (label, key, onClick, className = "pill") => {
    const b = keyed(el("button", className, label), key);
    b.type = "button";
    b.onclick = onClick;
    return b;
  };
  const own = () => prefsStore.get().themes || {};
  const themeOf = id => THEMES[themeId(id)] || (CFG.themes && CFG.themes[id]) || null;
  // a theme chosen by hand is meant to stay, so day and night stops
  const byHand = p => {
    if (CFG.daynight && CFG.daynight.on) p.daynight = { ...p.daynight, on: false };
  };
  // one change of the preferences, stored and shown in one step
  function change(edit) {
    const p = prefsStore.get();
    themeName = null;
    edit(p);
    prefsStore.set(p);
  }
  const pickTheme = name =>
    change(p => {
      p.theme = name;
      delete p.accent;
      byHand(p);
    });

  /* ---------- the sample terminal ---------- */
  function line(parts) {
    const div = el("div", "ssl");
    for (const [text, colour] of parts) {
      const span = el("span", "", text);
      if (colour) span.style.color = colour;
      div.append(span);
    }
    return div;
  }
  function cursorBlock(t, cursor) {
    const c = el("span", "scur " + cursor.style + (cursor.blink ? " blink" : ""), " ");
    c.style.setProperty("--c", t.cursor);
    c.style.setProperty("--ct", t.cursorAccent || t.background);
    return c;
  }
  function paint(box, t, font) {
    box.style.background = t.background;
    box.style.color = t.foreground;
    box.style.fontFamily = `"${font.family}","JetBrains Mono",monospace`;
    box.style.fontWeight = font.weight || 400;
    box.style.lineHeight = font.lineHeight;
    box.style.letterSpacing = (font.letterSpacing || 0) + "px";
  }
  // the effects as the sample and the cards show them (web/style.css)
  function withEffects(box, t, effects) {
    box.style.setProperty("--fx", t.cursor);
    box.style.setProperty("--fx2", t.magenta);
    box.classList.toggle("sfade", !!(effects && effects.fade));
    box.classList.toggle("sretro", !!(effects && effects.retro));
  }
  function sample(t, font, cursor) {
    const box = el("div", "ssample");
    withEffects(box, t, CFG.effects);
    box.setAttribute("role", "img");
    box.setAttribute("aria-label", "A sample terminal in the chosen look");
    paint(box, t, font);
    box.style.fontSize = Math.max(9, font.size) + "px";
    const shell = command => [["~/chilli ", t.blue], ["main ", t.magenta], ["❯ ", t.cursor], ...command];
    const selected = el("span", "", "test");
    selected.style.background = t.selectionBackground;
    const agent = el("div", "sagent");
    agent.style.borderColor = t.cursor;
    const title = el("span", "stitle", "agent");
    title.style.color = t.cursor;
    title.style.background = t.background;
    agent.append(
      title,
      line([["Edit greet.js so it says your name?"]]),
      line([
        ["❯ 1. Yes ", t.green],
        ["  2. No, say what to change", t.brightBlack],
      ]),
    );
    const last = line(shell([["npm "]]));
    last.append(selected, el("span", "", " "), cursorBlock(t, cursor));
    box.append(
      line(shell([["ls"]])),
      line([
        ["app/  ", t.blue],
        ["web/  ", t.blue],
        ["build.sh*  ", t.green],
        ["logo.png  ", t.magenta],
        ["release.zip  ", t.red],
        ["notes.md"],
      ]),
      line(shell([["git diff"]])),
      line([["@@ -4 +4 @@ function greet()", t.cyan]]),
      line([['- const name = "world";', t.red]]),
      line([["+ const name = user.name;", t.green]]),
      agent,
      line([
        ["✓ 128 passed  ", t.green],
        ["1 warning  ", t.yellow],
        ["# 2.4 s", t.brightBlack],
      ]),
      last,
    );
    return box;
  }
  const shownTheme = () => (draft ? draft.theme : theme());
  // the sample and what is hard to read in it; drawn again in place while a slider or a colour is moved
  function preview(holder, font) {
    const t = shownTheme(),
      warnings = el("div", "swarn");
    warnings.setAttribute("role", "status");
    for (const text of D.problems(t)) warnings.append(el("p", "", text));
    holder.replaceChildren(sample(t, font || CFG.font, CFG.cursor), warnings);
  }

  /* ---------- ready-made looks ---------- */
  function lookCard(l) {
    const t = THEMES[l.theme],
      now = D.lookOf(themeId(CFG.theme), prefsStore.get().accent, CFG.font, CFG.cursor, CFG.effects),
      on = now === l.id && !StyleBoot.followed();
    const card = button(
      "",
      "look-" + l.id,
      () =>
        change(p => {
          Object.assign(p, D.lookPrefs(p, l));
          delete p.accent;
          byHand(p);
        }),
      "slook" + (on ? " on" : ""),
    );
    card.setAttribute("aria-pressed", String(on));
    card.setAttribute("aria-label", "Look " + l.name + ": " + l.about);
    const screen = el("span", "sscreen");
    paint(screen, t, l.font);
    withEffects(screen, t, l.effects);
    const first = line([["❯ ", t.cursor], ["ls  "], ["src  ", t.blue], ["run.sh", t.green]]),
      second = line([
        ["+ ready", t.green],
        ["  - old", t.red],
        ["  ~ 3", t.yellow],
      ]),
      third = line([["❯ ", t.cursor]]);
    third.append(cursorBlock(t, { style: l.cursor.style, blink: false }));
    screen.append(first, second, third);
    const label = el("span", "slabel");
    label.append(el("b", "", l.name), el("small", "", l.about));
    card.append(screen, label);
    return card;
  }

  /* ---------- the themes ---------- */
  function themeGrid() {
    const grid = el("div", "tgrid"),
      now = themeId(StyleBoot.followed() || CFG.theme);
    for (const name of themeList()) {
      const t = themeOf(name);
      if (!t) continue;
      const card = button("", "theme-" + name, () => pickTheme(name), "tcard" + (now === name ? " on" : ""));
      card.setAttribute("aria-pressed", String(now === name));
      card.style.background = t.background;
      card.style.color = t.foreground;
      const bar = el("div", "tbar");
      for (const colour of [t.red, t.green, t.yellow, t.blue, t.magenta, t.cyan]) {
        const dot = el("i");
        dot.style.background = colour;
        bar.append(dot);
      }
      const accent = el("div", "tacc");
      accent.style.background = t.cursor;
      card.append(el("span", "tn", themeLabel(name)), bar, accent);
      grid.append(card);
    }
    return grid;
  }
  function accents() {
    const box = el("div", "swatches"),
      current = prefsStore.get().accent || "";
    const none = button("Theme", "accent-none", () => setPrefExt("accent", null), "sw none" + (current ? "" : " on"));
    none.title = "Use the theme's own accent";
    box.append(none);
    for (const [colour, name] of ACCENTS) {
      const on = current === colour,
        s = button("", "accent-" + name, () => setPrefExt("accent", colour), "sw" + (on ? " on" : ""));
      s.style.background = colour;
      s.title = name;
      s.setAttribute("aria-label", "Accent " + name.toLowerCase());
      s.setAttribute("aria-pressed", String(on));
      box.append(s);
    }
    const custom = keyed(document.createElement("input"), "accent-custom");
    custom.type = "color";
    custom.value = D.colour(current || theme().cursor) || "#ff9a55";
    custom.title = "Accent of your own";
    custom.setAttribute("aria-label", "Accent of your own");
    custom.onchange = () => setPrefExt("accent", custom.value);
    box.append(custom);
    return box;
  }

  /* ---------- day and night ---------- */
  function dayNight(into) {
    const d = CFG.daynight || {},
      on = d.on === true,
      names = themeList().map(n => [n, themeLabel(n)]);
    const start = {
      light: themeOf(d.light) ? d.light : "paper",
      dark: themeOf(d.dark) ? d.dark : lum(theme().background) < 0.5 ? themeId(CFG.theme) : "clean",
    };
    const set = values => change(p => (p.daynight = { ...start, ...p.daynight, ...values }));
    const follow = row(
      "Follow the system",
      "A light theme by day and a dark one by night, as your computer is set",
      toggle(on, v => set({ ...start, on: v })),
    );
    keyed(follow.querySelector("button"), "follow");
    into.append(follow);
    if (!on) return;
    const light = row(
        "Light theme",
        "",
        select(names, start.light, v => set({ light: v })),
      ),
      dark = row(
        "Dark theme",
        "",
        select(names, start.dark, v => set({ dark: v })),
      );
    keyed(light.querySelector("select"), "daynight-light");
    keyed(dark.querySelector("select"), "daynight-dark");
    into.append(light, dark);
  }

  /* ---------- text and cursor ---------- */
  function textRows(into, holder) {
    const fonts = D.FONTS[Os.mac ? "mac" : "win"];
    const family = row(
      "Terminal font",
      "Falls back to JetBrains Mono if not installed",
      select(
        (fonts.includes(CFG.font.family) ? fonts : [CFG.font.family, ...fonts]).map(x => [x, x]),
        CFG.font.family,
        v => setPrefExt("font.family", v),
      ),
    );
    keyed(family.querySelector("select"), "font-family");
    // moving a slider shows in the sample at once; letting go stores it
    const range = (key, min, max, step, value, format) => {
      const control = slider(min, max, step, value, format, v => setPrefExt(["font", key].join("."), v));
      const input = keyed(control.querySelector("input"), "font-" + key);
      input.addEventListener("input", () => preview(holder, { ...CFG.font, [key]: +input.value }));
      return control;
    };
    const px = v => v + " px";
    into.append(
      family,
      row("Font size", osT("Also changes with Ctrl + and Ctrl -"), range("size", 9, 30, 1, CFG.font.size, px)),
      row(
        "Font weight",
        "Thin to heavy, as far as the font has it",
        range("weight", 100, 800, 100, CFG.font.weight || 400, String),
      ),
      row(
        "Line height",
        "",
        range("lineHeight", 1, 1.8, 0.05, CFG.font.lineHeight, v => v.toFixed(2)),
      ),
      row(
        "Letter spacing",
        "",
        range("letterSpacing", 0, 2, 0.1, CFG.font.letterSpacing || 0, v => v.toFixed(1)),
      ),
    );
    const shape = row(
      "Cursor shape",
      "",
      select(
        [
          ["bar", "Bar"],
          ["block", "Block"],
          ["underline", "Underline"],
        ],
        CFG.cursor.style,
        v => setPrefExt("cursor.style", v),
      ),
    );
    keyed(shape.querySelector("select"), "cursor-style");
    const blink = row(
      "Blinking cursor",
      "",
      toggle(CFG.cursor.blink, v => setPrefExt("cursor.blink", v)),
    );
    keyed(blink.querySelector("button"), "cursor-blink");
    into.append(shape, blink);
  }

  /* ---------- looks of folders and launchers ---------- */
  const launchers = () => {
    const v = store.get("launchers", []);
    return Array.isArray(v) ? v.filter(l => l && Number.isSafeInteger(l.id)) : [];
  };
  const setRules = rules => change(p => (p.folderLooks = rules));
  function folderLooks(into) {
    const rules = StyleModel.rules(CFG.folderLooks);
    into.append(
      el(
        "p",
        "note",
        "Give a folder or a launcher its own theme or accent, for example red for a live server. Its sessions show a stripe in that colour.",
      ),
    );
    rules.forEach((rule, i) => {
      const box = el("div", "srule"),
        launcher = rule.launcher !== undefined && launchers().find(l => l.id === rule.launcher),
        name = rule.folder || (launcher ? launcher.name || "Untitled launcher" : "A deleted launcher"),
        label = el("span", "srname", (rule.folder ? "Folder " : "Launcher ") + name);
      label.title = name;
      box.style.borderLeftColor = rule.accent || (themeOf(rule.theme) || theme()).cursor;
      const update = values => {
        const next = { ...rule, ...values };
        // a rule with neither would be no rule
        if (!next.theme && !next.accent) next.accent = RED;
        setRules(rules.map((r, j) => (j === i ? next : r)));
      };
      const themes = select([["", "Same theme"], ...themeList().map(n => [n, themeLabel(n)])], rule.theme || "", v =>
        update({ theme: v }),
      );
      keyed(themes, "rule-theme-" + i).setAttribute("aria-label", "Theme for " + name);
      const colours = [["", "Theme's accent"], ...ACCENTS];
      if (rule.accent && !ACCENTS.some(a => a[0] === rule.accent)) colours.push([rule.accent, rule.accent]);
      const accent = select(colours, rule.accent || "", v => update({ accent: v }));
      keyed(accent, "rule-accent-" + i).setAttribute("aria-label", "Accent for " + name);
      const remove = button("Remove", "rule-remove-" + i, () => setRules(rules.filter((r, j) => j !== i)));
      remove.setAttribute("aria-label", "Remove the look of " + name);
      box.append(label, themes, accent, remove);
      into.append(box);
    });
    const form = el("div", "sadd"),
      folder = keyed(document.createElement("input"), "rule-folder"),
      what = select(
        [["", "A folder"], ...launchers().map(l => [String(l.id), "Launcher: " + (l.name || "Untitled")])],
        "",
        v => (folder.hidden = !!v),
      );
    keyed(what, "rule-what").setAttribute("aria-label", "What gets its own look");
    folder.type = "text";
    folder.spellcheck = false;
    folder.value = active && !active.machine && active.cwd ? active.cwd : "";
    folder.placeholder = osT("A folder, e.g. C:\\code\\live");
    folder.setAttribute("aria-label", "Folder");
    const add = () => {
      const path = folder.value.trim(),
        target = what.value ? { launcher: +what.value } : { folder: path };
      if (!what.value && !/^([A-Za-z]:[\\/]|\/|~)/.test(path)) return toast("Type the whole path of a folder", "err");
      if (rules.length >= StyleModel.MAX_RULES) return toast("Remove a look first: there is room for 40", "err");
      setRules([...rules, { ...target, accent: RED }]);
    };
    folder.onkeydown = e => {
      if (e.key === "Enter") add();
      if (e.key !== "Escape") e.stopPropagation();
    };
    form.append(what, folder, button("Give it a look", "rule-add", add));
    into.append(form);
  }

  /* ---------- themes of your own, and files ---------- */
  // every name that is taken, so a new theme never hides another one
  const takenNames = keep =>
    [...Object.keys(THEMES), ...Object.keys(THEMES).map(themeLabel), ...Object.keys(CFG.themes || {})].filter(
      n => n !== keep,
    );
  function startDraft(from, original) {
    const colours = D.completeTheme(from === null ? theme() : themeOf(from)) || D.completeTheme(THEMES.warm),
      name = original || D.freeName(from === null ? "My theme" : themeLabel(from) + " copy", takenNames());
    draft = { original: original || null, name, theme: colours };
    focusKey = "draft-name";
    settingsRefresh();
  }
  // references to a theme follow it when its name changes, and fall back when it is deleted
  function renameRefs(p, from, to) {
    if (p.theme === from) {
      if (to) p.theme = to;
      else delete p.theme;
    }
    for (const key of ["light", "dark"])
      if (p.daynight && p.daynight[key] === from) p.daynight = { ...p.daynight, [key]: to || "" };
    if (p.folderLooks) p.folderLooks = p.folderLooks.map(r => (r.theme === from ? { ...r, theme: to || "" } : r));
  }
  function saveDraft() {
    const wanted = D.cleanName(draft.name);
    if (!wanted) return toast("Give the theme a name", "err");
    const original = draft.original,
      name = D.freeName(wanted, takenNames(original).concat(Object.keys(own()).filter(n => n !== original)));
    if (!original && Object.keys(own()).length >= D.MAX_OWN_THEMES)
      return toast("Delete a theme of your own first: there is room for 50", "err");
    const colours = { ...draft.theme, cursorAccent: draft.theme.background };
    draft = null;
    change(p => {
      p.themes = { ...p.themes };
      if (original && original !== name) {
        delete p.themes[original];
        renameRefs(p, original, name);
      }
      p.themes[name] = colours;
      p.theme = name;
      delete p.accent;
      byHand(p);
    });
    toast("Saved " + name, "ok");
  }
  function textField(key, value, label, max) {
    const input = keyed(document.createElement("input"), key);
    input.type = "text";
    input.value = value;
    input.maxLength = max;
    input.spellcheck = false;
    input.setAttribute("aria-label", label);
    input.onkeydown = e => {
      if (e.key !== "Escape") e.stopPropagation();
    };
    return input;
  }
  function maker(into, holder) {
    into.append(el("h3", "", draft.original ? "Change your theme" : "Make a theme"));
    const name = textField("draft-name", draft.name, "Name of the theme", 40);
    name.oninput = () => (draft.name = name.value);
    name.addEventListener("keydown", e => e.key === "Enter" && saveDraft());
    into.append(row("Name", "", name));
    const colour = key => {
      const label = COLOUR_NAMES[key] || D.words(key).replace(/^./, c => c.toUpperCase()),
        box = el("div", "scolour"),
        picker = keyed(document.createElement("input"), "colour-" + key),
        hex = textField("hex-" + key, draft.theme[key], label + " as #rrggbb", 7);
      picker.type = "color";
      picker.value = draft.theme[key];
      picker.setAttribute("aria-label", label);
      const use = value => {
        draft.theme[key] = value;
        if (key === "background") draft.theme.cursorAccent = value;
        preview(holder);
      };
      picker.oninput = () => use((hex.value = picker.value));
      hex.oninput = () => {
        const value = /^#?[0-9a-f]{6}$/i.test(hex.value.trim()) && D.colour(hex.value);
        if (value) use((picker.value = value));
      };
      box.append(picker, el("span", "", label), hex);
      return box;
    };
    const basics = el("div", "scolours");
    basics.append(...["background", "foreground", "cursor", "selectionBackground"].map(colour));
    const others = el("div", "scolours");
    others.append(...D.ANSI.slice(0, 8).flatMap((k, i) => [colour(k), colour(D.ANSI[i + 8])]));
    into.append(basics, el("h3", "", "The 16 colours"), others);
    const actions = el("div", "acts");
    actions.append(
      button("Cancel", "draft-cancel", () => {
        draft = null;
        focusKey = "make";
        settingsRefresh();
      }),
      button("Save theme", "draft-save", saveDraft, "pill go"),
    );
    into.append(actions);
  }
  function myThemes(into) {
    const mine = own(),
      fromFile = Object.keys(CFG.themes || {}).filter(n => !Object.hasOwn(mine, n));
    for (const name of [...Object.keys(mine), ...fromFile]) {
      const t = themeOf(name);
      if (!t) continue;
      const box = el("div", "srule"),
        dot = el("i", "sdot"),
        label = el("span", "srname", name),
        isMine = Object.hasOwn(mine, name);
      dot.style.background = t.background;
      dot.style.borderColor = t.cursor;
      label.title = name;
      box.append(dot, label);
      if (isMine) box.append(button("Change", "edit-" + name, () => startDraft(name, name)));
      else box.append(el("small", "", "from config.json"));
      box.append(button("Copy", "copy-" + name, () => startDraft(name)));
      if (isMine)
        box.append(
          button("Delete", "delete-" + name, () => {
            change(p => {
              p.themes = { ...p.themes };
              delete p.themes[name];
              renameRefs(p, name, "");
            });
            toast("Deleted " + name + ". Undo brings it back.", "ok");
          }),
        );
      into.append(box);
    }
    const actions = el("div", "acts");
    actions.append(
      button("Make a theme", "make", () => startDraft(null)),
      button("Import theme…", "import", () => J({ t: "styleOpen" })),
      button("Save this look…", "export", saveLook),
    );
    into.append(actions, el("p", "note", "Import reads theme files of iTerm2, Windows Terminal, Ghostty and Chilli."));
  }
  function saveLook() {
    const name = themeLabel(themeId(StyleBoot.followed() || CFG.theme));
    J({
      t: "styleSave",
      name: name.replace(/[^\p{L}\p{N} _-]/gu, "").trim() || "My look",
      text: D.lookFile(name, theme(), CFG.font, CFG.cursor),
    });
  }
  // a chosen file arrived: its themes become the user's own, the first one is put on
  function imported(o) {
    if (o.error) return toast(o.error, "err");
    const result = D.readFile(o.text, o.name);
    if (result.error) return toast(result.error, "err");
    const room = D.MAX_OWN_THEMES - Object.keys(own()).length;
    if (room < 1) return toast("Delete a theme of your own first: there is room for 50", "err");
    const added = [];
    change(p => {
      p.themes = { ...p.themes };
      for (const found of result.themes.slice(0, room)) {
        const name = D.freeName(found.name, takenNames().concat(Object.keys(p.themes)));
        p.themes[name] = found.theme;
        added.push(name);
      }
      p.theme = added[0];
      delete p.accent;
      byHand(p);
      const s = result.themes[0].settings;
      if (s) {
        if (s.accent) p.accent = s.accent;
        if (s.font) p.font = { ...p.font, ...s.font };
        if (s.cursor) p.cursor = { ...p.cursor, ...s.cursor };
      }
    });
    toast(added.length > 1 ? "Imported " + added.length + " themes" : "Imported " + added[0], "ok");
  }
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "styleFile") return imported(o);
    return route0.apply(this, arguments);
  };

  /* ---------- the page ---------- */
  function surpriseMe(name = SURPRISE) {
    const mix = D.surprise();
    change(p => {
      p.themes = { ...p.themes, [name]: mix.theme };
      p.theme = name;
      p.font = { ...mix.font };
      p.cursor = { ...mix.cursor };
      delete p.accent;
      byHand(p);
    });
  }
  /* ---------- effects ---------- */
  function effectRows(into) {
    const add = (key, r) => {
      keyed(r.querySelector("button"), "effect-" + key);
      into.append(r);
    };
    const flag = key =>
      toggle(!!(CFG.effects && CFG.effects[key] === true), v => setPrefExt(["effects", key].join("."), v));
    add(
      "panes",
      row("Dim the other panes", "In a split, the pane you type in stands out with a soft glow", flag("panes")),
    );
    add("fade", row("Colour fade", "A soft wash of the accent colour over the terminal", flag("fade")));
    add(
      "retro",
      row("Retro screen", "Fine lines and darker corners. Off while your computer asks for less motion", flag("retro")),
    );
  }
  /* ---------- background picture: not part of Undo, because switching it off removes Chilli's copy ---------- */
  function moodCard(m) {
    const t = THEMES[m.theme],
      on = D.moodOf(themeId(CFG.theme), prefsStore.get().accent, CFG.scene) === m.id && !StyleBoot.followed(),
      card = button("", "mood-" + m.id, () => setMood(m), "slook smood" + (on ? " on" : ""));
    card.setAttribute("aria-pressed", String(on));
    card.setAttribute("aria-label", "Mood " + m.name + ": " + m.about);
    const screen = el("span", "sscreen");
    paint(screen, t, m.font);
    thumb(screen, m.scene);
    screen.append(line([["❯ ", t.cursor], ["ls  "], ["src  ", t.blue], ["run.sh", t.green]]));
    const label = el("span", "slabel");
    label.append(el("b", "", m.name), el("small", "", m.about));
    card.append(screen, label);
    return card;
  }
  const setMood = m =>
    change(p => {
      Object.assign(p, D.moodPrefs(p, m));
      delete p.accent;
      byHand(p);
    });
  const thumbs = {}; // small pictures of the scenes, drawn once and one after the other
  let drawing = Promise.resolve();
  function thumb(box, id) {
    box.style.backgroundSize = "cover";
    box.style.backgroundPosition = "center";
    const show = () => (box.style.backgroundImage = `url("${thumbs[id]}")`);
    if (thumbs[id]) return show();
    drawing = drawing
      .then(() => new Promise(r => setTimeout(r, 0)))
      .then(() => {
        thumbs[id] ||= Scenes.draw(id, 360).toDataURL("image/jpeg", 0.85);
        show();
      });
  }
  function backgroundRow(into) {
    const now = Wallpaper.chosen(),
      row = el("div", "sbacks");
    row.setAttribute("role", "group");
    row.setAttribute("aria-label", "Background");
    const add = (id, name) => {
      const b = button(
          "",
          "back-" + (id || "none"),
          () => (Wallpaper.choose(id), settingsRefresh()),
          "sback" + (now === id ? " on" : ""),
        ),
        box = el("span");
      if (id && id !== "own") thumb(box, id);
      b.append(box, el("small", "", name));
      b.setAttribute("aria-pressed", String(now === id));
      row.append(b);
    };
    add("", "None");
    if (Wallpaper.hasOwn()) add("own", "Your picture");
    for (const id of Scenes.names()) add(id, Scenes.title(id));
    into.append(row);
  }
  function pictureRows(into) {
    const now = Wallpaper.settings();
    const choose = button(now.on && !now.scene ? "Change picture…" : "Choose picture…", "wall-pick", () =>
      J({ t: "wallPick" }),
    );
    const note = !now.on
      ? "Off. A PNG, JPEG or WebP file of yours; Chilli keeps its own copy of it"
      : Wallpaper.shown() < now.strength
        ? "Faded to " + Math.round(Wallpaper.shown() * 100) + "% so that text stays readable"
        : "Chilli fades it as far as text needs to stay readable";
    into.append(row("Background picture", note, choose));
    if (Wallpaper.hasBefore())
      into.append(
        row(
          "The picture before",
          "An agent changed the background. Yours is kept until you choose another one",
          button("Bring back", "wall-back", () => Wallpaper.back()),
        ),
      );
    if (!now.on) return;
    const range = (key, min, max, step, format) => {
      const control = slider(min, max, step, now[key], format, v => {
        Wallpaper.set({ [key]: v });
        settingsRefresh();
      });
      const input = keyed(control.querySelector("input"), "wall-" + key);
      input.addEventListener("input", () => Wallpaper.set({ [key]: +input.value }));
      return control;
    };
    into.append(
      row(
        "Picture strength",
        "",
        range("strength", 0.05, 0.6, 0.05, v => Math.round(v * 100) + "%"),
      ),
      row(
        "Picture blur",
        "",
        range("blur", 0, 20, 1, v => v + " px"),
      ),
      row(
        "Remove the picture",
        now.scene ? "The background is plain again" : "Chilli's copy is deleted; your file stays",
        button("Remove", "wall-remove", () => {
          Wallpaper.remove();
          settingsRefresh();
        }),
      ),
    );
  }
  // Other parts add their own section: push { title, build(into) } on window.styleSections, at any time. They are drawn after
  // "Effects"; Undo and Back to normal already cover the setting "prompt.style".
  const sections = window.styleSections || (window.styleSections = []);
  function page() {
    const root = el("div", "stylepage"),
      top = el("div", "stop"),
      holder = el("div", "spreview");
    preview(holder);
    const bar = el("div", "sbar");
    const undo = button("Undo", "undo", () => StyleBoot.undo());
    undo.disabled = !StyleBoot.canUndo();
    undo.title = undo.disabled ? "Nothing to undo yet" : "Take back the last change of the look";
    const surprise = button("Surprise me", "surprise", () => surpriseMe());
    surprise.title = "A new mix of colours, font and cursor";
    const normal = button("Back to normal", "normal", () => {
      StyleBoot.reset();
      Wallpaper.choose(""); // a picture of the user stays, it can be chosen again
      toast("Back to normal. Your themes and folder looks stay.", "ok");
    });
    normal.title = "Theme, accent, text and cursor as before you changed them";
    bar.append(undo, surprise, normal);
    top.append(holder, bar);
    root.append(top);
    if (draft) maker(root, holder);
    else {
      const moods = el("div", "slooks smoods");
      moods.append(...D.MOODS.map(moodCard));
      root.append(
        el("h3", "", "Moods"),
        el(
          "p",
          "note",
          "Colours, text and a background in one click. Undo takes it back. Or ask Claude: \u201cmake Chilli feel like a rainy evening\u201d.",
        ),
        moods,
        el("h3", "", "Background"),
      );
      backgroundRow(root);
      pictureRows(root);
      const looks = el("div", "slooks");
      looks.append(...D.LOOKS.map(lookCard));
      root.append(el("h3", "", "Ready-made looks"), looks, el("h3", "", "Theme"), themeGrid());
      root.append(el("h3", "", "Accent colour"), accents());
      root.append(el("h3", "", "Text and cursor"));
      textRows(root, holder);
      for (const s of sections) {
        root.append(el("h3", "", s.title));
        s.build(root);
      }
      const fold = SettingsUi.more(root, "More looks: effects, day and night, own themes, folders");
      fold.append(el("h3", "", "Effects"));
      effectRows(fold);
      fold.append(el("h3", "", "Day and night"));
      dayNight(fold);
      fold.append(el("h3", "", "Your own themes"));
      myThemes(fold);
      fold.append(el("h3", "", "Folders and launchers"));
      folderLooks(fold);
    }
    root.addEventListener("focusin", e => (focusKey = e.target.dataset.k || ""));
    // WebKit on a Mac lets Tab pass over buttons unless a system setting says otherwise: here it reaches every choice
    if (Os.mac)
      root.addEventListener("keydown", e => {
        if (e.key !== "Tab" || e.metaKey || e.ctrlKey || e.altKey) return;
        const all = [...root.querySelectorAll("button, input, select")].filter(x => !x.disabled && x.offsetParent),
          next = all[all.indexOf(e.target) + (e.shiftKey ? -1 : 1)];
        if (!next) return;
        e.preventDefault();
        next.focus();
        next.scrollIntoView({ block: "nearest" });
      });
    // the whole page is drawn again after a change: the keyboard stays where it was
    queueMicrotask(() => {
      if (!focusKey || !root.isConnected || (document.activeElement && document.activeElement !== document.body))
        return;
      const back = [...root.querySelectorAll("[data-k]")].find(e => e.dataset.k === focusKey);
      if (back) back.focus({ preventScroll: true });
    });
    return root;
  }

  /* ---------- what an agent may do (web/uiagent-control.js); every change can be undone ---------- */
  const ruleText = r => (r.accent || r.theme) + " " + (r.folder || "launcher " + r.launcher);
  const OWNERS =
    "refused: looks of folders and launchers are the owner's warning signs; only the owner changes them, in Settings > Appearance";
  const agent = {
    looks: () => D.LOOKS.map(l => l.id),
    look: () => D.lookOf(themeId(CFG.theme), prefsStore.get().accent, CFG.font, CFG.cursor, CFG.effects),
    setLook(id) {
      if (id === null) return StyleBoot.reset();
      const l = D.LOOKS.find(x => x.id === id);
      change(p => {
        Object.assign(p, D.lookPrefs(p, l));
        delete p.accent;
        byHand(p);
      });
    },
    moods: () => D.MOODS.map(m => m.id),
    mood: () => D.moodOf(themeId(CFG.theme), prefsStore.get().accent, CFG.scene),
    setMood: id => (id === null ? StyleBoot.reset() : setMood(D.MOODS.find(m => m.id === id))),
    backgrounds: () => ["none", ...(Wallpaper.hasOwn() ? ["own"] : []), ...Scenes.names()],
    background: () => Wallpaper.chosen() || "none",
    setBackground: id => Wallpaper.choose(id === null || id === "none" ? "" : id),
    follows: () => !!(CFG.daynight && CFG.daynight.on),
    follow(on) {
      const d = CFG.daynight || {};
      change(p => {
        p.daynight = { light: d.light || "paper", dark: d.dark || "clean", ...p.daynight, on: on === true };
      });
    },
    colour(text) {
      if (text === null) return { error: "say which colour: name=#rrggbb" };
      const [key, value] = String(text).split("="),
        colour = D.colour(value);
      if (!D.THEME_KEYS.includes(key) || !colour) return { error: "not name=#rrggbb, e.g. background=#101010" };
      // the theme on the screen, which is another one while day and night follow the system
      const current = themeId(StyleBoot.followed() || CFG.theme),
        // a theme that a folder or launcher uses is copied, not changed
        mine = Object.hasOwn(own(), current) && !StyleModel.rules(CFG.folderLooks).some(r => r.theme === current),
        name = mine ? current : D.freeName("My theme", takenNames().concat(Object.keys(own()))),
        next = { ...D.completeTheme(theme()), [key]: colour };
      next.cursorAccent = next.background;
      // an agent must not be able to make what a session prints invisible
      if (C.contrast(next.foreground, next.background) < 3)
        return { error: "refused: the text would be very hard to read on the background" };
      const before = D.weakColours(D.completeTheme(theme()), () => 1.8),
        weak = D.weakColours(next, () => 1.8).filter(k => k === key || !before.includes(k));
      if (weak.length || (key === "cursor" && C.contrast(next.cursor, next.background) < 1.8))
        return { error: "refused: very hard to see on the background: " + (weak.join(", ") || "cursor") };
      if (!mine && Object.keys(own()).length >= D.MAX_OWN_THEMES) return { error: "there is room for 50 themes" };
      change(p => {
        p.themes = { ...p.themes, [name]: next };
        p.theme = name;
        if (key === "cursor") delete p.accent;
        byHand(p);
      });
    },
    save(text) {
      const wanted = D.cleanName(text);
      if (!wanted) return { error: "that is not a name for a theme" };
      if (Object.keys(own()).length >= D.MAX_OWN_THEMES) return { error: "there is room for 50 themes" };
      const name = D.freeName(wanted, takenNames().concat(Object.keys(own()))),
        colours = D.completeTheme(theme());
      change(p => {
        p.themes = { ...p.themes, [name]: colours };
        p.theme = name;
        delete p.accent;
        byHand(p);
      });
    },
    ownThemes: () => Object.keys(own()),
    remove(name) {
      if (name === null) return { error: "say which theme" };
      if (StyleModel.rules(CFG.folderLooks).some(r => r.theme === name)) return { error: OWNERS };
      change(p => {
        p.themes = { ...p.themes };
        delete p.themes[name];
        renameRefs(p, name, "");
      });
    },
    folders: () => StyleModel.rules(CFG.folderLooks).map(ruleText).join("; "),
    folder: () => ({ error: OWNERS }),
    surprise() {
      // a folder or launcher may use the last mix: it keeps its colours, the new mix gets a name of its own
      const used = StyleModel.rules(CFG.folderLooks).some(r => r.theme === SURPRISE);
      surpriseMe(used ? D.freeName(SURPRISE, takenNames().concat(Object.keys(own()))) : SURPRISE);
    },
    undo() {
      if (StyleBoot.undoChangesFolderLooks()) return { error: OWNERS };
      return StyleBoot.undo() ? undefined : { error: "nothing to undo" };
    },
  };

  window.StylePage = { page, sections, surprise: surpriseMe, imported, agent };
})();
