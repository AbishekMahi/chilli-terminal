// Workspaces and layout templates. Run by scripts/test-terminal-features.ps1.
"use strict";
const { connect } = require("./cdp.js");
const fs = require("fs"),
  path = require("path");
const a = process.argv.slice(2),
  arg = (k, d) => {
    const i = a.indexOf(k);
    return i >= 0 ? a[i + 1] : d;
  };
const shots = arg("--shots", ""),
  { profile, port } = require("./test-profile.js")("features");
if (!process.env.CHILLI_GUARD_EXE) {
  console.error("set CHILLI_GUARD_EXE");
  process.exit(2);
}
const work = path.join(path.dirname(process.env.CHILLI_GUARD_EXE), "..", ".test-profile", profile, "work");
fs.mkdirSync(path.join(work, "api"), { recursive: true });
fs.mkdirSync(path.join(work, "web"), { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  const l = (c ? "PASS " : "FAIL ") + n + (x !== undefined ? "  " + JSON.stringify(x).slice(0, 400) : "");
  console.log(l);
};
(async () => {
  const c = await connect(port);
  const E = c.evaluate;
  const W = JSON.stringify(work),
    A = JSON.stringify(path.join(work, "api")),
    Wb = JSON.stringify(path.join(work, "web"));
  try {
    if (shots) fs.mkdirSync(shots, { recursive: true });
    await E(
      `(()=>{window.__news=[];if(!window.__pm0){const w=window.chrome.webview;window.__pm0=w.postMessage.bind(w);w.postMessage=s=>{try{if(typeof s==="string"&&s[0]==="J"){const o=JSON.parse(s.slice(1));if(o.t==="new")window.__news.push(o)}}catch(e){}return window.__pm0(s)}}return true})()`,
    );
    // a realistic set: Claude in api (grouped), shell in web split with a second shell
    await E(`(store.set("wsTemplates",[]),true)`); // templates from an earlier run
    // keep one fresh shell (closing the last tab would close the window)
    await E(
      `(()=>{const keep=newTab("shell",{cwd:${W}});for(const t of tabs.slice())if(t!==keep)closeTab(t);return true})()`,
    );
    await sleep(2000);
    await E(
      `(()=>{const c=newTab("claude",{cwd:${A},name:"api review",hard:true});groupSession(c,"Release");const s=newTab("shell",{cwd:${Wb}});activate(s);return true})()`,
    );
    await sleep(2500);
    await E(`(run("splitRight"),true)`);
    await sleep(2500);
    let f = await E(
      `(()=>{const d=PageExtras.workspaces.capture();return{n:d.tabs.length,panes:d.panes,claude:d.tabs.filter(t=>t.kind==="claude").length,group:d.tabs.find(t=>t.group).group}})()`,
    );
    ok(
      "capture: tabs, a split and a group",
      f.n >= 4 && f.panes.length === 1 && f.claude === 1 && f.group === "Release",
      f,
    );
    let r = await E(`PageExtras.workspaces.call("save",{name:"Release work",data:PageExtras.workspaces.capture()})`);
    ok("save (Windows account / DPAPI)", r.ok && /^[0-9a-f]{16}$/.test(r.id), r);
    const idD = r.id;
    r = await E(
      `PageExtras.workspaces.call("save",{name:"Client secret project",pass:"correct horse battery",data:PageExtras.workspaces.capture()})`,
    );
    ok("save with a passphrase", r.ok, r);
    const idP = r.id;
    r = await E(`PageExtras.workspaces.call("list")`);
    ok(
      "list shows both, with their protection",
      r.ok &&
        r.items.some(i => i.id === idD && i.mode === "dpapi") &&
        r.items.some(i => i.id === idP && i.mode === "pass"),
      r.items,
    );
    r = await E(`PageExtras.workspaces.call("open",{id:${JSON.stringify(idP)},pass:"correct horse batterY"})`);
    ok("wrong passphrase refused", !r.ok && r.code === "wrong_pass", r);
    r = await E(`PageExtras.workspaces.call("open",{id:${JSON.stringify(idD)}})`);
    ok(
      "open returns the cleaned set with the Claude conversation id",
      r.ok &&
        r.data.tabs.some(t => t.kind === "claude" && /^[0-9a-f-]{36}$/.test(t.sid || "")) &&
        r.data.panes.length === 1,
      r.data && r.data.tabs,
    );
    // UI: panel at 1400
    await E(`(PageExtras.workspaces.panel(),true)`);
    await sleep(800);
    if (shots) await c.shot(path.join(shots, "workspaces-panel-1400.png"));
    // open the passphrase one through the UI: Open shows the passphrase field
    await E(
      `(()=>{const row=[...document.querySelectorAll(".b5dlg .rowx")].find(r=>r.textContent.includes("Client secret project"));[...row.querySelectorAll("button")].find(b=>b.textContent==="Open").click();return true})()`,
    );
    await sleep(300);
    f = await E(
      `(()=>{const row=[...document.querySelectorAll(".b5dlg .rowx")].find(r=>r.textContent.includes("Client secret project"));const pw=row.querySelector("input[type=password]");return{shown:pw.style.display!=="none",focused:document.activeElement===pw}})()`,
    );
    ok("UI: a passphrase workspace asks for the passphrase", f.shown && f.focused, f);
    await E(
      `(()=>{const row=[...document.querySelectorAll(".b5dlg .rowx")].find(r=>r.textContent.includes("Client secret project"));row.querySelector("input[type=password]").value="nope nope nope";[...row.querySelectorAll("button")].find(b=>b.textContent==="Open").click();return true})()`,
    );
    await sleep(3000);
    f = await E(`[...document.querySelectorAll(".b5dlg .err")].map(e=>e.textContent).filter(Boolean)`);
    ok(
      "UI: wrong passphrase message",
      f.some(x => /wrong passphrase/.test(x)),
      f,
    );
    if (shots) await c.shot(path.join(shots, "workspaces-wrong-pass-1400.png"));
    // close everything, then restore the DPAPI workspace through the UI with the trust check
    await E(`(()=>{document.querySelector(".b5dlg").remove();for(const t of tabs.slice(1))closeTab(t);return true})()`);
    await sleep(1500);
    await E(`window.__news.length=0`);
    await E(`(PageExtras.workspaces.panel(),true)`);
    await sleep(800);
    await E(
      `(()=>{const row=[...document.querySelectorAll(".b5dlg .rowx")].find(r=>r.textContent.includes("Release work"));[...row.querySelectorAll("button")].find(b=>b.textContent==="Open").click();return true})()`,
    );
    await sleep(1200);
    f = await E(`({title:(document.querySelector(".b5dlg h2")||{}).textContent,news:window.__news.length})`);
    ok(
      "restore asks before resuming Claude conversations (nothing started yet)",
      f.title === "Resume Claude conversations?" && f.news === 0,
      f,
    );
    if (shots) await c.shot(path.join(shots, "workspaces-resume-check-1400.png"));
    await E(
      `([...document.querySelectorAll(".b5dlg button")].find(b=>b.textContent==="Resume conversations").click(),true)`,
    );
    await sleep(3000);
    f = await E(
      `({news:window.__news.map(n=>({kind:n.kind,cwd:n.cwd,args:n.args,cmd:n.cmd})),views:Panes.views().length,group:Object.values(store.get("groups",{})).includes("Release")})`,
    );
    ok(
      "restored tabs open in their folders",
      f.news.length >= 4 && f.news.some(n => n.cwd.endsWith("\\api")) && f.news.some(n => n.cwd.endsWith("\\web")),
      f.news,
    );
    ok(
      "Claude tab resumes with --resume <GUID> only",
      f.news.filter(n => n.kind === "claude").every(n => /^--resume [0-9a-f-]{36}$/.test(n.args)),
      f.news,
    );
    ok(
      "no saved command is run (cmd empty everywhere)",
      f.news.every(n => !n.cmd),
      f.news,
    );
    ok("split layout and group restored", f.views >= 1 && f.group, f);
    if (shots) await c.shot(path.join(shots, "workspaces-restored-1400.png"));
    // "start fresh": no --resume
    await E(`(()=>{for(const t of tabs.slice(1))closeTab(t);window.__news.length=0;return true})()`);
    await sleep(1500);
    await E(`(PageExtras.workspaces.panel(),true)`);
    await sleep(800);
    await E(
      `(()=>{const row=[...document.querySelectorAll(".b5dlg .rowx")].find(r=>r.textContent.includes("Release work"));[...row.querySelectorAll("button")].find(b=>b.textContent==="Open").click();return true})()`,
    );
    await sleep(1200);
    await E(
      `([...document.querySelectorAll(".b5dlg button")].find(b=>b.textContent==="Start fresh Claude sessions").click(),true)`,
    );
    await sleep(2500);
    f = await E(`window.__news.filter(n=>n.kind==="claude").map(n=>n.args)`);
    ok("'Start fresh' opens Claude without --resume", f.length === 1 && f[0] === "", f);
    // templates
    await E(`(()=>{for(const t of tabs.slice(1))closeTab(t);window.__news.length=0;return true})()`);
    await sleep(1500);
    await E(`(PageExtras.templates.openTemplate(PageExtras.templates.BUILTIN[2]),true)`);
    await sleep(3000);
    f = await E(`({news:window.__news.length,panes:Panes.layout()?Panes.layout().panes.length:0})`);
    ok("template '2x2 grid': 4 shells in one split view", f.news === 4 && f.panes === 4, f);
    if (shots) await c.shot(path.join(shots, "template-2x2-1400.png"));
    await E(
      `(()=>{for(const t of tabs.slice(1))closeTab(t);window.__news.length=0;PageExtras.templates.openTemplate(PageExtras.templates.BUILTIN[1]);return true})()`,
    );
    await sleep(3000);
    f = await E(`({kinds:window.__news.map(n=>n.kind),panes:Panes.layout()?Panes.layout().panes.length:0})`);
    ok("template 'Claude + shell split'", f.kinds.join(",") === "claude,shell" && f.panes === 2, f);
    await E(`(PageExtras.templates.saveTemplate("Two panes"),true)`);
    f = await E(`PageExtras.templates.userT()`);
    ok(
      "save current layout as template (kinds and layout only, no folders)",
      f.length === 1 && f[0].tabs.length >= 2 && !JSON.stringify(f).includes("\\\\"),
      f,
    );
    f = await E(`items().filter(i=>/^(Workspaces|Save workspace|Layout: )/.test(i.label)).map(i=>i.label)`);
    ok("palette entries", f.includes("Workspaces…") && f.includes("Layout: 2x2 grid"), f);
    // rename + delete
    r = await E(
      `PageExtras.workspaces.call("rename",{id:${JSON.stringify(idP)},name:"Client project",pass:"correct horse battery"})`,
    );
    ok("rename (passphrase workspace)", r.ok && r.name === "Client project", r);
    r = await E(`PageExtras.workspaces.call("delete",{id:${JSON.stringify(idP)}})`);
    const l2 = await E(`PageExtras.workspaces.call("list")`);
    ok("delete", r.ok && !l2.items.some(i => i.id === idP), l2.items);
  } catch (e) {
    ok("runner error " + e.message, false);
  } finally {
    try {
      await E(`(()=>{const d=document.querySelector(".b5dlg");if(d)d.remove();return true})()`);
    } catch (e) {}
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})();
