// Tiny Chrome DevTools Protocol client for the test windows (Node 22 or later, no packages). Only a test profile opens the port.
//   node tests/cdp.js eval "<js>" --port <port>
//   node tests/cdp.js evalfile <file.js> --port <port>
//   node tests/cdp.js shot <file.png> --port <port>
//   node tests/cdp.js reload --port <port>
"use strict";
async function connect(port) {
  // Refuses a port that does not belong to the test window of CHILLI_GUARD_EXE (scripts/assert-port.ps1).
  if (process.env.CHILLI_GUARD_EXE) {
    const g = require("path").join(__dirname, "..", "scripts", "assert-port.ps1");
    const r = require("child_process").spawnSync(
      "powershell",
      ["-NoProfile", "-File", g, "-Exe", process.env.CHILLI_GUARD_EXE, "-Port", String(port)],
      { windowsHide: true, encoding: "utf8" },
    );
    if (r.status !== 0)
      throw new Error(
        "port guard refused port " +
          port +
          ": " +
          ((r.stderr || r.stdout || "").split(/\r?\n/).find(l => l.trim()) || "unknown"),
      );
  }
  const list = await (await fetch(`http://127.0.0.1:${port}/json`)).json();
  const pg = list.find(p => p.type === "page" && /^https:\/\/app\.term\//.test(p.url));
  if (!pg) throw new Error("No Chilli page on port " + port);
  const ws = new WebSocket(pg.webSocketDebuggerUrl);
  await new Promise((res, rej) => {
    ws.onopen = res;
    ws.onerror = rej;
  });
  let id = 0;
  const wait = new Map(),
    handlers = new Map();
  ws.onmessage = ev => {
    const m = JSON.parse(ev.data);
    if (m.id && wait.has(m.id)) {
      const w = wait.get(m.id);
      wait.delete(m.id);
      m.error ? w.rej(new Error(m.error.message)) : w.res(m.result);
    } else if (m.method && handlers.has(m.method)) handlers.get(m.method)(m.params);
  };
  const send = (method, params = {}) =>
    new Promise((res, rej) => {
      const i = ++id;
      wait.set(i, { res, rej });
      ws.send(JSON.stringify({ id: i, method, params }));
    });
  const evaluate = async expr => {
    const r = await send("Runtime.evaluate", { expression: expr, awaitPromise: true, returnByValue: true });
    if (r.exceptionDetails)
      throw new Error(
        "page: " +
          ((r.exceptionDetails.exception && r.exceptionDetails.exception.description) || r.exceptionDetails.text),
      );
    return r.result.value;
  };
  const shot = async file => {
    const r = await send("Page.captureScreenshot", { format: "png" });
    require("fs").writeFileSync(file, Buffer.from(r.data, "base64"));
    return file;
  };
  return { send, evaluate, shot, on: (method, fn) => handlers.set(method, fn), close: () => ws.close() };
}
module.exports = { connect };
if (require.main === module) {
  (async () => {
    const a = process.argv.slice(2);
    const pi = a.indexOf("--port");
    if (pi < 0) throw new Error("--port is required");
    const port = +a.splice(pi, 2)[1];
    const c = await connect(port);
    try {
      if (a[0] === "eval") console.log(JSON.stringify(await c.evaluate(a[1]), null, 1));
      else if (a[0] === "evalfile")
        console.log(JSON.stringify(await c.evaluate(require("fs").readFileSync(a[1], "utf8")), null, 1));
      else if (a[0] === "shot") console.log(await c.shot(a[1]));
      else if (a[0] === "reload") {
        await c.send("Page.reload", { ignoreCache: true });
        console.log("reloaded (cache ignored)");
      } else console.log("usage: eval <js> | evalfile <file> | shot <file> | reload, with --port <port>");
    } finally {
      c.close();
    }
  })().catch(e => {
    console.error(e.message);
    process.exit(1);
  });
}
