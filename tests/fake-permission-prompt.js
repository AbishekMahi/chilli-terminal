// Prints a permission question in Claude's style in the main screen buffer, holds it for HOLD ms without reading input, then
// clears the screen and the scrollback and ends. Used by scripts/test-agent-cli.ps1.
//   node tests/fake-permission-prompt.js [HOLD_MS]
"use strict";
const hold = Math.max(1000, Math.min(60000, parseInt(process.argv[2] || "12000", 10) || 12000));
process.stdout.write(
  "\r\n Bash command\r\n\r\n   npm test\r\n   Run the test suite\r\n\r\n Do you want to proceed?\r\n ❯ 1. Yes\r\n   2. No, and tell Claude what to do differently (esc)\r\n",
);
setTimeout(() => {
  process.stdout.write("\x1b[2J\x1b[3J\x1b[H");
  process.exit(0);
}, hold);
