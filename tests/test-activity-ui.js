// The Activity view, filled by a stand-in Claude (tests/fake-claude.js). Run by scripts/test-activity.ps1.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { port } = require("./test-profile.js")("activity");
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
const FX = arg("fx"),
  PROJ = arg("projects");
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true }); // polls run only while the window has focus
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
  const calls = () =>
    ev(
      "(window.Activity&&active&&Activity._state.get(active.id))?Activity._state.get(active.id).model.entries.length:0",
    );
  try {
    ok(
      "module not loaded before first open (no cost when unused)",
      await ev("!window.Activity&&!window.ActivityModel&&!document.querySelector('link[href=\"activity.css\"]')"),
    );
    // open the fake Claude tab first, then close the rest (closing the last tab would close the window)
    await ev(
      `closeView&&closeView(true);window.Panes&&Panes.views().forEach(v=>Panes.dissolve(v));window.__old=tabs.slice();newTab("claude",{cwd:${JSON.stringify(FX)}});true`,
    );
    await sleep(800);
    await ev("for(const t of window.__old)closeTab(t);activate(tabs[tabs.length-1]);true");
    await sleep(2500);
    ok("Activity chip shown for a Claude tab", await ev("!document.querySelector('#cAct').classList.contains('none')"));
    await ev("run('activity');true");
    ok(
      "view opens on Terminals (shortcut action), module loaded lazily",
      await until("!!window.Activity&&!!document.querySelector('#vb.actt')&&!document.querySelector('#act')", 6000),
    );
    await ev("Activity.view('log');true");
    ok("the list of all activity opens", await until("!!document.querySelector('#act')", 6000));
    ok("palette has 'Activity'", await ev("items().some(i=>i.label==='Activity'&&i.hint==='ctrl+shift+a')"));
    ok(
      "viewer tab labelled Activity, edit/external/more hidden",
      await ev(
        "[...document.querySelectorAll('#vtabs .vtab span')].some(s=>s.textContent==='Activity')&&$('#vEdit').hidden&&$('#vExt').hidden&&$('#vMore').hidden",
      ),
    );
    // live: entries appear while the fake Claude writes
    const n1 = await calls();
    await sleep(2500);
    const n2 = await calls();
    ok("entries appear live", n2 > n1 && n2 > 0, [n1, n2]);
    await shot("activity-live-1400");
    ok(
      "permission prompt highlighted on the pending call",
      await until("!!document.querySelector('#act .actrow.ask .actask')", 30000),
    );
    // a step is one line; a click on it shows the command and its output
    await ev("document.querySelector('#act .actrow.ask .actrh').click();true");
    await sleep(200);
    ok(
      "pending call is the git push",
      await ev(
        "(document.querySelector('#act .actrow.ask .actcmd')||{}).textContent==='git push origin fix/setlist-export'",
      ),
    );
    await shot("activity-ask-1400");
    fs.writeFileSync(path.join(PROJ, FX.replace(/[^A-Za-z0-9]/g, "-"), "fake.go"), "");
    ok(
      "all calls in (12 + inline sidechain + env + big + push)",
      await until(
        "Activity._state.get(active.id).model.entries.length>=17&&!document.querySelector('#act .actrow.ask')",
        30000,
      ),
      await calls(),
    );
    const st = await ev(
      `(()=>{const m=Activity._state.get(active.id).model,E=id=>m.byId.get(id);return{fail:E("toolu_05").state,exit:E("toolu_05").exit,push:E("toolu_wait").state,big:E("toolu_big").cut}})()`,
    );
    ok("failed test run: error, exit 1", st.fail === "err" && st.exit === 1, st);
    ok("approved push finished ok", st.push === "ok", st);
    ok("big output capped with a note", st.big === true);
    await ev("Activity._ui.follow=true;Activity.render();true");
    await sleep(300);
    const dom = await ev(
      "(()=>{const r=[...document.querySelectorAll('#act .actrow')];return{n:r.length,html:document.querySelector('#act').innerHTML.includes('<img')||document.querySelector('#act').innerHTML.includes('\\u001b')}})()",
    );
    ok("rows rendered, no raw escapes or html from the transcript", dom.n > 0 && !dom.html, dom);
    // secrets hidden by default, reveal toggle
    const tok = "Zx9Kq2Lm4Np6Rs8Tu0Vw1Xy3Za5Bc7De9Fg";
    await ev("Activity._ui.follow=false;Activity._ui.open.add('toolu_env');Activity.preset('all');true");
    await ev(`(()=>{const q=$('#act .actq');q.value='GITHUB';q.dispatchEvent(new Event('input'));return true})()`);
    await sleep(300);
    ok(
      "token masked in the view",
      await ev(
        `!document.querySelector('#act').textContent.includes(${JSON.stringify(tok)})&&document.querySelector('#act').textContent.includes('ghp_\\u2022')`,
      ),
    );
    ok(
      "search does not find the hidden token",
      await ev(
        `(()=>{const q=$('#act .actq');q.value=${JSON.stringify(tok.slice(0, 12))};q.dispatchEvent(new Event('input'));return document.querySelectorAll('#act .actrows > .actrow').length===0})()`,
      ),
    );
    await ev(
      `(()=>{const q=$('#act .actq');q.value='GITHUB';q.dispatchEvent(new Event('input'));const cb=$('#act .actrev input');cb.click();return true})()`,
    );
    await sleep(300);
    ok("reveal shows it", await ev(`document.querySelector('#act').textContent.includes(${JSON.stringify(tok)})`));
    await ev(
      `(()=>{$('#act .actrev input').click();const q=$('#act .actq');q.value='';q.dispatchEvent(new Event('input'));return true})()`,
    );
    await sleep(300);
    // filters
    await ev("Activity.preset('err');true");
    await sleep(200);
    ok(
      "errors chip: only failed calls",
      await ev(
        "(()=>{const r=[...document.querySelectorAll('#act .actrows > .actrow')];return r.length===2&&r.every(x=>x.classList.contains('s-err'))})()",
      ),
      await rows(),
    );
    await ev("Activity.preset('cmd');true");
    await sleep(200);
    ok(
      "commands chip: only commands",
      await ev(
        "(()=>{const r=[...document.querySelectorAll('#act .actrows > .actrow')];return r.length>=6&&r.every(x=>x.classList.contains('k-cmd'))})()",
      ),
      await rows(),
    );
    await ev(
      `(()=>{Activity.preset('all');const q=$('#act .actq');q.value='northern lights';q.dispatchEvent(new Event('input'));return true})()`,
    );
    await sleep(300);
    ok("text search over output", (await rows()) >= 1);
    await ev(`(()=>{const q=$('#act .actq');q.value='';q.dispatchEvent(new Event('input'));return true})()`);
    await sleep(300);
    // sub-agent and background output
    await ev(
      `(()=>{const r=document.querySelector('#act .actrow[data-id="toolu_09"]');if(!r){Activity._ui.open.add("toolu_09");Activity.render();return true}const b=[...r.querySelectorAll('.actbtn')].find(x=>/sub-agent/.test(x.textContent));if(b)b.click();else{Activity._ui.open.add("toolu_09");Activity.render()}return true})()`,
    );
    ok(
      "sub-agent activity shows its own calls",
      await until(
        `(()=>{const s=Activity._state.get(active.id).subs.get("a1b2c3d4e5f60718");return!!s&&s.model.entries.length===2})()`,
        8000,
      ),
    );
    await ev(`Activity._ui.open.add("toolu_08");Activity.render();true`);
    ok(
      "background command: output so far read from its .output file",
      await until(
        `(()=>{const b=[...Activity._state.get(active.id).bg.values()][0];return!!b&&b.ok&&/VITE v6/.test(b.text)})()`,
        8000,
      ),
    );
    // file link opens the viewer (path guard), Activity stays as a viewer tab
    const f = path.join(FX, "src", "export.ts");
    fs.mkdirSync(path.dirname(f), { recursive: true });
    fs.writeFileSync(f, "export function toCsv(rows) {\n  return rows.map(r => r.map(quote).join(','));\n}\n");
    await ev(
      `(()=>{Activity._ui.follow=false;const q=$('#act .actq');q.value='export.ts';q.dispatchEvent(new Event('input'));return true})()`,
    );
    await sleep(300);
    await ev(`(()=>{const a=document.querySelector('#act .actpath.link');if(a)a.click();return!!a})()`);
    ok(
      "clicking a path opens it in the viewer",
      await until(`V.path===${JSON.stringify(f)}`, 4000),
      await ev("V.path"),
    );
    ok("Activity kept as a viewer tab", await ev("V.tabs.includes(ACTP)"));
    await ev("openFile(ACTP);true");
    await sleep(600);
    await ev(`(()=>{const q=$('#act .actq');q.value='';q.dispatchEvent(new Event('input'));return true})()`);
    await sleep(300);
    // copy / new shell (nothing is run)
    const before = await ev("tabs.length");
    await ev("Activity._ui.follow=false;Activity.preset('cmd');$('#vb').scrollTop=0;Activity.render();true");
    await sleep(300);
    await shot("activity-commands-1400");
    await ev("document.querySelector('#act .actrow.k-cmd:not(:has(.acta)) .actrh').click();true");
    await sleep(200);
    await ev(
      `(()=>{const r=document.querySelector('#act .actrow.k-cmd:has(.acta)');const b=[...r.querySelectorAll('.actbtn')].find(x=>/Copy and open a shell/.test(x.textContent));b.click();return true})()`,
    );
    ok(
      "'Shell here + copy' opens a shell tab in the folder",
      await until(`tabs.length===${before + 1}&&active.kind==='shell'`, 4000),
    );
    await sleep(1500);
    ok(
      "activity view follows the focused session (shell: hint shown)",
      await ev("V.path===ACTP&&/shell/i.test((document.querySelector('#act .actnote')||{}).textContent||'')"),
    );
    ok(
      "the new shell did not run the command (no git output in it)",
      await ev(
        "(()=>{const b=active.term.buffer.active;let s='';for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l)s+=l.translateToString(true)+'\\n'}return!/M src\\/export|fatal:/.test(s)})()",
      ),
    );
    const claude = await ev("tabs.find(t=>t.kind==='claude').id");
    await ev(`activate(byId[${claude}]);Activity.preset('all');true`);
    await sleep(800);
    ok("switching back shows the Claude log again", (await ev("V.path===ACTP")) && (await rows()) > 0);
    // split pane: follows the focused pane
    await ev("withPanes(p=>p.split('right','shell'));true");
    await sleep(2500); // run('splitRight') on a Claude pane asks Claude/shell first
    const inSplit = await ev("!!active.view");
    ok("split right made", inSplit);
    ok("split: new pane focused, activity follows it", await ev("V.path===ACTP&&active.kind==='shell'"));
    await ev(`activate(byId[${claude}]);true`);
    await sleep(800);
    ok("split: Claude pane focused, its log shown", (await ev("V.path===ACTP")) && (await rows()) > 0);
    await shot("activity-split-1400");
    await ev("window.Panes&&Panes.views().forEach(v=>Panes.dissolve(v));true");
    await sleep(800);
    await ev(`activate(byId[${claude}]);true`);
    await sleep(500);
    // top strip
    await ev("setTabPosition('top');true");
    await sleep(800);
    ok("top tab strip: view still there", await ev("V.path===ACTP&&!!document.querySelector('#act')"));
    await shot("activity-topstrip-1400");
    await ev("setTabPosition('left');true");
    await sleep(600);
    // ~1400 and ~400 px
    await ev("Activity._ui.follow=true;Activity.render();true");
    await sleep(400);
    await shot("activity-1400");
    await width(400);
    await ev("Activity._ui.follow=true;Activity.render();true");
    await sleep(500);
    ok(
      "~400 px: view fills the width, no horizontal overflow",
      await ev("(()=>{const b=$('#vb');return b.clientWidth>=360&&b.scrollWidth<=b.clientWidth+2})()"),
      await ev("[$('#vb').clientWidth,$('#vb').scrollWidth]"),
    );
    await shot("activity-400");
    await ev("Activity.preset('err');true");
    await sleep(400);
    await shot("activity-400-errors");
    await ev("Activity.preset('all');true");
    await width(0);
    // bulk: virtual list keeps the DOM small
    await until("Activity._state.get(active.id).model.entries.length>=600", 15000);
    await ev("Activity._ui.follow=true;Activity.render();true");
    await sleep(500);
    const v = await ev(
      "({calls:Activity._state.get(active.id).model.entries.length,dom:document.querySelectorAll('#act .actrows > .actrow').length})",
    );
    ok("virtual list: many calls, few rows in the DOM", v.calls >= 600 && v.dom < 80, v);
    await ev("$('#vb').scrollTop=0;true");
    await sleep(400);
    ok(
      "scrolling up pauses auto-follow and shows 'Jump to latest'",
      await ev("!Activity._ui.follow&&getComputedStyle(document.querySelector('#act .actjump')).display!=='none'"),
    );
    await ev("document.querySelector('#act .actjump').click();true");
    await sleep(400);
    ok("'Jump to latest' resumes following", await ev("Activity._ui.follow"));
    // closing stops all work
    // the real keystroke, with the terminal focused (xterm's key handler runs first)
    ok("Ctrl+Shift+A is mapped to the view", await ev("KEYMAP['ctrl+shift+a']==='activity'"));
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
    await sleep(600);
    ok("Ctrl+Shift+A pressed in the terminal closes the view", await ev("V.path!==ACTP"));
    ok(
      "closing the view stops polling (zero cost when off)",
      await ev("V.path!==ACTP&&!Activity._ui.mounted&&Activity._ui.timer===0"),
    );
  } catch (e) {
    ok("smoke ran without exceptions", false, e.message);
  }
  console.log(pass + "/" + (pass + fail) + " passed");
  c.close();
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e);
  process.exit(1);
});
