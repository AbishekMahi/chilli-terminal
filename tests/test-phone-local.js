// Chats with the models of the computer on the phone page (web/remote-phone): the rules, then the real page in a browser
// without a window, with a stand-in computer behind its line.
//   node tests/test-phone-local.js [--shots <folder>]
// The browser: tests/headless.js
"use strict";
const fs = require("fs"),
  path = require("path"),
  http = require("http"),
  headless = require("./headless.js");
const PAGE = path.join(__dirname, "..", "web", "remote-phone"),
  C = require(path.join(PAGE, "core.js"));
const at = process.argv.indexOf("--shots"),
  shots = at > 0 ? path.resolve(process.argv[at + 1]) : "";
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n + (x === undefined ? "" : "  " + JSON.stringify(x).slice(0, 500)));
};
const sleep = ms => new Promise(r => setTimeout(r, ms));

function rules() {
  const I = (a, b) => Array.from({ length: b - a }, (_, i) => ({ at: a + i, role: "user", text: "t" + (a + i) }));
  const ats = l => l.map(i => i.at).join();
  ok("newest block joins what is held", ats(C.joinLocal(I(0, 5), I(3, 8))) === "0,1,2,3,4,5,6,7");
  ok("a gap lets the older ones go", ats(C.joinLocal(I(0, 3), I(5, 8))) === "5,6,7");
  ok("a chat that became shorter", ats(C.joinLocal(I(0, 9), I(0, 2))) === "0,1" && !C.joinLocal(I(0, 9), []).length);
  ok("older ones go in front, none twice", ats(C.olderLocal(I(4, 6), I(1, 5))) === "1,2,3,4,5");
  ok(
    "a question that arrived is found only where it can stand",
    C.holdsQuestion([{ at: 2, role: "user", text: "a\n b" }], "a b", 2) &&
      !C.holdsQuestion([{ at: 2, role: "user", text: "a b" }], "a b", 3) &&
      !C.holdsQuestion([{ at: 2, role: "assistant", text: "a b" }], "a b", 0),
  );
  ok("bytes, not letters", C.bytes("é😀") === 8 && C.bytes("ab") === 4);
  ok(
    "the words of the computer's page",
    C.localWait(-2) === "Searching the web…" && /40%/.test(C.localWait(40)) && C.localWait(100) === "Thinking…",
  );
  for (const why of "off not_allowed gone busy loading model engine long full disk files message svcgone svcanswer inuse late unsure lost nottext large olddoc locked scan notext broken slow short nosummary".split(
    " ",
  ))
    ok("says what to do: " + why, C.localSays(why).length > 25 && C.localSays(why) !== C.localSays("?"), why);
  ok(
    "an unknown or odd code gets a general sentence",
    C.localSays("constructor") === C.localSays("x") && !C.localEnd("toString"),
  );
  ok(
    "a link is announced before it is opened",
    /Jina AI/.test(C.localLinks("see https://a.org/x")) && !C.localLinks("http://a.org") && !C.localLinks("no link"),
  );
  ok(
    "files the computer can read",
    ["a.MD", "b.pdf", "c.docx", "d.xlsx", "e.PPTX", "f.csv"].every(n => C.CHAT_FILE.test(n)) &&
      !["a.png", "b.zip", "c.doc", "pdf"].some(n => C.CHAT_FILE.test(n)),
  );
  ok("making it shorter has its own words", C.localWait(-7) === "Making the chat shorter…");
  ok(
    "how full the context is",
    C.localRoom(8200, 131072).text === "Context: 8.2k of 131k (6%)" &&
      C.localRoom(8200, 0).text === "Context: 8.2k tokens" &&
      C.localRoom(9000, 8192).full === 100 &&
      !C.localRoom(0, 8192),
  );
  ok(
    "values without a name of their own are shown too",
    C.choiceName(C.LONGEST, 0) === "No limit" &&
      C.choiceName(C.LONGEST, 3000) === "3000 tokens" &&
      C.choiceName(C.MOODS, null) === "Model's own" &&
      C.choiceName(C.MOODS, 0.95) === "0.95",
  );
}

/* ---- the stand-in computer, inside the page ---- */
function computer() {
  const id = n => "00000000-0000-4000-8000-" + String(n).padStart(12, "0");
  const now = Date.now(),
    talkOf = (n, count) =>
      Array.from({ length: count }, (_, i) => ({
        at: i,
        role: i % 2 ? "assistant" : "user",
        text: i % 2 ? "Answer " + i : "Question " + i,
        cut: false,
        end: i % 2 ? "stop" : undefined,
        model: i % 2 ? "Gemma 4" : undefined,
      }));
  const PC = (window.PC = {
    can: true,
    on: true,
    web: true,
    log: [],
    drop: "", // an op that is carried out but whose answer is lost, with the line
    refuse: {},
    busy: null,
    live: null,
    chats: [
      { id: id(1), title: "Trip to the sea", changed: now - 60000, items: talkOf(1, 70), ver: 1 },
      { id: id(2), title: "Regex for dates", changed: now - 86400000, items: talkOf(2, 2), ver: 1 },
      { id: id(3), title: "<img src=x onerror=alert(1)>", changed: now - 40 * 86400000, items: [], ver: 1 },
    ],
    models: [
      { id: "a", label: "Gemma 4", now: true },
      { id: "b", label: "Qwen 3", now: false },
    ],
    services: [{ id: "s1", name: "OpenRouter", models: ["big-model"] }],
    lines: 0,
    id,
  });
  const find = i => PC.chats.find(c => c.id === i);
  function answer(m) {
    const no = why => ({ ok: false, why });
    if (!PC.on) return no("off");
    if (PC.refuse[m.op]) return no(PC.refuse[m.op]);
    const write = ["send", "edit", "again", "compact", "stop", "rename", "delete", "set", "model"].includes(m.op);
    if (write && !PC.can) return no("not_allowed");
    const c = find(m.id);
    if (m.op === "list")
      return {
        ok: true,
        chats: PC.chats
          .filter(x => !m.q || x.title.toLowerCase().includes(m.q.toLowerCase()))
          .map(({ id, title, changed }) => ({ id, title, changed })),
        busy: PC.busy,
        models: PC.models,
        services: PC.services,
        web: PC.web,
      };
    if (m.op === "send" && !m.id) {
      const n = {
        id: id(50 + PC.chats.length),
        title: m.text.slice(0, 40),
        changed: Date.now(),
        items: [],
        ver: 1,
        web: m.web,
      };
      PC.chats.unshift(n);
      n.items.push({ at: 0, role: "user", text: m.text, cut: false });
      PC.busy = n.id;
      PC.live = { text: "", thought: "", read: -1 };
      return { ok: true, id: n.id };
    }
    if (m.op === "set" || m.op === "model") {
      if (c && m.op === "set") for (const k of ["web", "thinking", "longest", "temperature"]) if (k in m) c[k] = m[k];
      if (m.op === "model") {
        if (m.service) (c || {}).model = { service: m.service, name: m.name };
        else {
          if (c) c.model = null;
          for (const x of PC.models) x.now = x.id === m.name;
        }
      }
      if (c) c.ver++;
      return { ok: true };
    }
    if (!c) return no("gone");
    const live = PC.busy === c.id ? PC.live : null;
    if (m.op === "open") {
      const ver = c.ver + (live ? "l" : "");
      if (m.have === ver) return { ok: true, same: true, error: c.error || null };
      const end = m.before === undefined ? c.items.length : m.before,
        items = c.items.slice(Math.max(0, end - 30), end);
      return {
        ok: true,
        ver,
        title: c.title,
        web: !!c.web,
        thinking: c.thinking || "auto",
        model: c.model || null,
        total: c.items.length,
        from: c.from || 0,
        first: items.length ? items[0].at : 0,
        items: items.map(({ whole, ...i }) => i),
        live,
        used: c.used || 0,
        context: c.context || 0,
        compact: !!c.long,
        summary: c.summary || null,
        longest: c.longest || 0,
        temperature: c.temperature === undefined ? null : c.temperature,
        instructions: false,
        error: c.error || null,
      };
    }
    if (m.op === "full") return { ok: true, text: c.items[m.at].whole };
    if (m.op === "live")
      return {
        ok: true,
        context: PC.liveContext || 0,
        live: live && {
          text: live.text.slice(m.text),
          thought: live.thought.slice(m.thought),
          read: live.read,
          compact: !!live.compact,
        },
      };
    if (m.op === "stop") return (PC.end("cut"), { ok: true });
    if (m.op === "rename") return ((c.title = m.text), c.ver++, { ok: true });
    if (m.op === "delete") return ((PC.chats = PC.chats.filter(x => x !== c)), { ok: true });
    if (PC.busy) return no("busy");
    if (m.op === "compact") {
      PC.busy = c.id;
      PC.live = { text: "", thought: "", read: -7, compact: true };
      return { ok: true, id: c.id };
    }
    if (m.op === "send")
      c.items.push({
        at: c.items.length,
        role: "user",
        text: m.text,
        files: (m.files || []).map(() => "notes.txt"),
        cut: false,
      });
    if (m.op === "edit") {
      const copy = {
        ...c,
        id: id(80 + PC.chats.length),
        items: c.items.slice(0, m.at).concat({ at: m.at, role: "user", text: m.text, cut: false }),
      };
      PC.chats.unshift(copy);
      PC.busy = copy.id;
      PC.live = { text: "", thought: "", read: 40 };
      return { ok: true, id: copy.id };
    }
    if (m.op === "again" && c.items.length % 2 === 0) c.items.pop();
    c.ver++;
    c.error = null;
    PC.busy = c.id;
    PC.live = { text: "", thought: "", read: 40 };
    return { ok: true, id: c.id };
  }
  PC.end = (end = "stop", more = {}) => {
    const c = find(PC.busy);
    if (c) {
      c.items.push({
        at: c.items.length,
        role: "assistant",
        text: PC.live.text,
        thought: PC.live.thought || undefined,
        end,
        model: "Gemma 4",
        cut: false,
        ...more,
      });
      c.ver++;
    }
    PC.busy = PC.live = null;
  };
  let line = null,
    got = 0;
  PC.cut = () => line && line.close();
  window.__dial = (pin, first, onMsg, onClose) => {
    PC.lines++;
    let open = true;
    const l = (line = {
      close() {
        if (!open) return;
        open = false;
        setTimeout(() => onClose(""));
      },
      send(m) {
        if (!open) return;
        const size = new TextEncoder().encode(JSON.stringify(m)).length;
        if (size > (m.t === "part" ? 200000 : 8176)) return l.close();
        PC.log.push(m);
        const say = o => setTimeout(() => open && onMsg(JSON.parse(JSON.stringify(o))), 5);
        if (m.t === "list")
          say({
            t: "list",
            can: PC.can,
            list: [
              { id: 1, title: "website", state: "working", cwd: "~/site" },
              { id: 2, title: "api", state: "", cwd: "~/api" },
            ],
          });
        else if (m.t === "file") ((got = m.size), say({ t: "file", ok: true }));
        else if (m.t === "part") say({ t: "file", ok: true, key: "k1" });
        else if (m.t === "screen")
          say({
            t: "screen",
            can: PC.can,
            s: 1,
            screen: { id: m.id, title: "website", lines: ["hi"], state: "working", q: { kind: "none", why: "x" } },
          });
        else if (m.t === "chat") say({ t: "chat", id: m.id, chat: null });
        else if (m.t === "local") {
          if (PC.drop === "before:" + m.op) return ((PC.drop = ""), l.close());
          const a = answer(m);
          if (PC.drop === m.op) return ((PC.drop = ""), l.close());
          say({ t: "local", op: m.op, n: m.n, can: PC.can, on: PC.on, ...a });
        }
      },
    });
    setTimeout(() => open && onMsg({ t: "hello", can: PC.can }), 20);
    return l;
  };
  window.__errs = [];
  addEventListener("error", e => __errs.push(e.message));
  addEventListener("unhandledrejection", e => __errs.push(String(e.reason)));
  window.PW = !!got;
}

const MEASURE = `(() => { const W = document.documentElement.clientWidth, over = [], small = [];
  for (const e of document.querySelectorAll("body *")) { if (e.closest("[hidden]") || !e.getClientRects().length) continue; const r = e.getBoundingClientRect();
    if (!e.closest("pre,#chips,#files,.sr") && (r.right > W + 0.5 || r.left < -0.5)) over.push((e.id || e.className || e.tagName) + " " + Math.round(r.left) + ".." + Math.round(r.right));
    if ((e.tagName === "BUTTON" || e.tagName === "INPUT" || e.tagName === "SUMMARY") && (r.height < 43.5 || r.width < 43.5)) small.push((e.id || e.textContent.trim()) + " " + Math.round(r.width) + "x" + Math.round(r.height)); }
  return { over, small }; })()`;

async function page(exe) {
  const MIME = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".svg": "image/svg+xml" };
  const dial = "function dial(pin, first, onMsg, onClose) {";
  const server = http.createServer((q, r) => {
    const name = q.url.split("?")[0] === "/" ? "index.html" : path.basename(q.url.split("?")[0]),
      f = path.join(PAGE, name);
    if (!fs.existsSync(f)) return r.writeHead(404).end();
    let b = fs.readFileSync(f);
    if (name === "phone.js") b = String(b).replace(dial, dial + " return window.__dial(pin, first, onMsg, onClose);");
    r.writeHead(200, {
      "content-type": MIME[path.extname(name)] || "text/plain",
      "content-security-policy":
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' blob:; connect-src 'self'; font-src 'self'",
    });
    r.end(b);
  });
  await new Promise(r => server.listen(0, "127.0.0.1", r));
  const url = "http://127.0.0.1:" + server.address().port + "/",
    browser = await headless.open(exe),
    { send, ev } = browser;
  try {
    await send("Page.addScriptToEvaluateOnNewDocument", { source: "(" + computer + ")()" });
    const size = (width, height = 800) =>
      send("Emulation.setDeviceMetricsOverride", {
        width,
        height,
        deviceScaleFactor: width < 500 ? 2 : 1,
        mobile: width < 500,
      });
    await size(400);
    await send("Page.navigate", { url });
    await sleep(500);
    // this phone is already paired
    await ev(
      `new Promise(res=>{const o=indexedDB.open("chilli-phone",1);o.onupgradeneeded=()=>o.result.createObjectStore("me");o.onsuccess=()=>{const t=o.result.transaction("me","readwrite");t.objectStore("me").put({id:"d1",key:{},pc:"pin"},"me");t.oncomplete=()=>{o.result.close();res(1)}}})`,
    );
    await send("Page.reload");
    await tour({ ev, send, size, url });
    ok("no script errors on the page", !(await ev("__errs.length")), await ev("__errs"));
  } finally {
    await browser.close();
    server.closeAllConnections && server.closeAllConnections();
    server.close();
  }
}

async function tour({ ev, send, size }) {
  const until = async (x, ms = 9000) => {
    for (const end = Date.now() + ms; Date.now() < end; await sleep(40))
      if (await ev("!!(" + x + ")").catch(() => false)) return true;
    return false;
  };
  const J = JSON.stringify,
    text = s => ev(`document.querySelector(${J(s)}).innerText`),
    seen = s => ev(`(e=>!!e&&!e.closest("[hidden]")&&e.getClientRects().length>0)(document.querySelector(${J(s)}))`),
    click = s => ev(`(document.querySelector(${J(s)}).click(),true)`),
    press = (box, t) =>
      ev(
        `(b=>{if(!b)throw new Error("no button "+${J(t)});b.click();return true})([...document.querySelectorAll(${J(box + " button")})].filter(b=>b.getClientRects().length&&b.textContent.startsWith(${J(t)})).pop())`,
      ),
    type = (t, s = "#text") => ev(`(e=>{e.value=${J(t)};e.oninput();return true})(document.querySelector(${J(s)}))`),
    ops = op => ev(`PC.log.filter(m=>m.t==="local"&&m.op===${J(op)}).length`),
    talk = x => until(`document.getElementById("talk").innerText.includes(${J(x)})`);
  const rested = () =>
    until(
      `!PC.busy&&!document.querySelector("#talk .busy")&&/Answer again/.test(document.getElementById("talk").innerText)`,
    );
  const picture = async name => {
    for (const w of [400, 1024]) {
      await size(w);
      await sleep(150);
      const m = await ev(MEASURE);
      ok(`${name} at ${w} px: nothing cut off, targets of 44 px`, !m.over.length && !m.small.length, m);
      if (shots) {
        fs.mkdirSync(shots, { recursive: true });
        fs.writeFileSync(
          path.join(shots, `${name}-${w}.png`),
          Buffer.from((await send("Page.captureScreenshot", { format: "png" })).data, "base64"),
        );
      }
    }
    await size(400);
  };

  ok("sessions first", await until(`document.querySelectorAll("#sessions li button").length===2`));
  await click(`#places [data-p="chats"]`);
  ok(
    "the chats are a list of their own",
    (await until(`document.querySelectorAll("#chList .go").length===3`)) && !(await seen("#list")),
  );
  ok("with their own address", (await ev("location.hash")) === "#chats");
  ok(
    "titles are only text",
    (await ev(`document.querySelectorAll("#chList img").length`)) === 0 &&
      (await text("#chList")).includes("<img src=x"),
  );
  await picture("list");
  await type("regex", "#chSearch");
  ok("search", await until(`document.querySelectorAll("#chList .go").length===1`));
  await type("", "#chSearch");
  await until(`document.querySelectorAll("#chList .go").length===3`);

  // reading
  await ev(`(Object.assign(PC.chats[0].items[68],{text:"Long begin",cut:true,whole:"Long begin and the end",files:["notes.txt"]}),
    Object.assign(PC.chats[0].items[69],{text:"# Beach\\n\\n- **Sun**\\n- \`sea\`\\n\\n<b>no html</b>",thought:"I think of sand",sources:[{title:"Tides",url:"https://example.com/tides"},{title:"Bad",url:"javascript:alert(1)"}]}),true)`);
  await click("#chList .go");
  ok(
    "a chat opens at its end, with its address",
    (await talk("Beach")) &&
      /^#c-0{8}-/.test(await ev("location.hash")) &&
      (await ev("innerHeight+scrollY>=document.documentElement.scrollHeight-90")),
  );
  ok(
    "markdown, never as HTML",
    (await ev(`document.querySelectorAll("#talk strong").length===1&&!document.querySelector("#talk b")`)) &&
      (await text("#talk")).includes("<b>no html</b>"),
  );
  ok("thoughts are closed", (await ev(`document.querySelector("#talk details").open`)) === false);
  ok(
    "only web links in the sources",
    (await ev(`[...document.querySelectorAll(".sources a")].map(a=>a.href).join()`)) === "https://example.com/tides",
  );
  ok("files are named", (await text("#talk")).includes("File: notes.txt"));
  ok(
    "the box names the model, not Claude",
    (await ev(`document.getElementById("text").placeholder`)) === "Message" &&
      (await ev(`document.getElementById("text").getAttribute("aria-label")`)) === "Message to Gemma 4" &&
      !/claude/i.test(await ev("document.body.innerText")),
  );
  await press("#talk", "Show all");
  ok("the whole text", await talk("Long begin and the end"));
  await ev("scrollTo(0,0)");
  ok("older ones when you scroll up", await until(`document.querySelector("#talk").innerText.includes("Question 10")`));
  await ev("scrollTo(0,0)");
  ok(
    "up to the first",
    (await until(`document.querySelector("#talk").innerText.includes("Question 0")`)) &&
      !(await ev(`!!document.querySelector("#talk .earlier")`)),
  );

  // asking
  await ev(`(PC.chats[0].used=21,PC.chats[0].ver++,true)`);
  await until(`document.getElementById("roomText").textContent==="Context: 21 tokens"`);
  await type("What now? 😀");
  await click("#send");
  ok(
    "the question goes out once and the box is empty",
    (await until(`document.querySelector("#talk .busy")`)) &&
      (await ops("send")) === 1 &&
      (await ev(`document.getElementById("text").value`)) === "",
  );
  ok("says that it reads", await talk("Reading the chat… 40%"));
  ok("Stop is there, Send is not", (await seen("#stop")) && !(await seen("#send")));
  await ev(`(Object.assign(PC.live,{thought:"hm",read:100}),true)`);
  ok("says that it thinks", await talk("Thinking…"));
  await ev(`(PC.live.text="Here is **the start** of an answer:\\n\\n\`\`\`js\\nlet sea = 1;\\n\`\`\`\\n",true)`);
  ok("the answer grows", await talk("the start"));
  await ev(`(PC.liveContext=32768,true)`);
  ok(
    "the size of a model that started for this question is shown while it answers",
    await until(`document.getElementById("roomText").textContent.includes(" of 32.8k (")`),
  );
  await ev(`(PC.liveContext=PC.chats[0].used=0,true)`);
  await picture("live");
  const l0 = await ops("live");
  await sleep(1300);
  const l1 = (await ops("live")) - l0;
  ok("asks about twice a second", l1 >= 2 && l1 <= 4, l1);
  await ev(`(PC.live.text+=" The end.",PC.end(),true)`);
  ok(
    "done",
    (await until(
      `!document.querySelector("#talk .busy")&&document.querySelector("#talk").innerText.includes("Answer again")`,
    )) && (await talk("The end.")),
  );
  await sleep(300);
  const l2 = await ops("live");
  await sleep(1000);
  ok("and then asks no more", (await ops("live")) === l2);
  await press("#talk", "Answer again");
  ok("answer again", (await until("PC.busy")) && (await ops("again")) === 1);
  await until(`document.getElementById("stop").getClientRects().length`);
  await click("#stop");
  ok("stop", (await until("!PC.busy")) && (await talk("Not finished.")));

  // the answer failed after the question was taken
  const failed = `document.querySelector("#talk .failed")`;
  await type("Will this work?");
  await click("#send");
  await until("PC.busy");
  await ev(`(PC.busy=PC.live=null,PC.chats[0].error="engine",PC.chats[0].ver++,true)`);
  ok(
    "a failed answer says why, beside Answer again",
    (await until(`${failed}&&/could not be started/.test(${failed}.innerText)`)) &&
      (await until(`[...document.querySelectorAll("#talk button")].pop().textContent==="Answer again"`)),
  );
  await press("#talk", "Answer again");
  ok("a new answer clears it", (await until("PC.busy")) && (await until(`!${failed}`)));
  await ev("(PC.live.text='It did',PC.end(),true)");
  await talk("It did");
  await rested();
  await ev(`(PC.chats[0].error="webfree",true)`);
  ok("also heard when nothing else changed", await until(`${failed}&&/free search/.test(${failed}.innerText)`, 6000));
  await ev(`(PC.chats[0].error=null,true)`);
  ok("and gone again", await until(`!${failed}`, 6000));

  // hidden page
  await ev(`(PC.busy=PC.chats[0].id,PC.live={text:"x",thought:"",read:100},PC.chats[0].ver++,true)`);
  ok(
    "an answer begun on the computer is seen",
    await until(`document.getElementById("stop").getClientRects().length`, 6000),
  );
  await ev(
    `(Object.defineProperty(document,"hidden",{value:true,configurable:true}),document.dispatchEvent(new Event("visibilitychange")),true)`,
  );
  await sleep(500);
  const h = await ops("live");
  await sleep(1200);
  ok("nothing is asked while nobody looks", (await ops("live")) === h);
  await ev(`(delete document.hidden,document.dispatchEvent(new Event("visibilitychange")),true)`);
  ok("and goes on after that", await until(`PC.log.filter(m=>m.op==="live").length>${h}`));
  await ev("(PC.end(),true)");
  await rested();

  // a broken line
  const s0 = await ops("send");
  await ev(`(PC.drop="send",true)`);
  await type("lost on the way back");
  await click("#send");
  ok(
    "arrived although the line broke: found, not sent again",
    (await until(`document.getElementById("text").value===""&&PC.busy`)) &&
      (await talk("lost on the way back")) &&
      (await ops("send")) === s0 + 1,
  );
  await ev("(PC.end(),true)");
  await rested();
  await ev(`(PC.drop="before:send",true)`);
  await type("never arrived");
  await click("#send");
  ok(
    "did not arrive: says so and keeps the words",
    (await until(`/did not arrive/.test(document.getElementById("talkNote").innerText)`)) &&
      (await ev(`document.getElementById("text").value`)) === "never arrived" &&
      (await ops("send")) === s0 + 2,
  );
  ok("and can be sent again by hand", !(await ev(`document.getElementById("send").disabled`)));

  // too long, files
  await type("😀".repeat(2100));
  await click("#send");
  ok(
    "too long in bytes: refused here",
    /Too long to send from a phone/.test(await text("#talkNote")) && (await ops("send")) === s0 + 2,
  );
  await ev(
    `(()=>{const d=new DataTransfer();d.items.add(new File(["hello"],"notes.txt"));d.items.add(new File(["x"],"a.zip"));const i=document.getElementById("pick");i.files=d.files;i.onchange();return true})()`,
  );
  ok(
    "not every kind of file",
    await until(`/cannot read this kind of file/.test(document.getElementById("files").innerText)`),
  );
  await ev(
    `([...document.querySelectorAll("#files li")].find(x=>/zip/.test(x.innerText)).querySelector("button").click(),true)`,
  );
  await type("read this");
  await until(`!/%/.test(document.getElementById("files").innerText)`);
  await click("#send");
  ok(
    "the file goes along by its key",
    (await until("PC.busy")) && (await ev(`PC.log.filter(m=>m.op==="send").pop().files.join()`)) === "k1",
  );
  await ev("(PC.live.text='The file was read.',PC.end(),true)");
  // until then the page may still show the answer before it
  await until(`/The file was read\\./.test(document.getElementById("talk").innerText)`);
  await rested();

  // change a question
  await type("my draft");
  await press("#talk", "Change");
  ok(
    "the question stands in the box",
    (await ev(`document.getElementById("text").value`)) === "read this" && (await seen("#talkDrop")),
  );
  await click("#talkDrop");
  ok("Cancel brings the draft back", (await ev(`document.getElementById("text").value`)) === "my draft");
  await press("#talk", "Change");
  await type("read that");
  const before = await ev("location.hash");
  await click("#send");
  ok(
    "goes on in the copy",
    (await until(`location.hash!==${J(before)}`)) &&
      (await talk("read that")) &&
      !(await text("#talk")).includes("read this"),
  );
  ok("the draft from before is in the box again", (await ev(`document.getElementById("text").value`)) === "my draft");
  await ev("(PC.live.text='fine',PC.end(),true)");
  await rested();

  // model, web, thinking
  await click("#talkWeb");
  ok(
    "web search on",
    (await until(`document.getElementById("talkWeb").getAttribute("aria-pressed")==="true"`)) &&
      (await ev("PC.chats[0].web")) === true,
  );
  await click("#talkModel");
  ok(
    "the models and services",
    await until(
      `/Qwen 3/.test(document.getElementById("sheetB").innerText)&&/goes to this service/.test(document.getElementById("sheetB").innerText)`,
    ),
  );
  await picture("models");
  await ev(`(PC.refuse.model="inuse",true)`);
  await press("#sheetB", "Qwen 3");
  ok("a model in use says why", await until(`/use another model/.test(document.getElementById("status").textContent)`));
  await ev(`(PC.refuse={},true)`);
  await click("#talkModel");
  await press("#sheetB", "big-model");
  ok(
    "a service answers now",
    await until(`document.getElementById("text").getAttribute("aria-label")==="Message to big-model"`),
  );
  await click("#more");
  await press("#sheetB", "Thinking");
  await press("#sheetB", "Short");
  ok("thinking", await until(`PC.chats[0].thinking==="short"`));

  await click("#more");
  await press("#sheetB", "Answer length");
  await picture("answer-length");
  await press("#sheetB", "Medium");
  ok("answer length", await until("PC.chats[0].longest===2048"));
  await click("#more");
  await press("#sheetB", "Creativity");
  await press("#sheetB", "Exact");
  ok("creativity", await until("PC.chats[0].temperature===0.2"));
  await click("#more");
  await press("#sheetB", "Creativity");
  await press("#sheetB", "Model's own");
  ok("and back to the model's own", await until("PC.chats[0].temperature===null"));

  // how full it is, and compact
  ok("nothing to say, nothing to compact: no row", !(await seen("#talkRoom")));
  await ev("(Object.assign(PC.chats[0],{used:7000,context:8192,long:true}),PC.chats[0].ver++,true)");
  ok(
    "how full the context is, with a warning",
    (await until(`document.getElementById("roomText").textContent==="Context: 7.0k of 8.2k (85%)"`)) &&
      (await ev(`document.getElementById("talkRoom").classList.contains("full")`)),
  );
  await picture("context");
  await type("typed before");
  const lastWords = await ev(`PC.chats[0].items.slice(-1)[0].text`);
  await click("#compact");
  ok(
    "compact: says what it does, and the last answer stays",
    (await talk("Making the chat shorter…")) &&
      (await text("#talk")).includes(lastWords) &&
      !(await seen("#compact")) &&
      (await seen("#stop")),
  );
  await ev(
    `(PC.busy=PC.live=null,Object.assign(PC.chats[0],{from:PC.chats[0].items.length-2,summary:"We spoke of <b>tides</b>.",long:false,used:300}),PC.chats[0].ver++,true)`,
  );
  ok("the summary stands where the model begins to read", await talk("The model reads a summary instead"));
  ok(
    "closed, and only text",
    await ev(
      `(d=>!!d&&!d.open&&d.textContent.includes("<b>tides</b>")&&!d.querySelector("b"))([...document.querySelectorAll("#talk details")].find(d=>/reads a summary/.test(d.textContent)))`,
    ),
  );
  ok(
    "what was typed stays, and Compact is gone",
    (await ev(`document.getElementById("text").value`)) === "typed before" && !(await seen("#compact")),
  );
  await type("");

  // name, delete
  await click("#more");
  await press("#sheetB", "Rename");
  await ev(`(document.querySelector("#sheetB input").value="New name",true)`);
  await press("#sheetB", "Save");
  ok("rename", await until(`document.getElementById("title").textContent==="New name"`));
  await click("#more");
  await press("#sheetB", "Delete");
  ok("delete asks first", (await ops("delete")) === 0 && /Delete this chat/.test(await text("#sheetT")));
  await press("#sheetB", "Delete");
  ok(
    "then deletes and goes back",
    (await until(`!document.getElementById("chats").hidden`)) && (await ops("delete")) === 1,
  );

  // drafts, new chat
  await until(`document.querySelectorAll("#chList .go").length===3`);
  await press("#chList", "Trip");
  await until(`document.getElementById("text").getClientRects().length`);
  await type("half a thought");
  await click("#back");
  ok("back is the list of chats", await until(`!document.getElementById("chats").hidden`));
  await press("#chList", "Regex");
  await talk("Answer 1");
  ok("another chat has its own box", (await ev(`document.getElementById("text").value`)) === "");
  await click("#back");
  await until(`!document.getElementById("chats").hidden`);
  await press("#chList", "Trip");
  ok("a draft stays with its chat", (await ev(`document.getElementById("text").value`)) === "half a thought");
  await click("#back");
  await until(`!document.getElementById("chats").hidden`);
  await click("#chNew");
  ok(
    "a new chat",
    (await until(`document.getElementById("title").textContent==="New chat"`)) &&
      (await ev("location.hash")) === "#c-new",
  );
  await click("#talkWeb");
  await ev(`(PC.drop="send",true)`);
  await type("Hello there");
  await click("#send");
  ok(
    "a new chat is found after a broken line",
    (await until(`/^#c-0{8}-/.test(location.hash)&&PC.busy`)) &&
      (await ev(`PC.chats.filter(c=>c.title==="Hello there").length===1&&PC.chats[0].web`)) === true,
  );
  await ev("(PC.live.text='Hi',PC.end(),true)");
  await talk("Hi");
  await send("Page.reload");
  ok(
    "after a reload the list of chats is back",
    await until(`!document.getElementById("chats").hidden||!document.getElementById("talk").hidden`),
  );

  // look only
  await ev(`(PC.can=false,PC.log=[],true)`);
  if (await seen("#talk")) await click("#back");
  await until(`!document.getElementById("chats").hidden`);
  ok(
    "look only: no New chat",
    await until(
      `!document.getElementById("chNew").getClientRects().length&&/may only read/.test(document.getElementById("chNote").innerText)`,
    ),
  );
  await press("#chList", "Trip");
  ok(
    "look only: reads and hears why it cannot write",
    (await talk("Answer 69")) &&
      (await until(
        `/may only read/.test(document.getElementById("ro").innerText)&&document.getElementById("ro").getClientRects().length`,
      )) &&
      !(await seen("#reply")) &&
      !(await ev(`/Change|Answer again/.test(document.getElementById("talk").innerText)`)),
  );
  await picture("look-only");

  // the switch
  await ev("(PC.on=false,true)");
  ok(
    "switched off while a chat is open: it goes from the screen",
    (await until(`/switched off for phones/.test(document.getElementById("talk").innerText)`, 12000)) &&
      !(await text("#talk")).includes("Answer 69"),
  );
  await click("#back");
  ok(
    "the list says how to turn it on",
    (await until(`/Chats with models on this computer/.test(document.getElementById("chList").innerText)`)) &&
      !(await seen("#chSearch")),
  );
  await picture("off");
  await click(`#places [data-p="sessions"]`);
  ok("sessions are as before", (await seen("#sessions li button")) && (await ev("location.hash")) === "");
  await click("#sessions li button");
  ok(
    "a session has Claude's box again",
    (await until(`document.getElementById("title").textContent==="website"`)) &&
      (await ev(`document.getElementById("text").placeholder`)) === "Message Claude" &&
      !(await seen("#talkBar")),
  );
}

(async () => {
  rules();
  const exe = headless.program();
  if (exe) await page(exe);
  else console.log("NOTE no browser found: only the rules were tested");
  console.log("phone local: " + pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.log("FAIL runner " + (e.stack || e));
  process.exit(1);
});
