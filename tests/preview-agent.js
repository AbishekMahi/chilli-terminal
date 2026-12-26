// Minimal client for the preview pipe of agents (docs/BROWSER-AGENT-API.txt). One JSON line in, one out.
//   node tests/preview-agent.js <profile|-> '{"t":"preview.state"}'
// Profile "-" is the pipe of the normal install (\\.\pipe\Chilli.preview).
"use strict";
const net = require("net"),
  fs = require("fs"),
  os = require("os"),
  path = require("path");
// The keys of sessions (app/SessionKeys.cs): a test runs outside of them, so it lets each shell write its key into a file.
// A call without a session uses the first one that was learned.
const keys = {};
let first = 0;
async function learn(c, ids) {
  for (const id of ids) {
    const f = path.join(os.tmpdir(), "chilli-test-key-" + process.pid + "-" + id);
    for (let i = 0; i < 40 && !keys[id]; i++) {
      if (i % 10 === 0)
        await c.evaluate(
          "post(" +
            JSON.stringify("I" + id + "\n[IO.File]::WriteAllText('" + f + "',$env:CHILLI_SESSION_KEY)\r") +
            ");true",
        );
      await new Promise(r => setTimeout(r, 500));
      try {
        keys[id] = fs.readFileSync(f, "utf8");
        fs.unlinkSync(f);
      } catch (e) {
        // the shell is still starting
      }
    }
    if (!keys[id]) throw new Error("session " + id + " has no key");
    first = first || id;
  }
}
function call(profile, msg, timeoutMs = 50000) {
  const name = "\\\\.\\pipe\\Chilli.preview" + (profile && profile !== "-" ? "." + profile : "");
  const key = msg.session === undefined ? keys[first] : keys[msg.session];
  if (key && msg.sessionKey === undefined) msg = { ...msg, sessionKey: key };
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
module.exports = { call, learn, keys };
if (require.main === module) {
  const [profile, json] = process.argv.slice(2);
  call(profile, JSON.parse(json || '{"t":"preview.state"}'))
    .then(r => console.log(JSON.stringify(r, null, 1)))
    .catch(e => {
      console.error(e.message);
      process.exit(1);
    });
}
