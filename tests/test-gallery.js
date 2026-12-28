// node tests/test-gallery.js : the rules of the picture view (web/gallery.js)
"use strict";
const G = require("../web/gallery.js");
let passed = 0,
  failed = 0;
const ok = (name, good, got) => {
  good ? passed++ : failed++;
  if (!good) console.log("FAIL " + name + "  " + JSON.stringify(got));
};
const names = G.pictures([
  { n: "shot 10.png" },
  { n: "shot 2.PNG" },
  { n: "notes.txt" },
  { n: "folder.png", d: true },
  { n: "a.jpeg" },
  { n: 7 },
  null,
]);
ok("only pictures, 2 before 10", names.join("|") === "a.jpeg|shot 2.PNG|shot 10.png", names);
ok("no list", G.pictures(undefined).length === 0);
ok("next", G.neighbour(names, "a.jpeg", 1) === "shot 2.PNG");
ok(
  "round at both ends",
  G.neighbour(names, "shot 10.png", 1) === "a.jpeg" && G.neighbour(names, "a.jpeg", -1) === "shot 10.png",
);
ok("one picture has no neighbour", G.neighbour(["a.png"], "a.png", 1) === "");
ok("a picture that is gone goes on with the others", G.neighbour(names, "gone.png", 1) === "a.jpeg");
ok("an empty folder", G.neighbour([], "a.png", 1) === "");
ok("a large picture is made to fit", G.fitScale(2000, 1000, 500, 500) === 0.25);
ok("a small one is not blown up", G.fitScale(20, 10, 500, 500) === 1);
ok("no size yet", G.fitScale(0, 0, 500, 500) === 1);
ok("zoom has limits", G.clampScale(100, 0.2) === 16 && G.clampScale(0.01, 0.2) === 0.2 && G.clampScale(0.5, 1) === 1);
ok("a picture that fits does not move", G.clampMove(50, 300, 500) === 0);
ok("a big one stays in sight", G.clampMove(900, 1000, 500) === 250 && G.clampMove(-900, 1000, 500) === -250);
console.log(passed + " passed, " + failed + " failed");
process.exit(failed ? 1 : 0);
