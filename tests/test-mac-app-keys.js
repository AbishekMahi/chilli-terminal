// The real Mac app and the saved API keys: a stand-in service on this computer, chilli-cli in a session, real clicks on the question.
//   node tests/test-mac-app-keys.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  http = require("http");
const { create } = require("./mac-app.js");
const t = create("keys", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, click, sees, put } = t;
const J = JSON.stringify,
  SECRET = "test-value-4711-0815";

const got = [];
const service = http.createServer((q, a) => {
  let body = "";
  q.on("data", d => (body += d));
  q.on("end", () => {
    got.push({ method: q.method, url: q.url, key: q.headers.authorization, body });
    if (q.url === "/api/away") return a.writeHead(302, { Location: "http://localhost:1/steal" }).end();
    a.setHeader("Content-Type", "application/json");
    a.end(J({ hello: "SERVICE-" + got.length, echo: q.headers.authorization }));
  });
});
const word = b => `[...document.querySelectorAll('#cfm button')].find(b=>b.textContent===${J(b)})`;
const answer = async b => {
  const there = await until("!!" + word(b), 15000);
  await t.sleep(900); // the question takes no click in its first moment
  if (there) await click(word(b));
  return there;
};
const files = dir =>
  fs.readdirSync(dir, { withFileTypes: true }).flatMap(f => {
    const p = path.join(dir, f.name);
    return f.isDirectory() ? files(p) : f.isFile() ? [p] : [];
  });

async function main() {
  await new Promise(r => service.listen(0, "127.0.0.1", r));
  const url = "http://127.0.0.1:" + service.address().port;
  await t.start();
  await t.prompt(await ev("active.id"));
  const work = path.join(t.root, "shop"),
    other = path.join(t.root, "other");
  fs.mkdirSync(work);
  fs.mkdirSync(other);
  const save = o =>
    ev(
      `(J(${J({ t: "vault", op: "save", service: "other", header: "", folder: fs.realpathSync(work), value: SECRET, ...o })}),true)`,
    );

  await step("save", async () => {
    await ev(
      "(window.__v=[],(r=>{window.route=function(o){if(o&&/^vault/.test(o.t))__v.push(o);return r.apply(this,arguments)}})(window.route),true)",
    );
    await save({ name: "SHOP_TOKEN", url, run: true });
    ok("a key is saved", await until("__v.some(o=>o.t==='vault'&&o.keys.length===1)"), await ev("__v"));
    ok("the page never gets its value", !(await ev("JSON.stringify(__v)")).includes(SECRET));
    const held = files(t.root).filter(f => fs.readFileSync(f).includes(SECRET));
    ok("no file holds it in plain text", held.length === 0, held);
  });

  const id = await t.newShell(work);
  await t.prompt(id);
  await step("call", async () => {
    await put(id, "chilli-cli keys list\r");
    ok("the session sees the name", await sees(id, "SHOP_TOKEN"), await t.screen(id));
    await put(id, "chilli-cli keys call SHOP_TOKEN GET /api/first\r");
    ok("the user is asked", await until("!!" + word("Don't allow"), 15000), await t.screen(id));
    ok("nothing was sent before the answer", got.length === 0);
    await answer("Don't allow");
    ok("no means no", (await sees(id, "refused", 15000)) && got.length === 0, await t.screen(id));
  });

  const second = await t.newShell(work);
  await t.prompt(second);
  await step("allowed for the project", async () => {
    await save({ name: "OTHER_TOKEN", url, run: true });
    await put(second, "chilli-cli keys call OTHER_TOKEN GET /api/first\r");
    const label = await until(
      "[...document.querySelectorAll('#cfm button')].some(b=>/^Always/.test(b.textContent))",
      15000,
    );
    ok("it can be allowed for good", label, await t.screen(second));
    await answer(
      await ev("[...document.querySelectorAll('#cfm button')].find(b=>/^Always/.test(b.textContent)).textContent"),
    );
    ok("the answer arrives", await sees(second, "SERVICE-1", 15000), await t.screen(second));
    ok("the service got the key", got[0]?.key === "Bearer " + SECRET && got[0].url === "/api/first", got);
    ok("the session did not", !(await t.screen(second)).includes(SECRET), await t.screen(second));
    await put(second, "clear; chilli-cli keys call OTHER_TOKEN GET /api/again\r");
    ok("the second time without a question", await sees(second, "SERVICE-2", 15000), await t.screen(second));
    await put(second, "clear; chilli-cli keys call OTHER_TOKEN GET /api/away\r");
    await t.sleep(2500);
    ok("a redirect is not followed", got.length === 3, got);
  });

  await step("a change is asked every time", async () => {
    await put(second, `clear; chilli-cli keys call OTHER_TOKEN POST /api/deploy '{"app":"shop"}'\r`);
    ok("asked again", await until("!!" + word("Don't allow"), 15000), await t.screen(second));
    const text = await ev("$('#cfm').textContent");
    ok(
      "with method, address and body",
      /POST/.test(text) && text.includes("/api/deploy") && text.includes('"app"'),
      text,
    );
    ok(
      "and no Always",
      !(await ev("[...document.querySelectorAll('#cfm button')].some(b=>/^Always/.test(b.textContent))")),
    );
    const first = await ev(
      "[...document.querySelectorAll('#cfm button')].filter(b=>b.textContent!==\"Don't allow\")[0].textContent",
    );
    await answer(first);
    ok("a click sends it", await t.waitFor(async () => got.length === 4, 15000), got);
    ok("exactly that", got[3]?.method === "POST" && got[3].body === '{"app":"shop"}', got[3]);
  });

  await step("run", async () => {
    fs.writeFileSync(
      path.join(work, "show.js"),
      "console.log('LENGTH-'+process.env.OTHER_TOKEN.length);console.log('VALUE='+process.env.OTHER_TOKEN);process.exit(7)",
    );
    await put(second, `clear; chilli-cli keys run OTHER_TOKEN -- '${process.execPath}' show.js; echo "CODE-$?"\r`);
    ok("a command is asked for by itself", await until("!!" + word("Don't allow"), 15000), await t.screen(second));
    const first = await ev(
      "[...document.querySelectorAll('#cfm button')].filter(b=>b.textContent!==\"Don't allow\"&&!/^Always/.test(b.textContent))[0].textContent",
    );
    await answer(first);
    ok("the command gets the key", await sees(second, "LENGTH-" + SECRET.length, 20000), await t.screen(second));
    ok("its exit code comes back", await sees(second, "CODE-7"), await t.screen(second));
    const screen = await t.screen(second);
    ok("the printed key is hidden", screen.includes("VALUE=[") && !screen.includes(SECRET), screen);
  });

  await step("another project", async () => {
    const id = await t.newShell(other);
    await t.prompt(id);
    const before = got.length;
    await put(id, `chilli-cli keys call OTHER_TOKEN GET /api/first; echo "CODE-$?"\r`);
    ok("cannot use the key", await sees(id, "CODE-", 15000), await t.screen(id));
    await t.sleep(800);
    ok("and nobody is asked", got.length === before && !(await ev("!!$('#cfm')")), await t.screen(id));
  });
}

t.run(main).finally(() => service.close());
