// The real Mac app with agents (stand-ins only, no real Claude): the "Needs you" list, the task queue, the activity view,
// keep awake and the notifications.
//   node tests/test-mac-app-agents.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const { create, copyNode } = require("./mac-app.js");
const t = create("agents", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, key, type, click, button, sees, put } = t;
const J = JSON.stringify;

const config = path.join(t.roaming, "config.json");
// the program that "claude" means from now on
async function claudeIs(script, ...words) {
  const command = [process.execPath, path.join(__dirname, script), ...words].map(w => `'${w}'`).join(" ");
  fs.writeFileSync(config, J({ startPage: false, help: { tourDone: true }, claude: { command, args: "" } }));
  if (!(await until(`CFG.claude.command===${J(command)}`))) throw new Error("config.json was not read");
}
const read = f => (fs.existsSync(f) ? fs.readFileSync(f, "utf8") : "");

async function main() {
  await t.start();
  const home = await ev("active.id");
  await t.prompt(home);

  await step("the icon follows the program", async () => {
    const work = path.join(t.root, "icon");
    fs.mkdirSync(work);
    copyNode(path.join(work, "claude"));
    const id = await t.newShell(work);
    await t.prompt(id);
    // the page notes the time itself: asking it from here is slower than the change
    await ev(
      `(()=>{const x=byId[${id}];window.__kinds=[];let k=x.kind;setInterval(()=>{if(x.kind!==k){k=x.kind;__kinds.push([k,performance.now()])}},10);return true})()`,
    );
    for (const round of [1, 2]) {
      await ev(
        `(__kinds.length=0,window.__at=performance.now(),active.term.input("./claude -e 'setTimeout(()=>{},60000)'\\r",true),true)`,
      );
      ok(`Claude starts: the tab shows it (${round})`, await until("__kinds.length===1&&__kinds[0][0]==='claude'"));
      const start = await ev("Math.round(__kinds[0][1]-__at)");
      ok(`within two seconds (${round})`, start < 2000, start + " ms");
      await t.sleep(500);
      await ev(`(__kinds.length=0,window.__at=performance.now(),active.term.input("\\x03",true),true)`);
      ok(
        `Claude ends: the tab is a shell again (${round})`,
        await until("__kinds.length===1&&__kinds[0][0]==='shell'"),
      );
      const end = await ev("Math.round(__kinds[0][1]-__at)");
      ok(`within two seconds as well (${round})`, end < 2000, end + " ms");
      console.log(`     icon: start ${start} ms, end ${end} ms`);
    }
    await ev(`(closeTab(byId[${id}]),activate(byId[${home}]),true)`);
  });

  // ---- needs you: programs called like the real agents, drawing what they draw ----
  await step("needs you", async () => {
    const work = path.join(t.root, "agents");
    fs.mkdirSync(work);
    copyNode(path.join(work, "claude"));
    fs.copyFileSync(path.join(__dirname, "fake-agent.js"), path.join(work, "fake-agent.js"));
    const keys = name =>
      read(path.join(work, name + ".keys"))
        .split("\n")
        .filter(Boolean)
        .map(x => JSON.parse(x));
    const agent = async (name, question, command) => {
      const id = await t.newShell(work);
      await ev(`(byId[${id}].name=${J(name)},byId[${id}].custom=true,drawCards(),true)`);
      await put(id, `FAKE_NAME='${name}' FAKE_CMD='${question}' ${command}\r`);
      return id;
    };
    const A = await agent("Login form", "npm run lint", "./claude fake-agent.js claude");
    const P = await agent("Printed text", "", `'${process.execPath}' fake-agent.js print`);
    await ev(`(activate(byId[${home}]),termFocus(),true)`);
    ok("a question of an agent is noticed", await until(`byId[${A}].asking`), await t.screen(A));
    ok(
      "the agent is known by its program",
      await until(`agentRuns(byId[${A}])==="claude"`),
      await ev(`agentRuns(byId[${A}])`),
    );
    ok(
      "the counter in the title bar says so",
      await until("+$('#bNeeds b').textContent>=1"),
      await ev("$('#bNeeds').textContent"),
    );
    await key("cmd+shift+y");
    const entry = name =>
      `[...document.querySelectorAll('#ny .en')].find(e=>e.querySelector('.l1 b')?.textContent.includes(${J(name)}))`;
    const answer = (name, label) =>
      `[...(${entry(name)}?.querySelectorAll('.bt button')||[])].find(b=>b.textContent===${J(label)}&&!b.disabled)`;
    ok("Cmd+Shift+Y opens the list", await until(`!!(${entry("Login form")})`));
    ok(
      "with the question and the exact command",
      await until(`(${entry("Login form")}).querySelector('pre')?.textContent==="npm run lint"`),
      await ev(`(${entry("Login form")}).innerText`),
    );
    ok(
      "a program that only prints a question gets no answer button",
      !(await ev(`!!${answer("Printed text", "Yes")}`)),
      await ev(`(${entry("Printed text")})?.innerText`),
    );
    await until(`!!${answer("Login form", "Yes")}`);
    await ev(`(${answer("Login form", "Yes")}.click(),true)`);
    await t.sleep(1000);
    ok("a click made by a script sends nothing", !keys("Login form").length, keys("Login form"));
    await click(answer("Login form", "Yes"));
    ok(
      "your click on Yes sends the answer",
      await t.waitFor(async () => keys("Login form").length),
      keys("Login form"),
    );
    ok("exactly '1', to that session only", J(keys("Login form")) === '["1"]' && !keys("Printed text").length, [
      keys("Login form"),
      keys("Printed text"),
    ]);
    ok("the question is gone", await until(`!byId[${A}].asking`));
    await ev("(NeedsYou.toggle(),true)");
    await ev(`(closeTab(byId[${P}]),closeTab(byId[${A}]),activate(byId[${home}]),true)`);
  });

  // ---- task queue ----
  await step("task queue", async () => {
    await claudeIs("fake-claude-queue.js");
    const record = path.join(t.work, "fake-rec.txt");
    const got = kind =>
      read(record)
        .split("\n")
        .filter(Boolean)
        .map(x => JSON.parse(x))
        .filter(x => x[0] === kind)
        .map(x => x[1]);
    await key("cmd+shift+l");
    ok("Cmd+Shift+L starts a Claude session", await until("tabs.length===2&&active.kind==='claude'"));
    const id = await ev("active.id");
    ok("the stand-in is ready", await sees(id, "Ready.", 30000), await t.screen(id));
    await ev("(queueOpen(active),true)");
    await until("!!$('#qov textarea')");
    const add = async text => {
      await click("$('#qov textarea[aria-label=\"New task\"]')");
      await type(text);
      await click(button("#qov", "Add task"));
      // the button moves when the line above it grows at this moment: the text is still there then
      if (!(await until("!$('#qov textarea[aria-label=\"New task\"]').value", 3000)))
        await click(button("#qov", "Add task"));
      if (!(await until(`$('#qov ol').innerText.includes(${J(text)})`, 5000))) throw new Error("not added: " + text);
    };
    await add("first task");
    await add("ask for the tests");
    await add("after the question");
    ok("the tasks go out one by one", await t.waitFor(async () => got("task").length >= 2, 90000), got("task"));
    ok("in order, as written", J(got("task").slice(0, 2)) === J(["first task", "ask for the tests"]), got("task"));
    ok(
      "a permission question holds the queue",
      await until("/asks something/.test($('#qov').innerText)", 30000),
      await ev("$('#qov').innerText"),
    );
    ok("and nothing is typed into it", got("task").length === 2 && !got("menu").length, [got("task"), got("menu")]);
    await click("$('#qov .ib[title^=\"Close\"]')");
    await t.sleep(1500);
    await t.close();
    await t.start();
    ok("after the window was closed the session is back", await until(`!!byId[${id}]`));
    await ev(`(activate(byId[${id}]),queueOpen(active),true)`);
    ok(
      "with the task that waits",
      await until("$('#qov')?.innerText.includes('after the question')"),
      await ev("$('#qov')?.innerText"),
    );
    await click("$('#qov .ib[title^=\"Close\"]')");
    await ev("(termFocus(),true)");
    await type("1");
    ok("you answer the question in the terminal", await sees(id, "The tests passed."), await t.screen(id));
    await ev("(closeTab(active),true)");
  });

  // ---- activity ----
  await step("activity", async () => {
    await claudeIs("fake-claude.js");
    // a test window is never the key window, and these views only poll while the window has the focus
    await ev("(document.hasFocus=()=>true,true)");
    const folder = path.join(t.root, "setlist-app");
    fs.mkdirSync(folder);
    const id = await ev(`(()=>{const x=newTab("claude",{cwd:${J(folder)}});activate(x);termFocus();return x.id})()`);
    ok("a Claude session has the Activity chip", await until("!$('#cAct').classList.contains('none')"));
    await key("cmd+shift+a");
    ok("Cmd+Shift+A opens Activity", await until("!!window.Activity&&!!$('#vb.actt')"), await ev("V.path"));
    await ev("(Activity.view('log'),true)");
    ok(
      "the steps appear while the agent works",
      await until("document.querySelectorAll('#act .actrows > .actrow').length>3", 30000),
      await ev("$('#act')?.innerText.slice(0,300)"),
    );
    ok("a step that waits for you is marked", await until("!!$('#act .actrow.ask .actask')", 45000));
    const transcripts = path.join(t.projects, folder.replace(/[^A-Za-z0-9]/g, "-"));
    fs.writeFileSync(path.join(transcripts, "fake.go"), "");
    ok(
      "the rest of the transcript arrives",
      await until("Activity._state.get(active.id).model.entries.length>=16&&!$('#act .actrow.ask')", 45000),
      await ev("Activity._state.get(active.id)?.model.entries.length"),
    );
    ok(
      "a token in the output is not shown",
      await ev("!$('#act').textContent.includes('Zx9Kq2Lm4Np6Rs8Tu0Vw1Xy3Za5Bc7De9Fg')"),
    );
    // open the step of the sub-agent, as the button on it does
    await ev(
      `(()=>{const r=$('#act .actrow[data-id="toolu_09"]');const b=r&&[...r.querySelectorAll('.actbtn')].find(x=>/sub-agent/.test(x.textContent));if(b)b.click();else{Activity._ui.open.add('toolu_09');Activity.render()}return true})()`,
    );
    ok(
      "a sub-agent's own record is read too",
      await until("Activity._state.get(active.id).subs.get('a1b2c3d4e5f60718')?.model.entries.length===2"),
      await ev("[...Activity._state.get(active.id).subs.keys()]"),
    );
    await ev(`(closeView(true),closeTab(byId[${id}]),true)`);
  });

  // ---- keep awake: macOS itself says whether this window asks it not to sleep ----
  await step("keep awake", async () => {
    await claudeIs("stream-lines.js", "600000");
    const pid = () =>
      cp
        .spawnSync("/usr/sbin/lsof", ["-t", path.join(t.local, "run", "window.lock")], {
          encoding: "utf8",
          windowsHide: true,
        })
        .stdout.trim();
    const asked = () => {
      const r = cp.spawnSync("/usr/bin/pmset", ["-g", "assertions"], { encoding: "utf8", windowsHide: true });
      return r.stdout.includes(`pid ${pid()}(`);
    };
    ok(
      "idle: this window does not keep the Mac awake",
      !asked() && (await ev("$('#cAwake').classList.contains('none')")),
    );
    // also on battery, so that the test says the same on a laptop that is not plugged in
    await ev("(setPrefExt('keepAwake.battery',true),true)");
    const id = await ev(`(()=>{const x=newTab("claude",{cwd:${J(t.work)}});activate(x);return x.id})()`);
    ok(
      "a working agent keeps the Mac awake",
      await t.waitFor(async () => asked(), 120000),
      await ev("$('#cAwake').title"),
    );
    ok(
      "the status bar says so, in Mac words",
      await until("/Mac stays awake/.test($('#cAwake').textContent)"),
      await ev("$('#cAwake').textContent"),
    );
    const screen = () => {
      const r = cp.spawnSync("/usr/bin/pmset", ["-g", "assertions"], { encoding: "utf8", windowsHide: true });
      return r.stdout.split("\n").some(l => l.includes(`pid ${pid()}(`) && l.includes("PreventUserIdleDisplaySleep"));
    };
    ok("the screen may turn off", !screen());
    await ev("(setPrefExt('keepAwake.screen',true),true)");
    ok("with the switch it stays on", await t.waitFor(async () => screen(), 20000));
    await ev("(setPrefExt('keepAwake.screen',false),true)");
    ok("and off again, the Mac still stays awake", (await t.waitFor(async () => !screen(), 20000)) && asked());
    await ev("openSettings('awake')");
    ok(
      "the lid switch is off at first",
      await until("$$('#set .tg').at(-1).getAttribute('aria-checked')==='false'", 5000),
    );
    await ev("(closeOverlays(),$('#set').classList.remove('on'),$('#veil').classList.remove('on'),true)");
    await ev("(setPrefExt('keepAwake.on',false),true)");
    ok("switched off, the Mac may sleep again", await t.waitFor(async () => !asked(), 20000));
    await ev(`(setPrefExt('keepAwake.on',true),closeTab(byId[${id}]),true)`);
  });

  await step("an agent suggests a launcher", async () => {
    const id = await t.newShell(),
      add = "[...document.querySelectorAll('button')].find(b=>b.textContent==='Add launcher')",
      saved = () => ev("store.get('launchers',[]).filter(l=>l.name==='Shop tests')");
    await put(id, "chilli-cli ui suggest-launcher --name 'Shop tests' --kind command --command 'echo LAUNCHED-1'\r");
    ok("it is shown to the user", await until("!!" + add, 15000), await t.screen(id));
    await t.sleep(900);
    ok("nothing is added before the click", (await saved()).length === 0);
    await click(add);
    await until("store.get('launchers',[]).some(l=>l.name==='Shop tests')");
    const l = await saved();
    ok("a click adds it", l.length === 1 && l[0].cmd === "echo LAUNCHED-1" && l[0].kind === "command", l);
    ok("it is not started by that", !(await ev("tabs.some(x=>x.name==='Shop tests')")));
    await ev("(plusMenu($('#bNew')),true)");
    ok("it is in the + menu", await ev("$('#menu').textContent.includes('Shop tests')"));
    await ev("(document.querySelector('#menu').classList.remove('on'),true)");
    const run = await ev("runLauncher(store.get('launchers',[]).find(l=>l.name==='Shop tests')).id");
    ok("and it starts", await sees(run, "LAUNCHED-1"), await t.screen(run));
    await ev(`(closeTab(byId[${run}]),closeTab(byId[${id}]),true)`);
  });

  await step("an agent suggests a watcher", async () => {
    const id = await t.newShell();
    await t.sleep(2200);
    await put(id, "chilli-cli ui suggest-watcher --name 'Night watch' --goal 'Keep the tests green'\r");
    ok(
      "the form opens filled in",
      await until("[...document.querySelectorAll('input,textarea')].some(x=>x.value==='Keep the tests green')", 15000),
      await t.screen(id),
    );
    ok("no watcher runs", !(await ev("tabs.some(x=>/Night watch/.test(x.name||''))")));
    await ev("(closeOverlays(),true)");
  });

  await step("notifications", async () => {
    await ev("(run('notify-test'),true)");
    ok(
      "a notification of Chilli is in the bell",
      await until(
        "$('#pop').textContent.includes('Test notification')||NOTIFS.some(n=>n.text.includes('Test notification'))",
      ),
      await ev("JSON.stringify(NOTIFS)"),
    );
  });
}

t.run(main);
