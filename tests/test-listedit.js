// Session list rename + group move logic (web/listedit.js).
//   node tests/test-listedit.js
"use strict";
const L = require("../web/listedit.js");
let pass = 0,
  fail = 0;
const ok = (name, c, x) => {
  if (c) pass++;
  else {
    fail++;
    console.log("FAIL " + name + (x !== undefined ? "  " + JSON.stringify(x) : ""));
  }
};
const eq = (a, b) => JSON.stringify(a) === JSON.stringify(b);

// shouldDefer: the redraw that closed the rename box / cancelled the drag is held back, but never forever
ok("idle: draw", !L.shouldDefer({ editing: false, editorInList: false, dragging: false }));
ok("rename box open in the list: hold", L.shouldDefer({ editing: true, editorInList: true, dragging: false }));
ok(
  "rename state but no box in the list (filtered/collapsed): draw (cannot freeze)",
  !L.shouldDefer({ editing: true, editorInList: false, dragging: false }),
);
ok("box left over but no rename state: draw", !L.shouldDefer({ editing: false, editorInList: true, dragging: false }));
ok("list drag running: hold", L.shouldDefer({ editing: false, editorInList: false, dragging: true }));
ok("no state object: draw", !L.shouldDefer(undefined) && !L.shouldDefer(null));
ok("mouse button held down in the list: hold (else the click is lost)", L.shouldDefer({ pressed: true }));
ok("released: draw", !L.shouldDefer({ pressed: false, dragging: false, editing: false }));

// tab rename: Enter / Esc / blur
ok(
  "Enter with a new name commits a custom name",
  eq(L.tabRename("enter", "  Setlist build ", "Shell"), { commit: true, name: "Setlist build", custom: true }),
);
ok("Esc never commits", eq(L.tabRename("escape", "Setlist build", "Shell"), { commit: false }));
ok("blur with unchanged text just cancels", eq(L.tabRename("blur", "Shell", "Shell"), { commit: false }));
ok(
  "blur with unchanged text after trimming just cancels",
  eq(L.tabRename("blur", " Shell  ", "Shell"), { commit: false }),
);
ok(
  "blur with a changed name commits (click-away keeps the typing)",
  eq(L.tabRename("blur", "Mix notes", "Shell"), { commit: true, name: "Mix notes", custom: true }),
);
ok(
  "Enter with an empty name goes back to the automatic name",
  eq(L.tabRename("enter", "   ", "My name"), { commit: true, name: "", custom: false }),
);
ok("Enter unchanged: nothing sent", eq(L.tabRename("enter", "My name", "My name"), { commit: false }));
ok("null value is safe", eq(L.tabRename("enter", null, "Shell"), { commit: true, name: "", custom: false }));
ok(
  "Tamil text kept as typed",
  eq(L.tabRename("enter", "வணக்கம்", "Shell"), { commit: true, name: "வணக்கம்", custom: true }),
);

// group rename
const ex = ["Tour visuals", "Studio notes"];
ok(
  "group Enter: new unique name commits",
  eq(L.groupRename("enter", " Merch ", "Tour visuals", ex), { commit: true, name: "Merch" }),
);
ok("group Esc: no commit", eq(L.groupRename("escape", "Merch", "Tour visuals", ex), { commit: false }));
ok("group blur unchanged: cancel", eq(L.groupRename("blur", "Tour visuals", "Tour visuals", ex), { commit: false }));
ok("group: empty name refused", eq(L.groupRename("enter", "  ", "Tour visuals", ex), { commit: false }));
ok(
  "group: a name another group uses is refused (groups never merge by rename)",
  eq(L.groupRename("enter", "Studio notes", "Tour visuals", ex), { commit: false }),
);
ok(
  "group blur with a new name commits",
  eq(L.groupRename("blur", "Merch", "Tour visuals", ex), { commit: true, name: "Merch" }),
);

// moveGroupBlock: ids in list order, groupOf
const G = { 1: "", 2: "A", 3: "A", 4: "B", 5: "", 6: "C", 7: "B" };
const gof = id => G[id] || "";
const items = [1, 2, 3, 4, 5, 6, 7];
ok(
  "B before A: B's sessions (even split up) move as one block before A",
  eq(L.moveGroupBlock(items, gof, "B", "A", false), [1, 4, 7, 2, 3, 5, 6]),
);
ok(
  "A after B: A's block goes after B's last session",
  eq(L.moveGroupBlock(items, gof, "A", "B", true), [1, 4, 5, 6, 7, 2, 3]),
);
ok("A after C", eq(L.moveGroupBlock(items, gof, "A", "C", true), [1, 4, 5, 6, 2, 3, 7]));
ok("onto itself: unchanged", eq(L.moveGroupBlock(items, gof, "A", "A", false), items));
ok("unknown group: unchanged", eq(L.moveGroupBlock(items, gof, "Z", "A", false), items));
ok("unknown target: block goes to the end", eq(L.moveGroupBlock(items, gof, "A", "Z", false), [1, 4, 5, 6, 7, 2, 3]));
ok("input array not changed", eq(items, [1, 2, 3, 4, 5, 6, 7]));
const objs = items.map(id => ({ id })),
  oof = t => G[t.id] || "";
ok(
  "works on session objects too (tabs.js passes tabs)",
  eq(
    L.moveGroupBlock(objs, oof, "B", "A", false).map(t => t.id),
    [1, 4, 7, 2, 3, 5, 6],
  ),
);
ok("no session lost or duplicated", eq(L.moveGroupBlock(items, gof, "C", "A", false).slice().sort(), items));

// moveInOrder (gord, the colour order)
ok("order: B before A", eq(L.moveInOrder(["A", "B", "C"], "B", "A", false), ["B", "A", "C"]));
ok("order: A after C", eq(L.moveInOrder(["A", "B", "C"], "A", "C", true), ["B", "C", "A"]));
ok("order: new name appended when the target is unknown", eq(L.moveInOrder(["A"], "B", "Z", false), ["A", "B"]));
ok("order: no duplicates", eq(L.moveInOrder(["A", "B"], "B", "A", true), ["A", "B"]));
ok("order: null order is safe", eq(L.moveInOrder(null, "A", "B", false), ["A"]));

// a comment in the middle of a line once swallowed the statement that fills the split badge (no icon, no view number)
{
  const { read } = require("./source.js");
  const filled = read("web/panes.js").match(/\w+\.innerHTML=I\.badge/g) || [];
  ok("panes: the split badge is filled, outside a comment", filled.length === 1, filled.length);
}

console.log(`listedit: ${pass} passed, ${fail} failed`);
process.exitCode = fail ? 1 : 0;
