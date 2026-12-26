// Every command of "chilli-cli preview" against real pages, in a hidden test window. Run by scripts/test-preview-full.ps1.
//   --phase all      the commands; leaves two tabs open          --phase again    after a restart of the window: the tabs are back
"use strict";
const http = require("http"),
  fs = require("fs"),
  path = require("path");
const { execFile } = require("child_process");
const { connect } = require("./cdp.js");
const { port } = require("./test-profile.js")("preview"),
  agent = require("./preview-agent.js");
const arg = k => process.argv[process.argv.indexOf("--" + k) + 1];
const cli = arg("cli"),
  work = arg("work"),
  SITE = 9412,
  site = "http://127.0.0.1:" + SITE;
const sleep = ms => new Promise(r => setTimeout(r, ms));
let n = 0,
  fail = 0;
const ok = (name, cond, extra) => {
  n++;
  if (!cond) fail++;
  console.log(
    (cond ? "PASS " : "FAIL ") + name + (cond || extra === undefined ? "" : "  " + JSON.stringify(extra).slice(0, 600)),
  );
  return cond;
};

const FORM = `<!doctype html><meta charset=utf-8><title>Form page</title><h1>Form</h1>
<form onsubmit="event.preventDefault();out.textContent='sent '+[user.value,color.value,news.checked,b.checked].join('|')">
<label>Name <input id=user name=q placeholder=Name></label>
<label>Color <select id=color><option>Red<option>Green</select></label>
<label><input id=news type=checkbox> News</label>
<label><input type=radio name=r id=a> A</label><label><input type=radio name=r id=b> B</label>
<label>Secret <input type=password id=pw></label>
<button>Send</button></form>
<input type=file id=f aria-label=Files multiple onchange="out.textContent='files '+[...this.files].map(x=>x.name)">
<button type=button id=pickfile onclick="f.click()">Choose</button>
<button type=button data-testid=ask onclick="out.textContent='answer '+prompt('Your name?','Bob')">Ask</button>
<button type=button id=win onclick="window.open('/child','x','width=400,height=300')">Open window</button>
<div id=drop aria-label="Drop here" role=region style="width:200px;height:60px;background:#dfd" ondragover="event.preventDefault()" ondrop="event.preventDefault();out.textContent='dropped '+(event.dataTransfer.files.length?event.dataTransfer.files[0].name:event.dataTransfer.getData('text/plain'))">Drop here</div>
<div id=pad style="width:200px;height:60px;background:#ddf" onmousedown="out.textContent='down '+event.button+' '+event.shiftKey">Pad</div>
<p id=out>nothing</p><ul aria-label=Fruit><li>Apple<li>Pear</ul>
<script>addEventListener('keydown',e=>{if(e.key==='K')out.textContent='key '+e.ctrlKey+e.shiftKey})</script>`;
const API = `<!doctype html><meta charset=utf-8><title>Api page</title><p id=out>loading</p><p id=loc></p><a href=/file.txt download>Get file</a>
<script>fetch('/api/data',{headers:{'x-mine':'1'}}).then(r=>r.text()).then(t=>out.textContent='api '+t,()=>out.textContent='api failed');
loc.textContent=matchMedia('(prefers-color-scheme: dark)').matches?'dark':'light'</script>`;
const heads = [];
function serve() {
  return new Promise(res => {
    const s = http.createServer((q, r) => {
      const html = t => (r.setHeader("content-type", "text/html; charset=utf-8"), r.end(t));
      heads.push([q.url, q.headers]);
      if (q.url === "/form") return html(FORM);
      if (q.url === "/api") return html(API);
      if (q.url === "/api/data") return r.end("real");
      if (q.url === "/child")
        return html(
          "<title>Child</title><button onclick=\"opener.out.textContent='child spoke';window.close()\">Finish</button>",
        );
      if (q.url === "/file.txt") {
        r.setHeader("content-disposition", "attachment; filename=hello.txt");
        return r.end("hello file");
      }
      if (q.url === "/auth") {
        if (q.headers.authorization === "Basic " + Buffer.from("anna:pw").toString("base64"))
          return html("<p>inside</p>");
        r.statusCode = 401;
        r.setHeader("www-authenticate", 'Basic realm="t"');
        return r.end("no");
      }
      if (q.url === "/cookie") {
        r.setHeader("set-cookie", "seen=yes; HttpOnly");
        return html("<title>Cookie</title><p>cookie page " + (q.headers.cookie || "none") + "</p>");
      }
      r.statusCode = 404;
      r.end("none");
    });
    s.listen(SITE, "127.0.0.1", () => res(s));
  });
}

let session = 0;
const run = (...a) =>
  new Promise(res =>
    execFile(
      cli,
      ["preview", ...a, "--session", String(session)],
      {
        cwd: work,
        windowsHide: true,
        timeout: 60000,
        maxBuffer: 1 << 24,
        env: { ...process.env, CHILLI_SESSION_KEY: agent.keys[session] || "" },
      },
      (e, out, err) => res({ code: e ? (e.code ?? 99) : 0, out: String(out).trim(), err: String(err).trim() }),
    ),
  );
const good = async (name, a, want) => {
  const r = await run(...a);
  const hit = want === undefined || (want instanceof RegExp ? want.test(r.out) : r.out.includes(want));
  ok(name, r.code === 0 && hit, r);
  return r;
};
const bad = async (name, a, want) => {
  const r = await run(...a);
  ok(name, r.code !== 0 && (!want || (r.err + r.out).includes(want)), r);
  return r;
};
const outIs = (name, want) => good(name, ["wait", want, "--timeout", "4"]);

async function commands(c) {
  await bad("without permission nothing opens", ["open", site + "/form"]);
  await c.evaluate("J({t:'preview',op:'agentAlways',on:true,sid:active.id});true");
  await sleep(800);
  fs.writeFileSync(path.join(work, "one.txt"), "1");
  fs.writeFileSync(path.join(work, ".env"), "KEY=1");
  await good("open", ["open", site + "/form"]);
  await good("text has the elements", ["text"], /\[e\d+\]/);
  await good("text --find", ["text", "--find", "/fru.t/i"], "Fruit");
  await good("text of one element", ["text", "#out"], "nothing");
  await good("text --boxes", ["text", "--boxes"], "[box=");
  await good("locator", ["locator", "testid=ask"], "getByTestId('ask')");
  await good("fill a whole form", ["fill", "textbox=Name=Anna", "#color=Green", "#news=on", "#b=on"]);
  await good("click by words", ["click", "button=Send"]);
  await outIs("the form got everything", "sent Anna|Green|true|true");
  await good("uncheck", ["uncheck", "#news"]);
  await good("verify a box", ["verify", "value", "#news", "off"]);
  await good("verify a field", ["verify", "value", "#user", "Anna"]);
  await good("verify a list", ["verify", "list", "list=Fruit", "Apple", "Pear"]);
  await bad("verify fails with exit code 1", ["verify", "text", "Not there"], "does not hold");
  await good("type adds letters", ["type", "#user", " Lee", "--append", "--slowly"]);
  await good("verify the added letters", ["verify", "value", "#user", "Anna Lee"]);
  await good("select", ["select", "#color", "Red"]);
  await good("click beside the fields", ["click", "#out"]);
  await good("key with ctrl and shift", ["key", "ctrl+shift+k"]);
  await outIs("the page got the key", "key truetrue");
  await good("select all is a key", ["key", "ctrl+a"]);
  await bad("the clipboard is the user's", ["key", "ctrl+v"]);
  await good("hold a key", ["keydown", "shift"]);
  await good("click while it is held", ["click", "#pad"]);
  await outIs("the click had shift", "down 0 true");
  await good("let the key go", ["keyup", "shift"]);
  await good("right click", ["click", "#pad", "--right"]);
  await outIs("the page got the right click", "down 2 false");
  await good("upload into a field", ["upload", "#f", "one.txt"]);
  await outIs("the page has the file", "files one.txt");
  await good("click opens the file window", ["click", "#pickfile"], "upload");
  await good("upload into the file window", ["upload", "one.txt"]);
  await bad("no secrets into a page", ["upload", "#f", ".env"], "secrets");
  await bad("no file from elsewhere", ["upload", "#f", path.join(__dirname, "test-help.js")], "only files");
  await good("drop words", ["drop", "#drop", "--data", "text/plain=hey"]);
  await outIs("the page has the words", "dropped hey");
  await good("drop a file", ["drop", "#drop", "one.txt"]);
  await outIs("the page has the dropped file", "dropped one.txt");
  await good("a dialog is reported", ["click", "testid=ask"], "Your name?");
  await bad("other calls wait for the dialog", ["text"], "asks something");
  await good("dialog accept", ["dialog", "accept", "Zoe"]);
  await outIs("the page got the answer", "answer Zoe");
  await good("mouse move", ["mouse", "move", "10", "10"]);
  await good("mouse click", ["mouse", "click", "10", "10"]);
  await good("mouse wheel", ["mouse", "wheel", "0", "200"]);
  await good("highlight", ["highlight", "#pad", "--colour", "red"]);
  await good("highlight off", ["highlight", "--off"]);
  await good("screenshot of an element", ["screenshot", "#pad", "--type", "jpeg", "--out", "pad.jpg"], "pad.jpg");
  ok("the picture is a JPEG", fs.readFileSync(path.join(work, "pad.jpg"))[0] === 0xff);
  await good("pdf", ["pdf", "--out", "page.pdf"], "page.pdf");
  ok("the file is a PDF", fs.readFileSync(path.join(work, "page.pdf")).subarray(0, 4).toString() === "%PDF");
  await good("trace start", ["trace", "start"]);
  await good("video start", ["video", "start", "--actions"]);
  await good("an action in the video", ["click", "#pad"]);
  await good("video chapter", ["video", "chapter", "Second part"]);
  await sleep(1000);
  await good("video stop", ["video", "stop", "--out", "film.avi"], "film.avi");
  const film = fs.readFileSync(path.join(work, "film.avi"));
  ok("the video has pictures", film.subarray(0, 4).toString() === "RIFF" && film.length > 30000, film.length);
  await good("trace stop", ["trace", "stop", "--out", "trace.html"], "trace.html");
  ok("the trace has the steps", /data:image\/jpeg/.test(fs.readFileSync(path.join(work, "trace.html"), "utf8")));
  await good("size", ["size", "phone"], "400");
  await good("size fit", ["size", "fit"]);
  await good("full screen", ["full"]);
  ok("the preview fills the window", await c.evaluate("Preview.isMax()"));
  await good("full screen off", ["full", "--off"]);
  await good("wait --time", ["wait", "--time", "0.3"]);
  await good("wait --idle", ["wait", "--idle"]);
  await good("dark pages", ["emulate", "--colour", "dark"]);
  await good("open the second page", ["open", site + "/api"]);
  await outIs("the page is dark", "dark");
  await outIs("its request went well", "api real");
  await good("wait --url", ["wait", "--url", "**/api"]);
  await good("wait --request", ["wait", "--request", "/api/data"]);
  await good("network --all", ["network", "--all"], "/api/data");
  await good("emulate --reset", ["emulate", "--reset"]);
  for (const [a, name] of [
    [["eval", "1"], "scripts"],
    [["cookies"], "cookies"],
    [["route", "**/x", "--stop"], "routes"],
    [["emulate", "--locale", "ta-IN"], "locale"],
  ])
    await bad("in a normal tab there are no " + name, a, "incognito");
  await good("back", ["back"]);
  await bad("a second window of the page is no incognito tab", ["eval", "1"], "incognito");

  // incognito
  await good("tab new --incognito", ["tab", "new", site + "/cookie", "--incognito"]);
  await good("tabs names it", ["tabs"], "(incognito)");
  await good("eval an expression", ["eval", "document.title"], "Cookie");
  await good("eval an object", ["eval", "({a:[1,2]})"], '{"a":[1,2]}');
  await good("eval a promise", ["eval", "new Promise(r=>setTimeout(()=>r('later'),100))"], "later");
  await good("eval a function with an element", ["eval", "e=>e.tagName", "css=p"], "P");
  await good("eval statements", ["eval", "let a=2; a*3"], "6");
  await bad("eval says the error", ["eval", "nope()"], "nope is not defined");
  await good("cookies", ["cookies"], "seen=yes");
  await good("cookies set", ["cookies", "set", "mine", "1", "--same-site", "strict"]);
  await good("reload", ["reload"]);
  await outIs("the page got the cookie", "mine=1");
  await good("storage set", ["storage", "set", "k", "v w"]);
  await good("storage get", ["storage", "get", "k"], "v w");
  await good("saved save", ["saved", "save", "--out", "state.json"]);
  const state = JSON.parse(fs.readFileSync(path.join(work, "state.json"), "utf8"));
  ok(
    "the file is like Playwright's",
    state.cookies.length === 2 && state.origins[0].localStorage[0].value === "v w",
    state,
  );
  await good("cookies clear", ["cookies", "clear"]);
  await good("storage clear", ["storage", "clear"]);
  await good("saved load", ["saved", "load", "state.json"]);
  await good("cookies are back", ["cookies"], "seen=yes");
  await good("route an answer", ["route", "**/api/data", "--body", "faked"]);
  await good("open with the route", ["open", site + "/api"]);
  await outIs("the page got the faked answer", "api faked");
  await good("route list", ["route", "list"], "/api/data");
  await good("route remove", ["route", "remove"]);
  await good("route --stop", ["route", "**/api/data", "--stop"]);
  await good("reload with the stop", ["reload"]);
  await outIs("the request was stopped", "api failed");
  await good("route remove all", ["route", "remove"]);
  await good("headers", ["headers", "X-Test: 7"]);
  await good("reload with the header", ["reload"]);
  await outIs("the request works again", "api real");
  ok(
    "the server got the header",
    heads.some(h => h[1]["x-test"] === "7"),
  );
  const list = await run("network", "--all");
  const num = (/^(\d+) .*api\/data/m.exec(list.out.split("\n").reverse().join("\n")) || [])[1];
  await good("request N with its body", ["request", num || "1"], "real");
  await good("one part of a request", ["request", num || "1", "request-headers"], "x-mine");
  await good("offline", ["online", "off"]);
  await good("the page is offline", ["eval", "fetch('/api/data').then(()=>'on',()=>'off')"], "off");
  await good("online", ["online", "on"]);
  await good("auth", ["auth", "anna", "pw"]);
  await good("open the page with a login window", ["open", site + "/auth"]);
  await outIs("signed in", "inside");
  await good("another place", ["emulate", "--place", "13.08,80.27", "--timezone", "Asia/Tokyo", "--locale", "de-DE"]);
  await good("the page sees the time zone", ["eval", "Intl.DateTimeFormat().resolvedOptions().timeZone"], "Asia/Tokyo");
  await good("the page sees the language", ["eval", "(1.5).toLocaleString()"], "1,5");
  await good(
    "the page sees the place",
    ["eval", "new Promise((r,j)=>navigator.geolocation.getCurrentPosition(p=>r(p.coords.latitude),e=>j(e.message)))"],
    "13.08",
  );
  await bad("no camera", ["permission", "camera"], "belong to the user");
  await good("a phone", ["emulate", "--device", "iphone"]);
  await good("open as a phone", ["open", site + "/api"]);
  await good("the page sees an iPhone", ["eval", "navigator.userAgent"], "iPhone");
  await good("emulate --reset in incognito", ["emulate", "--reset"]);
  await good("size fit again", ["size", "fit"]);
  await good("a script at the start", ["eval", "--at-start", "window.early=1"]);
  await good("reload with the script", ["reload"]);
  await good("it ran", ["eval", "window.early"], "1");
  await good("download", ["click", "text=Get file"]);
  await sleep(1200);
  const down = await good("downloads", ["downloads"], "hello.txt");
  ok("the file is there", /"state":"done"/.test(down.out.replace(/\s/g, "")), down.out);

  await good("open the form in incognito", ["open", site + "/form"]);
  await good("record start", ["record", "start"]);
  await run("type", "#user", "Rec");
  await run("click", "#news");
  await run("type", "#pw", "hidden-word");
  await run("click", "button=Send");
  const rec = await good("record stop", ["record", "stop", "--out", "steps.txt"]);
  const steps = fs.readFileSync(path.join(work, "steps.txt"), "utf8");
  ok(
    "the steps are commands, without the password",
    /type "textbox=Name" "Rec"/.test(steps) &&
      /check/.test(steps) &&
      /click "button=Send"/.test(steps) &&
      !/hidden-word/.test(steps),
    steps,
  );
  await good("run plays them", ["run", "steps.txt"].slice(0, 2));
  await outIs("the run did the same", "sent Rec|Red|true|false");

  const w = await good("a page opens a window", ["click", "#win"], "new tab");
  await good("the window is in front", ["text"], "Finish");
  await good("it is incognito too", ["eval", "!!window.opener"], "true");
  await run("click", "button=Finish");
  await sleep(700);
  await outIs("it spoke to its page and closed itself", "child spoke");

  const own = await good("tabs before leaving", ["tabs"]);
  await good("a second incognito tab", ["tab", "new", site + "/cookie", "--incognito"]);
  await outIs("it knows nothing of the first", "cookie page none");
  await good("two with one name", ["tab", "new", site + "/cookie", "--incognito", "--context", "duo"]);
  await good("the other one", ["tab", "new", site + "/cookie", "--incognito", "--context", "duo"]);
  await outIs("they share cookies", "seen=yes");
  await good("eval ends by itself when a dialog comes", ["eval", "alert('hi')"], "hi");
  await good("dismiss", ["dialog", "dismiss"]);
  await good("close a tab", ["tab", "close"]);

  // a website, when this computer is online: it reaches nothing of this computer
  const online = await fetch("https://example.com/").then(
    r => r.ok,
    () => false,
  );
  if (!online) console.log("NOT RUN: websites (offline)");
  else {
    await good("a website opens", ["tab", "new", "https://example.com/", "--incognito"]);
    await good("it is there", ["wait", "Example Domain", "--timeout", "15"]);
    const probe = "/probe-" + Date.now(),
      asked = () => heads.filter(h => h[0].startsWith(probe)).length;
    await fetch(site + probe);
    ok("the server notices a request", asked() === 1);
    await run("eval", "fetch('" + site + probe + "?a',{mode:'no-cors'}).then(()=>'loaded',()=>'blocked')");
    await run("eval", "new Image().src='" + site.replace("127.0.0.1", "localhost") + probe + "?b'");
    await run("eval", "location.href='" + site + probe + "?c'");
    await sleep(2500);
    ok(
      "a website cannot load or open anything of this PC",
      asked() === 1,
      heads.slice(-4).map(h => h[0]),
    );
    await run("tab", "close");
  }
  (void rec, w, own);
}

(async () => {
  const s = await serve(),
    c = await connect(port);
  try {
    session = await c.evaluate("active.id");
    await bad("a program without the key of the session is refused", ["state"], "only a program that runs");
    await agent.learn(c, [session]);
    if (arg("phase") === "all")
      await bad("with the key only the switch is missing", ["state"], "Agent access to the preview is off");
    if (arg("phase") === "all") {
      await commands(c);
      // the incognito tabs go; two normal ones stay for the next start
      const t = await run("--json", "tabs"),
        tabs = JSON.parse(t.out).data.tabs;
      for (const x of tabs.filter(x => x.incognito)) await run("tab", "close", String(x.tab));
      await good("a second normal tab", ["tab", "new", site + "/form?token=abc"]);
      await good("tabs", ["tabs"], "/form");
      await good("an incognito tab that will be forgotten", ["tab", "new", site + "/api", "--incognito"]);
      await sleep(800);
      const kept = await c.evaluate("localStorage.getItem('term.preview.tabs')");
      ok(
        "the tabs are kept, without incognito and without the key",
        /form/.test(kept) && !/abc|\/api/.test(kept),
        kept,
      );
    } else {
      const t = await good("the tabs are back after a restart", ["tabs"], "/form");
      ok("two of them, none incognito", !/incognito/.test(t.out) && t.out.split("\n").length === 2, t.out);
      await good("one opens when it is used", ["reload"], "/form");
      await good("it can be read", ["text"], "Form");
      await good("the preview can be closed", ["close"]);
      await sleep(600);
      ok(
        "closed tabs are not kept",
        !(await c.evaluate("(JSON.parse(localStorage.getItem('term.preview.tabs')||'{}'))[active.id]")),
      );
    }
  } catch (e) {
    ok("the test ran to its end", false, String(e && e.stack));
  }
  console.log(n - fail + "/" + n + " passed");
  s.close();
  process.exit(fail ? 1 : 0);
})();
