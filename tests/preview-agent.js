// Minimal client for the preview pipe of agents (docs/BROWSER-AGENT-API.txt). One JSON line in, one out.
//   node tests/preview-agent.js <profile|-> '{"t":"preview.state"}'
// Profile "-" is the pipe of the normal install (\\.\pipe\Chilli.preview).
"use strict";
const net = require("net");
function call(profile, msg, timeoutMs = 50000) {
  const name = "\\\\.\\pipe\\Chilli.preview" + (profile && profile !== "-" ? "." + profile : "");
  return new Promise((res, rej) => {
    const s = net.connect(name);
    let buf = "";
    const tm = setTimeout(() => {
      s.destroy();
      rej(new Error("timeout"));
    }, timeoutMs);
    s.on("connect", () => s.write(JSON.stringify(msg) + "\n"));
    s.on("data", d => {
      buf += d;
      const nl = buf.indexOf("\n");
      if (nl >= 0) {
        clearTimeout(tm);
        s.end();
        try {
          res(JSON.parse(buf.slice(0, nl)));
        } catch (e) {
          rej(e);
        }
      }
    });
    s.on("error", e => {
      clearTimeout(tm);
      rej(e);
    });
  });
}
module.exports = { call };
if (require.main === module) {
  const [profile, json] = process.argv.slice(2);
  call(profile, JSON.parse(json || '{"t":"preview.state"}'))
    .then(r => console.log(JSON.stringify(r, null, 1)))
    .catch(e => {
      console.error(e.message);
      process.exit(1);
    });
}
