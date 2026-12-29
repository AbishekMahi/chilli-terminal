// node tests/test-preview-cursor.js : the colour of the agent's cursor for every kind of theme (web/preview-steps.js).
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm"),
  assert = require("assert");
const box = { window: {}, document: {}, store: { get: (k, d) => d }, Date };
vm.runInNewContext(fs.readFileSync(path.join(__dirname, "..", "web", "preview-steps.js"), "utf8"), box);
const { solid, who } = box.window.PvSteps;
const bright = hex => {
  const [r, g, b] = [1, 3, 5]
    .map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
    .map(v => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
const against = (a, b) => (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
for (const c of [
  [255, 154, 85],
  [229, 72, 47],
  [0, 0, 0],
  [255, 255, 255],
  [255, 255, 0],
  [0, 0, 255],
  [47, 111, 237],
  [20, 60, 30],
]) {
  const hex = solid(c);
  assert.ok(/^#[0-9a-f]{6}$/.test(hex), hex);
  assert.ok(against(1, bright(hex)) >= 4.45, c + " white words " + hex);
  assert.ok(against(0, bright(hex)) >= 3, c + " on black " + hex);
}
assert.strictEqual(who({ kind: "claude" }), "Claude");
assert.strictEqual(who({ kind: "shell", agentExe: "codex.exe" }), "Codex");
assert.strictEqual(who({ kind: "shell", agentExe: "aider" }), "Aider");
assert.strictEqual(who({ kind: "shell" }), "AI");
console.log("ok: colours of the cursor and names of agents");
