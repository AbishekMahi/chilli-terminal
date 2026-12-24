// Split panes. Run by scripts/test-splits.ps1.   --phase core | restored | stopped
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { profile, port } = require("./test-profile.js")("splits");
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
    // like a window opened narrow: both side panels start hidden
    await ev(
      w
        ? "window.__pv=[showSide,showExp];showSide=false;showExp=false;applyLayout();true"
        : "if(window.__pv){[showSide,showExp]=window.__pv;applyLayout()}true",
    );
    await sleep(300);
    await ev("fitAll();true");
    await sleep(400);
  };
  const screen = id =>
    ev(
      `(()=>{const b=byId[${id}].term.buffer.active;let s="";for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l)s+=l.translateToString(true)+"\\n"}return s})()`,
    );
  const type = (id, s) => ev(`post("I${id}\\n"+${JSON.stringify(s)});true`);
  const phase = arg("phase", "core");
  try {
    await ev("closeView&&closeView(true);true");
    if (phase === "core") {
      // start clean: one shell tab
      await ev("for(const t of tabs.slice(1))closeTab(t);tabs[0].view&&Panes&&Panes.dissolve(tabs[0].view);true").catch(
        () => {},
      );
      await sleep(800);
      const a = await ev("active.id");
      await ev("run('splitRight');true");
      await sleep(1500);
      ok(
        "split right made a second pane",
        await ev("tabs.length===2&&!!active.view&&PaneTree.count(active.view.tree)===2"),
      );
      ok("two terminals visible at once", (await ev("tabs.filter(t=>t.el.classList.contains('on')).length")) === 2);
      const b = await ev("active.id");
      ok("focus moved to the new pane", b !== a);
      ok(
        "each pane has its own size",
        await ev(`byId[${a}].term.cols<120&&byId[${b}].term.cols<120&&byId[${a}].term.cols>20`),
        await ev(`[byId[${a}].term.cols,byId[${b}].term.cols]`),
      );
      await type(a, "echo LEFT-PANE-OK\r");
      await type(b, "echo RIGHT-PANE-OK\r");
      await sleep(2500);
      ok(
        "typing reaches the left pane only",
        (await screen(a)).includes("LEFT-PANE-OK") && !(await screen(a)).includes("RIGHT-PANE-OK"),
      );
      ok(
        "typing reaches the right pane only",
        (await screen(b)).includes("RIGHT-PANE-OK") && !(await screen(b)).includes("LEFT-PANE-OK"),
      );
      // focus by click (real mouse event through CDP) and by keyboard
      const r = await ev(
        `(()=>{const e=byId[${a}].el.getBoundingClientRect();return{x:e.left+e.width/2,y:e.top+e.height/2}})()`,
      );
      await c.send("Input.dispatchMouseEvent", { type: "mousePressed", x: r.x, y: r.y, button: "left", clickCount: 1 });
      await c.send("Input.dispatchMouseEvent", {
        type: "mouseReleased",
        x: r.x,
        y: r.y,
        button: "left",
        clickCount: 1,
      });
      await sleep(300);
      ok("click focuses that pane", (await ev("active.id")) === a);
      ok("focused pane is outlined", await ev(`document.querySelector('#panes .pf.on').dataset.id==="${a}"`));
      await ev("run('paneFocusRight');true");
      await sleep(200);
      ok("Alt+Shift+Right action moves focus right", (await ev("active.id")) === b);
      await c.send("Input.dispatchKeyEvent", {
        type: "rawKeyDown",
        modifiers: 1 | 8,
        key: "ArrowLeft",
        code: "ArrowLeft",
        windowsVirtualKeyCode: 37,
      });
      await c.send("Input.dispatchKeyEvent", {
        type: "keyUp",
        modifiers: 1 | 8,
        key: "ArrowLeft",
        code: "ArrowLeft",
        windowsVirtualKeyCode: 37,
      });
      await sleep(300);
      ok("real Alt+Shift+Left key moves focus left", (await ev("active.id")) === a);
      ok("exactly one pane has keyboard focus", await ev("document.activeElement===active.term.textarea"));
      // split down in the right pane -> 3 panes
      await ev(`activate(byId[${b}]);run('splitDown');true`);
      await sleep(1500);
      const c3 = await ev("active.id");
      ok(
        "split down gives three panes",
        (await ev("PaneTree.count(active.view.tree)")) === 3,
        await ev("JSON.stringify(PaneTree.serialise(active.view.tree))"),
      );
      await ev(`activate(byId[${a}]);true`);
      await sleep(400);
      await shot("1400-three-panes");
      // divider drag with the mouse
      const d0 = await ev(`byId[${a}].term.cols`);
      const dv = await ev(
        `(()=>{const e=document.querySelector('#panes .pdv.h').getBoundingClientRect();return{x:e.left+e.width/2,y:e.top+e.height/2}})()`,
      );
      await c.send("Input.dispatchMouseEvent", {
        type: "mousePressed",
        x: dv.x,
        y: dv.y,
        button: "left",
        clickCount: 1,
      });
      for (let i = 1; i <= 10; i++) {
        await c.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: dv.x + i * 20, y: dv.y, button: "left" });
        await sleep(20);
      }
      await c.send("Input.dispatchMouseEvent", {
        type: "mouseReleased",
        x: dv.x + 200,
        y: dv.y,
        button: "left",
        clickCount: 1,
      });
      await sleep(600);
      const d1 = await ev(`byId[${a}].term.cols`);
      ok("dragging the divider widens the left pane", d1 > d0 + 10, [d0, d1]);
      ok(
        "divider has a resize cursor",
        (await ev(`getComputedStyle(document.querySelector('#panes .pdv.h')).cursor`)) === "col-resize",
      );
      await c.send("Input.dispatchMouseEvent", {
        type: "mousePressed",
        x: dv.x + 200,
        y: dv.y,
        button: "left",
        clickCount: 1,
      });
      for (let i = 1; i <= 30; i++) {
        await c.send("Input.dispatchMouseEvent", {
          type: "mouseMoved",
          x: dv.x + 200 + i * 40,
          y: dv.y,
          button: "left",
        });
        await sleep(10);
      }
      await c.send("Input.dispatchMouseEvent", {
        type: "mouseReleased",
        x: dv.x + 1400,
        y: dv.y,
        button: "left",
        clickCount: 1,
      });
      await sleep(600);
      const minW = await ev(`Math.min(...Panes.layout().panes.map(p=>p.w))`);
      ok("minimum pane width kept", minW >= 139, minW);
      await ev("Panes.equalize();true");
      await sleep(500);
      ok(
        "equalize gives equal halves",
        await ev(`(()=>{const p=Panes.layout().panes;return Math.abs(p[0].w-p[1].w)<2})()`),
      );
      // zoom
      await ev(`activate(byId[${c3}]);run('paneZoom');true`);
      await sleep(600);
      ok(
        "zoom shows only the focused pane",
        (await ev("tabs.filter(t=>t.el.classList.contains('on')).map(t=>t.id)")).join() === String(c3),
      );
      ok(
        "zoomed pane gets the full width",
        (await ev(`byId[${c3}].term.cols`)) > (await ev(`byId[${a}].term.cols`)) + 20,
      );
      await shot("1400-zoomed-pane");
      await ev("run('paneZoom');true");
      await sleep(600);
      ok("unzoom shows all three again", (await ev("tabs.filter(t=>t.el.classList.contains('on')).length")) === 3);
      // exit in a shell closes only that pane
      await type(c3, "exit\r");
      await sleep(2500);
      ok(
        "`exit` closed only that pane",
        (await ev("tabs.length")) === 2 && (await ev(`!byId[${c3}]&&!!byId[${a}]&&!!byId[${b}]`)),
      );
      ok("the other two are still split", await ev(`!!byId[${a}].view&&PaneTree.count(byId[${a}].view.tree)===2`));
      // 4 panes, then saved layout
      await ev(`activate(byId[${a}]);run('splitDown');true`);
      await sleep(1200);
      await ev(`activate(byId[${b}]);run('splitDown');true`);
      await sleep(1500);
      ok("four panes", (await ev("PaneTree.count(active.view.tree)")) === 4);
      await ev("saveTabs();true");
      await sleep(1500);
      const tj = JSON.parse(fs.readFileSync(path.join(DATA, "tabs.json"), "utf8").replace(/^﻿/, ""));
      const withP = tj.filter(x => x.panes);
      ok(
        "tabs.json has one entry with an additive panes key",
        withP.length === 1 && tj.length === 4,
        JSON.stringify(withP[0] && withP[0].panes),
      );
      ok("panes key holds only ids/directions/shares", !/cwd|cmd|name/.test(JSON.stringify(withP[0].panes)));
      await shot("1400-four-panes");
      // narrow window: stacked
      await width(400);
      ok(
        "at 400 px the panes stack vertically",
        await ev(
          `(()=>{const p=Panes.layout().panes;return Panes.layout().stack&&p.every(x=>x.x===p[0].x)&&p.length===4})()`,
        ),
      );
      ok(
        "stacked panes still have rows",
        (await ev("Math.min(...tabs.map(t=>t.term.rows))")) >= 3,
        await ev("tabs.map(t=>t.term.rows)"),
      );
      await shot("400-four-panes-stacked");
      await ev("Panes.dissolve(active.view);true");
      await sleep(400);
      await ev(`Panes.addTo(byId[${a}],byId[${b}],"right");true`);
      await sleep(600);
      await shot("400-two-panes");
      await width(0);
      await ev(`Panes.openGroup(tabs.slice());true`);
      await sleep(1500); // > the 700 ms tabs.json debounce
      ok(
        "open as splits: 4 sessions in a 2x2 grid",
        await ev(`PaneTree.count(active.view.tree)===4&&active.view.tree.d==="v"&&active.view.tree.c.length===2`),
      );
    } else if (phase === "extras") {
      // 4 plain sessions, no splits
      await ev("Panes&&Panes.views().forEach(v=>Panes.dissolve(v));true").catch(() => {});
      for (let i = await ev("tabs.length"); i < 4; i++)
        await ev(`newTab("shell",{cwd:${JSON.stringify(path.join(__dirname, ".."))},background:true});true`);
      await sleep(1500);
      const ids = await ev("tabs.map(t=>t.id)");
      await ev(`activate(byId[${ids[0]}]);true`);
      await sleep(400);
      const keyEv = k =>
        `({type:"keydown",key:"${k}",altKey:true,shiftKey:true,ctrlKey:false,metaKey:false,preventDefault(){}})`;
      ok(
        "without a split, Alt+Shift+Left goes to the program (not swallowed)",
        await ev(`keyHandler(active,${keyEv("ArrowLeft")})===true`),
      );
      ok(
        "without a split, Ctrl+Shift+D is still the split key",
        await ev(
          `keyHandler(active,{type:"keydown",key:"D",altKey:false,shiftKey:true,ctrlKey:true,metaKey:false,preventDefault(){}})===false`,
        ),
      );
      await sleep(1200);
      await ev(
        `Panes.views().forEach(v=>Panes.dissolve(v));for(const t of tabs.slice(4))closeTab(t);activate(byId[${ids[0]}]);true`,
      );
      await sleep(600);
      // drag a session from the list onto the right edge of the terminal (real handlers, synthetic drag events)
      const drag = (src, x, y, kind, drop) =>
        ev(`(()=>{const dt=new DataTransfer();dt.setData("${kind}","${src}");const el=document.elementFromPoint(${x},${y});
        el.dispatchEvent(new DragEvent("dragenter",{dataTransfer:dt,clientX:${x},clientY:${y},bubbles:true,cancelable:true}));
        el.dispatchEvent(new DragEvent("dragover",{dataTransfer:dt,clientX:${x},clientY:${y},bubbles:true,cancelable:true}));
        ${drop ? `el.dispatchEvent(new DragEvent("drop",{dataTransfer:dt,clientX:${x},clientY:${y},bubbles:true,cancelable:true}));` : ""}return true})()`);
      const tr = await ev(
        `(()=>{const r=termsEl.getBoundingClientRect();return{l:r.left,t:r.top,w:r.width,h:r.height}})()`,
      );
      await drag(ids[1], tr.l + tr.w - 30, tr.t + tr.h / 2, "text/x-chilli-tab", false);
      await sleep(300);
      await drag(ids[1], tr.l + tr.w - 30, tr.t + tr.h / 2, "text/x-chilli-tab", false);
      await sleep(100);
      ok(
        "drop preview shows on the right half",
        await ev(`(()=>{const z=document.querySelector('#panes .pzone.on');return !!z&&z.textContent==="Right"})()`),
      );
      await shot("1400-drag-preview");
      await drag(ids[1], tr.l + tr.w - 30, tr.t + tr.h / 2, "text/x-chilli-tab", true);
      await sleep(800);
      ok(
        "dropped session became the right pane",
        await ev(
          `!!byId[${ids[0]}].view&&JSON.stringify(PaneTree.serialise(byId[${ids[0]}].view.tree))==='{"d":"h","r":[0.5,0.5],"c":[${ids[0]},${ids[1]}]}'`,
        ),
      );
      await shot("1400-two-panes");
      ok(
        "inside a split, Alt+Shift+Left is taken by Chilli",
        await ev(`keyHandler(active,${keyEv("ArrowLeft")})===false`),
      );
      // 400 px: drop preview (stacked: top/bottom only) and a zoomed pane
      await width(400);
      const tn = await ev(
        `(()=>{const r=termsEl.getBoundingClientRect();return{l:r.left,t:r.top,w:r.width,h:r.height}})()`,
      );
      await drag(ids[3], tn.l + tn.w / 2, tn.t + tn.h - 20, "text/x-chilli-tab", false);
      await sleep(100);
      ok("400 px: drop preview shown", await ev(`!!document.querySelector('#panes .pzone.on')`));
      await shot("400-drag-preview");
      await ev("document.querySelector('#panes .pzone').classList.remove('on');run('paneZoom');true");
      await sleep(600);
      ok("400 px: zoom shows one pane", (await ev("tabs.filter(t=>t.el.classList.contains('on')).length")) === 1);
      await shot("400-zoomed-pane");
      await ev("run('paneZoom');true");
      await width(0);
      ok(
        "split sessions carry a badge in the list, still listed once",
        await ev(
          `document.querySelectorAll('#cards .card.split').length===2&&document.querySelectorAll('#cards .card').length===tabs.length`,
        ),
      );
      // a third session dropped on the bottom edge of the left pane
      const lp = await ev(
        `(()=>{const p=Panes.layout().panes.find(p=>p.id===${ids[0]}),r=termsEl.getBoundingClientRect();return{x:r.left+p.x+p.w/2,y:r.top+p.y+p.h-15}})()`,
      );
      await drag(ids[2], lp.x, lp.y, "text/x-chilli-tab", true);
      await sleep(800);
      ok(
        "drop on a bottom edge stacks it below",
        await ev(
          `JSON.stringify(PaneTree.serialise(byId[${ids[0]}].view.tree))==='{"d":"h","r":[0.5,0.5],"c":[{"d":"v","r":[0.5,0.5],"c":[${ids[0]},${ids[2]}]},${ids[1]}]}'`,
        ),
      );
      // rearrange: drag the right pane's header onto the top edge of the left-top pane
      const hp = await ev(
        `(()=>{const p=Panes.layout().panes.find(p=>p.id===${ids[0]}),r=termsEl.getBoundingClientRect();return{x:r.left+p.x+p.w/2,y:r.top+p.y+30}})()`,
      );
      await drag(ids[1], hp.x, hp.y, "text/x-chilli-pane", true);
      await sleep(800);
      ok(
        "header drag moves a pane (now three stacked)",
        await ev(
          `JSON.stringify(PaneTree.serialise(byId[${ids[0]}].view.tree))==='{"d":"v","r":[0.25,0.25,0.5],"c":[${ids[1]},${ids[0]},${ids[2]}]}'`,
        ),
        await ev(`JSON.stringify(PaneTree.serialise(byId[${ids[0]}].view.tree))`),
      );
      // per-pane asking dot and Ctrl+Shift+J jump to that pane
      await ev(`activate(byId[${ids[3]}]);true`);
      await sleep(300);
      await ev(`byId[${ids[2]}].asking=true;drawCards();true`);
      await c.send("Input.dispatchKeyEvent", {
        type: "rawKeyDown",
        modifiers: 2 | 8,
        key: "J",
        code: "KeyJ",
        windowsVirtualKeyCode: 74,
      });
      await c.send("Input.dispatchKeyEvent", {
        type: "keyUp",
        modifiers: 2 | 8,
        key: "J",
        code: "KeyJ",
        windowsVirtualKeyCode: 74,
      });
      await sleep(500);
      ok(
        "Ctrl+Shift+J focuses the asking pane inside its view",
        (await ev("active.id")) === ids[2] && (await ev("tabs.filter(t=>t.el.classList.contains('on')).length")) === 3,
      );
      ok(
        "asking dot shown on that pane's header",
        await ev(`document.querySelector('#panes .pf[data-id="${ids[2]}"] .ph').classList.contains('ask')`),
      );
      await ev(`byId[${ids[2]}].asking=false;drawCards();true`);
      // Claude pane: split offers Claude session or shell
      await ev(`setKind(byId[${ids[0]}],"claude",true);activate(byId[${ids[0]}]);run("splitRight");true`);
      await sleep(300);
      ok(
        "splitting a Claude pane offers Claude or shell",
        await ev(
          `$("#pal").classList.contains("on")&&[...document.querySelectorAll("#pl .pi .l")].map(e=>e.textContent).join("|")==="New Claude session here (same folder)|New shell here"`,
        ),
      );
      await shot("1400-claude-split-offer");
      await ev(`palSel=1;drawPal();true`);
      await c.send("Input.dispatchKeyEvent", {
        type: "rawKeyDown",
        key: "Enter",
        code: "Enter",
        windowsVirtualKeyCode: 13,
      });
      await c.send("Input.dispatchKeyEvent", { type: "keyUp", key: "Enter", code: "Enter", windowsVirtualKeyCode: 13 });
      await sleep(1200);
      ok(
        "'New shell here' added a shell pane",
        (await ev("active.kind")) === "shell" && (await ev("PaneTree.count(active.view.tree)")) === 4,
      );
      // group as splits / close splits
      await ev(
        `Panes.views().forEach(v=>Panes.dissolve(v));groupSession(byId[${ids[1]}],"Release");groupSession(byId[${ids[2]}],"Release");groupSession(byId[${ids[3]}],"Release");true`,
      );
      await sleep(300);
      await ev(
        `(()=>{const h=[...document.querySelectorAll('#cards .ghead')].find(x=>x.textContent.includes('Release'));h.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,clientX:80,clientY:200}));return true})()`,
      );
      await sleep(200);
      ok(
        "group menu offers 'Open this group as splits'",
        await ev(`[...document.querySelectorAll('#menu > div')].some(d=>d.textContent==="Open this group as splits")`),
      );
      await ev(
        `[...document.querySelectorAll('#menu > div')].find(d=>d.textContent==="Open this group as splits").click();true`,
      );
      await sleep(1000);
      ok(
        "group opened as a grid of its 3 sessions",
        await ev(
          `!!active.view&&PaneTree.count(active.view.tree)===3&&PaneTree.leaves(active.view.tree).join()==="${[ids[1], ids[2], ids[3]].join()}"`,
        ),
      );
      await shot("1400-group-as-splits");
      await width(400);
      await shot("400-group-as-splits");
      await width(0);
      await ev(
        `(()=>{const h=[...document.querySelectorAll('#cards .ghead')].find(x=>x.textContent.includes('Release'));h.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,clientX:80,clientY:200}));return true})()`,
      );
      await sleep(200);
      await ev(`[...document.querySelectorAll('#menu > div')].find(d=>d.textContent==="Close splits").click();true`);
      await sleep(500);
      ok("'Close splits' keeps the sessions as plain tabs", await ev(`tabs.every(t=>!t.view)&&tabs.length>=4`));
      // top tab strip: drop from the strip works too
      await ev(`setTabPosition("top");activate(byId[${ids[0]}]);true`);
      await sleep(500);
      const tr2 = await ev(
        `(()=>{const r=termsEl.getBoundingClientRect();return{l:r.left,t:r.top,w:r.width,h:r.height}})()`,
      );
      await drag(ids[3], tr2.l + tr2.w / 2, tr2.t + tr2.h - 20, "text/x-chilli-tab", true);
      await sleep(800);
      ok("top strip: session dropped below", await ev(`!!byId[${ids[0]}].view&&byId[${ids[0]}].view.tree.d==="v"`));
      ok(
        "top strip shows the split badge",
        await ev(`document.querySelectorAll('#tsc #cards .card.split').length===2`),
      );
      await shot("1400-top-strip-split");
      await ev(`Panes.views().forEach(v=>Panes.dissolve(v));setTabPosition("left");true`);
    } else if (phase === "restored" || phase === "stopped") {
      await sleep(2500);
      ok(
        "window restored with a split view (" + phase + ")",
        await ev("!!window.Panes&&Panes.views().some(v=>PaneTree.count(v.tree)===4)"),
        await ev("JSON.stringify(tabs.map(t=>[t.id,!!t.view]))"),
      );
      ok("the restored view is the one shown", await ev("!!active&&!!active.view"));
      await ev("activate(Panes.views()[0]&&byId[PaneTree.leaves(Panes.views()[0].tree)[0]]);true");
      await sleep(600);
      ok("all four panes visible", (await ev("tabs.filter(t=>t.el.classList.contains('on')).length")) === 4);
      ok("restored panes are plain shells, nothing re-run", await ev("tabs.every(t=>t.kind==='shell')"));
      await shot("1400-restored-" + phase);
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
