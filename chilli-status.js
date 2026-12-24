#!/usr/bin/env node
// Claude Code status-line hook used by sessions started in this app.
// Claude pipes a JSON document (session id, model, context window, cost ...) to stdin after each update;
// we save it per session so the app can show exact numbers. Prints nothing, so the status line stays empty.
const fs = require("fs"),
  path = require("path");
let raw = "";
process.stdin.setEncoding("utf8");
process.stdin.on("data", d => (raw += d));
process.stdin.on("end", () => {
  try {
    const j = JSON.parse(raw);
    const id = String(j.session_id || "").replace(/[^A-Za-z0-9-]/g, "");
    if (!id) return;
    const home = require("os").homedir(),
      local = process.env.LOCALAPPDATA || process.env.TEMP;
    // CHILLI_STATUS_DIR: set only for a side-by-side test profile. No known place = nothing is written, never into the project folder
    const dir =
      process.env.CHILLI_STATUS_DIR ||
      (process.platform === "darwin"
        ? home && path.join(home, "Library", "Application Support", "Chilli", "status")
        : local && path.join(local, "Chilli", "status"));
    if (!dir || !path.isAbsolute(dir)) return;
    fs.mkdirSync(dir, { recursive: true });
    const tmp = path.join(dir, id + ".tmp"),
      dst = path.join(dir, id + ".json");
    fs.writeFileSync(tmp, raw);
    fs.renameSync(tmp, dst);
  } catch (e) {
    /* never break the status line */
  }
});
