// The chat opens links in a question. Without the internet: what may not be opened is refused, and the answer still comes.
//   node tests/test-mac-app-pages.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const http = require("http");
const t = require("./mac-app.js").create("pages", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until } = t;
const J = JSON.stringify;

const asked = [];
let visits = 0; // of the page on this computer that must stay unread
const server = http.createServer((q, r) => {
  let body = "";
  q.on("data", d => (body += d));
  q.on("end", () => {
    if (q.url === "/v1/models") return r.end(J({ data: [{ id: "m" }] }));
    if (q.method === "GET") {
      visits++;
      return r.end("SECRET");
    }
    asked.push(J(JSON.parse(body).messages));
    r.setHeader("content-type", "text/event-stream");
    r.end('data: {"choices":[{"delta":{"content":"The answer"}}]}\n\ndata: [DONE]\n\n');
  });
});
const text = s => ev(`(document.querySelector(${J(s)})||{}).textContent||""`);
const answers = "document.querySelectorAll('#chat .chmodel:not(.chlive)').length";

t.run(async () => {
  await new Promise(r => server.listen(0, "127.0.0.1", r));
  await t.start();
  t.cleanups.push(() => server.close());
  const port = server.address().port;
  await step("a chat with a service", async () => {
    await ev(
      "(()=>{const r=window.route;window.route=o=>{if(o&&o.t==='chatState'){window.chatSettings=o.settings;window.chatServices=o.services}return r(o)};localModels.chat();J({t:'localChat',op:'list'});return true})()",
    );
    await until("window.chatSettings");
    await ev(
      `(J({t:"localChat",op:"serviceSave",name:"Fake",url:"http://127.0.0.1:${port}/v1",key:"",models:["m"]}),true)`,
    );
    await until("(window.chatServices||[]).length===1");
    await ev(
      "(Object.assign(chatSettings,{service:chatServices[0].id,model:'m'}),J({t:'localChat',op:'settings',settings:chatSettings}),true)",
    );
    ok("it answers", await until("chatSettings.model==='m'"));
  });
  await step("a link in the message", async () => {
    await t.type("what is in https://127.0.0.1/a and https://example.invalid/b ?");
    ok("each link is shown before it is sent", await until("document.querySelectorAll('#chat .chlink').length===2"));
    ok("and who gets its address", /opens these links.*Jina AI/.test(await text("#chat")), await text("#chat"));
    await ev("(document.querySelectorAll('#chat .chlink button')[1].click(),true)");
    ok("one is left out", await until("document.querySelectorAll('#chat .chlink').length===1"));
    await t.key("enter");
    ok("the answer comes", await until(`${answers}===1`, 30000));
    const seen = await text("#chat");
    ok("with a reason", seen.includes("127.0.0.1 was not read: it is not on the open internet."), seen);
    ok("the model knows it too", asked[0].includes("Not read: 127.0.0.1"), asked[0]);
    ok("the link that was left out is not opened", !asked[0].includes("Not read: example.invalid"), asked[0]);
    ok("no page of this computer was read", visits === 0 && !asked[0].includes("SECRET"));
    ok("nothing is offered for the next message", await ev("!document.querySelector('#chat .chlink')"));
  });
});
