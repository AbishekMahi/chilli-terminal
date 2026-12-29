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

// The cursor itself: it must really move (a style with "important" would win over the animation), also with reduced motion.
(async () => {
  for (const calm of [false, true]) {
    const walks = [],
      loud = [];
    const node = () => {
      const style = {
        setProperty(k, v, how) {
          if (how && /^(transform|opacity)$/.test(k)) loud.push(k);
          style[k] = v;
        },
      };
      return {
        style,
        offsetWidth: 80,
        setAttribute() {},
        appendChild() {},
        replaceChildren() {},
        remove() {},
        attachShadow: node,
        animate(frames, how) {
          walks.push({ frames, how });
          return { cancel() {} };
        },
      };
    };
    const page = {
      document: { createElement: node, createElementNS: node, documentElement: node(), hidden: false },
      matchMedia: () => ({ matches: calm }),
      innerWidth: 1000,
      innerHeight: 700,
      setTimeout: (f, ms) => ms < 2000 && setImmediate(f),
      clearTimeout() {},
    };
    vm.runInNewContext(fs.readFileSync(path.join(__dirname, "..", "web", "preview-cursor.js"), "utf8"), page);
    await page.chilliCursor({ do: "work", say: "Reading", who: "Chilli", colour: "#cf3f29" });
    walks.length = 0;
    await page.chilliCursor({ do: "to", x: 900, y: 100, kind: "arrow", say: "Clicking" });
    const walk = walks.find(w => w.frames.length > 10);
    assert.ok(walk && walk.how.duration > 400, "it glides, calm: " + calm);
    assert.ok(new Set(walk.frames.map(f => f.transform)).size > 10, "over many places");
    assert.strictEqual(walk.frames.at(-1).transform, "translate(896.8px, 96.8px)");
    assert.deepStrictEqual(loud, [], "nothing that moves is important");
    walks.length = 0;
    page.document.hidden = true;
    await page.chilliCursor({ do: "to", x: 100, y: 600, kind: "arrow", say: "Clicking" });
    assert.ok(!walks.some(w => w.frames.length > 10), "a page out of sight does not wait");
  }
  console.log("ok: colours and movement of the cursor, names of agents");
})().catch(e => {
  console.error(e);
  process.exit(1);
});
