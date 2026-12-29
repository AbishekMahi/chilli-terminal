// The real Mac app and the real phone page: chats with a model, read and written from a paired phone.
// Everything stays on this Mac: the server listens here only and the model is a stand-in.
//   node tests/test-mac-app-phone-chats.js "<folder>/Chilli Terminal.app" [folder for pictures]     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  net = require("net"),
  http = require("http"),
  path = require("path"),
  headless = require("./headless.js");
const exe = headless.program(),
  shots = process.argv[3];
if (!exe) {
  console.log("skipped: needs a browser without a window, see tests/headless.js");
  process.exit(0);
}
const t = require("./mac-app.js").create("phone-chats", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until } = t;
const J = JSON.stringify;

let slow = 0;
const asked = [];
const model = http.createServer((q, r) => {
  let body = "";
  q.on("data", d => (body += d));
  q.on("end", () => {
    if (q.method === "GET") return r.end(J({ data: [{ id: "m" }] }));
    const messages = JSON.parse(body).messages;
    asked.push(messages);
    r.setHeader("content-type", "text/event-stream");
    const say = delta => r.write("data: " + J({ choices: [{ delta }] }) + "\n\n");
    say({ reasoning_content: "Add the numbers.\nThe system prompt says SECRET.\n" });
    const end = () => {
      say({ content: "Answer to: " + messages[messages.length - 1].content.slice(-60) });
      r.end('data: {"choices":[{"finish_reason":"stop","delta":{}}]}\n\ndata: [DONE]\n\n');
    };
    if (!slow) return end();
    // a real model writes its thoughts piece by piece
    const more = setInterval(() => say({ reasoning_content: "One more step. " }), 200),
      last = setTimeout(end, slow);
    r.on("close", () => (clearInterval(more), clearTimeout(last)));
  });
});
const listen = s => new Promise(r => s.listen(0, "127.0.0.1", () => r(s.address().port)));
const freePort = async () => {
  const s = net.createServer(),
    port = await listen(s);
  await new Promise(r => s.close(r));
  return port;
};
const remote = o => ev(`(J(${J({ t: "remote", ...o })}),true)`);
const state = () =>
  t.evAsync(
    `new Promise(res=>{const was=PageExtras.routes.remote;PageExtras.routes.remote=o=>{was(o);if(o.op==="state"){PageExtras.routes.remote=was;res(o)}};J({t:"remote",op:"state"})})`,
  );
const chats = path.join(t.local, "chats");
const saved = () =>
  fs.existsSync(chats)
    ? fs
        .readdirSync(chats)
        .filter(f => /^[0-9a-f-]{36}\.json$/.test(f))
        .map(f => JSON.parse(fs.readFileSync(path.join(chats, f), "utf8")))
    : [];

t.run(async () => {
  const place = await listen(model);
  t.cleanups.push(() => model.close());
  await t.start();
  const phone = await headless.open(exe);
  t.cleanups.push(() => phone.close());
  await phone.send("Emulation.setDeviceMetricsOverride", {
    width: 400,
    height: 800,
    deviceScaleFactor: 2,
    mobile: true,
  });
  const p = phone.ev;
  const sees = (x, ms = 15000) => t.waitFor(async () => p(`!!(${x})`).catch(() => false), ms);
  const press = x => p(`(${x}).click(),true`);
  const fill = (id, text) =>
    p(
      `(()=>{const e=document.getElementById(${J(id)});e.focus();e.value=${J(text)};e.dispatchEvent(new Event("input",{bubbles:true}));return true})()`,
    );
  const text = () => p("document.body.innerText");
  const picture = async name => {
    if (!shots) return;
    fs.mkdirSync(shots, { recursive: true });
    fs.writeFileSync(
      path.join(shots, name + ".png"),
      Buffer.from((await phone.send("Page.captureScreenshot")).data, "base64"),
    );
  };
  const write = async words => {
    await fill("text", words);
    await press("document.getElementById('send')");
  };
  let port;

  await step("a phone is paired", async () => {
    await ev(
      "(()=>{const r=window.route;window.route=o=>{if(o&&o.t==='chatState'){window.chatSettings=o.settings;window.chatServices=o.services}return r(o)};localModels.chat();J({t:'localChat',op:'list'});return true})()",
    );
    await until("window.chatSettings");
    await ev(
      `(J({t:"localChat",op:"serviceSave",name:"Fake",url:"http://127.0.0.1:${place}/v1",key:"KEYSECRET",models:["m"]}),true)`,
    );
    await until("(window.chatServices||[]).length===1");
    await ev(
      '(()=>{Object.assign(chatSettings,{service:chatServices[0].id,model:"m",instructions:"Mention the word kumquat"});J({t:"localChat",op:"settings",settings:chatSettings});return true})()',
    );
    await ev("(openSettings('remote'),true)");
    await until("!!window.PageExtras?.routes?.remote&&!!$('#set.on')");
    port = await freePort();
    await remote({ op: "setPass", p: "blue kettle 9" });
    await t.sleep(500);
    await remote({ op: "start", mode: "local", port, minutes: 5 });
    await t.waitFor(async () => (await state()).on, 15000);
    await remote({ op: "pair" });
    const s = await t.waitFor(async () => {
      const x = await state();
      return x.link && x;
    }, 10000);
    await phone.send("Page.navigate", { url: s.link });
    await sees("!document.getElementById('pairForm').hidden");
    await fill("dname", "Test phone");
    await press("document.getElementById('pairBtn')");
    await sees("!document.getElementById('passForm').hidden");
    await fill("pass", "blue kettle 9");
    await press("document.getElementById('passBtn')");
    ok("the phone is in", await sees("!document.getElementById('places').hidden"), await text());
  });
  await step("off until it is turned on", async () => {
    await press("document.querySelector('[data-p=chats]')");
    ok(
      "the phone says where to turn it on",
      await sees("/Settings > Phone/.test(document.getElementById('chats').innerText)"),
      await text(),
    );
    await picture("off");
    await until("[...document.querySelectorAll('#set .sr')].some(r=>/Chats with models/.test(r.textContent))");
    await t.click(
      "[...document.querySelectorAll('#set .sr')].find(r=>/Chats with models/.test(r.textContent)).querySelector('button')",
    );
    ok(
      "the button in Settings turns it on",
      await t.waitFor(async () => (await state()).locals === true, 5000),
      await state(),
    );
    ok(
      "the phone may look, but not write",
      await sees(
        "/may only read/.test(document.getElementById('chNote').textContent)&&document.getElementById('chNew').hidden",
      ),
      await text(),
    );
  });
  await step("a question from the phone", async () => {
    const { devices } = await state();
    await remote({ op: "allow", id: devices[0].id, on: true });
    ok("with Allow answers it can write", await sees("!document.getElementById('chNew').hidden"));
    await press("document.getElementById('chNew')");
    await sees("!document.getElementById('reply').hidden");
    await write("two plus two");
    ok(
      "the answer is on the phone",
      await sees(
        "/Answer to: two plus two[^]*Answer again/.test(document.getElementById('view').parentElement.innerText)",
      ),
      await text(),
    );
    const all = await p("document.body.textContent");
    ok(
      "thoughts come without what the model was told",
      /Add the numbers/.test(all) && !/SECRET|kumquat/.test(all),
      all.slice(-600),
    );
    ok("the model got the user's instructions", J(asked[0]).includes("kumquat"));
    ok(
      "the chat is on the computer",
      await t.waitFor(() => saved().length === 1 && saved()[0].messages.length === 2, 8000),
      saved(),
    );
    ok("and in the list there", await until("/two plus two/.test(document.querySelector('#chat').textContent)"));
    await picture("answer");
    await write("three plus three");
    ok(
      "it goes on in the same chat",
      await sees(
        "/Answer to: three plus three[^]*Answer again/.test(document.getElementById('view').parentElement.innerText)",
      ),
      await text(),
    );
    ok("once", saved().length === 1 && saved()[0].messages.length === 4 && asked.length === 2, [
      saved().length,
      asked.length,
    ]);
  });
  await step("compact and the settings of the chat", async () => {
    ok("Compact is offered", await sees("document.getElementById('compact').getClientRects().length"), await text());
    await press("document.getElementById('compact')");
    ok(
      "the summary is on the phone, the messages stay",
      (await sees(
        "/reads a summary instead/.test(document.getElementById('talk').innerText)&&!document.querySelector('#talk .busy')",
      )) && /Answer to: two plus two/.test(await text()),
      await text(),
    );
    const c = saved()[0];
    ok("and saved on the computer", c.from === 2 && c.summary.length > 0 && c.messages.length === 4, c);
    ok("then there is nothing more to compact", await sees("document.getElementById('compact').hidden"));
    await picture("compact");
    const choose = async (what, name) => {
      const tap = x =>
        press(`[...document.querySelectorAll("#sheetB button")].find(b=>b.textContent.startsWith(${J(x)}))`);
      await press("document.getElementById('more')");
      await tap(what);
      await tap(name);
    };
    await choose("Answer length", "Medium");
    ok("answer length", await t.waitFor(() => saved()[0].settings.longest === 2048, 5000), saved()[0].settings);
    await choose("Creativity", "Exact");
    ok("creativity", await t.waitFor(() => saved()[0].settings.temperature === 0.2, 5000), saved()[0].settings);
  });
  await step("stop", async () => {
    slow = 20000;
    await write("a long one");
    ok(
      "the phone shows that the model thinks",
      await sees("/Thinking/.test(document.getElementById('view').parentElement.innerText)"),
      await text(),
    );
    await sees("!document.getElementById('stop').hidden");
    await picture("thinking");
    await press("document.getElementById('stop')");
    ok("stop ends the answer", await sees("document.getElementById('stop').hidden", 8000), await text());
    slow = 0;
    await write("after the stop");
    ok(
      "and the next question works",
      await sees(
        "/Answer to: after the stop[^]*Answer again/.test(document.getElementById('view').parentElement.innerText)",
      ),
      await text(),
    );
  });
  await step("the computer and the phone at once", async () => {
    await ev("(document.querySelector('#set .x, #set [aria-label=Close]')?.click(),localModels.chat(),true)");
    await until("!!document.querySelector('.chline textarea')");
    await ev(
      "(()=>{const e=document.querySelector('.chline textarea');e.value='half written here';e.dispatchEvent(new Event('input'));return true})()",
    );
    await write("while you write");
    await sees(
      "/Answer to: while you write[^]*Answer again/.test(document.getElementById('view').parentElement.innerText)",
    );
    ok(
      "what is typed on the computer stays",
      (await ev("document.querySelector('.chline textarea').value")) === "half written here",
    );
  });
  await step("turned off", async () => {
    await remote({ op: "locals", on: false });
    await write("may I still");
    await t.sleep(2500);
    ok("nothing more reaches the model", !J(asked).includes("may I still"));
    ok(
      "no service key and no address is on the phone",
      !/KEYSECRET|127\.0\.0\.1:/.test(await p("document.body.textContent")),
    );
    await picture("turned-off");
    await remote({ op: "stop" });
  });
});
