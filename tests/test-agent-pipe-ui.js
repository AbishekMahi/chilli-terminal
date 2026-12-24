// The window-control pipe with a real window: requests go through tests/ui-client.js, results are checked on the page.
// Run by scripts/test-agent-pipe.ps1.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const ui = require("./ui-client.js");
const arg = k => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : undefined;
};
const phase = arg("phase"),
  work = arg("work"),
  data = arg("data"),
  shots = arg("shots");
const P = phase === "cmd" ? "agentpipecmd" : "agentpipe";
const { port } = require("./test-profile.js")(P);
let pass = 0,
  fail = 0;
const lines = [];
const ok = (name, c, x) => {
  const l = (c ? "PASS " : "FAIL ") + name + (!c && x !== undefined ? "  " + JSON.stringify(x).slice(0, 600) : "");
  lines.push(l);
  console.log(l);
  c ? pass++ : fail++;
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
(async () => {
  const c = await connect(port);
  const ev = js => c.evaluate(js);
  const until = async (js, ms = 10000) => {
    const end = Date.now() + ms;
    while (Date.now() < end) {
      try {
        const v = await ev(js);
        if (v) return v;
      } catch (e) {}
      await sleep(150);
    }
    return null;
  };
  const screen = id =>
    ev(
      `(()=>{const t=byId[${id}];if(!t)return"";const b=t.term.buffer.active,s=[];for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l)s.push(l.translateToString(true))}return s.join("\\n")})()`,
    );
  const type = (id, s) => ev(`post("I${id}\\n"+${JSON.stringify(s)});true`);
  const waitScreen = async (id, re, ms = 15000) => {
    const end = Date.now() + ms;
    while (Date.now() < end) {
      const s = await screen(id);
      if (re.test(s)) return s;
      await sleep(200);
    }
    return await screen(id);
  };
  const call = o => ui.call(P, o);
  const shot = async name => {
    if (!shots) return;
    fs.mkdirSync(shots, { recursive: true });
    await c.shot(path.join(shots, name));
    lines.push("shot " + name);
  };
  await until("typeof tabs!=='undefined'&&tabs.length>0&&!!byId[tabs[0].id].term", 20000);
  await sleep(1500);
  const audit = () => {
    try {
      return fs.readFileSync(path.join(data, "local", "logs", "ui-agent-audit.log"), "utf8");
    } catch (e) {
      return "";
    }
  };

  if (phase === "off") {
    const h = await call({ op: "hello" });
    ok(
      "off: hello answers, enabled=false, screenshot=false, app Chilli",
      h.ok &&
        h.data.enabled === false &&
        h.data.screenshot === false &&
        h.data.app === "Chilli" &&
        /^\d+\.\d+\.\d+$/.test(h.data.appVersion),
      h,
    );
    const id = await ev("tabs[0].id");
    const f = await call({ op: "fence", sessions: [id, 9999] });
    ok(
      "off: fence works with the switch off (known session known, unknown id known=false)",
      f.ok &&
        f.data.sessions[0].known === true &&
        f.data.sessions[0].asking === false &&
        f.data.sessions[1].known === false,
      f,
    );
    for (const op of ["state", "split", "focus", "processes", "screenshot"]) {
      const r = await call({ op, session: id, side: "right", kind: "shell" });
      ok("off: " + op + " refused (disabled)", !r.ok && r.error === "disabled", r);
    }
    ok("off: no chip", await ev(`$("#cUiA").classList.contains("none")`));
    ok("off: audit has the refusals", /state disabled/.test(audit()));
  }

  if (phase === "on") {
    const T = {};
    // build the scene with the UI's own functions: 3 tabs, 1 group, 1 split
    T.A = await ev("tabs[0].id");
    T.B = await ev(`withPanes().then(p=>{activate(byId[${T.A}]);return p.split("right","shell").id})`);
    T.C = await ev(`newTab("shell",{}).id`);
    await ev(`TabList.setGroup(byId[${T.C}],"Work");true`);
    await until(`tabs.every(t=>t.cwd)`, 15000);
    await sleep(800);
    const st = await call({ op: "state" });
    ok("on: state answers", st.ok, st);
    const real = await ev(
      `({ids:tabs.map(t=>t.id),active:active.id,groups:TabList.groupNames(),views:Panes.views().filter(v=>v.tree).length,theme:CFG.theme})`,
    );
    const d = st.data || {};
    ok(
      "on: state tabs = the real tabs in order (3)",
      JSON.stringify((d.tabs || []).map(t => t.id)) === JSON.stringify(real.ids) && real.ids.length === 3,
      { d: d.tabs, real },
    );
    ok("on: state activeTab = the real active tab", d.activeTab === real.active, [d.activeTab, real.active]);
    ok(
      "on: 1 group with its member",
      d.groups &&
        d.groups.length === 1 &&
        d.groups[0].name === "Work" &&
        JSON.stringify(d.groups[0].tabIds) === JSON.stringify([T.C]),
      d.groups,
    );
    ok(
      "on: 1 split view (right) with both panes",
      d.views &&
        d.views.length === 1 &&
        real.views === 1 &&
        d.views[0].tree.type === "split" &&
        d.views[0].tree.dir === "right" &&
        d.views[0].tree.a.session === T.A &&
        d.views[0].tree.b.session === T.B,
      d.views,
    );
    ok(
      "on: tab facts (kind, cwd, inSplit, viewId, alive)",
      d.tabs &&
        d.tabs[0].kind === "shell" &&
        /^[A-Z]:\\/.test(d.tabs[0].cwd) &&
        d.tabs[0].inSplit &&
        d.tabs[0].viewId === 1 &&
        !d.tabs[2].inSplit &&
        d.tabs.every(t => t.alive),
      d.tabs,
    );
    ok(
      "on: window facts (size, maximized, theme, renderer)",
      d.window &&
        d.window.width > 0 &&
        d.window.height > 0 &&
        typeof d.window.maximized === "boolean" &&
        d.window.theme === real.theme &&
        d.window.renderer === "webgl",
      d.window,
    );
    ok(
      "on: panels present",
      d.panels && d.panels.explorer && d.panels.viewer && "help" in d.panels && "activity" in d.panels,
      d.panels,
    );
    ok("on: state has no terminal text", !/PS [A-Z]:\\/.test(JSON.stringify(d)));
    ok(
      "on: chip visible with the see-label",
      await ev(
        `!$("#cUiA").classList.contains("none")&&$("#cUiA").offsetWidth>0&&/Agent access/.test($("#cUiA").textContent)&&/^An agent can control(,| and) see\\b/.test($("#cUiA").title)`,
      ),
    );
    // actions
    let r = await call({ op: "split", session: T.C, side: "right", kind: "shell" });
    T.D = r.data && r.data.newSession;
    ok(
      "split right: new session in C's view",
      r.ok && T.D && (await until(`byId[${T.D}]&&byId[${T.D}].view===byId[${T.C}].view&&active.id===${T.C}`)),
      r,
    ); // focus stays with the user's session
    ok("split right: the DOM shows 2 pane frames", await until(`document.querySelectorAll("#panes .pf").length===2`));
    await sleep(1500);
    let fd = await call({ op: "fence", sessions: [T.D] });
    ok(
      "a session the agent created is fenced (asking) until the user touches it",
      fd.data.sessions[0].asking === true && /not yet seen/.test(fd.data.sessions[0].reason || ""),
      fd,
    );
    const rect = await ev(
      `(()=>{const r=byId[${T.D}].el.getBoundingClientRect();return{x:r.left+r.width/2,y:r.top+r.height/2}})()`,
    );
    await c.send("Input.dispatchMouseEvent", {
      type: "mousePressed",
      x: rect.x,
      y: rect.y,
      button: "left",
      clickCount: 1,
    });
    await c.send("Input.dispatchMouseEvent", {
      type: "mouseReleased",
      x: rect.x,
      y: rect.y,
      button: "left",
      clickCount: 1,
    });
    fd = await call({ op: "fence", sessions: [T.D] });
    ok("after the user clicks its pane it is an ordinary session", fd.data.sessions[0].asking === false, fd);
    r = await call({
      op: "split",
      session: T.C,
      side: "down",
      kind: "claude",
      cwd: process.env.SystemRoot || "C:\\Windows",
    });
    ok("split into a folder outside the session's folder is refused", !r.ok && r.error === "refused", r);
    r = await call({ op: "split", session: T.D, side: "down", kind: "shell", cwd: work });
    T.E = r.data && r.data.newSession;
    ok(
      "split down with cwd: 3 panes, new pane in that folder",
      r.ok &&
        (await until(
          `document.querySelectorAll("#panes .pf").length===3&&byId[${T.E}].cwd.toLowerCase()===${JSON.stringify(work.toLowerCase())}`,
        )),
      r,
    );
    const vs = await call({ op: "state" });
    const v2 = vs.data.views.find(v => JSON.stringify(v.tree).includes('"session":' + T.E));
    ok(
      "state after splits: C | (D over E)",
      v2 && v2.tree.dir === "right" && v2.tree.b.dir === "down" && v2.tree.b.b.session === T.E,
      v2,
    );
    r = await call({ op: "focus", session: T.A });
    ok("focus: A active", r.ok && (await until(`active.id===${T.A}`)), r);
    r = await call({ op: "move", session: T.E, target: T.A, edge: "left" });
    ok("move E onto A's left edge (pane rearrange)", r.ok && (await until(`byId[${T.E}].view===byId[${T.A}].view`)), r);
    r = await call({ op: "move", session: T.B, index: 0 });
    ok("move B to index 0 (tab order)", r.ok && (await until(`tabs[0].id===${T.B}`)), r);
    r = await call({ op: "move", session: T.A, group: "Work" });
    ok("move A into group Work", r.ok && (await until(`TabList.groupOf(byId[${T.A}])==="Work"`)), r);
    r = await call({ op: "rename", session: T.C, name: "SecretAlpha" });
    ok("rename C", r.ok && (await until(`tabTitle(byId[${T.C}])==="SecretAlpha"`)), r);
    r = await call({ op: "rename-group", group: "Work", name: "SecretGroupX" });
    ok(
      "rename-group",
      r.ok && (await until(`TabList.groupNames().includes("SecretGroupX")&&!TabList.groupNames().includes("Work")`)),
      r,
    );
    r = await call({ op: "group", session: T.A, group: null });
    ok("group null: A ungrouped", r.ok && (await until(`TabList.groupOf(byId[${T.A}])===""`)), r);
    const file = path.join(work, "secret-notes.md");
    fs.writeFileSync(file, "# notes\n\nhello\n");
    r = await call({ op: "open-file", path: file, line: 2 });
    ok(
      "open-file: viewer tab",
      r.ok && (await until(`V.tabs.includes(${JSON.stringify(file)})&&$("#view").classList.contains("on")`)),
      r,
    );
    r = await call({ op: "open-file", path: work });
    ok(
      "open-file folder: explorer shows it",
      r.ok && (await until(`showExp&&EX.pin&&EX.pin.path===${JSON.stringify(work)}`)),
      r,
    );
    r = await call({ op: "panel", name: "explorer", open: false });
    ok("panel explorer off", r.ok && (await until(`!showExp`)), r);
    r = await call({ op: "panel", name: "explorer", open: true });
    ok("panel explorer on", r.ok && (await until(`showExp`)), r);
    r = await call({ op: "close-pane", session: T.B });
    ok(
      "close-pane of a running session refused (the window would ask)",
      !r.ok && r.error === "refused" && (await ev(`!!byId[${T.B}]&&!$("#cfm")`)),
      r,
    );
    await ev("openPalette();true");
    r = await call({ op: "focus", session: T.B });
    ok(
      "a prompt/palette is open: window_busy, nothing done",
      !r.ok && r.error === "window_busy" && (await ev(`active.id!==${T.B}`)),
      r,
    );
    r = await call({ op: "screenshot" });
    ok("screenshot while the palette is open: window_busy", !r.ok && r.error === "window_busy", r);
    await ev("closeOverlays();true");
    r = await call({ op: "screenshot" });
    ok(
      "screenshot: owner-only file in ui-shots",
      r.ok && fs.existsSync(r.data.path) && /ui-shots/.test(r.data.path) && r.data.width > 0 && r.data.height > 0,
      r,
    );
    if (r.ok) fs.writeFileSync(path.join(data, "shot-path.txt"), r.data.path);
    // CHILLI_SESSION_ID in sessions the window starts (plain shell from a split, and a Claude tab)
    await type(T.E, 'echo "CSID=$env:CHILLI_SESSION_ID TID=$env:CHILLI_TAB_ID"\r');
    ok(
      "env: PowerShell split session sees CHILLI_SESSION_ID / CHILLI_TAB_ID = its tab id",
      new RegExp("CSID=" + T.E + " TID=" + T.E + "\\b").test(await waitScreen(T.E, new RegExp("CSID=" + T.E + " "))),
      T.E,
    );
    T.K = await ev(`newTab("claude",{cwd:${JSON.stringify(work)},background:true}).id`);
    ok(
      "env: Claude tab (claude.command = fake) sees its id",
      new RegExp("FAKECLAUDE CSID=" + T.K + " TID=" + T.K).test(await waitScreen(T.K, /FAKECLAUDE/)),
      await screen(T.K),
    );
    // fence: a SHELL tab showing a Claude-style prompt is asking; cleared when it goes
    await type(T.C, "Write-Host ('Do you want ' + 'to proceed?')\r");
    let t0 = Date.now(),
      fa = null;
    while (Date.now() - t0 < 5000) {
      fa = await call({ op: "fence", sessions: [T.C] });
      if (fa.data.sessions[0].asking) break;
      await sleep(50);
    }
    ok(
      "fence: shell tab with a permission prompt on screen = asking",
      fa.data.sessions[0].asking === true && fa.data.sessions[0].kind === "shell",
      fa,
    );
    await type(T.C, "cls\r");
    await sleep(1500);
    fa = await call({ op: "fence", sessions: [T.C] });
    ok("fence: prompt gone = not asking, known", !fa.data.sessions[0].asking && fa.data.sessions[0].known, fa);
    // processes: a child process of the shell
    await type(T.A, "ping -n 25 127.0.0.1\r");
    await sleep(2500);
    r = await call({ op: "processes", session: T.A });
    const pr = r.ok && r.data.sessions[0].process;
    ok(
      "processes: the session's shell with ping as a child (image names only)",
      pr &&
        /powershell|pwsh/i.test(pr.name) &&
        pr.children.some(x => /^ping\.exe$/i.test(x.name)) &&
        !JSON.stringify(r).includes("127.0.0.1"),
      r,
    );
    r = await call({ op: "processes" });
    ok("processes: every session listed", r.ok && r.data.sessions.length === (await ev("tabs.length")), r);
    r = await call({ op: "processes", session: 9999 });
    ok("processes: unknown session", r.error === "no_such_session", r);
    // a session that ended can be closed; the last session never
    await type(T.D, "exit 3\r");
    ok("D ended (exit 3)", await until(`byId[${T.D}]&&byId[${T.D}].ended`, 10000));
    r = await call({ op: "close-pane", session: T.D });
    ok("close-pane of an ended session closes it", r.ok && (await until(`!byId[${T.D}]`)), r);
    // fence latency while 10 tabs print
    const have = await ev("tabs.length");
    for (let i = have; i < 10; i++) await ev(`newTab("shell",{cwd:${JSON.stringify(work)},background:true}).id`);
    await until("tabs.length>=10&&tabs.every(t=>t.cwd)", 20000);
    await sleep(1500);
    const ids = await ev("tabs.filter(t=>t.kind==='shell'&&!t.ended&&t.id!==" + T.A + ").map(t=>t.id)");
    for (const id of ids) await type(id, '1..600 | % { "busy line $_"; Start-Sleep -Milliseconds 5 }\r');
    await sleep(800);
    const s = await ui.session(P);
    const times = [];
    for (let i = 0; i < 120; i++) {
      const a = Date.now();
      const f = await s.call({ op: "fence", sessions: [ids[i % ids.length]] });
      times.push(Date.now() - a);
      if (!f.ok) {
        times.push(99999);
        break;
      }
    }
    s.close();
    times.sort((x, y) => x - y);
    const p50 = times[Math.floor(times.length / 2)],
      p95 = times[Math.floor(times.length * 0.95)];
    lines.push(
      "fence latency with " +
        ids.length +
        " printing tabs: p50 " +
        p50 +
        " ms, p95 " +
        p95 +
        " ms, max " +
        times[times.length - 1] +
        " ms",
    );
    ok("fence latency under load: p50 < 100 ms (p95 " + p95 + " ms)", p50 < 100, times);
    // rate limit: control ops in the last minute are counted; keep going until refused
    let okN = 0,
      limited = false;
    for (let i = 0; i < 40; i++) {
      const x = await call({ op: "focus", session: T.A });
      if (x.ok) okN++;
      else if (x.error === "rate_limited") {
        limited = true;
        break;
      }
    }
    ok("rate limit: refused with rate_limited within 30 control ops a minute", limited && okN <= 30, okN);
    const h = await call({ op: "hello" });
    ok("hello still answers while limited", h.ok && h.data.enabled);
    // audit
    const au = audit();
    ok("audit: lines written", au.split(/\r?\n/).filter(Boolean).length > 20, au.length);
    ok(
      "audit: no names, file names or paths",
      !/SecretAlpha|SecretGroupX|Work\b|secret-notes|\\\\|\.md/i.test(au.replace(/[A-Z]:file/g, "")),
      au.match(/.*(Secret|notes|\\).*/i),
    );
    ok(
      "audit: has ops, ids and codes",
      /split s=\d+ ok new=\d+/.test(au) &&
        /close-pane s=\d+ refused/.test(au) &&
        /focus s=\d+ window_busy/.test(au) &&
        /rate_limited/.test(au) &&
        /open-file path=[A-Z]:file ok/.test(au),
    );
    await ev(
      `(()=>{const b=[...document.querySelectorAll("button")].find(x=>x.textContent==="Skip");if(b)b.click();return true})()`,
    );
    await sleep(400);
    await shot("chip-1400.png");
    await ev(`openSettings("system");true`);
    await sleep(500);
    await ev(
      `(()=>{const b=document.querySelector("#set .sb");const x=document.getElementById("uiaToggle");if(x)x.scrollIntoView({block:"center"});return true})()`,
    );
    await sleep(300);
    ok(
      "settings: both toggles shown and on",
      await ev(
        `!!document.getElementById("uiaToggle")&&document.getElementById("uiaToggle").classList.contains("on")&&document.getElementById("uiaShot").classList.contains("on")`,
      ),
    );
    await shot("settings-1400.png");
    await ev("closeOverlays();true");
    // a page reload must not drop the fence on a session the agent created and the user never touched
    await c.send("Page.reload", { ignoreCache: true });
    await sleep(4000);
    const c2 = await connect(port);
    const ev2 = js => c2.evaluate(js);
    for (let i = 0; i < 60 && !(await ev2("typeof tabs!=='undefined'&&tabs.length>0").catch(() => false)); i++)
      await sleep(250);
    await sleep(2000);
    const fe = await call({ op: "fence", sessions: [T.E] });
    ok(
      "after a page reload the agent-created session is still fenced",
      fe.data.sessions[0].asking === true && /not yet seen/.test(fe.data.sessions[0].reason || ""),
      fe,
    );
    c2.close();
  }

  if (phase === "narrow") {
    await sleep(800);
    await ev(
      `(()=>{const b=[...document.querySelectorAll("button")].find(x=>x.textContent==="Skip");if(b)b.click();if(showExp)toggleExp();return true})()`,
    );
    await sleep(400); // the first-run tour card and the folder panel would cover the shot
    ok(
      "narrow: chip visible (short label)",
      await ev(
        `!$("#cUiA").classList.contains("none")&&$("#cUiA").getBoundingClientRect().width>0&&$("#cUiA").getBoundingClientRect().right<=innerWidth+1&&getComputedStyle($("#cUiA .s")).display!=="none"`,
      ),
    );
    await shot("chip-400.png");
    await ev(`openSettings("system");true`);
    await sleep(500);
    await ev(
      `(()=>{const x=document.getElementById("uiaToggle");if(x)x.scrollIntoView({block:"center"});return true})()`,
    );
    await sleep(300);
    await shot("settings-400.png");
    await ev("closeOverlays();true");
    await ev(`$("#cUiA").click();true`);
    ok(
      "chip click opens the menu and turns nothing off",
      await ev(
        `!!([...document.querySelectorAll("#menu.on div")].find(d=>d.textContent.startsWith("Turn all agent access off")))&&uiAgentState().on===true`,
      ),
    );
    await ev(
      `[...document.querySelectorAll("#menu.on div")].find(d=>d.textContent.startsWith("Turn all agent access off")).click();true`,
    );
    ok("menu: turn everything off", await until(`$("#cUiA").classList.contains("none")`, 5000));
    const h = await call({ op: "hello" });
    ok("hello after turning off: enabled=false", h.ok && h.data.enabled === false, h);
    const st = await call({ op: "state" });
    ok("state after turning off: disabled", st.error === "disabled", st);
    ok("audit: user switch-off logged", /switch off \(owner\)/.test(audit()));
  }

  if (phase === "cmd") {
    const id = await ev("tabs[0].id");
    await type(id, "echo CSID=%CHILLI_SESSION_ID% TID=%CHILLI_TAB_ID%\r");
    ok(
      "env: cmd.exe session sees CHILLI_SESSION_ID / CHILLI_TAB_ID",
      new RegExp("^CSID=" + id + " TID=" + id + "\\s*$", "m").test(
        await waitScreen(id, new RegExp("^CSID=" + id, "m")),
      ),
      await screen(id),
    );
    const n = await ev(`newTab("shell",{}).id`);
    await sleep(2500);
    await type(n, "echo CSID=%CHILLI_SESSION_ID%\r");
    ok(
      "env: a second cmd tab gets its own id",
      new RegExp("^CSID=" + n + "\\s*$", "m").test(await waitScreen(n, new RegExp("^CSID=" + n, "m"))),
    );
  }

  c.close();
  if (shots)
    fs.appendFileSync(
      path.join(shots, "smoke-output.txt"),
      "--- phase " + phase + "\r\n" + lines.join("\r\n") + "\r\n",
    );
  console.log(phase + ": " + pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error("ERROR " + ((e && e.stack) || e));
  process.exit(1);
});
