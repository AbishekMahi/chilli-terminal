// Settings, menus and panels on the running page, at several widths. Run by scripts/test-interface.ps1.
"use strict";
const { connect } = require("./cdp.js");
const arg = k => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : "";
};
const { port } = require("./test-profile.js")("interface");
if (!process.env.CHILLI_GUARD_EXE) {
  console.error("refusing: run through scripts/test-interface.ps1");
  process.exit(2);
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, v, d) => {
  if (v) {
    pass++;
    console.log("ok   " + n);
  } else {
    fail++;
    console.log("FAIL " + n + (d !== undefined ? "  " + JSON.stringify(d).slice(0, 700) : ""));
  }
};
(async () => {
  const c = await connect(port),
    ev = s => c.evaluate(s),
    D = JSON.stringify(arg("demo") + "\\");
  if (!(await ev("String(CFG.claude&&CFG.claude.command).includes('fake-claude.js')"))) {
    console.error("refusing: not the clean-up test profile");
    process.exit(2);
  }
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
  const width = async (w, h = 900) => {
    await c.send("Emulation.setDeviceMetricsOverride", { width: w, height: h, deviceScaleFactor: 1, mobile: false });
    await sleep(500);
  };
  const K = {
    Enter: 13,
    Escape: 27,
    ArrowDown: 40,
    ArrowUp: 38,
    Tab: 9,
    F2: 113,
    Delete: 46,
    Home: 36,
    End: 35,
    ArrowRight: 39,
  };
  const key = async (k, mod = 0) => {
    for (const type of ["rawKeyDown", "keyUp"])
      await c.send("Input.dispatchKeyEvent", {
        type,
        key: k,
        code: k,
        windowsVirtualKeyCode: K[k] || k.toUpperCase().charCodeAt(0),
        modifiers: mod,
      });
    await sleep(120);
  };
  const mouse = async (x, y, type = "mouseMoved") => {
    await c.send("Input.dispatchMouseEvent", {
      type,
      x,
      y,
      button: type === "mouseMoved" ? "none" : "left",
      clickCount: type === "mouseMoved" ? 0 : 1,
    });
  };
  const at = q =>
    ev(
      `(()=>{const r=document.querySelector(${JSON.stringify(q)}).getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2]})()`,
    );
  await width(1440);
  await ev(
    `(()=>{for(const [k,n] of [['claude','Fix the checkout total'],['shell','Dev server']])newTab(k,{cwd:${D}.slice(0,-1),name:n,hard:true,background:true});showSide=true;showExp=true;applyLayout();return true})()`,
  );
  await sleep(5000);
  await ev("activate(tabs[1]);true");
  await sleep(800);
  const T = "[...document.querySelectorAll('.ct .a span')].map(x=>x.textContent)";
  // 1. every control on every screen has a name
  const NAMELESS = `(()=>{const r=[];for(const b of document.querySelectorAll('button,[role=button],a[href],input,select,textarea')){if(!b.getClientRects().length||b.closest('.term'))continue;
    const n=(b.getAttribute('aria-label')||b.title||(b.labels&&b.labels[0]&&b.labels[0].textContent)||(b.closest('label')||{}).textContent||(b.matches('input,textarea')?b.placeholder:b.textContent)||'').trim();if(!/[A-Za-z0-9]{2,}/.test(n)&&!/^[0-9.%]+$/.test(n))r.push((b.id||b.className||b.tagName)+' in '+((b.parentElement||{}).id||(b.parentElement||{}).className))}return [...new Set(r)]})()`;
  const reset = "(()=>{closeOverlays();closeAllMenus();return true})()";
  await ev(
    "window.closeAllMenus=()=>{for(const q of ['#wov','#wask','.b5dlg','#cfm']){const e=document.querySelector(q);if(e)e.remove()}for(const q of ['#np','#pop','#mpop','#menu'])document.querySelector(q)?.classList.remove('on')};true",
  );
  const screens = {
    main: "true",
    palette: "openPalette()",
    bell: "document.querySelector('#bBell').click()",
    memory: "document.querySelector('#cMem').click()",
    files: "openFile(CHATP)",
    activity: "openFile(ACTP)",
    preview: "openPreview()",
    markdown: `openFile(${D}+'README.md')`,
    code: `openFile(${D}+'src\\\\cart.js')`,
    editor: `editFile(${D}+'src\\\\cart.js')`,
    table: `openFile(${D}+'docs\\\\prices.csv')`,
    image: `openFile(${D}+'docs\\\\logo.png')`,
    help: "openHelp()",
    away: "openSettings('away')",
    shortcuts: "openHelp('shortcuts')",
    workspaces: "PageExtras.workspaces.panel()",
    watcher: "watcherStartForm()",
    "bigger box": "toggleRich()",
    find: "openFind()",
  };
  for (const s of await ev("settingsSections.map(s=>s[0])")) screens["settings " + s] = `openSettings('${s}')`;
  for (const [n, js] of Object.entries(screens)) {
    await ev("(()=>{" + js + ";return true})()");
    await sleep(n === "preview" || n === "help" || n === "activity" ? 1300 : 600);
    const r = await ev(NAMELESS);
    ok("names: " + n, !r.length, r);
    if (n === "bigger box") await ev("toggleRich();true");
    await ev(reset);
  }
  await ev("closeAllTabs&&closeAllTabs();true").catch(() => {});
  await ev("document.querySelector('#vX').click();true");
  await sleep(400);
  // 2. tooltip: hover, title put back, hidden by Esc; keyboard focus shows it too
  let [x, y] = await at("#bBell");
  await mouse(x, y);
  await sleep(200);
  ok("tooltip waits before it shows", !(await ev("!!document.querySelector('#tip.on')")));
  await sleep(600);
  ok(
    "tooltip shows on hover",
    /Notifications/i.test(await ev("(document.querySelector('#tip.on')||{}).textContent||''")),
  );
  ok(
    "the control keeps a name while the tooltip shows",
    await ev("!!document.querySelector('#bBell').getAttribute('aria-label')"),
  );
  await mouse(700, 450);
  await sleep(200);
  ok(
    "tooltip goes and the title comes back",
    await ev("!document.querySelector('#tip.on')&&!!document.querySelector('#bBell').title"),
  );
  [x, y] = await at("#sSet");
  await mouse(x, y);
  await sleep(700);
  ok(
    "tooltip stays inside the window",
    await ev(
      "(()=>{const r=document.querySelector('#tip.on').getBoundingClientRect();return r.right<=innerWidth&&r.bottom<=innerHeight&&r.left>=0&&r.top>=0})()",
    ),
  );
  await key("Escape");
  ok("a key hides the tooltip", !(await ev("!!document.querySelector('#tip.on')")));
  await mouse(700, 450);
  // 3. menus by keyboard, focus stays where it was, the shell gets nothing
  await ev(
    "active.term.focus();window.__sent=[];const p0=window.post;window.post=function(){__sent.push([].slice.call(arguments));return p0.apply(this,arguments)};plusMenu(document.querySelector('#bNew'));true",
  );
  await sleep(200);
  await key("ArrowDown");
  await key("ArrowDown");
  ok(
    "menu: arrow keys mark the second item",
    (await ev(
      "[...document.querySelectorAll('#menu>div:not(.msep)')].filter(d=>d.onclick).findIndex(d=>d.classList.contains('kb'))",
    )) === 1,
  );
  await key("Escape");
  ok(
    "menu: Esc closes it, focus stays in the terminal",
    await ev("!document.querySelector('#menu.on')&&!!document.activeElement.closest('.term')"),
  );
  ok("menu: no key reached the session", (await ev("__sent.length")) === 0, await ev("__sent"));
  // 4. session list by keyboard
  const n0 = await ev("active.id");
  await ev("document.querySelector('#cards').focus({focusVisible:true});true");
  await sleep(150);
  await key("Home");
  await key("ArrowDown");
  await key("Enter");
  await sleep(400);
  ok(
    "sessions: arrows and Enter open another session",
    (await ev("active.id")) !== undefined && (await ev("active===tabs[1]||active.id!==" + n0)),
  );
  await ev("document.querySelector('#cards').focus({focusVisible:true});true");
  await key("End");
  await ev("drawCards();true");
  await sleep(100);
  ok("sessions: a redraw keeps the marked row", await ev("!!document.querySelector('#cards .kb')"));
  await key("F2");
  await sleep(200);
  ok("sessions: F2 renames", await ev("!!document.querySelector('#cards .tin')"));
  await key("Escape");
  await sleep(200);
  await ev("document.querySelector('#cards').focus({focusVisible:true});true");
  await key("Delete");
  await sleep(250);
  ok("sessions: Delete asks first", await ev("!!document.querySelector('#cfm')"));
  await key("Escape");
  await sleep(200);
  ok("sessions: Esc keeps the session", (await ev("tabs.length")) === 3);
  // 5. palette
  const first = async q => {
    await ev(
      `openPalette();document.querySelector('#pq').value=${JSON.stringify(q)};document.querySelector('#pq').dispatchEvent(new Event('input'));true`,
    );
    await sleep(120);
    const r = await ev("[...document.querySelectorAll('#pl .pi')].slice(0,3).map(e=>e.textContent)");
    await ev("closeOverlays();true");
    return r;
  };
  for (const [q, want] of [
    ["settings", /^Settings/],
    ["theme coal", /^Theme: Coal/],
    ["split r", /^Split right/],
    ["activity", /^Activity/],
    ["workspaces", /^Workspaces/],
  ]) {
    const r = await first(q);
    ok('palette: "' + q + '" finds it first', want.test(r[0] || ""), r);
  }
  ok(
    "palette: the old name of a renamed command still finds it",
    /^Split right: choose/.test((await first("new session as split r"))[0] || ""),
  );
  ok(
    "one + at a time",
    await ev(
      "getComputedStyle(document.querySelector('#sPlus')).display==='none'&&(()=>{showSide=false;applyLayout();const r=getComputedStyle(document.querySelector('#sPlus')).display!=='none';showSide=true;applyLayout();return r})()",
    ),
  );
  ok(
    "palette: letters in order still match",
    (await first("nwshl")).some(x => /New shell/.test(x)),
  );
  ok(
    "palette: keys written as people write them",
    !(
      await ev(
        "(()=>{openPalette();const r=[...document.querySelectorAll('#pl .h')].map(e=>e.textContent).filter(t=>/ctrl|arrow/.test(t));closeOverlays();return r})()",
      )
    ).length,
  );
  // 6. settings groups
  await ev("openSettings();true");
  await sleep(300);
  const nav = await ev("[...document.querySelector('#set .sn').children].map(e=>e.textContent)");
  ok(
    "settings: main pages first, then More",
    nav.indexOf("More") > 4 &&
      nav.indexOf("System") > nav.indexOf("More") &&
      nav.indexOf("Appearance") === 0 &&
      nav.length === (await ev("settingsSections.length")) + 2, // the search field and "More"
    nav,
  );
  await ev("store.set('noConfirmClose',true);openSettings('terminal');true");
  await sleep(200);
  ok(
    'settings: "Ask before closing a session" can be turned back on',
    await ev(
      "(()=>{const b=document.querySelector('[aria-label=\"Ask before closing a session\"]');if(b.getAttribute('aria-checked')!=='false')return false;b.click();return store.get('noConfirmClose',null)===false&&b.getAttribute('aria-checked')==='true'})()",
    ),
  );
  await ev("closeOverlays();true");
  await ev("items().find(i=>i.label==='Workspaces…').fn();true");
  await sleep(500);
  ok(
    "workspaces: the list is on its Settings page",
    await ev(
      "!document.querySelector('.b5dlg')&&/Saved workspaces/.test(document.querySelector('#set .wsp').textContent)&&/Dev: 3 sessions/.test(document.querySelector('#set .wsp').textContent)",
    ),
  );
  await ev("closeOverlays();true");
  await ev(`openFile(${D}+'nope.txt');true`);
  await sleep(700);
  ok(
    "missing file: said once, on the card",
    await ev("!!document.querySelector('#vb .vmiss')&&!document.querySelector('#toast.on')"),
  );
  await ev("document.querySelector('#vX').click();true");
  // 7. widths: status bar and bell
  const bar =
    "(()=>{const g=document.querySelector('#sSet').getBoundingClientRect(),o=[...document.querySelectorAll('#status>*')].filter(e=>e.getClientRects().length&&e.id!=='sSet'&&getComputedStyle(e).display!=='contents').map(e=>[e.id,e.getBoundingClientRect()]),all=o.map(([i,r])=>i+' '+Math.round(r.width)),v=o.filter(([i,r])=>r.right>innerWidth+1&&r.width);return{gear:Math.round(g.right),w:innerWidth,all,over:v.map(x=>x[0])}})()";
  await ev(
    "activate(tabs[1]);tabs[1].usage={exact:true,pct:64,size:200000,used:128400,model:'Opus'};LIMITS={five:{used_percentage:72,resets_at:Date.now()/1000+7200},seven:{used_percentage:31,resets_at:Date.now()/1000+260000}};drawCtx();route({t:'uiAgentSwitch',on:true,shot:true,type:true,answer:true,read:true});route({t:'watcherList',active:true,list:[{info:{id:1,name:'tickets',state:'active',reason:'',root:1,autonomy:'report',dryRun:false,scope:'all',sessions:[],workers:[],ops:3,maxOps:400,minutesLeft:200},log:[]}]});true",
  );
  for (const w of [1440, 1280, 1000, 400]) {
    await width(w);
    if (w === 400) await ev("showSide=false;showExp=false;applyLayout();true");
    const b = await ev(bar);
    ok("status bar at " + w + ": settings button in view, nothing over it", b.gear <= b.w && !b.over.length, b);
  }
  await ev("document.querySelector('#bBell').click();true");
  await sleep(200);
  ok(
    "bell at 400: inside the window",
    await ev(
      "(()=>{const r=document.querySelector('#np').getBoundingClientRect();return r.left>=0&&r.right<=innerWidth})()",
    ),
  );
  await key("Escape");
  ok("bell: Esc closes it", !(await ev("!!document.querySelector('#np.on')")));
  // 8. quiet text is readable on every theme
  const low = await ev(
    "(()=>{const keep=CFG.theme,r=[];for(const n of themeList()){setPrefExt('theme',n);const s=getComputedStyle(document.documentElement),m=s.getPropertyValue('--muted').trim(),p=s.getPropertyValue('--panel').trim();if(/^#/.test(m)&&/^#/.test(p)&&contrast(m,p)<4.5)r.push(n+' '+contrast(m,p).toFixed(2))}setPrefExt('theme',keep);return r})()",
  );
  ok("themes: quiet text at least 4.5 to 1", !low.length, low);
  // 9. many sessions: the engine takes a drawing surface away after 16, which showed as a white terminal
  await width(1440);
  await ev(
    `(()=>{for(let i=1;i<=17;i++)newTab('shell',{cwd:${D}.slice(0,-1),name:'Task '+i,hard:true,background:true});return true})()`,
  );
  await sleep(4000);
  const gl = "tabs.filter(t=>t.gl).length";
  ok("20 sessions: at most 12 drawing surfaces", (await ev(gl)) <= 12, await ev(gl));
  await ev("activate(tabs[1]);true");
  await sleep(500);
  ok(
    "20 sessions: an old session shown again has its surface",
    await ev("!!tabs[1].gl&&tabs[1].el.querySelectorAll('canvas').length>0"),
  );
  for (let i = 0; i < 20; i++) {
    await ev("cycle(1);true");
    await sleep(60);
  }
  ok(
    "20 sessions: going through all keeps the limit, none on screen lost",
    (await ev(gl)) <= 12 && !!(await ev("!!active.gl")),
    await ev(gl),
  );
  await sleep(2500);
  ok("20 sessions: at rest only three keep a surface", (await ev(gl)) <= 3, await ev(gl));
  // 10. a window out of sight gives its drawing surfaces back
  const hide = on =>
    ev(
      `(()=>{glRestMs=50;Object.defineProperty(document,'hidden',{get:()=>${on},configurable:true});document.dispatchEvent(new Event('visibilitychange'));return true})()`,
    );
  const cols = await ev("active.term.cols");
  await hide(true);
  await sleep(300);
  ok("out of sight: no drawing surface", (await ev(gl)) === 0, await ev(gl));
  await hide(false);
  await sleep(300);
  ok(
    "in sight again: it has its surface and its size",
    (await ev("!!active.gl")) && (await ev("active.term.cols")) === cols,
    [await ev("!!active.gl"), await ev("active.term.cols"), cols],
  );
  await hide(true);
  await hide(false);
  await sleep(300);
  ok("hidden for a moment: nothing is given up", await ev("!!active.gl"));
  console.log(`${pass} passed, ${fail} failed`);
  c.close();
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e);
  process.exit(1);
});
