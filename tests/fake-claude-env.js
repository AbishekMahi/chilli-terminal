// Stands in for `claude` in the agent pipe test (profile "agentpipe"): prints the session variables the window sets
// (CHILLI_SESSION_ID, CHILLI_TAB_ID) and nothing else, then waits.
"use strict";
process.stdout.write(
  "FAKECLAUDE CSID=" + (process.env.CHILLI_SESSION_ID || "-") + " TID=" + (process.env.CHILLI_TAB_ID || "-") + "\r\n> ",
);
if (process.stdin.isTTY) process.stdin.setRawMode(true);
process.stdin.on("data", d => {
  if (d.includes(0x03)) process.exit(0);
});
setTimeout(() => process.exit(0), 10 * 60 * 1000);
