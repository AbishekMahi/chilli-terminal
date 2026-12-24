// Terminal features: search, copy, links, paste, keys and others. Run by scripts/test-terminal-features.ps1.
"use strict";
const { connect } = require("./cdp.js");
const fs = require("fs"),
  path = require("path");
const a = process.argv.slice(2),
  arg = (k, d) => {
    const i = a.indexOf(k);
    return i >= 0 ? a[i + 1] : d;
  };
const { port } = require("./test-profile.js")("features"),
  shots = arg("--shots", "");
if (!process.env.CHILLI_GUARD_EXE) {
  console.error("set CHILLI_GUARD_EXE to this worktree's out\\Chilli.exe");
  process.exit(2);
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (name, cond, extra) => {
  cond ? pass++ : fail++;
  const l = (cond ? "PASS " : "FAIL ") + name + (extra !== undefined ? "  " + JSON.stringify(extra) : "");
  console.log(l);
};
(async () => {
  const c = await connect(port);
  const E = c.evaluate;
  try {
    if (shots) fs.mkdirSync(shots, { recursive: true });
    if (await E(`tabs.length===0`)) {
      await E(`(newTab("shell"),true)`);
      await sleep(3000);
    } // after a page reload
    await E(`(()=>{for(const t of tabs.slice(1))closeTab(t);activate(tabs[0]);return true})()`);
    // find: all matches highlighted + count + case toggle
    await E(
      `(()=>{const t=active;t.term.write("\\r\\n"+["alpha Beta beta","BETA gamma beta","delta beta"].join("\\r\\n")+"\\r\\n");return true})()`,
    );
    await sleep(400);
    await E(
      `(()=>{openFind();const q=document.querySelector("#fq");q.value="beta";q.dispatchEvent(new Event("input"));return true})()`,
    );
    await sleep(500);
    let f = await E(
      `({cnt:document.querySelector("#find .fcnt").textContent,deco:document.querySelectorAll(".xterm-decoration-container .xterm-decoration").length})`,
    );
    ok("find: count shown for 'beta' (5 matches, case off)", /of 5$/.test(f.cnt), f);
    ok("find: every match decorated (>=5 decorations)", f.deco >= 5, f);
    if (shots) await c.shot(path.join(shots, "find-all-matches-1400.png"));
    await E(`document.querySelector("#find .fopt").click()`);
    await sleep(400);
    f = await E(
      `({cnt:document.querySelector("#find .fcnt").textContent,pressed:document.querySelector("#find .fopt").getAttribute("aria-pressed")})`,
    );
    ok("find: Match case narrows to 3 ('beta' lower-case)", /of 3$/.test(f.cnt) && f.pressed === "true", f);
    await E(`document.querySelector("#find .fopt").click()`);
    await E(
      `(()=>{const q=document.querySelector("#fq");q.value="zzzz-not-there";q.dispatchEvent(new Event("input"));return true})()`,
    );
    await sleep(300);
    f = await E(`document.querySelector("#find .fcnt").textContent`);
    ok("find: no results message", f === "No results", f);
    await E(`closeOverlays()`);
    await sleep(200);
    f = await E(`document.querySelectorAll(".xterm-decoration-container .xterm-decoration").length`);
    ok("find: highlights cleared on close", f === 0, f);

    // Always on top: palette + Settings share one remembered value
    await E(`setTop(true)`);
    await sleep(300);
    f = await E(
      `({top:window.__top,stored:store.get("top",false),label:items().find(i=>/^Always on top/.test(i.label)).label})`,
    );
    ok(
      "always on top: on, remembered, palette label says turn off",
      f.top === true && f.stored === true && /turn off/.test(f.label),
      f,
    );
    await E(`setTop(false)`);

    // notifications: Open button, x counter, test notification text
    await E(
      `(()=>{const a=active;const b=newTab("shell",{background:true});activate(a);NOTIFS.length=0;notify("done",b,"first",true);notify("done",b,"second",true);document.querySelector("#bBell").click();return true})()`,
    );
    await sleep(300);
    f = await E(
      `({open:document.querySelectorAll("#np .ni .nopen").length,title:(document.querySelector("#np .ni .tt")||{}).textContent})`,
    );
    ok("notifications: Open button on entries for other tabs", f.open >= 1, f);
    ok("notifications: repeat counter x2", /×2$/.test(f.title || ""), f);
    if (shots) await c.shot(path.join(shots, "notifications-open-1400.png"));
    await E(`document.querySelector("#np .ni .nopen").click()`);
    await sleep(200);
    f = await E(`active===tabs[1]`);
    ok("notifications: Open jumps to the tab", f === true);
    await E(`(()=>{run("notify-test");return true})()`);
    await sleep(200);
    f = await E(`NOTIFS[0].text`);
    ok("notifications: test text names Chilli", /Chilli can reach you/.test(f), f);
    await E(`(()=>{document.querySelector("#np").classList.remove("on");closeTab(tabs[1]);return true})()`);

    // Copy on select + own scrollbar per split pane
    await E(
      `(()=>{CFG.copyOnSelect=true;window.__copied=[];const w=navigator.clipboard.writeText.bind(navigator.clipboard);navigator.clipboard.writeText=s=>{window.__copied.push(s);return Promise.resolve()};run("splitRight");return true})()`,
    );
    await sleep(2500);
    f = await E(
      `(()=>{const v=active&&active.view;const panes=tabs.filter(t=>t.view&&t.view===v);for(const t of panes)for(let i=0;i<120;i++)t.term.write("line "+i+" of pane "+t.id+"\\r\\n");return panes.map(t=>t.id)})()`,
    );
    ok("split: two panes in one view", Array.isArray(f) && f.length === 2, f);
    await sleep(600);
    f = await E(
      `(()=>{const v=active.view;const panes=tabs.filter(t=>t.view===v);const r=[];for(const t of panes){t.term.select(0,t.term.buffer.active.baseY+1,12);r.push({id:t.id,sel:t.term.getSelection(),own:t.el.querySelectorAll(".scrollbar.vertical").length===1&&t.term.buffer.active.baseY>0})}return{r,copied:window.__copied.slice()}})()`,
    );
    ok("copy on select: works in each split pane", f.copied.length >= 2 && f.r.every(x => f.copied.includes(x.sel)), f);
    ok(
      "split: each pane has its own scrollable viewport",
      f.r.every(x => x.own),
      f.r,
    );
    await E(`(()=>{const v=active.view;const p=tabs.filter(t=>t.view===v);p[0].term.scrollToTop();return true})()`);
    await sleep(200);
    f = await E(
      `(()=>{const v=active.view;const p=tabs.filter(t=>t.view===v);return p.map(t=>t.term.buffer.active.viewportY)})()`,
    );
    ok("split: scrolling one pane leaves the other where it was", f[0] === 0 && f[1] > 0, f);
    if (shots) await c.shot(path.join(shots, "split-own-scrollbars-1400.png"));
    await E(
      `(()=>{CFG.copyOnSelect=false;const v=active.view;const p=tabs.filter(t=>t.view===v);closeTab(p[1]);return true})()`,
    );
    await sleep(500);

    // Tamil / IME: composition events reach the shell as typed text
    await E(
      `(()=>{window.__in=[];const t=active;t.term.focus();if(!t.__tap){t.__tap=1;t.term.onData(d=>window.__in.push(d))}return true})()`,
    );
    await c.send("Input.imeSetComposition", { text: "வ", selectionStart: 1, selectionEnd: 1 });
    await c.send("Input.imeSetComposition", { text: "வணக்", selectionStart: 4, selectionEnd: 4 });
    await c.send("Input.insertText", { text: "வணக்கம்" });
    await sleep(800);
    // The terminal also reports focus (ESC [ I and ESC [ O) here when the shell asked for it; that is not typed text.
    f = (await E(`window.__in.join("")`)).replace(/\x1b\[[IO]/g, "");
    ok("IME: committed Tamil text sent once (no duplicates, no partial composition)", f === "வணக்கம்", f);
    await sleep(800);
    f = await E(
      `(()=>{const b=active.term.buffer.active,y=b.baseY+b.cursorY;let s="";for(let i=Math.max(0,y-3);i<=y;i++){const l=b.getLine(i);if(l)s+=l.translateToString(true)+"\\n"}return s})()`,
    );
    ok("IME: shell echoed the Tamil word", f.includes("வணக்கம்"), f.slice(-200));
    if (shots) await c.shot(path.join(shots, "ime-tamil-1400.png"));
    await E(`(()=>{post("I"+active.id+"\\n\\x03");return true})()`);

    // Launcher Claude options allow-list
    f = await E(
      `({bad:validateClaudeOptions("; calc"),bad2:validateClaudeOptions("--dangerously-skip-permissions"),good:validateClaudeOptions("--model opus --permission-mode plan"),n0:tabs.length,r:runLauncher({kind:"claude",cmd:"--model opus; calc",folder:"",name:"x"}),n1:tabs.length})`,
    );
    ok(
      "launcher: unsafe Claude options refused, safe ones accepted",
      !!f.bad && !!f.bad2 && f.good === "" && f.r === null && f.n0 === f.n1,
      f,
    );
    await E(`openSettings("launch")`);
    await sleep(300);
    await E(
      `(()=>{const b=[...document.querySelectorAll("button")].find(x=>x.textContent==="+ Add launcher");b.click();const ins=[...document.querySelectorAll(".lc input")];const opt=ins.find(i=>/--model/.test(i.placeholder));opt.value="--model opus; calc";opt.dispatchEvent(new Event("input"));return true})()`,
    );
    await sleep(200);
    f = await E(`[...document.querySelectorAll(".lerr")].map(e=>e.textContent).filter(Boolean)`);
    ok("launcher editor: shows why options are refused", f.length >= 1, f);
    if (shots) await c.shot(path.join(shots, "launcher-allowlist-1400.png"));
    await E(
      `(()=>{store.set("launchers",[]);closeOverlays();const s=document.querySelector("#set");if(s)s.classList.remove("on");return true})()`,
    );

    // Status chips: size chip
    f = await E(
      `({size:document.querySelector("#cSize").textContent,cols:active.term.cols,rows:active.term.rows,chips:[...document.querySelectorAll("#status .chip, .chip")].filter(c=>!c.classList.contains("none")).map(c=>c.id||c.textContent).slice(0,20)})`,
    );
    ok("status: size chip shows columns x rows", f.size === f.cols + "×" + f.rows, f);
  } catch (e) {
    ok("runner error: " + e.message, false);
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})();
