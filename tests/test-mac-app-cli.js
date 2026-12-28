// The real Mac app with chilli-cli: sessions from outside, "ui" commands, the switches for agents and what is refused.
//   node tests/test-mac-app-cli.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path");
const t = require("./mac-app.js").create("cli", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, click, button, sees, put, cli } = t;
const J = JSON.stringify;

const json = async args => {
  const r = await cli([...args, "--json"]);
  try {
    return { ...r, ...JSON.parse(r.out) };
  } catch {
    return r;
  }
};
const refused = (r, code) => r.code === 3 && (!code || r.out.includes(code));

// the menu of the "Agent access" chip, one of its lines, and the answer to the question it asks
async function flip(line, allow) {
  await ev("($('#menu').classList.remove('on'),true)");
  await click("$('#cUiA')");
  await until("$('#menu').classList.contains('on')");
  await click(`[...document.querySelectorAll('#menu > div')].find(d=>d.textContent.startsWith(${J(line)}))`);
  if (!allow) return;
  await until("!!$('#cfm')");
  await click(button("#cfm", allow));
  await until("!$('#cfm')");
}

// the session that plays the agent, and a chilli-cli command typed into it
let agent = 0,
  runs = 0;
async function inside(words) {
  const out = path.join(t.root, "out-" + ++runs);
  await put(agent, `chilli-cli ${words} > '${out}.tmp' 2>&1; echo $? > '${out}.code'; mv '${out}.tmp' '${out}'\r`);
  if (!(await t.waitFor(async () => fs.existsSync(out), 30000))) throw new Error("no answer: " + words);
  return { code: +fs.readFileSync(out + ".code", "utf8"), out: fs.readFileSync(out, "utf8").trim() };
}

async function main() {
  await t.start();
  const first = await ev("active.id");
  await t.prompt(first);
  await put(first, "clear; echo SECRET-$((6*7))\r");
  await sees(first, "SECRET-42");

  agent = await t.newShell();

  await step("sessions from outside", async () => {
    const status = await cli(["status"]);
    ok("status reaches this window's session host", status.code === 0 && /profile/i.test(status.out), status);
    const list = await json(["list"]);
    ok("list shows the session", list.ok && list.data.some(s => s.id === first && s.alive), list);
    const made = await json(["new", "--cwd", t.work, "--name", "from outside"]);
    ok("new starts a session", made.ok && made.data.id > 0, made);
    const id = made.data.id;
    ok("which gets a tab in the window", await until(`byId[${id}]?.name==="from outside"`));
    await t.prompt(id);
    const early = await json(["send", String(id), "echo early-$((1))", "--enter"]);
    ok(
      "nothing may type into it before you have used it",
      early.code === 3 && !(await t.screen(id)).includes("early-"),
      early,
    );
    await ev(`(activate(byId[${id}]),true)`);
    await click(`byId[${id}].el.querySelector('.xterm-screen')`);
    const sent = await json(["send", String(id), "echo OUT-$((2+2))", "--enter"]);
    ok("send types into it", sent.ok, sent);
    const waited = await cli(["wait", String(id), "--match", "OUT-4", "--timeout", "20"]);
    ok("wait sees the output", waited.code === 0, waited);
    const got = await cli(["capture", String(id)]);
    ok("capture gives the text", got.code === 0 && got.out.includes("OUT-4"), got);
    const late = await cli(["wait", String(id), "--match", "never-there", "--timeout", "1"]);
    ok("a wait that runs out ends with code 2", late.code === 2, late);
    const gone = await json(["kill", String(id)]);
    ok("kill ends it", gone.ok && (await until(`!byId[${id}]||byId[${id}].ended`)), gone);
    const bad = await cli(["new", "--cwd", "//server/share"]);
    ok("a network path is refused", bad.code !== 0 && /bad_cwd|refused/i.test(bad.out), bad);
  });

  await step("send is refused while a question is on the screen", async () => {
    const made = await json(["new", "--cwd", t.work]);
    const id = made.data.id;
    await until(`!!byId[${id}]`);
    await t.prompt(id);
    await put(id, `'${process.execPath}' '${path.join(__dirname, "fake-permission-prompt.js")}' 12000\r`);
    await sees(id, /Do you want to proceed/i);
    const refusedNow = await t.waitFor(async () => {
      const r = await cli(["send", String(id), "echo leak-$((1))", "--enter"]);
      return r.code === 3 && r;
    }, 8000);
    ok("nothing is typed while it asks", !!refusedNow && /asking/.test(refusedNow.out), refusedNow);
    ok("and nothing arrived", !(await t.screen(id)).includes("leak-"));
    await json(["kill", String(id)]);
  });

  await step("ui", async () => {
    const on = await json(["ui", "enabled"]);
    ok("the window answers and agent control is on", on.ok && on.data.app === "Chilli" && on.data.enabled === true, on);
    const state = await json(["ui", "state"]);
    ok("ui state names the tabs", state.ok && state.data.tabs.some(x => x.id === first), state);
    ok("without any terminal text", !state.out.includes("SECRET-42"));
    const text = await cli(["ui", "state"]);
    ok("and as text to read", text.code === 0 && text.out.length > 20, text);
    const outside = await json(["ui", "new", "--kind", "shell", "--cwd", t.work]);
    ok("opening a tab is refused to a program outside Chilli", refused(outside), outside);
    const before = await ev("tabs.length");
    const made = await inside(`ui new --kind shell --cwd '${t.work}' --name 'agent tab'`);
    ok(
      "from inside a session ui new opens a tab",
      made.code === 0 && (await until(`tabs.length===${before + 1}&&tabs.some(x=>x.name==="agent tab")`)),
      made,
    );
    const guide = await cli(["guide", "split"]);
    ok("guide explains a feature with Mac keys", guide.code === 0 && /⌘|Cmd/.test(guide.out), guide.out.slice(0, 300));
  });

  // reading and typing are for a session of Chilli about another one: the second session is the agent
  await step("what an agent may do at the start", async () => {
    const read = await inside(`ui read ${first}`);
    ok("it reads another session", read.code === 0 && read.out.includes("SECRET-42"), read);
    const typed = await inside(`ui type ${first} --text 'echo TYPED-$((3+4))' --enter`);
    ok("and types into it", typed.code === 0 && (await sees(first, "TYPED-7")), typed);
    const own = await inside(`ui type ${agent} --text x`);
    ok("never into itself", refused(own), own);
    const picture = await json(["ui", "screenshot"]);
    const file = picture.data?.path;
    ok(
      "a picture of the window can be taken",
      picture.ok && file && fs.readFileSync(file).subarray(1, 4).toString() === "PNG" && picture.data.width >= 800,
      picture,
    );
    ok("it is below this test's own folder", !!file && file.startsWith(path.dirname(t.data)), file);
  });

  await step("switches you turn off and on", async () => {
    await flip("Read sessions");
    const read = await inside(`ui read ${first}`);
    ok("reading switched off is refused", refused(read) && !read.out.includes("SECRET-42"), read);
    await flip("Type into sessions");
    ok("typing switched off is refused", refused(await inside(`ui type ${first} --text 'echo no'`)));
    await flip("See the window");
    const picture = await cli(["ui", "screenshot"]);
    ok("a picture switched off is refused", refused(picture), picture);
    // asked by the page without your click, with a ticket it made up
    await ev("(J({t:'uiAgentSetCap',cap:'read',on:true,nonce:'made up'}),true)");
    await t.sleep(500);
    ok("the page cannot switch reading on by itself", refused(await inside(`ui read ${first}`)));
    await flip("Read sessions", "Allow reading");
    const again = await inside(`ui read ${first}`);
    ok("after your yes it is read again", again.code === 0 && again.out.includes("SECRET-42"), again);
  });

  await step("all access off", async () => {
    await flip("Turn all agent access off");
    const state = await cli(["ui", "state"]);
    ok("every ui command is refused", refused(state, "disabled"), state);
    ok("the chip goes away", await until("$('#cUiA').classList.contains('none')"));
    await t.sleep(1000);
    await t.close();
    await t.start();
    const after = await cli(["ui", "state"]);
    ok("and stays off after the window was closed", refused(after, "disabled"), after);
    const list = await json(["list"]);
    ok("the session host still answers list", list.ok, list);
  });

  await step("no window", async () => {
    await t.close();
    const state = await cli(["ui", "state"]);
    ok("ui says that the window is not running", state.code === 1 && /not running|no_window/.test(state.out), state);
    const list = await json(["list"]);
    ok("the sessions are still there without it", list.ok && list.data.some(s => s.id === first && s.alive), list);
    await t.start();
  });

  await step("another profile", async () => {
    const other = await cli(["list"], { CHILLI_PROFILE: t.profile.slice(0, 14) + "zz" });
    ok(
      "a chilli-cli of another profile reaches nothing",
      other.code !== 0 && /no_daemon|no Chilli session host/i.test(other.out),
      other,
    );
  });
}

t.run(main);
