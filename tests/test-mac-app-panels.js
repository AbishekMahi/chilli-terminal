// The real Mac app: command palette, every page of Settings, themes, narrow and wide window, help, the tour, config.json
// changed by hand, the memory panel and saved workspaces.
//   node tests/test-mac-app-panels.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path");
const t = require("./mac-app.js").create("panels", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, key, type, click, sees } = t;
const J = JSON.stringify;

// SHOTS=<folder> keeps pictures of what was looked at
async function shot(name) {
  if (process.env.SHOTS) await t.send(`SHOT ${path.join(process.env.SHOTS, name + ".png")}`);
}
const palette = async words => {
  await key("cmd+shift+p");
  await until("$('#pal').classList.contains('on')&&document.activeElement.id==='pq'");
  await type(words);
};
const palOpen = () => ev("$('#pal').classList.contains('on')");
// what sticks out of the window at the right or left edge
const OUTSIDE = within =>
  `(()=>{const W=innerWidth,o=[];for(const e of document.querySelectorAll(${J(within + " button, " + within + " select, " + within + " input")})){` +
  `if(!e.getClientRects().length||e.closest('.sn,#cards,#tsc,#chips,#vtabs'))continue;const r=e.getBoundingClientRect();` +
  `if(r.right>W+1||r.left<-1)o.push((e.id||e.textContent.trim()).slice(0,30)+' '+Math.round(r.left)+'..'+Math.round(r.right))}return o.slice(0,8)})()`;

async function main() {
  await t.start();
  await t.prompt(await ev("active.id"));

  await step("command palette", async () => {
    await key("cmd+shift+p");
    ok(
      "Cmd+Shift+P opens it",
      await until("$('#pal').classList.contains('on')&&document.querySelectorAll('#pl .pi').length>10"),
    );
    await key("escape");
    ok("Esc closes it", await until("!$('#pal').classList.contains('on')"));
    ok("the terminal has the keyboard again", await until("document.activeElement===active.term.textarea"));
    await palette("split right");
    await key("enter");
    ok(
      "Enter runs the chosen command",
      await until("!!active.view&&!$('#pal').classList.contains('on')"),
      await palOpen(),
    );
    ok(
      "it shows the Mac's shortcuts",
      await (async () => {
        await palette("split down");
        const found = await until("/⌘/.test($('#pl').textContent)");
        await key("escape");
        return found;
      })(),
      await ev("$('#pl').textContent.slice(0,200)"),
    );
    await ev("(Panes.dissolve(active.view),closeTab(tabs[1]),true)");
  });

  await step("settings", async () => {
    await key("cmd+,");
    ok("Cmd+, opens Settings", await until("!!$('#set.on')"));
    // some pages come with scripts that load on first use
    await t.sleep(500);
    const pages = await ev("settingsSections.map(s=>s.slice(0,2))");
    ok(
      "there are pages to look at",
      pages.length >= 10,
      pages.map(p => p[0]),
    );
    ok(
      "rarely used pages are folded",
      await ev("[...document.querySelectorAll('#set .ni2')].filter(b=>b.offsetParent).length<10"),
    );
    await click("$('#set .nadv')");
    ok("More shows them", await until("[...document.querySelectorAll('#set .ni2')].every(b=>b.offsetParent)"));
    for (const [id, title] of pages) {
      await click(`[...document.querySelectorAll('#set .ni2')].find(b=>b.textContent===${J(title)})`);
      const good = await until(
        `$('#set .sh span')?.textContent===${J(title)}&&$('#set .sb')?.textContent.trim().length>20&&!/Loading…/.test($('#set .sb').textContent)`,
        10000,
      );
      ok(`settings page "${id}" draws`, good && !(await ev("(window.__errs||[]).length")), [
        await ev("$('#set .sc')?.textContent.slice(0,200)"),
        await ev("window.__errs"),
        t.errorLog().slice(-300),
      ]);
    }
    await click(`[...document.querySelectorAll('#set .ni2')].find(b=>b.textContent==="Appearance")`);
    const find = async (word, label, title) => {
      await ev(`(()=>{const i=$('#set .sfind');i.value=${J(word)};i.oninput();return true})()`);
      const hit = `[...document.querySelectorAll('#set .sres')].find(b=>b.querySelector('b').textContent===${J(label)})`;
      ok(
        `search "${word}" finds "${label}"`,
        await until("!!" + hit),
        await ev("$('#set .sb').textContent.slice(0,300)"),
      );
      await click(hit);
      const seen = `[...document.querySelectorAll('#set .sr')].some(r=>r.querySelector('b')?.textContent===${J(label)}&&r.offsetParent)`;
      ok(`and opens it on "${title}"`, await until(`$('#set .sh span').textContent===${J(title)}&&${seen}`));
    };
    await find("history", "History kept per session", "Terminal");
    await find("retro", "Retro screen", "Appearance");
    await find("bottom", "Text starts at", "Terminal");
    const down = "(active.term.element.querySelector('.xterm-screen').style.translate||'')";
    const pickStart = v =>
      ev(
        `(()=>{const s=document.querySelector('#set select[aria-label="Text starts at"]');s.value=${J(v)};s.onchange();return true})()`,
      );
    ok("a new terminal starts at the bottom", /px/.test(await ev(down)), await ev(down));
    await pickStart("top");
    ok("top: the text goes up at once", await until(down + "===''"));
    await pickStart("bottom");
    ok("and down again", await until("/px/.test(" + down + ")"));
    await click("$('#set .sh .ib')");
    ok("the close button closes Settings", await until("!$('#set.on')"));
  });

  await step("themes", async () => {
    const names = await ev("themeList()");
    ok("there are dark and light themes", names.length > 5 && names.includes("light"), names);
    let good = 0;
    const wrong = [];
    for (const name of names) {
      await ev(`(run(${J("theme:" + name)}),true)`);
      const fits = await until(
        `(()=>{const x=THEMES[${J(name)}]||CFG.themes[${J(name)}];return !!x&&active.term.options.theme.background===x.background&&document.body.classList.contains('light')===(lum(x.background)>=.5)})()`,
        5000,
      );
      if (fits) good++;
      else wrong.push(name);
    }
    ok("every theme changes the page and the terminal", good === names.length, wrong);
  });

  await step("narrow and wide", async () => {
    for (const [name, theme] of [
      ["dark", "coal"],
      ["light", "light"],
    ]) {
      for (const width of [400, 1440]) {
        const what = `${name} at ${width} px`;
        await ev(`(run("theme:${theme}"),true)`);
        await t.send(`SIZE ${width}x860`);
        ok(`${what}: the page takes the size`, await until(`innerWidth===${width}`), await ev("innerWidth"));
        // a window opened this narrow starts with the side panels hidden
        await ev(`(showSide=${width > 900},showExp=${width > 900},applyLayout(),fitAll(),true)`);
        ok(
          `${what}: the terminal fits`,
          await until(
            `(()=>{const r=termsEl.getBoundingClientRect();return r.width>200&&r.right<=innerWidth+1&&active.term.cols>20&&active.term.cols*7<=innerWidth})()`,
          ),
        );
        ok(
          `${what}: no button of the window is outside it`,
          !(await ev(OUTSIDE("#app"))).length,
          await ev(OUTSIDE("#app")),
        );
        await shot(`${name}-${width}-window`);
        await ev("(openSettings('appearance'),true)");
        await until("!!$('#set.on .sb')");
        ok(`${what}: Settings fits`, !(await ev(OUTSIDE("#set"))).length, await ev(OUTSIDE("#set")));
        await shot(`${name}-${width}-settings`);
        await ev("(closeOverlays(),$('#set').classList.remove('on'),$('#veil').classList.remove('on'),true)");
        await ev("(openPalette(),true)");
        ok(
          `${what}: the palette fits`,
          await until(
            "(()=>{const r=$('#pal').getBoundingClientRect();return r.width>0&&r.left>=0&&r.right<=innerWidth+1})()",
          ),
        );
        await key("escape");
      }
    }
    await t.send("SIZE 1280x800");
    await until("innerWidth===1280");
    await ev(`(run("theme:coal"),showSide=true,showExp=true,applyLayout(),true)`);
  });

  await step("the logo opens Home", async () => {
    for (const width of [1440, 400]) {
      await t.send(`SIZE ${width}x860`);
      await until(`innerWidth===${width}`);
      ok(
        `the logo is there at ${width} px`,
        (await ev("$('#bHome .brand').getBoundingClientRect().width")) >= 18 && !(await ev(OUTSIDE("#title"))).length,
      );
      await click("$('#bHome .brand')");
      ok(`a click on it opens Home (${width})`, await until("startPage.isOpen()"));
      await t.sleep(300);
      await shot(`home-${width}`);
      await click("$('#bHome .brand')");
      ok(`and the next click goes back (${width})`, await until("!startPage.isOpen()"));
    }
    await t.send("SIZE 1280x800");
    await until("innerWidth===1280");
  });

  await step("sizes of the panels", async () => {
    const wide = q => ev(`Math.round($('${q}').getBoundingClientRect().width)`);
    const near = (a, b) => Math.abs(a - b) <= 2;
    // the events a real drag gives the page
    const drag = async (grip, by) => {
      await ev(
        `(()=>{const g=$('${grip}'),r=g.getBoundingClientRect(),x=r.left+3,y=r.top+50,
        m=(n,t,x)=>n.dispatchEvent(new MouseEvent(t,{bubbles:true,cancelable:true,clientX:x,clientY:y,button:0}));
        m(g,'mousedown',x);m(document.body,'mousemove',x+(${by}));m(document.body,'mouseup',x+(${by}));return true})()`,
      );
      await t.sleep(150);
    };
    const files = ["one.txt", "two.md", "three.png"].map(n => path.join(t.work, n));
    fs.writeFileSync(files[0], "one\n".repeat(200));
    fs.writeFileSync(files[1], "# Two\n\n" + "long ".repeat(500));
    fs.writeFileSync(
      files[2],
      Buffer.from(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
        "base64",
      ),
    );
    await t.send("SIZE 1440x860");
    await until("innerWidth===1440");
    await ev("(showSide=true,showExp=true,applyLayout(),true)");
    const a = await ev("active.id");
    await ev(`(openFile(${J(files[0])}),true)`);
    await until("!!$('#view.on')");
    await t.sleep(300);
    const first = await wide("#view");
    await drag("#vgrip", 120);
    const mine = await wide("#view");
    ok("the viewer takes the dragged width", near(mine, first - 120), [first, mine]);
    for (const f of files) {
      await ev(`(openFile(${J(f)}),true)`);
      await t.sleep(250);
      ok("it stays with " + path.basename(f), near(await wide("#view"), mine), await wide("#view"));
    }
    await ev("(openFile(window.ACTP||'activity:view'),true)");
    await t.sleep(500);
    ok("it stays with Activity", near(await wide("#view"), mine), await wide("#view"));
    await drag('#exp .grip[data-w="ew"]', 60);
    const tree = await wide("#exp");
    const b = await t.newShell(t.work);
    await until(`active.id===${b}`);
    await ev(`(openFile(${J(files[0])}),true)`);
    await until("!!$('#view.on')");
    await drag("#vgrip", -90);
    await drag('#exp .grip[data-w="ew"]', -80);
    const other = [await wide("#view"), await wide("#exp")];
    ok("another session gets sizes of its own", !near(other[0], mine) && !near(other[1], tree), [mine, tree, other]);
    await ev(`(activate(byId[${a}]),true)`);
    await t.sleep(400);
    ok("back in the first one: its own sizes", near(await wide("#view"), mine) && near(await wide("#exp"), tree), [
      await wide("#view"),
      mine,
      await wide("#exp"),
      tree,
    ]);
    await ev(`(activate(byId[${b}]),true)`);
    await t.sleep(400);
    ok("and those of the other", near(await wide("#view"), other[0]) && near(await wide("#exp"), other[1]), other);
    await t.send("SIZE 1000x860");
    await until("innerWidth===1000");
    await t.sleep(300);
    ok("a small window leaves room for the terminal", (await ev("termsEl.getBoundingClientRect().width")) >= 100);
    await t.send("SIZE 1440x860");
    await until("innerWidth===1440");
    await t.sleep(300);
    ok("with room again the width is back", near(await wide("#view"), other[0]), [await wide("#view"), other[0]]);
    await ev("(closeView(true),closeTab(active,true),true)").catch(() => {});
    await ev(`(activate(byId[${a}]),closeView(true),true)`);
    await t.send("SIZE 1280x800");
    await until("innerWidth===1280");
  });

  await step("help", async () => {
    await key("cmd+?");
    ok(
      "Cmd+? opens the help",
      await until("!!$('#help')&&$('#help').textContent.length>500"),
      await ev("$('#help')?.textContent.slice(0,200)"),
    );
    ok(
      "with Mac shortcuts and no Windows ones",
      await ev("/⌘/.test($('#help').textContent)&&!/Ctrl\\+Shift\\+P/.test($('#help').textContent)"),
      await ev("($('#help').textContent.match(/.{0,60}Ctrl\\+Shift.{0,30}/)||[''])[0]"),
    );
    await key("escape");
    ok("Esc closes it", await until("!$('#help')||!$('#help').getClientRects().length"));
    await click("$('#bHelp')");
    ok("the ? button opens it too", await until("!!$('#help')&&$('#help').getClientRects().length>0"));
    await key("escape");
    await until("!$('#help')||!$('#help').getClientRects().length");
  });

  await step("tour", async () => {
    await ev("(withHelp().then(P=>P.tour(true)),true)");
    ok("the tour starts", await until("!!$('#htour.on')&&$('#htour').textContent.length>20"));
    const seen = new Set();
    for (let i = 0; i < 20; i++) {
      seen.add(await ev("$('#htour').textContent"));
      const moved = await ev(
        `(()=>{const b=[...$('#htour').querySelectorAll('button')],n=b.find(x=>/^(Skip step|Next|Skip this step)$/.test(x.textContent.trim()));if(!n)return false;n.click();return true})()`,
      );
      if (!moved) break;
      await t.sleep(150);
    }
    ok("its steps can be walked through", seen.size >= 5, [
      seen.size,
      await ev("[...$('#htour').querySelectorAll('button')].map(b=>b.textContent)"),
    ]);
    await ev(
      `([...$('#htour').querySelectorAll('button')].find(b=>/End|Done|Finish|Close/.test(b.textContent))?.click(),true)`,
    );
    ok("and it ends", await until("!$('#htour.on')"), await ev("$('#htour').textContent"));
  });

  await step("config.json changed by hand", async () => {
    const file = path.join(t.roaming, "config.json");
    const cfg = { startPage: false, help: { tourDone: true }, theme: "dracula", font: { family: "Menlo", size: 19 } };
    fs.writeFileSync(file, "// a note of mine\n" + J(cfg).replace(/}$/, ",}"));
    ok(
      "a saved config.json counts at once",
      await until("CFG.font.size===19&&active.term.options.fontSize===19"),
      await ev("CFG.font"),
    );
    fs.writeFileSync(file, "{ this is not json");
    ok(
      "a broken one is said",
      await until("/config\\.json error/.test($('#toast').textContent)"),
      await ev("$('#toast').textContent"),
    );
    ok("and the settings from before stay", (await ev("CFG.font.size")) === 19);
    fs.writeFileSync(file, J({ startPage: false, help: { tourDone: true } }));
    ok("repaired, it counts again", await until("CFG.font.size===14"), await ev("CFG.font"));
  });

  await step("memory", async () => {
    await click("$('#cMem')");
    ok(
      "the memory panel names the sessions and sizes",
      await until(
        "!!$('#mpop')&&$('#mpop').getClientRects().length>0&&/\\d+(\\.\\d+)? ?(MB|GB)/.test($('#mpop').textContent)",
      ),
      await ev("$('#mpop')?.textContent"),
    );
    ok(
      "the numbers of this Mac are not zero",
      !(await ev("/(^|[^.\\d])0 ?MB total/i.test($('#mpop').textContent)")),
      await ev("$('#mpop').textContent"),
    );
    await shot("memory");
    await key("escape");
    await ev("(closeOverlays(),$('#mpop')?.classList.remove('on'),true)");
  });

  await step("workspaces", async () => {
    await ev("(newTab('shell',{cwd:active.cwd,name:'kept one',hard:true}),true)");
    await until("tabs.length===2");
    await t.sleep(1000);
    const saved = await t.evAsync(
      `PageExtras.workspaces.call("save",{name:"Two shells",data:PageExtras.workspaces.capture()})`,
    );
    ok("a set of sessions is saved", saved.ok, saved);
    const locked = await t.evAsync(
      `PageExtras.workspaces.call("save",{name:"Locked",pass:"correct horse battery",data:PageExtras.workspaces.capture()})`,
    );
    ok("and one with a passphrase", locked.ok, locked);
    const list = await t.evAsync(`PageExtras.workspaces.call("list")`);
    ok("both are listed", list.ok && list.items.length === 2, list);
    const wrong = await t.evAsync(`PageExtras.workspaces.call("open",{id:${J(locked.id)},pass:"wrong wrong wrong"})`);
    ok("a wrong passphrase opens nothing", !wrong.ok && wrong.code === "wrong_pass", wrong);
    const open = await t.evAsync(`PageExtras.workspaces.call("open",{id:${J(saved.id)}})`);
    ok(
      "the saved set comes back",
      open.ok && open.data.tabs.length === 2 && open.data.tabs.some(x => x.name === "kept one"),
      open,
    );
    const dir = path.join(t.roaming, "workspaces"),
      files = fs.existsSync(dir) ? fs.readdirSync(dir) : [];
    const clear = files.filter(f => fs.readFileSync(path.join(dir, f), "latin1").includes("kept one"));
    ok("the saved files do not hold the sessions in clear text", files.length === 2 && !clear.length, [files, clear]);
  });
}

t.run(main);
