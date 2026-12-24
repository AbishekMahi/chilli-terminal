// Folder links open the explorer, missing paths show a "Not found" card, wrapped links, Shift+click, and the logo and the Chilli
// theme on the page. Run by scripts/test-path-links.ps1.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { port } = require("./test-profile.js")("pathlinks");
const arg = (k, d) => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : d;
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0,
  finished = false;
// if the window goes away mid-run, node can drain and exit 0 without a summary: count that as a failure
process.on("exit", () => {
  if (!finished) {
    console.log("FAIL harness: the test ended early (window closed?) after " + pass + " passes");
    process.exitCode = 1;
  }
});
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log(
    (c ? "PASS " : "FAIL ") +
      n +
      (x !== undefined ? "  (" + (typeof x === "string" ? x : JSON.stringify(x)) + ")" : ""),
  );
};
const FX = arg("fx"),
  J = JSON.stringify;
const FOLDER = path.join(FX, "exports", "previews"),
  MISSING = path.join(FX, "exports", "tour-2027.csv");
const LONG = path.join(
  FX,
  "exports",
  "previews",
  "festival-season-2026-headliners-and-support-acts",
  "final-running-order",
);
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
  const shotDir = arg("shots");
  const shot = async n => {
    if (shotDir) {
      fs.mkdirSync(shotDir, { recursive: true });
      await c.shot(path.join(shotDir, n + ".png"));
      console.log("shot " + n);
    }
  };
  const width = async w => {
    await c.send("Emulation.setDeviceMetricsOverride", {
      width: w,
      height: w < 600 ? 820 : 860,
      deviceScaleFactor: 1,
      mobile: false,
    });
    await sleep(400);
    await ev("applyLayout();fitAll();true");
    await sleep(500);
  };
  const until = async (expr, ms) => {
    for (let t = 0; t < ms; t += 150) {
      if (await ev(expr)) return true;
      await sleep(150);
    }
    return false;
  };
  const noCannot = () => ev("!/Cannot open/.test(document.body.innerText)");
  // cell centre (page px) of character `idx` on buffer row `row` of the active terminal
  const cell = (row, idx) =>
    ev(`(()=>{const t=active.term,s=t.element.querySelector('.xterm-screen').getBoundingClientRect(),cw=s.width/t.cols,ch=s.height/t.rows,b=t.buffer.active;
    return {x:s.left+(${idx}+.5)*cw,y:s.top+(${row}-b.viewportY+.5)*ch}})()`);
  const click = async (p, mods) => {
    await c.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: p.x, y: p.y });
    await sleep(350);
    await c.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: p.x + 1, y: p.y });
    await sleep(250);
    await c.send("Input.dispatchMouseEvent", {
      type: "mousePressed",
      x: p.x + 1,
      y: p.y,
      button: "left",
      clickCount: 1,
      modifiers: mods || 0,
    });
    await sleep(60);
    await c.send("Input.dispatchMouseEvent", {
      type: "mouseReleased",
      x: p.x + 1,
      y: p.y,
      button: "left",
      clickCount: 1,
      modifiers: mods || 0,
    });
    await sleep(900);
  };
  // last buffer row whose text contains s (the echo output, below the command line)
  const findRow = s =>
    ev(
      `(()=>{const b=active.term.buffer.active;for(let i=b.length-1;i>=0;i--){const l=b.getLine(i);if(!l)continue;const x=l.translateToString(true).indexOf(${J(s)});if(x>=0)return{row:i,idx:x}}return null})()`,
    );
  const echo = async p => {
    await ev(`send(${J("echo " + p + "\r")});true`);
    await until(
      `(()=>{const b=active.term.buffer.active;let n=0;for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l&&l.translateToString(true).includes(${J(p.slice(-18))}))n++}return n>=2})()`,
      8000,
    );
    await sleep(300);
  };
  const reset = () => ev("closeView(true);EX.pin=null;showExp=false;applyLayout();true");
  try {
    await width(1400);
    // keep only the tab this test creates (tabs restored by the profile's session host can arrive later)
    await ev(`closeView&&closeView(true);newTab("shell",{cwd:${J(FX)}});window.__mine=tabs[tabs.length-1];true`);
    await sleep(3000);
    await ev("for(const t of tabs.slice())if(t!==window.__mine)closeTab(t);activate(window.__mine);true");
    await sleep(2500);
    ok("exactly one session, the test's own", await ev("tabs.length===1&&active===window.__mine"));
    // wait for the shell prompt before typing (a cold PowerShell start can take several seconds)
    ok(
      "shell prompt ready",
      await until(
        "(()=>{const b=active.term.buffer.active;for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l&&/^PS [A-Z]:\\\\/.test(l.translateToString(true)))return true}return false})()",
        30000,
      ),
    );
    ok(
      "helpers loaded (findPathLinks, resolveLinkPath, openFolder)",
      await ev(
        "typeof findPathLinks==='function'&&typeof resolveLinkPath==='function'&&typeof openFolder==='function'",
      ),
    );
    // Folder link, 1400
    await reset();
    await ev("active.term.clear();true");
    await echo(FOLDER);
    let at = await findRow(FOLDER);
    ok("folder path printed in the shell", !!at, at);
    if (at) {
      await click(await cell(at.row, at.idx + 8));
    }
    ok(
      "folder click: explorer shown and rooted at the folder",
      await until(`showExp&&!$('#exp').classList.contains('off')&&EX.root===${J(FOLDER)}`, 6000),
      await ev("({root:EX.root,showExp})"),
    );
    ok(
      "folder click: no viewer tab for the folder",
      await ev(`!V.tabs.includes(${J(FOLDER)})&&!$('#view').classList.contains('on')`),
      await ev("V.tabs"),
    );
    ok("folder click: no 'Cannot open' text anywhere", await noCannot());
    ok(
      "explorer lists the folder's files",
      await until("[...document.querySelectorAll('#eb .row .nm')].some(n=>n.textContent==='poster-draft.png')", 5000),
    );
    ok("explorer root row has the Back to the session folder button", await ev("!!document.querySelector('#exBack')"));
    await shot("folder-click-1400");
    await ev("document.querySelector('#exBack').click();true");
    await sleep(800);
    ok(
      "Back returns the explorer to the session folder",
      await until(`EX.root===${J(FX)}&&!EX.pin`, 4000),
      await ev("EX.root"),
    );
    // Folder via openFile (Files feed / Activity chips / palette / open: action all call openFile)
    await reset();
    await ev(`openFile(${J(FOLDER)});true`);
    ok(
      "openFile(folder) leaves the viewer and opens the folder view",
      (await until(`EX.root===${J(FOLDER)}&&!V.tabs.includes(${J(FOLDER)})`, 6000)) && (await noCannot()),
    );
    await reset();
    await ev(`run(${J("open:" + FOLDER)});true`);
    ok("open: action (CLI --action open:<folder>) opens the folder view", await until(`EX.root===${J(FOLDER)}`, 6000));
    // Missing path
    await reset();
    await ev("active.term.clear();true");
    await echo(MISSING);
    at = await findRow(MISSING);
    if (at) await click(await cell(at.row, at.idx + 6));
    ok(
      "missing path: Not found card in the viewer",
      await until(
        "!!document.querySelector('#vb .vmiss')&&/Not found/.test(document.querySelector('#vb .vmiss').textContent)",
        6000,
      ),
    );
    ok(
      "missing path: card shows the path, Copy path and Open parent folder",
      await ev(
        `(()=>{const c=document.querySelector('#vb .vmiss');return c.textContent.includes(${J(MISSING)})&&[...c.querySelectorAll('button')].map(b=>b.textContent).join('|')==='Copy path|Open parent folder'})()`,
      ),
    );
    ok(
      "missing path: said once, on the card, not in a toast too",
      await ev(`!$('#toast').classList.contains('on')||!/^Not found/.test($('#toast').textContent)`),
      await ev("$('#toast').textContent"),
    );
    ok("missing path: no 'Cannot open' text", await noCannot());
    ok("missing path: header shows only Close (error mode)", await ev("V.mode==='error'"));
    await shot("missing-1400");
    await ev(
      "[...document.querySelectorAll('#vb .vmiss button')].find(b=>b.textContent==='Open parent folder').click();true",
    );
    ok(
      "Open parent folder: explorer at the parent, missing tab closed",
      await until(`EX.root===${J(path.dirname(MISSING))}&&!V.tabs.includes(${J(MISSING)})`, 6000),
    );
    // Shift+click reveals (host message captured, Explorer is not actually opened)
    await reset();
    await ev("active.term.clear();true");
    await echo(FOLDER);
    const stub = await ev(
      '(()=>{try{const w=window.chrome.webview,o=w.postMessage;window.__rev=null;w.postMessage=function(s){if(String(s).includes(\'"t":"reveal"\')){window.__rev=s;return}return o.call(w,s)};window.__unstub=()=>{w.postMessage=o};return w.postMessage!==o}catch(e){return false}})()',
    );
    if (stub) {
      at = await findRow(FOLDER);
      await click(await cell(at.row, at.idx + 8), 8);
      ok(
        "Shift+click on a path sends reveal (Windows Explorer) and does not open the folder view",
        await ev(`!!window.__rev&&JSON.parse(window.__rev.slice(1)).path===${J(FOLDER)}&&!EX.pin`),
        await ev("window.__rev"),
      );
      await ev("window.__unstub();true");
    } else console.log("SKIP Shift+click: webview.postMessage could not be wrapped (unverified live)");
    // 400 px: folder link + a long wrapped folder path
    await reset();
    await width(400);
    await ev("showSide=false;applyLayout();active.term.clear();true");
    await sleep(500);
    await echo(LONG);
    // the echo OUTPUT row starts with the path (the prompt and the command line also contain a path: the session folder)
    at = await ev(
      `(()=>{const b=active.term.buffer.active;for(let i=b.length-1;i>=0;i--){const l=b.getLine(i);if(l&&!l.isWrapped&&l.translateToString(true).startsWith(${J(LONG.slice(0, 30))}))return{row:i,idx:0}}return null})()`,
    );
    const wrapped =
      at &&
      (await ev(
        `(()=>{const b=active.term.buffer.active,l=b.getLine(${at ? at.row : 0}+1);return !!l&&l.isWrapped})()`,
      ));
    ok("400 px: the long folder path wraps onto the next row", !!wrapped);
    if (wrapped) await click(await cell(at.row + 1, 3));
    ok(
      "400 px: clicking the wrapped part opens the explorer at the whole folder",
      await until(`EX.root===${J(LONG)}`, 6000),
      await ev("EX.root"),
    );
    ok("400 px: no 'Cannot open' text", await noCannot());
    await shot("folder-click-wrapped-400");
    await reset();
    await ev("showSide=false;applyLayout();active.term.clear();true");
    await echo(MISSING);
    at = await findRow(MISSING.slice(-20));
    await until("!$('#toast').classList.contains('on')", 10000); // the message of the last click can lie over the row
    if (at) await click(await cell(at.row, at.idx + 3));
    ok("400 px: the missing path is on the screen", !!at, await ev("screenLines(active).join('|').slice(-300)"));
    ok(
      "400 px: missing path card",
      await until("!!document.querySelector('#vb .vmiss')", 6000),
      await ev("[V.path,active.term.cols,document.activeElement.id]"),
    );
    await shot("missing-400");
    // Logo in the page
    await reset();
    await width(1400);
    ok(
      "title-bar mark uses the brand small art, no clipping radius",
      await ev(
        "(()=>{const b=document.querySelector('#title .brand');return /logo-small\\.svg$/.test(b.src)&&getComputedStyle(b).borderTopLeftRadius==='0px'&&b.naturalWidth>0})()",
      ),
    );
    ok(
      "status-bar mark uses the brand small art, no clipping radius",
      await ev(
        "(()=>{const b=$('#spark');return /logo-small\\.svg$/.test(b.src)&&getComputedStyle(b).borderTopLeftRadius==='0px'&&b.naturalWidth>0})()",
      ),
    );
    ok(
      "page favicon is the brand favicon",
      await ev("/favicon\\.svg$/.test(document.querySelector('link[rel=icon]').href)"),
    );
    await shot("logo-titlebar-1400");
    await ev("openHelp('about');true");
    await sleep(900);
    ok(
      "About (help panel) shows the new logo",
      await until(
        "(()=>{const i=document.querySelector('#help .habout img');return !!i&&/logo-256\\.png$/.test(i.src)&&i.naturalWidth===256})()",
        4000,
      ),
    );
    ok("help panel header shows the brand mark", await ev("!!document.querySelector('#help .hh img')"));
    await shot("logo-about-help-1400");
    await width(400);
    await ev("openHelp('about');true");
    await sleep(700);
    await shot("logo-about-help-400");
    await ev("window.closeOverlays&&closeOverlays();true");
    await width(1400);
    await ev("openSettings('about');true");
    await sleep(900);
    ok(
      "Settings > About shows the new logo",
      await ev("[...document.querySelectorAll('img')].some(i=>/logo-256\\.png$/.test(i.src)&&i.offsetWidth>0)"),
    );
    await shot("logo-settings-about-1400");
    await ev("window.closeOverlays&&closeOverlays();true");
    await sleep(300);
    await ev("HelpPanel.tour(true);true");
    await sleep(700);
    ok(
      "tour card shows the brand mark and keeps the step counter",
      await ev(
        "!!document.querySelector('#htour .htt img')&&document.querySelector('#htour .htt span').textContent.trim()==='1 / 6'",
      ),
    );
    await shot("logo-tour-1400");
    await ev("HelpPanel.endTour();true");
    // Chilli Brand theme
    ok(
      "theme 'chilli' exists with the brand tokens",
      await ev(
        "(()=>{const t=THEMES.chilli;return !!t&&t.background==='#0B0D12'&&t.foreground==='#F6F1E9'&&t.cursor==='#FF8A00'&&t.accent2==='#FF4D4D'})()",
      ),
    );
    ok("default theme is still 'warm'", await ev("DEFAULTS.theme==='warm'"));
    await ev("openSettings('appearance');true");
    await sleep(800);
    ok(
      "Settings > Appearance lists 'Chilli Brand'",
      await ev("[...document.querySelectorAll('.tcard .tn')].some(n=>n.textContent==='Chilli Brand')"),
    );
    await ev("window.closeOverlays&&closeOverlays();true");
    await ev("openPalette();true");
    await sleep(300);
    await ev(
      "(()=>{const i=document.querySelector('#pq')||document.querySelector('#pal input');if(i){i.value='Theme: chilli';i.dispatchEvent(new Event('input'))}return true})()",
    );
    await sleep(400);
    ok("palette offers the Chilli Brand theme", await ev("/Theme: Chilli Brand/.test(document.body.innerText)"));
    await ev("window.closeOverlays&&closeOverlays();true");
    await ev("themeName='chilli';applyConfig();showExp=true;showSide=true;applyLayout();true");
    await sleep(900);
    ok(
      "Chilli Brand theme applied: page background #0B0D12, accent #FF8A00",
      await ev(
        "getComputedStyle(document.documentElement).getPropertyValue('--bg').trim().toLowerCase()==='#0b0d12'&&getComputedStyle(document.documentElement).getPropertyValue('--accent').trim().toLowerCase()==='#ff8a00'",
      ),
    );
    await ev(`send(${J("cls; Get-ChildItem exports\r")});true`);
    await sleep(1500);
    await shot("theme-chilli-1400");
    await width(400);
    await ev("showSide=false;showExp=false;applyLayout();true");
    await sleep(600);
    await shot("theme-chilli-400");
    await ev("themeName=null;applyConfig();true");
    // Phone remote page: brand mark + favicon (served by this test window on 127.0.0.1 only)
    const RP = 47941,
      http = require("http");
    const get = p =>
      new Promise(res => {
        const r = http.get({ host: "127.0.0.1", port: RP, path: p, headers: { Host: "127.0.0.1:" + RP } }, s => {
          let b = "";
          s.on("data", d => (b += d));
          s.on("end", () => res({ status: s.statusCode, type: s.headers["content-type"] || "", body: b }));
        });
        r.on("error", () => res({ status: 0, type: "", body: "" }));
      });
    await ev(`(J({t:"remote",op:"setPass",p:"blue kettle 9"}),true)`); // phone access needs a password first
    await sleep(900);
    await ev(`(J({t:"remote",op:"start",mode:"server",port:${RP},host:"phone.example.com",ssh:"",minutes:60}),true)`);
    await sleep(900);
    let r = await get("/");
    ok(
      "phone page: header mark is the brand favicon and the page links it as icon",
      r.status === 200 &&
        /<img id="logo" class="logo" src="favicon\.svg"/.test(r.body) &&
        /<link rel="icon" href="favicon\.svg" \/>/.test(r.body),
      r.status,
    );
    r = await get("/favicon.svg");
    ok(
      "phone page: /favicon.svg served as image/svg+xml",
      r.status === 200 && /image\/svg\+xml/.test(r.type) && /<svg/.test(r.body),
      r.status + " " + r.type,
    );
    if (shotDir) {
      const edge = [
        "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
        "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe",
      ].find(f => fs.existsSync(f));
      const ud = path.join(require("os").tmpdir(), "chilli-test-edge-phone");
      if (edge) {
        require("child_process").spawnSync(
          edge,
          [
            "--headless=new",
            "--disable-gpu",
            "--user-data-dir=" + ud,
            "--window-size=400,640",
            "--screenshot=" + path.resolve(shotDir, "phone-page-400.png"),
            "http://127.0.0.1:" + RP + "/",
          ],
          { windowsHide: true, timeout: 30000 },
        );
        console.log("shot phone-page-400");
      }
    }
    await ev(`(J({t:"remote",op:"stop"}),true)`);
    await sleep(400);
    // (no zero-session step: closing the last tab closes the window, so that state is not reachable from here;
    //  pinned() in app.js also holds a folder pin while no session is active)
  } catch (e) {
    fail++;
    console.log("FAIL exception: " + e.message);
  }
  await c.send("Emulation.clearDeviceMetricsOverride");
  c.close();
  finished = true;
  console.log(pass + " passed, " + fail + " failed");
  process.exit(fail ? 1 : 0);
})();
