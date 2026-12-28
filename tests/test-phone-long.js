// Long paragraphs in the phone's chat: shown whole, and never at the price of a secret (web/remote.js, plain and parted).
"use strict";
const fs = require("fs"),
  path = require("path");
const WEB = path.join(__dirname, "..", "web");
const src = fs.readFileSync(path.join(WEB, "remote.js"), "utf8").replace(/\r/g, "");
const D = require(path.join(WEB, "uiagent-dialog.js"));
const from = src.indexOf("  const PART = "),
  to = src.indexOf("  // only after masking");
let count = 0,
  bad = 0;
function ok(name, good, more) {
  count++;
  if (!good) bad++;
  console.log(
    (good ? "PASS " : "FAIL ") + name + (good || more === undefined ? "" : "  " + String(more).slice(0, 300)),
  );
}
ok("the code is found", from > 0 && to > from);
const cleanText = (s, n) => String(s).slice(0, n);
const plain = new Function("cleanText", src.slice(from, to) + "return plain;")(cleanText);

const sentence = "This is a harmless sentence about the weather. ",
  long = sentence.repeat(300).trim();
ok("a paragraph of 14000 characters arrives as it is", plain(D, long) === long, plain(D, long));
ok("short text and line ends stay", plain(D, "a\n\nb\tc\n") === "a\n\nb  c\n");
ok("many long lines stay apart", plain(D, long + "\n" + long) === long + "\n" + long);
const key = "ghp_" + "a1B2c3D4e5".repeat(4);
let leaked = 0,
  shown = 0;
// a secret at every place of the text, so that also every place to part it is met
for (const secret of [
  key,
  "password: Hunter2, xyz",
  'password = "blue kettle, nine. Lives"',
  "Authorization: Bearer " + "abcDEF123456".repeat(3),
])
  for (let at = 0; at < 60; at++) {
    const text = sentence.repeat(at) + "Then " + secret + " and so on. " + sentence.repeat(120 - at),
      out = plain(D, text);
    const short = plain(D, "Then " + secret + " and so on. ");
    // nothing that the masking hides in a short text may stand in the long one
    for (const w of [key.slice(4, 20), "Hunter2", "blue kettle", "abcDEF123456"])
      if (secret.includes(w) && !short.includes(w) && out.includes(w)) leaked++;
    if (out.includes("harmless")) shown++;
  }
ok("no secret gets through at any place", leaked === 0, leaked);
ok("and the text around it is shown", shown === 240, shown);
const blob = "x1Y2".repeat(1000);
ok(
  "a line without a place to part it stays hidden",
  !plain(D, blob).includes("x1Y2x1Y2") && /too long/.test(plain(D, blob)),
);
ok("the join mark cannot be sent in", plain(D, "a\uE000\nb") === "a\nb");
console.log("phone long: " + (count - bad) + "/" + count + " passed");
process.exit(bad ? 1 : 0);
