// The real Mac app: its first page, shell sessions, several sessions, splits, tab positions and what stays when the window closes.
//   node tests/test-mac-app-sessions.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path");
const t = require("./mac-app.js").create("sessions");
const { ok, step, ev, until, key, type, click, button, sees, prompt, put } = t;
const J = JSON.stringify;

const ids = () => ev("tabs.map(t=>t.id)");
const active = () => ev("active&&active.id");
const panes = () => ev("active&&active.view?PaneTree.count(active.view.tree):1");
const shown = () => ev("tabs.filter(t=>t.el.classList.contains('on')).length");
const tree = () => ev("active&&active.view?JSON.stringify(PaneTree.serialise(active.view.tree)):''");
const card = id => `document.querySelector('.card[data-id="${id}"]')`;
const typingGoesTo = async (id, word) => {
  await type(`echo ${word}-$((40+2))\n`);
  return sees(id, `${word}-42`);
};

async function main() {
  // ---- first start: nothing saved, nothing to restore ----
  await t.start([]);
  await step("first page", async () => {
    ok("the start page opens", await until("!!window.startPage&&startPage.isOpen()&&!tabs.length"));
    ok(
      "it offers the agents and a plain shell",
      await until(`document.querySelectorAll('#start .sag[data-a]').length===4`),
    );
    ok(
      "it looked for the agents and found none in an empty home",
      await until(`/Not installed/.test(document.querySelector('#start').textContent)`),
      await ev("document.querySelector('#start').textContent.slice(0,400)"),
    );
    await click(`document.querySelector('#start .sag[data-a="shell"]')`);
    ok("a click on Plain shell starts a session", await until("tabs.length===1&&!startPage.isOpen()"));
    ok("its shell shows a prompt", await prompt(await active()));
  });

  const first = await active();
  await step("shell", async () => {
    ok("typed keys run a command and the output shows", await typingGoesTo(first, "TYPED"));
    await type("echo $TERM_PROGRAM/$COLORTERM\n");
    ok("the shell is told it runs in Chilli", await sees(first, "Chilli/truecolor"), await t.screen(first));
    await type("echo ONE TWO THREE");
    await key("alt+left");
    await type("X-");
    await key("enter");
    ok("Option+Left moves by a word", await sees(first, /^ONE TWO X-THREE$/m), await t.screen(first));
    await type("echo gone");
    await key("cmd+backspace");
    await type("echo KEPT-$((1+1))\n");
    ok(
      "Cmd+Backspace removes the line",
      (await sees(first, "KEPT-2")) && !/^gone/m.test(await t.screen(first)),
      await t.screen(first),
    );
    await type("sleep 30\n");
    await t.sleep(300);
    await key("ctrl+c");
    ok("Ctrl+C stops the program", await typingGoesTo(first, "AFTERC"));
    await type("cd /usr/share && pwd\n");
    ok("the folder of the session follows cd", await until(`byId[${first}].cwd==="/usr/share"`));
  });

  // ---- several sessions ----
  let second, third;
  await step("several sessions", async () => {
    await key("cmd+t");
    ok("Cmd+T opens a session", await until("tabs.length===2"));
    second = await active();
    await prompt(second);
    ok("in the folder of the one before", await until(`byId[${second}].cwd==="/usr/share"`));
    await key("cmd+t");
    await until("tabs.length===3");
    third = await active();
    await prompt(third);
    ok("each session gets its own keys", await typingGoesTo(third, "THIRD"));
    ok("and nothing of it shows elsewhere", !(await t.screen(second)).includes("THIRD"));
    await key("ctrl+tab");
    ok("Ctrl+Tab goes to the next session", await until(`active.id===${first}`), [await active(), await ids()]);
    await key("cmd+shift+[");
    ok("Cmd+Shift+[ goes back", await until(`active.id===${third}`), await active());
    await click(card(second));
    ok("a click in the list shows that session", await until(`active.id===${second}`));
  });

  await step("rename", async () => {
    await click(card(second), { right: true });
    ok("right click opens the menu of the session", await until("$('#menu').classList.contains('on')"));
    await click(`[...document.querySelectorAll('#menu > div')].find(d=>d.textContent==="Rename")`);
    await until("!!document.querySelector('#cards .tin')&&document.activeElement.classList.contains('tin')");
    await type("Build box\n");
    ok(
      "the typed name is on the card",
      await until(`byId[${second}].name==="Build box"&&${card(second)}.textContent.includes("Build box")`),
    );
  });

  await step("close with a question", async () => {
    await ev(`(activate(byId[${third}]),termFocus(),true)`);
    await key("cmd+w");
    ok(
      "Cmd+W asks before a session ends",
      await until("!!$('#cfm')&&/Close this session/.test($('#cfm').textContent)"),
    );
    await click(button("#cfm", "Cancel"));
    ok("Cancel keeps it", (await until("!$('#cfm')")) && (await ids()).length === 3);
    await key("cmd+w");
    await until("!!$('#cfm')");
    await key("escape");
    ok("Esc keeps it too", (await until("!$('#cfm')")) && (await ids()).length === 3);
    await key("cmd+w");
    await until("!!$('#cfm')");
    await click(button("#cfm", "Close"));
    ok("Close ends it", await until(`!byId[${third}]&&tabs.length===2`));
  });

  // ---- splits ----
  await step("splits", async () => {
    await ev(`(activate(byId[${first}]),termFocus(),true)`);
    await key("cmd+d");
    ok("Cmd+D splits to the right", await until("!!active.view&&PaneTree.count(active.view.tree)===2"), await tree());
    const right = await active();
    ok("both panes are visible", (await shown()) === 2);
    ok("the new pane has the keyboard", (await prompt(right)) && (await typingGoesTo(right, "RIGHT")));
    await key("cmd+alt+left");
    ok("Cmd+Option+Left focuses the left pane", await until(`active.id===${first}`), await active());
    ok("and keys go there", await typingGoesTo(first, "LEFT"));
    await key("cmd+alt+right");
    ok("Cmd+Option+Right goes back", await until(`active.id===${right}`));
    await key("cmd+shift+d");
    ok("Cmd+Shift+D splits downward", await until("PaneTree.count(active.view.tree)===3"), await tree());
    const down = await active();
    await prompt(down);
    await key("cmd+alt+up");
    ok("Cmd+Option+Up focuses the pane above", await until(`active.id===${right}`), await active());
    const cols = () => ev(`byId[${right}].term.cols`);
    const before = await cols();
    for (let i = 0; i < 4; i++) await key("cmd+ctrl+left");
    ok("Cmd+Ctrl+Left resizes the pane", await t.waitFor(async () => (await cols()) !== before), [
      before,
      await cols(),
    ]);
    const narrow = await ev(`byId[${down}].term.cols`);
    await key("cmd+shift+enter");
    ok("Cmd+Shift+Enter zooms one pane", await t.waitFor(async () => (await shown()) === 1), await shown());
    ok("the zoomed pane is wider", await until(`byId[${right}].term.cols>${narrow}`), narrow);
    await key("cmd+shift+enter");
    ok("and again shows all three", await t.waitFor(async () => (await shown()) === 3));
    // a pane dragged by its header onto another one (the page's own drop handlers)
    const was = await tree();
    const p = await ev(
      `(()=>{const p=Panes.layout().panes.find(p=>p.id===${first}),r=termsEl.getBoundingClientRect();return{x:r.left+p.x+p.w/2,y:r.top+p.y+p.h-15}})()`,
    );
    await ev(
      `(()=>{const d=new DataTransfer();d.setData("text/x-chilli-pane","${right}");const e=document.elementFromPoint(${p.x},${p.y});` +
        `for(const k of ["dragenter","dragover","drop"])e.dispatchEvent(new DragEvent(k,{dataTransfer:d,clientX:${p.x},clientY:${p.y},bubbles:true,cancelable:true}));return true})()`,
    );
    ok("a dragged pane moves to the new place", await t.waitFor(async () => (await tree()) !== was), await tree());
    ok("still three panes", (await panes()) === 3);
    await put(down, "exit\r");
    ok("`exit` closes only its pane", await until(`!byId[${down}]&&tabs.length===3`), await ids());
    ok("the other two stay split", (await ev(`PaneTree.count(byId[${first}].view.tree)`)) === 2);
    ok("no line of the closed pane stayed behind", (await shown()) === 2);
  });

  // ---- tab positions ----
  await step("tab positions", async () => {
    for (const [at, where] of [
      ["top", "r.top<m.height/2&&r.width>r.height"],
      ["bottom", "r.top>m.height/2&&r.width>r.height"],
      ["right", "r.left>m.left+m.width/2&&r.height>r.width"],
      ["left", "r.left<m.left+m.width/2&&r.height>r.width"],
    ]) {
      await key("cmd+shift+p");
      await until("$('#pal').classList.contains('on')&&document.activeElement.id==='pq'");
      await type("tab strip " + at);
      await key("enter");
      const found = await until(
        `(()=>{const c=$('#cards'),r=c.getBoundingClientRect(),m=$('#app').getBoundingClientRect();return r.width>0&&${where}&&c.querySelectorAll('.card').length===tabs.length})()`,
      );
      ok(
        `the sessions can be at the ${at}`,
        found,
        await ev("JSON.stringify([$('#cards').getBoundingClientRect(),CFG.tabs])"),
      );
    }
    await ev(`(setTabPosition("top"),true)`);
    await until("CFG.tabs.position==='top'");
  });

  // ---- what stays when the window closes ----
  await step("window closed and opened again", async () => {
    await ev(`(activate(byId[${second}]),termFocus(),true)`);
    await put(second, "clear; export MARK=still-the-same-shell; seq 1 3000; echo SEQ-$((1+1))\r");
    ok("a long output arrives", await sees(second, "SEQ-2"));
    const pid = await ev(`byId[${second}].pid||0`);
    const later = `${t.root}/later`;
    await put(second, `sleep 2; echo WHILE-$((2+3))-CLOSED; touch ${J(later)}\r`);
    const names = await ev("tabs.map(t=>[t.id,t.name,t.custom])");
    const layout = await ev(`JSON.stringify(PaneTree.serialise(byId[${first}].view.tree))`);
    // the window writes tabs.json a moment after a change
    await t.sleep(1500);
    ok("the window closes", await t.close());
    ok("the session host keeps running", t.hostPids().length === 1, t.hostPids());
    const fs = require("fs");
    ok("a program goes on while the window is closed", await t.waitFor(async () => fs.existsSync(later), 15000));
    await t.start([]);
    ok("the sessions are back", await until("tabs.length===3"), await ids());
    ok(
      "with their names",
      J(await ev("tabs.map(t=>[t.id,t.name,t.custom])")) === J(names),
      await ev("tabs.map(t=>[t.id,t.name])"),
    );
    ok(
      "and the split",
      await until(`!!byId[${first}].view&&JSON.stringify(PaneTree.serialise(byId[${first}].view.tree))===${J(layout)}`),
    );
    ok("the output from before is there", await sees(second, "SEQ-2"));
    ok("the output made while it was closed too", await sees(second, "WHILE-5-CLOSED"), await t.screen(second));
    ok("the scrollback goes far back", /(^|\n)2\n3\n4\n/.test(await t.screen(second)));
    await ev(`(activate(byId[${second}]),termFocus(),true)`);
    await type("echo $MARK\n");
    ok("it is the same shell, not a new one", await sees(second, /^still-the-same-shell$/m), [pid]);
  });

  await step("scrolling", async () => {
    await ev(`(activate(byId[${second}]),termFocus(),true)`);
    const at = () => ev("[active.term.buffer.active.viewportY,active.term.buffer.active.baseY]");
    await ev("(active.term.scrollToTop(),true)");
    ok("the history can be scrolled to its start", await until("active.term.buffer.active.viewportY===0"), await at());
    await type("echo DOWN\n");
    ok(
      "typing jumps back to the end",
      await until("active.term.buffer.active.viewportY===active.term.buffer.active.baseY"),
      await at(),
    );
    await key("cmd+k");
    ok("Cmd+K clears the history", await until("active.term.buffer.active.baseY===0"), await at());
  });

  // short and long messages reach the page in two ways (Emit in app-mac/UiMac.cs): they may never overtake each other
  await step("order of the output", async () => {
    const LINES = 4000;
    fs.writeFileSync(
      path.join(t.work, "order.js"),
      `let i = 0;
const next = () => {
  let s = "";
  for (let n = Math.random() < 0.5 ? 3 : 250; n > 0 && i < ${LINES}; n--) s += "N" + i++ + " " + "x".repeat(i % 40) + "\\n";
  process.stdout.write(s);
  if (i < ${LINES}) setTimeout(next, 20 + Math.random() * 30);
  else console.log("ORDER-" + "END");
};
next();`,
    );
    await ev(
      "(()=>{window.__sizes=[0,0];chrome.webview.addEventListener('message',e=>{if(e.data[0]==='O')__sizes[e.data.length<4096?0:1]++});return true})()",
    );
    for (let round = 1; round <= 3; round++) {
      await t.put(second, "clear\r");
      await key("cmd+k");
      await t.put(second, `node '${path.join(t.work, "order.js")}'\r`);
      await sees(second, "ORDER-END", 30000);
      const got = [...(await t.screen(second)).matchAll(/^N(\d+) /gm)].map(m => +m[1]);
      ok(`every line in its place, round ${round}`, got.length === LINES && got.every((n, i) => n === i), [
        got.length,
        got.findIndex((n, i) => n !== i),
        (await t.screen(second)).slice(-200),
      ]);
    }
    const sizes = await ev("window.__sizes");
    ok("short and long messages were mixed", sizes[0] > 20 && sizes[1] > 10, sizes);
  });

  await step("end of all sessions", async () => {
    // the window may be gone before it can answer
    await t.send("(J({t:'quitAll',force:true}),true)", 3000).catch(() => {});
    ok("Quit and end all sessions ends the window", await t.waitFor(async () => !t.running(), 15000));
    ok("and the session host", await t.waitFor(async () => !t.hostPids().length, 15000), t.hostPids());
  });
}

t.run(main);
