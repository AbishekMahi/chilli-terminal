// Writes docs/FEATURES.md from web/help-data.js (the same data as the in-app help), so the two never disagree.
//   node scripts/gen-features.js          write docs/FEATURES.md
//   node scripts/gen-features.js --check  exit 1 if docs/FEATURES.md is out of date (tests/test-help.js checks it too)
"use strict";
const fs = require("fs"),
  path = require("path");
const ROOT = path.join(__dirname, "..");
const { raw, coreRaw, value } = require("../tests/source.js");

function defaultKeys() {
  // live defaults from the code, so the doc shows the real default shortcuts
  const constant = (file, name) => value(raw("web/" + file), name);
  return {
    ...value(coreRaw(), "DEFAULTS").keys,
    ...constant("panes-boot.js", "PK"),
    ...constant("activity-boot.js", "AK"),
    ...constant("help-boot.js", "HK"),
  };
}
const esc = s => String(s).replace(/\|/g, "\\|");
function render(H) {
  const K = defaultKeys(),
    L = [];
  const keyList = e =>
    [...(e.keys || []).map(a => "`" + H.prettyKey(K[a]) + "`"), ...(e.fixed || []).map(f => "`" + f + "`")].join(", ");
  L.push("# Chilli Terminal features", "");
  L.push(
    `Every feature of Chilli ${H.VERSION} (Chilli Terminal): what it is, how to use it, its shortcut and its setting.`,
    "This file is generated from `web/help-data.js`, the same data as the in-app help (press `F1` or the `?` button in the title bar).",
    "Do not edit it by hand: change `web/help-data.js`, then run `node scripts/gen-features.js`. `node tests/test-help.js` fails when a feature in the code has no entry.",
    "",
  );
  L.push(
    `${H.ENTRIES.length} features in ${H.CATEGORIES.length} groups. Shortcuts are the defaults; every one can be changed under \`keys\` in \`%APPDATA%\\Chilli\\config.json\`. Features marked *(config / command line only)* have no button.`,
    "",
  );
  L.push("## Contents", "");
  for (const [id, label] of H.CATEGORIES)
    L.push(
      `- [${label}](#${label
        .toLowerCase()
        .replace(/[^a-z0-9 -]/g, "")
        .replace(/ /g, "-")}) (${H.ENTRIES.filter(e => e.cat === id).length})`,
    );
  L.push("- [All shortcuts](#all-shortcuts)", "- [What's new](#whats-new)", "- [Naming](#naming)", "");
  for (const [id, label] of H.CATEGORIES) {
    L.push(`## ${label}`, "");
    for (const e of H.ENTRIES.filter(x => x.cat === id)) {
      L.push(`### ${e.name}${e.hidden ? " *(config / command line only)*" : ""}`, "", e.what, "");
      L.push("How to use:", "");
      e.how.forEach((h, i) => L.push(`${i + 1}. ${h}`));
      L.push("");
      const meta = [];
      if (e.where) meta.push(`**Where:** ${e.where}`);
      const k = keyList(e);
      if (k) meta.push(`**Shortcut:** ${k}`);
      if (e.config && e.config.length) meta.push(`**Setting:** ${e.config.map(c => "`" + c + "`").join(", ")}`);
      if (e.palette && e.palette.length) meta.push(`**Palette:** ${e.palette.map(p => "*" + p + "*").join(", ")}`);
      meta.push(`**Help link:** \`help:${e.id}\``);
      L.push(meta.join("  \n"), "");
    }
  }
  L.push("## All shortcuts", "", "| Shortcut | Action | `keys` name |", "|---|---|---|");
  for (const r of H.keyRows(K, K)) L.push(`| \`${esc(H.prettyKey(r.key))}\` | ${esc(r.label)} | \`${r.action}\` |`);
  L.push("", "Fixed keys (cannot be changed):", "", "| Key | Action |", "|---|---|");
  for (const [k, a] of H.FIXED_KEYS) L.push(`| \`${esc(k)}\` | ${esc(a)} |`);
  L.push(
    "",
    "Pane focus, resize and zoom keys only act inside a split; elsewhere they reach your program. `F1` goes to full-screen programs (htop, mc, vim) while they run.",
    "",
  );
  L.push("## What's new", "");
  for (const w of H.WHATS_NEW) {
    L.push(`### ${w.v} (${w.date})`, "");
    for (const i of w.items) L.push(`- ${i}`);
    L.push("");
  }
  L.push("Full history: [CHANGELOG.md](../CHANGELOG.md).", "");
  return L.join("\n");
}
// the manual for agents: chilli-cli guide (tools/chilli-cli/Guide.cs). Same data; the Mac gets its own keys and words.
const START = `Chilli Terminal is a window that keeps shells and coding agents running and shows which one needs the user.
You are most likely a session inside it. This guide has every feature, shortcut, setting and command of this version; the user has nothing to set up for you.

How it is built
- Left: the list of sessions, in groups if the user made some. Beside it, when open: the file tree. Middle: the open session, or several
  as split panes. Panels open next to it (Files, Activity, viewer, help). Bottom: the status bar. Top: search, Needs you, notifications, settings.
- A session is a shell or an agent. Sessions go on when the window closes. They end when the user quits Chilli completely, updates it
  or restarts the computer.
- Session states: working, needs you (it asks something), ready or finished.

What you can do yourself (only what the user asks for)
- See: chilli-cli ui state (sessions, splits, panels), chilli-cli ui screenshot (picture), chilli-cli ui read ID (text of a session).
- Arrange: chilli-cli ui split, focus, move, group, rename, close-pane, open-file, panel.
- New session: chilli-cli ui new --kind claude --cwd FOLDER --name NAME --message TEXT, then chilli-cli ui group ID GROUPNAME.
- Web page of this PC, beside your session: chilli-cli preview open URL, then text, screenshot --width phone, console, click. Use it to check
  what you build before you say it works. Exact words: chilli-cli preview help.
- Other sessions: chilli-cli ui manage-status, type, wait, read.
- A launcher or watcher for the user: chilli-cli ui suggest-launcher, suggest-watcher. The window shows it and the user decides.
- Settings: chilli-cli ui settings, chilli-cli ui set KEY VALUE. Buttons and menus: chilli-cli ui actions, chilli-cli ui action NAME.
- Exact words and options: chilli-cli ui help.

What stays with the user
- Permission questions, passwords, and what Chilli refuses with "refused" or "disabled". Say what to click instead of trying another way.
- Never quit Chilli or close a session that works, unless the user asks for exactly that.

How to explain Chilli
- Look up the topic here first, then answer with the place to click and the shortcut. If it can be done with a command, offer to do it.
- If the guide does not have it, say that you did not find it. Do not guess names of buttons or settings.`;
function guide(H, mac) {
  const Os = require(path.join(ROOT, "web", "os.js"));
  Os.set(mac ? "mac" : "win");
  const K = { ...defaultKeys() };
  if (mac) for (const k in Os.KEYS) if (K[k]) K[k] = Os.KEYS[k][1];
  const x = s => Os.text(s),
    key = k => (mac ? Os.keyText(k) : H.prettyKey(k)),
    one = s => String(s).replace(/\s*\n\s*/g, " "),
    L = ["=== start | Start here | Start", START, ""];
  for (const [id, label] of H.CATEGORIES)
    for (const e of H.ENTRIES.filter(e => e.cat === id)) {
      L.push(`=== ${e.id} | ${one(x(e.name)).replace(/\|/g, "/")} | ${label}`, one(x(e.what)));
      for (const h of e.how) L.push("- " + one(x(h)));
      if (e.where) L.push("Where: " + one(x(e.where)));
      const k = [...(e.keys || []).map(a => key(K[a])), ...(e.fixed || []).map(x)].join(", ");
      if (k) L.push("Shortcut: " + k);
      if (e.palette && e.palette.length) L.push("In the command palette: " + e.palette.map(x).join(", "));
      if (e.config && e.config.length) L.push("Setting: " + e.config.join(", "));
      L.push("");
    }
  L.push("=== shortcuts | All shortcuts | Start");
  for (const r of H.keyRows(K, K)) L.push(`- ${key(r.key)}: ${one(x(r.label))}`);
  for (const [k, a] of H.FIXED_KEYS) L.push(`- ${x(k)}: ${one(x(a))}`);
  // both come from their own source, so a new command or a new line in the changelog is in the manual by itself
  const src = f => fs.readFileSync(path.join(ROOT, f), "utf8").replace(/\r\n/g, "\n"),
    cs = s => s.replace(/""/g, '"').replace(/^===/gm, "= =");
  const use = ["Program.cs", "UiCli.cs", "PreviewCli.cs"].map(f =>
    [...src("tools/chilli-cli/" + f).matchAll(/const string \w*Usage\s*=\s*@"((?:[^"]|"")*)"/g)]
      .map(m => cs(m[1]))
      .join("\n"),
  );
  if (use.some(u => !u)) throw new Error("the command help of chilli-cli was not found");
  L.push("", "=== commands | All chilli-cli commands | Start", use.join("\n\n"));
  const log = src("CHANGELOG.md")
    .split(/^## /m)
    .slice(1, 3)
    .map(
      b =>
        "Version " +
        b
          .replace(/\*\*|`/g, "")
          .replace(/\[([^\]]*)\]\([^)]*\)/g, "$1")
          .trim(),
    );
  L.push(
    "",
    `=== whats-new | What is new (this is version ${H.VERSION}) | Start`,
    ...log.map(b => x(b).replace(/^===/gm, "= =")),
  );
  Os.set("win");
  return L.join("\n") + "\n";
}
const GUIDES = [
  ["tools/chilli-cli/guide.txt", false],
  ["tools/chilli-cli/guide-mac.txt", true],
];
module.exports = { render, guide, GUIDES };
if (require.main === module) {
  const H = require(path.join(ROOT, "web", "help-data.js"));
  if (!process.argv.includes("--check"))
    for (const [f, mac] of GUIDES) fs.writeFileSync(path.join(ROOT, f), guide(H, mac));
  const out = render(H),
    file = path.join(ROOT, "docs", "FEATURES.md");
  if (process.argv.includes("--check")) {
    const have = fs.existsSync(file) ? fs.readFileSync(file, "utf8").replace(/\r\n/g, "\n") : "";
    if (have !== out) {
      console.error("docs/FEATURES.md is out of date: node scripts/gen-features.js");
      process.exit(1);
    }
    console.log("docs/FEATURES.md is up to date");
  } else {
    fs.writeFileSync(file, out);
    console.log("wrote " + file + " (" + H.ENTRIES.length + " features)");
  }
}
