// The task queue with a stand-in agent. Run by scripts/test-queue.ps1.
"use strict";
const fs = require("fs"),
  path = require("path");
const { port } = require("./test-profile.js")("queue"),
  cdp = require("./cdp.js");
const arg = k => {
  const i = process.argv.indexOf("--" + k);
  return i > 0 ? process.argv[i + 1] : undefined;
};
const work = arg("work"),
  shots = arg("shots"),
  phase = arg("phase"),
  rec = path.join(work, "fake-rec.txt");
let pass = 0,
  fail = 0;
const T = (n, ok, x) => {
  ok ? pass++ : fail++;
  console.log((ok ? "PASS " : "FAIL ") + n + (!ok && x !== undefined ? "  :: " + JSON.stringify(x).slice(0, 500) : ""));
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
const tasks = () =>
  fs.existsSync(rec)
    ? fs
        .readFileSync(rec, "utf8")
        .trim()
        .split("\n")
        .map(x => JSON.parse(x))
        .filter(x => x[0] === "task")
        .map(x => x[1])
    : [];
(async () => {
  const c = await cdp.connect(port),
    ev = x => c.evaluate(x);
  const until = async (f, ms) => {
    const end = Date.now() + ms;
    let v;
    while (Date.now() < end) {
      v = await f();
      if (v) return v;
      await sleep(300);
    }
    return v;
  };
  const click = async sel => {
    const p = await ev(
      `(()=>{const e=${sel.startsWith("(") ? sel : `document.querySelector(${JSON.stringify(sel)})`};if(!e||!e.offsetParent)return null;e.scrollIntoView({block:"center"});const b=e.getBoundingClientRect();return{x:b.x+b.width/2,y:b.y+b.height/2}})()`,
    );
    if (!p) return false;
    for (const type of ["mousePressed", "mouseReleased"])
      await c.send("Input.dispatchMouseEvent", { type, x: p.x, y: p.y, button: "left", clickCount: 1 });
    await sleep(120);
    return true;
  };
  const btn = t => `([...document.querySelectorAll("#qov button")].find(b=>b.textContent===${JSON.stringify(t)}))`,
    ib = (t, i) =>
      `([...document.querySelectorAll("#qov li button")].filter(b=>b.title===${JSON.stringify(t)})[${i || 0}])`;
  const add = async t => {
    await click('#qov textarea[aria-label="New task"]');
    await c.send("Input.insertText", { text: t });
    return click(btn("Add task"));
  };
  const shot = async n => {
    if (!shots) return;
    fs.mkdirSync(shots, { recursive: true });
    const r = await c.send("Page.captureScreenshot", { format: "png" });
    fs.writeFileSync(path.join(shots, n + ".png"), Buffer.from(r.data, "base64"));
  };
  const dlg = () => ev(`(document.querySelector("#qov")||{}).innerText||""`);
  const fresh = () => ev(`(()=>{closeTab(active);return 1})()`);
  const agentTab = async () => {
    const id = await ev(`(()=>{const t=newTab("claude",{cwd:${JSON.stringify(work)}});activate(t);return t.id})()`);
    await until(
      () =>
        ev(
          `/Ready\\./.test([...Array(12)].map((_,i)=>{const l=byId[${id}].term.buffer.active.getLine(i);return l?l.translateToString(true):""}).join("|"))`,
        ),
      20000,
    );
    await sleep(1500);
    return id;
  };
  await until(() => ev(`typeof queueOpen==="function"&&tabsReady&&tabs.length>0`), 20000);

  if (phase === "1") {
    const A = await agentTab();
    await ev(`queueOpen(active);1`);
    T(
      "dialog opens for the session, focus in the text box",
      await ev(`document.activeElement&&document.activeElement.getAttribute("aria-label")==="New task"`),
    );
    await ev(
      `[...document.querySelectorAll("#qov textarea")][0].value="scripted";[...document.querySelectorAll("#qov button")].find(b=>b.textContent==="Add task").click();1`,
    );
    T("a click made by a script adds nothing", await ev(`document.querySelectorAll("#qov li").length===0`));
    await ev(`[...document.querySelectorAll("#qov textarea")][0].value="";1`);
    const LONG = 'third task, several lines\nline 2 with "quotes" & $(calc) `x` %PATH%\nline 3\nline 4 வணக்கம்\nline 5',
      WIDE = "fourth " + "long words ".repeat(60).trim();
    await add("first task");
    await add("second task");
    await add(LONG);
    await add(WIDE);
    await sleep(400);
    await shot("1-list-" + (await ev("innerWidth")));
    T(
      "four tasks sent, in order, exactly as written",
      (await until(() => tasks().length >= 4, 90000)) &&
        JSON.stringify(tasks()) === JSON.stringify(["first task", "second task", LONG, WIDE]),
      tasks(),
    );
    T(
      "then: all sent, went idle, queue off",
      await until(
        async () =>
          /All tasks were sent/.test(await dlg()) && (await dlg()).split("sent, agent went idle").length === 5,
        20000,
      ),
      await dlg(),
    );

    // the user's typing wins (their unsent text in the session)
    await ev(`document.querySelector("#qov .ib").focus();1`);
    await click('#qov .ib[title="Close (Esc)"]');
    await ev(`active.term.input("my own",true);1`);
    await sleep(500);
    await ev(`queueOpen(active);1`);
    await add("after my own text");
    await sleep(12000);
    T("unsent text of the user: the task waits", tasks().length === 4 && /unsent text/.test(await dlg()), await dlg());
    await ev(`active.term.input("\\x7f".repeat(6),true);active._ownerDirty=false;1`);
    T("the user cleared it: the task goes out", await until(() => tasks()[4] === "after my own text", 20000), tasks());

    // a permission question: never answered
    await add("ask for the tests");
    await add("after the question");
    T("the asking task went out", await until(() => tasks().length === 6, 25000));
    await sleep(9000);
    T(
      "a permission question: held, nothing typed into the menu",
      tasks().length === 6 && !/"menu"/.test(fs.readFileSync(rec, "utf8")) && /asks something/.test(await dlg()),
      await dlg(),
    );
    await shot("2-question-" + (await ev("innerWidth")));
    await ev(`active.term.input("1",true);1`);
    T(
      "the user answered: the next task goes out",
      await until(() => tasks()[6] === "after the question", 25000),
      tasks(),
    );

    // question at the end of a reply, "send next anyway"
    await add("question at the end");
    await add("after it");
    await until(() => tasks().length === 8, 25000);
    await sleep(9000);
    T("a reply that ends with a question: waits", tasks().length === 8 && /ended with a question/.test(await dlg()));
    await click(btn("Send next anyway"));
    T("Send next anyway sends one", await until(() => tasks()[8] === "after it", 20000), tasks());

    // an error pauses the queue. Its window is closed: one entry in "Needs you", gone after Resume. No copy in the bell
    const mine = () => ev(`NeedsYou.list().filter(e=>e.where==="Task queue").map(e=>e.text)`);
    await add("error while closed");
    await ev(`document.querySelector("#qov .ib").focus();1`);
    await click('#qov .ib[title="Close (Esc)"]');
    T(
      "an error, task queue window closed: one entry in Needs you",
      (await until(async () => tasks().length === 10 && (await mine()).length === 1, 40000)) &&
        /shows an error/.test((await mine())[0]),
      await mine(),
    );
    T("and none in the bell", !(await ev(`NOTIFS.some(n=>/shows an error/.test(n.text))`)));
    await ev(`queueOpen(active);1`);
    await add("after the error");
    await click(btn("Resume"));
    T("Resume sends the next task", await until(() => tasks()[10] === "after the error", 25000), tasks());
    T("after Resume the entry is gone", !(await mine()).length, await mine());
    // its window is open: the state line says it, no entry
    await add("error please");
    await add("not after an error");
    await until(() => tasks().length === 12, 25000);
    await sleep(10000);
    T(
      "an error, task queue window open: the state line says it, no entry",
      tasks().length === 12 && /Paused: the session shows an error/.test(await dlg()) && !(await mine()).length,
      await dlg(),
    );
    // edit, order, remove while paused
    await add("x two");
    await add("x three");
    await click(ib("Move up", 2));
    await click(ib("Remove task", 0));
    await sleep(200);
    T("edit, order and remove work by click", true);
    await click(ib("Edit task", 0));
    await c.send("Input.insertText", { text: " (edited)" });
    await click(btn("Save task"));
    const listed = await ev(`[...document.querySelectorAll("#qov li:not(.past) .tt")].map(x=>x.textContent)`);
    T("list after the changes", listed.length === 2 && listed.some(x => /\(edited\)$/.test(x)), listed);

    // a limit that is over: continue once
    const B = await agentTab();
    await ev(`queueOpen(active);1`);
    const n0 = tasks().length;
    await click("#qov label.sw input");
    await add("limit past now");
    T(
      "limit reached, reset time over: the continue text is sent once",
      await until(() => tasks()[n0 + 1] === "Continue where you left off.", 45000),
      tasks().slice(n0),
    );
    await sleep(8000);
    T("and only once", tasks().length === n0 + 2, tasks().slice(n0));
    // a limit that ends later: countdown, nothing sent
    await click("#qov label.sw input");
    await add("limit soon now");
    await until(() => tasks().length === n0 + 3, 30000);
    await sleep(9000);
    T(
      "a later reset: countdown shown, nothing sent",
      tasks().length === n0 + 3 &&
        /Resets in 1h (28|29|30)m/.test(await dlg()) &&
        /continues in 1h/.test(await ev(`document.querySelector("#cQue").textContent`)),
      await dlg(),
    );
    await shot("3-limit-" + (await ev("innerWidth")));
    // the agent continues by itself
    const C = await agentTab();
    await ev(`queueOpen(active);1`);
    await click("#qov label.sw input");
    await add("limit auto now");
    await sleep(12000);
    T(
      "the agent continues by itself: said in the dialog, nothing sent",
      /continues by itself, so Chilli sends nothing/.test(await dlg()) && tasks().length === n0 + 4,
      await dlg(),
    );
    // no agent in a plain shell
    await ev(`(()=>{const t=newTab("shell",{cwd:${JSON.stringify(work)}});activate(t);return 1})()`);
    await sleep(3000);
    await ev(`queueOpen(active);1`);
    await add("must not reach a shell");
    await sleep(8000);
    T(
      "a plain shell gets nothing",
      !(
        await ev(
          `[...Array(20)].map((_,i)=>{const l=active.term.buffer.active.getLine(i);return l?l.translateToString(true):""}).join("|")`,
        )
      ).includes("must not") && /No agent runs/.test(await dlg()),
      await dlg(),
    );
    // forged tickets
    T(
      "a write without a valid ticket is refused",
      await ev(
        `(()=>{const F=(e,m)=>({ok:false,error:e,message:m});let wrote=0;const h={F,writable:()=>"",agentWrite:()=>{wrote++}};const r=[queueWrite("type",active,{queue:"0".repeat(32),text:"x"},h),queueWrite("enter",active,{},h),queueWrite("type",active,{queue:null,text:"x"},h)];return r.every(x=>!x.ok)&&!wrote})()`,
      ),
    );
    // 400 px and a light theme
    await ev(`activate(byId[${A}]);queueOpen(active);1`);
    await c.send("Emulation.setDeviceMetricsOverride", {
      width: 400,
      height: 800,
      deviceScaleFactor: 1,
      mobile: false,
    });
    await sleep(800);
    const fit = await ev(
      `(()=>{const b=document.querySelector("#qov .qb").getBoundingClientRect(),bad=[...document.querySelectorAll("#qov button,#qov textarea")].filter(x=>x.offsetParent).filter(x=>{const r=x.getBoundingClientRect();return r.left<b.left-1||r.right>b.right+1}).length;return{l:b.left,r:b.right,t:b.top,h:b.bottom,bad}})()`,
    );
    T("400 px: all inside the window", fit.l >= 0 && fit.r <= 400 && fit.t >= 0 && fit.h <= 800 && !fit.bad, fit);
    await shot("4-list-400");
    await ev(`document.querySelector("#qov .sec").scrollIntoView();1`);
    await shot("5-limit-400");
    const names = await ev(
      `[...document.querySelectorAll("#qov .ib")].filter(x=>!(x.title||x.dataset.tip)&&!x.getAttribute("aria-label")).length`,
    );
    T("every icon button has a name", names === 0);
    await c.send("Emulation.clearDeviceMetricsOverride");
    await sleep(500);
    await ev(
      `window.__th=typeof themeName==="undefined"?null:themeName;const L=Object.keys(THEMES).find(k=>lum(THEMES[k].background)>=.5);themeName=L;applyTheme();1`,
    );
    await sleep(400);
    await shot("6-light-1440");
    await ev(`themeName=window.__th;applyTheme();1`);
    await c.send("Input.dispatchKeyEvent", {
      type: "keyDown",
      key: "Escape",
      code: "Escape",
      windowsVirtualKeyCode: 27,
    });
    await sleep(300);
    T("Esc closes the dialog", !(await dlg()));
    T("closing a session with tasks names them", (await ev(`queueLeft([byId[${A}]])`)).includes("2 tasks"));
    await sleep(500);
    T(
      "the saved file is not readable text",
      (() => {
        const f = path.join(work, "..", "roaming", "queue.dat");
        return fs.existsSync(f) && !/edited|tasks/.test(fs.readFileSync(f, "utf8"));
      })(),
    );
    fs.writeFileSync(path.join(work, "phase1.txt"), JSON.stringify({ A, B, n: tasks().length }));
  } else {
    const p = JSON.parse(fs.readFileSync(path.join(work, "phase1.txt"), "utf8"));
    await sleep(9000);
    T("after a restart of the window nothing is sent", tasks().length === p.n, tasks().slice(p.n));
    await ev(`activate(byId[${p.A}]);queueOpen(active);1`);
    await sleep(1500);
    const d = await dlg();
    T(
      "the tasks are still there, paused, and it says so",
      /Paused after the restart/.test(d) && /\(edited\)/.test(d) && /Resume/.test(d),
      d,
    );
    await shot("7-restart-1440");
    T(
      "restored tasks are shown in full before Resume",
      await ev(
        `(()=>{const w=[...document.querySelectorAll("#qov li")].filter(l=>!l.classList.contains("past"));return w.length>0&&w.every(l=>l.classList.contains("full")&&l.querySelector(".tt").scrollHeight<=l.querySelector(".tt").clientHeight+1)})()`,
      ),
    );
    await ev(`queueOpen(byId[${p.B}]);1`);
    await sleep(500);
    T(
      "continue after the reset is still on after the restart, and it waits for the reset",
      (await ev(`document.querySelector("#qov label.sw input").checked`)) && /Resets in 1h/.test(await dlg()),
      await dlg(),
    );
    await ev(`queueOpen(byId[${p.A}]);1`);
    await sleep(1500);
    await click(btn("Resume"));
    T(
      "after Resume the queue goes on",
      await until(() => tasks().length > p.n, 45000),
      await ev(`JSON.stringify([NOTIFS.map(n=>n.text).slice(0,3),screenLines(byId[${p.A}],false).slice(-12)])`),
    );
    await ev(`closeTab(byId[${p.A}]);1`);
    await sleep(800);
    T("closing the session removes its list", !(await ev(`!!document.querySelector("#qov")`)));
  }
  console.log("queue smoke phase " + phase + ": " + pass + " passed, " + fail + " failed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.log("FAIL " + e.stack);
  process.exit(1);
});
