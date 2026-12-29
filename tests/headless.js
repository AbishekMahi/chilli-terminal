// A browser without a window for tests of the phone page: its own empty profile, spoken to over two pipes, never the user's own.
// PHONE_BROWSER, else one that Playwright downloaded, on a build server also Chrome or Edge.
"use strict";
const fs = require("fs"),
  os = require("os"),
  path = require("path"),
  cp = require("child_process");

function program() {
  if (process.env.PHONE_BROWSER) return process.env.PHONE_BROWSER;
  const cache =
    process.platform === "darwin"
      ? path.join(os.homedir(), "Library/Caches/ms-playwright")
      : path.join(process.env.LOCALAPPDATA || os.homedir(), "ms-playwright");
  const dirs = fs.existsSync(cache)
    ? fs
        .readdirSync(cache)
        .filter(d => /^chromium_headless_shell-/.test(d))
        .sort()
        .reverse()
    : [];
  for (const d of dirs)
    for (const s of fs.readdirSync(path.join(cache, d)))
      for (const n of ["chrome-headless-shell", "chrome-headless-shell.exe", "headless_shell"]) {
        const f = path.join(cache, d, s, n);
        if (fs.existsSync(f)) return f;
      }
  if (!process.env.CI) return "";
  return (
    [
      "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
      "C:/Program Files/Google/Chrome/Application/chrome.exe",
      "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
    ].find(fs.existsSync) || ""
  );
}

async function open(exe) {
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), "chilli-headless-"));
  const b = cp.spawn(
    exe,
    [
      "--headless",
      "--disable-gpu",
      "--no-first-run",
      "--disable-extensions",
      "--disable-background-networking",
      "--disable-sync",
      "--mute-audio",
      "--remote-debugging-pipe",
      "--user-data-dir=" + profile,
      "about:blank",
    ],
    { stdio: ["ignore", "ignore", "ignore", "pipe", "pipe"], windowsHide: true },
  );
  const ended = new Promise(r => b.once("exit", r));
  let n = 0,
    buf = "",
    session;
  const wait = new Map();
  b.stdio[4].on("data", d => {
    const l = (buf + d).split("\0");
    buf = l.pop();
    for (const x of l) {
      const m = JSON.parse(x),
        w = wait.get(m.id);
      if (!w) continue;
      wait.delete(m.id);
      m.error ? w.rej(new Error(m.error.message)) : w.res(m.result);
    }
  });
  const send = (method, params = {}) =>
    new Promise((res, rej) => {
      const id = ++n;
      wait.set(id, { res, rej });
      b.stdio[3].write(JSON.stringify({ id, method, params, sessionId: session }) + "\0");
    });
  const ev = async expression => {
    const r = await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true });
    if (r.exceptionDetails)
      throw new Error((r.exceptionDetails.exception || {}).description || r.exceptionDetails.text);
    return r.result.value;
  };
  // its first tab: a second one would count as in the background, without the keyboard
  let first;
  while (!first) first = (await send("Target.getTargets")).targetInfos.find(t => t.type === "page");
  const { targetId } = first;
  ({ sessionId: session } = await send("Target.attachToTarget", { targetId, flatten: true }));
  await send("Page.enable");
  await send("Runtime.enable");
  return {
    send,
    ev,
    async close() {
      session = undefined;
      send("Browser.close").catch(() => {});
      const timer = setTimeout(() => b.kill(), 5000);
      await ended;
      clearTimeout(timer);
      fs.rmSync(profile, { recursive: true, force: true, maxRetries: 5 });
    },
  };
}
module.exports = { program, open };
