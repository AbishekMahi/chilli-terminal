// Colour themes of the terminal, and the page colours that are worked out from the theme in use.
"use strict";
const THEMES = {
  warm: {
    background: "#0e0b0a",
    foreground: "#efe7de",
    cursor: "#ff9a55",
    cursorAccent: "#0e0b0a",
    selectionBackground: "#4a2c1d",
    black: "#2b2420",
    red: "#ff6b5e",
    green: "#9ccf8a",
    yellow: "#f0b860",
    blue: "#6fb0e8",
    magenta: "#d58fd0",
    cyan: "#5fc4c0",
    white: "#dcd0c4",
    brightBlack: "#7a6c60",
    brightRed: "#ff8a7e",
    brightGreen: "#b6e0a3",
    brightYellow: "#ffd085",
    brightBlue: "#93c6f2",
    brightMagenta: "#e6aee1",
    brightCyan: "#86d8d4",
    brightWhite: "#f7f0e8",
  },
  coal: {
    background: "#0a0a0a",
    foreground: "#e6e6e6",
    cursor: "#e8855f",
    cursorAccent: "#0a0a0a",
    selectionBackground: "#3a2f29",
    black: "#2b2825",
    red: "#e06c75",
    green: "#98c379",
    yellow: "#e5c07b",
    blue: "#61afef",
    magenta: "#c678dd",
    cyan: "#56b6c2",
    white: "#d7d2cb",
    brightBlack: "#6b645c",
    brightRed: "#ef8a92",
    brightGreen: "#b1d98f",
    brightYellow: "#f0d397",
    brightBlue: "#82c0f5",
    brightMagenta: "#d99be8",
    brightCyan: "#7cc9d3",
    brightWhite: "#f5f1ea",
  },
  charcoal: {
    background: "#1f1d1b",
    foreground: "#e8e4de",
    cursor: "#e8855f",
    cursorAccent: "#1f1d1b",
    selectionBackground: "#4a423c",
    black: "#2b2825",
    red: "#e06c75",
    green: "#98c379",
    yellow: "#e5c07b",
    blue: "#61afef",
    magenta: "#c678dd",
    cyan: "#56b6c2",
    white: "#d7d2cb",
    brightBlack: "#6b645c",
    brightRed: "#ef8a92",
    brightGreen: "#b1d98f",
    brightYellow: "#f0d397",
    brightBlue: "#82c0f5",
    brightMagenta: "#d99be8",
    brightCyan: "#7cc9d3",
    brightWhite: "#f5f1ea",
  },
  midnight: {
    background: "#0d1117",
    foreground: "#e6edf3",
    cursor: "#58a6ff",
    cursorAccent: "#0d1117",
    selectionBackground: "#264f78",
    black: "#484f58",
    red: "#ff7b72",
    green: "#3fb950",
    yellow: "#d29922",
    blue: "#58a6ff",
    magenta: "#bc8cff",
    cyan: "#39c5cf",
    white: "#b1bac4",
    brightBlack: "#6e7681",
    brightRed: "#ffa198",
    brightGreen: "#56d364",
    brightYellow: "#e3b341",
    brightBlue: "#79c0ff",
    brightMagenta: "#d2a8ff",
    brightCyan: "#56d4dd",
    brightWhite: "#f0f6fc",
  },
  "tokyo-night": {
    background: "#1a1b26",
    foreground: "#c0caf5",
    cursor: "#c0caf5",
    cursorAccent: "#1a1b26",
    selectionBackground: "#33467c",
    black: "#15161e",
    red: "#f7768e",
    green: "#9ece6a",
    yellow: "#e0af68",
    blue: "#7aa2f7",
    magenta: "#bb9af7",
    cyan: "#7dcfff",
    white: "#a9b1d6",
    brightBlack: "#414868",
    brightRed: "#f7768e",
    brightGreen: "#9ece6a",
    brightYellow: "#e0af68",
    brightBlue: "#7aa2f7",
    brightMagenta: "#bb9af7",
    brightCyan: "#7dcfff",
    brightWhite: "#c0caf5",
  },
  dracula: {
    background: "#282a36",
    foreground: "#f8f8f2",
    cursor: "#f8f8f2",
    cursorAccent: "#282a36",
    selectionBackground: "#44475a",
    black: "#21222c",
    red: "#ff5555",
    green: "#50fa7b",
    yellow: "#f1fa8c",
    blue: "#bd93f9",
    magenta: "#ff79c6",
    cyan: "#8be9fd",
    white: "#f8f8f2",
    brightBlack: "#6272a4",
    brightRed: "#ff6e6e",
    brightGreen: "#69ff94",
    brightYellow: "#ffffa5",
    brightBlue: "#d6acff",
    brightMagenta: "#ff92df",
    brightCyan: "#a4ffff",
    brightWhite: "#ffffff",
  },
  "gruvbox-dark": {
    background: "#282828",
    foreground: "#ebdbb2",
    cursor: "#ebdbb2",
    cursorAccent: "#282828",
    selectionBackground: "#504945",
    black: "#282828",
    red: "#cc241d",
    green: "#98971a",
    yellow: "#d79921",
    blue: "#458588",
    magenta: "#b16286",
    cyan: "#689d6a",
    white: "#a89984",
    brightBlack: "#928374",
    brightRed: "#fb4934",
    brightGreen: "#b8bb26",
    brightYellow: "#fabd2f",
    brightBlue: "#83a598",
    brightMagenta: "#d3869b",
    brightCyan: "#8ec07c",
    brightWhite: "#ebdbb2",
  },
  "solarized-dark": {
    background: "#002b36",
    foreground: "#93a1a1",
    cursor: "#93a1a1",
    cursorAccent: "#002b36",
    selectionBackground: "#073642",
    black: "#073642",
    red: "#dc322f",
    green: "#859900",
    yellow: "#b58900",
    blue: "#268bd2",
    magenta: "#d33682",
    cyan: "#2aa198",
    white: "#eee8d5",
    brightBlack: "#586e75",
    brightRed: "#cb4b16",
    brightGreen: "#586e75",
    brightYellow: "#657b83",
    brightBlue: "#839496",
    brightMagenta: "#6c71c4",
    brightCyan: "#93a1a1",
    brightWhite: "#fdf6e3",
  },
  light: {
    background: "#fbfaf8",
    foreground: "#2b2825",
    cursor: "#c2410c",
    cursorAccent: "#fbfaf8",
    selectionBackground: "#e6ddd2",
    black: "#2b2825",
    red: "#c0392b",
    green: "#2f7d32",
    yellow: "#9a6700",
    blue: "#1f5fbf",
    magenta: "#8e3fb5",
    cyan: "#0e7c86",
    white: "#d9d3cb",
    brightBlack: "#7a736b",
    brightRed: "#d9534f",
    brightGreen: "#43a047",
    brightYellow: "#b8860b",
    brightBlue: "#3b7dd8",
    brightMagenta: "#a855c7",
    brightCyan: "#17939f",
    brightWhite: "#f3efe9",
  },
};
// the themes of the ready-made looks (web/style-data.js): background, text, cursor, selection, 8 colours, 8 bright ones
{
  const names = ["black", "red", "green", "yellow", "blue", "magenta", "cyan", "white"],
    bright = n => "bright" + n[0].toUpperCase() + n.slice(1),
    full = (background, foreground, cursor, selectionBackground, a, b) => {
      const t = { background, foreground, cursor, cursorAccent: background, selectionBackground };
      names.forEach((n, i) => ((t[n] = a[i]), (t[bright(n)] = b[i])));
      return t;
    };
  Object.assign(THEMES, {
    clean: full(
      "#15171c",
      "#e3e6ed",
      "#7aa2f7",
      "#2c3a57",
      ["#2a2e37", "#f07178", "#98d982", "#e8c07d", "#7aa2f7", "#c4a0f5", "#6cc7d9", "#c9ced9"],
      ["#767e8f", "#ff9096", "#b4eaa0", "#f6d69d", "#9dbdff", "#d9bdff", "#92dced", "#f4f6fa"],
    ),
    neon: full(
      "#0c0620",
      "#ece8ff",
      "#ff3fd0",
      "#45206b",
      ["#241a3d", "#ff4d7d", "#3dffa8", "#ffe45c", "#5ea8ff", "#ff5ce1", "#2ee9ff", "#d6cff5"],
      ["#8a7bbd", "#ff7ba0", "#7dffc4", "#fff08f", "#8cc4ff", "#ff8dec", "#7ff2ff", "#ffffff"],
    ),
    paper: full(
      "#f7f2e7",
      "#2f2b23",
      "#a33b20",
      "#e5d8b8",
      ["#2f2b23", "#a8271c", "#3f6b1f", "#865a00", "#22568f", "#7d3a78", "#0f6a6a", "#d8cfbb"],
      ["#6f675a", "#b83726", "#47741f", "#8c6008", "#2c639f", "#8f4489", "#147374", "#efe8d8"],
    ),
    forest: full(
      "#0e1a14",
      "#d6e2d0",
      "#e6b450",
      "#27442f",
      ["#1d2e23", "#e87f6d", "#8fc978", "#e3bd68", "#7db4c9", "#c99bc0", "#72c2a4", "#c5d1bd"],
      ["#748a76", "#ff9d8a", "#b0e096", "#f5d58c", "#9dd0e3", "#e1b6d8", "#93dcc0", "#eef5e9"],
    ),
    amber: full(
      "#140d03",
      "#ffb938",
      "#ffd27a",
      "#4a3208",
      ["#2b1e07", "#ff6a3c", "#d8d24a", "#ffcf5c", "#e0a063", "#ff8f70", "#e8c98a", "#ffd894"],
      ["#9a7430", "#ff8a60", "#eee56e", "#ffe08a", "#f0ba82", "#ffab90", "#f5dcaa", "#fff0cc"],
    ),
    synthwave: full(
      "#1a0d30",
      "#f6ecff",
      "#ff7edb",
      "#4b2470",
      ["#2d1b4a", "#ff5c8a", "#72f1b8", "#fede5d", "#6ea8ff", "#ff7edb", "#36f9f6", "#e2d6f5"],
      ["#9280b8", "#ff85a8", "#9bf7cd", "#fff08a", "#97c2ff", "#ffa3e6", "#83fbf9", "#ffffff"],
    ),
    phosphor: full(
      "#03110a",
      "#8dffb0",
      "#c8ffd8",
      "#0f4a26",
      ["#0c2416", "#ff7a62", "#4ee67e", "#d9ef6a", "#4fc7d9", "#c6b3f2", "#56f0c0", "#b9f5c9"],
      ["#4f9468", "#ff9c89", "#86ffab", "#eeff94", "#83e0ee", "#dccfff", "#92ffdd", "#e6fff0"],
    ),
    aurora: full(
      "#0a1522",
      "#dcecf5",
      "#5eead4",
      "#1f4256",
      ["#172637", "#fb7f92", "#7ee0a5", "#f2d48a", "#7ab8ff", "#c3a6ff", "#5eead4", "#c6d8e6"],
      ["#6d879d", "#ff9fae", "#a5f0c2", "#fbe5ac", "#a3cfff", "#d9c6ff", "#98f5e6", "#f2f9fd"],
    ),
  });
}
// old theme ids in saved settings and config.json keep working
const THEME_ALIAS = { "claude-black": "coal", "claude-dark": "charcoal" },
  themeId = n => (THEMES[n] || CFG.themes[n] ? n : THEME_ALIAS[n] || n);
const theme = () => {
  const id = themeId(themeName || (window.StyleBoot && StyleBoot.followed()) || CFG.theme),
    t = { ...(THEMES[id] || CFG.themes[id] || THEMES["warm"]) };
  return typeof prefTheme === "function" ? prefTheme(t) : t;
};
const px = h => {
  h = String(h || "");
  const m = /^#([0-9a-f]{3})$/i.exec(h);
  if (m) h = "#" + [...m[1]].map(c => c + c).join("");
  return /^#[0-9a-f]{6}$/i.test(h) ? parseInt(h.slice(1), 16) : 0x1e1e1e;
};
function lum(h) {
  const n = px(h);
  return (0.2126 * ((n >> 16) & 255) + 0.7152 * ((n >> 8) & 255) + 0.0722 * (n & 255)) / 255;
}
function shade(h, p) {
  const n = px(h);
  const f = c => Math.max(0, Math.min(255, Math.round(p < 0 ? c * (1 + p) : c + (255 - c) * p)));
  return (
    "#" +
    [(n >> 16) & 255, (n >> 8) & 255, n & 255]
      .map(f)
      .map(x => x.toString(16).padStart(2, "0"))
      .join("")
  );
}
function contrast(a, b) {
  const l = h => {
      const n = px(h),
        f = c => {
          c /= 255;
          return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
        };
      return 0.2126 * f((n >> 16) & 255) + 0.7152 * f((n >> 8) & 255) + 0.0722 * f(n & 255);
    },
    x = l(a),
    y = l(b);
  return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05);
}
// secondary text: as quiet as it can be while staying readable (4.6 to 1) on this theme's background
function mutedFor(fg, bg, dark) {
  for (let p = 0.4; p > 0.04; p -= 0.05) {
    const c = shade(fg, dark ? -p : p);
    if (contrast(c, bg) >= 4.6) return c;
  }
  return fg;
}
function applyTheme() {
  const t = theme(),
    r = document.documentElement.style,
    dark = lum(t.background) < 0.5,
    d = dark ? 1 : -1;
  document.body.classList.toggle("light", lum(t.background) >= 0.5);
  r.setProperty("--bg", t.background);
  r.setProperty("--fg", t.foreground);
  r.setProperty("--accent", t.cursor);
  r.setProperty("--bar", t.background);
  r.setProperty("--accent2", t.accent2 || shade(t.cursor, -0.3));
  r.setProperty("--line2", shade(t.background, 0.15 * d));
  r.setProperty("--glow", t.cursor + "33");
  r.setProperty("--panel", shade(t.background, 0.025 * d));
  r.setProperty("--line", shade(t.background, 0.09 * d));
  r.setProperty("--sel", shade(t.background, 0.07 * d));
  r.setProperty("--hover", shade(t.background, 0.045 * d));
  r.setProperty("--muted", mutedFor(t.foreground, shade(t.background, 0.045 * d), dark));
  // system: the colours follow the system's light and dark, so the window must not force its own on the page
  J({ t: "theme", bg: t.background, dark, system: !!(window.StyleBoot && StyleBoot.followed()) });
}
// the tests and web/style-data.js use the same colour sums
if (typeof module === "object" && module.exports) module.exports = { THEMES, lum, shade, contrast };
