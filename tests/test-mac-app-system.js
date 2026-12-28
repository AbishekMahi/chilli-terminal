// The real Mac app: "This computer" in the memory panel, processor use per session, the early warning, chilli-cli system
// with its switch, and the card of chilli-cli info.
//   node tests/test-mac-app-system.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
// SHOTS=<folder> keeps pictures of what was looked at.
"use strict";
const path = require("path"),
  os = require("os");
const t = require("./mac-app.js").create("system", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, click, button, put, cli } = t;

const json = async args => {
  const r = await cli([...args, "--json"]);
  try {
    return { ...r, ...JSON.parse(r.out) };
  } catch {
    return r;
  }
};
const shot = async name => {
  if (process.env.SHOTS) await t.send(`SHOT ${path.join(process.env.SHOTS, name + ".png")}`);
};
const panel = "document.querySelector('#mpop.on')";
const panelText = () => ev(`${panel}?.textContent||''`);
// the value of a row of "This computer"
const value = label =>
  ev(
    `[...document.querySelectorAll('#mpop .mr.sys')].find(r=>r.querySelector('.ml').textContent===${JSON.stringify(label)})?.querySelector('.mv').textContent||''`,
  );
const busyCpu = id =>
  `(()=>{const names=[...document.querySelectorAll('#mpop .mr.ses')];const r=names.find(r=>r.querySelector('.ml').textContent===tabTitle(byId[${id}]));return r?parseInt(r.querySelectorAll('.mv')[1].textContent)||0:0})()`;

t.run(async () => {
  await t.start();
  const busy = await t.newShell();
  const cores = os.cpus().length;

  await step("panel", async () => {
    await put(busy, "yes > /dev/null\r");
    await click("$('#cMem')");
    ok("the panel has a part about this computer", await until(`/This computer/i.test(${panel}?.textContent||'')`));
    const memory = await value("Memory"),
      total = (os.totalmem() / 2 ** 30).toFixed(1);
    ok("memory used of the total the Mac has", memory.endsWith(`of ${total} GB`), [memory, total]);
    ok("processor use in percent", /^\d{1,3}%$/.test(await value("Processor")), await value("Processor"));
    const text = await panelText();
    ok("the chip and the cores are named", text.includes(os.cpus()[0].model) && text.includes(`${cores} cores`));
    ok("memory pressure as macOS states it", /pressure (normal|warning|critical)/.test(text), text.slice(0, 400));
    ok("the startup disk", / of [\d.]+ (GB|TB)$/.test(await value("Startup disk")), await value("Startup disk"));
    ok("what was there before is still there", /Chilli uses/.test(text) && /Clear background history/.test(text));
    // one of all cores is busy
    const share = 100 / cores;
    ok(
      "the busy session shows its share of the whole computer",
      await until(`(n=>n>=${Math.floor(share * 0.5)}&&n<=${Math.ceil(share * 2)})(${busyCpu(busy)})`, 20000),
      [await ev(busyCpu(busy)), share],
    );
    await ev("(window.__asked=0,(f=>{window.onMemDetail=o=>{__asked++;return f(o)}})(window.onMemDetail),true)");
    // a busy computer answers later, never sooner than every 2 seconds
    const since = Date.now();
    const twice = await until("__asked>=2", 15000);
    const open = await ev("__asked");
    ok("measured again and again while open", twice, open);
    ok("and not more often than every 2 seconds", open <= (Date.now() - since) / 2000 + 1, [open, Date.now() - since]);
    await ev(`(${panel}.scrollTop=40,[...${panel}.querySelectorAll('button')][0].focus(),true)`);
    await t.sleep(2500);
    ok(
      "a new reading keeps the scroll position and the keyboard",
      await ev(`${panel}.contains(document.activeElement)&&document.activeElement.tagName==='BUTTON'`),
    );
    await shot("panel-wide-dark");
    await t.key("escape");
    await ev("(__asked=0,true)");
    await t.sleep(4500);
    ok("nothing is measured once it is closed", (await ev("__asked")) === 0, await ev("__asked"));
    await put(busy, "\x03");
  });

  await step("looks", async () => {
    for (const [width, theme, name] of [
      [400, "coal", "narrow-dark"],
      [400, "light", "narrow-light"],
      [1440, "light", "wide-light"],
    ]) {
      await t.send(`SIZE ${width}x860`);
      await until(`innerWidth===${width}`);
      await ev(`(run("theme:${theme}"),showSide=${width > 900},showExp=false,applyLayout(),fitAll(),true)`);
      // the status bar may have no room for the chip when narrow: the same click from the page
      await ev("($('#cMem').click(),true)");
      await until(`/This computer/i.test(${panel}?.textContent||'')`);
      const box = await ev(
        `(()=>{const p=${panel},r=p.getBoundingClientRect();return{l:r.left,r:r.right,w:innerWidth,over:p.scrollWidth-p.clientWidth}})()`,
      );
      ok(`${name}: the panel fits`, box.l >= 0 && box.r <= box.w && box.over <= 0, box);
      await shot("panel-" + name);
      await ev("($('#mpop').classList.remove('on'),true)");
    }
    await t.send("SIZE 1280x800");
    await until("innerWidth===1280");
    await ev(`(run("theme:coal"),showSide=true,applyLayout(),fitAll(),true)`);
  });

  await step("warning", async () => {
    await ev(`(onLowMem({id:${busy},b:3*1073741824}),true)`);
    const text = await ev("$('#lowmem')?.textContent||''");
    ok(
      "the notice names the session and its size",
      /nearly out of memory/.test(text) && text.includes("3.00 GB"),
      text,
    );
    ok("it does not take the keyboard", await ev("!$('#lowmem').contains(document.activeElement)"));
    await shot("notice");
    await click(button("#lowmem", "Show memory"));
    ok("its button opens the panel", await until(`!!${panel}&&!$('#lowmem')`));
    await t.key("escape");
    await ev("(store.set('memWarn',false),onLowMem({id:0,b:0}),true)");
    ok("switched off, there is no notice", await ev("!$('#lowmem')"));
    await ev("(store.set('memWarn',true),openSettings('notify'),true)");
    ok(
      "Settings > Notifications has the switch",
      await until("$('#set')?.textContent.includes('Warn when memory is nearly full')"),
    );
    await ev("(closeOverlays(),true)");
  });

  await step("chilli-cli system", async () => {
    await ev("(activate(byId[tabs[0].id]),true)");
    const r = await json(["system"]);
    const d = r.data || {};
    ok("the numbers as JSON", r.ok === true && d.cores === cores && d.memory_total_bytes === os.totalmem(), r);
    ok("memory used, disks and processor", d.memory_used_bytes > 0 && d.cpu_percent >= 0 && d.disks?.length > 0, d);
    const one = d.sessions?.find(s => s.id === busy);
    ok("a session by its number with memory and processor", one?.memory_bytes > 0 && one.processes >= 1, d.sessions);
    const all = JSON.stringify(d);
    const host = os.hostname().split(".")[0];
    ok(
      "no user, computer, folder or title",
      ![os.userInfo().username, host, "work folder", t.root].some(w => all.includes(w)) &&
        !/cwd|title|name":"(?!Startup disk|Disk \d)/.test(all),
      all,
    );
    const text = await cli(["system"]);
    ok("and as text", text.code === 0 && /Memory +[\d.]+ GB of/.test(text.out) && /Sessions/.test(text.out), text.out);

    await ev("($('#menu').classList.remove('on'),true)");
    await click("$('#cUiA')");
    await until("$('#menu').classList.contains('on')");
    ok(
      "Agent access shows the switch, on from the start",
      await ev("$('#menu').textContent.includes('See system usage: on')"),
      await ev("$('#menu').textContent"),
    );
    await click("[...document.querySelectorAll('#menu > div')].find(d=>d.textContent.startsWith('See system usage'))");
    await until("!uiAgentState().system");
    const off = await cli(["system"]);
    ok("switched off, it is refused", off.code === 3 && off.out.includes("Let an agent see system usage"), off);
    await ev("(J({t:'uiAgentSetCap',cap:'system',on:true,nonce:'made up'}),true)");
    await t.sleep(500);
    ok("and cannot be switched on without the question", (await cli(["system"])).code === 3);
    await click("$('#cUiA')");
    await click("[...document.querySelectorAll('#menu > div')].find(d=>d.textContent.startsWith('See system usage'))");
    await until("!!$('#cfm')");
    await click(button("#cfm", "Allow"));
    ok("allowed again by the user", await until("uiAgentState().system"));
    ok("and answered again", (await cli(["system"])).code === 0);
  });

  await step("chilli-cli info", async () => {
    await ev('(run("theme:dracula"),true)');
    const r = await cli(["info"], { COLUMNS: "80" });
    const lines = r.out.split("\n");
    ok("the card is printed", r.code === 0 && /System +macOS \d+/.test(r.out) && /Memory/.test(r.out), r.out);
    ok("no colour into a pipe", !r.out.includes("\x1b"));
    ok(
      "it fits 80 columns",
      lines.every(l => [...l].length <= 80),
      Math.max(...lines.map(l => [...l].length)),
    );
    ok("no user name unless asked", !r.out.includes(os.userInfo().username), r.out);
    ok("the theme that is on screen", /Theme +dracula/.test(r.out), r.out);
    const named = await cli(["info", "--name"], { COLUMNS: "80" });
    ok("--name adds it", named.out.includes(os.userInfo().username + "@"), named.out);
    const narrow = await cli(["info"], { COLUMNS: "40" });
    ok(
      "40 columns",
      narrow.out.split("\n").every(l => [...l].length <= 40),
      narrow.out,
    );
    if (process.env.SHOTS) console.log(r.out);
    // in a terminal it has colour
    await ev(`(activate(byId[${busy}]),true)`);
    await put(busy, "clear; chilli-cli info\r");
    ok("in a session", await t.sees(busy, /Uptime/));
    await t.sleep(500);
    await shot("info-card");
  });
});
