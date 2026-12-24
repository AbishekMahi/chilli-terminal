// The tab strip at the top of the window. Run by scripts/test-terminal-features.ps1.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { port } = require("./test-profile.js")("features");
const arg = (k, d) => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : d;
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  const l = (c ? "PASS " : "FAIL ") + n + (x !== undefined ? "  (" + x + ")" : "");
  console.log(l);
};
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  const shot = async n => {
    const d = arg("shots");
    if (d) {
      fs.mkdirSync(d, { recursive: true });
      await c.shot(path.join(d, n + ".png"));
    }
  };
  try {
    await ev("closeView(true);true");
    // enough tabs to overflow, two of them in a group
    const n0 = await ev("tabs.length");
    for (let i = n0; i < 9; i++)
      await ev(`newTab("shell",{cwd:${JSON.stringify(process.cwd())},name:"build-${i}",background:true});true`);
    await sleep(800);
    await ev(`groupSession(tabs[1],"Release");groupSession(tabs[2],"Release");true`);
    await ev(`setTabPosition("top");true`);
    await sleep(400);
    ok("body has tabs-top", await ev(`document.body.classList.contains("tabs-top")`));
    ok(
      "cards list moved into the strip (one list, not a copy)",
      await ev(
        `document.querySelectorAll("#cards").length===1 && !!document.querySelector("#tsc > #cards") && getComputedStyle(document.querySelector("#side")).display==="none"`,
      ),
    );
    ok("persisted in prefs", await ev(`JSON.parse(localStorage.getItem("term.prefs")).tabs.position==="top"`));
    ok(
      "group chip shown",
      await ev(
        `!!document.querySelector("#cards .ghead") && getComputedStyle(document.querySelector("#cards .ghead")).borderRadius==="12px"`,
      ),
    );
    ok(
      "active tab highlighted",
      await ev(`getComputedStyle(document.querySelector("#cards .card.on")).boxShadow.includes("inset")`),
    );
    ok(
      "close buttons visible",
      await ev(`getComputedStyle(document.querySelector("#cards .card .cx")).display!=="none"`),
    );
    ok("terminal still sized (rows > 5)", (await ev("active.term.rows")) > 5, await ev("active.term.rows"));
    const over = await ev(`(()=>{const s=document.querySelector("#tsc");return s.scrollWidth>s.clientWidth})()`);
    if (over) {
      await ev(
        `(()=>{const s=document.querySelector("#tsc");s.scrollLeft=0;s.dispatchEvent(new WheelEvent("wheel",{deltaY:200,bubbles:true,cancelable:true}));return true})()`,
      );
      await sleep(100);
      ok("wheel scrolls the strip sideways", (await ev(`document.querySelector("#tsc").scrollLeft`)) > 0);
      ok("arrow shown when overflowing", await ev(`[...document.querySelectorAll("#tstrip .tsa")].some(b=>!b.hidden)`));
    } else ok("strip fits without overflow at this width", true);
    await ev(`activate(tabs[tabs.length-1]);true`);
    await sleep(300);
    ok(
      "activating a far tab scrolls it into view",
      await ev(
        `(()=>{const s=document.querySelector("#tsc").getBoundingClientRect(),o=document.querySelector("#cards .card.on").getBoundingClientRect();return o.left>=s.left-1&&o.right<=s.right+1})()`,
      ),
    );
    // drag reorder through the real handlers
    const order0 = await ev(`tabs.map(t=>t.id).join(",")`);
    await ev(`(()=>{const cs=[...document.querySelectorAll("#cards .card")],src=tabs.find(t=>!t.custom&&!document.querySelector("#cards .card.on")||true);const a=cs[cs.length-1],b=cs[0];const dt=new DataTransfer();dt.setData("text/x-chilli-tab",String(tabs[tabs.length-1].id));const r=b.getBoundingClientRect();
      b.dispatchEvent(new DragEvent("dragover",{dataTransfer:dt,clientX:r.left+3,clientY:r.top+10,bubbles:true,cancelable:true}));window.__mark=b.classList.contains("dropB");
      b.dispatchEvent(new DragEvent("drop",{dataTransfer:dt,clientX:r.left+3,clientY:r.top+10,bubbles:true,cancelable:true}));return true})()`);
    await sleep(200);
    ok("vertical drop line shown before the target", await ev("window.__mark"));
    const order1 = await ev(`tabs.map(t=>t.id).join(",")`);
    ok(
      "drag moved the last tab to the front",
      order1.split(",")[0] === order0.split(",").pop(),
      order0 + " -> " + order1,
    );
    await shot("tabs-top");
    await ev(`setTabPosition("left");true`);
    await sleep(400);
    ok(
      "back to the left panel",
      await ev(
        `!document.body.classList.contains("tabs-top") && !!document.querySelector("#side > #cards") && getComputedStyle(document.querySelector("#cards .card .cx")).display==="none"`,
      ),
    );
    await shot("tabs-left");
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e.message);
  process.exit(1);
});
