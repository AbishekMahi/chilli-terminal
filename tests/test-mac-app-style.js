// The real Mac app: the Style page. Ready-made looks, Undo and Back to normal, keyboard, a theme of your own, an imported
// theme, the look of a folder, day and night, what chilli-cli can do, and pictures of the page narrow and wide.
//   node tests/test-mac-app-style.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path");
const t = require("./mac-app.js").create("style", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, key, click, type } = t;
const J = JSON.stringify;

// SHOTS=<folder> keeps pictures of what was looked at
async function shot(name) {
  if (!process.env.SHOTS) return;
  await t.sleep(400);
  await t.send(`SHOT ${path.join(process.env.SHOTS, name + ".png")}`);
}
const card = k => `$('#set [data-k=${J(k)}]')`;
const term = expr => ev(`(()=>{const o=active.term.options;return ${expr}})()`);
const open = () =>
  ev("(openSettings('appearance'),true)").then(async () => {
    const there = await until("!!$('#set .stylepage .slook')");
    await ev("($('#set .smore').open=true)"); // the rarely used looks are folded
    return there;
  });
const shut = () => ev("(closeOverlays(),true)");
const top = () => ev("($('#set .sb').scrollTop=0,true)");
const show = k => ev(`(${card(k)}.scrollIntoView({block:'center'}),true)`);

// middle time of a frame in ms: while a lot is printed, and for one typed letter
const measure = id =>
  t.evAsync(
    `(async()=>{const term=byId[${id}].term,frame=()=>new Promise(r=>requestAnimationFrame(()=>r()));const line='\\x1b[32mbuild\\x1b[0m step '.repeat(6)+'\\r\\n';const scroll=[],typing=[];for(let i=0;i<60;i++){const a=performance.now();await new Promise(r=>term.write(line.repeat(20),r));await frame();scroll.push(performance.now()-a)}for(let i=0;i<60;i++){const a=performance.now();await new Promise(r=>term.write('x',r));await frame();typing.push(performance.now()-a)}const mid=v=>Math.round(v.sort((a,b)=>a-b)[30]*10)/10;return [mid(scroll),mid(typing)]})()`,
    60000,
  );

async function main() {
  await t.start();
  await t.prompt(await ev("active.id"));
  await t.put(
    await ev("active.id"),
    "printf '\\033[34msrc\\033[0m  \\033[32mbuild.sh\\033[0m\\n\\033[31m- old line\\033[0m\\n\\033[32m+ new line\\033[0m\\n'\r",
  );
  const before = await term("[o.theme.background,o.fontSize,o.cursorStyle].join()");

  await step("nobody's look changes by itself", async () => {
    ok("no preference is stored at the start", (await ev("JSON.stringify(store.get('prefs',{}))")) === "{}");
    ok("the style page is not loaded before it is opened", await ev("!window.StylePage&&!window.StyleData"));
    ok("day and night is off", await ev("StyleBoot.followed()===null"));
  });

  await step("ready-made looks", async () => {
    ok("the page opens", await open());
    ok("nothing to undo yet", await ev(`${card("undo")}.disabled`));
    await shot("page-1440");
    for (const id of await ev("StyleData.LOOKS.map(l=>l.id)")) {
      await open();
      await top();
      await click(card("look-" + id));
      const good = await until(
        `(()=>{const l=StyleData.LOOKS.find(x=>x.id===${J(id)}),o=active.term.options;if(["fade","retro"].some(k=>document.body.classList.contains("fx-"+k)!==l.effects[k]))return false;return o.theme.background===THEMES[l.theme].background&&o.fontSize===l.font.size&&o.cursorStyle===l.cursor.style&&${card("look-" + id)}.classList.contains('on')})()`,
      );
      ok(`look "${id}" is in use after one click`, good, await term("[o.theme.background,o.fontSize,o.cursorStyle]"));
      ok(`look "${id}": the sample has its colours`, await ev(`!$('#set .swarn p')`));
      await top();
      await shot(`look-${id}-page`);
      await shut();
      await ev("(fitAll(),true)");
      await shot(`look-${id}-window`);
    }
  });

  await step("Undo, Surprise me and Back to normal", async () => {
    await open();
    await click(card("undo"));
    ok(
      "Undo goes back one look",
      await until("themeId(CFG.theme)===StyleData.LOOKS.at(-2).theme"),
      await ev("CFG.theme"),
    );
    await click(card("undo"));
    ok("and one more", await until("themeId(CFG.theme)===StyleData.LOOKS.at(-3).theme"), await ev("CFG.theme"));
    await click(card("surprise"));
    ok("Surprise me mixes a new look", await until("CFG.theme==='Surprise mix'&&!$('#set .swarn p')"));
    await top();
    await shot("surprise-page");
    await click(card("normal"));
    ok(
      "Back to normal is the look of before",
      await until(
        `[active.term.options.theme.background,active.term.options.fontSize,active.term.options.cursorStyle].join()===${J(before)}`,
      ),
      await term("[o.theme.background,o.fontSize,o.cursorStyle].join()"),
    );
    await click(card("undo"));
    ok("which Undo takes back too", await until("CFG.theme==='Surprise mix'"));
    await click(card("normal"));
  });

  await step("moods and backgrounds", async () => {
    await shut();
    const file = path.join(t.roaming, "a picture.png"),
      own = path.join(t.roaming, "background-before.img");
    // only a program inside a session may do this, so it is typed there
    const sid = await ev("active.id");
    let turn = 0;
    const inside = async f => {
      const out = path.join(t.roaming, "answer" + ++turn);
      await t.put(sid, `chilli-cli ui background '${f}' > '${out}' 2>&1; echo "CODE-$?" >> '${out}'\r`);
      await t.waitFor(async () => fs.existsSync(out) && fs.readFileSync(out, "utf8").includes("CODE-"));
      const text = fs.existsSync(out) ? fs.readFileSync(out, "utf8") : "";
      return { code: text.includes("CODE-0") ? 0 : 1, out: text };
    };
    let r = await inside(path.join(t.roaming, "none.png"));
    ok("a file that is not there is refused", /no such file/.test(r.out), J(r));
    fs.writeFileSync(file, "not a picture, but long enough to be looked at by Chilli");
    r = await inside(file);
    ok("a file that is no picture is refused", /PNG, JPEG or WebP/.test(r.out), J(r));
    r = await t.cli(["ui", "background", file]);
    ok("a program outside of a session is refused", /only a program inside/.test(r.out), J(r));
    const png = c =>
      ev(
        `(()=>{const c=document.createElement('canvas');c.width=800;c.height=500;const g=c.getContext('2d');g.fillStyle='${c}';g.fillRect(0,0,800,500);return c.toDataURL('image/png').split(',')[1]})()`,
      );
    const mine = Buffer.from(await png("#335577"), "base64");
    fs.writeFileSync(path.join(t.roaming, "background.img"), mine);
    for (const c of ["#aa3377", "#33aa77"]) {
      fs.writeFileSync(file, Buffer.from(await png(c), "base64"));
      r = await inside(file);
      ok("an agent can set a picture", r.code === 0, J(r));
    }
    ok("it is shown", await until("!!$('#wall')&&Wallpaper.shown()>0", 20000));
    ok("the user's own picture is kept through two of them", fs.existsSync(own) && fs.readFileSync(own).equals(mine));
    r = await t.cli(["ui", "action", "pictureBack"]);
    ok(
      "and comes back",
      r.code === 0 &&
        (await t.waitFor(async () => fs.readFileSync(path.join(t.roaming, "background.img")).equals(mine))),
      J(r),
    );
    r = await t.cli(["ui", "set", "mood", "rain"]);
    ok(
      "an agent can set a mood",
      r.code === 0 && (await until("CFG.scene==='rain'&&Wallpaper.chosen()==='rain'")),
      J(r),
    );
    r = await t.cli(["ui", "action", "styleUndo"]);
    ok("Undo takes the mood back", r.code === 0 && (await until("Wallpaper.chosen()==='own'")), J(r));
    r = await t.cli(["ui", "set", "background", "none"]);
    ok("no background", r.code === 0 && (await until("!$('#wall')")), J(r));
    for (const id of await ev("StyleData.MOODS.map(m=>m.id)")) {
      await open();
      await top();
      await click(card("mood-" + id));
      ok(
        "mood " + id,
        await until(
          `(()=>{const m=StyleData.MOODS.find(x=>x.id===${J(id)});return active.term.options.theme.background===THEMES[m.theme].background&&Wallpaper.chosen()===m.scene&&Wallpaper.shown()>0.02&&${card("mood-" + id)}.classList.contains('on')})()`,
        ),
        await ev("[CFG.theme,CFG.scene,Wallpaper.shown()]"),
      );
      if (["space", "morning"].includes(id)) await shot("mood-page-" + id);
      await shut();
      await shot("mood-" + id);
    }
    console.log("speed mood: [scroll, typing] ms per frame " + J(await measure(await ev("active.id"))));
    await open();
    await top();
    await click(card("normal"));
    ok(
      "Back to normal: no background, and the user's picture is still there",
      (await until("!$('#wall')&&!CFG.scene")) && fs.existsSync(path.join(t.roaming, "background.img")),
    );
    await ev("(StyleBoot.undo(),prefsStore.set({}),store.set('wall',null),true)");
    fs.rmSync(path.join(t.roaming, "background.img"));
    await shut();
  });

  await step("keyboard", async () => {
    await open();
    await ev(`(${card("look-neon")}.focus(),true)`);
    await key("enter");
    ok("Enter chooses a look", await until("CFG.theme==='neon'"));
    ok(
      "and the keyboard stays on it",
      await until(`document.activeElement===${card("look-neon")}`),
      await ev("document.activeElement.outerHTML.slice(0,200)"),
    );
    await key("tab");
    ok(
      "Tab goes on to the next choice",
      await until(`document.activeElement===${card("look-paper")}`),
      await ev("document.activeElement.outerHTML.slice(0,200)"),
    );
    await key(" ");
    ok("Space chooses it", await until("CFG.theme==='paper'"));
    await key("escape");
    ok("Esc closes Settings", await until("!$('#set.on')"));
    ok("the terminal has the keyboard again", await until("document.activeElement===active.term.textarea"));
    await ev("(StyleBoot.reset(),true)");
  });

  await step("a theme of your own", async () => {
    await open();
    await show("make");
    await click(card("make"));
    ok("the maker opens with a name", await until("!!$('#set [data-k=\"draft-name\"]')?.value"));
    const set = (k, v) => ev(`((i=>{i.value=${J(v)};i.dispatchEvent(new Event('input'));return true})(${card(k)}))`);
    await set("hex-foreground", "#222222");
    ok(
      "hard to read is said in plain words",
      await until("/hard to read/.test($('#set .swarn').textContent)"),
      await ev("$('#set .swarn').textContent"),
    );
    await top();
    await shot("maker-warning");
    await set("hex-foreground", "#f0e8ff");
    await set("hex-background", "#10131a");
    ok(
      "the sample follows, the terminal not before saving",
      await until(
        "getComputedStyle($('#set .ssample')).backgroundColor==='rgb(16, 19, 26)'&&active.term.options.theme.background!=='#10131a'",
      ),
    );
    await set("draft-name", "Night desk");
    await show("draft-save");
    await click(card("draft-save"));
    ok(
      "saved and in use",
      await until("CFG.theme==='Night desk'&&active.term.options.theme.background==='#10131a'"),
      await ev("CFG.theme"),
    );
    await show("delete-Night desk");
    await click(card("delete-Night desk"));
    ok("deleted", await until("!CFG.themes['Night desk']"));
    await top();
    await click(card("undo"));
    ok("and Undo brings it back", await until("CFG.theme==='Night desk'&&!!CFG.themes['Night desk']"));
  });

  await step("theme files", async () => {
    await open();
    const file = "background = #101820\nforeground = #e0e8f0\npalette = 1=#ff6060\ncommand = touch /tmp/never\n";
    await ev(`(route({t:'styleFile',name:'<b>Harbour</b>',text:${J(file)}}),true)`);
    ok(
      "an imported theme is in use",
      await until("active.term.options.theme.background==='#101820'&&active.term.options.theme.red==='#ff6060'"),
    );
    ok(
      "its name is shown as text",
      await until(
        "[...document.querySelectorAll('#set .tcard .tn')].some(n=>n.textContent==='<b>Harbour</b>')&&!$('#set .tn b')",
      ),
    );
    await ev("(route({t:'styleFile',name:'x',text:'not a theme'}),true)");
    ok("a wrong file is refused with a sentence", await until("/No theme was found/.test($('#toast').textContent)"));
    await show("export");
    await click(card("export")); // the hidden window answers the save dialog with Cancel
    await ev("(StyleBoot.reset(),true)");
  });

  await step("a look for a folder", async () => {
    await open();
    await show("rule-add");
    await click(card("rule-add"));
    ok(
      "the session in that folder shows it",
      await until("active.el.classList.contains('looked')&&active.term.options.theme.cursor==='#ff6b5e'"),
      await ev("[active.cwd,JSON.stringify(CFG.folderLooks)]"),
    );
    ok("with a label, not only a colour", await until("/look:/.test($('#cLook')?.textContent)"));
    await show("rule-add");
    await shot("folder-look-page");
    await shut();
    await shot("folder-look-window");
    const other = await t.newShell(t.home);
    ok(
      "a session elsewhere keeps the usual look",
      await ev(`!byId[${other}].el.classList.contains('looked')&&byId[${other}].term.options.theme.cursor!=='#ff6b5e'`),
    );
    await ev(`(closeTab(byId[${other}]),true)`);
    await open();
    await show("rule-remove-0");
    await click(card("rule-remove-0"));
    ok("removed", await until("!active.el.classList.contains('looked')&&!$('#cLook')"));
    await ev(
      `(store.set('launchers',[{id:77,name:'Live server',kind:'shell',folder:''}]),setPrefExt('folderLooks',[{launcher:77,theme:'amber'}]),runLauncher(store.get('launchers')[0]),true)`,
    );
    ok(
      "a launcher's sessions have its theme",
      await until(
        "active.el.classList.contains('looked')&&active.term.options.theme.background===THEMES.amber.background",
      ),
    );
    await ev("(closeTab(active),StyleBoot.reset(),setPrefExt('folderLooks',null),true)");
  });

  await step("effects", async () => {
    ok("every effect is off", await ev("!/fx-/.test(document.body.className)"));
    const second = await ev("active.id");
    await ev("(openPalette(),true)");
    await type("split right");
    await key("enter");
    ok("there is a split", await until("termsEl.classList.contains('split')"));
    await open();
    for (const k of ["panes", "fade", "retro"]) {
      await show("effect-" + k);
      await click(card("effect-" + k));
      ok(`effect "${k}" is on after one click`, await until(`document.body.classList.contains('fx-${k}')`));
      await shut();
      await t.sleep(600);
      await shot(`effect-${k}`);
      if (k === "panes")
        ok(
          "the other pane is dimmed, the current one is not",
          await until(
            `(()=>{const o=x=>+getComputedStyle(x.el).opacity;return o(active)===1&&o(byId[${second}])<0.7})()`,
          ),
          await ev("[...document.querySelectorAll('.term.pane')].map(e=>e.className+' '+getComputedStyle(e).opacity)"),
        );
      await ev(`(setPrefExt('effects.${k}',false),true)`);
      await open();
    }
    await ev("(StyleBoot.reset(),true)");
    await shut();
    await ev("(Panes.dissolve(active.view),closeTab(tabs[tabs.length-1]),true)");
  });

  // how long it takes to draw a busy session and to show a typed letter, without and with each effect
  await step("speed", async () => {
    const id = await ev("active.id");
    for (const k of ["", "fade", "retro"]) {
      if (k) await ev(`(setPrefExt('effects.${k}',true),true)`);
      await t.sleep(500);
      console.log("speed " + (k || "no effect") + ": [scroll, typing] ms per frame " + J(await measure(id)));
      if (k) await ev(`(setPrefExt('effects.${k}',false),true)`);
    }
    await ev("(StyleBoot.reset(),true)");
  });

  await step("background picture", async () => {
    ok("there is none at the start", await ev("!$('#wall')"));
    await open();
    await show("wall-pick");
    await click(card("wall-pick")); // the hidden window answers the file dialog with Cancel
    const copy = path.join(t.roaming, "background.img");
    // what the dialog would have left behind: a colourful picture as Chilli's copy
    const png = await ev(
      "(()=>{const c=document.createElement('canvas');c.width=1600;c.height=1000;const g=c.getContext('2d'),f=g.createLinearGradient(0,0,1600,1000);['#1b2a6b','#a3247a','#ff8a3d','#ffe29a'].forEach((x,i)=>f.addColorStop(i/3,x));g.fillStyle=f;g.fillRect(0,0,1600,1000);g.fillStyle='#ffffff';for(let i=0;i<60;i++){g.beginPath();g.arc((i*397)%1600,(i*211)%700,2+i%3,0,7);g.fill()}return c.toDataURL('image/png').split(',')[1]})()",
    );
    fs.writeFileSync(copy, Buffer.from(png, "base64"));
    await ev("(store.set('wall',{on:true,strength:0.6,blur:0}),J({t:'wallLoad'}),true)");
    ok("the picture is shown", await until("!!$('#wall')&&Wallpaper.shown()>0", 20000));
    ok(
      "faded until text is readable",
      await ev("Wallpaper.shown()<0.6&&/Faded to/.test($('#set .sb').textContent)"),
      await ev("[Wallpaper.shown(),Wallpaper.settings()]"),
    );
    await show("wall-blur");
    await shot("picture-page");
    await shut();
    await shot("picture-window");
    console.log("speed picture: [scroll, typing] ms per frame " + J(await measure(await ev("active.id"))));
    await ev("(Wallpaper.set({blur:12}),true)");
    console.log("speed blurred picture: [scroll, typing] ms per frame " + J(await measure(await ev("active.id"))));
    await shot("picture-blur-window");
    ok("Undo leaves the user's picture alone", await ev("!StyleModel.LOOK_KEYS.includes('wall')"));
    await open();
    await show("wall-remove");
    await click(card("wall-remove"));
    ok("removed from the window", await until("!$('#wall')"));
    ok("and Chilli's copy is deleted", await t.waitFor(async () => !fs.existsSync(copy)));
    await shut();
  });

  await step("day and night", async () => {
    await open();
    await show("follow");
    await click(card("follow"));
    ok(
      "the theme follows the system",
      await until(
        "StyleBoot.followed()===(matchMedia('(prefers-color-scheme: dark)').matches?CFG.daynight.dark:CFG.daynight.light)&&active.term.options.theme.background===THEMES[StyleBoot.followed()].background",
      ),
      await ev(
        "[StyleBoot.followed(),matchMedia('(prefers-color-scheme: dark)').matches,JSON.stringify(CFG.daynight)]",
      ),
    );
    await show("follow");
    await shot("daynight-page");
    await show("theme-coal");
    await click(card("theme-coal"));
    ok("a theme chosen by hand stays", await until("StyleBoot.followed()===null&&CFG.theme==='coal'"));
    await ev("(StyleBoot.reset(),true)");
    await shut();
  });

  await step("chilli-cli", async () => {
    let r = await t.cli(["ui", "set", "look", "paper"]);
    ok("an agent can choose a look", r.code === 0 && (await until("CFG.theme==='paper'")), r.out);
    r = await t.cli(["ui", "set", "theme.colour", "foreground=#f7f2e7"]);
    ok("it cannot make the text invisible", r.code !== 0 && /hard to read/.test(r.out), r.out);
    r = await t.cli(["ui", "set", "theme.colour", "red=#f7f2e7"]);
    ok("nor one of the other colours", r.code !== 0 && /hard to see/.test(r.out), r.out);
    // the owner gives the folder a red look; the agent reads it and cannot change or remove it, also not with Undo
    await ev(`(setPrefExt('folderLooks',[{folder:${J(t.work)},accent:'#ff6b5e'}]),true)`);
    for (const value of ["off " + t.work, "#00ff00 " + t.work]) {
      r = await t.cli(["ui", "set", "look.folder", value]);
      ok(`an agent cannot set "${value.split(" ")[0]}" on a folder`, r.code !== 0 && /owner/.test(r.out), r.out);
    }
    r = await t.cli(["ui", "action", "styleUndo"]);
    ok("an agent's Undo does not take the owner's folder look away", r.code !== 0 && /owner/.test(r.out), r.out);
    r = await t.cli(["ui", "set", "look", "clean"]);
    ok("the general look is still the agent's to set", r.code === 0 && (await until("CFG.theme==='clean'")), r.out);
    r = await t.cli(["ui", "action", "styleUndo"]);
    ok("and to take back", r.code === 0 && (await until("CFG.theme==='paper'")), r.out);
    ok("the red look is still there", await ev("active.term.options.theme.cursor==='#ff6b5e'"));
    r = await t.cli(["ui", "settings"]);
    ok("and the agent can read it", r.out.includes("#ff6b5e"), r.out.slice(0, 600));
    await ev("(setPrefExt('folderLooks',null),true)");
    r = await t.cli(["ui", "settings"]);
    ok(
      "the settings list has the new choices",
      ["daynight.on", "theme.save", "look.folder", "font.weight"].every(k => r.out.includes(k)),
      r.out.slice(0, 400),
    );
    await ev("(StyleBoot.reset(),true)");
  });

  await step("narrow and wide", async () => {
    for (const [name, theme] of [
      ["dark", "coal"],
      ["light", "paper"],
    ]) {
      for (const width of [400, 1440]) {
        await ev(`(setPrefExt('theme',${J(theme)}),true)`);
        await t.send(`SIZE ${width}x900`);
        await until(`innerWidth===${width}`);
        await open();
        const outside = await ev(
          "(()=>{const o=[];for(const e of document.querySelectorAll('#set .sb *')){const r=e.getBoundingClientRect();if(r.width&&(r.right>innerWidth+1||r.left<-1)&&!e.closest('.ssl'))o.push(e.className+' '+e.textContent.slice(0,20))}const b=$('#set .sb');if(b.scrollWidth>b.clientWidth+1)o.push('scrolls sideways '+b.scrollWidth+'/'+b.clientWidth);return o.slice(0,6)})()",
        );
        ok(`${name} at ${width} px: nothing is cut off`, !outside.length, outside);
        for (const [part, at] of [
          ["top", 0],
          ["middle", 0.4],
          ["end", 1],
        ]) {
          await ev(`($('#set .sb').scrollTop=($('#set .sb').scrollHeight-$('#set .sb').clientHeight)*${at},true)`);
          await shot(`${name}-${width}-${part}`);
        }
        await shut();
      }
    }
    await ev("(StyleBoot.reset(),true)");
  });
}
t.run(main);
