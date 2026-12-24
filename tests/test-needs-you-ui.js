// The "Needs you" list with stand-in agents. Run by scripts/test-needs-you.ps1.
"use strict";
const fs = require("fs"),
  path = require("path"),
  { port } = require("./test-profile.js")("needsyou"),
  cdp = require("./cdp.js");
const arg = k => {
    const i = process.argv.indexOf("--" + k);
    return i > 0 ? process.argv[i + 1] : undefined;
  },
  work = arg("work"),
  shots = arg("shots");
let pass = 0,
  fail = 0;
const T = (n, ok, info) => {
  if (ok) {
    pass++;
    console.log("PASS " + n);
  } else {
    fail++;
    console.log(
      "FAIL " +
        n +
        (info !== undefined
          ? "  :: " + String(typeof info === "string" ? info : JSON.stringify(info)).slice(0, 700)
          : ""),
    );
  }
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
const keysOf = n => {
  try {
    return fs
      .readFileSync(path.join(work, n + ".keys"), "utf8")
      .trim()
      .split("\n")
      .map(x => JSON.parse(x));
  } catch (e) {
    return [];
  }
};
(async () => {
  const c = await cdp.connect(port),
    ev = c.evaluate;
  const until = async (js, ms = 15000) => {
    const end = Date.now() + ms;
    for (;;) {
      const r = await ev(js);
      if (r || Date.now() > end) return r;
      await sleep(150);
    }
  };
  await ev(`[...document.querySelectorAll("button")].filter(b=>b.textContent==="Skip").forEach(b=>b.click());1`);
  await until(`typeof NeedsYou!=="undefined"&&tabs.length>0&&!tabs[0].replay`);
  await sleep(1500);
  const click = async (sel, i = 0) => {
    const p = await ev(
      `(()=>{const e=${sel};if(!e)return null;e.scrollIntoView({block:"center"});const b=e.getBoundingClientRect();return{x:b.x+b.width/2,y:b.y+b.height/2}})()`,
    );
    if (!p) return false;
    for (const type of ["mousePressed", "mouseReleased"])
      await c.send("Input.dispatchMouseEvent", { type, x: p.x, y: p.y, button: "left", clickCount: 1 });
    return true;
  };
  const entry = n =>
    `[...document.querySelectorAll("#ny .en")].find(e=>e.querySelector(".l1 b").textContent.includes(${JSON.stringify(n)}))`;
  const btn = (n, re) =>
    `(()=>{const e=${entry(n)};return e&&[...e.querySelectorAll(".bt button")].find(b=>${re}.test(b.textContent))})()`;
  const read = n =>
    ev(
      `(()=>{const e=${entry(n)};return e?{text:e.innerText,btns:[...e.querySelectorAll(".bt button")].map(b=>b.textContent),pre:(e.querySelector("pre")||{}).textContent,dis:[...e.querySelectorAll(".bt button")].filter(b=>b.disabled).map(b=>b.textContent)}:null})()`,
    );
  const badge = () => ev(`document.querySelector("#bNeeds").innerText.replace(/\\s+/g," ").trim()`);
  // one session per stand-in, all in the background
  const start = async (name, cmd) => {
    fs.mkdirSync(path.join(work, name), { recursive: true });
    const id = await ev(
      `(()=>{const keep=active,t=newTab("shell",{cwd:${JSON.stringify(work)},background:true});t.name=${JSON.stringify(name)};t.custom=true;if(active!==keep)activate(keep);drawCards();return t.id})()`,
    );
    await until(
      `(()=>{const b=byId[${id}].term.buffer.active;for(let i=0;i<b.length;i++)if(/>\\s*$/.test(b.getLine(i).translateToString(true))&&b.getLine(i).translateToString(true).length>3)return true})()`,
    );
    await sleep(400);
    await ev(`byId[${id}].term.input(${JSON.stringify("$env:FAKE_NAME='" + name + "'; " + cmd + "\r")},true);1`);
    return id;
  };
  T("nothing waiting: the button says 0", (await badge()) === "Needs you 0", await badge());
  const claude = (t, q) => `$env:FAKE_TITLE='${t}'; $env:FAKE_CMD='${q}'; .\\claude.exe .\\fake-agent.js claude`;
  const A = await start("Login form", claude("Fix the login form", "npm run lint"));
  T(
    "one session asks: the counter says 1",
    await until(`document.querySelector("#bNeeds b").textContent==="1"&&byId[${A}].asking`),
    await badge(),
  );
  T("Claude is found by its program", await until(`agentRuns(byId[${A}])==="claude"`, 9000));
  await sleep(1200);
  const B = await start("Export page", claude("Build the export", "npm test"));
  const F = await start("Printed text", "node .\\fake-agent.js print");
  const X = await start("Codex work", ".\\codex.exe .\\fake-agent.js codex");
  const Q = await start("Colours", claude("Pick a colour", "CHOICE"));
  T("status report 'working' marks the session busy", await until(`byId[${X}].av==="working"&&byId[${X}].busy`, 8000));
  T("status report 'blocked' marks it waiting", await until(`byId[${X}].asking`, 9000));
  T("a choice question is noticed too", await until(`byId[${Q}].asking`, 9000));
  T(
    "the query got its answer through the console layer",
    await (async () => {
      for (let i = 0; i < 30; i++) {
        try {
          if (
            /7501;\?:states=idle,working,done,blocked,error/.test(
              fs.readFileSync(path.join(work, "Codex work.keys"), "utf8"),
            )
          )
            return true;
        } catch (e) {}
        await sleep(200);
      }
      return false;
    })(),
  );
  await sleep(1500);
  const nAsk = await ev(`tabs.filter(t=>t.asking).length`);
  T(
    "counter = number of waiting sessions (" + nAsk + ")",
    (await badge()) === "Needs you " + nAsk && nAsk >= 4,
    await badge(),
  );
  T("no second copy of a question in the bell", await ev(`!NOTIFS.some(n=>n.kind==="ask")`));

  // The list
  T("the list code is not loaded before the first open", await ev(`!window.NeedsYouPanel`));
  await click(`document.querySelector("#bNeeds")`);
  await until(`!!document.querySelector("#ny .en .q")`);
  await sleep(5600);
  let e = await read("Login form");
  T(
    "entry: question, exact command, Claude's own choices, Open session",
    e &&
      e.pre === "npm run lint" &&
      /Do you want to proceed\?/.test(e.text) &&
      e.btns.join("|") === "Yes|Yes, and don't ask again for npm run lint|No|Open session",
    e,
  );
  T("longest waiting first", await ev(`document.querySelector("#ny .en .l1 b").textContent.includes("Login form")`));
  e = await read("Printed text");
  T(
    "a program that prints a perfect question gets no answer button, and the entry says why",
    e && e.btns.join() === "Open session" && /cannot confirm/.test(e.text),
    e,
  );
  e = await read("Codex work");
  T(
    "Codex: its own message, Open session only",
    e && /Allow npm install\?/.test(e.text) && e.btns.join() === "Open session",
    e,
  );
  e = await read("Colours");
  T("choice question: Open session only", e && e.btns.join() === "Open session" && /Which colour/.test(e.text), e);
  if (shots) await c.shot(path.join(shots, "needs-you-1440.png"));

  // answering
  await ev(`[...document.querySelectorAll("#ny .en button")].filter(b=>b.textContent==="Yes").forEach(b=>b.click());1`);
  await sleep(1200);
  T(
    "a click made by a script sends nothing",
    keysOf("Login form").length === 0 && keysOf("Export page").length === 0,
    keysOf("Login form"),
  );
  T(
    "ownerAnswer refuses anything that is not a real click",
    (await ev(
      `(async()=>{const q=await ownerQuestion(byId[${A}]);return await ownerAnswer(new MouseEvent("click"),byId[${A}],q.hash,1)==="no"&&await ownerAnswer({isTrusted:true,type:"click"},byId[${A}],q.hash,1)==="no"&&await ownerAnswer(null,byId[${A}],q.hash,1)==="no"})()`,
    )) && keysOf("Login form").length === 0,
  );
  await click(btn("Login form", "/^Yes$/"));
  await sleep(1000);
  T(
    "the user's click on Yes sends exactly '1', to that session only",
    JSON.stringify(keysOf("Login form")) === '["1"]' && keysOf("Export page").length === 0,
    [keysOf("Login form"), keysOf("Export page")],
  );
  T(
    "the answered question leaves the list; the session finishes and is listed as finished",
    await until(`(()=>{const e=${entry("Login form")};return e&&/finished/.test(e.innerText)})()`, 9000),
    await read("Login form"),
  );
  // the question changes between the look and the click: hold the list's redraw, change the screen, click the old button
  await ev(`window.__oq=ownerQuestion;window.ownerQuestion=async()=>{throw 0};1`);
  fs.writeFileSync(path.join(work, "Export page.next"), "git push --force");
  await sleep(700);
  await click(btn("Export page", "/^Yes$/"));
  await sleep(1200);
  T(
    "the question changed before the click: nothing is sent",
    keysOf("Export page").length === 0,
    keysOf("Export page"),
  );
  await ev(`window.ownerQuestion=window.__oq;agentChanged(byId[${B}]);1`);
  T(
    "the entry shows the new command",
    await until(
      `(()=>{const e=${entry("Export page")},p=e&&e.querySelector("pre");return p&&p.textContent==="git push --force"})()`,
      8000,
    ),
    await read("Export page"),
  );
  // a long command: yes waits for the end
  fs.writeFileSync(
    path.join(work, "Export page.next"),
    Array.from({ length: 14 }, (_, i) => "echo step " + (i + 1)).join("\n"),
  );
  await until(
    `(()=>{const e=${entry("Export page")},p=e&&e.querySelector("pre");return p&&/step 14/.test(p.textContent)})()`,
    9000,
  );
  await sleep(900);
  e = await read("Export page");
  T(
    "a long command: every yes waits, No does not",
    e && e.dis.length === 2 && !e.dis.includes("No") && !e.dis.includes("Open session"),
    e,
  );
  await ev(`${entry("Export page")}.querySelector("pre").scrollTop=99999;1`);
  await sleep(300);
  e = await read("Export page");
  T("scrolled to the end: yes is possible", e && e.dis.length === 0, e);
  fs.writeFileSync(path.join(work, "Export page.next"), "mv \u05d0.txt \u05d1.txt");
  await until(
    `(()=>{const e=${entry("Export page")},p=e&&e.querySelector("pre");return p&&/^mv/.test(p.textContent)})()`,
    9000,
  );
  const rtl = await ev(
    `(()=>{const p=${entry("Export page")}.querySelector("pre").firstChild,x=c=>{const r=document.createRange(),i=p.data.indexOf(c);r.setStart(p,i);r.setEnd(p,i+1);return r.getBoundingClientRect().left};return[x("m"),x("\u05d0"),x("\u05d1")]})()`,
  );
  T("right-to-left letters keep the command's order", rtl[0] < rtl[1] && rtl[1] < rtl[2], rtl);
  // too long for the screen: Claude's frame loses its top
  fs.writeFileSync(
    path.join(work, "Export page.next"),
    Array.from({ length: 80 }, (_, i) => "echo part " + (i + 1)).join("\n"),
  );
  await until(`(()=>{const e=${entry("Export page")};return e&&!e.querySelector("pre")})()`, 9000);
  e = await read("Export page");
  T("a command that does not fit the screen: Open session only", e && e.btns.join() === "Open session", e);
  fs.writeFileSync(path.join(work, "Export page.next"), "npm test");
  await until(
    `(()=>{const e=${entry("Export page")},p=e&&e.querySelector("pre");return p&&p.textContent==="npm test"})()`,
    9000,
  );
  await sleep(900);
  await click(btn("Export page", "/^No$/"));
  await sleep(1000);
  T("No sends that choice's own number", JSON.stringify(keysOf("Export page")) === '["3"]', keysOf("Export page"));

  // finished, dismiss, watcher entries
  fs.writeFileSync(path.join(work, "Codex work.next"), "1");
  T(
    "status report 'done': listed as finished",
    await until(`(()=>{const e=${entry("Codex work")};return e&&/finished/.test(e.innerText)})()`, 8000),
  );
  await click(btn("Codex work", "/^Dismiss$/"));
  T("Dismiss removes it", await until(`!${entry("Codex work")}`, 4000));
  await ev(
    `window.__w=0;NeedsYou.put({key:"w1",session:${Q},title:"Watcher: night run",where:"C:\\\\work",text:"May I run this in Colours?",command:"npm run build",buttons:[{label:"Approve",main:true,fn:()=>window.__w++},{label:"Refuse",fn:()=>{}}]});1`,
  );
  T(
    "a watcher entry shows, in place of that session's own entry",
    await until(`!!${entry("Watcher")}&&!${entry("Colours")}`, 4000),
  );
  await sleep(800);
  await ev(`${btn("Watcher", "/^Approve$/")}.click();1`);
  T("a script click does not press a watcher button", (await ev(`window.__w`)) === 0);
  await click(btn("Watcher", "/^Approve$/"));
  T("the user's click does", (await ev(`window.__w`)) === 1);
  await ev(`NeedsYou.drop("w1");1`);
  await sleep(300);
  T(
    "hostile text stays text",
    await ev(
      `(()=>{NeedsYou.put({key:"x",title:"<img src=x onerror=window.__bad=1>",text:"<b>x</b>"});return new Promise(r=>setTimeout(()=>{const ok=!document.querySelector("#ny .en img")&&!window.__bad;NeedsYou.drop("x");setTimeout(()=>r(ok),200)},300))})()`,
    ),
  );

  // 400 px, light theme
  T(
    "light theme on",
    await ev(
      `(()=>{const n=Object.keys(THEMES).find(k=>lum(THEMES[k].background)>.5);if(n){themeName=n;applyConfig()}return document.body.classList.contains("light")})()`,
    ),
  );
  require("child_process").spawnSync(
    "powershell",
    [
      "-NoProfile",
      "-File",
      path.join(__dirname, "..", "scripts", "test-window.ps1"),
      "-Exe",
      process.env.CHILLI_GUARD_EXE,
      "-Width",
      "400",
      "-Height",
      "860",
    ],
    { windowsHide: true },
  );
  await sleep(1500);
  const fit = await ev(
    `(()=>{const p=document.querySelector("#ny").getBoundingClientRect(),b=document.querySelector("#bNeeds").getBoundingClientRect(),o=[...document.querySelectorAll("#ny button")].filter(x=>{const r=x.getBoundingClientRect();return r.right>innerWidth+1||r.left<0||r.height<24});return{w:innerWidth,l:p.left,r:p.right,bl:b.left,br:b.right,bw:b.width,o:o.length,title:[...document.querySelectorAll(".r button")].filter(x=>x.offsetWidth).map(x=>[x.id,Math.round(x.getBoundingClientRect().left),Math.round(x.getBoundingClientRect().right)])}})()`,
  );
  T(
    "400 px: list and button fit, nothing cut",
    fit.l >= 0 &&
      fit.r <= fit.w + 1 &&
      fit.br <= fit.w + 1 &&
      fit.bl >= 0 &&
      fit.bw > 20 &&
      fit.o === 0 &&
      fit.title.every(x => x[1] >= 0 && x[2] <= fit.w + 1) &&
      fit.title.some(x => x[0] === "wX"),
    fit,
  );
  if (shots) await c.shot(path.join(shots, "needs-you-400.png"));
  T(
    "every button has a name",
    await ev(
      `[...document.querySelectorAll("#ny button,#bNeeds")].every(b=>(b.textContent.trim()||b.getAttribute("aria-label")))`,
    ),
  );
  await c.send("Input.dispatchKeyEvent", { type: "keyDown", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
  await sleep(200);
  T(
    "Esc closes the list; its timer is gone; the terminal has the focus",
    await ev(`!document.querySelector("#ny")&&!!document.activeElement.closest(".xterm")`),
  );
  if (shots) await c.shot(path.join(shots, "title-bar-400.png"));
  T(
    "no key reached a session except the two clicks",
    JSON.stringify([keysOf("Login form"), keysOf("Export page"), keysOf("Colours"), keysOf("Printed text")]) ===
      '[["1"],["3"],[],[]]',
    [keysOf("Login form"), keysOf("Export page"), keysOf("Colours"), keysOf("Printed text")],
  );
  c.close();
  console.log(pass + " passed, " + fail + " failed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e);
  process.exit(1);
});
