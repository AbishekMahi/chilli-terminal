// The real Mac app and launchers that start by themselves: set by hand in the settings, started once by the clock.
//   node tests/test-mac-app-schedule.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const { create } = require("./mac-app.js");
const t = create("schedule", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until } = t;
const TURN_MS = 80000; // the next full minute and some
const J = JSON.stringify;
const card = id => `document.querySelector('#set .lc[data-id="${id}"]')`;
const part = (id, p) => `${card(id)}.querySelector('[data-part="${p}"]')`;
const set = (id, p, v) =>
  ev(
    `(()=>{const e=${part(id, p)};e.value=${J(v)};e.dispatchEvent(new Event("change",{bubbles:true}));return true})()`,
  );
const row = id => ev(`${card(id)}.querySelector('.lnext').textContent`);
const ran = name => `tabs.filter(t=>t.name===${J(name)}).length`;

async function main() {
  await t.start();
  await t.prompt(await ev("active.id"));
  const first = await ev("active.id");
  await ev(`(store.set("launchers",[
    {id:1,name:"Nightly",kind:"command",cmd:"echo it-$((40+2))",folder:"",prompt:"",group:""},
    {id:2,name:"Swapped",kind:"command",cmd:"echo mine",folder:"",prompt:"",group:""},
    {id:3,name:"Risky",kind:"claude",cmd:"--dangerously-skip-permissions",ackSkipPermissionsSeal:"x",folder:"",prompt:"go",group:""},
    {id:4,name:"Silent",kind:"claude",cmd:"",folder:"",prompt:"",group:""},
    {id:5,name:"Free",kind:"command",cmd:"codex --yolo",folder:"",prompt:"",group:""}]),openSettings("launch"),true)`);
  ok("each launcher has the choice", await until(`document.querySelectorAll('#set [data-part=kind]').length===5`));

  await step("set by hand", async () => {
    for (const id of [3, 4]) {
      await set(id, "kind", "daily");
      ok(
        id === 3 ? "one that skips permissions cannot" : "one without a message cannot",
        await until(`${card(id)}.querySelector('.lsched .lerr').textContent&&${part(id, "kind")}.value==="off"`),
        await ev(`${card(id)}.querySelector('.lsched').innerText`),
      );
    }
    await set(5, "kind", "daily");
    ok(
      "a command without questions cannot, and its row says why",
      await until(
        `/your click each time/.test(${card(5)}.querySelector('.lnext').textContent)&&${part(5, "kind")}.value==="off"`,
      ),
      await row(5),
    );
    await set(5, "kind", "off");
    await set(1, "kind", "days");
    ok(
      "chosen days are saved",
      await until(`/^Next: /.test(${card(1)}.querySelector('.lnext').textContent)`),
      await row(1),
    );
    ok("and stay buttons", await ev(`${part(1, "day1")}.getAttribute("aria-pressed")==="true"`));
    // the minute after the next one, so that there is time for the rest
    const at = await ev(
      `(()=>{const d=new Date(Date.now()+(new Date().getSeconds()>40?120000:60000));return String(d.getHours()).padStart(2,"0")+":"+String(d.getMinutes()).padStart(2,"0")})()`,
    );
    for (const id of [1, 2]) {
      await set(id, "kind", "daily");
      await until(`!!${part(id, "at")}`);
      await set(id, "at", at);
      ok(
        "the row says when",
        await until(`${card(id)}.querySelector('.lnext').textContent==="Next: today ${at}"`),
        await row(id),
      );
    }
    // what an agent with a hand in the settings file could do
    await ev(`(()=>{const l=store.get("launchers",[]);l[1].cmd="echo other";store.set("launchers",l);return true})()`);
  });

  await step("the time comes", async () => {
    ok("it starts by itself", await until(ran("Nightly") + "===1", TURN_MS), await row(1));
    const id = await ev(`tabs.find(t=>t.name==="Nightly").id`);
    ok("and runs its command", await t.sees(id, "it-42", 15000), await t.screen(id));
    ok("in the background", (await ev("active.id")) === first);
    ok(
      "the row says so",
      await until(`/Last: today .*started/.test(${card(1)}.querySelector('.lnext').textContent)`),
      await row(1),
    );
    ok(
      "one that was changed from outside does not",
      await until(`/changed outside/.test(${card(2)}.querySelector('.lnext').textContent)`),
      await row(2),
    );
    ok("nothing of it ran", (await ev(ran("Swapped"))) === 0);
    await ev(`(route({t:"schedTick"}),route({t:"schedTick"}),true)`);
    await new Promise(r => setTimeout(r, 1500));
    ok("the same time starts nothing again", (await ev(ran("Nightly"))) === 1);
  });

  await step("edits", async () => {
    const type = (id, text) =>
      ev(
        `(()=>{const e=${card(id)}.querySelector('.lf input');e.value=${J(text)};e.dispatchEvent(new Event("input",{bubbles:true}));return true})()`,
      );
    await type(1, "Nightly two");
    await new Promise(r => setTimeout(r, 1500));
    ok("an own edit keeps the time", /^Next: /.test(await row(1)), await row(1));
    await ev(`(closeOverlays(),openSettings("launch"),true)`);
    await until(`!!${card(2)}&&!!${card(2)}.querySelector('[data-part=kind]')`);
    await ev(
      `(()=>{const l=store.get("launchers",[]);l[1].cmd="echo other";store.set("launchers",l);settingsRefresh();return true})()`,
    );
    await until(`!!${card(2)}&&!!${card(2)}.querySelector('[data-part=kind]')`);
    await type(2, "Swapped two");
    ok(
      "an edit does not approve a change from outside",
      await until(`/turned off/.test(${card(2)}.querySelector('.lnext').textContent)`),
      await row(2),
    );
  });

  await step("pause and delete", async () => {
    await ev(`(document.querySelector('#set .lspause button').click(),true)`);
    ok("all are paused", await until(`/^Paused/.test(${card(1)}.querySelector('.lnext').textContent)`), await row(1));
    await ev(
      `(()=>{const e=${card(1)}.querySelector('.lf input');e.value="Last";e.dispatchEvent(new Event("input",{bubbles:true}));return true})()`,
    );
    await set(1, "kind", "off");
    await new Promise(r => setTimeout(r, 1000));
    ok("Off takes the time away", await until(`${card(1)}.querySelector('.lnext').hidden`));
    await set(1, "kind", "daily");
    await until(`!document.querySelector('#set .lspause').hidden`);
    await ev(`(()=>{const b=[...${card(1)}.querySelectorAll('.lh .pill')].pop();b.click();b.click();return true})()`);
    ok("a deleted launcher takes its time with it", await until(`document.querySelector('#set .lspause').hidden`));
  });
}
t.run(main);
