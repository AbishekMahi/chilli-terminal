// Tab strip, split, activity view, editor and Changes panel together. Run by scripts/test-layout-panels.ps1.
// main:   bottom and right tab strip, each with a split and the activity view, at 1400 and 400 px; the view follows the focused
//         pane; Ctrl+Shift+A; edit and Ctrl+S; a repo whose own config names a clean filter (listed, filter never run);
//         Shift+wheel; a split zoomed with the tab strip at the bottom.
// reopen: after a restart: bottom strip, split zoomed on the same pane, activity view open again.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const { connect } = require("./cdp.js");
const { profile, port } = require("./test-profile.js")("layoutpanels");
const arg = (k, d) => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : d;
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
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
const DATA = path.join(__dirname, "..", ".test-profile", profile, "roaming");
const FX = arg("fx", path.join(require("os").tmpdir(), "chilli-final-fx"));
const readTabs = () => {
  try {
    return JSON.parse(fs.readFileSync(path.join(DATA, "tabs.json"), "utf8").replace(/^﻿/, ""));
  } catch (e) {
    return null;
  }
};
const git = (cwd, ...a) => cp.execFileSync("git", ["-C", cwd, ...a], { windowsHide: true, encoding: "utf8" });
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true }); // activity polls only while the window has focus
  const shotDir = arg("shots");
  const shot = async n => {
    if (shotDir) {
      fs.mkdirSync(shotDir, { recursive: true });
      await c.shot(path.join(shotDir, n + ".png"));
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
    await sleep(500);
  };
  const until = async (expr, ms) => {
    for (let t = 0; t < ms; t += 200) {
      if (await ev(expr)) return true;
      await sleep(200);
    }
    return false;
  };
  const rows = () => ev("document.querySelectorAll('#act .actlist > .actrows > .actrow').length");
  const visible = () => ev("tabs.filter(t=>t.el.classList.contains('on')).length");
  const phase = arg("phase", "main");
  try {
    if (phase === "main") {
      fs.mkdirSync(FX, { recursive: true });
      // fixtures: a song file and a temp git repo
      const file = path.join(FX, "setlist.txt");
      fs.writeFileSync(file, "Opening: Northern Lights\r\nEncore: Harbour Song\r\n");
      const repo = path.join(FX, "tour-repo"),
        marker = path.join(FX, "filter-ran.txt");
      fs.rmSync(repo, { recursive: true, force: true });
      fs.rmSync(marker, { force: true });
      fs.mkdirSync(repo, { recursive: true });
      git(repo, "init", "-q");
      git(repo, "config", "user.email", "test@example.invalid");
      git(repo, "config", "user.name", "Chilli test");
      fs.writeFileSync(path.join(repo, "songs.txt"), "Northern Lights\n");
      git(repo, "add", ".");
      git(repo, "commit", "-q", "-m", "first");
      // the repo's OWN config names a clean filter that would leave a marker file if git ever ran it
      fs.writeFileSync(path.join(repo, ".gitattributes"), "*.txt filter=evil\n");
      git(repo, "config", "filter.evil.clean", `cmd /c echo ran> "${marker}" & more`);
      fs.writeFileSync(path.join(repo, "songs.txt"), "Northern Lights\nHarbour Song\n");
      fs.writeFileSync(path.join(repo, "encore.txt"), "Chilli Glow\n");
      const t0 = new Date(Date.now() + 2000);
      fs.utimesSync(path.join(repo, "songs.txt"), t0, t0); // timestamp changed: status would re-hash it

      // Clean start: one fake Claude tab
      await ev(
        `closeView&&closeView(true);window.Panes&&Panes.views().forEach(v=>Panes.dissolve(v));window.__old=tabs.slice();newTab("claude",{cwd:${JSON.stringify(FX)}});true`,
      );
      await sleep(800);
      await ev("for(const t of window.__old)closeTab(t);activate(tabs[tabs.length-1]);true");
      await sleep(2500);
      const claude = await ev("active.id");
      ok(
        "Ctrl+Shift+A maps to the activity view and to nothing else",
        await ev(
          "KEYMAP['ctrl+shift+a']==='activity'&&Object.entries(CFG.keys).filter(([k,v])=>v.toLowerCase()==='ctrl+shift+a').length===1",
        ),
      );
      ok(
        "no two actions share a shortcut",
        await ev("(()=>{const v=Object.values(CFG.keys).map(k=>k.toLowerCase());return new Set(v).size===v.length})()"),
        await ev("Object.values(CFG.keys)"),
      );
      ok(
        "new-install defaults: renderer webgl, smoothScrollMs 80",
        await ev("DEFAULTS.engine.renderer==='webgl'&&smoothMs()===80"),
      );
      await ev("withPanes(p=>p.split('right','shell'));true");
      await sleep(2500);
      const shell = await ev("active.id");
      ok(
        "split right: Claude + shell",
        await ev(`!!active.view&&PaneTree.count(active.view.tree)===2&&byId[${claude}].view===active.view`),
      );
      await ev(`store.set("act.view","log");activate(byId[${claude}]);run('activity');true`); // the list, not Terminals
      ok("activity view opens", await until("!!document.querySelector('#act')&&!!window.Activity", 6000));
      ok(
        "activity: Claude calls arrive",
        await until("Activity._state.get(active.id)&&Activity._state.get(active.id).model.entries.length>0", 15000),
      );

      // Tab strip bottom and right, with the split and the activity view
      for (const w of [1400, 400]) {
        await width(w);
        for (const p of ["bottom", "right"]) {
          await ev(`setTabPosition("${p}");activate(byId[${claude}]);if(V.path!==ACTP)openFile(ACTP);true`);
          await sleep(900);
          ok(
            `${w} ${p}: body class`,
            await ev(
              p === "bottom"
                ? "document.body.classList.contains('tabs-bottom')"
                : "document.body.classList.contains('tabs-right')",
            ),
          );
          ok(
            `${w} ${p}: Activity chip visible and on`,
            await ev(
              "(()=>{const c=$('#cAct');const r=c.getBoundingClientRect();return !c.classList.contains('none')&&c.classList.contains('on')&&r.width>0&&r.height>0})()",
            ),
          );
          ok(
            `${w} ${p}: Claude pane focused, its log shown`,
            await until(
              "V.path===ACTP&&document.querySelectorAll('#act .actlist > .actrows > .actrow').length>0",
              5000,
            ),
            await rows(),
          );
          await ev("Activity._ui.follow=true;Activity.render();true");
          await sleep(400);
          await shot(`${w}-${p}-split-activity`);
          // focus the shell pane: the view follows it (shell hint)
          if (p === "bottom")
            await ev(
              `(()=>{const c=[...document.querySelectorAll('#cards .card')].find(e=>e.dataset&&e.dataset.id==${shell});if(c)c.click();else activate(byId[${shell}]);return true})()`,
            );
          else await ev(`activate(byId[${shell}]);true`);
          await sleep(900);
          ok(
            `${w} ${p}: shell pane focused, view follows (shell hint)`,
            await ev(
              `active.id===${shell}&&V.path===ACTP&&/shell tab/.test((document.querySelector('#act .actnote')||{}).textContent||'')`,
            ),
            await ev("[active.id,V.path,(document.querySelector('#act .actnote')||{}).textContent]"),
          );
          await ev(`activate(byId[${claude}]);true`);
          await sleep(800);
          ok(`${w} ${p}: back on Claude, log again`, (await ev("V.path===ACTP")) && (await rows()) > 0);
          if (w === 1400) ok(`${w} ${p}: both panes laid out`, (await visible()) === 2);
          if (w === 400) {
            ok(
              "400: activity fills the width, no sideways overflow",
              await ev("(()=>{const b=$('#vb');return b.clientWidth>=300&&b.scrollWidth<=b.clientWidth+2})()"),
              await ev("[$('#vb').clientWidth,$('#vb').scrollWidth]"),
            );
          }
        }
      }
      await width(0);
      // real keystroke with the terminal focused closes the view
      await ev("active.term.focus();true");
      await sleep(200);
      for (const type of ["rawKeyDown", "keyUp"])
        await c.send("Input.dispatchKeyEvent", {
          type,
          modifiers: 2 | 8,
          key: "A",
          code: "KeyA",
          windowsVirtualKeyCode: 65,
        });
      await sleep(700);
      ok("Ctrl+Shift+A in the terminal closes the view, split kept", await ev(`V.path!==ACTP&&!!byId[${claude}].view`));

      // editor: edit + Ctrl+S with the split and bottom strip
      await ev(`setTabPosition("bottom");activate(byId[${claude}]);editFile(${JSON.stringify(file)});true`);
      ok("editor mounts", await until(`!!document.querySelector("#vb .ed textarea")`, 6000));
      await sleep(400);
      await ev(
        `(()=>{const ta=document.querySelector(".edta");ta.focus();ta.setSelectionRange(ta.value.length,ta.value.length);document.execCommand("insertText",false,"Closing: Chilli Glow\\n");return true})()`,
      );
      ok("dirty marker shown", await ev(`!!document.querySelector(".vtab.dirty")`));
      await ev(
        `(()=>{const ta=document.querySelector(".edta");ta.dispatchEvent(new KeyboardEvent("keydown",{key:"s",ctrlKey:true,bubbles:true,cancelable:true}));return true})()`,
      );
      await sleep(1000);
      const saved = fs.readFileSync(file, "utf8");
      ok(
        "Ctrl+S wrote the file, CRLF kept",
        saved.endsWith("Closing: Chilli Glow\r\n") && !/[^\r]\n/.test(saved),
        JSON.stringify(saved.slice(-24)),
      );
      ok("dirty marker gone after save", !(await ev(`!!document.querySelector(".vtab.dirty")`)));
      await shot("1400-bottom-editor-saved");
      await ev(`stopEditing(${JSON.stringify(file)});closeView(true);true`);
      await sleep(400);

      // Changes panel (git through app\GitSafe.cs)
      await ev(`newTab("shell",{cwd:${JSON.stringify(repo)}});true`);
      await sleep(1500);
      const gt = await ev("active.id");
      await ev(`showExp=true;applyLayout();exSync();document.querySelector('#eh [data-p="changes"]').click();true`);
      ok(
        "Changes panel asks before git runs",
        await until(`!!(EX.git&&EX.git.ask&&document.querySelector(".gta button"))`, 10000),
        await ev("EX.git"),
      );
      await until("new Promise(r=>setTimeout(()=>r(true),700))", 2000);
      {
        const p = await ev(
          `(()=>{const r=document.querySelector(".gta button").getBoundingClientRect();return{x:r.x+r.width/2,y:r.y+r.height/2}})()`,
        );
        for (const type of ["mousePressed", "mouseReleased"])
          await c.send("Input.dispatchMouseEvent", { type, x: p.x, y: p.y, button: "left", clickCount: 1 });
      }
      ok(
        "Changes panel lists the modified and the new file",
        await until(
          `!!(EX.git&&EX.git.ok&&EX.git.items.some(i=>i.p==="songs.txt")&&EX.git.items.some(i=>i.p==="encore.txt"))`,
          10000,
        ),
        await ev("EX.git"),
      );
      ok(
        "Changes rows drawn (M songs.txt, U encore.txt)",
        await ev(`(()=>{const t=$("#eb").textContent;return /songs\\.txt/.test(t)&&/encore\\.txt/.test(t)})()`),
      );
      await sleep(1500);
      ok("the repo's own clean filter never ran", !fs.existsSync(marker));
      await shot("1400-changes-panel");
      await ev(
        `document.querySelector('#eh [data-p="files"]').click();closeTab(byId[${gt}]);activate(byId[${claude}]);true`,
      );
      await sleep(800);

      // Shift+wheel fast scroll
      await ev(
        `activate(byId[${shell}]);(()=>{let s="";for(let i=0;i<3000;i++)s+="line "+i+"\\r\\n";active.term.write(s);return true})()`,
      );
      await sleep(1200);
      const r = await ev(
        "(()=>{const b=active.el.getBoundingClientRect();return{x:b.x+b.width/2,y:b.y+b.height/2}})()",
      );
      const moved = async mods => {
        await ev("active.term.scrollToBottom();true");
        await sleep(300);
        const a = await ev("active.term.buffer.active.viewportY");
        for (let i = 0; i < 3; i++) {
          await c.send("Input.dispatchMouseEvent", {
            type: "mouseWheel",
            x: r.x,
            y: r.y,
            deltaX: 0,
            deltaY: -100,
            modifiers: mods,
          });
          await sleep(120);
        }
        await sleep(1200);
        return a - (await ev("active.term.buffer.active.viewportY"));
      };
      const plain = await moved(0),
        fast = await moved(8);
      ok("Shift+wheel scrolls, and faster than a plain wheel", fast > plain && plain > 0, { plain, shift: fast });

      // Zoom with the bottom strip, saved
      await ev(`setTabPosition("bottom");activate(byId[${claude}]);true`);
      await sleep(500);
      await ev("run('paneZoom');true");
      await sleep(1800);
      ok("zoom: one pane shown", (await ev("active.view.zoom===true")) && (await visible()) === 1);
      const tj = readTabs();
      const wp = (tj || []).find(e => e && e.panes);
      ok("zoom: tabs.json carries z", wp && wp.panes.z === claude, wp && wp.panes);
      await shot("1400-bottom-zoomed-before-reopen");
      fs.writeFileSync(path.join(FX, "zoom-id.txt"), String(claude));
    } else if (phase === "reopen") {
      for (let i = 0; i < 40; i++) {
        await sleep(250);
        if (await ev("!!(active&&active.view)")) break;
      }
      const zid = +fs.readFileSync(path.join(FX, "zoom-id.txt"), "utf8");
      ok("reopen: tab strip still at the bottom", await ev("document.body.classList.contains('tabs-bottom')"));
      ok("reopen: split restored", await ev("!!(active&&active.view&&PaneTree.count(active.view.tree)===2)"));
      ok("reopen: restored zoomed", (await ev("!!active.view.zoom")) && (await visible()) === 1);
      ok("reopen: same pane zoomed", (await ev("active.id")) === zid, { active: await ev("active.id"), zid });
      await shot("1400-reopened-zoomed");
      await width(400);
      await shot("400-reopened-zoomed");
      await width(0);
      await ev("run('paneZoom');true");
      await sleep(1500);
      ok("unzoom: both panes back", (await visible()) === 2);
      await ev(`activate(byId[${zid}]);run('activity');true`);
      ok("reopen: activity view opens again", await until("!!document.querySelector('#act')&&V.path===ACTP", 6000));
      await sleep(1500);
      await ev("Activity._ui.follow=true;Activity.render();true");
      await sleep(400);
      await shot("1400-reopened-activity");
      await width(400);
      await ev("Activity.render();true");
      await sleep(500);
      await shot("400-reopened-activity");
      await width(0);
      await ev("closeFile(ACTP);setTabPosition('left');true");
    }
  } catch (e) {
    ok("smoke ran without exceptions", false, e.message);
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed (" + phase + ")");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e.message);
  process.exit(1);
});
