/* What the Style page knows: the ready-made looks, the contrast check, "Surprise me", and reading and writing theme files.
   Loaded on first use; tests/test-style.js runs it in node. Imported files are hostile: only known keys are read, every
   colour is checked, every number bounded and every name cleaned. Nothing in a file can name a program, a path or an address. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory(require("./themes.js"));
  else root.StyleData = factory({ THEMES, lum, shade, contrast });
})(typeof self !== "undefined" ? self : this, function (C) {
  "use strict";
  const MAX_FILE_BYTES = 256 * 1024,
    MAX_THEMES_PER_FILE = 20,
    MAX_OWN_THEMES = 50,
    MAX_NAME = 40;
  const COLOURS = ["black", "red", "green", "yellow", "blue", "magenta", "cyan", "white"],
    bright = n => "bright" + n[0].toUpperCase() + n.slice(1),
    ANSI = [...COLOURS, ...COLOURS.map(bright)],
    THEME_KEYS = ["background", "foreground", "cursor", "selectionBackground", ...ANSI];
  // shipped with Chilli, or on every Windows or every Mac
  const FONTS = {
    mac: ["JetBrains Mono", "Menlo", "Monaco", "SF Mono", "Fira Code", "Source Code Pro", "Courier New"],
    win: [
      "JetBrains Mono",
      "Cascadia Mono",
      "Cascadia Code",
      "Consolas",
      "Fira Code",
      "Source Code Pro",
      "Lucida Console",
      "Courier New",
    ],
  };
  const ALL_FONTS = [...new Set([...FONTS.mac, ...FONTS.win])];
  const NUMBERS = { size: [9, 30], weight: [100, 800], lineHeight: [1, 1.8], letterSpacing: [0, 2] };
  const CURSORS = ["bar", "block", "underline"];

  const look = (id, name, about, theme, size, weight, lineHeight, letterSpacing, style, blink, family, effects) => ({
    effects: { fade: false, retro: false, ...effects },
    id,
    name,
    about,
    theme,
    font: { family: family || "JetBrains Mono", size, weight, lineHeight, letterSpacing },
    cursor: { style, blink },
  });
  const LOOKS = [
    look("clean", "Clean", "Calm and roomy", "clean", 14, 400, 1.3, 0, "bar", false),
    look("neon", "Neon", "Bright on deep violet", "neon", 14, 500, 1.25, 0.2, "block", true),
    look("paper", "Paper", "Warm and light, for daytime", "paper", 15, 400, 1.35, 0, "underline", false),
    look("forest", "Forest night", "Soft greens, easy at night", "forest", 14, 300, 1.4, 0, "block", false),
    look("amber", "Retro amber", "An old amber screen", "amber", 15, 700, 1.2, 0, "block", true, "Courier New"),
    look("chilli", "Chilli", "Warm and sharp", "warm", 14, 400, 1.2, 0, "bar", true),
    look("aurora", "Aurora", "Northern lights over deep blue", "aurora", 14, 400, 1.35, 0, "bar", true, "", {
      fade: true,
    }),
    look("synthwave", "Synthwave", "Sunset neon on a retro screen", "synthwave", 14, 500, 1.3, 0.2, "block", true, "", {
      fade: true,
      retro: true,
    }),
    look("phosphor", "Phosphor", "A green screen from long ago", "phosphor", 15, 500, 1.2, 0, "block", true, "", {
      retro: true,
    }),
  ];
  // a look and a background that Chilli draws (web/scenes.js), in one click
  const mood = (id, name, about, scene, ...rest) => ({ ...look(id, name, about, ...rest), scene });
  const MOODS = [
    mood("space", "Deep space", "Violet clouds and stars", "nebula", "neon", 14, 400, 1.3, 0, "bar", true),
    mood(
      "northern",
      "Northern lights",
      "Green light over dark hills",
      "aurora",
      "aurora",
      14,
      400,
      1.35,
      0,
      "bar",
      true,
    ),
    mood(
      "sunset",
      "Neon sunset",
      "The eighties, with a grid",
      "synthwave",
      "synthwave",
      14,
      500,
      1.3,
      0.2,
      "block",
      true,
    ),
    mood("city", "City at night", "Lit windows under the moon", "city", "tokyo-night", 14, 400, 1.3, 0, "bar", true),
    mood("ocean", "Moonlit sea", "Quiet water, deep blue", "ocean", "midnight", 14, 400, 1.35, 0, "underline", true),
    mood(
      "mountains",
      "Misty mountains",
      "Soft greens and fog",
      "mountains",
      "forest",
      14,
      400,
      1.35,
      0,
      "block",
      false,
    ),
    mood("rain", "Rainy evening", "Street lights behind wet glass", "rain", "charcoal", 14, 400, 1.35, 0, "bar", true),
    mood("fire", "By the fire", "Embers in the dark", "embers", "coal", 14, 400, 1.3, 0, "block", true),
    mood("morning", "Soft morning", "Light and calm, for daytime", "dawn", "paper", 15, 400, 1.35, 0, "bar", false),
  ];
  const moodPrefs = (prefs, m) => ({ ...lookPrefs(prefs, m), scene: m.scene });
  // the mood these settings are, or "". Another font size or cursor is still the same mood
  const moodOf = (theme, accent, scene) => {
    const m = MOODS.find(x => !accent && x.theme === theme && x.scene === scene);
    return m ? m.id : "";
  };
  // the preferences one click on a ready-made look stores
  const lookPrefs = (prefs, l) => {
    const out = { ...prefs, theme: l.theme, font: { ...l.font }, cursor: { ...l.cursor } };
    // the dimmed panes are the user's own choice and stay
    out.effects = { ...out.effects, ...l.effects };
    delete out.accent;
    return out;
  };
  // the ready-made look these settings are, or ""
  const lookOf = (theme, accent, font, cursor, effects) => {
    const l = LOOKS.find(
      x =>
        !accent &&
        x.theme === theme &&
        Object.entries(x.font).every(([k, v]) => (font[k] || 0) === v) &&
        x.cursor.style === cursor.style &&
        x.cursor.blink === cursor.blink &&
        Object.entries(x.effects).every(([k, v]) => !!(effects && effects[k]) === v),
    );
    return l ? l.id : "";
  };

  /* ---------- colours ---------- */
  function colour(value) {
    if (typeof value !== "string" || value.length > 9) return "";
    const short = /^#?([0-9a-f])([0-9a-f])([0-9a-f])$/i.exec(value.trim());
    if (short) return ("#" + short.slice(1).map(c => c + c)).replace(/,/g, "").toLowerCase();
    const long = /^#?([0-9a-f]{6})$/i.exec(value.trim());
    return long ? "#" + long[1].toLowerCase() : "";
  }
  const words = key => key.replace(/[A-Z]/g, c => " " + c.toLowerCase());
  // what is hard to see in a theme, as sentences; empty = fine
  // the colours that are close to the background, below "least"; black on a dark theme and white on a light one are meant to be
  function weakColours(t, least) {
    const skip = C.lum(t.background) >= 0.5 ? ["white", "brightWhite"] : ["black"];
    return ANSI.filter(k => !skip.includes(k) && C.contrast(t[k], t.background) < least(k));
  }
  function problems(t) {
    const out = [],
      bg = t.background,
      text = C.contrast(t.foreground, bg);
    if (text < 3) out.push("Text is very hard to read on this background.");
    else if (text < 4.5) out.push("Text is hard to read on this background.");
    if (C.contrast(t.cursor, bg) < 2.5) out.push("The cursor is hard to see on this background.");
    if (C.contrast(t.foreground, t.selectionBackground) < 3) out.push("Selected text is hard to read.");
    else if (C.contrast(t.selectionBackground, bg) < 1.12) out.push("A selection is hard to see.");
    const weak = weakColours(t, k => (k === "brightBlack" ? 2.5 : 3));
    if (weak.length) out.push("Hard to read on this background: " + weak.map(words).join(", ") + ".");
    return out;
  }
  const mix = (a, b, part) =>
    "#" +
    [1, 3, 5]
      .map(i => Math.round(parseInt(a.slice(i, i + 2), 16) * (1 - part) + parseInt(b.slice(i, i + 2), 16) * part))
      .map(n => n.toString(16).padStart(2, "0"))
      .join("");
  // a full theme from the colours a file gave; null without a background and a text colour
  function completeTheme(part) {
    const t = {};
    for (const k of THEME_KEYS) {
      const c = colour(part && part[k]);
      if (c) t[k] = c;
    }
    if (!t.background || !t.foreground) return null;
    const base = C.THEMES[C.lum(t.background) < 0.5 ? "warm" : "light"];
    t.cursor = t.cursor || t.foreground;
    t.selectionBackground = t.selectionBackground || mix(t.background, t.foreground, 0.22);
    for (const n of COLOURS) {
      t[n] = t[n] || base[n];
      t[bright(n)] = t[bright(n)] || (part && colour(part[n])) || base[bright(n)];
    }
    t.cursorAccent = t.background;
    return t;
  }

  /* ---------- a background picture ---------- */
  // What a colour becomes with the picture's pixel over it at this strength: "screen" lightens (dark themes), else it darkens.
  const under = (colourUnder, pixel, strength, screen) =>
    "#" +
    [1, 3, 5]
      .map(i => {
        const c = parseInt(colourUnder.slice(i, i + 2), 16) / 255,
          p = parseInt(pixel.slice(i, i + 2), 16) / 255,
          mixed = screen ? c + strength * p * (1 - c) : c * (1 - strength * (1 - p));
        return Math.round(mixed * 255)
          .toString(16)
          .padStart(2, "0");
      })
      .join("");
  // The strongest the picture may be, at most `wanted`, with text and colours still as readable as needed. `pixel` is the
  // worst one of the picture: its brightest with "screen", its darkest without.
  function pictureStrength(t, pixel, screen, wanted) {
    const needs = [["foreground", 4.5], ...["red", "green", "yellow", "blue", "magenta", "cyan"].map(k => [k, 3])].map(
      // a theme that is already below a limit keeps almost what it has
      ([k, atLeast]) => [k, Math.min(atLeast, C.contrast(t[k], t.background) * 0.95)],
    );
    for (let strength = Math.round(wanted * 100); strength > 0; strength--) {
      const bg = under(t.background, pixel, strength / 100, screen);
      if (needs.every(([k, atLeast]) => C.contrast(under(t[k], pixel, strength / 100, screen), bg) >= atLeast))
        return strength / 100;
    }
    return 0;
  }

  /* ---------- names ---------- */
  function cleanName(value) {
    if (typeof value !== "string") return "";
    const name = value
      .slice(0, 400)
      // control, direction and other invisible characters, and lone halves of a pair
      .replace(/[\p{Cc}\p{Cf}\p{Cs}\p{Co}\p{Zl}\p{Zp}]/gu, "")
      .replace(/\s+/g, " ")
      .trim();
    const short = [...name].slice(0, MAX_NAME).join("").trim();
    // a name that every object already has would not be stored as a theme
    return short in {} || short === "prototype" ? "" : short;
  }
  // the name, or with a number when it is taken
  function freeName(wanted, taken) {
    const used = new Set(taken.map(n => n.toLowerCase())),
      base = cleanName(wanted) || "My theme";
    if (!used.has(base.toLowerCase())) return base;
    for (let i = 2; ; i++) {
      const name = [...base].slice(0, MAX_NAME - 4).join("") + " " + i;
      if (!used.has(name.toLowerCase())) return name;
    }
  }

  /* ---------- "Surprise me" ---------- */
  function hsl(h, s, l) {
    const a = s * Math.min(l, 1 - l),
      f = n => {
        const k = (n + h / 30) % 12;
        return Math.round(255 * (l - a * Math.max(-1, Math.min(k - 3, 9 - k, 1))))
          .toString(16)
          .padStart(2, "0");
      };
    return "#" + f(0) + f(8) + f(4);
  }
  // the colour of this hue, lighter or darker until it reads well enough on the background
  function readable(h, s, l, bg, atLeast) {
    const step = C.lum(bg) < 0.5 ? 0.03 : -0.03;
    let c = hsl(h, s, l);
    while (C.contrast(c, bg) < atLeast && l > 0.03 && l < 0.97) c = hsl(h, s, (l += step));
    return c;
  }
  function surprise(random = Math.random) {
    const one = list => list[Math.floor(random() * list.length)],
      dark = random() < 0.75,
      hue = random() * 360,
      background = hsl(hue, 0.18 + random() * 0.16, dark ? 0.07 + random() * 0.04 : 0.95 + random() * 0.02),
      light = dark ? 0.68 : 0.36,
      accent = (hue + one([30, 150, 180, 210, 330])) % 360;
    let part = dark ? 0.3 : 0.2,
      selectionBackground = mix(background, hsl(accent, 0.7, 0.5), part);
    while (C.contrast(selectionBackground, background) < 1.2 && part < 0.6)
      selectionBackground = mix(background, hsl(accent, 0.7, 0.5), (part += 0.05));
    const t = {
      background,
      foreground: readable(hue, 0.2, dark ? 0.88 : 0.16, background, 10),
      cursor: readable(accent, 0.9, dark ? 0.66 : 0.42, background, 4),
      selectionBackground,
      black: hsl(hue, 0.2, dark ? 0.17 : 0.18),
      white: dark ? hsl(hue, 0.15, 0.8) : hsl(hue, 0.2, 0.83),
      brightBlack: readable(hue, 0.12, dark ? 0.5 : 0.42, background, 3.2),
      brightWhite: dark ? hsl(hue, 0.2, 0.96) : hsl(hue, 0.2, 0.9),
    };
    const hues = { red: 4, green: 118, yellow: 42, blue: 216, magenta: 296, cyan: 184 };
    for (const [name, h] of Object.entries(hues)) {
      const jitter = h + (random() - 0.5) * 16;
      t[name] = readable(jitter, 0.66, light, background, 4.5);
      t[bright(name)] = readable(jitter, 0.8, dark ? light + 0.1 : light - 0.04, background, 4.5);
    }
    t.cursorAccent = background;
    return {
      theme: t,
      font: {
        family: "JetBrains Mono",
        size: one([13, 14, 14, 15]),
        weight: dark ? one([300, 400, 400, 500]) : one([400, 500]),
        lineHeight: one([1.2, 1.3, 1.35]),
        letterSpacing: one([0, 0, 0.2]),
      },
      cursor: { style: one(CURSORS), blink: random() < 0.5 },
    };
  }

  /* ---------- theme and look files ---------- */
  // only the settings a look may carry, each within its bounds
  function cleanSettings(o) {
    const out = {},
      font = o && typeof o.font === "object" && o.font,
      cursor = o && typeof o.cursor === "object" && o.cursor;
    if (font) {
      const f = {};
      if (ALL_FONTS.includes(font.family)) f.family = font.family;
      for (const [k, [min, max]] of Object.entries(NUMBERS))
        if (typeof font[k] === "number" && isFinite(font[k])) f[k] = Math.min(max, Math.max(min, font[k]));
      if (Object.keys(f).length) out.font = f;
    }
    if (cursor) {
      const c = {};
      if (CURSORS.includes(cursor.style)) c.style = cursor.style;
      if (typeof cursor.blink === "boolean") c.blink = cursor.blink;
      if (Object.keys(c).length) out.cursor = c;
    }
    const accent = colour(o && o.accent);
    if (accent) out.accent = accent;
    return out;
  }
  // Comments and a comma too many are fine, as in the settings file of Windows Terminal. One pass over the text.
  function relaxedJson(text) {
    let out = "",
      i = 0;
    while (i < text.length) {
      const c = text[i];
      if (c === '"') {
        let j = i + 1;
        while (j < text.length && text[j] !== '"') j += text[j] === "\\" ? 2 : 1;
        out += text.slice(i, j + 1);
        i = j + 1;
      } else if (c === "/" && text[i + 1] === "/") {
        const end = text.indexOf("\n", i);
        i = end < 0 ? text.length : end;
      } else if (c === "/" && text[i + 1] === "*") {
        const end = text.indexOf("*/", i + 2);
        i = end < 0 ? text.length : end + 2;
      } else if (c === ",") {
        let j = i + 1;
        while (j < text.length && /\s/.test(text[j])) j++;
        if (text[j] !== "}" && text[j] !== "]") out += c;
        i++;
      } else {
        out += c;
        i++;
      }
    }
    return JSON.parse(out);
  }
  function fromJson(text, fileName) {
    const o = relaxedJson(text);
    if (!o || typeof o !== "object") return [];
    if (o.chilliLook) return [{ name: o.name || fileName, colours: o.theme, settings: cleanSettings(o) }];
    const schemes = Array.isArray(o.schemes) ? o.schemes : [o];
    return schemes.slice(0, MAX_THEMES_PER_FILE).map(s => {
      const colours = {};
      if (s && typeof s === "object") {
        for (const k of THEME_KEYS) colours[k] = s[k];
        colours.cursor = s.cursorColor || s.cursor;
        colours.magenta = s.purple || s.magenta;
        colours.brightMagenta = s.brightPurple || s.brightMagenta;
      }
      return { name: (s && s.name) || fileName, colours };
    });
  }
  // An iTerm2 file is a property list in XML. It is read here tag by tag, so there is nothing that could fetch or expand
  // an entity; a file that declares one is refused.
  function fromPlist(text, fileName) {
    if (/<!ENTITY/i.test(text) || /<!DOCTYPE[^>[]{0,1000}\[/i.test(text)) return [];
    const names = { "Background Color": "background", "Foreground Color": "foreground", "Cursor Color": "cursor" };
    names["Selection Color"] = "selectionBackground";
    ANSI.forEach((k, i) => (names["Ansi " + i + " Color"] = k));
    const colours = {};
    let depth = 0, // of <dict>
      tag = "", // the element whose text comes next
      entry = "", // the colour being read
      part = "",
      rgb = {};
    let i = 0;
    while (i < text.length) {
      const open = text.indexOf("<", i);
      if (open < 0) break;
      if (text.startsWith("<!--", open)) {
        const end = text.indexOf("-->", open + 4);
        i = end < 0 ? text.length : end + 3;
        continue;
      }
      const close = text.indexOf(">", open);
      if (close < 0) break;
      const value = text.slice(i, open).trim(),
        inner = text.slice(open + 1, close);
      i = close + 1;
      if (inner === "/key") {
        if (depth === 1) entry = value;
        else if (depth === 2) part = value;
      } else if (depth === 2 && (inner === "/real" || inner === "/integer")) {
        const channel = /^(Red|Green|Blue) Component$/.exec(part);
        if (channel) rgb[channel[1]] = Number(value);
      } else if (inner === "dict") {
        depth++;
        if (depth === 2) rgb = {};
      } else if (inner === "/dict") {
        const channels = [rgb.Red, rgb.Green, rgb.Blue];
        if (depth === 2 && Object.hasOwn(names, entry) && channels.every(n => n >= 0 && n <= 1))
          colours[names[entry]] =
            "#" +
            channels
              .map(n =>
                Math.round(n * 255)
                  .toString(16)
                  .padStart(2, "0"),
              )
              .join("");
        depth--;
      }
    }
    return [{ name: fileName, colours }];
  }
  function fromGhostty(text, fileName) {
    const colours = {},
      names = { background: "background", foreground: "foreground", "cursor-color": "cursor" };
    names["selection-background"] = "selectionBackground";
    for (const line of text.split("\n")) {
      // only "key = value"; a line with anything else, or a key that is not a colour, is left out
      const m = /^\s*([a-z-]{1,30})\s*=(.{0,40})$/.exec(line.length > 200 ? "" : line.replace(/\r$/, ""));
      if (!m) continue;
      const value = m[2].trim().replace(/^"(.*)"$/, "$1");
      if (m[1] === "palette") {
        const p = /^(\d{1,2})\s*=\s*(#?[0-9a-fA-F]{3,6})\s*$/.exec(value);
        if (p && +p[1] < 16) colours[ANSI[+p[1]]] = p[2];
      } else if (Object.hasOwn(names, m[1])) colours[names[m[1]]] = value;
    }
    return [{ name: fileName, colours }];
  }
  // { themes: [{ name, theme, settings }] } or { error: sentence }
  function readFile(text, fileName) {
    if (typeof text !== "string") return { error: "That file could not be read." };
    if (text.length > MAX_FILE_BYTES) return { error: "That file is too large for a theme (more than 256 KB)." };
    const name =
        String(fileName || "")
          .slice(0, 300)
          .replace(/(\.chilli-look)?\.[A-Za-z0-9]{1,16}$/, "") || "Imported",
      body = text.replace(/^\uFEFF/, "").trimStart();
    if (body.startsWith("bplist"))
      return { error: "This is a binary file. Export it from iTerm2 again as a .itermcolors file." };
    let found = [];
    try {
      if (body.startsWith("<")) found = fromPlist(body, name);
      else if (body.startsWith("{") || body.startsWith("//")) found = fromJson(body, name);
      else found = fromGhostty(body, name);
    } catch {
      found = []; // damaged: the same answer as a file of another kind
    }
    const themes = [];
    for (const f of found) {
      const theme = completeTheme(f.colours);
      if (theme) themes.push({ name: cleanName(f.name) || "Imported", theme, settings: f.settings || null });
    }
    return themes.length
      ? { themes }
      : { error: "No theme was found in that file. It needs a background and a text colour." };
  }
  // the file "Save this look" writes
  function lookFile(name, theme, font, cursor) {
    const colours = {};
    for (const k of THEME_KEYS) {
      const c = colour(theme[k]);
      if (c) colours[k] = c;
    }
    const settings = cleanSettings({ font, cursor });
    return JSON.stringify({ chilliLook: 1, name: cleanName(name) || "My look", theme: colours, ...settings }, null, 2);
  }
  return {
    MAX_FILE_BYTES,
    MAX_OWN_THEMES,
    THEME_KEYS,
    ANSI,
    FONTS,
    CURSORS,
    LOOKS,
    lookPrefs,
    lookOf,
    MOODS,
    moodPrefs,
    moodOf,
    colour,
    pictureStrength,
    under,
    words,
    problems,
    weakColours,
    completeTheme,
    cleanName,
    freeName,
    surprise,
    cleanSettings,
    readFile,
    lookFile,
  };
});
