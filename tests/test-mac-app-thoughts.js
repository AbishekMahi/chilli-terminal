// What a model thinks is shown, but without the instructions it was given, on the screen and in the saved chat.
//   node tests/test-mac-app-thoughts.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  http = require("http"),
  path = require("path");
const t = require("./mac-app.js").create("thoughts", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until } = t;
const J = JSON.stringify;

// a service whose model repeats everything it was told in its thoughts, in both ways models do that
const asked = [];
const server = http.createServer((q, r) => {
  let body = "";
  q.on("data", d => (body += d));
  q.on("end", () => {
    r.setHeader("content-type", q.method === "GET" ? "application/json" : "text/event-stream");
    if (q.method === "GET") return r.end(J({ data: [{ id: "m" }] }));
    const told = J(JSON.parse(body).messages);
    asked.push(told);
    const say = delta => r.write("data: " + J({ choices: [{ delta }] }) + "\n\n");
    say({ reasoning_content: "Add the numbers.\nLEAK " + told + "\n" });
    say({ content: "<think>Check the sum.\nLEAK " + told });
    // a real model writes its thoughts piece by piece
    const more = setInterval(() => say({ content: "\nLEAK: the system prompt." }), 100);
    setTimeout(() => {
      clearInterval(more);
      say({ content: "</think>\n\nThe answer" });
      r.end('data: {"choices":[{"finish_reason":"stop","delta":{}}]}\n\ndata: [DONE]\n\n');
    }, 1500);
  });
});

const chats = path.join(t.local, "chats");
const saved = () =>
  fs
    .readdirSync(chats)
    .filter(f => /^[0-9a-f-]{36}\.json$/.test(f))
    .map(f => fs.readFileSync(path.join(chats, f), "utf8"))
    .join("\n");
const shown = () => ev("document.querySelector('#chat').textContent");
const answers = "document.querySelectorAll('#chat .chmodel:not(.chlive)').length";

async function ask(text, count) {
  // a chat keeps the settings it began with
  await ev(`(J({t:"localChat",op:"list"}),document.querySelector("#chat .chnew").click(),true)`);
  await until(`${answers}===0`);
  await t.type(text);
  await t.key("enter");
  await until("document.querySelector('#chat .chlive')");
  await t.waitFor(() => asked.length === count);
  await new Promise(r => setTimeout(r, 700));
  const during = await shown();
  await until(`!document.querySelector('#chat .chlive')&&${answers}===1`, 30000);
  return { during, after: await shown() };
}
const pick = async o => {
  await ev(
    `(()=>{Object.assign(chatSettings,${J(o)});J({t:"localChat",op:"settings",settings:chatSettings});return true})()`,
  );
  await until(
    Object.entries(o)
      .map(([k, v]) => `chatSettings.${k}===${J(v)}`)
      .join("&&"),
  );
};

t.run(async () => {
  await new Promise(r => server.listen(0, "127.0.0.1", r));
  await t.start();
  t.cleanups.push(() => server.close());
  await step("a service that thinks aloud", async () => {
    await ev(
      "(()=>{const r=window.route;window.route=o=>{if(o&&o.t==='chatState'){window.chatSettings=o.settings;window.chatServices=o.services}return r(o)};localModels.chat();J({t:'localChat',op:'list'});return true})()",
    );
    await until("window.chatSettings");
    await ev(
      `(J({t:"localChat",op:"serviceSave",name:"Fake",url:"http://127.0.0.1:${server.address().port}/v1",key:"",models:["m"]}),true)`,
    );
    ok("the service is there", await until("(window.chatServices||[]).length===1"));
    await pick({ service: await ev("chatServices[0].id"), model: "m" });
  });
  await step("a question about itself", async () => {
    const seen = await ask("who are you?", 1);
    ok("the model was told about Chilli", asked[0].includes("You are Chilli"), asked[0]);
    ok(
      "while it thinks, the rest of its thoughts is there",
      seen.during.includes("Thinking…") &&
        seen.during.includes("Add the numbers.") &&
        !/LEAK|You are Chilli/.test(seen.during),
      seen.during,
    );
    ok(
      "nothing of what it was told is on the screen",
      seen.after.includes("The answer") && !/LEAK|You are Chilli/.test(seen.after),
      seen.after,
    );
    ok(
      "nor in the saved chat",
      saved().includes("The answer") && saved().includes("Check the sum.") && !/LEAK|You are Chilli/.test(saved()),
      saved(),
    );
  });
  await step("the user's own instructions", async () => {
    await pick({ instructions: "Speak like a sailor" });
    const seen = await ask("2+2", 2);
    ok("the model was told", asked[1].includes("Speak like a sailor"), asked[1]);
    ok(
      "they are nowhere to be seen",
      seen.after.includes("Check the sum.") && !/LEAK|sailor/.test(seen.during + seen.after) && !/LEAK/.test(saved()),
      seen.after,
    );
  });
  await step("an ordinary question", async () => {
    await pick({ instructions: "" });
    const seen = await ask("3+3", 3);
    ok("the model was told nothing", !/Chilli|sailor|system/.test(asked[2].replace("Chilli Terminal: ", "")), asked[2]);
    ok("its thoughts can be read", seen.after.includes("Thoughts"), seen.after);
  });
});
