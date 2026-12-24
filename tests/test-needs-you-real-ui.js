// One real Claude Code question answered from the "Needs you" list (run by scripts/test-needs-you-real.ps1; one short prompt).
"use strict";
const fs = require("fs"),
  path = require("path"),
  { port } = require("./test-profile.js")("needsyoureal"),
  cdp = require("./cdp.js"),
  work = process.argv[process.argv.indexOf("--work") + 1];
let fail = 0;
const T = (n, ok, info) => {
    if (!ok) fail++;
    console.log((ok ? "PASS " : "FAIL ") + n + (ok ? "" : "  :: " + String(info).slice(0, 800)));
    return ok;
  },
  sleep = ms => new Promise(r => setTimeout(r, ms));
(async () => {
  const c = await cdp.connect(port),
    ev = c.evaluate,
    until = async (js, ms) => {
      const end = Date.now() + ms;
      for (;;) {
        const r = await ev(js);
        if (r || Date.now() > end) return r;
        await sleep(300);
      }
    };
  await sleep(2000);
  const id = await ev(`newTab("claude",{cwd:tabs[0].cwd,background:true}).id`),
    t = `byId[${id}]`;
  const SCR = `(()=>{const b=${t}.term.buffer.active,o=[];for(let i=b.baseY;i<b.length;i++)o.push(b.getLine(i).translateToString(true));return o.filter(x=>x).join("\\n")})()`,
    screen = () => ev(SCR);
  // a new folder shows the trust question first: the list must never answer it; this test answers it in the session, as a person would
  await until(`/trust/i.test(${SCR})||${t}.av==="resting"`, 40000);
  if (/trust/i.test(await screen())) {
    T(
      "the trust question gets no answer buttons",
      (await ev(`ownerQuestion(${t}).then(q=>(q.options||[]).length)`)) === 0,
      await screen(),
    );
    await ev(`${t}.term.input("\\r",true);1`);
  }
  if (
    !T(
      "Claude rests: seen from its title and screen",
      await until(`${t}.av==="resting"&&!${t}.asking`, 40000),
      await screen(),
    )
  ) {
    c.close();
    process.exit(1);
  } // it did not start: no prompt is sent
  await sleep(1500);
  await ev(`${t}.term.paste("Use the Bash tool to run exactly this and nothing else: echo inbox > inbox-check.txt")`);
  await sleep(900);
  await ev(`${t}.term.input("\\r",true);1`);
  T("working", await until(`${t}.av==="working"`, 15000));
  T("needs you", await until(`${t}.asking`, 60000), await screen());
  await ev(`NeedsYou.toggle();1`);
  const B = `[...document.querySelectorAll("#ny .en .bt button")]`;
  await until(`${B}.some(b=>b.textContent==="Yes")`, 9000);
  await sleep(1200);
  T(
    "the exact command is shown",
    (await ev(`(document.querySelector("#ny .en pre")||{}).textContent`)) === "echo inbox > inbox-check.txt",
    await ev(`document.querySelector("#ny").innerText`),
  );
  const p = await ev(
    `(()=>{const e=${B}.find(b=>b.textContent==="Yes");if(!e)return null;const b=e.getBoundingClientRect();return{x:b.x+b.width/2,y:b.y+b.height/2}})()`,
  );
  if (T("a Yes button is offered", !!p))
    for (const type of ["mousePressed", "mouseReleased"])
      await c.send("Input.dispatchMouseEvent", { type, x: p.x, y: p.y, button: "left", clickCount: 1 });
  let f = false;
  for (let i = 0; i < 60 && !f; i++) {
    await sleep(300);
    f = fs.existsSync(path.join(work, "inbox-check.txt"));
  }
  T("after the click Claude ran the command", f);
  T("finished", await until(`!${t}.asking&&${t}.done`, 40000));
  c.close();
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e);
  process.exit(1);
});
