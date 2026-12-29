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
// and one where no model program would look
const deep = path.join(t.home, "Work", "local-llm", "models", "deep.gguf");
fs.mkdirSync(path.dirname(deep), { recursive: true });
fs.copyFileSync(file("two"), deep);
fs.truncateSync(deep, 60 * 1024 * 1024);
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
  // for this long after a start the engine counts as in use (HandedMs in app/ModelsHost.cs)
  const HANDED_MS = 135000;
  let session, sid, before, handed;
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
    await click("document.querySelector('.mdlook button')");
    ok(
      "Search this computer finds one in any folder",
      await until("/deep/.test($('#models').innerText)", 30000),
      await ev("$('#models').innerText"),
    );
    if (await until("/^Stop$/.test(document.querySelector('.mdlook button').textContent)", 300))
      await click("document.querySelector('.mdlook button')");
    ok(
      "and says how it ended",
      await until("/Search (finished|stopped): [1-9]/.test(document.querySelector('.mdlook').textContent)", 20000),
      await ev("document.querySelector('.mdlook').textContent"),
    );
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
    handed = Date.now() + HANDED_MS;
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

  /* ---------- the chat ---------- */
  const chats = path.join(t.local, "chats"),
    saved = () =>
      fs.existsSync(chats)
        ? fs
            .readdirSync(chats)
            .filter(f => /^[0-9a-f-]{36}\.json$/.test(f))
            .map(f => JSON.parse(fs.readFileSync(path.join(chats, f), "utf8")))
        : [];
  const rested = "!document.querySelector('.chgo').hidden",
    answers = "document.querySelectorAll('.chmodel:not(.chlive)').length",
    note = () => ev("document.querySelector('.chproblem').innerText+' | '+$('#chat').innerText.slice(0,400)");
  const pick = async (key, value) => {
    // a list of the system cannot be opened in a hidden window: the message is the one a choice sends
    await ev(
      `(()=>{const o=chatSettings;o.${key}=${J(value)};J({t:"localChat",op:"settings",settings:o});return true})()`,
    );
  };
  await step("chat", async () => {
    await ev("(()=>{const m=localModels.chat();return true})()");
    ok(
      "the page opens with the model that runs",
      await until("$('#chModel')?.innerText.startsWith('one')"),
      await note(),
    );
    await ev(
      "(()=>{const r=window.route;window.route=o=>{if(o&&o.t==='chatState')window.chatSettings=o.settings;return r(o)};J({t:'localChat',op:'list'});return true})()",
    );
    await until("window.chatSettings");
    await pick("longest", 40);
    await t.type("Once upon");
    ok("typing goes into the chat", (await ev("document.querySelector('.chline textarea').value")) === "Once upon");
    ok("nothing is written before Enter", saved().length === 0);
    await t.key("enter");
    ok("the model answers", await until(rested + "&&" + answers + "===1", 60000), await note());
    const c = saved()[0];
    ok(
      "question and answer are saved, with an id",
      saved().length === 1 && c.messages.length === 2 && c.messages[1].text.length > 0 && c.messages[1].used > 0,
      c,
    );
    ok("only this user can open the chats", (fs.statSync(chats).mode & 0o777) === 0o700);
    ok("no session got the text", !(await t.screen(session)).includes("Once upon"));
    await t.type("And then");
    await t.key("enter");
    ok("it goes on in the same chat", await until(rested + "&&" + answers + "===2", 60000), await note());
    ok("one file, four messages", saved().length === 1 && saved()[0].messages.length === 4, saved()[0]);
  });
  await step("chat: another model", async () => {
    await click("$('#chModel')");
    const item = `document.querySelector('.mdmi[data-id="${id("b")}"]')`;
    await until(item);
    const place = await ev(
      "(()=>{const r=$('#mdmenu').getBoundingClientRect();return [r.top,r.bottom,innerHeight]})()",
    );
    ok("the menu is on the screen", place[0] > 0 && place[1] <= place[2], place);
    await click(item);
    ok("the name follows", await until("$('#chModel').innerText.startsWith('two')", 60000), await note());
    await click("[...document.querySelectorAll('#chat button')].find(b=>b.title==='Answer again')");
    ok(
      "the other model answers again",
      await t.waitFor(() => saved()[0].messages.length === 4 && saved()[0].messages[3].model === "two", 60000),
      saved()[0],
    );
    await until(rested);
  });
  await step("chat: context size", async () => {
    await pick("context", 8192);
    await t.waitFor(() => /8192/.test(fs.readFileSync(path.join(chats, "settings.json"), "utf8")));
    await until("chatSettings.context===8192");
    ok("a running session keeps its size", record().Context === CONTEXT, record());
    await ev(`(J({t:"close",id:${session}}),true)`);
    await until(`!byId[${session}]`);
    await t.waitFor(() => Date.now() > handed, HANDED_MS);
    await pick("context", 16384);
    ok(
      "without sessions the engine gets the smaller one",
      await t.waitFor(() => record().Context === 16384, 60000),
      record(),
    );
    if (await ev("!$('#chat').classList.contains('on')")) await ev("localModels.chat(),true");
    await click("document.querySelector('.chline textarea')");
    await t.type("Hello");
    await t.key("enter");
    ok(
      "the chat goes on after it",
      await t.waitFor(() => saved()[0].messages.length === 6 && saved()[0].messages[5].end !== "cut", 60000),
      await note(),
    );
    await until(rested);
  });
  await step("chat: a session ends below", async () => {
    const next = await t.newShell(),
      ends = await t.newShell();
    await ev("(CFG.closeOnExit=true,localModels.chat(),true)");
    await until("$('#chat').classList.contains('on')");
    await click("document.querySelector('.chline textarea')");
    await t.type("first ");
    await ev(`(J({t:"localChat",op:"list"}),post("I${ends}\\nexit\\r"),true)`);
    ok("the session is gone", await until(`!byId[${ends}]`));
    await t.type("second");
    ok(
      "the chat stays and keeps the keyboard",
      await until(
        "$('#chat').classList.contains('on')&&document.querySelector('.chline textarea').value==='first second'",
      ),
      await note(),
    );
    ok("no other session got the text", !(await t.screen(next)).includes("second"));
    await ev("(document.querySelector('.chline textarea').value='',true)");
  });
  await step("chat: cards, files, edit, settings", async () => {
    const cards = "[...document.querySelectorAll('.chatcard')].length";
    ok("the chat has a card", (await ev(cards)) === 1 && (await ev("$('.chatcard').classList.contains('on')")));
    ok("the session behind it is not marked", (await ev("document.querySelectorAll('#cards .card.on').length")) === 1);
    // files as the browser hands them over
    const drop = files =>
      ev(
        `(()=>{const d=new DataTransfer();for(const [n,b] of ${JSON.stringify(files)})d.items.add(new File([Uint8Array.from(atob(b),c=>c.charCodeAt(0))],n));$('#chat').dispatchEvent(new DragEvent('drop',{dataTransfer:d,bubbles:true,cancelable:true}));return true})()`,
      );
    const b64 = s => Buffer.from(s).toString("base64");
    await drop([["bad.pdf", b64("%PDF-1.4\nnothing")]]);
    ok("a damaged PDF is refused in words", await until("/damaged/.test($('#chat').innerText)"), await note());
    await drop([
      ["notes.txt", b64("alpha beta")],
      ["bill.pdf", fs.readFileSync(path.join(__dirname, "fixtures/documents/browser.pdf")).toString("base64")],
    ]);
    ok(
      "a dropped text file and a PDF are attached",
      await until("[...document.querySelectorAll('.chchip')].map(c=>c.innerText.trim()).join()==='notes.txt,bill.pdf'"),
      await note(),
    );
    const before = saved()[0].messages.length;
    await click("document.querySelector('.chline textarea')");
    await t.type("What is in it");
    await t.key("enter");
    await t.waitFor(
      () => saved()[0].messages.length === before + 2 && saved()[0].messages[before + 1].end !== "cut",
      60000,
    );
    await until(rested);
    ok("the file is saved with the question", saved()[0].messages[before].files?.[0].text === "alpha beta", saved()[0]);
    ok(
      "the system reads the PDF",
      /^Page 1\nInvoice 77[\s\S]*42 dollars for Müller[\s\S]*Page 2/.test(saved()[0].messages[before].files?.[1]?.text),
      saved()[0].messages[before].files,
    );
    await click("[...document.querySelectorAll('.chuser [title^=\"Change the question\"]')].pop()");
    await until("!!$('.chedit')");
    await ev("$('.chedit').select(),true");
    await t.type("Changed words");
    await t.key("enter");
    ok(
      "the last question is replaced",
      await t.waitFor(
        () => saved()[0].messages.length === before + 2 && saved()[0].messages[before].text === "Changed words",
        60000,
      ),
      saved()[0],
    );
    await until(rested);
    await click("$('.chuser [title^=\"Change the question\"]')");
    await until("!!$('.chedit')");
    await t.type(" again");
    await t.key("enter");
    ok("an earlier one goes on in a copy", await t.waitFor(() => saved().length === 2, 60000), saved().length);
    await until(rested);
    ok("with its own card", await until(cards + "===2"));
    await click("$('#chat [title=\"Chat settings\"]')");
    await until("!!$('#ch-instructions')");
    await click("$('#ch-instructions')");
    await t.type("Be brief");
    ok(
      "settings belong to this chat only",
      await t.waitFor(() => saved().filter(c => c.settings?.instructions === "Be brief").length === 1, 10000),
      saved().map(c => c.settings),
    );
    await click("$('#chat [title=\"Close settings\"]')");
    await click("$('.chatcard.on .cx')");
    ok("a closed card keeps the chat", (await until(cards + "===1")) && saved().length === 2);
    ok("and shows the other one", await until("$('.chatcard').classList.contains('on')"));
    await click("[...document.querySelectorAll('.chrow button')].find(b=>/^Delete/.test(b.title))");
    await click(t.button("#cfm", "Delete chat"));
    ok("one chat is left", await t.waitFor(() => saved().length === 1), saved().length);
    await click("document.querySelector('.chopen')");
    await until("$('.chatcard.on')&&document.querySelectorAll('.chuser').length>0");
  });
  await step("chat: delete", async () => {
    await ev("document.querySelector('.chrow .chopen').focus(),true");
    await click("[...document.querySelectorAll('.chrow button')].find(b=>/^Delete/.test(b.title))");
    await click(t.button("#cfm", "Delete chat"));
    ok("the chat is gone", await t.waitFor(() => saved().length === 0), saved());
    ok("so is its copy", !fs.readdirSync(chats).some(f => /^[0-9a-f]{8}-/.test(f)), fs.readdirSync(chats));
    ok("the page is empty again", await until("!document.querySelector('.chempty').hidden"));
  });
  // one small server plays an AI service and a SearXNG
  await step("chat: own service and web search", async () => {
    const asked = [];
    const server = require("http").createServer((q, r) => {
      let body = "";
      q.on("data", d => (body += d));
      q.on("end", () => {
        asked.push({ url: q.url, key: q.headers.authorization || "", body });
        if (q.url.startsWith("/search"))
          return r.end(
            J({ results: [{ title: "Found page", url: "https://a.example/page", content: "It is blue." }] }),
          );
        if (q.url === "/v1/models") return r.end(J({ data: [{ id: "far-model" }] }));
        for (const word of ["Blue", " [1]"]) r.write(`data: ${J({ choices: [{ delta: { content: word } }] })}\n\n`);
        r.end("data: [DONE]\n\n");
      });
    });
    await new Promise(go => server.listen(0, "127.0.0.1", go));
    const url = "http://127.0.0.1:" + server.address().port,
      fill = async (id, text) => {
        await click(`$('#${id}')`);
        await t.type(text);
      };
    try {
      await click("$('#chModel')");
      await click("$('#mdmenu [data-id=\"add\"]')");
      await until("!!$('#chs-name')");
      await fill("chs-name", "Far");
      await fill("chs-url", url);
      await fill("chs-key", "test-key-1");
      await click(t.button(".chsettings", "Show its models"));
      ok("the service lists its models", await until("$('#chs-pick')?.options.length===2"), await note());
      await fill("chs-models", "far-model");
      await click(t.button(".chsettings", "Save"));
      ok("the new service answers here", await until("$('#chModel').innerText.includes('far-model')"), await note());
      await click("$('.chweb')");
      await until("!!$('#chs-provider')");
      await ev("(()=>{const s=$('#chs-provider');s.value='searxng';s.onchange();return true})()");
      await fill("chs-weburl", url);
      await click(t.button(".chsettings", "Save"));
      ok("the search is on", await until("$('.chweb').getAttribute('aria-pressed')==='true'"), await note());
      ok("the page says where the question goes", /SearXNG/.test(await ev("$('.chaway').textContent")));
      await click("$('#chat [title=\"Chat settings\"]')");
      asked.length = 0;
      await click("document.querySelector('.chline textarea')");
      await t.type("What colour");
      await t.key("enter");
      ok("the service answered", await t.waitFor(() => saved()[0]?.messages[1]?.end === "stop", 30000), await note());
      await until(rested);
      const [search, question] = asked;
      ok("the search got the question and no key", /q=What%20colour$/.test(search?.url) && !search.key, asked);
      ok(
        "the service got the results, the question and its key",
        /It is blue[\s\S]*What colour/.test(question?.body) && question.key === "Bearer test-key-1",
        asked,
      );
      ok(
        "the words that were searched for are shown",
        await until("[...document.querySelectorAll('.chnote')].some(x=>x.textContent==='Searched for: What colour')"),
      );
      ok("the page found stands below", await until("$('.chsources a')?.textContent==='Found page'"));
      asked.length = 0;
      await click("document.querySelector('.chline textarea')");
      await t.type("and how big");
      await t.key("enter");
      ok("a second answer", await t.waitFor(() => saved()[0]?.messages[3]?.end === "stop", 30000), await note());
      await until(rested);
      ok(
        "the model writes the search words from the chat, then the search gets them",
        asked.length === 3 &&
          /What colour[\s\S]*New question: and how big/.test(asked[0].body) &&
          /[?&]q=/.test(asked[1].url) &&
          !/and%20how%20big/.test(asked[1].url),
        asked,
      );
      asked.length = 0;
      await click("$('.chcompact')");
      ok(
        "compact writes a summary",
        await t.waitFor(() => saved()[0]?.from === 2 && !!saved()[0].summary, 30000),
        await note(),
      );
      await until(rested);
      ok(
        "all messages stay, and the page says what the model reads",
        saved()[0].messages.length === 4 &&
          (await until("!!$('.chsummary')&&document.querySelectorAll('.chuser').length===2")),
      );
      ok("there is nothing more to compact", await until("$('.chcompact').hidden"));
      asked.length = 0;
      await click("document.querySelector('.chline textarea')");
      await t.type("thanks");
      await t.key("enter");
      await t.waitFor(() => saved()[0]?.messages[5]?.end === "stop", 30000);
      ok(
        "the next question goes with the summary",
        /Summary of the earlier part/.test(asked[asked.length - 1]?.body),
        asked,
      );
      const files = fs.readdirSync(chats).map(f => fs.readFileSync(path.join(chats, f), "utf8"));
      ok("the key is in no file as text", !files.some(x => x.includes("test-key-1")));
    } finally {
      server.close();
    }
  });
}
t.run(main);
