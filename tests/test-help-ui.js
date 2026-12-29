// The help panel, the tour and the key editor. Run by scripts/test-help.ps1.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const arg = (k, d) => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : d;
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
const phase = arg("phase", "main"),
  { port } = require("./test-profile.js")("help");
if (!process.env.CHILLI_GUARD_EXE) {
  console.error(
    "refusing: run through scripts/test-help.ps1 (CHILLI_GUARD_EXE must name this worktree's out\\Chilli.exe)",
  );
  process.exit(2);
}
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log(
    (c ? "PASS " : "FAIL ") +
      n +
      (x !== undefined ? "  (" + (typeof x === "string" ? x : JSON.stringify(x)) + ")" : ""),
  );
};
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  // second guard: the page must be a test profile's (its Claude command is the fake one written by test-help.ps1)
  if (!(await ev("String(CFG.claude&&CFG.claude.command).includes('fake-claude.js')"))) {
    console.error("refusing: this window is not the help test profile");
    c.close();
    process.exit(2);
  }
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
  const shot = async n => {
    const d = arg("shots");
    if (d) {
      fs.mkdirSync(d, { recursive: true });
      await c.shot(path.join(d, n + ".png"));
    }
  };
  const width = async w => {
    if (w)
      await c.send("Emulation.setDeviceMetricsOverride", {
        width: w,
        height: 860,
        deviceScaleFactor: 1,
        mobile: false,
      });
    else await c.send("Emulation.clearDeviceMetricsOverride");
    await sleep(400);
    await ev("fitAll();true");
    await sleep(400);
  };
  const key = async (k, code, vk, mods = 0) => {
    for (const type of ["rawKeyDown", "keyUp"])
      await c.send("Input.dispatchKeyEvent", {
        type,
        key: k,
        code,
        windowsVirtualKeyCode: vk,
        nativeVirtualKeyCode: vk,
        modifiers: mods,
      });
    await sleep(250);
  };
  const F1 = () => key("F1", "F1", 112),
    ESC = () => key("Escape", "Escape", 27),
    DOWN = () => key("ArrowDown", "ArrowDown", 40),
    ENTER = () => key("Enter", "Enter", 13);
  const helpOn = () => ev("!!document.querySelector('#help.on')");
  const typeQ = async s => {
    await ev(
      `(()=>{const q=document.querySelector('#help .hq');q.value=${JSON.stringify(s)};q.dispatchEvent(new Event('input'));return true})()`,
    );
    await sleep(200);
  };
  try {
    const nTabs = async () => ev("tabs.length");
    if (phase === "fresh") {
      await sleep(4000);
      ok("first-run tour shows by itself", await ev("!!document.querySelector('#htour.on')"));
      ok("tour has 6 tasks and an end card", (await ev("HelpData.TOUR.length")) === 7);
      ok(
        "tour is non-blocking: no veil, no dialog over the window",
        await ev("!document.querySelector('#veil.on')&&!document.querySelector('#help.on')"),
      );
      ok(
        "tour stored once (page preference help.tourDone)",
        await ev("JSON.parse(localStorage.getItem('term.prefs')||'{}').help.tourDone===true"),
      );
      await shot("1400-tour-first-run");
      await ev("[...document.querySelectorAll('#htour .pill')].find(b=>b.textContent==='Skip step').click();true");
      await sleep(150);
      ok(
        "Skip step moves to task 2",
        await ev("document.querySelector('#htour .htt span').textContent.trim()==='2 / 6'"),
      );
      await width(400);
      await shot("400-tour-card2");
      await width(0);
      await ev("document.querySelector('#htour .htt .ib').click();true");
      await sleep(150);
      ok("the x ends the tour", await ev("!document.querySelector('#htour.on')"));
    }
    if (phase === "main") {
      await sleep(3500);
      ok("reopen: tour not shown again", await ev("!document.querySelector('#htour.on')"));
      ok(
        "lazy: help panel, data and css are not loaded before first use",
        await ev(
          "typeof HelpData==='undefined'&&typeof HelpPanel==='undefined'&&!document.querySelector('script[src=\"help-data.js\"],script[src=\"help.js\"],link[href=\"help.css\"]')",
        ),
      );
      ok(
        "? button in the title bar, then Needs you, then the bell",
        await ev(
          "(()=>{const b=document.querySelector('#bHelp');const n=b&&b.nextElementSibling;return !!n&&n.id==='bNeeds'&&!!n.nextElementSibling&&n.nextElementSibling.id==='bBell'})()",
        ),
      );
      ok(
        "F1 is the help key and no other action uses it",
        await ev("KEYMAP['f1']==='help'&&Object.values(CFG.keys).filter(k=>k==='f1').length===1"),
      );
      const t0 = await nTabs();
      // F1 with the terminal focused
      await ev("active.term.focus();true");
      await F1();
      await sleep(600);
      ok("F1 (terminal focused) opens help", await helpOn());
      ok(
        "help loaded on demand",
        await ev("typeof HelpData==='object'&&!!document.querySelector('link[href=\"help.css\"]')"),
      );
      ok("search box has focus", await ev("document.activeElement===document.querySelector('#help .hq')"));
      ok(
        "all 11 categories + Shortcuts / What's new / About in the nav",
        (await ev("document.querySelectorAll('#help .hni').length")) === 15,
      );
      ok(
        "every entry rendered in All features",
        await ev("document.querySelectorAll('#help .he').length===HelpData.ENTRIES.length"),
        await ev("document.querySelectorAll('#help .he').length"),
      );
      // The only images allowed are the bundled brand marks (help header, About)
      ok(
        "rendered with textContent: no script/iframe/object, and no img except the bundled brand marks",
        await ev(
          "!document.querySelector('#help script,#help iframe,#help object')&&[...document.querySelectorAll('#help img')].every(i=>/^assets\\/logo(-small\\.svg|-256\\.png)$/.test(i.getAttribute('src')))",
        ),
      );
      await shot("1400-help-all-dark-left");
      await ESC();
      ok("Esc closes help", !(await helpOn()));
      await ev("document.querySelector('#bHelp').click();true");
      await sleep(300);
      ok("? button opens help", await helpOn());
      await F1();
      ok("F1 again closes help", !(await helpOn()));
      // palette entry
      ok(
        "palette lists Help: features / shortcuts / what's new / tour",
        await ev(
          "['Help: features','Help: shortcuts',\"Help: what's new\",'Help: tour'].every(l=>items().some(i=>i.label===l))",
        ),
      );
      await ev("items().find(i=>i.label==='Help: features').fn();true");
      await sleep(300);
      ok("palette 'Help: features' opens help", await helpOn());
      // search + highlight + keyboard
      await typeQ("tab strip");
      ok(
        "search 'tab strip': first result is Tab strip position",
        (await ev("document.querySelector('#help .he').id")) === "h-tab-strip",
      );
      ok("search highlights matches with <mark>", await ev("document.querySelectorAll('#help .he mark').length>2"));
      await typeQ("ctrl+shift+a");
      ok("search by shortcut finds Activity", (await ev("document.querySelector('#help .he').id")) === "h-activity");
      await typeQ("git folders");
      ok(
        "search finds git entries",
        await ev("[...document.querySelectorAll('#help .he')].map(e=>e.id).includes('h-changes')"),
      );
      await typeQ("zzqqxx");
      ok("no match shows a helpful note", await ev("!!document.querySelector('#help .hnone')"));
      await typeQ("tab strip");
      await ev("document.querySelector('#help .hq').focus();true");
      await DOWN();
      ok("Down selects the first result", (await ev("document.querySelector('#help .he.sel').id")) === "h-tab-strip");
      await shot("1400-help-search-tab-strip");
      await ENTER();
      await sleep(500);
      ok(
        "Enter runs Try it: Settings > Layout opens",
        await ev("!!document.querySelector('#set.on')&&!document.querySelector('#help.on')"),
      );
      ok(
        "Try it highlights the row that sets the tab strip",
        await ev(
          "(()=>{const r=document.querySelector('#set .sr.hflash');return !!r&&r.querySelector('.stx b').textContent==='Where sessions are listed'})()",
        ),
      );
      await shot("1400-tryit-settings-row");
      await ev("closeOverlays();true");
      await sleep(200);
      // deep link + palette Try it (never runs the command itself)
      await ev("run('help:splits');true");
      await sleep(400);
      ok(
        "deep link help:splits opens and selects the Split panes entry",
        (await ev("document.querySelector('#help .he.sel')&&document.querySelector('#help .he.sel').id")) ===
          "h-splits",
      );
      await ev("document.querySelector('#h-splits .htry').click();true");
      await sleep(400);
      ok(
        "Try it (palette kind) opens the palette with the text typed, nothing run",
        await ev("document.querySelector('#pal.on')&&document.querySelector('#pq').value==='Split right'"),
      );
      ok("no session was started by Try it", (await nTabs()) === t0);
      await ev("closeOverlays();true");
      await sleep(200);
      await ev("openHelp('activity');true");
      await sleep(400);
      await ev("document.querySelector('#h-activity .htry').click();true");
      await sleep(600);
      ok("Try it (open kind) opens the Activity view", await ev("V.path===window.ACTP"));
      await ev("closeView(true);true");
      await sleep(200);
      // shortcuts sheet from the live key map, with an override and a clash
      await ev("openHelp('shortcuts');true");
      await sleep(300);
      ok(
        "shortcuts sheet: one row per live key map action",
        await ev(
          "document.querySelectorAll('#help table.hk')[0].querySelectorAll('tr').length-1===Object.keys(CFG.keys).length",
        ),
      );
      await shot("1400-shortcuts-sheet");
      await ev("closeOverlays();setPrefExt('keys.help','ctrl+shift+p');true");
      await sleep(300);
      await ev("openHelp('shortcuts');true");
      await sleep(300);
      const helpRow =
        "[...document.querySelectorAll('#help table.hk tr')].find(t=>{const c=t.querySelector('td.code');return c&&c.textContent==='help'})";
      ok(
        "override shows as changed, with the default",
        await ev(
          `(()=>{const r=${helpRow};return !!r&&r.classList.contains('chg')&&r.textContent.includes('default F1')})()`,
        ),
        await ev(`(()=>{const r=${helpRow};return [r&&r.className,r&&r.textContent]})()`),
      );
      ok(
        "clash with another action is named",
        await ev(
          "[...document.querySelectorAll('#help table.hk tr.clash')].some(t=>t.textContent.includes('also used by'))",
        ),
      );
      ok(
        "? tooltip follows the override",
        await ev(
          "(()=>{const b=document.querySelector('#bHelp');b.dispatchEvent(new Event('mouseenter'));return b.title.includes('Ctrl+Shift+P')})()",
        ),
      );
      await ev("closeOverlays();setPrefExt('keys.help',null);true");
      await sleep(300);
      ok("override removed: F1 is back", await ev("KEYMAP['f1']==='help'"));
      // what's new + about
      await ev("openHelp('whatsnew');true");
      await sleep(300);
      ok(
        "what's new shows the newest first",
        await ev(
          "(()=>{const h=[...document.querySelectorAll('#help .hcath')].map(x=>x.textContent);return h.length===HelpData.WHATS_NEW.length&&h.every((x,i)=>x.startsWith(HelpData.WHATS_NEW[i].v))})()",
        ),
      );
      await ev("openHelp('about');true");
      await sleep(300);
      ok(
        "About says Chilli Terminal",
        await ev("document.querySelector('#help .habout').textContent.includes('Chilli Terminal')"),
      );
      await ev("closeOverlays();true");
      await sleep(150);
      await ev("run('help');true");
      await sleep(300);
      ok(
        "F1 / ? after About opens the feature list again",
        await ev("document.querySelectorAll('#help .he').length===HelpData.ENTRIES.length"),
      );
      await ev(
        "[...document.querySelectorAll('#help .hni')].find(b=>b.firstChild.textContent==='Shortcuts'&&b.querySelector('i')).click();true",
      );
      await sleep(200);
      ok(
        "the Shortcuts category lists its entries (not the sheet), one nav item lit",
        await ev(
          "document.querySelectorAll('#help .he').length===2&&document.querySelectorAll('#help .hni.on').length===1",
        ),
      );
      await ev("closeOverlays();true");
      // settings pages
      await ev("openSettings('help');true");
      await sleep(300);
      ok(
        "Settings > Help page",
        await ev(
          "document.querySelector('#set .sh').textContent.includes('Help')&&document.querySelector('#set .sc').textContent.includes('Chilli Terminal')",
        ),
      );
      await shot("1400-settings-help");
      await ev("openSettings('about');true");
      await sleep(300);
      ok(
        "Settings > About has the Chilli Terminal line",
        await ev("document.querySelector('#set .sc').textContent.includes('Chilli Terminal')"),
      );
      await ev("closeOverlays();true");
      await sleep(150);
      // empty-state hints
      await ev("openPalette();document.querySelector('#pq').value='zzqqxxv';drawPal();true");
      await sleep(200);
      ok("palette 'No matches' shows the help hint", await ev("!!document.querySelector('#hHint')"));
      await width(400);
      await shot("400-palette-no-match-hint");
      await ev("closeOverlays();true");
      await sleep(200);
      await shot("400-title-bar-help-button");
      await width(0);
      await ev("closeOverlays();true");
      await ev(
        "(()=>{const q=document.querySelector('#tq');q.value='zzqqxxv';q.dispatchEvent(new Event('input'));return true})()",
      );
      await sleep(200);
      ok(
        "session filter 'No matching sessions' shows the help tip",
        await ev("!!document.querySelector('#cards .hhint')"),
      );
      await ev(
        "(()=>{const q=document.querySelector('#tq');q.value=tabTitle(active).slice(0,3);q.dispatchEvent(new Event('input'));return true})()",
      );
      await sleep(200);
      ok(
        "session filter draws the current (tabs.js) cards, not the old list",
        await ev(
          "document.querySelectorAll('#cards .card').length>0&&document.querySelectorAll('#cards .card .cm').length===document.querySelectorAll('#cards .card').length&&!document.querySelector('#cards .card .cr')",
        ),
      );
      await ev(
        "(()=>{const q=document.querySelector('#tq');q.value='';q.dispatchEvent(new Event('input'));return true})()",
      );
      // F1 inside a full-screen program goes to the program
      await ev("active.term.write('\\x1b[?1049h');true");
      await sleep(300);
      ok("terminal on its alternate screen", await ev("active.term.buffer.active.type==='alternate'"));
      await ev("active.term.focus();true");
      await F1();
      await sleep(400);
      ok("F1 in a full-screen program does not open help", !(await helpOn()));
      await ev("active.term.write('\\x1b[?1049l');true");
      await sleep(200);
      // layout matrix: 4 tab strip positions x ~1400/~400 px, dark and light, one with a split
      const combos = [
        ["left", "warm", false],
        ["top", "light", false],
        ["bottom", "warm", true],
        ["right", "light", false],
      ];
      for (const [pos, th, split] of combos) {
        await ev(`setTabPosition(${JSON.stringify(pos)});run('theme:${th}');true`);
        await sleep(500);
        if (split) {
          await ev("withPanes(p=>p.split('right','shell'));true");
          await sleep(2500);
          ok("split made for the bottom-strip run", await ev("!!(active&&active.view)"));
        }
        for (const w of [1400, 400]) {
          await width(w);
          await ev("openHelp(" + (w === 400 ? "'claude'" : "''") + ");true");
          await sleep(500);
          ok(
            `${pos}/${th} ${w}px: help open and inside the window`,
            await ev(
              "(()=>{const r=document.querySelector('#help').getBoundingClientRect();return r.left>=0&&r.right<=innerWidth+1&&r.top>=0&&r.bottom<=innerHeight+1})()",
            ),
          );
          ok(
            `${pos}/${th} ${w}px: no sideways overflow in the list`,
            await ev("(()=>{const l=document.querySelector('#help .hl');return l.scrollWidth<=l.clientWidth+2})()"),
            await ev("(()=>{const l=document.querySelector('#help .hl');return [l.scrollWidth,l.clientWidth]})()"),
          );
          if (w === 400)
            ok(
              `${pos} 400px: categories become a row`,
              await ev("getComputedStyle(document.querySelector('#help .hn')).flexDirection==='row'"),
            );
          if (w === 400) {
            await ev("closeOverlays();true");
            await sleep(150);
            ok(
              `${pos} 400px: the ? button is visible (not under the search box) and the bell too`,
              await ev(
                "['#bHelp','#bBell','#sbox'].every(s=>{const r=document.querySelector(s).getBoundingClientRect();const e=document.elementFromPoint(r.left+r.width/2,r.top+r.height/2);return e&&e.closest(s)})",
              ),
            );
            await ev("openHelp(" + (w === 400 ? "'claude'" : "''") + ");true");
            await sleep(400);
          }
          await shot(`${w}-help-${pos}-${th === "warm" ? "dark" : "light"}${split ? "-split" : ""}`);
          await ev("closeOverlays();true");
          await sleep(150);
        }
        await width(0);
        if (split) {
          await ev("openHelp('shortcuts');true");
          await width(400);
          await sleep(300);
          await shot("400-shortcuts-sheet-split");
          await ev("closeOverlays();true");
          await width(0);
          await ev("withPanes(p=>p.dissolve(active.view));true");
          await sleep(400);
        }
      }
      await ev("setTabPosition('left');run('theme:chilli');true");
      await sleep(300);
      ok(
        "help left no overlay behind",
        await ev("!document.querySelector('#veil.on')&&!document.querySelector('#help.on')"),
      );
    }
    if (phase === "cli") {
      // test-help.ps1 just ran: out\Chilli.exe --action help:splits (with CHILLI_PROFILE=help)
      ok(
        "Chilli.exe --action help:splits opens help at Split panes",
        await ev(
          "!!document.querySelector('#help.on')&&!!document.querySelector('#help .he.sel')&&document.querySelector('#help .he.sel').id==='h-splits'",
        ),
      );
      await ev("closeOverlays();true");
    }
  } catch (e) {
    ok("no exception", false, e.message);
  } finally {
    try {
      await c.send("Emulation.clearDeviceMetricsOverride");
    } catch (e) {}
    await sleep(300);
    c.close();
  }
  console.log(`\n${phase}: ${pass} passed, ${fail} failed`);
  process.exitCode = fail ? 1 : 0; // no process.exit() while the socket closes: that tripped a libuv assertion on Windows
  setTimeout(() => process.exit(process.exitCode), 1500).unref();
})();
