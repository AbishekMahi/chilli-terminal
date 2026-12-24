// Viewer header buttons per mode, the layout of header and Activity at 400 and 1400 px, closing viewer tabs. Run by
// scripts/test-viewer-header.ps1. Checks what is drawn (computed display and size), because .ib{display:grid} can beat [hidden].
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { port } = require("./test-profile.js")("viewerheader");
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
const FX = arg("fx");
const F = n => path.join(FX, n);
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
  const shotDir = arg("shots");
  const shot = async n => {
    if (shotDir) {
      fs.mkdirSync(shotDir, { recursive: true });
      await c.shot(path.join(shotDir, n + ".png"));
    }
  };
  // w: emulated page width. Panels hidden so the viewer gets its normal share next to the terminal (like the user's screenshot).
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
      "showSide=false;showExp=false;applyLayout();if($('#view').classList.contains('on'))fitView();fitAll();true",
    );
    await sleep(600);
  };
  const until = async (expr, ms) => {
    for (let t = 0; t < ms; t += 150) {
      if (await ev(expr)) return true;
      await sleep(150);
    }
    return false;
  };
  const shown = () =>
    ev(
      "['vEdit','vExt','vMore','vX'].filter(id=>{const e=document.getElementById(id);return e&&getComputedStyle(e).display!=='none'&&e.getBoundingClientRect().width>0}).join(',')",
    );
  const open = async (p, mode) => {
    await ev(`openFile(${JSON.stringify(p)});true`);
    return until(
      `V.path===${JSON.stringify(p)}&&V.mode&&V.mode!=="loading"` + (mode ? `&&V.mode===${JSON.stringify(mode)}` : ""),
      8000,
    );
  };
  const tabs = () => ev("V.tabs.slice()");
  try {
    await ev(
      `closeView&&closeView(true);window.Panes&&Panes.views().forEach(v=>Panes.dissolve(v));window.__old=tabs.slice();newTab("claude",{cwd:${JSON.stringify(FX)}});true`,
    );
    await sleep(800);
    await ev("for(const t of window.__old)closeTab(t);activate(tabs[tabs.length-1]);true");
    await sleep(2500);
    ok("ViewHdr module loaded", await ev("!!window.ViewHdr&&typeof applyHeader==='function'"));
    ok(
      "header has exactly one Close and it means 'Close all tabs'",
      await ev("$('#vX').getAttribute('aria-label')==='Close all tabs'&&/Close all tabs/.test($('#vX').title)"),
    );
    // every header button has a tooltip and an accessible name
    ok(
      "every header button has a tooltip and aria-label",
      await ev(
        "['vEdit','vExt','vMore','vX'].every(id=>{const e=$('#'+id);return e.title&&e.getAttribute('aria-label')})",
      ),
    );
    // ---- matrix, live, at 1400
    await width(1400);
    await ev("closeView(true);true");
    const cases = [
      ["notes.txt", "text", "vEdit,vExt,vMore,vX"],
      ["README.md", "markdown", "vEdit,vExt,vMore,vX"],
      ["tour-2026.csv", "table", "vEdit,vExt,vMore,vX"],
      ["deploy.ps1", "script", "vEdit,vExt,vMore,vX"],
      ["cover.png", "image", "vExt,vMore,vX"],
      ["setlist.pdf", "pdf", "vExt,vMore,vX"],
      ["latin1.txt", "text-readonly", "vExt,vMore,vX"],
      ["installer.exe", "program", "vMore,vX"],
      ["missing-file.txt", "error", "vX"],
    ];
    for (const [f, mode, want] of cases) {
      const got = await open(F(f));
      const m = await ev("V.mode"),
        s = await shown();
      ok(`${f}: mode ${mode}, header ${want}`, got && m === mode && s === want, { mode: m, shown: s });
      if (["notes.txt", "README.md", "tour-2026.csv", "cover.png", "setlist.pdf"].includes(f))
        await shot("after-" + mode + "-1400");
    }
    await open(F("deploy.ps1"));
    ok(
      "script: Open externally tooltip says scripts are never run",
      await ev("/never run/.test($('#vExt').title)&&!!document.querySelector('#vb .vn.script')"),
    );
    await open(F("notes.txt"));
    ok("plain file: Open externally tooltip has no script warning", await ev("!/never run/.test($('#vExt').title)"));
    ok(
      "title shows the real name, full path in the tooltip",
      await (async () => {
        await open(F("notes.txt"));
        return ev(`$('#vt').firstChild.textContent==="notes.txt"&&$('#vt').title===${JSON.stringify(F("notes.txt"))}`);
      })(),
    );
    await ev("$('#vEdit').click();true");
    await until("V.mode==='editor'", 6000);
    ok(
      "editor: pencil shown and 'on' (Done)",
      await ev("V.mode==='editor'&&$('#vEdit').classList.contains('on')&&/Done/.test($('#vEdit').title)"),
      await shown(),
    );
    await ev("$('#vEdit').click();true");
    await until("V.mode==='text'", 6000);
    await ev("store.set('act.view','log');openFile(window.ACTP);true"); // the list, not Terminals
    await until("!!document.querySelector('#act .actchip')&&V.mode==='activity'", 8000);
    await sleep(1200);
    ok("Activity: only Close in the header", (await shown()) === "vX", await shown());
    await shot("after-activity-1400");
    ok(
      "Activity 1400: header and chips not clipped",
      await ev(
        "(()=>{const h=$('#vh'),c=document.querySelector('#act .actchips');return h.scrollWidth<=h.clientWidth+1&&c.scrollWidth<=c.clientWidth+1})()",
      ),
    );
    // the user's screenshot: a ~515 px viewer pane in a 1400 px window
    await ev("document.documentElement.style.setProperty('--vw','515px');fitAll();true");
    await sleep(700);
    const l515 = await ev(
      "(()=>{const H=document.querySelector('#act .acth').getBoundingClientRect(),cs=[...document.querySelectorAll('#act .actchip')].map(x=>x.getBoundingClientRect()),c=document.querySelector('#act .actchips'),n=document.querySelector('#act .actcount'),h=$('#vh');return{w:Math.round($('#view').getBoundingClientRect().width),chipsIn:cs.every(r=>r.left>=H.left-1&&r.right<=H.right+1&&r.width>0),noScroll:c.scrollWidth<=c.clientWidth+1,count:n.scrollWidth<=n.clientWidth+1&&n.getBoundingClientRect().right<=H.right+1,hdr:h.scrollWidth<=h.clientWidth+1}})()",
    );
    ok(
      "Activity at a 515 px pane: chips, counts and header all fit",
      l515.chipsIn && l515.noScroll && l515.count && l515.hdr && Math.abs(l515.w - 515) < 40,
      l515,
    );
    await shot("after-activity-515");
    await ev("fitView();true");
    await sleep(500);
    await ev("openFile(CHATP);true");
    await until("V.mode==='files'", 4000);
    ok("Files in this session: only Close in the header", (await shown()) === "vX", await shown());
    await shot("after-files-1400");
    // ---- 400 px
    await width(400);
    for (const [f, mode] of [
      ["notes.txt", "text"],
      ["README.md", "markdown"],
    ]) {
      await open(F(f));
      await shot("after-" + mode + "-400");
    }
    ok(
      "400: header not overflowing on a file (title ellipsised, buttons in view)",
      await ev(
        "(()=>{const h=$('#vh'),r=h.getBoundingClientRect(),x=$('#vX').getBoundingClientRect();return h.scrollWidth<=h.clientWidth+1&&x.right<=r.right+1})()",
      ),
    );
    await ev("openFile(window.ACTP);true");
    await until("V.mode==='activity'&&!!document.querySelector('#act .actchip')", 8000);
    await sleep(1000);
    const lay = await ev(
      "(()=>{const H=document.querySelector('#act .acth').getBoundingClientRect(),cs=[...document.querySelectorAll('#act .actchip')].map(x=>x.getBoundingClientRect()),c=document.querySelector('#act .actchips'),n=document.querySelector('#act .actcount');return{chipsIn:cs.every(r=>r.left>=H.left-1&&r.right<=H.right+1&&r.width>0),noScroll:c.scrollWidth<=c.clientWidth+1,countIn:n.getBoundingClientRect().right<=H.right+1,count:n.scrollWidth<=n.clientWidth+1}})()",
    );
    ok(
      "Activity 400: every chip fully visible, nothing clipped, counts line fits",
      lay.chipsIn && lay.noScroll && lay.countIn && lay.count,
      lay,
    );
    await shot("after-activity-400");
    await ev("openFile(CHATP);true");
    await until("V.mode==='files'", 4000);
    await shot("after-files-400");
    for (const [f, mode] of [
      ["tour-2026.csv", "table"],
      ["cover.png", "image"],
      ["setlist.pdf", "pdf"],
    ]) {
      await open(F(f));
      await shot("after-" + mode + "-400");
    }
    // ---- tabs
    await width(1400);
    await ev("closeView(true);true");
    await open(F("notes.txt"));
    await open(F("README.md"));
    await shot("after-two-tabs-1400");
    ok(
      "two tabs open; each tab x is a button named 'Close tab <name>'",
      await ev(
        "(()=>{const b=[...document.querySelectorAll('#vtabs .vtab button.vtx')];return V.tabs.length===2&&b.length===2&&b[1].getAttribute('aria-label')==='Close tab README.md'})()",
      ),
    );
    await ev("document.querySelectorAll('#vtabs .vtab button.vtx')[1].click();true");
    await sleep(400);
    ok(
      "tab x closes only that tab",
      JSON.stringify(await tabs()) === JSON.stringify([F("notes.txt")]) &&
        (await ev("$('#view').classList.contains('on')")),
    );
    await shot("after-closed-one-1400");
    await open(F("README.md"));
    await open(F("tour-2026.csv"));
    await ev(
      "document.querySelectorAll('#vtabs .vtab')[0].dispatchEvent(new MouseEvent('auxclick',{button:1,bubbles:true}));true",
    );
    await sleep(400);
    ok(
      "middle click closes that tab",
      JSON.stringify(await tabs()) === JSON.stringify([F("README.md"), F("tour-2026.csv")]),
    );
    await ev("openFile(window.ACTP);openFile(CHATP);true");
    await sleep(500);
    await width(400);
    ok(
      "400: tab strip scrolls with the mouse wheel when tabs overflow",
      await ev(
        "(()=>{const b=$('#vtabs');b.scrollLeft=0;b.dispatchEvent(new WheelEvent('wheel',{deltaY:120,bubbles:true,cancelable:true}));return b.scrollWidth>b.clientWidth&&b.scrollLeft>0})()",
      ),
    );
    await width(1400);
    ok("Activity and Files count as tabs", (await tabs()).length === 4);
    await ev(
      "(()=>{const t=[...document.querySelectorAll('#vtabs .vtab')].find(x=>x.querySelector('span').textContent==='Activity');t.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,clientX:300,clientY:120}));return true})()",
    );
    await sleep(300);
    const menu = await ev("[...document.querySelectorAll('#menu.on > div')].map(d=>d.textContent).filter(Boolean)");
    ok(
      "panel tab menu: Close / Close other tabs / Close all tabs, no file items",
      JSON.stringify(menu) === JSON.stringify(["Close tab", "Close other tabs", "Close all tabs"]),
      menu,
    );
    await ev("[...document.querySelectorAll('#menu > div')].find(d=>d.textContent==='Close other tabs').click();true");
    await sleep(500);
    ok(
      "Close other tabs keeps only that tab",
      JSON.stringify(await tabs()) === JSON.stringify([await ev("window.ACTP")]),
    );
    await open(F("notes.txt"));
    await ev(
      "document.querySelectorAll('#vtabs .vtab')[1].dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,clientX:300,clientY:120}));true",
    );
    await sleep(300);
    const fmenu = await ev("[...document.querySelectorAll('#menu.on > div')].map(d=>d.textContent).filter(Boolean)");
    ok(
      "file tab menu: close items first, then the file items",
      fmenu[0] === "Close tab" && fmenu[2] === "Close all tabs" && fmenu.includes("Show in Windows Explorer"),
      fmenu,
    );
    await ev("closeOverlays();true");
    // Ctrl+W: focus in the viewer closes the active viewer tab; in the terminal it is left alone (delete-word)
    await ev("document.querySelector('#vtabs .vtab.on button.vtx').focus();true");
    await c.send("Input.dispatchKeyEvent", {
      type: "rawKeyDown",
      key: "w",
      code: "KeyW",
      windowsVirtualKeyCode: 87,
      modifiers: 2,
    });
    await c.send("Input.dispatchKeyEvent", {
      type: "keyUp",
      key: "w",
      code: "KeyW",
      windowsVirtualKeyCode: 87,
      modifiers: 2,
    });
    await sleep(400);
    ok(
      "Ctrl+W in the viewer closes the active viewer tab",
      JSON.stringify(await tabs()) === JSON.stringify([await ev("window.ACTP")]),
    );
    await ev("window.__d=[];window.__h=active.term.onData(x=>__d.push(x));active.term.focus();true");
    await c.send("Input.dispatchKeyEvent", {
      type: "rawKeyDown",
      key: "w",
      code: "KeyW",
      windowsVirtualKeyCode: 87,
      modifiers: 2,
    });
    await c.send("Input.dispatchKeyEvent", {
      type: "keyUp",
      key: "w",
      code: "KeyW",
      windowsVirtualKeyCode: 87,
      modifiers: 2,
    });
    await sleep(400);
    const sent = await ev("(()=>{const r=__d.includes('\\x17');__h.dispose();return r})()");
    ok(
      "Ctrl+W in the terminal does not touch the viewer and reaches the terminal as ^W (delete word)",
      (await tabs()).length === 1 && (await ev("$('#view').classList.contains('on')")) && sent,
      { sent },
    );
    // last tab closed -> viewer closes
    await ev(
      "document.querySelector('#vtabs .vtab button.vtx')?document.querySelector('#vtabs .vtab button.vtx').click():closeFile(V.path);true",
    );
    await sleep(400);
    ok("closing the last tab closes the viewer", await ev("!$('#view').classList.contains('on')&&V.tabs.length===0"));
    // header X closes all, with dirty confirmation covering every tab
    await open(F("notes.txt"));
    await open(F("README.md"));
    await ev("openFile(window.ACTP);true");
    await sleep(400);
    await ev(`editFile(${JSON.stringify(F("notes.txt"))});true`);
    await until("V.mode==='editor'&&!!document.querySelector('#vb textarea.edta')", 6000);
    await ev(
      "(()=>{const t=document.querySelector('#vb textarea.edta');t.value=t.value+'\\n- added a line';t.dispatchEvent(new Event('input'));return true})()",
    );
    await sleep(300);
    ok("tab shows unsaved state", await ev(`Edit.isDirty(${JSON.stringify(F("notes.txt"))})`));
    await ev("$('#vX').click();true");
    await sleep(300);
    const dlg = await ev(
      "(()=>{const d=$('#cfm');return d?{t:d.querySelector('p').textContent,b:[...d.querySelectorAll('button')].map(x=>x.textContent)}:null})()",
    );
    ok(
      "header X with unsaved edits asks first (Cancel / Don't save / Save)",
      !!dlg && dlg.b.join("|") === "Cancel|Don't save|Save",
      dlg,
    );
    await shot("after-close-all-confirm-1400");
    await ev("[...$('#cfm').querySelectorAll('button')].find(b=>b.textContent==='Cancel').click();true");
    await sleep(300);
    ok("Cancel keeps every tab open", (await tabs()).length === 3 && (await ev("$('#view').classList.contains('on')")));
    await ev(`closeFile(${JSON.stringify(F("README.md"))});true`);
    await sleep(300);
    ok("closing a clean tab does not ask", !(await ev("!!$('#cfm')")) && (await tabs()).length === 2);
    await ev(`closeFile(${JSON.stringify(F("notes.txt"))});true`);
    await sleep(300);
    const dlg1 = await ev("(()=>{const d=$('#cfm');return d?d.querySelector('p').textContent:null})()");
    ok(
      "closing the dirty tab asks about that one file only",
      !!dlg1 && /notes\.txt/.test(dlg1) && !/README/.test(dlg1),
      dlg1,
    );
    await ev("[...$('#cfm').querySelectorAll('button')].find(b=>b.textContent==='Cancel').click();true");
    await sleep(200);
    await ev("$('#vX').click();true");
    await sleep(300);
    await ev("[...$('#cfm').querySelectorAll('button')].find(b=>b.textContent===\"Don't save\").click();true");
    await sleep(500);
    ok(
      "Don't save closes all tabs and the viewer",
      await ev("!$('#view').classList.contains('on')&&V.tabs.length===0"),
    );
    await shot("after-closed-all-1400");
    await width(0);
  } catch (e) {
    ok("smoke ran without errors", false, e.message);
  } finally {
    c.close();
    console.log(`\n${pass} passed, ${fail} failed`);
    process.exit(fail ? 1 : 0);
  }
})();
