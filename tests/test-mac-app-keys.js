// The real Mac app and the saved API keys: a stand-in service on this computer, chilli-cli in a session, real clicks on the question.
//   node tests/test-mac-app-keys.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  http = require("http");
const { create } = require("./mac-app.js");
const t = create("keys", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, click, sees, put, type, key } = t;
const J = JSON.stringify,
  SECRET = "test-value-4711-0815";

const got = [],
  first = []; // the one request that Chilli sends by itself after a key is saved
const service = http.createServer((q, a) => {
  let body = "";
  q.on("data", d => (body += d));
  q.on("end", () => {
    if (q.url === "/") {
      first.push({ method: q.method, key: q.headers.authorization, body });
      return a.end("{}");
    }
    got.push({ method: q.method, url: q.url, key: q.headers.authorization, body });
    if (q.headers.authorization === "Bearer bad-key") return a.writeHead(401).end();
    if (q.url === "/api/me" && !q.headers.authorization) return a.writeHead(401).end();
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
    ok(
      "it is tested with one request that only reads",
      (await t.waitFor(async () => first.length === 1, 10000)) && first[0].method === "GET" && !first[0].body,
      first,
    );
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
      "Always only for everything",
      (await ev(
        "[...document.querySelectorAll('#cfm button')].map(b=>b.textContent).filter(x=>/^Always/.test(x)).join()",
      )) === "Always everything",
    );
    const first = await ev(
      "[...document.querySelectorAll('#cfm button')].filter(b=>b.textContent!==\"Don't allow\"&&!/^Always/.test(b.textContent))[0].textContent",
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

  await step("a key that the session prepares", async () => {
    const NEW = "pasted-by-the-user-99";
    const field = f => `document.querySelector('#cfm [aria-label="${f}"]')`;
    const paste = async text => {
      await t.sleep(900);
      await click(field("Key"));
      await type(text);
      await click(word("Save and test"));
    };
    await put(second, `clear; chilli-cli keys setup UMAMI_API_KEY --url ${url}/api --test /me\r`);
    ok("a box opens", await until("!!" + field("Key"), 15000), await t.screen(second));
    ok("it shows the server", (await ev("document.querySelector('#cfm .vgoes b').textContent")) === new URL(url).host);
    ok("the key has the keyboard", await until(`document.activeElement===${field("Key")}`));
    await t.shot?.("keys-box");
    await paste("bad-key");
    ok(
      "a wrong key is said at once",
      await until("/refused this key/.test($('#cfm').textContent)", 15000),
      await ev("$('#cfm').textContent"),
    );
    ok("the session still waits", !/saved,/.test(await t.screen(second)));
    await paste(NEW);
    ok("the right one closes the box", await until("!$('#cfm')", 15000), await ev("$('#cfm')?.textContent"));
    ok("the session goes on by itself", await sees(second, "and the service takes it", 15000), await t.screen(second));
    ok(
      "the test used the key",
      got.some(g => g.url === "/api/me" && g.key === "Bearer " + NEW),
      got,
    );
    ok("the key is in no file", !files(t.root).some(f => fs.readFileSync(f).includes(NEW)));
    await put(second, "clear; chilli-cli keys call UMAMI_API_KEY GET /websites\r");
    await answer("Allow this time");
    ok("the session can use it", await t.waitFor(async () => got.at(-1).url === "/api/websites", 15000), got.at(-1));
    ok("and never saw it", !(await t.screen(second)).includes(NEW));
    await put(second, "clear; chilli-cli keys setup UMAMI_API_KEY --url http://localhost:1/x\r");
    ok("a saved key cannot get another address", await sees(second, "already a key", 15000), await t.screen(second));
    await put(second, "clear; chilli-cli keys replace UMAMI_API_KEY\r");
    ok("it can be replaced", await until("!!" + field("Key"), 15000), await t.screen(second));
    ok("without an address to change", !(await ev("!!" + field("Address"))));
    await t.sleep(900);
    await click(word("Not now"));
    ok("Not now is told to the session", await sees(second, "Not now", 15000), await t.screen(second));
  });

  await step("the settings", async () => {
    const press = text => click(`[...document.querySelectorAll('.vk button')].find(b=>b.textContent===${J(text)})`);
    const words = () => ev("document.querySelector('.vk').textContent");
    await ev("(openSettings('apikeys'),true)");
    ok(
      "each key is one row",
      await until("document.querySelectorAll('.vk details.lc').length===3", 10000),
      await words(),
    );
    ok("with its state", /Works/.test(await words()), await words());
    await press("Add key");
    ok("the services are listed", await until("document.querySelectorAll('.vk .vpick button').length===29"));
    await type("github");
    ok(
      "and can be searched",
      (await ev("[...document.querySelectorAll('.vk .vpick button')].filter(b=>!b.hidden).length")) === 2,
    );
    await press("GitHub");
    ok(
      "the address is filled in and the key has the keyboard",
      await until(
        "document.querySelector('.vgoes b')?.textContent==='api.github.com'&&document.activeElement.dataset.f==='Key'",
      ),
      await words(),
    );
    await press("Cancel");
    await key("escape");
  });

  await step("without questions", async () => {
    const press = text => click(`[...document.querySelectorAll('.vk button')].find(b=>b.textContent===${J(text)})`);
    await ev("(openSettings('apikeys'),true)");
    await until("!!document.querySelector('.vfree button')", 10000);
    await press("Use keys without asking");
    ok("it says what that means", await until("/change and delete/.test($('#cfm')?.textContent)"));
    await answer("Use without asking");
    ok("the switch is on", await until("/Ask me again/.test(document.querySelector('.vfree')?.textContent)", 10000));
    await key("escape");
    const before = got.length;
    await put(second, `clear; chilli-cli keys call OTHER_TOKEN DELETE /api/free; echo "CODE-$?"\r`);
    ok("a change goes out", await t.waitFor(async () => got.length === before + 1, 15000), await t.screen(second));
    ok("nobody was asked", got[before]?.method === "DELETE" && !(await ev("!!$('#cfm')")), got[before]);
    await ev("(openSettings('apikeys'),true)");
    await until("!!document.querySelector('.vfree button')", 10000);
    await press("Ask me again");
    await until("/Use keys without asking/.test(document.querySelector('.vfree')?.textContent)", 10000);
    await key("escape");
    await put(second, `clear; chilli-cli keys call OTHER_TOKEN DELETE /api/again\r`);
    ok("turned on again, it asks", await until("!!" + word("Don't allow"), 15000), await t.screen(second));
    await answer("Don't allow");
    ok("and a no sends nothing", got.length === before + 1, got.length);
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
