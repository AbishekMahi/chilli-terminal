// Splits together with the editor. Run by scripts/test-split-editor.ps1.
// combo:  top tab strip, two panes, edit and save a file while the split is shown, drag a session from the strip onto a pane
//         edge, an unsaved edit asks before the window closes; at 1400 and 400 px.
// reopen: after a restart: tabs, tab strip position and split come back.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { profile, port } = require("./test-profile.js")("spliteditor");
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
const FX = arg("fx", path.join(require("os").tmpdir(), "chilli-merged-fx"));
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
    await sleep(300);
    await ev(
      w
        ? "window.__pv=[showSide,showExp];showSide=false;showExp=false;applyLayout();true"
        : "if(window.__pv){[showSide,showExp]=window.__pv;applyLayout()}true",
    );
    await sleep(300);
    await ev("fitAll();true");
    await sleep(400);
  };
  const drag = (src, x, y, kind, drop) =>
    ev(`(()=>{const dt=new DataTransfer();dt.setData("${kind}","${src}");const el=document.elementFromPoint(${x},${y});
    el.dispatchEvent(new DragEvent("dragenter",{dataTransfer:dt,clientX:${x},clientY:${y},bubbles:true,cancelable:true}));
    el.dispatchEvent(new DragEvent("dragover",{dataTransfer:dt,clientX:${x},clientY:${y},bubbles:true,cancelable:true}));
    ${drop ? `el.dispatchEvent(new DragEvent("drop",{dataTransfer:dt,clientX:${x},clientY:${y},bubbles:true,cancelable:true}));` : ""}return true})()`);
  const visible = () => ev("tabs.filter(t=>t.el.classList.contains('on')).length");
  const phase = arg("phase", "combo");
  try {
    if (phase === "combo") {
      fs.mkdirSync(FX, { recursive: true });
      const file = path.join(FX, "setlist.txt");
      fs.writeFileSync(file, "Opening: Northern Lights\r\nEncore: Harbour Song\r\n");
      // clean start: no splits, no viewer, three plain shells, tab strip on top
      await ev(
        "closeView&&closeView(true);window.Panes&&Panes.views().forEach(v=>Panes.dissolve(v));for(const t of tabs.slice(1))closeTab(t);true",
      );
      await sleep(800);
      for (let i = await ev("tabs.length"); i < 3; i++)
        await ev(`newTab("shell",{cwd:${JSON.stringify(FX)},background:true});true`);
      await sleep(1500);
      const ids = await ev("tabs.map(t=>t.id)");
      await ev(`setTabPosition("top");activate(byId[${ids[0]}]);true`);
      await sleep(600);
      ok(
        "tab strip is on top",
        await ev(
          `!!document.querySelector('#tsc #cards')&&document.querySelectorAll('#tsc #cards .card').length===tabs.length`,
        ),
      );
      // split right with the real action
      await ev("run('splitRight');true");
      await sleep(1500);
      const b = await ev("active.id");
      ok(
        "split right: two panes, both visible",
        (await ev("!!active.view&&PaneTree.count(active.view.tree)===2")) && (await visible()) === 2,
        await ev("PaneTree.count(active.view.tree)"),
      );
      ok(
        "top strip shows the split badge on both",
        await ev(`document.querySelectorAll('#tsc #cards .card.split').length===2`),
      );
      // editor while a split is shown: open, type, Ctrl+S
      await ev(`activate(byId[${ids[0]}]);editFile(${JSON.stringify(file)});true`);
      for (let i = 0; i < 40; i++) {
        await sleep(150);
        if (await ev(`!!document.querySelector("#vb .ed textarea")`)) break;
      }
      await sleep(400);
      ok("editor mounts with a split shown", await ev(`!!document.querySelector("#vb .ed textarea")`));
      await ev(
        `(()=>{const ta=document.querySelector(".edta");ta.focus();ta.setSelectionRange(ta.value.length,ta.value.length);document.execCommand("insertText",false,"Closing: Chilli Glow\\n");return true})()`,
      );
      ok("dirty marker on the viewer tab", await ev(`!!document.querySelector(".vtab.dirty")`));
      // unsaved edit survives focusing the other pane and coming back (activate swaps the per-pane viewer state)
      await ev(`activate(byId[${b}]);true`);
      await sleep(400);
      await ev(`activate(byId[${ids[0]}]);true`);
      await sleep(700);
      ok(
        "unsaved text and dirty marker kept across a pane switch",
        await ev(
          `!!document.querySelector(".edta")&&document.querySelector(".edta").value.includes("Chilli Glow")&&!!document.querySelector(".vtab.dirty")`,
        ),
      );
      await ev(
        `(()=>{const ta=document.querySelector(".edta");ta.dispatchEvent(new KeyboardEvent("keydown",{key:"s",ctrlKey:true,bubbles:true,cancelable:true}));return true})()`,
      );
      await sleep(900);
      const saved = fs.readFileSync(file, "utf8");
      ok(
        "Ctrl+S wrote the file, CRLF kept",
        saved.endsWith("Closing: Chilli Glow\r\n") && !/[^\r]\n/.test(saved),
        JSON.stringify(saved.slice(-24)),
      );
      ok("dirty marker gone after save", !(await ev(`!!document.querySelector(".vtab.dirty")`)));
      ok(
        "split still intact after editing (2 panes shown)",
        (await ev("PaneTree.count(byId[" + ids[0] + "].view.tree)")) === 2 && (await visible()) === 2,
      );
      ok(
        "Ctrl+Shift+Z in the editor is redo, not pane zoom",
        await ev(
          `(()=>{const ta=document.querySelector(".edta");const z=!!byId[${ids[0]}].view.zoom;ta.dispatchEvent(new KeyboardEvent("keydown",{key:"Z",ctrlKey:true,shiftKey:true,bubbles:true,cancelable:true}));return !byId[${ids[0]}].view.zoom&&!z})()`,
        ),
      );
      await shot("1400-split-editor-top-strip");
      // per-pane viewer: focusing the other pane and back keeps the editor file for this pane
      await ev(`activate(byId[${b}]);true`);
      await sleep(400);
      await ev(`activate(byId[${ids[0]}]);true`);
      await sleep(600);
      ok("viewer file comes back for its pane", await ev(`V.path===${JSON.stringify(file)}`));
      await ev("closeView(true);true");
      await sleep(400);
      // drag a session from the top strip onto the bottom edge of the terminals
      const src = await ev(
        `(()=>{const d=document.querySelector('#tsc #cards .card[data-id="${ids[1]}"]');const dt=new DataTransfer();d.dispatchEvent(new DragEvent("dragstart",{dataTransfer:dt,bubbles:true}));const v=dt.getData("text/x-chilli-tab");d.dispatchEvent(new DragEvent("dragend",{bubbles:true}));return v})()`,
      );
      ok("dragging a top-strip tab carries the session id", src === String(ids[1]), src);
      const tr = await ev(
        `(()=>{const r=termsEl.getBoundingClientRect();return{l:r.left,t:r.top,w:r.width,h:r.height}})()`,
      );
      await drag(ids[1], tr.l + tr.w / 4, tr.t + tr.h - 20, "text/x-chilli-tab", false);
      await sleep(150);
      await drag(ids[1], tr.l + tr.w / 4, tr.t + tr.h - 20, "text/x-chilli-tab", false);
      await sleep(100);
      ok("drop preview shows", await ev(`!!document.querySelector('#panes .pzone.on')`));
      await shot("1400-drag-onto-pane");
      await drag(ids[1], tr.l + tr.w / 4, tr.t + tr.h - 20, "text/x-chilli-tab", true);
      await sleep(900);
      ok(
        "dropped session became a third pane",
        (await ev(`PaneTree.count(byId[${ids[0]}].view.tree)`)) === 3 && (await visible()) === 3,
        await ev(`JSON.stringify(PaneTree.serialise(byId[${ids[0]}].view.tree))`),
      );
      await shot("1400-three-panes-top-strip");
      // ~400 px: stacked, strip still usable, editor fits
      await width(400);
      ok(
        "400 px: panes stack",
        await ev(`(()=>{const L=Panes.layout();return L.stack&&L.panes.every(x=>x.x===L.panes[0].x)})()`),
      );
      ok(
        "400 px: every pane has rows",
        (await ev("Math.min(...tabs.filter(t=>t.view).map(t=>t.term.rows))")) >= 3,
        await ev("tabs.map(t=>t.term.rows)"),
      );
      await shot("400-three-panes-top-strip");
      await ev(`activate(byId[${ids[1]}]);editFile(${JSON.stringify(file)});true`);
      for (let i = 0; i < 40; i++) {
        await sleep(150);
        if (await ev(`!!document.querySelector("#vb .ed textarea")`)) break;
      }
      await sleep(500);
      ok(
        "400 px: editor status line visible",
        await ev(
          `(()=>{const s=document.querySelector(".edbar .edst");if(!s)return false;const r=s.getBoundingClientRect();return r.width>0&&r.right<=innerWidth+1})()`,
        ),
      );
      await shot("400-split-editor");
      // unsaved edit with panes: closing the window asks, cancel keeps everything
      await ev(
        `(()=>{const ta=document.querySelector(".edta");ta.focus();document.execCommand("insertText",false,"draft");return true})()`,
      );
      await sleep(300);
      const n = await ev("tabs.length");
      await ev(`J({t:"quit"});true`);
      await sleep(900);
      ok(
        "window close with unsaved edits asks first",
        await ev(`!!document.querySelector("#cfm")&&/unsaved/.test(document.querySelector("#cfm").innerText)`),
      );
      await shot("400-unsaved-ask");
      await ev(`[...document.querySelectorAll("#cfm button")].find(b=>b.textContent==="Cancel").click();true`);
      await sleep(300);
      ok(
        "after Cancel: tabs and split kept, file not written",
        (await ev("tabs.length")) === n &&
          (await ev(`PaneTree.count(byId[${ids[0]}].view.tree)`)) === 3 &&
          !fs.readFileSync(file, "utf8").includes("draft"),
      );
      // closing the pane whose viewer holds the unsaved edit: the edit is not lost silently
      await ev(`closeTab(byId[${ids[1]}]);true`);
      await sleep(1200);
      ok(
        "pane closed, the other two stay split",
        (await ev(`!byId[${ids[1]}]&&PaneTree.count(byId[${ids[0]}].view.tree)===2`)) && (await visible()) === 2,
      );
      ok("unsaved edit still tracked after its pane closed", (await ev("Edit.dirtyCount()")) === 1);
      await ev(`J({t:"quit"});true`);
      await sleep(900);
      ok(
        "window close still asks about that edit",
        await ev(`!!document.querySelector("#cfm")&&/unsaved/.test(document.querySelector("#cfm").innerText)`),
      );
      await ev(`[...document.querySelectorAll("#cfm button")].find(b=>b.textContent==="Cancel").click();true`);
      await sleep(300);
      await ev(`editFile(${JSON.stringify(file)});true`);
      await sleep(1200);
      ok(
        "reopening the file shows the unsaved text",
        await ev(`!!document.querySelector(".edta")&&document.querySelector(".edta").value.includes("draft")`),
      );
      await ev(`Edit.drop(V.path);V.edit.delete(V.path);closeView(true);true`);
      await sleep(300);
      ok("dirty count back to 0", (await ev("Edit.dirtyCount()")) === 0);
      await width(0);
      const n2 = await ev("tabs.length");
      await ev("saveTabs();true");
      await sleep(1500);
      const tj = JSON.parse(fs.readFileSync(path.join(DATA, "tabs.json"), "utf8").replace(/^﻿/, ""));
      ok(
        "tabs.json: one entry with a panes key, all sessions listed",
        tj.filter(x => x.panes).length === 1 && tj.length === n2,
        JSON.stringify(tj.map(x => [x.id, !!x.panes])),
      );
      fs.writeFileSync(path.join(FX, "expect.json"), JSON.stringify({ n: n2, panes: 2 }));
    } else if (phase === "reopen") {
      const exp = JSON.parse(fs.readFileSync(path.join(FX, "expect.json"), "utf8"));
      await sleep(2500);
      ok("same number of tabs after reopening", (await ev("tabs.length")) === exp.n, await ev("tabs.length"));
      ok("tab strip still on top", await ev(`!!document.querySelector('#tsc #cards')`));
      ok(
        "split view restored with " + exp.panes + " panes",
        await ev(`!!window.Panes&&Panes.views().some(v=>PaneTree.count(v.tree)===${exp.panes})`),
        await ev("JSON.stringify(tabs.map(t=>[t.id,!!t.view]))"),
      );
      await ev("activate(byId[PaneTree.leaves(Panes.views()[0].tree)[0]]);true");
      await sleep(700);
      ok("all restored panes visible", (await visible()) === exp.panes);
      ok("no unsaved editor state carried over", await ev("!window.Edit||Edit.dirtyCount()===0"));
      await shot("1400-reopened");
      await width(400);
      await shot("400-reopened");
      await width(0);
      await ev(`Panes.views().forEach(v=>Panes.dissolve(v));setTabPosition("left");true`);
    }
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e.message);
  process.exit(1);
});
