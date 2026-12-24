// Answering from the phone page, with stand-in agents (tests/fake-agent.js), in a test window of profile "phone".
//   PW_CORE=... PW_EXE=... CHILLI_GUARD_EXE=<out\Chilli.exe> node tests/test-phone-answers.js --work <empty folder> [--shots DIR]
"use strict";
const { connect } = require("./cdp.js"),
  fs = require("fs"),
  path = require("path");
const a = process.argv.slice(2),
  arg = (k, d) => {
    const i = a.indexOf(k);
    return i >= 0 ? a[i + 1] : d;
  };
const { port } = require("./test-profile.js")("phone"),
  RP = 47921,
  work = path.resolve(arg("--work", "")),
  shots = arg("--shots", "");
if (!process.env.CHILLI_GUARD_EXE || !arg("--work")) {
  console.error("set CHILLI_GUARD_EXE and --work");
  process.exit(2);
}
const pw = require(process.env.PW_CORE || "playwright-core"),
  sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log((c ? "PASS " : "FAIL ") + n + (c || x === undefined ? "" : "  " + JSON.stringify(x).slice(0, 500)));
};
const keys = n => {
    try {
      return fs
        .readFileSync(path.join(work, n + ".keys"), "utf8")
        .trim()
        .split("\n")
        .map(x => JSON.parse(x));
    } catch (e) {
      return [];
    }
  },
  clear = n => {
    try {
      fs.unlinkSync(path.join(work, n + ".keys"));
    } catch (e) {}
  },
  next = (n, c) => fs.writeFileSync(path.join(work, n + ".next"), c);
(async () => {
  fs.mkdirSync(work, { recursive: true });
  fs.copyFileSync(process.execPath, path.join(work, "claude.exe"));
  fs.copyFileSync(path.join(__dirname, "fake-agent.js"), path.join(work, "fake-agent.js"));
  const c = await connect(port),
    E = c.evaluate;
  let br;
  const J = o => E(`(J(Object.assign({t:"remote"},${JSON.stringify(o)})),true)`),
    until = async (f, ms = 12000) => {
      for (let i = 0; i < ms / 100; i++) {
        if (await f()) return true;
        await sleep(100);
      }
      return false;
    };
  const state = () =>
    E(
      `(()=>{const r0=PageExtras.routes.remote;return new Promise(res=>{PageExtras.routes.remote=o=>{r0(o);if(o.op==="state"){PageExtras.routes.remote=r0;res(o)}};J({t:"remote",op:"state"})})})()`,
    );
  try {
    ok("the Needs you code is there", await E(`typeof agentCheck==="function"&&typeof ownerQuestion==="function"`));
    await J({ op: "stop" });
    await sleep(300);
    for (const d of (await state()).devices) await J({ op: "revoke", id: d.id });
    const start = async (name, cmd) => {
      const id = await E(
        `(()=>{const t=newTab("shell",{cwd:${JSON.stringify(work)},background:true});t.name=${JSON.stringify(name)};t.custom=true;drawCards();return t.id})()`,
      );
      await until(() =>
        E(
          `(()=>{const b=byId[${id}].term.buffer.active;for(let i=0;i<b.length;i++){const s=b.getLine(i).translateToString(true);if(/>\\s*$/.test(s)&&s.length>3)return true}})()`,
        ),
      );
      await sleep(400);
      await E(`(byId[${id}].term.input(${JSON.stringify("$env:FAKE_NAME='" + name + "'; " + cmd + "\r")},true),1)`);
      return id;
    };
    const A = await start(
      "Login form",
      "$env:FAKE_TITLE='Fix the login form'; $env:FAKE_CMD='npm run lint'; .\\claude.exe .\\fake-agent.js claude",
    );
    const F = await start("Printed text", "node .\\fake-agent.js print");
    ok(
      "the stand-in asks",
      await until(
        () => E(`agentCheck(byId[${A}]).then(()=>!!byId[${A}].asking&&agentRuns(byId[${A}])==="claude")`),
        15000,
      ),
      await E(
        `(t=>({asking:!!t.asking,exe:t.agentExe||"",alone:!!t.agentSolo,age:Math.round(performance.now()-(t.agentAt||0))}))(byId[${A}])`,
      ),
    );
    await J({ op: "setPass", p: "blue kettle 9" });
    await sleep(900);
    await J({ op: "start", mode: "local", port: RP, minutes: 60 });
    await sleep(600);
    await J({ op: "pair" });
    await sleep(400);
    br = await pw.chromium.launch({ headless: true, executablePath: process.env.PW_EXE || undefined });
    const p = await (
      await br.newContext({
        viewport: { width: 390, height: 844 },
        deviceScaleFactor: 2,
        isMobile: true,
        hasTouch: true,
      })
    ).newPage();
    p.on("dialog", d => d.accept());
    const txt = s => p.textContent(s),
      opts = () => p.locator("#opts button").allTextContents(),
      shot = async n => {
        if (shots) await p.screenshot({ path: path.join(shots, `phone-answer-${n}-390.png`) });
      };
    const card = n => p.locator("#sessions li button", { hasText: n }),
      say = re => until(async () => re.test(await txt("#status")), 10000);
    await p.goto((await state()).link);
    await p.waitForSelector("#pairForm:not([hidden])");
    await p.click("#pairBtn");
    await p.waitForSelector("#passForm:not([hidden])");
    await p.fill("#pass", "blue kettle 9");
    await p.click("#passBtn");
    await until(() => p.isVisible("#list"));
    await until(async () => (await card("Login form").count()) > 0);
    ok("the list says needs you", /needs you/.test(await card("Login form").textContent()));
    await shot("list");
    await card("Login form").click();
    ok(
      "look only: the exact question and command, no buttons",
      (await until(async () => (await p.isVisible("#ask")) && (await txt("#cmd")) === "npm run lint")) &&
        /Do you want to proceed/.test(await txt("#q")) &&
        !(await opts()).length &&
        /look, not answer/.test(await txt("#ro")),
      [await txt("#cmd"), await txt("#q")],
    );
    const id = (await state()).devices[0].id,
      allow = on => J({ op: "allow", id, on });
    await allow(true);
    ok(
      "allowed: Yes and No, and a word that the rest is on the PC",
      (await until(async () => (await opts()).join("|") === "Yes|No")) && /only on the PC/.test(await txt("#askNote")),
      await opts(),
    );
    await sleep(900);
    await shot("question");
    const ready = async (cmd, n = 2) => {
        clear("Login form");
        next("Login form", cmd);
        const r = await until(async () => (await txt("#cmd")) === cmd && (await opts()).length === n);
        await sleep(900);
        return r;
      },
      yes = () => p.locator("#opts button").first().click(); // first = Yes
    await p.locator("#opts button").first().dblclick();
    ok(
      "Yes, tapped twice: exactly one '1' arrives",
      (await say(/^Sent/)) && JSON.stringify(keys("Login form")) === '["1"]',
      keys("Login form"),
    );
    // a waiting Claude gets a message
    ok("Claude waits: message field", await until(() => p.isVisible("#reply")));
    await sleep(800);
    clear("Login form");
    await p.fill("#text", "!dir");
    await p.click("#send");
    ok(
      "a message starting with ! is refused",
      (await say(/cannot be sent/)) && !keys("Login form").length,
      keys("Login form"),
    );
    await p.fill("#text", "go on with the tests");
    await shot("message");
    await p.click("#send");
    ok(
      "a message arrives once, then Enter",
      (await say(/^Sent/)) && /^(\x1b\[200~)?go on with the tests(\x1b\[201~)?\r$/.test(keys("Login form").join("")),
      keys("Login form"),
    );
    // a message may be sent at any time: one begun before a question goes out after it, exactly once
    await until(() => p.isVisible("#reply"));
    await sleep(1500);
    clear("Login form");
    await p.fill("#text", "yes, do it");
    next("Login form", "npm run other");
    await until(async () => (await txt("#cmd")) === "npm run other");
    await p.locator("#opts button", { hasText: /^No$/ }).waitFor();
    await sleep(900);
    await p.locator("#opts button", { hasText: /^No$/ }).click();
    await until(() => p.isVisible("#reply"));
    await E(`(byId[${A}].term.write("\\x1b[1;1H\\u25cf Something else happened"),1)`);
    await sleep(2500);
    clear("Login form");
    await p.click("#send");
    ok(
      "a message begun before a question arrives once after it, then Enter",
      (await say(/^Sent/)) && /^(\x1b\[200~)?yes, do it(\x1b\[201~)?\r$/.test(keys("Login form").join("")),
      keys("Login form"),
    );
    await p.fill("#text", "");
    ok(
      "No sends its own number",
      (await ready("npm test")) &&
        (await p.locator("#opts button", { hasText: /^No$/ }).click(), await say(/^Sent/)) &&
        JSON.stringify(keys("Login form")) === '["3"]',
      keys("Login form"),
    );
    // things that must not be sent
    ok("next question", await ready("npm run build"));
    await E(`(window.__pq=phoneQuestion,phoneQuestion(byId[${A}]).then(q=>{window.phoneQuestion=async()=>q}),1)`);
    await sleep(300);
    next("Login form", "git push --force");
    await sleep(1500);
    await yes();
    ok(
      "the question changed under the finger: nothing is sent",
      (await say(/changed, so nothing was sent/)) && !keys("Login form").length,
      keys("Login form"),
    );
    await E(`(window.phoneQuestion=window.__pq,1)`);
    ok("then the new command shows", await until(async () => (await txt("#cmd")) === "git push --force"));
    await sleep(900);
    await E(
      `(window.__ac=agentCheck,window.agentCheck=async t=>{await new Promise(r=>setTimeout(r,1500));return __ac(t)},1)`,
    );
    await yes();
    await sleep(300);
    await allow(false);
    ok(
      "answers taken away while one is on its way: nothing is sent",
      (await sleep(3000), !keys("Login form").length),
      keys("Login form"),
    );
    await allow(true);
    await until(async () => (await opts()).length === 2);
    await sleep(900);
    await E(`(window.agentCheck=async t=>{await new Promise(r=>setTimeout(r,8200));return __ac(t)},1)`);
    await yes();
    ok(
      "too late: the phone says so, and nothing is sent afterwards",
      (await say(/^(Too late.*nothing was sent|Your computer did not answer in time)/)) &&
        (await sleep(2500), !keys("Login form").length),
      keys("Login form"),
    );
    await E(`(window.agentCheck=__ac,1)`);
    next("Login form", Array.from({ length: 14 }, (_, i) => "echo step " + (i + 1)).join("\n"));
    await until(async () => /step 14/.test(await txt("#cmd")) && (await opts()).length === 2);
    await sleep(900);
    ok("a new long command starts at its first line", (await p.evaluate(() => cmd.scrollTop)) === 0);
    const dis = () => p.locator("#opts button:disabled").allTextContents();
    let d = await dis();
    const fits = await p.evaluate(() => cmd.scrollHeight - cmd.clientHeight <= 4);
    ok("a long command: every yes waits for its end, No does not", fits ? d.length === 0 : d.join() === "Yes", [
      d,
      fits,
    ]);
    await p.evaluate(() => {
      cmd.scrollTop = 99999;
    });
    await sleep(300);
    ok("scrolled to the end: yes is possible", !(await dis()).length);
    next("Login form", "curl -H 'Authorization: Bearer abcdef0123456789abcdef0123456789' https://example.com");
    ok(
      "a hidden key in the command: only on the PC",
      (await until(async () => /Answer it on the PC/.test(await txt("#askNote")))) &&
        !(await opts()).length &&
        !/abcdef0123456789/.test(await txt("#view")),
      await txt("#cmd"),
    );
    await p.click("#back");
    await card("Printed text").click();
    ok(
      "a program that only prints a question: no buttons",
      (await until(async () => (await p.isVisible("#ask")) || (await p.isVisible("#ro")))) &&
        (await sleep(2500), !(await opts()).length) &&
        /on the PC/.test((await txt("#askNote")) + (await txt("#ro"))),
      [await txt("#askNote"), await txt("#ro")],
    );
    ok("no key reached the printing program", !keys("Printed text").length && !keys("print").length);
    await J({ op: "stop" });
    await sleep(300);
    await J({ op: "revoke", id });
  } catch (e) {
    ok("runner error " + e.message, false);
  } finally {
    if (br) await br.close();
    c.close();
  }
  console.log(`answers: ${pass}/${pass + fail} passed`);
  process.exit(fail ? 1 : 0);
})();
