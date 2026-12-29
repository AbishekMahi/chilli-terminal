// What agents can do in the preview of the real Mac app: real clicks, requests, another language, PDF, what is refused. In a
// window that nobody sees and with data of its own.
//   CHILLI_TEST_BUILD=1 scripts/build-mac.sh <folder>
//   node tests/test-mac-preview-window.js "<folder>/Chilli Terminal.app"
// The app takes page scripts from a folder (app-mac/MacTest.cs). It never reaches an installed Chilli (app/Profile.cs).
"use strict";
const fs = require("fs"),
  os = require("os"),
  path = require("path"),
  http = require("http"),
  cp = require("child_process");
const app = process.argv[2];
if (process.platform !== "darwin" || !app) {
  console.log("skipped: needs a Mac and the test build of the app");
  process.exit(0);
}

const root = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), "chilli-macpv-"))),
  drive = path.join(root, "drive"),
  work = path.join(root, "work"),
  bin = path.join(root, "bin"),
  PORT = 9586,
  SITE = "http://localhost:" + PORT,
  CLI = path.join(app, "Contents/Resources/bin/chilli-cli");
for (const d of [drive, work]) fs.mkdirSync(d);
const env = {
  ...process.env,
  CHILLI_PROFILE: "macpreview",
  CHILLI_DATA_DIR: path.join(root, "data"),
  CHILLI_TEST_HIDDEN: "1",
  CHILLI_TEST_DRIVE: drive,
  CHILLI_TEST_RISK: "1", // pages of this Mac count as websites here
  CHILLI_TEST_PATH: bin + ":/usr/bin:/bin:/usr/sbin:/sbin",
};
// a stand-in for the program of 1Password
fs.mkdirSync(bin);
fs.writeFileSync(
  path.join(bin, "op"),
  `#!/bin/sh
if [ "$2" = list ]; then echo '[{"id":"one1","title":"Probe","additional_information":"anna","urls":[{"href":"http://localhost"}]},{"id":"two2","title":"Probe 2","additional_information":"bert","urls":[{"href":"http://localhost"}]}]'; else echo '{"fields":[{"purpose":"USERNAME","value":"'$3'"},{"purpose":"PASSWORD","value":"geheim-'$3'"}]}'; fi
`,
  { mode: 0o755 },
);
const sleep = ms => new Promise(r => setTimeout(r, ms));
let bad = 0,
  count = 0,
  win;
function ok(name, good, more) {
  count++;
  if (!good) bad++;
  console.log((good ? "PASS " : "FAIL ") + name + (good || more === undefined ? "" : "  " + JSON.stringify(more)));
}

let calls = 0;
async function ev(js) {
  const f = path.join(drive, String(++calls).padStart(5, "0"));
  fs.writeFileSync(f + ".tmp", js);
  fs.renameSync(f + ".tmp", f + ".js");
  for (let i = 0; i < 400; i++) {
    if (fs.existsSync(f + ".json")) {
      const r = JSON.parse(fs.readFileSync(f + ".json", "utf8"));
      if (r && r.error) throw new Error(js.slice(0, 80) + ": " + r.error);
      return r;
    }
    await sleep(50);
  }
  throw new Error("no answer from the window: " + js.slice(0, 80));
}
async function until(js, ms = 15000) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(200)) {
    const r = await ev(js).catch(() => null);
    if (r) return r;
  }
  return null;
}
// a command of an agent, typed into the session, because only a program inside it has its key
async function agent(words) {
  const out = path.join(root, "out-" + ++calls);
  const line = `'${CLI}' preview ${words} > '${out}.tmp' 2>&1; mv '${out}.tmp' '${out}'`;
  await ev(`(post('I'+active.id+'\\n'+${JSON.stringify(line)}+'\\r'),true)`);
  for (let i = 0; i < 200; i++) {
    if (fs.existsSync(out)) return fs.readFileSync(out, "utf8");
    await sleep(100);
  }
  return "no answer";
}
async function start() {
  win = cp.spawn(path.join(app, "Contents/MacOS/Chilli"), ["--cwd", work], {
    env,
    stdio: "inherit",
    windowsHide: true,
  });
  if (!(await until("tabs.length&&active&&active.id", 60000))) throw new Error("the window did not start");
  await sleep(2000);
}
async function stop() {
  const ended = new Promise(r => win.once("exit", r));
  await ev("CLOSE").catch(() => {});
  await Promise.race([ended, sleep(8000)]);
  if (win.exitCode === null) win.kill();
}

const PAGE =
  `<!doctype html><meta charset=utf-8><title>Probe</title>
<button id=b onclick="out.textContent='clicked trusted='+event.isTrusted+' active='+navigator.userActivation.isActive">Press</button>
<button id=pop onclick="window.open('/other','w','width=300,height=200')">Pop</button>
<button id=clip onclick="navigator.clipboard.writeText('from the page').then(()=>out.textContent='wrote',e=>out.textContent='clipboard '+e.name)">Copy</button>
<label>Name <input id=i onkeydown="keys.textContent+=event.key+' '"></label>
<select id=s onmousedown="out.textContent='select trusted='+event.isTrusted" aria-label=Colour><option>Red<option>Green</select>
<div id=plain onclick="out.textContent='plain trusted='+event.isTrusted">A div</div><div id=hidden style="height:30px"></div>
<script>hidden.attachShadow({mode:'closed'}).innerHTML='<select style="width:100%;height:30px"><option>a</select>'</script>
<a id=file href="/file.html">Get the file</a><input id=bare><i class=twin hidden>x</i><button class=twin onclick="out.textContent='twin'">Twin</button><form onsubmit="out.textContent='bought';return false"><input name=user id=user><input type=password id=pw><button id=buy>Buy now</button></form><button id=wipe onclick="out.textContent='wiped'">Wipe</button><label><input type=checkbox id=open>Make public</label><div class=frame><div class=inner><p>Inside words</p></div></div><h2>Your order</h2><button id=fin onclick="out.textContent='ordered'">Finish</button><span id=sorts></span><script>const sorts_=v=>{sorts.innerHTML='<select id=sort onchange="sorts_(this.selectedIndex)">'+['A','Z','Low','High'].map((x,i)=>'<option'+(i===v?' selected':'')+'>'+x).join('')+'</select>'};sorts_(0)</script><a id=cart onclick="out.textContent='cart';history.pushState(1,'','/cart')">Cart</a><a id=grant href="#" role=button onclick="out.textContent='granted'">Authorize</a><div><div id=msg contenteditable role=textbox onkeydown="if(event.key==='Enter')out.textContent='sent'">hi</div><button>Send (Ctrl+Enter)</button></div><i class=both>1</i><i class=both>2</i><div style="width:3000px" id=wide>wide</div>
<p id=out>nothing</p><p id=keys></p>
<img src="http://10.255.0.1/blocked.png" alt=""><img id=pic src="/pic.png" alt="">` + "<p>line</p>".repeat(120);
const GIF = Buffer.from("R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw==", "base64");
let hits = [];
const site = http.createServer((q, r) => {
  hits.push(q.url);
  if (q.url.startsWith("/api")) {
    r.writeHead(200, { "Content-Type": "application/json", "X-From": "server" });
    return r.end(JSON.stringify({ real: true, mine: q.headers["x-mine"] || "" }));
  }
  if (q.url === "/file.html") {
    r.writeHead(200, { "Content-Type": "text/html", "Content-Disposition": "attachment; filename=proof.html" });
    return r.end("proof of the site");
  }
  if (q.url === "/pic.png")
    return (r.writeHead(200, { "Content-Type": "image/gif", "Cache-Control": "no-store" }), r.end(GIF));
  r.writeHead(200, { "Content-Type": "text/html", "Cache-Control": "no-store" });
  r.end(PAGE);
});
// the value of a script that the agent runs in its own tab
const value = async code => (await agent(`eval ${quote(code)}`)).trim();
const quote = s => "'" + s.replace(/'/g, "'\\''") + "'";
const out = () => value("document.getElementById('out').textContent");

async function main() {
  await new Promise(r => site.listen(PORT, "127.0.0.1", r));
  await start();
  await ev(`(openPreview(${JSON.stringify(SITE + "/")},{typed:true}),true)`);
  await until("pvHost.open&&!pvHost.loading&&!pvHost.fail");
  await ev("(J({t:'preview',op:'agent',sid:active.id,on:true,act:true,web:true}),true)");
  await sleep(1500);

  // ---- the tab of the user: clicks as before, and the count of blocked files ----
  ok("blocked files are counted", await until("pvHost.blocked===1&&pvHost.blockedSome", 8000), await ev("pvHost"));
  ok(
    "the bar says that there may be more",
    /^1\+ request blocked$/.test(
      await until(
        "[...document.querySelectorAll('button,span,div')].map(e=>e.textContent).find(t=>/request blocked$/.test(t)&&t.length<30)",
        8000,
      ),
    ),
  );
  let t = await agent("click '#b'");
  t = await agent("text");
  ok("in the tab of the user a click is made in the page", /clicked trusted=false/.test(t), t.slice(0, 400));
  ok("no script of an agent there", /only in an incognito tab/.test(await agent("eval 1")));

  // ---- what the user sees of it ----
  ok(
    "the steps are told below the page",
    /^Claude|^AI|: /.test(await ev("document.querySelector('.pvnow .t').textContent")),
  );
  ok("with a button to pause", await ev("!document.querySelector('.pvpause').hidden"));
  ok("a cursor is no text of the page", !/AI {2}|Claude {2}/.test(t));
  t = await agent("audit");
  ok(
    "an audit finds what sticks out and what has no label",
    /sticks out on the right: div#wide/.test(t) &&
      /a field without a label: input#bare/.test(t) &&
      !/input#i\b/.test(t),
    t,
  );
  await agent("click '#file'");
  await sleep(1500);
  t = await agent("downloads");
  const saved = /"path":"([^"]+proof[^"]*|[^"]+download-[^"]+)"/.exec(t);
  ok("a click of the agent downloads a file", saved && fs.readFileSync(saved[1], "utf8") === "proof of the site", t);
  await sleep(5500);
  await ev("(Preview.go(" + JSON.stringify(SITE + "/file.html") + "),true)");
  await sleep(2000);
  t = await agent("downloads");
  ok("any other download stays blocked", (t.match(/"path"/g) || []).length === 1, t);
  await ev("(Preview.go(" + JSON.stringify(SITE + "/") + "),true)");
  await sleep(1500);
  await agent("say 'Testing the shop'");
  ok("a line from the agent", /Testing the shop/.test(await ev("document.querySelector('.pvnow .t').textContent")));
  await ev("(document.querySelector('.pvpause').click(),true)");
  await until("/You have the page/.test(document.querySelector('.pvmsg').textContent)");
  for (const x of ["text", "screenshot", "click '#b'", "tabs"])
    ok("paused: no " + x, /The user has the page now/.test(await agent(x)), x);
  ok("an agent cannot end it", /only they/.test(await agent("handover --end")));
  await ev("([...document.querySelectorAll('.pvmsg button')].find(b=>b.textContent==='Continue').click(),true)");
  await sleep(500);
  ok("continued", /Press/.test(await agent("text")));
  // ---- something that counts is asked about first ----
  const press = words =>
    ev(
      `([...document.querySelectorAll('.pvmsg button')].find(b=>b.textContent===${JSON.stringify(words)}).click(),true)`,
    );
  const asks = () =>
    until("/wants to click .Buy now. on localhost/.test(document.querySelector('.pvmsg').textContent)");
  let buy = agent("type '#user' anna --enter");
  ok("Enter in a form is asked about like its button", await asks());
  ok("nothing was bought yet", !/bought/.test(await ev("document.body.innerText")));
  await press("Allow once");
  t = await buy;
  ok("a yes lets it go on", !/denied|confirm/.test(t) && /bought/.test(await agent("text")), t);
  buy = agent("click '#buy'");
  ok("the next time the user is asked again", await asks());
  await press("Don't allow");
  ok("a no reaches the agent", /denied: The user said no/.test(await buy), await buy);
  ok("and the same is not asked again", /denied/.test(await agent("click '#buy'")));
  // ways around it
  await agent("scroll '#wipe'");
  const waysAsked = async words => {
    const tried = agent(words);
    const asked = await until("/wants to click/.test(document.querySelector('.pvmsg').textContent)", 8000);
    if (asked) await press("Don't allow");
    return asked && /denied/.test(await tried);
  };
  ok("a drag on the spot is asked about", await waysAsked("drag '#wipe' 0,0"));
  ok("a box that gives access is asked about", await waysAsked("check '#open'"));
  t = await agent("type '#wipe' ' ' --slowly");
  ok("the no counts for a space typed on the button too", /denied/.test(t), t);
  ok("a link that runs something is a button", await waysAsked("click '#grant'"));
  ok("Enter in a message box is asked about", await waysAsked("type '#msg' hello --enter"));
  ok(
    "a part that is only a frame gives its text",
    /Inside words/.test(await agent("text '.frame'")) && !/Your order/.test(await agent("text '.frame'")),
    await agent("text '.frame'"),
  );
  ok("the last step of an order is asked about", await waysAsked("click '#fin'"));
  t = await agent("select '#sort' Low");
  ok("a list that is built again at every change gets the right entry", /= "Low"/.test(await agent("text '#sort'")), [
    t,
    await agent("text '#sort'"),
  ]);
  ok("nothing was sent or granted", !/^(sent|granted)$/m.test(await agent("text '#out'")), await agent("text '#out'"));
  ok("nothing was wiped", !/wiped/.test(await agent("text")));
  ok("other buttons are not asked about", !/confirm|denied/.test(await agent("click '#b'")));

  t = await agent("click '#cart'");
  ok("a link without an address is clicked", (await agent("text '#out'")).includes("cart"), t);
  const wentBack = Date.now();
  t = await agent("back");
  ok("Back inside a page does not wait for a load", !/failed/.test(t) && Date.now() - wentBack < 4000, t);
  t = await agent("fill '#user' carla");
  ok("a field and its text as two words", (await agent("text '#user'")).includes("carla"), t);

  const asked = agent("handover 'Please sign in'");
  ok(
    "the page is handed over with the words of the agent",
    await until("/needs you: Please sign in/.test(document.querySelector('.pvmsg').textContent)"),
  );
  ok(
    "and a card says so",
    await until("/Please sign in/.test(JSON.stringify(NeedsYou.list?NeedsYou.list():document.body.textContent))"),
  );
  await press("Fill from 1Password");
  ok(
    "two sign-ins: the user chooses",
    await until("/Which sign-in/.test(document.querySelector('.pvmsg').textContent)"),
  );
  await press("bert");
  ok(
    "filled in",
    await until("/Filled in/.test(document.querySelector('.pvmsg').textContent)"),
    await ev("document.querySelector('.pvmsg').textContent"),
  );
  // another tab is in front when the user is done
  const tabs = "document.querySelectorAll('.vtab.pvt').length";
  const tabsWere = await ev(tabs);
  await ev("(Preview.newTab(),true)");
  ok("another tab is in front", await until(tabs + ">" + tabsWere), await ev(tabs));
  await press("Done");
  ok("Done lets the agent go on", /the user is done/.test(await asked), await asked);
  t = await agent("tab close");
  await sleep(800);
  t = await agent("text");
  ok(
    "the password was taken out again",
    !/two2|geheim/.test(await agent("text '#pw'")) && !/•/.test(await agent("text '#pw'")),
  );
  ok("and it sees the page again, as new", /Press/.test(t) && !/two2|geheim/.test(t), t);
  const passing = agent("wait 'typed by the user' --timeout 6");
  await sleep(1500);
  await ev("(J({t:'preview',op:'agentHold',sid:active.id,on:true}),true)");
  await sleep(500);
  await ev("(J({t:'preview',op:'agentHold',sid:active.id,on:false}),true)");
  ok("a call that a pause came into shows nothing", /The user has the page now/.test(await passing), await passing);

  // ---- an incognito tab of the agent ----
  t = await agent(`tab new ${SITE}/ --incognito`);
  await sleep(2500);
  ok("the agent's own tab", (await value("document.title")) === "Probe", t);
  t = await agent("click '#b'");
  ok("a click there is a real one", /clicked trusted=true/.test(await out()), [t, await out()]);
  ok("and the answer has no note", !/note:/.test(t), t);
  ok("no handover where scripts of the agent can run", /ordinary tab/.test(await agent("handover 'Sign in'")));
  const drawn = await value(
    "[...document.documentElement.children].filter(e=>e.getAttribute('aria-hidden')).length+' '+(document.documentElement.lastElementChild.shadowRoot===null)",
  );
  ok("the cursor is drawn there, and the page cannot look into it", drawn === "1 true", [
    drawn,
    await value("[...document.documentElement.children].map(e=>e.outerHTML.slice(0,300)).slice(2).join('\\n')"),
  ]);
  // the interface size of Chilli does not change the size of a phone
  for (const by of [-2, 1, 3, 3, 0]) {
    await ev("(bumpZoom(" + by + "),dispatchEvent(new Event('resize')),true)");
    await sleep(800);
    await agent("size phone");
    await sleep(800);
    const wide = await value("innerWidth"),
      size = await ev("getComputedStyle(document.documentElement).getPropertyValue('--pz')");
    ok("a phone is 400 wide with the interface at " + size, wide === "400", wide);
    t = await agent("click '#b'");
    ok("and a click still lands", /clicked trusted=true/.test(await out()), t);
  }
  await agent("size fit");
  t = await agent("click .twin");
  ok("the only one that is seen is meant", (await out()) === "twin", t);
  t = await agent("hover .both");
  const first = (/from the top: (e\d+), e\d+\. Use one/.exec(t) || [])[1];
  ok("two that fit are listed, and their numbers work", first && !/failed/.test(await agent("hover " + first)), t);
  // what was done is kept as commands, without a password
  await agent("steps start");
  await agent("video start --gif");
  await agent("click '#b'");
  await agent("scroll '#b'");
  const gif = (await agent("video stop")).trim();
  ok("a GIF of it", /\.gif$/.test(gif) && fs.readFileSync(gif).subarray(0, 6).toString() === "GIF89a", gif);
  t = await agent("steps stop");
  ok("the steps as commands", /open .*\n(.*\n)*click \S+.*\n(.*\n)*scroll /.test(t) && !/click e\d/.test(t), t);
  const part = (await agent("screenshot --area 0,0,100,50 --scale 2")).trim(),
    png = fs.readFileSync(part);
  ok("a part of the page, twice as large", png.readUInt32BE(16) === 200 && png.readUInt32BE(20) === 100, part);
  t = await agent("click '#b' --double");
  ok("a double click", /trusted=true/.test(await out()), t);
  t = await agent("click '#s'");
  ok("a dropdown is not clicked for real", (await out()) === "select trusted=false" && /inside the page/.test(t), [
    t,
    await out(),
  ]);
  t = await agent("click '#plain'");
  ok("no real click on a plain div", (await out()) === "plain trusted=false" && /only on a button/.test(t), [
    t,
    await out(),
  ]);
  t = await agent("click '#hidden'");
  ok("nor on a part that nothing can look into", /isTrusted is false/.test(t), t);
  // the yes is taken back while the click is on its way
  await value("out.textContent='untouched'");
  fs.writeFileSync(path.join(drive, "slow-click"), "");
  const late = agent("click '#b'");
  await sleep(700);
  await ev("(J({t:'preview',op:'agent',sid:active.id,on:true,act:false,web:true}),true)");
  t = await late;
  fs.unlinkSync(path.join(drive, "slow-click"));
  await ev("(J({t:'preview',op:'agent',sid:active.id,on:true,act:true,web:true}),true)");
  await sleep(1500);
  ok("turned off during the click = no click", /turned off/.test(t) && (await out()) === "untouched", [t, await out()]);
  t = await agent("click '#clip'");
  await sleep(500);
  ok("a real click does not reach the clipboard", (await out()) === "clipboard NotAllowedError", await out());
  t = await agent("click '#pop'");
  ok("a window that the page opens on it becomes a tab", /a new tab opened/.test(t), t);
  await agent("tab close");
  await sleep(1500);
  t = await agent("click '#i'");
  await agent("type '#i' hello");
  await agent("key enter");
  ok("typing after a real click", (await value("document.getElementById('i').value")) === "hello", t);
  ok("keys arrive in the page", /Enter/.test(await value("document.getElementById('keys').textContent")));
  await value(
    "(window.moved=[],['mousedown','mouseup'].forEach(k=>b.addEventListener(k,e=>moved.push(e.isTrusted),true)),1)",
  );
  await agent("mouse move 20 15");
  await agent("mouse down");
  await agent("mouse up");
  ok(
    "a button that is held stays made in the page, as drags need it",
    (await value("moved.join()")) === "false,false",
    await value("moved.join()"),
  );
  const kept = fs.readFileSync(path.join(drive, "keyboard.txt"), "utf8").trim().split("\n");
  ok("the preview never took the keyboard", kept.length > 5 && kept.every(x => x === "kept"), kept);

  // ---- requests ----
  const get = "fetch('/api?n=1',{method:'POST',headers:{'x-mine':'a'},body:'sent words'}).then(r=>r.text())";
  ok("a request reaches the server", /"real":true/.test(await value(get)));
  await sleep(1000);
  t = await agent("network --all --filter api");
  const n = (/^(\d+)\s+200\s+POST/m.exec(t) || [])[1];
  ok("it is in the list", !!n, t);
  t = await agent("request " + n);
  ok(
    "with headers and content",
    /sent words/.test(t) && /x-mine/.test(t) && /x-from/.test(t) && /"real":true/.test(t) && /only for fetch/.test(t),
    t,
  );
  t = await agent("route '**/api*' --body '{\"fake\":1}' --status 201 --header 'X-Made: yes'");
  ok("a route says what it covers", /only for fetch and XMLHttpRequest/.test(t), t);
  let before = hits.length;
  t = await value("fetch('/api?n=2').then(async r=>[r.status,r.headers.get('x-made'),await r.text()].join(' '))");
  ok("fetch gets the made-up answer", t === '201 yes {"fake":1}' && hits.length === before, [t, hits.slice(before)]);
  t = await value(
    "new Promise(d=>{const x=new XMLHttpRequest();x.responseType='json';x.onload=()=>d(x.status+' '+x.response.fake);x.open('GET','/api?n=3');x.send()})",
  );
  ok("XHR too", t === "201 1" && hits.length === before, t);
  await agent("route remove");
  await agent("route '**/api*' --header 'x-mine: changed'");
  ok("headers of a fetch are changed", /"mine":"changed"/.test(await value("fetch('/api?n=4').then(r=>r.text())")));
  await agent("route remove");
  t = await agent("route '**/pic.png' --stop");
  ok("stop says it holds for everything", /everything the page loads/.test(t), t);
  before = hits.length;
  await agent("reload");
  await sleep(2500);
  t = await value("String(document.getElementById('pic').naturalWidth)");
  ok("a stopped picture does not load", t === "0" && !hits.slice(before).includes("/pic.png"), [t, hits.slice(before)]);
  await agent("route remove");
  await agent("reload");
  await sleep(2500);
  ok("removed, it loads again", (await value("String(document.getElementById('pic').naturalWidth)")) === "1");
  t = await agent("online off");
  ok("offline", /offline/.test(t), t);
  before = hits.length;
  t = await value("fetch('/api?n=5').then(()=>'loaded',e=>e.name)");
  const pic = await value(
    "new Promise(d=>{const i=new Image();i.onload=()=>d('loaded');i.onerror=()=>d('failed');i.src='/pic.png?off'})",
  );
  ok("nothing loads", t === "TypeError" && pic === "failed" && hits.length === before, [t, pic, hits.slice(before)]);
  ok("the page knows", (await value("String(navigator.onLine)")) === "false");
  await agent("online on");
  ok("online again", /"real":true/.test(await value("fetch('/api?n=6').then(r=>r.text())")));
  t = await agent("online slow");
  ok("slow is refused", /not possible in the Mac version: a slow network/.test(t), t);

  // ---- limits for what a page sends ----
  t = await agent("route '*a*b*c*d*' --stop");
  ok("a stop with too many stars is refused", /more than 4 stars/.test(t), t);
  t = await agent("route list");
  ok("and not kept", !/a\*b/.test(t), t);
  const lastLine = async () => Number((/last: (\d+)/.exec(await agent("console --limit 1")) || [])[1]);
  const before1 = await lastLine();
  await value(
    "(()=>{for(let i=0;i<5000;i++)webkit.messageHandlers.pvlog.postMessage(JSON.stringify({lv:'error',text:'flood'+i}));return 1})()",
  );
  await sleep(1500);
  const got = (await lastLine()) - before1;
  ok("a flood of a page is cut", got > 0 && got <= 800, got);

  // ---- a window of the page inherits what is stopped or offline ----
  await agent("route '**/pic.png' --stop");
  before = hits.length;
  t = await agent("click '#pop'");
  await sleep(2500);
  ok(
    "a new window has the stop too",
    /a new tab opened/.test(t) && hits.slice(before).includes("/other") && !hits.slice(before).includes("/pic.png"),
    [t, hits.slice(before)],
  );
  ok("also in its scripts", /pic\.png/.test(await agent("route list")), await agent("route list"));
  await agent("tab close");
  await sleep(1500);
  await agent("route remove");
  await agent("online off");
  before = hits.length;
  t = await agent("click '#pop'");
  await sleep(2500);
  // WebKit may open no window at all for a page that may not load
  ok("offline, a new window loads nothing", hits.length === before, [t, hits.slice(before)]);
  if (/a new tab opened/.test(t)) await agent("tab close");
  await sleep(1500);
  await agent("online on");
  const rules = path.join(root, "data", "local", "preview-rules");
  const lists = fs.existsSync(rules) ? fs.readdirSync(rules) : [];
  ok("block lists: a name for each, old ones removed", lists.length > 0 && lists.length <= 4, lists);

  // ---- permissions, place, language ----
  t = await agent("permission notifications");
  ok("notifications are refused", /not possible in the Mac version/.test(t), t);
  const where =
    "new Promise(d=>navigator.geolocation.getCurrentPosition(p=>d('at '+p.coords.latitude),e=>d('no '+e.code)))";
  await agent("emulate --place 13.08,80.27");
  ok("a made-up place", (await value(where)) === "at 13.08");
  t = await agent("permission geolocation --off");
  ok("permission off", (await value(where)) === "no 1", t);
  t = await agent("permission geolocation");
  ok("permission on", (await value(where)) === "at 13.08" && /made-up place/.test(t), t);
  t = await agent("emulate --locale de-DE");
  ok("another language says what it covers", /server is still told/.test(t), t);
  t = await value("navigator.language+' '+(1234.5).toLocaleString()");
  ok("and holds in scripts", t === "de-DE 1.234,5", t);
  await agent("emulate --reset");
  await agent("reload");
  await sleep(2000);
  ok("reset", (await value("navigator.language")) !== "de-DE");
  for (const [words, what] of [
    ["--timezone Asia/Kolkata", /another time zone/],
    ["--motion reduce", /less motion/],
    ["--contrast more", /more contrast/],
    ["--forced active", /forced colours/],
  ]) {
    t = await agent("emulate " + words);
    ok(words + " is refused", /not possible in the Mac version/.test(t) && what.test(t), t);
  }

  // ---- pictures and PDF ----
  t = await agent("screenshot --type webp");
  ok("webp is refused", /cannot write them/.test(t), t);
  const pdf = path.join(work, "wide.pdf");
  t = await agent(`pdf --landscape --out '${pdf}'`);
  const bytes = fs.existsSync(pdf) ? fs.readFileSync(pdf, "latin1") : "";
  const box = /\/MediaBox\s*\[\s*0 0 ([\d.]+) ([\d.]+)/.exec(bytes);
  const pages = (bytes.match(/\/Type\s*\/Page\b/g) || []).length;
  ok("a PDF in landscape, on several sheets", box && +box[1] > +box[2] && pages > 1, [t, box && box[0], pages]);
  fs.writeFileSync(path.join(drive, "slow-print"), "");
  t = await agent("pdf --landscape");
  fs.unlinkSync(path.join(drive, "slow-print"));
  await sleep(4000);
  ok("a print that comes too late is refused", /could not be saved/.test(t), t);
  ok("the agent still has the page", (await value("document.title")) === "Probe");
}

main()
  .catch(e => ok("the test ran to its end", false, String(e.stack || e)))
  .finally(async () => {
    if (win && win.exitCode === null) await stop();
    site.close();
    // the session host of this test, and nothing else: its data folder is in no other command
    const log = path.join(root, "data", "local", "logs");
    if (bad && fs.existsSync(log))
      for (const f of fs.readdirSync(log))
        console.log("--- " + f + "\n" + fs.readFileSync(path.join(log, f), "utf8").slice(-4000));
    cp.spawnSync("pkill", ["-f", root + "/.*/Contents/MacOS/Chilli --daemon"], { windowsHide: true });
    console.log(count - bad + "/" + count + " passed");
    process.exit(bad ? 1 : 0);
  });
