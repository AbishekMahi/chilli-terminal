// The real Mac app and a long Claude chat: the Activity panel follows a record that grows by 200 MB, and Chilli may not
// grow with it. Before this test that took about 400 MB.
//   node tests/test-mac-app-memory.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process"),
  crypto = require("crypto");
const t = require("./mac-app.js").create("memory", {
  config: {
    startPage: false,
    help: { tourDone: true },
    claude: { command: `'${process.execPath}' '${path.join(__dirname, "fake-claude-queue.js")}'`, args: "" },
  },
});
const { ok, ev } = t;
const J = JSON.stringify,
  MB = 1024 * 1024,
  MOST = 290, // MB; 125 to 190 when this was written, about 400 before
  STEP_MB = 10,
  STEPS = 20;

const webProcesses = () =>
  cp
    .execFileSync("/bin/ps", ["-axo", "pid=,command="], { encoding: "utf8", maxBuffer: 1 << 26, windowsHide: true })
    .split("\n")
    .filter(l => l.includes("com.apple.WebKit"))
    .map(l => parseInt(l, 10));
function footprint(pid) {
  const out =
      cp.spawnSync("/usr/bin/footprint", ["-p", String(pid)], { encoding: "utf8", windowsHide: true }).stdout || "",
    m = /Footprint: ([\d.]+) ([KMG])B/.exec(out);
  return m ? m[1] * { K: 1 / 1024, M: 1, G: 1024 }[m[2]] : 0;
}

let nth = 0;
function grow(file, mb) {
  const fd = fs.openSync(file, "a");
  for (let left = mb * MB; left > 0;) {
    const id = "toolu_" + ++nth,
      timestamp = new Date().toISOString(),
      body = (nth + ' some output of a "command" \n').repeat(nth % 10 ? 2000 : 6000);
    const text =
      J({
        type: "assistant",
        timestamp,
        message: { role: "assistant", content: [{ type: "tool_use", id, name: "Bash", input: { command: "x" } }] },
      }) +
      "\n" +
      J({
        type: "user",
        timestamp,
        message: { role: "user", content: [{ type: "tool_result", tool_use_id: id, content: body }] },
        toolUseResult: { stdout: body, stderr: "" },
      }) +
      "\n";
    fs.writeSync(fd, text);
    left -= text.length;
  }
  fs.closeSync(fd);
}

t.run(async () => {
  const others = new Set(webProcesses());
  await t.start();
  const window = cp
    .execFileSync("/bin/ps", ["-axo", "pid=,command="], { encoding: "utf8", maxBuffer: 1 << 26, windowsHide: true })
    .split("\n")
    .filter(l => l.includes(t.program + " --cwd"))
    .map(l => parseInt(l, 10));
  const mine = [...window, ...webProcesses().filter(p => !others.has(p))];
  const memory = () => Math.round(mine.reduce((sum, p) => sum + footprint(p), 0));

  const folder = path.join(t.projects, t.work.replace(/[^A-Za-z0-9]/g, "-")),
    record = path.join(folder, crypto.randomUUID() + ".jsonl");
  fs.mkdirSync(folder, { recursive: true });
  grow(record, 1);
  const id = await ev(`(()=>{const x=newTab("claude",{cwd:${J(t.work)}});activate(x);return x.id})()`);
  await t.sees(id, "Ready.");
  // the panel follows only a window that is in front, which a test window never is
  await ev("(document.hasFocus=()=>true,store.set('act.view','log'),openFile(window.ACTP),true)");
  const read = () => ev(`window.Activity&&Activity._state.get(${id})?.offset||0`);
  ok("the panel shows the chat", await t.waitFor(async () => (await read()) > 0));
  await t.sleep(3000);
  const before = memory();
  for (let i = 0; i < STEPS; i++) {
    grow(record, STEP_MB);
    const size = fs.statSync(record).size;
    if (!(await t.waitFor(async () => (await read()) >= size, 20000))) return ok("the panel keeps up", false, i);
  }
  const steps = await ev(`Activity._state.get(${id}).model.entries.length`);
  ok("it has read all of it", steps > 1000, steps);
  // The clean-up comes a little later, on a slow computer much later. What is really kept never goes away
  let now = 0;
  for (const end = Date.now() + 75000; ;) {
    await t.sleep(6000);
    now = memory();
    console.log(`NOTE memory: ${now} MB (${mine.map(p => Math.round(footprint(p))).join(" + ")})`);
    if (now - before < MOST - 100 || Date.now() > end) break;
  }
  console.log(`NOTE memory: ${before} MB before, ${now} MB after ${STEPS * STEP_MB} MB of chat`);
  ok("Chilli does not grow with the chat", before > 0 && now - before < MOST, [before, now]);
});
