// The real Mac app and the usage limits (stand-ins only, no real Claude or Codex): "continue after the usage limit" over a
// restart of the window, and the Codex meter in the status bar.
//   node tests/test-mac-app-limits.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const { create, copyNode } = require("./mac-app.js");
const t = create("limits", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, type, click, button, sees, put } = t;
const J = JSON.stringify;

const read = f => (fs.existsSync(f) ? fs.readFileSync(f, "utf8") : "");
const lines = f =>
  read(f)
    .split("\n")
    .filter(Boolean)
    .map(x => JSON.parse(x));
const OWN = "go on with step 3";

async function main() {
  await t.start();
  const home = await ev("active.id");
  await t.prompt(home);
  const dialog = () => ev("$('#qov')?.innerText || ''");
  // The dialog also closes by itself when its session ends. A button that is there and cannot be hit is an error.
  const shut = async () => {
    const close = "$('#qov .ib[aria-label^=\"Close\"]')"; // the dialog may be drawn again at this moment
    try {
      if (await until(`!$('#qov')||!!${close}`)) if (await ev("!!$('#qov')")) await click(close);
    } catch (e) {
      const seen = await ev(
        `(()=>{const b=${close};if(!b)return $('#qov')?'a dialog without the button':'';const r=b.getBoundingClientRect(),h=document.elementFromPoint(r.left+r.width/2,r.top+r.height/2);return JSON.stringify([innerWidth,innerHeight,r,h&&h.outerHTML.slice(0,300)])})()`,
      );
      if (seen) throw new Error(e.message + " " + seen);
      console.log("NOTE limits: the dialog had closed by itself");
    }
  };

  // ---- continue after the limit, over a restart of the window ----
  await step("continue after the limit", async () => {
    const command = [process.execPath, path.join(__dirname, "fake-claude-queue.js")].map(w => `'${w}'`).join(" ");
    fs.writeFileSync(
      path.join(t.roaming, "config.json"),
      J({ startPage: false, help: { tourDone: true }, claude: { command, args: "" } }),
    );
    if (!(await until(`CFG.claude.command===${J(command)}`))) throw new Error("config.json was not read");
    const record = path.join(t.work, "fake-rec.txt");
    const got = () =>
      lines(record)
        .filter(x => x[0] === "task")
        .map(x => x[1]);
    const session = async () => {
      const n = await ev("tabs.length");
      await t.key("cmd+shift+l");
      if (!(await until(`tabs.length===${n + 1}&&active.kind==='claude'`))) throw new Error("no new session");
      const id = await ev("active.id");
      if (!(await sees(id, "Ready.", 30000))) throw new Error("the stand-in did not start");
      return id;
    };
    // turns the switch on with a text of the user, then starts the task that ends at a limit some seconds later
    const arm = async (id, task) => {
      await ev(`(activate(byId[${id}]),queueOpen(active),true)`);
      await until("!!$('#qov textarea')");
      await click("$('#qov textarea[aria-label=\"Text that is sent after the reset\"]')");
      await ev("($('#qov textarea[aria-label=\"Text that is sent after the reset\"]').select(),true)");
      await type(OWN);
      await click("$('#qov label.sw input')");
      await click("$('#qov textarea[aria-label=\"New task\"]')");
      await type(task);
      await click(button("#qov", "Add task"));
    };
    const A = await session();
    await arm(A, "limit later one");
    ok(
      "the task before the limit goes out",
      await t.waitFor(async () => got().includes("limit later one"), 30000),
      got(),
    );
    await shut();
    await t.close();
    await t.sleep(9000); // the limit appears while no window is there
    const before = got().length;
    ok("nothing is typed while the window is closed", before === 1, got());
    await t.start();
    ok("the session is back", await until(`!!byId[${A}]`));
    ok(
      "a notice shows the text with its length",
      await until(`($('#qhold')?.innerText||'').includes('${OWN.length} characters')`, 20000),
      await ev("$('#qhold')?.innerText||''"),
    );
    await t.sleep(10000);
    ok("and nothing is typed before the click", got().length === before, got());
    await ev(`([...document.querySelectorAll('#qhold button')].find(b=>b.textContent==='Go on').click(),true)`);
    ok("a click made by a script does not count", await ev("!!$('#qhold')"));
    await click(button("#qhold", "Go on"));
    ok("the notice goes", await until("!$('#qhold')", 5000));
    ok(
      "after the restart the own text is sent once the limit is seen again",
      await t.waitFor(async () => got().includes(OWN), 60000),
      got(),
    );
    ok(
      "a chip says when",
      await until("/continued /.test($('#cQue').textContent)", 10000),
      await ev("$('#cQue').textContent"),
    );
    await t.sleep(8000);
    ok("and only once", got().filter(x => x === OWN).length === 1, got());
    await ev(`(activate(byId[${A}]),queueOpen(active),true)`);
    ok(
      "the dialog says what was sent and when",
      await until(`/Sent once at .*${OWN}/.test($('#qov').innerText)`, 10000),
      await dialog(),
    );
    ok("the switch is off again", !(await ev("$('#qov label.sw input').checked")));
    await shut();

    // what the scripts that type on their own see: never an old answer about the agent
    const known = () => ev(`SessionLook.look(byId[${A}]).known`);
    ok("a fresh answer about the agent is used", await until(`SessionLook.look(byId[${A}]).known`, 10000));
    await t.sleep(2500);
    ok("an old answer is not: nothing would be typed", !(await known()));
    ok("it asks again and the new answer counts", await until(`SessionLook.look(byId[${A}]).known`, 10000));
    ok(
      "a new question makes the answer at hand too old at once",
      await ev(`(J({t:"queueWho",id:${A}}),!SessionLook.look(byId[${A}]).known)`),
    );

    // the same, but the user has typed something: it stays unsent
    const B = await session();
    await arm(B, "limit later two");
    await t.waitFor(async () => got().includes("limit later two"), 30000);
    await shut();
    await t.close();
    await t.sleep(9000);
    await t.start();
    await until(`!!byId[${B}]`);
    await ev(`(activate(byId[${B}]),termFocus(),true)`);
    await until("!!$('#qhold')", 20000);
    await click(button("#qhold", "Go on"));
    await ev("(termFocus(),true)");
    await type("my own words");
    await t.sleep(20000);
    ok(
      "with unsent text of the user nothing is sent",
      got().filter(x => x === OWN).length === 1 && (await t.screen(B)).includes("my own words"),
      [got(), await t.screen(B)],
    );
    await ev(`(closeTab(byId[${B}]),activate(byId[${A}]),true)`);

    // the user quits the agent: the switch goes off, the shell stays
    await ev("(queueOpen(active),true)");
    await until("!!$('#qov label.sw input')");
    await click("$('#qov label.sw input')");
    ok("the switch can be turned on again", await ev("$('#qov label.sw input').checked"));
    await shut();
    await ev("(termFocus(),true)");
    await t.sleep(1500);
    const fake = cp.spawnSync("/usr/bin/pgrep", ["-f", path.join(__dirname, "fake-claude-queue.js")], {
      encoding: "utf8",
      windowsHide: true,
    });
    for (const pid of fake.stdout.split("\n").filter(Boolean)) {
      const own = cp.spawnSync("/usr/sbin/lsof", ["-a", "-p", pid, "-d", "cwd", "-Fn"], {
        encoding: "utf8",
        windowsHide: true,
      });
      if (own.stdout.includes(t.root)) process.kill(+pid);
    }
    await ev(`(activate(byId[${A}]),queueOpen(active),true)`);
    ok(
      "when the agent ends, the switch goes off and says why",
      await until("!$('#qov label.sw input').checked&&/no longer runs/.test($('#qov').innerText)", 30000),
      await dialog(),
    );
    await shut();
    await ev(`(closeTab(byId[${A}]),activate(byId[${home}]),true)`);
  });

  // ---- the dialog was opened before the saved list arrived: the list must not be lost ----
  await step("saved list after the dialog", async () => {
    const late = J({ [home]: { tasks: [{ text: "kept task", st: "waiting" }] } });
    await ev(`(queueOpen(byId[${home}]),route({t:"queueData",data:${J(late)}}),true)`);
    ok(
      "the saved tasks show in the open dialog",
      await until("$('#qov').innerText.includes('kept task')", 5000),
      await dialog(),
    );
    await click("$('#qov .ib[aria-label^=Remove]')");
    await shut();
  });

  // ---- Codex: the meter, and continue with a screen drawn after its sources ----
  await step("codex", async () => {
    const day = path.join(t.home, ".codex", "sessions", "2026", "12", "28");
    fs.mkdirSync(day, { recursive: true });
    const now = Math.floor(Date.now() / 1000);
    fs.writeFileSync(
      path.join(day, "rollout-test.jsonl"),
      J({
        timestamp: new Date().toISOString(),
        type: "event_msg",
        payload: {
          type: "token_count",
          info: null,
          rate_limits: {
            primary: { used_percent: 37.4, window_minutes: 300, resets_at: now + 3600 },
            secondary: { used_percent: 61, window_minutes: null, resets_at: now + 90000 },
          },
        },
      }) + "\n",
    );
    const work = path.join(t.root, "codex agent");
    fs.mkdirSync(work);
    copyNode(path.join(work, "codex"));
    fs.copyFileSync(path.join(__dirname, "fake-codex.js"), path.join(work, "fake-codex.js"));
    // a hidden window reports itself as hidden: nothing may be asked then
    const hidden = (await ev("document.visibilityState")) !== "visible";
    ok("no chip while no Codex session is open", await ev("$('#cCodex').classList.contains('none')"));
    const id = await t.newShell(work);
    await put(id, "./codex fake-codex.js\r");
    ok("the stand-in shows the limit", await sees(id, "usage limit", 20000), await t.screen(id));
    ok(
      "Codex is known by its program",
      await until(`byId[${id}].agentExe==="codex.exe"`, 30000),
      await ev(`byId[${id}].agentExe`),
    );
    if (hidden) {
      await t.sleep(7000);
      ok("a hidden window asks for nothing", await ev("$('#cCodex').classList.contains('none')"));
      await ev("(Object.defineProperty(document,'visibilityState',{get:()=>'visible',configurable:true}),true)");
    }
    ok(
      "the chip shows the 5-hour number and unknown for the window it cannot name",
      await until("$('#cCodex').textContent.trim()==='Codex 5h 37% · 7d unknown'", 15000),
      await ev("$('#cCodex').textContent"),
    );
    await click("$('#cCodex')");
    ok(
      "the popup says where the numbers are from",
      await until("/newest Codex record/.test($('#pop').innerText)"),
      await ev("$('#pop').innerText"),
    );
    ok("and offers no commands of Claude Code", !(await ev("$('#pop').innerText.includes('/compact')")));
    await ev("($('#pop').classList.remove('on'),true)");

    await ev(`(activate(byId[${id}]),queueOpen(active),true)`);
    await until("!!$('#qov label.sw input')");
    await click("$('#qov label.sw input')");
    const sent = () => lines(path.join(work, "fake-codex.txt"));
    ok("Codex: the continue text goes out after the reset", await t.waitFor(async () => sent().length, 60000), [
      await dialog(),
      await t.screen(id),
    ]);
    await t.sleep(6000);
    ok("Codex: once, as the standard text", J(sent()) === J(["Continue where you left off."]), sent());
    await shut();
    await ev(`(closeTab(byId[${id}]),activate(byId[${home}]),true)`);
    ok("the chip goes with the last Codex session", await until("$('#cCodex').classList.contains('none')", 10000));
  });
}

t.run(main);
