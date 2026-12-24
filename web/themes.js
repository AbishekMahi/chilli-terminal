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
// old theme ids in saved settings and config.json keep working
const THEME_ALIAS = { "claude-black": "coal", "claude-dark": "charcoal" },
  themeId = n => (THEMES[n] || CFG.themes[n] ? n : THEME_ALIAS[n] || n);
const theme = () => {
  const id = themeId(themeName || CFG.theme),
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
  J({ t: "theme", bg: t.background, dark });
}
