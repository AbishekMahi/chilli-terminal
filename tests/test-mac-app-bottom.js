// The real Mac app: text starts at the bottom and grows upwards; long output, clear, a program with the whole screen, a look
// back into the history, and the mouse all work as before.
//   node tests/test-mac-app-bottom.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const path = require("path");
const t = require("./mac-app.js").create("bottom", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, key } = t;

const SCR = "active.term.element.querySelector('.xterm-screen')";
const down = `(parseFloat((${SCR}.style.translate||'0 0').split(' ')[1])||0)`;
// free pixels between the row of the cursor and the end of the screen area
const below = `(()=>{const s=${SCR}.getBoundingClientRect(),h=s.height/active.term.rows,p=active.el.getBoundingClientRect();return Math.round((p.bottom-(s.top+(active.term.buffer.active.cursorY+1)*h))/h*10)/10})()`;
async function shot(name) {
  if (process.env.SHOTS) await t.send(`SHOT ${path.join(process.env.SHOTS, name + ".png")}`);
}

async function main() {
  await t.start();
  const id = await ev("active.id"),
    run = line => t.put(id, line + "\r");
  await t.prompt(id);

  await step("a new terminal", async () => {
    ok("the prompt is at the bottom", (await ev(down)) > 0 && (await ev(below)) < 2, [await ev(down), await ev(below)]);
    const first = await ev(down);
    await run("echo one; echo two; echo three");
    ok("output grows upwards", await until(`${down}<${first}&&${below}<2`), [first, await ev(down), await ev(below)]);
    await shot("bottom-few");
  });

  await step("the mouse", async () => {
    await run("echo pick-me");
    const row =
      "(()=>{const b=active.term.buffer.active;for(let i=active.term.rows-1;i>=0;i--)if(b.getLine(b.baseY+i).translateToString(true)==='pick-me')return i;return -1})()";
    await until(row + ">=0");
    const p = await ev(
      `(()=>{const s=${SCR}.getBoundingClientRect();return{x:s.left+20,y:s.top+(${row}+.5)*s.height/active.term.rows}})()`,
    );
    await t.send(`CLICK ${p.x} ${p.y}`);
    await t.send(`CLICK ${p.x} ${p.y}`);
    await ev(
      `(()=>{const o={bubbles:true,cancelable:true,clientX:${p.x},clientY:${p.y},button:0,buttons:1,detail:2,view:window},e=document.elementFromPoint(${p.x},${p.y});e.dispatchEvent(new MouseEvent('mousedown',o));document.dispatchEvent(new MouseEvent('mouseup',{...o,buttons:0}));return true})()`,
    );
    ok(
      "a double click takes the word under it",
      await until("/^pick/.test(active.term.getSelection())"),
      await ev("active.term.getSelection()"),
    );
    await ev("(active.term.clearSelection(),true)");
  });

  await step("long output, history and clear", async () => {
    await run("seq 1 300");
    ok("a full screen is not moved", await until(`active.term.buffer.active.baseY>200&&${down}===0`), await ev(down));
    await run("printf '\\033[H\\033[2J'"); // the history stays, unlike with clear
    ok("after clear the prompt is at the bottom", await until(`${down}>0&&${below}<2`), [
      await ev(down),
      await ev(below),
    ]);
    await ev("(active.term.scrollLines(-20),true)");
    ok("a look back shows the history in place", await until(down + "===0"), await ev(down));
    await ev("(active.term.scrollToBottom(),true)");
    ok("and back at the end", await until(down + ">0"));
  });

  await step("a program with the whole screen", async () => {
    await run("vim -u NONE");
    ok("vim fills the window from the top", await until(`active.term.buffer.active.type==='alternate'&&${down}===0`));
    await shot("bottom-vim");
    await t.put(id, "\x1b:q!\r");
    ok(
      "after vim the prompt is at the bottom",
      await until(`active.term.buffer.active.type==='normal'&&${down}>0&&${below}<2`),
    );
  });

  await step("split", async () => {
    await key("cmd+d");
    await t.sleep(700);
    await key("enter");
    await until("!!active.view");
    await t.sleep(1500);
    ok("a new pane starts at the bottom too", await until(`${down}>0&&${below}<2`), [await ev(down), await ev(below)]);
    await shot("bottom-split");
  });
  await step("the status bar", async () => {
    // the empty rows below the prompt end at the edge of the pane
    ok(
      "the status bar stays free",
      await ev(
        "(()=>{const r=$('#status').getBoundingClientRect();for(let x=r.left+4;x<r.right-4;x+=20){const e=document.elementFromPoint(x,r.top+r.height/2);if(!e||!e.closest('#status'))return false}return true})()",
      ),
    );
  });
  ok("no page error", !(await ev("(window.__errs||[]).length")), await ev("window.__errs"));
}
t.run(main);
