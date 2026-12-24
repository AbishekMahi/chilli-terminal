// Tab strip positions, script files and split zoom. Run by scripts/test-tab-positions.ps1.
// main:   script files (banner, read-only text, Edit allowed, default app = reveal); tab strip left, top, bottom and right with a
//         split, the explorer and the viewer at 1400 and 400 px; resizing at the right edge; split zoom is written to tabs.json.
// reopen: after a restart: the split is zoomed again and the tab position is kept.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { profile, port } = require("./test-profile.js")("tabpositions");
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
const FX = arg("fx", path.join(require("os").tmpdir(), "chilli-test-tabpositions"));
const readTabs = () => {
  try {
    return JSON.parse(fs.readFileSync(path.join(DATA, "tabs.json"), "utf8").replace(/^\uFEFF/, ""));
  } catch (e) {
    return null;
  }
};
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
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
  const rect = sel =>
    ev(
      `(()=>{const e=document.querySelector(${JSON.stringify(sel)});if(!e||!e.offsetParent&&getComputedStyle(e).position!=="fixed")return null;const r=e.getBoundingClientRect();return{l:Math.round(r.left),t:Math.round(r.top),r:Math.round(r.right),b:Math.round(r.bottom),w:Math.round(r.width),h:Math.round(r.height)}})()`,
    );
  const phase = arg("phase", "main");
  try {
    if (phase === "main") {
      fs.mkdirSync(FX, { recursive: true });
      const ps1 = path.join(FX, "deploy-setlist.ps1"),
        txt = path.join(FX, "setlist.txt"),
        sh = path.join(FX, "tour.sh");
      fs.writeFileSync(ps1, "# would run if started\r\nWrite-Host 'Northern Lights'\r\n");
      fs.writeFileSync(txt, "Opening: Northern Lights\r\n");
      fs.writeFileSync(sh, "#!/bin/sh\necho 'Harbour Song'\n");
      await ev(
        "closeView&&closeView(true);window.Panes&&Panes.views().forEach(v=>Panes.dissolve(v));for(const t of tabs.slice(1))closeTab(t);setTabPosition('left');true",
      );
      await sleep(800);
      for (let i = await ev("tabs.length"); i < 3; i++)
        await ev(`newTab("shell",{cwd:${JSON.stringify(FX)},background:true});true`);
      await sleep(1500);
      const ids = await ev("tabs.map(t=>t.id)");
      await ev(`activate(byId[${ids[0]}]);true`);

      // (1) scripts
      ok(
        "shared list: isScriptPath .ps1/.SH yes, .txt no",
        await ev(
          `isScriptPath("C:\\\\x\\\\a.ps1")&&isScriptPath("C:\\\\x\\\\b.SH")&&!isScriptPath("C:\\\\x\\\\c.txt")&&SCRIPT_EXTS.length>20`,
        ),
      );
      await ev(`openFile(${JSON.stringify(ps1)});true`);
      for (let i = 0; i < 40; i++) {
        await sleep(150);
        if (await ev(`!!document.querySelector("#vb pre.src")`)) break;
      }
      ok(
        "script opens as read-only text",
        await ev(
          `!!document.querySelector("#vb pre.src")&&!document.querySelector("#vb .edta")&&document.querySelector("#vb code").textContent.includes("Northern Lights")`,
        ),
      );
      ok(
        "script banner shown",
        await ev(`(document.querySelector("#vb .vn.script")||{}).textContent||""`).then(s => /never runs it/.test(s)),
        await ev(`(document.querySelector("#vb .vn.script")||{}).textContent||""`),
      );
      ok("Edit button still offered", await ev(`!$("#vEdit").hidden`));
      await shot("1400-script-viewer");
      await ev(`editFile(${JSON.stringify(ps1)});true`);
      for (let i = 0; i < 40; i++) {
        await sleep(150);
        if (await ev(`!!document.querySelector("#vb .edta")`)) break;
      }
      ok("Edit on a script opens the editor", await ev(`!!document.querySelector("#vb .edta")`));
      ok(
        "banner also shown while editing",
        await ev(`/never runs it/.test((document.querySelector("#vb .vn.script")||{}).textContent||"")`),
      );
      await ev(`stopEditing(${JSON.stringify(ps1)});true`);
      await sleep(500);
      await ev(`openFile(${JSON.stringify(txt)});true`);
      await sleep(800);
      ok(
        "plain .txt gets no script banner",
        await ev(`!document.querySelector("#vb .vn.script")&&!!document.querySelector("#vb pre.src")`),
      );
      await ev(`openFile(${JSON.stringify(sh)});true`);
      await sleep(800);
      ok(".sh (new on the list) gets the banner", await ev(`!!document.querySelector("#vb .vn.script")`));
      ok(
        "file menu: default app on a script says it reveals",
        await ev(
          `(()=>{fileMenu({clientX:100,clientY:100},${JSON.stringify(ps1)});const t=$("#menu").textContent;$("#menu").classList.remove("on");return /shows it in Explorer/.test(t)})()`,
        ),
      );
      ok(
        "file menu: default app on .txt unchanged",
        await ev(
          `(()=>{fileMenu({clientX:100,clientY:100},${JSON.stringify(txt)});const t=$("#menu").textContent;$("#menu").classList.remove("on");return t.includes("Open with default app")&&!/shows it in Explorer/.test(t)})()`,
        ),
      );
      await ev("closeView(true);true");
      await sleep(400);

      // (2) tab strip in four places, with a split + explorer + viewer
      await ev("run('splitRight');true");
      await sleep(1500);
      ok("split right: two panes", await ev("!!active.view&&PaneTree.count(active.view.tree)===2"));
      await ev(`showExp=true;applyLayout();openFile(${JSON.stringify(txt)});true`);
      await sleep(900);
      for (const w of [1400, 400]) {
        await width(w);
        for (const p of ["left", "top", "bottom", "right"]) {
          await ev(`setTabPosition("${p}");true`);
          await sleep(700);
          if (w === 400) {
            await ev("showSide=true;applyLayout();true");
            await sleep(400);
          } // phone width: open the panel to see where it docks
          const b = await rect("#body"),
            st = await rect("#status"),
            strip = await rect("#tstrip"),
            side = await rect("#side"),
            main = await rect("#main"),
            view = await rect("#view");
          const cls = await ev("[...document.body.classList].filter(c=>/^tabs-/.test(c)).join(' ')");
          if (p === "left") ok(`${w} left: panel at the left edge`, side && side.l <= 1 && !strip, { side, cls });
          if (p === "top")
            ok(`${w} top: strip between title and body`, strip && b && strip.b <= b.t + 1 && strip.t >= 36, {
              strip,
              b,
              cls,
            });
          if (p === "bottom")
            ok(
              `${w} bottom: strip between body and status bar`,
              strip && b && st && strip.t >= b.b - 1 && strip.b <= st.t + 1,
              { strip, b, st, cls },
            );
          if (p === "right")
            ok(
              `${w} right: panel at the right edge`,
              side &&
                Math.abs(side.r - w) <= 1 &&
                (w === 400 || (main && side.l >= main.r - 1 && (!view || side.l >= view.r - 1))),
              { side, main, view, cls },
            );
          if (p !== "left" && p !== "right")
            ok(
              `${w} ${p}: every tab in the strip`,
              await ev("document.querySelectorAll('#tsc #cards .card').length===tabs.length"),
            );
          ok(
            `${w} ${p}: both panes still laid out`,
            await ev("tabs.filter(t=>t.el.classList.contains('on')).length===2||(innerWidth<600)"),
          );
          await shot(`${w}-tabs-${p}`);
          if (w === 400) {
            await ev("showSide=false;applyLayout();true");
            await sleep(300);
          }
        }
      }
      await width(0);
      // right panel: grip on the left edge, dragging left makes it wider
      await ev(`setTabPosition("right");showSide=true;applyLayout();true`);
      await sleep(600);
      const g = await rect("#side .grip"),
        s0 = await rect("#side");
      ok("right: grip sits on the panel's left edge", g && s0 && Math.abs(g.l + 3 - s0.l) <= 2, { g, s0 });
      if (g) {
        const x = g.l + 3,
          y = g.t + 200;
        await c.send("Input.dispatchMouseEvent", { type: "mousePressed", x, y, button: "left", clickCount: 1 });
        await c.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: x - 60, y, button: "left" });
        await c.send("Input.dispatchMouseEvent", {
          type: "mouseReleased",
          x: x - 60,
          y,
          button: "left",
          clickCount: 1,
        });
        await sleep(400);
        const s1 = await rect("#side");
        ok("right: dragging the grip 60 px left widens the panel by 60", s1 && Math.abs(s1.w - s0.w - 60) <= 3, {
          before: s0.w,
          after: s1.w,
        });
        await ev(
          `(()=>{const g=document.querySelector("#side .grip");g.dispatchEvent(new MouseEvent("dblclick",{bubbles:true}));return true})()`,
        );
        await sleep(300);
      }
      // drag-reorder in the bottom strip still uses x (tabs.js "horiz")
      await ev(`setTabPosition("bottom");true`);
      await sleep(500);
      ok(
        "bottom: tabs.js treats it as a horizontal strip",
        await ev("document.body.classList.contains('tabs-top')&&document.body.classList.contains('tabs-bottom')"),
      );
      ok(
        "palette lists all four positions",
        await ev(
          `(()=>{const l=items().map(i=>i.label);return ["left","top","bottom","right"].every(p=>l.includes("Tab strip: "+p))})()`,
        ),
      );
      ok(
        "unknown value falls back to left",
        await ev(
          `(()=>{setTabPosition("diagonal");const r=CFG.tabs.position==="left"&&!document.body.classList.contains("tabs-top");return r})()`,
        ),
      );
      await ev(`setTabPosition("bottom");true`);
      await sleep(400);

      // (3) zoom state saved
      await ev("closeView(true);true");
      await sleep(300);
      const zid = await ev("active.id");
      await ev("run('paneZoom');true");
      await sleep(1800); // saveTabs is debounced (700 ms)
      ok(
        "zoom: only the zoomed pane is shown",
        await ev("active.view.zoom===true&&tabs.filter(t=>t.el.classList.contains('on')).length===1"),
      );
      const tj = readTabs();
      const withPanes = (tj || []).find(e => e && e.panes);
      ok(
        "zoom: tabs.json panes key carries z = the zoomed pane",
        withPanes && withPanes.panes.z === zid,
        withPanes && withPanes.panes,
      );
      await shot("1400-zoomed-before-reopen");
      fs.writeFileSync(path.join(FX, "zoom-id.txt"), String(zid));
    } else if (phase === "reopen") {
      for (let i = 0; i < 40; i++) {
        await sleep(250);
        if (await ev("!!(active&&active.view)")) break;
      }
      const zid = +fs.readFileSync(path.join(FX, "zoom-id.txt"), "utf8");
      ok("reopen: tab strip still at the bottom", await ev("document.body.classList.contains('tabs-bottom')"));
      ok("reopen: split restored", await ev("!!(active&&active.view&&PaneTree.count(active.view.tree)===2)"));
      ok(
        "reopen: split restored zoomed",
        await ev("!!(active&&active.view&&active.view.zoom)&&tabs.filter(t=>t.el.classList.contains('on')).length===1"),
        await ev("active&&active.view?{zoom:active.view.zoom,active:active.id}:null"),
      );
      ok("reopen: the zoomed pane is the one that was zoomed", (await ev("active.id")) === zid, {
        active: await ev("active.id"),
        zid,
      });
      await shot("1400-zoomed-after-reopen");
      await ev("run('paneZoom');true");
      await sleep(1800);
      const tj = readTabs();
      const withPanes = (tj || []).find(e => e && e.panes);
      ok(
        "unzoom: z removed from tabs.json",
        withPanes && withPanes.panes.z === undefined,
        withPanes && withPanes.panes,
      );
      await ev(`setTabPosition("left");true`);
    }
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed (" + phase + ")");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e.message);
  process.exit(1);
});
