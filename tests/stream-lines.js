// Prints "tick N" every 40 ms for MS ms, then ends. Used by scripts/test-agent-cli.ps1.
//   node tests/stream-lines.js [MS]
"use strict";
const ms = Math.max(200, Math.min(30000, parseInt(process.argv[2] || "3000", 10) || 3000));
let i = 0;
const t = setInterval(() => process.stdout.write("tick " + i++ + "\r\n"), 40);
setTimeout(() => {
  clearInterval(t);
  process.exit(0);
}, ms);
