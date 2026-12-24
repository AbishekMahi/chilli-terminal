// New sessions opened as a split. Run by scripts/test-open-as-split.ps1.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { port } = require("./test-profile.js")("opensplit");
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
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  const shotDir = arg("shots");
  const shot = async n => {
    if (shotDir) {
      fs.mkdirSync(shotDir, { recursive: true });
      await c.shot(path.join(shotDir, n + ".png"));
      console.log("shot " + n);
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
  // one plain shell tab left, no split, setting as given
  const reset = async pref => {
    await ev(
      `(async()=>{closeOverlays();for(const t of tabs.slice(1))closeTab(t);if(window.Panes&&tabs[0].view)Panes.dissolve(tabs[0].view);setPrefExt("splits.newSessionAsSplit",${JSON.stringify(pref)});activate(tabs[0]);return true})()`,
    );
    await sleep(900);
  };
  const state = () =>
    ev(
      `({n:tabs.length,view:!!(active&&active.view&&active.view.tree),panes:active&&active.view&&active.view.tree?PaneTree.count(active.view.tree):1,tree:active&&active.view&&active.view.tree?JSON.stringify(PaneTree.serialise(active.view.tree)):"",kind:active.kind,cwd:active.cwd,name:active.name,pal:$("#pal").classList.contains("on"),toast:$("#toast").classList.contains("on")?$("#toast").textContent:""})`,
    );
  const phase = arg("phase", "page");
  try {
    await ev("closeView&&closeView(true);true").catch(() => {});
    if (phase === "page") {
      await reset("off");
      const cwd0 = await ev("tabs[0].cwd");
      await ev("run('newTab');true");
      await sleep(1200);
      let s = await state();
      ok("setting off (default): Ctrl+Shift+T opens a normal tab", s.n === 2 && !s.view, s);
      ok(
        "settings row exists in Layout & size",
        await ev(
          `(()=>{openSettings("layout");const r=[...document.querySelectorAll(".sr b")].some(b=>b.textContent==="New sessions open as");const sp=document.getElementById('set');if(sp)sp.classList.remove('on');return r})()`,
        ).catch(() => false),
      );
      await ev(
        "(document.getElementById('set')||{classList:{remove(){}}}).classList.remove('on');closeOverlays();true",
      ).catch(() => {});

      await reset("right");
      await ev("run('newTab');true");
      await sleep(1500);
      s = await state();
      ok(
        "setting right: new shell opens as a split right of the focused pane",
        s.n === 2 && s.view && s.panes === 2 && /"d":"h"/.test(s.tree) && s.kind === "shell",
        s,
      );
      ok("new pane uses the focused pane's folder", s.cwd === cwd0, [s.cwd, cwd0]);
      await ev("run('newClaudeTab');true");
      await sleep(1500);
      s = await state();
      ok("Ctrl+Shift+L: Claude session as a split, no chooser", s.panes === 3 && s.kind === "claude" && !s.pal, s);
      // no room: keep adding right at 1400 px until the pane system says there is no room; that one opens as a tab
      let roomFell = null;
      for (let i = 0; i < 9; i++) {
        const n0 = (await state()).n;
        await ev("run('newTab');true");
        await sleep(1100);
        const t = await state();
        if (t.n === n0 + 1 && !t.view) {
          roomFell = t;
          break;
        }
      }
      ok(
        "no room for another pane: falls back to a normal tab with a message",
        !!roomFell && /Not enough room.*opened on its own/.test(roomFell.toast),
        roomFell,
      );

      await reset("right");
      await ev(`runLauncher({kind:"shell",name:"lnch-split",folder:"C:\\\\Windows"});true`);
      await sleep(1500);
      s = await state();
      ok(
        "launcher opens as a split in its own folder with its name",
        s.panes === 2 && s.cwd.toLowerCase() === "c:\\windows" && s.name === "lnch-split",
        s,
      );
      await reset("down");
      await ev("run('newTab');true");
      await sleep(1500);
      s = await state();
      ok("setting down: the new pane goes below the focused pane", s.panes === 2 && /"d":"v"/.test(s.tree), s.tree);

      // full view (9 panes): at 400 px the panes stack, so room never runs out first
      await width(400);
      await reset("right");
      for (let i = 0; i < 10 && (await state()).panes < 9; i++) {
        await ev("run('newTab');true");
        await sleep(900);
      }
      s = await state();
      ok("view filled to the maximum (9 panes)", s.panes === 9, s.panes);
      const n9 = s.n;
      await ev("run('newTab');true");
      await sleep(1200);
      s = await state();
      ok("full view: falls back to a normal tab", s.n === n9 + 1 && !s.view, s);
      ok("full view: a toast says so", /most panes: opened on its own/.test(s.toast), s.toast);
      await width(0);

      // palette
      await reset("off");
      const labels = await ev("items().map(i=>i.label)");
      ok(
        "palette lists 'Split right: choose what to run' and '... down'",
        labels.includes("Split right: choose what to run") && labels.includes("Split down: choose what to run"),
      );
      await ev(`items().find(i=>i.label==="Split down: choose what to run").fn();true`);
      await sleep(300);
      ok(
        "palette entry asks Claude session or shell",
        await ev(
          `$("#pal").classList.contains("on")&&palItems.map(i=>i.label).join("|")==="Claude session in the new pane|Shell in the new pane"`,
        ),
      );
      await ev(
        `(()=>{const i=palItems.find(x=>x.label==="Shell in the new pane");closeOverlays();i.fn();return true})()`,
      );
      await sleep(1500);
      s = await state();
      ok(
        "palette: shell opens as a split down even with the setting off",
        s.panes === 2 && /"d":"v"/.test(s.tree) && s.kind === "shell",
        s,
      );

      // what the window sends for chilli.cmd (route), setting off
      await reset("off");
      await ev(
        `route({t:"newTab",kind:"claude",cwd:"C:\\\\Windows",name:"cli-route",args:"",initial:false,split:"right"});true`,
      );
      await sleep(1500);
      s = await state();
      ok(
        "route newTab + split right: Claude split in the given folder with the name",
        s.panes === 2 && s.kind === "claude" && s.name === "cli-route" && s.cwd.toLowerCase() === "c:\\windows",
        s,
      );
      await ev(`route({t:"newTab",kind:"shell",cwd:"",name:"",args:"",initial:false,split:"sideways"});true`);
      await sleep(1200);
      s = await state();
      ok("route newTab + unknown split value: normal tab (page re-checks)", !s.view && s.n === 3, s);
      await reset("off");
      await ev(`route({t:"action",name:"newTab",split:"down"});true`);
      await sleep(1500);
      s = await state();
      ok("route action newTab + split down: split", s.panes === 2 && /"d":"v"/.test(s.tree), s);
      await ev(`route({t:"newTab",kind:"shell",cwd:"",name:"",args:"",initial:true});true`);
      await sleep(800);
      ok("start-up request with tabs open: ignored as before", (await state()).n === 2);

      // four tab strip positions
      for (const pos of ["top", "bottom", "right", "left"]) {
        await reset("right");
        await ev(`setTabPosition(${JSON.stringify(pos)});true`);
        await sleep(500);
        await ev("run('newTab');true");
        await sleep(1400);
        s = await state();
        ok("tab strip " + pos + ": new session opens as a split", s.panes === 2 && /"d":"h"/.test(s.tree), s);
        if (pos === "top") await shot("1400-tabstrip-top-split");
      }
      // 400 px: panes stack
      await reset("right");
      await width(400);
      await ev("run('newTab');true");
      await sleep(1500);
      s = await state();
      const stack = await ev("!!(Panes.layout()&&Panes.layout().stack)");
      ok("400 px: new session opens as a split and the panes stack", s.panes === 2 && stack, s);
      await shot("400-new-session-split-stacked");
      await width(0);
      await reset("right");
      await ev("run('newTab');true");
      await sleep(1200);
      await ev("run('newClaudeTab');true");
      await sleep(1500);
      await shot("1400-new-sessions-as-split-right");
      await ev(`openSettings("layout");true`);
      await sleep(500);
      await shot("1400-settings-new-sessions-open-as");
      await ev(
        "(document.getElementById('set')||{classList:{remove(){}}}).classList.remove('on');closeOverlays();true",
      ).catch(() => {});
      await width(400);
      await ev(`openSettings("layout");true`);
      await sleep(500);
      await shot("400-settings-new-sessions-open-as");
      await ev(
        "(document.getElementById('set')||{classList:{remove(){}}}).classList.remove('on');closeOverlays();true",
      ).catch(() => {});
      await width(0);
      await reset("off");
    } else if (phase === "cli") {
      // after: chilli.exe --claude --cwd C:\Windows --name cli-real --split right   (forwarded through the window pipe)
      await sleep(1500);
      const s = await state();
      ok(
        "real chilli.exe --claude --split right: Claude split in C:\\Windows named cli-real",
        s.panes === 2 && s.kind === "claude" && s.name === "cli-real" && s.cwd.toLowerCase() === "c:\\windows",
        s,
      );
      await shot("1400-cli-split-right");
    } else if (phase === "clibad") {
      // after: chilli.exe --cwd C:\Windows --name cli-bad --split sideways
      await sleep(1500);
      const s = await state();
      ok(
        "real --split sideways: normal tab, with a message",
        !s.view &&
          s.name === "cli-bad" &&
          /--split takes right or down/.test(await ev("document.querySelector('#toast').textContent")),
        s,
      ); // the message hides after 4 s, its text stays: starting this script can take longer
    } else if (phase === "prep") {
      await reset("off");
      ok("reset", true);
    }
  } catch (e) {
    ok("no exception", false, e.message);
  }
  console.log(pass + " passed, " + fail + " failed");
  c.close();
  process.exit(fail ? 1 : 0);
})();
