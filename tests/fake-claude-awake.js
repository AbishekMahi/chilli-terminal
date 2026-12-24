// Stands in for `claude` in the isolated profile "awake" only (scripts/test-awake.ps1): in the folder encore-api it prints a
// spinner until a file "stop" appears there, in every other folder it prints one line and waits.
"use strict";
const fs = require("fs"),
  path = require("path");
const which = path.basename(process.cwd()),
  stop = path.join(process.cwd(), "stop");
let k = 0;
process.stdout.write("\u2733 fake agent in " + which + "\r\n");
setInterval(() => {
  if (which === "encore-api" && !fs.existsSync(stop)) process.stdout.write("\r\u2733 Working\u2026 " + ++k + "   ");
}, 250);
