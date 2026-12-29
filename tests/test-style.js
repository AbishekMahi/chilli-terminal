// The rules of the Style page (web/style-model.js, web/style-data.js): contrast, ready-made looks, theme files (good, broken,
// hostile, huge), Undo, day and night, the looks of folders.   node tests/test-style.js
"use strict";
const assert = require("assert"),
  M = require("../web/style-model.js"),
  D = require("../web/style-data.js"),
  { THEMES } = require("../web/themes.js");
let ok = 0,
  bad = 0;
function t(name, fn) {
  try {
    fn();
    ok++;
  } catch (e) {
    bad++;
    console.log("FAIL " + name + ": " + e.message);
  }
}
let seed = 1;
const random = () => (seed = (seed * 16807) % 2147483647) / 2147483647;

/* ---------- looks and contrast ---------- */
t("there are nine looks with names of their own", () => {
  assert.strictEqual(D.LOOKS.length, 9);
  assert.strictEqual(new Set(D.LOOKS.map(l => l.theme)).size, 9);
});
for (const l of D.LOOKS) {
  t("look " + l.id + " is readable", () => assert.deepStrictEqual(D.problems(THEMES[l.theme]), []));
  t("look " + l.id + " is found again from its settings", () =>
    assert.strictEqual(D.lookOf(l.theme, "", l.font, l.cursor, l.effects), l.id),
  );
  t("look " + l.id + " uses a font that is shipped or on both systems", () =>
    assert.ok(["JetBrains Mono", "Courier New"].includes(l.font.family)),
  );
  t("look " + l.id + " stays within what the settings take", () =>
    assert.deepStrictEqual(D.cleanSettings(l), { font: l.font, cursor: l.cursor }),
  );
}
t("Surprise me is readable, 2000 times", () => {
  for (let i = 0; i < 2000; i++) {
    const mix = D.surprise(random);
    assert.deepStrictEqual(D.problems(mix.theme), [], JSON.stringify(mix.theme));
    assert.deepStrictEqual(D.cleanSettings(mix), { font: mix.font, cursor: mix.cursor });
  }
});
t("hard to read text is said in plain words", () => {
  const t1 = { ...THEMES.clean, foreground: "#222222" };
  assert.ok(D.problems(t1).includes("Text is very hard to read on this background."));
  assert.ok(
    D.problems({ ...THEMES.clean, foreground: "#6b6f78" }).includes("Text is hard to read on this background."),
  );
  assert.deepStrictEqual(
    D.weakColours({ ...THEMES.clean, red: THEMES.clean.background, black: THEMES.clean.background }, () => 1.8),
    ["red"],
    "black may be close to a dark background, red may not",
  );
  assert.ok(D.problems({ ...THEMES.clean, blue: "#16181d" }).some(s => s.endsWith(": blue.")));
  assert.ok(D.problems({ ...THEMES.clean, cursor: "#15171c" }).some(s => s.startsWith("The cursor")));
});
t("a ready-made look takes the accent back and keeps the rest", () => {
  const p = D.lookPrefs({ accent: "#ffffff", scrollback: 1000 }, D.LOOKS[1]);
  assert.strictEqual(p.accent, undefined);
  assert.strictEqual(p.theme, "neon");
  assert.strictEqual(p.scrollback, 1000);
});

/* ---------- theme files ---------- */
const real = (name, r, g, b) =>
  `<key>${name}</key><dict><key>Blue Component</key><real>${b}</real><key>Color Space</key><string>sRGB</string>` +
  `<key>Green Component</key><real>${g}</real><key>Red Component</key><real>${r}</real></dict>`;
const plist = body =>
  `<?xml version="1.0" encoding="UTF-8"?>\n<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">\n<plist version="1.0"><dict>${body}</dict></plist>`;
const one = (text, name) => {
  const r = D.readFile(text, name);
  assert.ok(r.themes, r.error);
  return r.themes[0];
};
t("iTerm2", () => {
  const f = one(
    plist(real("Background Color", 0, 0, 0) + real("Foreground Color", 1, 1, 1) + real("Ansi 1 Color", 1, 0, 0)),
    "Night.itermcolors",
  );
  assert.deepStrictEqual(
    [f.name, f.theme.background, f.theme.foreground, f.theme.red, f.settings],
    ["Night", "#000000", "#ffffff", "#ff0000", null],
  );
  assert.ok(D.THEME_KEYS.every(k => /^#[0-9a-f]{6}$/.test(f.theme[k])));
});
t("Windows Terminal, one scheme with comments and a comma too many", () => {
  const f = one(
    `// mine\n{"name":"Deep","background":"#101010","foreground":"#EEE","purple":"#aa00aa", /* x */ "cursorColor":"#ff0000",}`,
    "x.json",
  );
  assert.deepStrictEqual(
    [f.name, f.theme.foreground, f.theme.magenta, f.theme.cursor],
    ["Deep", "#eeeeee", "#aa00aa", "#ff0000"],
  );
});
t("Windows Terminal, a settings file with schemes: at most 20", () => {
  const schemes = Array.from({ length: 30 }, (x, i) => ({ name: "s" + i, background: "#000", foreground: "#fff" }));
  assert.strictEqual(D.readFile(JSON.stringify({ schemes }), "settings.json").themes.length, 20);
});
t("Ghostty", () => {
  const f = one(
    "# a theme\nbackground = 1e1e2e\nforeground = #cdd6f4\npalette = 1=#f38ba8\npalette = 12=89b4fa\ncursor-color=#f5e0dc\r\n",
    "Mocha",
  );
  assert.deepStrictEqual(
    [f.name, f.theme.background, f.theme.red, f.theme.brightBlue, f.theme.cursor],
    ["Mocha", "#1e1e2e", "#f38ba8", "#89b4fa", "#f5e0dc"],
  );
});
t("Ghostty: commands, paths and unknown keys are left out", () => {
  const f = one(
    "background = #000000\nforeground = #ffffff\ncommand = rm -rf ~\nconfig-file = /etc/passwd\ncustom-shader = http://x/y\n",
    "h",
  );
  assert.deepStrictEqual(Object.keys(f.theme).sort(), [...D.THEME_KEYS, "cursorAccent"].sort());
  assert.ok(!JSON.stringify(f).includes("passwd"));
});
t("a saved look comes back the same", () => {
  const mix = D.surprise(random),
    f = one(D.lookFile("Mine", mix.theme, mix.font, mix.cursor), "mine.chilli-look.json");
  assert.strictEqual(f.name, "Mine");
  assert.deepStrictEqual(f.theme, mix.theme);
  assert.deepStrictEqual(f.settings, { font: mix.font, cursor: mix.cursor });
});
t("broken files give a sentence", () => {
  for (const text of ["", "{", "[1,2]", "null", "hello", "<plist><dict><key>x", "bplist00\u0001", '{"a":1}', "<<<<<"])
    assert.ok(D.readFile(text, "a").error, text);
  assert.ok(D.readFile(undefined, "a").error);
});
t("XML that declares entities is refused", () => {
  const body = real("Background Color", 0, 0, 0) + real("Foreground Color", 1, 1, 1);
  const external = `<?xml version="1.0"?><!DOCTYPE plist [<!ENTITY x SYSTEM "file:///etc/passwd">]><plist><dict>${body}</dict></plist>`;
  assert.ok(D.readFile(external, "a").error);
  assert.ok(D.readFile(`<!DOCTYPE plist [ ]><plist><dict>${body}</dict></plist>`, "a").error);
});
t("hostile values are dropped, numbers bounded, names cleaned", () => {
  const f = one(
    JSON.stringify({
      chilliLook: 1,
      name: "  <img src=x>\u202e\u0007  " + "n".repeat(100),
      theme: { background: "#000", foreground: "#fff", red: "url(http://x)", green: "expression(1)", evil: "#111111" },
      accent: "javascript:alert(1)",
      font: { family: "/tmp/evil.ttf", size: 1e9, lineHeight: -4, weight: "900", letterSpacing: null },
      cursor: { style: "<b>", blink: "yes" },
      command: "rm -rf ~",
    }),
    "a",
  );
  assert.ok([...f.name].length <= 40 && !/[\u202e\u0007]/.test(f.name));
  assert.deepStrictEqual(f.settings, { font: { size: 30, lineHeight: 1 } });
  assert.strictEqual(f.theme.red, THEMES.warm.red);
  assert.strictEqual(f.theme.evil, undefined);
});
t("names that every object has are not taken", () => {
  for (const name of ["__proto__", "constructor", "toString", "prototype", "hasOwnProperty", "", "   ", 5])
    assert.strictEqual(D.cleanName(name), "", String(name));
  const f = one('{"name":"__proto__","background":"#000","foreground":"#fff"}', "a");
  assert.strictEqual(f.name, "Imported");
  assert.strictEqual({}.background, undefined);
});
t("a taken name gets a number", () => {
  assert.strictEqual(D.freeName("Neon", ["neon", "Neon 2"]), "Neon 3");
  assert.strictEqual([...D.freeName("x".repeat(40), ["x".repeat(40)])].length, 38);
});
t("huge and pathological files are quick", () => {
  assert.ok(D.readFile("a".repeat(D.MAX_FILE_BYTES + 1), "a").error.includes("too large"));
  const start = Date.now();
  for (const text of ["<a", "<!--", "/*", '{"', "background = ", "palette = 1 ", "<key>", "{,"])
    D.readFile(text.repeat(Math.floor(D.MAX_FILE_BYTES / text.length)), "a".repeat(100000));
  D.readFile("<plist><dict>" + "<dict>".repeat(20000), "a");
  assert.ok(Date.now() - start < 4000, Date.now() - start + " ms");
});

/* ---------- Undo ---------- */
t("Undo goes back step by step, and only for the look", () => {
  const queue = [],
    h = M.history(fn => queue.push(fn)),
    flush = () => queue.splice(0).forEach(fn => fn());
  let p = { scrollback: 1000 };
  const set = next => {
    h.note(p, next);
    p = next;
    flush();
  };
  set({ ...p, theme: "neon" });
  set({ ...p, font: { size: 20 } });
  set({ ...p, scrollback: 5000 }); // not the look
  assert.strictEqual(h.size(), 2);
  p = h.back(p);
  assert.deepStrictEqual(p, { scrollback: 5000, theme: "neon" });
  p = h.back(p);
  assert.deepStrictEqual(p, { scrollback: 5000 });
  assert.strictEqual(h.back(p), null);
});
t("changes made in one go are one step, and the list has a limit", () => {
  const queue = [],
    h = M.history(fn => queue.push(fn));
  h.note({}, { theme: "a" });
  h.note({ theme: "a" }, { theme: "a", accent: "#000000" });
  assert.strictEqual(h.size(), 1);
  for (let i = 0; i < 200; i++) {
    queue.splice(0).forEach(fn => fn());
    h.note({ pz: i }, { pz: i + 1 });
  }
  assert.strictEqual(h.size(), M.UNDO_STEPS);
});
t("Back to normal takes the look back and keeps themes and folder looks", () => {
  const p = M.clearLook({
    theme: "x",
    accent: "#000000",
    font: {},
    cursor: {},
    daynight: {},
    themes: { a: 1 },
    folderLooks: [1],
    pz: 2,
    scrollback: 9,
  });
  assert.deepStrictEqual(p, { themes: { a: 1 }, folderLooks: [1], pz: 2, scrollback: 9 });
});

/* ---------- day and night ---------- */
t("day and night follows the system only when it is on", () => {
  const exists = id => id in THEMES,
    d = { on: true, light: "paper", dark: "neon" };
  assert.strictEqual(M.followed(d, true, exists), "neon");
  assert.strictEqual(M.followed(d, false, exists), "paper");
  assert.strictEqual(M.followed({ ...d, on: false }, true, exists), null);
  assert.strictEqual(M.followed({ ...d, on: "yes" }, true, exists), null);
  assert.strictEqual(M.followed(undefined, true, exists), null);
  assert.strictEqual(M.followed({ on: true, dark: "gone" }, true, exists), null);
  assert.strictEqual(M.followed({ on: true }, false, exists), null);
});

/* ---------- looks of folders ---------- */
const rules = [
  { folder: "/code", theme: "neon" },
  { folder: "/code/live/", accent: "#ff0000" },
  { launcher: 7, accent: "#00ff00" },
  { folder: "C:\\Work", accent: "#0000ff" },
  { folder: "~/srv", accent: "#111111" },
];
t("the deepest folder wins, a launcher before a folder", () => {
  assert.strictEqual(M.ruleFor(rules, { cwd: "/code/app" }).theme, "neon");
  assert.strictEqual(M.ruleFor(rules, { cwd: "/code/live/api" }).accent, "#ff0000");
  assert.strictEqual(M.ruleFor(rules, { cwd: "/Code/Live" }).accent, "#ff0000");
  assert.strictEqual(M.ruleFor(rules, { cwd: "/code/live", launcher: 7 }).accent, "#00ff00");
  assert.strictEqual(M.ruleFor(rules, { cwd: "c:/work/x" }).accent, "#0000ff");
  assert.strictEqual(M.ruleFor(rules, { cwd: "/Users/a/srv/x" }, "/Users/a").accent, "#111111");
});
t("nothing for other folders, for no folder and for bad rules", () => {
  assert.strictEqual(M.ruleFor(rules, { cwd: "/codex" }), null);
  assert.strictEqual(M.ruleFor(rules, { cwd: "" }), null);
  assert.strictEqual(M.ruleFor(undefined, { cwd: "/code" }), null);
  assert.strictEqual(
    M.rules([null, {}, { folder: "/a" }, { folder: "/a", accent: "red" }, { accent: "#000000" }]).length,
    0,
  );
  assert.strictEqual(M.rules(Array(100).fill({ folder: "/a", accent: "#000000" })).length, M.MAX_RULES);
});

t("an agent's step may not change a folder look, a theme it uses, or undo one", () => {
  const rules = [{ folder: "/live", theme: "Red" }],
    p = { folderLooks: rules, themes: { Red: { background: "#300000" }, Other: {} }, theme: "warm" };
  assert.strictEqual(M.changesFolderLooks(p, { ...p, theme: "neon" }, rules), false);
  assert.strictEqual(M.changesFolderLooks(p, { ...p, themes: { ...p.themes, Other: { a: 1 } } }, rules), false);
  assert.strictEqual(M.changesFolderLooks(p, { ...p, folderLooks: [] }, rules), true);
  assert.strictEqual(M.changesFolderLooks({ theme: "a" }, { theme: "a", folderLooks: rules }, []), true);
  assert.strictEqual(M.changesFolderLooks(p, { ...p, themes: { Other: {} } }, rules), true);
});
t("a background picture is faded until text passes, whatever is in it", () => {
  for (const [name, theme] of Object.entries(THEMES)) {
    const full = D.completeTheme(theme),
      screen = name !== "paper" && name !== "light",
      pixel = screen ? "#ffffff" : "#000000",
      a = D.pictureStrength(full, pixel, screen, 0.6),
      bg = D.under(full.background, pixel, a, screen),
      text = require("../web/themes.js").contrast(D.under(full.foreground, pixel, a, screen), bg),
      before = require("../web/themes.js").contrast(full.foreground, full.background);
    assert.ok(a < 0.6 && text >= Math.min(4.5, before * 0.95) - 0.01, name + " " + a + " " + text);
  }
  assert.strictEqual(D.pictureStrength(D.completeTheme(THEMES.clean), "#000000", true, 0.4), 0.4);
});
t("moods: each has a theme and a scene that exist, and is recognised after a click", () => {
  const scenes = require("fs").readFileSync(__dirname + "/../web/scenes.js", "utf8");
  assert.strictEqual(new Set(D.MOODS.map(m => m.id)).size, 9);
  for (const m of D.MOODS) {
    assert.ok(THEMES[m.theme], m.theme);
    assert.ok(new RegExp("\\b" + m.scene + "\\b").test(scenes), m.scene);
    const p = D.moodPrefs({ other: 1 }, m);
    assert.strictEqual(D.moodOf(p.theme, p.accent, p.scene), m.id);
    assert.strictEqual(p.other, 1);
  }
  assert.strictEqual(D.moodOf("paper", "", "rain"), "");
  assert.ok(M.LOOK_KEYS.includes("scene") && !("scene" in M.clearLook({ scene: "rain" })));
});
console.log(ok + " passed" + (bad ? ", " + bad + " failed" : ""));
process.exit(bad ? 1 : 0);
