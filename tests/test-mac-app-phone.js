// The real Mac app and the phone page: the server for this computer only, what it gives without a pairing, and stop.
// No tunnel and no address outside: nothing leaves this Mac.
//   node tests/test-mac-app-phone.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const net = require("net"),
  cp = require("child_process");
const t = require("./mac-app.js").create("phone", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until } = t;
const J = JSON.stringify;

const freePort = () =>
  new Promise(res => {
    const s = net.createServer().listen(0, "127.0.0.1", () => {
      const { port } = s.address();
      s.close(() => res(port));
    });
  });
// the addresses something listens on for this port
const listening = port =>
  (
    cp.spawnSync("/usr/sbin/lsof", ["-nP", `-iTCP:${port}`, "-sTCP:LISTEN"], { encoding: "utf8", windowsHide: true })
      .stdout || ""
  )
    .split("\n")
    .slice(1)
    .filter(Boolean);
const remote = o => ev(`(J(${J({ t: "remote", ...o })}),true)`);
const state = () =>
  t.evAsync(
    `new Promise(res=>{const was=PageExtras.routes.remote;PageExtras.routes.remote=o=>{was(o);if(o.op==="state"){PageExtras.routes.remote=was;res(o)}};J({t:"remote",op:"state"})})`,
  );

async function main() {
  await t.start();
  await t.prompt(await ev("active.id"));

  await step("phone page on this computer only", async () => {
    await ev("(openSettings('remote'),true)");
    await until("!!window.PageExtras?.routes?.remote&&!!$('#set.on')");
    const port = await freePort();
    ok("nothing listens before you start it", !listening(port).length && (await state()).on === false);
    await remote({ op: "setPass", p: "blue kettle 9" });
    await t.sleep(500);
    await remote({ op: "start", mode: "local", port, minutes: 5 });
    ok("start opens the server", await t.waitFor(async () => listening(port).length, 15000), await state());
    const at = listening(port);
    ok("on 127.0.0.1 and nowhere else", at.length > 0 && at.every(l => /TCP (127\.0\.0\.1|\[::1\]):/.test(l)), at);
    ok(
      "the window shows that it is on, with Stop",
      await until("!!$('#phoneOn.on')&&/Stop/.test($('#phoneOn').textContent)"),
    );
    const page = await fetch(`http://127.0.0.1:${port}/`);
    const html = await page.text();
    ok("the page for the phone is served", page.status === 200 && /<html/i.test(html), [
      page.status,
      html.slice(0, 200),
    ]);
    const list = await fetch(`http://127.0.0.1:${port}/api/list`);
    ok("sessions are not given to somebody who is not paired", list.status >= 400, list.status);
    await remote({ op: "pair" });
    const s = await t.waitFor(async () => {
      const x = await state();
      return x.link && x;
    }, 10000);
    ok("a code to pair a phone is made", !!s && /#[\w-]{20,}\.[\w-]{16,}$/.test(s.link), s);
    ok("no phone is paired", !!s && s.devices.length === 0, s?.devices);
    await t.key("escape");
    await until("!$('#set.on')");
    await t.click(
      "[...$('#phoneOn').querySelectorAll('button')].concat($('#phoneOn')).find(b=>/Stop/.test(b.textContent))",
    );
    ok("Stop closes the port", await t.waitFor(async () => !listening(port).length, 10000), listening(port));
    ok("and the sign goes away", await until("!$('#phoneOn.on')"));
  });
}

t.run(main);
