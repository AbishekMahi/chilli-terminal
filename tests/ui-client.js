// Tiny client for the window-control pipe \\.\pipe\Chilli.ui.<profile> (docs/UI-AGENT-API.txt). A profile name is required, so it
// can never reach the user's own window. chilli-cli ui is the real client: it also checks which program serves the pipe.
//   node tests/ui-client.js <profile> '{"op":"hello"}' ['{"op":"state"}' ...]     (one connection, one line per answer)
//   const ui = require("./ui-client.js"); await ui.call("agentpipe", { op: "state" }); const s = await ui.session("agentpipe");
"use strict";
const net = require("net");
function pipeName(profile) {
  if (!/^[A-Za-z0-9]{1,16}$/.test(profile || ""))
    throw new Error("a test profile name is required (never the live window's pipe)");
  return "\\\\.\\pipe\\Chilli.ui." + profile;
}
function session(profile, timeoutMs = 6000) {
  return new Promise((resolve, reject) => {
    const sock = net.connect(pipeName(profile));
    let buf = "",
      waiters = [],
      closed = false;
    sock.setEncoding("utf8");
    sock.on("data", d => {
      buf += d;
      let i;
      while ((i = buf.indexOf("\n")) >= 0) {
        const line = buf.slice(0, i);
        buf = buf.slice(i + 1);
        const w = waiters.shift();
        if (w) {
          clearTimeout(w.t);
          w.res(line);
        }
      }
    });
    sock.on("close", () => {
      closed = true;
      for (const w of waiters.splice(0)) {
        clearTimeout(w.t);
        w.rej(new Error("pipe closed"));
      }
    });
    sock.on("error", e => {
      if (waiters.length)
        for (const w of waiters.splice(0)) {
          clearTimeout(w.t);
          w.rej(e);
        }
      else reject(e);
    });
    sock.on("connect", () =>
      resolve({
        raw: line =>
          new Promise((res, rej) => {
            if (closed) return rej(new Error("pipe closed"));
            const w = { res, rej, t: setTimeout(() => rej(new Error("timeout")), timeoutMs) };
            waiters.push(w);
            sock.write(line + "\n");
          }),
        call(obj) {
          return this.raw(JSON.stringify(obj)).then(l => JSON.parse(l));
        },
        close: () => sock.end(),
      }),
    );
  });
}
async function call(profile, obj) {
  const s = await session(profile);
  try {
    return await s.call(obj);
  } finally {
    s.close();
  }
}
module.exports = { call, session, pipeName };
if (require.main === module) {
  (async () => {
    const [profile, ...reqs] = process.argv.slice(2);
    const s = await session(profile);
    for (const r of reqs) console.log(await s.raw(r));
    s.close();
  })().catch(e => {
    console.error(e.message);
    process.exit(1);
  });
}
