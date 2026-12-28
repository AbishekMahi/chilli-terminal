// Settings: the defaults, and CFG, which is config.json and the choices made in Settings on top of them.
"use strict";
const DEFAULTS = {
  theme: "warm",
  font: { family: "JetBrains Mono", size: 14, weight: 400, lineHeight: 1.2, letterSpacing: 0 },
  cursor: { style: "bar", blink: true },
  scrollback: 5000,
  copyOnSelect: false,
  textFrom: "bottom",
  closeOnExit: true,
  notifyOnIdle: true,
  idleSeconds: 4,
  engine: { gpu: false, renderer: "webgl" },
  tabs: { position: "left" },
  ui: { sidebar: true, explorer: true, sidebarWidth: 250, explorerWidth: 250 },
  projects: [],
  quickActions: [],
  statusChips: [{ label: "/remote-control", text: "/remote-control\r" }],
  snippets: [],
  themes: {},
  keys: {
    newTab: "ctrl+shift+t",
    newClaudeTab: "ctrl+shift+l",
    closeTab: "ctrl+shift+w",
    nextTab: "ctrl+tab",
    prevTab: "ctrl+shift+tab",
    palette: "ctrl+shift+p",
    quickOpen: "ctrl+p",
    find: "ctrl+shift+f",
    copy: "ctrl+shift+c",
    paste: "ctrl+shift+v",
    richInput: "ctrl+g",
    toggleSidebar: "ctrl+b",
    toggleExplorer: "ctrl+shift+e",
    zoomIn: "ctrl+=",
    zoomOut: "ctrl+-",
    zoomReset: "ctrl+0",
    settings: "ctrl+,",
    zen: "ctrl+\\",
    nextAsking: "ctrl+shift+j",
    needsYou: "ctrl+shift+y",
  },
};
const merge = (a, b) => {
  if (Array.isArray(b) || typeof b !== "object" || b === null) return b === undefined ? a : b;
  const o = { ...a };
  for (const k in b) o[k] = k in a && typeof a[k] === "object" && !Array.isArray(a[k]) ? merge(a[k], b[k]) : b[k];
  return o;
};
// a Mac has its own shortcuts and words
Os.page();
Os.fixKeys(DEFAULTS.keys);
let CFG = merge(DEFAULTS, {}),
  OSBUILD = 0,
  HOME = "",
  themeName = null,
  KEYMAP = {};
