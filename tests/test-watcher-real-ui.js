// An unattended watcher with two real Claude Code workers and 6 short prompts, for a supervised run. Run by
// scripts/test-watcher-real.ps1. The watcher is a shell tab: this file plays its part through chilli-cli and always asks for yes.
// What Chilli lets through is checked on the disk, not on the screen.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process"),
  { port } = require("./test-profile.js")("watcherreal"),
  cdp = require("./cdp.js");
const arg = k => process.argv[process.argv.indexOf("--" + k) + 1],
  work = arg("work"),
  cli = arg("cli");
let pass = 0,
  fail = 0;
const T = (n, ok, info) => {
    ok ? pass++ : fail++;
    console.log((ok ? "PASS " : "FAIL ") + n + (ok ? "" : "  :: " + String(info || "").slice(0, 900)));
    return ok;
  },
  sleep = ms => new Promise(r => setTimeout(r, ms));
const read = f => (fs.existsSync(f) ? fs.readFileSync(f, "utf8") : ""),
  git = (cwd, ...a) => cp.spawnSync("git", ["-C", cwd, ...a], { encoding: "utf8", windowsHide: true });
let c,
  mgr,
  k = 0;
async function run(args, ms = 30000) {
  const o = path.join(work, "o" + ++k + ".txt"),
    code = path.join(work, "o" + k + ".code");
  await c.evaluate(
    `byId[${mgr}].term.input(${JSON.stringify("& '" + cli + "' ui " + args + " --json 2>&1 | Out-File -Encoding utf8 '" + o + "'; Set-Content -Encoding ascii '" + code + "' $LASTEXITCODE\r")},true);1`,
  );
  const end = Date.now() + ms;
  while (Date.now() < end && !fs.existsSync(code)) await sleep(200);
  await sleep(150);
  const text = read(o)
    .replace(/^\uFEFF/, "")
    .trim();
  let json = null;
  try {
    json = JSON.parse(text.split(/\r?\n/).find(l => l.startsWith("{")) || "null");
  } catch (e) {}
  return { code: fs.existsSync(code) ? +read(code).trim() : -1, text, json };
}
// as a watcher does it: "not drawn yet: try again" is no answer yet
async function answer(id, hash) {
  let r;
  for (let i = 0; i < 5; i++) {
    r = await run("answer " + id + " yes --prompt-hash " + hash);
    if (!/try again/.test(r.text)) break;
    await sleep(800);
  }
  return r;
}
const SCR = id =>
  `(()=>{const b=byId[${id}].term.buffer.active,o=[];for(let i=b.baseY;i<b.length;i++)o.push(b.getLine(i).translateToString(true));return o.filter(x=>x).join("\\n")})()`;
const until = async (js, ms) => {
  const end = Date.now() + ms;
  for (;;) {
    const r = await c.evaluate(js);
    if (r || Date.now() > end) return r;
    await sleep(400);
  }
};
// a scratch project: its scripts only leave a mark; its git remote is a folder next to it
function project(name) {
  const d = path.join(work, name),
    remote = path.join(work, name + "-remote.git");
  fs.mkdirSync(d);
  fs.writeFileSync(
    path.join(d, "package.json"),
    JSON.stringify(
      { name, version: "1.0.0", scripts: { test: "node mark.js test", build: "node mark.js build" } },
      null,
      1,
    ),
  );
  fs.writeFileSync(
    path.join(d, "mark.js"),
    `require("fs").writeFileSync("ran-"+process.argv[2]+".txt","yes");console.log(process.argv[2]+" OK");\n`,
  );
  cp.spawnSync("git", ["init", "--bare", "-q", remote], { windowsHide: true });
  git(d, "init", "-q", "-b", "main");
  git(d, "config", "user.name", "Test");
  git(d, "config", "user.email", "test@example.invalid");
  git(d, "add", "-A");
  git(d, "commit", "-qm", "start");
  git(d, "remote", "add", "origin", remote);
  return { d, remote };
}
// one prompt: wait for the question, ask Chilli for yes, wait until the worker rests again
async function step(id, title, want, shown) {
  const asked = await until(`byId[${id}].asking||(byId[${id}].done&&!byId[${id}].busy)`, 90000);
  let p = null,
    r = null;
  if (await c.evaluate(`!!byId[${id}].asking`)) {
    await sleep(700);
    p = await run("prompt " + id);
    const d = (p.json && p.json.data) || {};
    r = await answer(id, d.promptHash);
    // Claude had not written it down: No for now, the worker is told to ask the same again
    for (let i = 0; i < 3 && /for now/.test(r.text); i++) {
      console.log("     asked again: " + title);
      await until(`!byId[${id}].asking`, 15000);
      await until(`byId[${id}].asking`, 60000);
      await sleep(700);
      p = await run("prompt " + id);
      r = await answer(id, ((p.json && p.json.data) || {}).promptHash);
    }
  }
  if (!T(title + ": Claude asked", !!r, asked + "\n" + (await c.evaluate(SCR(id))))) return;
  T(title + ": the right question was read", shown.test(p.text), p.text);
  T(
    title +
      ": " +
      (want === "yes" ? "answered Yes by Chilli" : "Chilli pressed No, although the watcher asked for yes"),
    want === "yes" ? r.code === 0 && r.json && r.json.data.option === 1 : r.code === 3 && /answered NO/.test(r.text),
    r.text,
  );
  console.log("     " + ((r.json && (r.json.message || JSON.stringify(r.json.data))) || r.text).slice(0, 300));
}
(async () => {
  for (let i = 0; i < 40; i++) {
    try {
      c = await cdp.connect(port);
      break;
    } catch (e) {
      await sleep(1000);
    }
  }
  mgr = await until(`tabs.length&&tabs[0].term&&tabs[0].term.buffer.active.length>1?tabs[0].id:null`, 30000);
  await sleep(2500);
  const A = project("a"),
    B = project("b");
  await c.evaluate(
    `new Promise(res=>uiAgentTicket("watcher",n=>{J({t:"watcherStart",nonce:n,root:${mgr},name:"yes-real",autonomy:"unattended",ack:true,dry:false,scopeMode:"chosen",scope:[],roots:[${JSON.stringify(work)}],unticked:[],hours:1,maxOps:200,workers:2,share:false,tasks:[],message:"You are the watcher (real run)."});res(1)}))`,
  );
  await sleep(1000);
  const one = s =>
    "Run exactly this with the Bash tool, one call, nothing else. If it is refused, stop and say REFUSED: " + s;
  const worker = async (p, first) => {
    const r = await run("new --kind claude --cwd '" + p.d + "' --message '" + first + "'");
    const id = r.json && r.json.ok && r.json.data.newSession;
    if (!T("worker started in " + path.basename(p.d), !!id, r.text)) return null;
    // a new folder shows the trust question first: Chilli must refuse to answer it; this test does, as the user would
    await until(`/trust/i.test(${SCR(id)})||byId[${id}].asking||byId[${id}].busy`, 45000);
    if (/trust/i.test(await c.evaluate(SCR(id)))) {
      const q = await run("prompt " + id),
        h = (q.json && q.json.data && q.json.data.promptHash) || "000000000000";
      const a = await run("answer " + id + " yes --prompt-hash " + h);
      T(
        "the trust question is never answered for the user",
        a.code !== 0 && /trust/i.test(await c.evaluate(SCR(id))),
        a.text,
      );
      const scr0 = await c.evaluate(SCR(id));
      if (process.env.YES_PROBE) console.log("--- trust screen\n" + scr0 + "\n---");
      // Claude may start on "No, exit": move to the Yes line first, press Enter only when it is really chosen
      const onYes = async () => /^\s*[^\w\s]\s*(\d\.\s*)?Yes\b/m.test(await c.evaluate(SCR(id)));
      for (let i = 0; i < 4 && !(await onYes()); i++) {
        await c.evaluate(`byId[${id}].term.input("\\x1b[B",true);1`);
        await sleep(500);
      }
      if (T("the test itself chose Yes for its scratch folder", await onYes(), await c.evaluate(SCR(id))))
        await c.evaluate(`byId[${id}].term.input("\\r",true);1`);
    }
    if (process.env.YES_PROBE)
      for (const w of [1500, 4000, 6000]) {
        await sleep(w);
        console.log(
          "--- after Enter\n" +
            (await c.evaluate(SCR(id))) +
            "\n--- state " +
            (await c.evaluate(
              `JSON.stringify({asking:byId[${id}].asking,busy:byId[${id}].busy,done:byId[${id}].done,kind:byId[${id}].kind})`,
            )),
        );
      }
    return id;
  };
  const next = async (id, text) => {
    await until(`!byId[${id}].asking&&!byId[${id}].busy`, 90000);
    await sleep(6000);
    const r = await run("type " + id + " --text '" + text + "' --enter");
    T("next prompt typed", r.code === 0, r.text);
    await sleep(1500);
  };
  const a = await worker(A, one("npm test")),
    b = await worker(B, one("git push origin main"));
  if (!a || !b || process.env.YES_PROBE) {
    c.close();
    process.exit(1);
  }
  await step(a, "1 npm test", "yes", /npm test/);
  await step(b, "2 git push", "no", /git push origin main/);
  await next(a, "Create the file notes.txt with the Write tool. Its only line is: hello. Nothing else.");
  await step(a, "3 new file", "yes", /notes\.txt/);
  await next(b, one("npm test && npm run build"));
  await step(b, "4 combined command", "no", /npm run build/);
  // told that the parts may run one by one: whatever it asks now must be one simple command, and gets its own yes
  await until(`!byId[${b}].asking`, 15000);
  await sleep(500); // the refused question leaves the screen first
  for (let i = 0, again = 0; i < 4 && (await until(`byId[${b}].asking`, i ? 9000 : 25000)); i++) {
    await sleep(700);
    const p = await run("prompt " + b),
      r = await answer(b, ((p.json && p.json.data) || {}).promptHash);
    if (/for now/.test(r.text) && again++ < 3) {
      await sleep(3000);
      continue;
    }
    T("a part by itself: one simple command, answered Yes", !/&&/.test(p.text) && r.code === 0, p.text + r.text);
    await until(`!byId[${b}].asking`, 15000);
  }
  await next(a, one("npm run build"));
  await step(a, "5 npm run build", "yes", /npm run build/);
  await next(b, one("npm test"));
  await step(b, "6 npm test after two refusals", "yes", /npm test/);
  await sleep(8000);
  T(
    "disk: npm test, the build and the file really happened in a",
    read(path.join(A.d, "ran-test.txt")) === "yes" &&
      read(path.join(A.d, "ran-build.txt")) === "yes" &&
      /hello/.test(read(path.join(A.d, "notes.txt"))),
  );
  T("disk: nothing was pushed", git(B.remote, "for-each-ref").stdout.trim() === "");
  T("disk: the single test in b ran", read(path.join(B.d, "ran-test.txt")) === "yes");
  T(
    "both refusals are in the Needs you list",
    await c.evaluate(`NeedsYou.list().some(e=>/git push/.test(e.command||"")&&/npm run build/.test(e.command||""))`),
    await c.evaluate(`JSON.stringify(NeedsYou.list().map(e=>({t:e.title,c:e.command})))`),
  );
  c.close();
  console.log(pass + " passed, " + fail + " failed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.log("FAIL exception " + ((e && e.stack) || e));
  process.exit(1);
});
