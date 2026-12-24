// Renaming tabs and groups and moving groups, in all four tab strip positions, at 1400 and 400 px. Run by
// scripts/test-rename-move.ps1. Every step is real input: mouse, drag and key events of the browser. A failing step prints the
// page's event log (focus, drag, redraws, editor removal), so the cause can be seen.
//   [--pos left,top,bottom,right] [--widths 1400,400] [--noreload]
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { profile, port } = require("./test-profile.js")("renamemove");
const arg = (k, d) => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : d;
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0,
  finished = false;
const fails = [];
process.on("exit", () => {
  if (!finished) {
    console.log("FAIL harness: the test ended early after " + pass + " passes");
    process.exitCode = 1;
  }
});
const J = JSON.stringify;
const FX = arg("fx"),
  SHOTS = arg("shots");
const POS = arg("pos", "left,top,bottom,right").split(","),
  WIDTHS = arg("widths", "1400,400").split(",").map(Number);
(async () => {
  const PORT = port,
    PROFILE = profile;
  let c = await connect(PORT);
  const ev = s => c.evaluate(s);
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
  let ctx = "";
  const dumpLog = async () => {
    try {
      const l = await ev("window.__rf?__rf.log.slice(-40):[]");
      for (const e of l) console.log("    log " + e.join(" | "));
    } catch (e) {}
  };
  const ok = async (n, cond, x) => {
    n = ctx + n;
    cond ? pass++ : fail++;
    console.log(
      (cond ? "PASS " : "FAIL ") +
        n +
        (x !== undefined && !cond ? "  (" + (typeof x === "string" ? x : J(x)) + ")" : ""),
    );
    if (!cond) {
      fails.push(n);
      await dumpLog();
    }
  };
  const shot = async n => {
    if (SHOTS) {
      fs.mkdirSync(SHOTS, { recursive: true });
      await c.shot(path.join(SHOTS, n + ".png"));
      console.log("shot " + n);
    }
  };
  const until = async (expr, ms) => {
    for (let t = 0; t < ms; t += 100) {
      if (await ev(expr)) return true;
      await sleep(100);
    }
    return false;
  };
  const width = async w => {
    await c.send("Emulation.setDeviceMetricsOverride", {
      width: w,
      height: w < 600 ? 860 : 900,
      deviceScaleFactor: 1,
      mobile: false,
    });
    await sleep(300);
    await ev("applyLayout();fitAll();true");
    await sleep(400);
  };
  // Real input
  // scroll the element into view, let the strip's arrows settle (they shift the tabs), then measure
  const pt = async (sel, fx = 0.5, fy = 0.5) => {
    if (
      !(await ev(
        `(()=>{const e=${sel};if(!e)return false;e.scrollIntoView({block:"nearest",inline:"nearest"});return true})()`,
      ))
    )
      return null;
    await sleep(200);
    return ev(
      `(()=>{const e=${sel};if(!e)return null;const r=e.getBoundingClientRect();if(!r.width||!r.height)return null;return{x:r.left+r.width*${fx},y:r.top+r.height*${fy}}})()`,
    );
  };
  const setShut = async (g, shut) => {
    if (await ev(`(()=>{const h=${headSel(g)};return !!h&&h.classList.contains("shut")!==${shut}})()`)) {
      await lclick(await pt(headSel(g) + ".querySelector('.gcar')"));
      await sleep(250);
    }
  };
  const mouse = (type, p, o = {}) =>
    c.send("Input.dispatchMouseEvent", {
      type,
      x: p.x,
      y: p.y,
      button: o.button || "none",
      buttons: o.buttons || 0,
      clickCount: o.cc || 0,
    });
  const click = async (p, button = "left", cc = 1) => {
    const b = button === "left" ? 1 : 2;
    await mouse("mousePressed", p, { button, buttons: b, cc });
    await sleep(40);
    await mouse("mouseReleased", p, { button, cc });
  };
  const dblclick = async p => {
    await mouse("mouseMoved", p);
    await sleep(60);
    await click(p, "left", 1);
    await sleep(90);
    await click(p, "left", 2);
  };
  const rclick = async p => {
    await mouse("mouseMoved", p);
    await sleep(60);
    await click(p, "right", 1);
  };
  const lclick = async p => {
    await mouse("mouseMoved", p);
    await sleep(60);
    await click(p, "left", 1);
  };
  const key = async (k, code, vk, text) => {
    await c.send("Input.dispatchKeyEvent", {
      type: text ? "keyDown" : "rawKeyDown",
      key: k,
      code,
      windowsVirtualKeyCode: vk,
      nativeVirtualKeyCode: vk,
      text,
    });
    await c.send("Input.dispatchKeyEvent", {
      type: "keyUp",
      key: k,
      code,
      windowsVirtualKeyCode: vk,
      nativeVirtualKeyCode: vk,
    });
    await sleep(60);
  };
  const enter = () => key("Enter", "Enter", 13, "\r"),
    esc = () => key("Escape", "Escape", 27);
  const type = async s => {
    for (const ch of s) {
      const vk = ch.toUpperCase().charCodeAt(0);
      await c.send("Input.dispatchKeyEvent", {
        type: "keyDown",
        key: ch,
        text: ch,
        unmodifiedText: ch,
        windowsVirtualKeyCode: vk,
      });
      await c.send("Input.dispatchKeyEvent", { type: "keyUp", key: ch, windowsVirtualKeyCode: vk });
      await sleep(45);
    }
  };
  const selectAll = () =>
    c
      .send("Input.dispatchKeyEvent", {
        type: "rawKeyDown",
        key: "a",
        code: "KeyA",
        windowsVirtualKeyCode: 65,
        modifiers: 2,
      })
      .then(() =>
        c.send("Input.dispatchKeyEvent", {
          type: "keyUp",
          key: "a",
          code: "KeyA",
          windowsVirtualKeyCode: 65,
          modifiers: 2,
        }),
      );
  let dragData = null;
  c.on("Input.dragIntercepted", p => {
    dragData = p.data;
  });
  // a real HTML5 drag: press, move (Chromium starts the drag and hands its data to us), then drag events at the target
  const drag = async (from, to, shotName, overs = 3) => {
    if (!from || !to) {
      console.log(
        "    (drag points not both on screen: " +
          J({ from, to }) +
          " strip " +
          J(
            await ev(
              `(()=>{const s=document.querySelector("#tsc");if(!s)return null;const r=s.getBoundingClientRect();return[Math.round(r.left),Math.round(r.right),Math.round(s.scrollLeft),[...document.querySelectorAll("#cards>*")].map(e=>{const b=e.getBoundingClientRect();return e.className.split(" ")[0]+":"+Math.round(b.left)+"-"+Math.round(b.right)})]})()`,
            ),
          ) +
          ")",
      );
      return false;
    }
    dragData = null;
    await c.send("Input.setInterceptDrags", { enabled: true });
    try {
      await mouse("mouseMoved", from);
      await sleep(50);
      await mouse("mousePressed", from, { button: "left", buttons: 1, cc: 1 });
      await sleep(60);
      for (let i = 1; i <= 10; i++) {
        await mouse(
          "mouseMoved",
          { x: from.x + ((to.x - from.x) * i) / 10, y: from.y + ((to.y - from.y) * i) / 10 },
          { button: "left", buttons: 1 },
        );
        await sleep(25);
        if (dragData) break;
      }
      for (let t = 0; t < 1000 && !dragData; t += 50) await sleep(50);
      if (!dragData) {
        await mouse("mouseReleased", to, { button: "left", cc: 1 });
        return false;
      }
      await c.send("Input.dispatchDragEvent", { type: "dragEnter", x: to.x, y: to.y, data: dragData });
      for (let i = 0; i < overs; i++) {
        await c.send("Input.dispatchDragEvent", { type: "dragOver", x: to.x, y: to.y, data: dragData });
        await sleep(overs > 3 ? 120 : 60);
      }
      if (shotName) await shot(shotName);
      await c.send("Input.dispatchDragEvent", { type: "drop", x: to.x, y: to.y, data: dragData });
      await sleep(80);
      await mouse("mouseReleased", to, { button: "left", cc: 1 });
      await sleep(300);
      return true;
    } finally {
      await c.send("Input.setInterceptDrags", { enabled: false });
    }
  };
  // Page probes
  const instrument = () =>
    ev(`(()=>{if(!window.__rf){window.__rf={log:[],t0:performance.now()};const L=window.__rfL=(k,x)=>{__rf.log.push([Math.round(performance.now()-__rf.t0),k,String(x).slice(0,140)]);if(__rf.log.length>400)__rf.log.splice(0,100)};
     const nm=e=>e&&e.nodeType===1?(e.tagName.toLowerCase()+(e.className&&typeof e.className==="string"?"."+e.className.split(" ").join("."):"")):String(e);
     for(const ty of ["focusin","focusout","dragstart","dragend","drop","mousedown","click","dblclick","contextmenu","keydown"])document.addEventListener(ty,e=>L(ty,nm(e.target)+(ty==="keydown"?" "+e.key:"")+(ty==="mousedown"||ty==="click"?" @"+Math.round(e.clientX)+","+Math.round(e.clientY)+" d"+e.detail:"")+(ty==="focusout"?" -> "+nm(e.relatedTarget):"")),true);
     new MutationObserver(ms=>{for(const m of ms)for(const n of m.removedNodes)if(n.nodeType===1&&(n.matches(".tin,.gin")||n.querySelector&&n.querySelector(".tin,.gin")))L("editor-removed",nm(n))}).observe(document.body,{childList:true,subtree:true})}
    if(!window.drawCards.__rf){const d0=window.drawCards;window.drawCards=function(){window.__rfL("drawCards",(new Error().stack||"").split("\\n").slice(2,5).map(s=>s.trim().replace(/https:\\/\\/app\\.term\\//,"")).join(" < "));return d0.apply(this,arguments)};window.drawCards.__rf=true}
    __rf.log.length=0;return true})()`);
  const cardSel = id => `document.querySelector('#cards .card[data-id="${id}"]')`;
  const nameSel = id =>
    `document.querySelector('#cards .card[data-id="${id}"] .a>span, #cards .card[data-id="${id}"] .a>input')`;
  const headSel = g =>
    `[...document.querySelectorAll('#cards .ghead')].find(h=>{const n=h.querySelector('.gname,.gin');return n&&(n.value||n.textContent)===${J(g)}})`;
  const editorFocused = cls => ev(`!!(document.activeElement&&document.activeElement.matches(".${cls}"))`);
  const editorValue = cls => ev(`(()=>{const i=document.querySelector("#cards .${cls}");return i?i.value:null})()`);
  const groupOrder = () =>
    ev(
      `[...document.querySelectorAll('#cards .ghead')].map(h=>{const n=h.querySelector('.gname,.gin');return n.value||n.textContent})`,
    );
  const tabName = id =>
    ev(`(()=>{const t=byId[${id}];return t?{name:t.name,custom:!!t.custom,title:tabTitle(t)}:null})()`);
  const menuItem = async label => {
    const p = await pt(`[...document.querySelectorAll('#menu.on > div')].find(d=>d.textContent.trim()===${J(label)})`);
    if (!p) return false;
    await lclick(p);
    await sleep(250);
    return true;
  };
  const showList = async pos => {
    if (await ev("NARROW()&&showExp")) {
      await ev("toggleExp();true");
      await sleep(300);
    }
    if ((pos === "left" || pos === "right") && (await ev("NARROW()"))) {
      if (!(await ev("showSide"))) {
        const p = await pt(`$("#bSide")`);
        if (p) await lclick(p);
        else await ev("toggleSide();true");
        await sleep(400);
      }
    }
  };
  // a Claude session publishes its topic as the terminal title many times a minute (the spinner glyph changes):
  // app.js -> onTitleChange -> refreshTab -> drawCards. This is the redraw that hit the live window while renaming.
  const churn = on =>
    ev(
      on
        ? `(()=>{clearInterval(window.__churn);let n=0;window.__churn=setInterval(()=>{const t=tabs.find(x=>x.id===window.__churnId);if(t)t.term.write("\\x1b]0;"+("\\u2733\\u2736\\u273b\\u273d"[n++%4])+" Mixing the encore set\\x07")},300);return true})()`
        : "clearInterval(window.__churn);true",
    );

  try {
    await width(1400);
    // fixture: 4 shell sessions in a scratch folder, 2 groups made through the real menu
    await ev(`(()=>{for(const t of tabs.slice(1))closeTab(t);return true})()`);
    await sleep(600);
    for (let i = 0; i < 3; i++) {
      await ev(`newTab("shell",{cwd:${J(FX)}});true`);
      await sleep(700);
    }
    await until("tabs.length>=4&&tabs.every(t=>t.cwd)", 15000);
    const ids = await ev("tabs.map(t=>t.id)");
    const [A, B, C, D] = ids;
    await ev(`window.__churnId=${D};true`);
    await ok("fixture: 4 sessions", ids.length === 4, ids);
    await ev(`setTabPosition("left");true`);
    await sleep(300);
    await instrument();
    // group 1 = A + B, group 2 = C, D loose (later a Claude-like title churn)
    await rclick(await pt(cardSel(A)));
    await sleep(250);
    await menuItem("Move to new group");
    // "Move to new group" opens the group name editor straight away: type the name there (this is itself a rename)
    let opened = await until(`!!document.querySelector("#cards .gin")`, 1500);
    await sleep(250);
    const focused0 = await editorFocused("gin");
    await ok("new group: name editor opens focused", opened && focused0, { opened, focused0 });
    if (opened) {
      await selectAll();
      await type("Tour visuals");
      await enter();
      await sleep(300);
    }
    let g1 = (await groupOrder())[0];
    await ok("new group: typed name 'Tour visuals' kept", g1 === "Tour visuals", await groupOrder());
    if (!g1) throw new Error("no group made");
    await rclick(await pt(cardSel(B)));
    await sleep(250);
    await menuItem("Move to " + g1);
    await sleep(300);
    await ev("closeOverlays&&$('#menu').classList.remove('on');true");
    await rclick(await pt(cardSel(C)));
    await sleep(250);
    await menuItem("Move to new group");
    opened = await until(`!!document.querySelector("#cards .gin")`, 1500);
    await sleep(250);
    if (opened) {
      await selectAll();
      await type("Studio notes");
      await enter();
      await sleep(300);
    }
    let order = await groupOrder();
    await ok(
      "fixture: 2 groups made through the menu",
      order.length === 2 && ["Tour visuals", "Studio notes"].every(g => order.includes(g)),
      order,
    );
    const G = { a: order[0], b: order[1] };
    await ev("active&&active.term.focus();true");

    let n = 0;
    for (const w of WIDTHS)
      for (const pos of POS) {
        ctx = `[${pos} ${w}] `;
        n++;
        try {
          await ev(`setTabPosition(${J(pos)});true`);
          await width(w);
          await showList(pos);
          await instrument();
          await sleep(600); // layout settles
          await ok("list visible", !!(await pt(cardSel(A))), await ev("document.body.className"));
          // 1. double-click the tab name, type, Enter
          let nm = `Setlist build ${n}`;
          // (narrow window, side panel: the panel is an overlay that closes when a session is picked, by design, so the
          // first click of a double-click would close it; there the menu's Rename is the way, tested the same)
          const overlay = (pos === "left" || pos === "right") && (await ev("NARROW()"));
          await showList(pos);
          if (overlay) {
            await rclick(await pt(cardSel(A)));
            await sleep(250);
            await menuItem("Rename");
          } else await dblclick(await pt(nameSel(A)));
          await sleep(250);
          await showList(pos);
          let open = await ev(`!!document.querySelector("#cards .tin")`),
            foc = await editorFocused("tin");
          await ok("tab dblclick: editor open and focused", open && foc, { open, foc });
          if (w === WIDTHS[0] || pos === "left") await shot(`tab-editor-${pos}-${w}`);
          await sleep(600); // the user's "before I can type": still open after a moment?
          await ok(
            "tab dblclick: editor still open 600 ms later",
            (await ev(`!!document.querySelector("#cards .tin")`)) && (await editorFocused("tin")),
          );
          await selectAll();
          await type(nm);
          await ok(
            "tab dblclick: typed text is in the editor",
            (await editorValue("tin")) === nm,
            await editorValue("tin"),
          );
          await enter();
          await sleep(300);
          let tn = await tabName(A);
          await ok("tab dblclick: Enter commits the name", tn && tn.name === nm && tn.custom, tn);
          await ok("tab dblclick: editor closed after Enter", !(await ev(`!!document.querySelector("#cards .tin")`)));
          // 2. menu > Rename, then Esc cancels
          await showList(pos);
          await rclick(await pt(cardSel(B)));
          await sleep(250);
          await menuItem("Rename");
          await showList(pos);
          await sleep(200);
          const bBefore = await tabName(B);
          await ok("tab menu Rename: editor open and focused", await editorFocused("tin"));
          await type("throwaway");
          await esc();
          await sleep(300);
          const bAfter = await tabName(B);
          await ok(
            "tab Esc: cancels (name unchanged, editor closed)",
            J(bBefore) === J(bAfter) && !(await ev(`!!document.querySelector("#cards .tin")`)),
            { bBefore, bAfter },
          );
          // 3. rename survives redraws while editing (Claude title churn + busy flag)
          await churn(true);
          await sleep(800); // the first retitle turns the churn tab into a Claude tab (its card changes size)
          await showList(pos);
          await rclick(await pt(cardSel(B)));
          await sleep(250);
          await menuItem("Rename");
          await showList(pos);
          await sleep(200);
          await ok(
            "tab menu Rename (during redraws): the editor is on the right tab",
            await ev(`!!document.querySelector('#cards .card[data-id="${B}"] .tin')`),
          );
          await selectAll();
          await type("Mastering");
          await ev(`(()=>{const t=byId[${C}];t.busy=true;drawCards();t.busy=false;return true})()`);
          await sleep(700);
          await type(" pass");
          const vChurn = await editorValue("tin"),
            fChurn = await editorFocused("tin");
          await ok(
            "tab rename survives title/busy redraws: still open, focused, text kept",
            vChurn === "Mastering pass" && fChurn,
            { vChurn, fChurn },
          );
          await shot(`tab-rename-while-redrawing-${pos}-${w}`);
          await enter();
          await sleep(300);
          await churn(false);
          tn = await tabName(B);
          await ok("tab rename during redraws: Enter commits", tn && tn.name === "Mastering pass" && tn.custom, tn);
          // 4. group: double-click the group name, type, Enter
          order = await groupOrder();
          const gx = order[0],
            gNew = gx.replace(/ \d+$/, "") + " " + n; // always a new, unique name
          await showList(pos);
          await dblclick(await pt(headSel(gx) + ".querySelector('.gname')"));
          await sleep(250);
          await showList(pos);
          const gOpen = await ev(`!!document.querySelector("#cards .gin")`),
            gFoc = await editorFocused("gin");
          await ok("group dblclick: editor open and focused", gOpen && gFoc, { gOpen, gFoc });
          if (w === WIDTHS[0] || pos === "left") await shot(`group-editor-${pos}-${w}`);
          await churn(true);
          await sleep(600);
          await ok(
            "group dblclick: editor still open 600 ms later (with title churn)",
            (await ev(`!!document.querySelector("#cards .gin")`)) && (await editorFocused("gin")),
          );
          await selectAll();
          await type(gNew);
          await enter();
          await sleep(300);
          await churn(false);
          order = await groupOrder();
          await ok("group dblclick: Enter renames the group", order.includes(gNew) && !order.includes(gx), {
            gx,
            gNew,
            order,
          });
          G.a = order[0];
          G.b = order[1];
          // 5. group menu > Rename group, Esc cancels
          await showList(pos);
          await rclick(await pt(headSel(G.b)));
          await sleep(250);
          await menuItem("Rename group");
          await showList(pos);
          await sleep(200);
          await ok("group menu Rename: editor open and focused", await editorFocused("gin"));
          await type("zzz");
          await esc();
          await sleep(300);
          order = await groupOrder();
          await ok(
            "group Esc: cancels",
            order.includes(G.b) && !(await ev(`!!document.querySelector("#cards .gin")`)),
            order,
          );
          // 6. drag a group header onto the other group (before), then back (after); a Claude-like session keeps
          // retitling itself meanwhile (the live window always has one), so the list is redrawn during the drags
          await churn(true);
          await showList(pos);
          order = await groupOrder();
          const [first, second] = order;
          const horiz = pos === "top" || pos === "bottom";
          // a ~400 px strip cannot show two expanded groups at once: there both are collapsed to chips first (real clicks),
          // so the dragged chip and the drop target are on screen together (the strip's edge auto-scroll is not tested)
          const fold = horiz && w < 600;
          if (fold) {
            await setShut(first, true);
            await setShut(second, true);
          }
          // source and target both on screen; in a strip, scrolled so both sit away from the 36 px edge auto-scroll zones
          const pair = async (fs, ts, tfx = 0.5, tfy = 0.5) => {
            await pt(ts);
            await pt(fs);
            await ev(`(()=>{const a=${fs},b=${ts},sc=b&&b.closest("#tsc");if(!a||!sc)return true;const ra=a.getBoundingClientRect(),rb=b.getBoundingClientRect(),vr=sc.getBoundingClientRect();
          sc.scrollLeft+=((Math.min(ra.left,rb.left)+Math.max(ra.right,rb.right))/2)-((vr.left+vr.right)/2);return true})()`);
            await sleep(300);
            // a point is refused (null) when it would sit in an edge auto-scroll zone of the strip
            // (in a strip the point is moved inside the safe band but kept in the same half of the element, so "before" and
            // "after" mean the same thing)
            const m = (
              sel,
              px,
              py,
            ) => `(()=>{const e=${sel};if(!e)return null;const r=e.getBoundingClientRect();let x=r.left+r.width*${px};const y=r.top+r.height*${py},sc=e.closest("#tsc");
          if(sc){const vr=sc.getBoundingClientRect(),canL=sc.scrollLeft>0,canR=sc.scrollLeft+sc.clientWidth<sc.scrollWidth-1;   // an edge zone only scrolls if there is room
            const lo=Math.max(canL?vr.left+40:vr.left+2,r.left+3),hi=Math.min(canR?vr.right-40:vr.right-2,r.right-3);x=Math.min(Math.max(x,lo),hi);
            const mid=r.left+r.width/2;if(lo>hi||(${px}<0.5&&x>=mid)||(${px}>0.5&&x<=mid))return null}return{x,y}})()`;
            return [await ev(m(fs, 0.5, 0.5)), await ev(m(ts, tfx, tfy))];
          };
          let [from, to] = await pair(headSel(second), headSel(first), horiz ? 0.15 : 0.5, horiz ? 0.5 : 0.2);
          const started = await drag(from, to, w === WIDTHS[0] || pos === "left" ? `group-drag-${pos}-${w}` : null);
          order = await groupOrder();
          await ok("group drag: drag starts on the header", started);
          await ok("group drag: dropping before the first group moves it up", J(order) === J([second, first]), order);
          await shot(`group-after-drop-${pos}-${w}`);
          await ok(
            "group drag: order persisted",
            J(await ev(`store.get("tord")`)) === J(await ev("tabs.map(t=>t.id)")),
          );
          await showList(pos);
          [from, to] = await pair(headSel(second), headSel(first), horiz ? 0.85 : 0.5, horiz ? 0.5 : 0.8);
          await drag(from, to);
          order = await groupOrder();
          await ok("group drag: dropping after moves it back down", J(order) === J([first, second]), order);
          // 7. a collapsed group moves too (the first one collapsed, the other expanded unless the strip is narrow)
          await setShut(first, true);
          if (!fold) await setShut(second, false);
          await showList(pos);
          [from, to] = await pair(headSel(first), headSel(second), horiz ? 0.85 : 0.5, horiz ? 0.5 : 0.8);
          await drag(from, to);
          order = await groupOrder();
          await ok("group drag: a collapsed group moves", J(order) === J([second, first]), order);
          await ok(
            "group drag: the collapsed group stays collapsed",
            await ev(`${headSel(first)}.classList.contains("shut")`),
          );
          if (!fold) await setShut(first, false);
          // 8. tab drag regressions: loose tab D onto a group header joins it, then drag it to the empty tail to ungroup
          await showList(pos);
          // 8a. plain tab drag: the 2nd of two neighbouring cards dropped on the first one's front half goes in front of it
          if (!fold) {
            const nb = await ev(
              `(()=>{const cs=[...document.querySelectorAll("#cards .card[data-id]")];for(let i=0;i+1<cs.length;i++){const a=byId[+cs[i].dataset.id],b=byId[+cs[i+1].dataset.id];if(((store.get("groups")||{})[a.id]||"")===((store.get("groups")||{})[b.id]||""))return[a.id,b.id]}return null})()`,
            );
            if (nb) {
              [from, to] = await pair(cardSel(nb[1]), cardSel(nb[0]), horiz ? 0.2 : 0.5, horiz ? 0.5 : 0.25);
              await drag(from, to);
              const ord = await ev("tabs.map(t=>t.id)");
              await ok(
                "tab drag onto a tab reorders (dropped in front)",
                ord.indexOf(nb[1]) === ord.indexOf(nb[0]) - 1,
                { nb, ord },
              );
              await ok("tab reorder persisted (tord)", J(await ev(`store.get("tord")`)) === J(ord));
            } else await ok("tab reorder: two neighbouring tabs found", false);
          }
          if (await ev(`!!(store.get("groups")||{})[${D}]`)) {
            await ev(`(()=>{for(const h of document.querySelectorAll("#cards .ghead.shut"))h.click();return true})()`);
            await sleep(200);
            await rclick(await pt(cardSel(D)));
            await sleep(250);
            await menuItem("Remove from group");
            await sleep(300);
            if (fold) {
              await setShut(first, true);
              await setShut(second, true);
            }
          } // D loose again (an earlier step may have left it grouped)
          const tg = (await groupOrder())[0]; // the group next to the loose tab (both on screen in a narrow strip)
          [from, to] = await pair(cardSel(D), headSel(tg));
          await drag(from, to);
          await ok(
            "tab drag onto a group header still joins the group",
            (await ev(`(store.get("groups")||{})[${D}]`)) === tg,
            await ev(`store.get("groups")`),
          );
          await showList(pos);
          if (fold) await setShut(tg, false); // D is inside the group now: show it
          [from, to] = await pair(cardSel(D), `document.querySelector('#cards .gtail')`);
          if (fold && (!from || !to))
            console.log(
              "SKIP " +
                ctx +
                "tab drag to the list end: the tab and the list end do not fit on a 400 px strip together (needs the edge auto-scroll, not driven here)",
            );
          else {
            await drag(from, to);
            await ok(
              "tab drag to the list end ungroups",
              !(await ev(`(store.get("groups")||{})[${D}]`)),
              await ev(`store.get("groups")`),
            );
          }
          if (fold) await setShut(second, false);
          await churn(false);
          await ev("$('#menu').classList.remove('on');true");
          if (w === WIDTHS[0] || pos === "left") await shot(`list-${pos}-${w}`);
        } catch (e) {
          await ok("no harness error", false, String((e && e.message) || e));
          await churn(false);
          await ev("$('#menu').classList.remove('on');true");
        }
        await ev(
          `(()=>{for(let i=0;i<4;i++){const h=document.querySelector("#cards .ghead.shut");if(!h)break;h.click()}return true})()`,
        ); // cleanup: every group open again
      }
    // Extras at 1400, left, with the Claude-like title churn running the whole time
    ctx = "[extras left 1400] ";
    let encore = null;
    try {
      await ev(`setTabPosition("left");true`);
      await width(1400);
      await showList("left");
      await instrument();
      await sleep(500);
      await churn(true);
      await sleep(700);
      // a) rename the Claude-kind tab itself (its title keeps changing): the typed name must win, now and after restart
      await rclick(await pt(cardSel(D)));
      await sleep(250);
      await menuItem("Rename");
      await sleep(250);
      await selectAll();
      await type("Encore mix notes");
      await enter();
      await sleep(900);
      encore = await ev(`tabTitle(byId[${D}])`);
      await ok(
        "Claude tab renamed while it retitles itself: typed name shown",
        encore === "Encore mix notes" && (await ev(`byId[${D}].kind==="claude"`)),
        { encore, kind: await ev(`byId[${D}].kind`) },
      );
      // b) the palette's "Rename session" (app.js ask() dialog, outside the list) still works during the churn
      await lclick(await pt(nameSel(C)));
      await sleep(400);
      await lclick(await pt(`$("#sbox")`));
      await sleep(400);
      await type("Rename session");
      await sleep(300);
      await enter();
      await sleep(500);
      const dlg = await ev(
        `!!document.activeElement&&document.activeElement.tagName==="INPUT"&&!document.activeElement.closest("#cards")`,
      );
      await ok("palette Rename session: dialog input focused", dlg);
      if (dlg) {
        await selectAll();
        await type("Lyric sheet");
        await enter();
        await sleep(500);
      }
      await ok(
        "palette Rename session: name committed",
        await ev(`byId[${C}].name==="Lyric sheet"&&byId[${C}].custom`),
        await tabName(C),
      );
      // c) a real drag of a session from the list onto the terminal's right edge makes a split (panes drop zone)
      await lclick(await pt(nameSel(A)));
      await sleep(400);
      const mr = await ev(
        `(()=>{const r=document.querySelector("#main").getBoundingClientRect();return{x:r.right-40,y:r.top+r.height/2}})()`,
      );
      await drag(await pt(cardSel(B)), mr, "split-drag-left-1400", 12);
      await ok(
        "list -> terminal drag: dropped session is split with the active one",
        await until(`!!byId[${B}].view&&byId[${B}].view===byId[${A}].view`, 3000),
        await ev(`[!!byId[${B}].view,!!byId[${A}].view]`),
      );
      await ok(
        "list -> terminal drag: split badge shown once on the card",
        await ev(`document.querySelectorAll('#cards .card[data-id="${B}"] .psb').length===1`),
      );
      await rclick(await pt(cardSel(B)));
      await sleep(250);
      await menuItem("Close splits (keep the sessions)");
      await sleep(600);
      // d) group menu > Open this group as splits
      const grp = (await groupOrder()).find(g => true);
      const members = await ev(`tabs.filter(t=>(store.get("groups")||{})[t.id]===${J(grp)}).map(t=>t.id)`);
      await rclick(await pt(headSel(grp)));
      await sleep(250);
      await menuItem("Open this group as splits");
      await sleep(1200);
      await ok(
        "group menu > Open this group as splits: members share one view",
        members.length >= 2 &&
          (await ev(
            `(()=>{const ids=${J(members)};const v=byId[ids[0]].view;return !!v&&ids.every(i=>byId[i].view===v)})()`,
          )),
        members,
      );
      await shot("group-as-splits-left-1400");
      await rclick(await pt(headSel(grp)));
      await sleep(250);
      await menuItem("Close splits");
      await sleep(600);
    } catch (e) {
      await ok("no harness error", false, String((e && e.message) || e));
    }
    await churn(false);
    await ev("$('#menu').classList.remove('on');closeOverlays&&closeOverlays();true");
    ctx = "";
    // persistence: reload the window, names and group order come back
    if (!process.argv.includes("--noreload")) {
      const want = { a: await tabName(A), b: await tabName(B), order: await groupOrder() };
      await sleep(1200); // saveTabs is debounced 700 ms
      // a page reload does not get the session list again, so close THIS test window (its session host keeps the
      // sessions) and start it again on the same isolated profile: names come back from tabs.json, groups from storage
      try {
        await ev(`J({t:"quit",force:true});true`);
      } catch (e) {}
      try {
        c.close();
      } catch (e) {}
      for (let t = 0; t < 20000; t += 300) {
        try {
          await fetch(`http://127.0.0.1:${PORT}/json`);
          await sleep(300);
        } catch (e) {
          break;
        }
      }
      require("child_process").spawnSync(
        "powershell",
        ["-NoProfile", "-File", path.join(__dirname, "..", "scripts", "test-instance.ps1"), "-Profile", PROFILE],
        { windowsHide: true, stdio: "ignore" },
      );
      for (let t = 0; t < 30000; t += 500) {
        await sleep(500);
        try {
          c = await connect(PORT);
          break;
        } catch (e) {}
      }
      await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
      await ok(
        "window restarted on the same profile",
        await until("typeof tabs!=='undefined'&&tabs.length>=4", 20000),
        await ev("typeof tabs!=='undefined'&&tabs.length"),
      );
      await sleep(1000);
      await ev(`setTabPosition("left");true`);
      await width(1400);
      const got = { a: await tabName(A), b: await tabName(B), order: await groupOrder() };
      await ok(
        "reload: tab names persist",
        got.a && got.b && got.a.name === want.a.name && got.a.custom && got.b.name === want.b.name,
        { want, got },
      );
      await ok("reload: group names and order persist", J(got.order) === J(want.order), {
        want: want.order,
        got: got.order,
      });
      if (encore) {
        // the Claude tab keeps retitling after the restart: the name typed before the restart must still win
        await ev(`window.__churnId=${D};true`);
        await churn(true);
        await sleep(1500);
        await churn(false);
        const t = await ev(
          `(()=>{const t=byId[${D}];return t?{kind:t.kind,title:t.title,shown:tabTitle(t),custom:!!t.custom}:null})()`,
        );
        await ok(
          "reload: renamed Claude tab keeps the typed name (tabs.json hard)",
          t && t.shown === "Encore mix notes" && t.custom,
          t,
        );
      }
      await shot("after-reload-left-1400");
    }
  } catch (e) {
    console.log("FAIL harness error: " + ((e && e.stack) || e));
    fail++;
  } finally {
    try {
      await churn(false);
      await c.send("Emulation.clearDeviceMetricsOverride");
    } catch (e) {}
    c.close();
  }
  finished = true;
  console.log(
    `\nRENAME AND MOVE: ${pass} passed, ${fail} failed` +
      (fails.length ? "\n  failed: " + fails.join("\n  failed: ") : ""),
  );
  process.exitCode = fail ? 1 : 0;
})();
