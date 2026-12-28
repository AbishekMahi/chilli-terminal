// The real Mac app with built-in local models: start a session, switch the model while it runs, a model that is broken.
// The agent is a stand-in that asks the engine; engine and models are real but tiny. Nothing is downloaded here:
//   CHILLI_TEST_ENGINE=<folder with b.../llama-server> CHILLI_TEST_MODELS=<folder with one.gguf and two.gguf, 1 MB each>
//   node tests/test-mac-app-models.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process"),
  os = require("os");

const engine = process.env.CHILLI_TEST_ENGINE,
  given = process.env.CHILLI_TEST_MODELS;
if (!engine || !given) {
  console.log("skipped: needs CHILLI_TEST_ENGINE and CHILLI_TEST_MODELS, see the first lines of this file");
  process.exit(0);
}
const bin = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), "chilli-mod-bin-")));
const J = JSON.stringify;
const t = require("./mac-app.js").create("models", {
  config: {
    startPage: false,
    help: { tourDone: true },
    claude: { command: `'${path.join(bin, "claude")}'`, args: "" },
  },
  env: { PATH: [bin, path.dirname(process.execPath), "/usr/bin", "/bin", "/usr/sbin", "/sbin"].join(":") },
});
const { ok, step, ev, until, click, sees, put } = t;

// says how it was started, then sends every line it gets to the engine and prints what came back
fs.writeFileSync(
  path.join(bin, "fake-claude.js"),
  `"use strict";
const e = process.env, a = process.argv.slice(2);
const at = a.indexOf("--session-id"), back = a.indexOf("--resume");
console.log("FAKE model=" + e.ANTHROPIC_MODEL + " small=" + e.ANTHROPIC_DEFAULT_HAIKU_MODEL + " context=" + e.CLAUDE_CODE_MAX_CONTEXT_TOKENS + " key=" + (e.ANTHROPIC_AUTH_TOKEN || "").length + " sid=" + a[(at >= 0 ? at : back) + 1]);
let turn = 0;
require("readline").createInterface({ input: process.stdin }).on("line", async () => {
  turn++;
  try {
    const r = await fetch(e.ANTHROPIC_BASE_URL + "/v1/messages", {
      method: "POST",
      headers: { "content-type": "application/json", authorization: "Bearer " + e.ANTHROPIC_AUTH_TOKEN },
      body: JSON.stringify({ model: e.ANTHROPIC_MODEL, max_tokens: 4, messages: [{ role: "user", content: "Once" }] }),
    });
    console.log("TURN" + turn + "=" + r.status);
  } catch (x) {
    console.log("TURN" + turn + "=" + x.message);
  }
});
`,
);
fs.writeFileSync(
  path.join(bin, "claude.c"),
  `#include <unistd.h>
#include <sys/wait.h>
int main(int argc, char **argv) {
  char *a[64] = {${J(process.execPath)}, ${J(path.join(bin, "fake-claude.js"))}};
  for (int i = 1; i < argc && i < 60; i++) a[i + 1] = argv[i];
  int p = fork();
  if (!p) { execv(a[0], a); _exit(1); }
  waitpid(p, 0, 0);
  return 0;
}`,
);
cp.execFileSync("/usr/bin/cc", ["-o", path.join(bin, "claude"), path.join(bin, "claude.c")], { windowsHide: true });

const engineDir = path.join(t.local, "engine");
fs.mkdirSync(engineDir, { recursive: true, mode: 0o700 });
cp.execFileSync("/bin/cp", ["-R", engine, path.join(engineDir, path.basename(engine))], { windowsHide: true });

// the tiny models say that they hold 128 or 2048 tokens; Chilli rightly refuses that for an agent
const CONTEXT = 32768;
function bigger(from, to) {
  const b = fs.readFileSync(from),
    name = Buffer.from("llama.context_length"),
    at = b.indexOf(name) + name.length;
  if (at < name.length || b.readUInt32LE(at) !== 4) throw new Error("no context length in " + from);
  b.writeUInt32LE(CONTEXT, at + 4);
  fs.writeFileSync(to, b);
}
const models = path.join(t.root, "my models");
fs.mkdirSync(models);
const file = n => path.join(models, n + ".gguf");
bigger(path.join(given, "one.gguf"), file("one"));
bigger(path.join(given, "two.gguf"), file("two"));
// a header that can be read, and nothing behind it
fs.writeFileSync(file("broken"), fs.readFileSync(file("one")).subarray(0, 60000));
const id = c => c.repeat(16);
fs.writeFileSync(
  path.join(t.roaming, "models.json"),
  J(
    [
      ["one", "a"],
      ["two", "b"],
      ["broken", "c"],
    ].map(([n, c]) => ({ Id: id(c), Label: n, Path: file(n), Size: fs.statSync(file(n)).size, Owned: false })),
  ),
);
// a model of another program, which nobody added: big enough to count, though most of it is empty
const other = path.join(t.home, ".lmstudio", "models", "maker", "found.gguf");
fs.mkdirSync(path.dirname(other), { recursive: true });
fs.copyFileSync(file("one"), other);
fs.truncateSync(other, 60 * 1024 * 1024);
const record = () => {
  try {
    return JSON.parse(fs.readFileSync(path.join(engineDir, "engine.json"), "utf8"));
  } catch {
    return {};
  }
};
t.cleanups.push(() => {
  const pid = record().Pid;
  if (pid) cp.spawnSync("/bin/kill", [String(pid)], { windowsHide: true });
});
const chip = "$('#cLocal')";

async function choose(letter) {
  if (await ev("!!$('#mdmenu')")) await click(chip); // still open from the last switch
  await click(chip);
  const item = `document.querySelector('.mdmi[data-id="${id(letter)}"]')`;
  await until(item);
  await click(item);
  // the first time it asks once more
  const sure = `document.querySelector('#mdmenu [data-id="yes"]')`;
  if (await until(sure, 1500)) await click(sure);
}

async function main() {
  await t.start();
  let session, sid, before;
  await step("start", async () => {
    await ev("localModels.models(),true");
    ok(
      "the page lists the models",
      await until("document.querySelectorAll('#models .mdrow').length===4"),
      await ev("$('#models')?.innerText"),
    );
    ok(
      "a model of LM Studio is found by itself",
      /found[\s\S]*LM Studio/.test(await ev("$('#models').innerText")),
      await ev("$('#models').innerText"),
    );
    ok("no model is loaded by looking", !record().Pid);
    await click(
      `[...document.querySelectorAll('#models .mdrow')].find(r=>/^one/.test(r.innerText)).querySelector('button')`,
    );
    ok(
      "the start dialog opens with this model",
      await until(
        "document.querySelector('#local input[name=lmModel]:checked')?.closest('label')?.innerText.trim().startsWith('one')",
      ),
      await ev("document.querySelector('#lmModels')?.parentElement.innerHTML.slice(0,600)"),
    );
    await ev(`(()=>{const i=$('#lmFolder');i.value=${J(t.work)};i.oninput();return true})()`);
    await until("!document.querySelector('.lmgo').disabled");
    await click("document.querySelector('.lmgo')");
    session = await until("tabs.find(x=>x.local&&x.local.server==='chilli')?.id", 60000);
    ok("a session starts", !!session, await ev("$('#local')?.innerText"));
    ok(
      "the agent gets the fixed name for everything, and a key",
      await sees(session, "FAKE model=chilli-local small=chilli-local context=" + CONTEXT + " key=64"),
      await t.screen(session),
    );
    sid = /sid=([0-9a-f-]{36})/.exec((await t.screen(session)).replace(/\n/g, ""))?.[1];
    await put(session, "hello\r");
    ok("the model answers", await sees(session, "TURN1=200", 60000), await t.screen(session));
    ok(
      "the status bar names the model",
      await until(chip + "?.textContent==='local: one'"),
      await ev(chip + "?.textContent"),
    );
    before = record();
  });
  await step("switch", async () => {
    await choose("b");
    ok("the other model runs", await t.waitFor(() => record().Model === id("b"), 60000), record());
    ok("the status bar follows", await until(chip + "?.textContent==='local: two'"), await ev(chip + "?.textContent"));
    ok("same engine, same address", record().Pid === before.Pid && record().Port === before.Port);
    await put(session, "again\r");
    ok(
      "the same agent goes on: nothing was started again",
      await sees(session, "TURN2=200", 60000),
      await t.screen(session),
    );
    const text = (await t.screen(session)).replace(/\n/g, "");
    ok("its conversation id is the same", !!sid && text.split("sid=" + sid).length === 2, sid);
  });
  await step("a broken model", async () => {
    await choose("c");
    const said = await until("$('#mdmenu .mdstatus.mdbad')?.innerText", 60000);
    ok("the menu says that it did not work", !!said, await ev("$('#mdmenu')?.innerText"));
    ok("the model before it runs again", await t.waitFor(() => record().Model === id("b"), 30000), record());
    await put(session, "still there\r");
    ok("and answers", await sees(session, "TURN3=200", 60000), await t.screen(session));
    await choose("a");
    ok("a switch after it works", await t.waitFor(() => record().Model === id("a"), 60000), record());
  });
  await step("the key", async () => {
    const mode = fs.statSync(path.join(engineDir, "key")).mode & 0o777;
    ok("only this user can read the key", mode === 0o600, mode.toString(8));
    const key = fs.readFileSync(path.join(engineDir, "key"), "utf8").trim();
    const list = cp.execFileSync("/bin/ps", ["-axwwo", "command="], {
      encoding: "utf8",
      maxBuffer: 1 << 26,
      windowsHide: true,
    });
    ok("it is on no command line", key.length === 64 && !list.includes(key));
    ok("and not in the record", !fs.readFileSync(path.join(engineDir, "engine.json"), "utf8").includes(key));
  });
}
t.run(main);
