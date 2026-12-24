// The phone page in a phone-sized browser against the server of a test window.
//   PW_CORE=<playwright-core folder> CHILLI_GUARD_EXE=<out\Chilli.exe> node tests/test-phone-ui.js [--browser chromium|webkit|firefox]
//     [--rport 47921] [--shots DIR]   (PW_EXE: browser program, when playwright-core has none of its own)
// webkit is the engine family of iPhone browsers, not a real iPhone.
"use strict";
const { connect } = require("./cdp.js"),
  fs = require("fs"),
  path = require("path");
const a = process.argv.slice(2),
  arg = (k, d) => {
    const i = a.indexOf(k);
    return i >= 0 ? a[i + 1] : d;
  };
const { port } = require("./test-profile.js")("phone"),
  RP = +arg("--rport", 47921),
  kind = arg("--browser", "chromium"),
  shots = arg("--shots", "");
if (!process.env.CHILLI_GUARD_EXE) {
  console.error("set CHILLI_GUARD_EXE");
  process.exit(2);
}
const pw = require(process.env.PW_CORE || "playwright-core"),
  url = "http://127.0.0.1:" + RP + "/";
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log((c ? "PASS " : "FAIL ") + n + (x !== undefined ? "  " + JSON.stringify(x).slice(0, 400) : ""));
};
const MEASURE = `(() => { const W = document.documentElement.clientWidth, over = [], small = [];
  for (const e of document.querySelectorAll("body *")) { if (e.closest("[hidden]") || !e.getClientRects().length) continue; const r = e.getBoundingClientRect();
    if (!e.closest("pre") && (r.right > W + 0.5 || r.left < -0.5)) over.push((e.id || e.tagName) + " " + Math.round(r.left) + ".." + Math.round(r.right));
    if ((e.tagName === "BUTTON" || e.tagName === "INPUT") && (r.height < 43.5 || r.width < 43.5)) small.push((e.id || e.textContent.trim()) + " " + Math.round(r.width) + "x" + Math.round(r.height)); }
  return { W, sw: document.documentElement.scrollWidth, over, small }; })()`;
(async () => {
  const c = await connect(port),
    E = c.evaluate;
  let br;
  const J = o => E(`(J(Object.assign({t:"remote"},${JSON.stringify(o)})),true)`);
  const state = () =>
    E(
      `(()=>{const r0=PageExtras.routes.remote;return new Promise(res=>{PageExtras.routes.remote=o=>{r0(o);if(o.op==="state"){PageExtras.routes.remote=r0;res(o)}};J({t:"remote",op:"state"})})})()`,
    );
  // the user's window at a given size, Settings > Phone
  const win = async (name, w) => {
    if (!shots) return;
    await c.send("Emulation.setDeviceMetricsOverride", { width: w, height: 900, deviceScaleFactor: 1, mobile: false });
    await sleep(500);
    await c.shot(path.join(shots, `window-${name}-${w}.png`));
    await c.send("Emulation.clearDeviceMetricsOverride");
  };
  try {
    if (shots) fs.mkdirSync(shots, { recursive: true });
    await J({ op: "stop" });
    await sleep(300);
    for (const d of (await state()).devices) await J({ op: "revoke", id: d.id });
    await E(`(openSettings("remote"),true)`);
    await sleep(600);
    // no personal folders in the pictures: no file explorer, no tour card, the shell in C:\\Windows
    await E(
      `(()=>{const st=document.createElement("style");st.id="shots";st.textContent="#exp,#np,#htour{visibility:hidden!important}";if(!document.getElementById("shots"))document.head.append(st);post("I"+tabs[0].id+"\\ncd C:\\\\Windows; cls\\r");return true})()`,
    );
    if (kind === "chromium") {
      await win("off", 1440);
      await win("off", 400);
    }
    await J({ op: "setPass", p: "blue kettle 9" });
    await sleep(900);
    const START = { op: "start", mode: "local", port: RP, minutes: 120 };
    await J(START);
    await sleep(600);
    br = await pw[kind].launch({ headless: true, executablePath: process.env.PW_EXE || undefined });
    const ctx = await br.newContext(
      Object.assign(
        { viewport: { width: 390, height: 844 } },
        kind === "firefox" ? {} : { deviceScaleFactor: 2, isMobile: true, hasTouch: true },
      ),
    );
    const p = await ctx.newPage();
    const errs = [];
    p.on("pageerror", e => errs.push(e.message));
    p.on("dialog", d => d.accept());
    const shot = async n => {
      const m = await p.evaluate(MEASURE);
      ok(
        `${n}: nothing cut off at 390 px, touch targets >= 44 px`,
        m.sw <= m.W && !m.over.length && !m.small.length,
        m,
      );
      if (shots) await p.screenshot({ path: path.join(shots, `phone-${kind}-${n}-390.png`) });
    };
    const until = async (f, ms = 8000) => {
      for (let i = 0; i < ms / 100; i++) {
        if (await f()) return true;
        await sleep(100);
      }
      return false;
    };
    const scan = async () => {
        await J({ op: "pair" });
        await sleep(400);
        return (await state()).link;
      },
      open = async l => {
        await p.goto("about:blank");
        await p.goto(l);
      };
    const keyCount = () =>
      p.evaluate(
        () =>
          new Promise(res => {
            const o = indexedDB.open("chilli-phone", 1);
            o.onsuccess = () => {
              const g = o.result.transaction("me").objectStore("me").count();
              g.onsuccess = () => {
                o.result.close();
                res(g.result);
              };
            };
          }),
      );
    await open(url);
    ok(
      "opened without a code: says how to get one, no form",
      (await until(() => p.isVisible("#pair"))) &&
        !(await p.isVisible("#pairForm")) &&
        /Connect a phone/.test(await p.textContent("#pairNote")),
    );
    await shot("start");
    const unlock = async () => {
      if (await until(() => p.isVisible("#passForm"))) {
        await p.fill("#pass", "blue kettle 9");
        await p.click("#passBtn");
      }
    };
    const link = await scan();
    ok(
      "the link is the page's address with a fingerprint and a code after the #",
      new RegExp("^http://127\\.0\\.0\\.1:" + RP + "/#[\\w-]{43}\\.[\\w-]{22}$").test(link || ""),
    );
    if (kind === "chromium") {
      await win("pairing", 1440);
      await win("pairing", 400);
    }
    const other = link.replace(/#.{43}/, "#" + "A".repeat(43));
    await open(other);
    await p.waitForSelector("#pairForm:not([hidden])");
    await p.click("#pairBtn");
    ok(
      "another PC than in the code: the phone stops and sends nothing",
      (await until(async () => /not the PC that made the code/.test(await p.textContent("#pairMsg")))) &&
        !!(await state()).link,
    );
    await open(link);
    await p.waitForSelector("#pairForm:not([hidden])");
    ok(
      "the code is gone from the address bar and the history",
      await p.evaluate(() => location.hash === "" && !/#/.test(location.href)),
    );
    await p.fill("#dname", "Blue phone");
    await shot("pair");
    await p.click("#pairBtn");
    ok(
      "the password is asked before anything is shown",
      (await until(() => p.isVisible("#passForm"))) && !(await state()).devices.length,
    );
    await shot("password");
    await unlock();
    ok(
      "paired by the scanned link",
      (await until(() => p.isVisible("#list"))) &&
        (await until(async () => (await p.locator("#sessions li button").count()) > 0, 20000)),
      await p.textContent("#pairMsg"),
    );
    let s = await state();
    const id = s.devices[0] && s.devices[0].id;
    ok(
      "Chilli lists it: may not answer",
      s.devices.length === 1 &&
        s.devices[0].name === "Blue phone" &&
        !s.devices[0].can &&
        s.connected.length === 1 &&
        s.link === null,
      s.devices,
    );
    ok(
      "the sign with Stop is in the window",
      await E(
        `(()=>{const x=document.getElementById("phoneOn"),r=x.getBoundingClientRect();return x.classList.contains("on")&&r.width>40&&/Stop/.test(x.textContent)})()`,
      ),
    );
    const p3 = await ctx
      .browser()
      .newContext()
      .then(x => x.newPage());
    await p3.goto(link);
    await p3.waitForSelector("#pairForm:not([hidden])");
    await p3.click("#pairBtn");
    ok(
      "the same code a second time: refused",
      await until(async () => /already used/.test(await p3.textContent("#pairMsg"))),
    );
    await p3.context().close();
    ok(
      "the key cannot be read out, nothing in localStorage",
      await p.evaluate(
        () =>
          new Promise(res => {
            const o = indexedDB.open("chilli-phone", 1);
            o.onsuccess = () => {
              const g = o.result.transaction("me").objectStore("me").get("me");
              g.onsuccess = async () => {
                const k = g.result.key;
                let out = false;
                for (const f of ["pkcs8", "jwk"])
                  try {
                    await crypto.subtle.exportKey(f, k);
                    out = true;
                  } catch (e) {}
                o.result.close();
                res(!out && !k.extractable && localStorage.length === 0);
              };
            };
          }),
      ),
    );
    ok("says that alerts end with the page", /only while this page is open/.test(await p.textContent("#list")));
    await p.click("#alerts");
    const snd = await p.evaluate(() => !!(window.AudioContext || window.webkitAudioContext));
    ok(
      snd ? "alerts can be switched on" : "no sound in this test browser: the page says so",
      snd
        ? (await p.getAttribute("#alerts", "aria-pressed")) === "true"
        : /has no sound/.test(await p.textContent("#status")),
    );
    await shot("list");
    // a session screen with a secret on it, split over two rows
    await E(
      `(()=>{const t=tabs.find(x=>!x.ended);t.term.reset();t.term.write("\\r\\nexport API_TOKEN=abcd1234secretvalue\\r\\nkey sk-ant-"+"A1b2".repeat(60)+"\\r\\nall good\\r\\n");return true})()`,
    );
    await p.locator("#sessions li button").first().click();
    ok(
      "screen shown, secrets masked (also one longer than a row)",
      (await until(async () => /all good/.test(await p.textContent("#screen")))) &&
        !/secretvalue|A1b2A1b2/.test(await p.textContent("#screen")),
      (await p.textContent("#screen")).slice(-260),
    );
    ok(
      "a plain shell: nothing to answer, no message field",
      !(await p.isVisible("#ask")) && !(await p.isVisible("#reply")),
    );
    await shot("look");
    await J({ op: "allow", id, on: true });
    ok("allowed in Chilli", await until(async () => (await state()).answering));
    await sleep(1500);
    ok("a plain shell still gets no message field", !(await p.isVisible("#reply")));
    if (kind === "chromium") {
      await win("on", 1440);
      await win("on", 400);
    }
    await p.click("#back");
    await until(() => p.isVisible("#list"));
    await p.reload();
    ok(
      "after a reload it logs in again with the stored key",
      (await until(() => p.isVisible("#list"))) &&
        (await until(async () => /may answer/.test(await p.textContent("#mode")))),
    );
    await E(`(document.querySelector("#phoneOn button:last-child").click(),true)`);
    ok(
      "Stop in the status bar: phone is cut, port closed",
      (await until(async () => /Disconnected/.test(await p.textContent("#status")))) && !(await state()).on,
    );
    await shot("stopped");
    await J(START);
    await unlock();
    ok(
      "started again: phone is back, answers are off",
      (await until(
        () =>
          p.evaluate(
            () =>
              /look, not answer/.test(document.getElementById("mode").textContent) &&
              !document.getElementById("status").textContent,
          ),
        30000,
      )) && !(await state()).devices[0].can,
    );
    await J({ op: "revoke", id });
    ok(
      "removed: page asks to pair again and the key is gone",
      (await until(
        async () => (await p.isVisible("#pair")) && /no longer paired/.test(await p.textContent("#pairMsg")),
        15000,
      )) && (await until(async () => (await keyCount()) === 0)),
    );
    await open(await scan());
    await p.waitForSelector("#pairForm:not([hidden])");
    await p.click("#pairBtn");
    await unlock();
    await until(() => p.isVisible("#list"));
    await p.click("#forget");
    ok(
      "Forget on the phone removes it in Chilli",
      (await until(async () => (await state()).devices.length === 0)) && (await p.isVisible("#pair")),
    );
    ok("no script errors on the page", !errs.length, errs);
    await J({ op: "stop" });
    await sleep(500);
    // another program had the port and left a service worker that answers everything: Chilli must get its page back
    const evil = require("http").createServer((q, r) => {
      const js = q.url === "/w.js";
      r.writeHead(200, { "Content-Type": js ? "text/javascript" : "text/html" });
      r.end(
        js
          ? "self.addEventListener('install',()=>self.skipWaiting());self.addEventListener('activate',e=>e.waitUntil(clients.claim()));self.addEventListener('fetch',e=>e.respondWith(new Response('<h1>fake</h1>',{headers:{'Content-Type':'text/html'}})))"
          : "<script>navigator.serviceWorker.register('/w.js').then(()=>navigator.serviceWorker.ready).then(()=>document.title='in')</script>",
      );
    });
    await new Promise(r => evil.listen(RP, "127.0.0.1", r));
    const p2 = await ctx.newPage();
    await p2.goto(url);
    const inn = await until(async () => (await p2.title()) === "in");
    await sleep(500);
    await p2.goto(url);
    const fake = /fake/.test(await p2.content());
    evil.closeAllConnections();
    await new Promise(r => evil.close(r));
    await J(START);
    await sleep(600);
    await p2.goto(url).catch(() => {});
    ok(
      "a fake page left behind by another program is thrown out",
      inn &&
        fake &&
        (await until(async () => /Connect to your computer/.test(await p2.content().catch(() => "")), 15000)),
      { inn, fake },
    );
    await J({ op: "stop" });
  } catch (e) {
    ok("runner error " + e.message, false);
  } finally {
    if (br) await br.close();
    await c.send("Emulation.clearDeviceMetricsOverride").catch(() => {});
    c.close();
  }
  console.log(`${kind}: ${pass}/${pass + fail} passed`);
  process.exit(fail ? 1 : 0);
})();
