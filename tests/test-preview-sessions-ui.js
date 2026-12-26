// Every session has its own preview; a page that does not open gets Chilli's own message and opens when its server is up;
// hidden previews give their memory back. Run by scripts/test-preview.ps1 against a hidden test window.
"use strict";
const http = require("http");
const { connect } = require("./cdp.js");
const agent = require("./preview-agent.js");
const { port, profile } = require("./test-profile.js")("preview");
const site = process.argv[process.argv.indexOf("--site") + 1];
const LATE = 9413;
const sleep = ms => new Promise(r => setTimeout(r, ms));
let n = 0,
  fail = 0;
const ok = (name, cond, extra) => {
  n++;
  if (!cond) fail++;
  console.log((cond ? "PASS " : "FAIL ") + name + (cond || extra === undefined ? "" : "  " + JSON.stringify(extra)));
};
async function until(f, ms = 10000) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(150)) {
    const v = await f().catch(() => null);
    if (v) return v;
  }
  return null;
}
// the pages of previews that exist now
const pages = async () =>
  (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).filter(
    p => p.type === "page" && !/^https:\/\/app\.term\//.test(p.url),
  );
async function inPage(url, expression, method = "Runtime.evaluate", more) {
  const p = (await pages()).find(x => x.url.startsWith(url));
  if (!p) throw new Error("no preview page at " + url);
  const ws = new WebSocket(p.webSocketDebuggerUrl);
  await new Promise((res, rej) => {
    ws.onopen = res;
    ws.onerror = rej;
  });
  const answer = new Promise(res => {
    ws.onmessage = e => res(JSON.parse(e.data));
  });
  ws.send(
    JSON.stringify({ id: 1, method, params: expression ? { expression, returnByValue: true, ...more } : more || {} }),
  );
  const r = await Promise.race([answer, sleep(3000)]);
  ws.close();
  return r && r.result && r.result.result && r.result.result.value;
}

(async () => {
  const c = await connect(port);
  const ev = x => c.evaluate(x);
  const card = () => ev("(document.querySelector('.pvph .h')||{}).textContent||''");
  const shown = () =>
    ev("!!document.querySelector('.pv')&&Preview.isOpen()&&!document.querySelector('.pvph .h').textContent");
  const added = () => ev("(()=>{const t=newTab('shell',{cwd:active.cwd});return t?t.id:active.id})()");
  try {
    const a = await ev("active.id");
    await ev(
      "setPrefExt('help.tourDone',true);document.querySelector('#htour')?.remove();document.querySelector('#hring')?.remove();true",
    );
    await ev(`openPreview('${site}/set-cookie');true`);
    ok("the first session opens a page", await until(async () => (await pages()).some(p => p.url.startsWith(site))));
    await sleep(500);

    const b = await added();
    await until(() => ev(`active.id===${b}`));
    await sleep(600);
    ok("another session does not show it", !(await ev("V.tabs.includes(PVP)||!!document.querySelector('.pv')")));
    await ev(`openPreview('${site}/');true`);
    ok("the other session opens its own", await until(async () => (await pages()).length === 2));
    await sleep(800);
    ok(
      "sign-ins of one are not in the other",
      !/preview-side/.test(await inPage(site + "/", "document.cookie")),
      await pages(),
    );
    await ev(`activate(byId[${a}]);true`);
    ok("the first one is still at its page", await until(async () => /set-cookie/.test(await ev("Preview.url()"))));

    await ev(`Preview.go('http://127.0.0.1:${LATE}/');true`);
    ok(
      "no server: Chilli's own words",
      await until(async () => /Nothing answers at 127\.0\.0\.1:9413/.test(await card())),
      await card(),
    );
    ok(
      "the browser's error page is not on the screen",
      (await ev("Preview.isOpen()")) && !(await ev("document.body.classList.contains('pvshown')")),
    );
    const server = http.createServer((q, r) => {
      if (q.url === "/cut") return q.socket.destroy();
      if (q.url === "/form") {
        r.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
        return r.end(
          "<title>Form</title><body style='height:3000px'><p style='height:300px'>top</p><label>Name <input></label><button onclick=\"document.querySelector('output').textContent='saved '+document.querySelector('input').value\">Save</button><output></output><label>Picture <input type=file></label>",
        );
      }
      if (q.url === "/500") return (r.writeHead(500), r.end());
      r.writeHead(200, { "Content-Type": "text/html" });
      r.end("<title>Late</title><h1>Late page</h1><button>Press</button>");
    });
    await new Promise(r => server.listen(LATE, "127.0.0.1", r));
    ok(
      "it opens by itself when the server is up",
      await until(async () => (await shown()) && /Late/.test(await ev("$('#vt').textContent")), 9000),
      await card(),
    );
    await ev(`Preview.go('http://127.0.0.1:${LATE}/cut');true`);
    ok("a server that hangs up", await until(async () => /did not send a page/.test(await card())), await card());
    await ev(`Preview.go('http://127.0.0.1:${LATE}/500');true`);
    ok(
      "an empty error page of the server is named",
      await until(async () => /error 500/.test(await ev("document.querySelector('.pvmsg').textContent"))),
      await card(),
    );
    await ev(`Preview.go('http://127.0.0.1:${LATE}/');true`);
    await until(shown);
    await sleep(500);
    inPage(`http://127.0.0.1:${LATE}`, null, "Page.crash").catch(() => {});
    ok("a page that crashes says so", await until(async () => /stopped working/.test(await card())), await card());
    await ev("Preview.nav('reload');true");
    ok("and loads again", await until(shown), await card());

    await ev("Preview.max(true);true");
    await sleep(400);
    ok(
      "fills the window",
      await ev(
        "(r=>r.left===0&&Math.abs(r.right-innerWidth)<1&&Math.abs(r.bottom-innerHeight)<1)(document.querySelector('.pv').getBoundingClientRect())",
      ),
    );
    await ev("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));true");
    ok(
      "Esc brings the pane back",
      !(await ev("Preview.isMax()")),
      await ev(
        "[...document.body.children].filter(e=>getComputedStyle(e).display!=='none'&&e.getBoundingClientRect().height>2).map(e=>e.id+'.'+e.className).join(' ')",
      ),
    );

    // an agent shows the key of its session
    await agent.learn(c, [a, b]);
    await ev("J({t:'preview',op:'agent',on:true,sid:active.id});true");
    await sleep(400);
    let r = await agent.call(profile, { t: "preview.state" });
    ok("agent: the preview on the screen", r.ok && r.session === a, r);
    r = await agent.call(profile, { t: "preview.text", session: b });
    ok("agent: a yes for one session is none for another", !r.ok && r.code === "disabled", r);
    await ev(`J({t:'preview',op:'agent',on:true,sid:${b}});true`);
    await sleep(300);
    r = await agent.call(profile, { t: "preview.text", session: b });
    ok("agent: a hidden one by its session", r.ok && /Chilli preview test page/.test(r.text), r);
    r = await agent.call(profile, { t: "preview.screenshot", session: b, width: 400 });
    ok("agent: a picture of a hidden one", r.ok && r.bytes > 3000, r);
    r = await agent.call(profile, { t: "preview.text", session: 9999 });
    ok("agent: no such session", !r.ok && /no such session/.test(r.error), r);
    r = await agent.call(profile, { t: "preview.text", session: b, sessionKey: "" });
    ok("agent: a program that hides where it runs gets nothing", !r.ok && /only a program that runs/.test(r.error), r);
    r = await agent.call(profile, { t: "preview.state", sessionKey: "" });
    ok("agent: also not what is on the screen", !r.ok && /only a program that runs/.test(r.error), r);
    r = await agent.call(profile, { t: "preview.text", session: b, sessionKey: agent.keys[a] });
    ok("agent: the key of one session is none for another", !r.ok && /own session/.test(r.error), r);

    // clicking and typing has a switch of its own
    const form = `http://127.0.0.1:${LATE}/form`;
    r = await agent.call(profile, { t: "preview.open", url: form });
    r = await agent.call(profile, { t: "preview.text" });
    const ref = name =>
      (new RegExp("(?:button|textbox|link|checkbox): " + name + " \\[(e\\d+)\\]").exec(r.text || "") || [])[1];
    const [name, save] = [ref("Name"), ref("Save")];
    ok("agent: fields and buttons have numbers", !!name && !!save, r.text);
    r = await agent.call(profile, { t: "preview.click", ref: save, session: a });
    ok("agent: may look, not click", !r.ok && r.code === "disabled", r);
    await ev("J({t:'preview',op:'agent',on:true,act:true,sid:active.id});true");
    await sleep(300);
    r = await agent.call(profile, { t: "preview.click", ref: save, session: a, sessionKey: "" });
    ok("agent: a program outside cannot click", !r.ok && r.code === "refused", r);
    for (const size of ["fit", "phone", "desktop"]) {
      await ev(`Preview.size('${size}');true`);
      await sleep(500);
      r = await agent.call(profile, { t: "preview.type", ref: name, text: "Ünï " + size, session: a });
      ok("agent: types into a field (" + size + ")", r.ok, r);
      r = await agent.call(profile, { t: "preview.click", ref: save, session: a });
      const said = await inPage(form, "document.querySelector('output').textContent");
      ok("agent: clicks a button (" + size + ")", r.ok && said === "saved Ünï " + size, [r, said]);
    }
    r = await agent.call(profile, { t: "preview.key", key: "ctrl+v", session: a });
    ok("agent: the clipboard is the user's", !r.ok, r);
    r = await agent.call(profile, { t: "preview.scroll", by: 500, session: a });
    await sleep(500);
    ok("agent: scrolls", r.ok && (await inPage(form, "scrollY")) > 100, r);
    await ev("Preview.size('fit');true");
    r = await agent.call(profile, { t: "preview.reload" });
    r = await agent.call(profile, { t: "preview.click", ref: save, session: a });
    ok("agent: old numbers do not count on a new page", !r.ok && /read it again/.test(r.error), r);
    r = await agent.call(profile, { t: "preview.text" });
    const file = ref("Picture[^\\[]*") || ref("Choose File[^\\[]*");
    if (file) {
      r = await agent.call(profile, { t: "preview.click", ref: file, session: a });
      ok("agent: a file field opens no window", r.ok && !r.waiting, r);
    }

    const more = [];
    for (let i = 0; i < 3; i++) {
      more.push(await added());
      await agent.learn(c, [more[i]]);
      await sleep(500);
      await ev(`J({t:'preview',op:'agent',on:true,sid:${more[i]}});true`);
      r = await agent.call(profile, { t: "preview.open", url: `http://127.0.0.1:${LATE}/?n=${i}`, session: more[i] });
      ok("agent: opens a page in session " + (i + 3), r.ok, r);
      await sleep(400);
    }
    ok(
      "at most three previews stay loaded",
      await until(async () => (await pages()).length <= 3),
      (await pages()).map(p => p.url),
    );
    await ev(`activate(byId[${b}]);true`);
    ok(
      "one that slept opens again where it was",
      await until(async () => (await shown()) && (await ev("Preview.url()")) === site + "/"),
      await ev("Preview.url()"),
    );

    // pick a part of the page and ask about it
    const box = q => ev("(document.querySelector('.pvask " + q + "')||{}).textContent||''");
    const clickPage = async (url, sel) => {
      const at = await inPage(
        url,
        "(()=>{const r=document.querySelector('" +
          sel +
          "').getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2]})()",
      );
      for (const type of ["mouseMoved", "mousePressed", "mouseReleased"])
        await inPage(url, null, "Input.dispatchMouseEvent", {
          type,
          x: at[0],
          y: at[1],
          button: type === "mouseMoved" ? "none" : "left",
          clickCount: 1,
        });
    };
    await ev("Preview.go('" + form + "');true");
    await until(async () => (await pages()).some(p => p.url.startsWith(form)));
    await sleep(800);
    await ev("run('previewPick');true");
    await until(async () => /Click a part/.test(await box(".t")));
    await sleep(700);
    await clickPage(form, "button");
    ok("pick: the button is named", await until(async () => /^button/i.test(await box("b"))), await box("b"));
    ok(
      "pick: the part stays marked in the page",
      await until(async () => (await inPage(form, "document.documentElement.lastElementChild.localName")) === "div"),
    );
    ok("pick: with a picture", await ev("(i=>!!i&&i.naturalWidth>20)(document.querySelector('.pvask img'))"));
    await ev(
      "(q=>{q.value='Why?';q.dispatchEvent(new Event('input'))})(document.querySelector('.pvask textarea'));document.querySelector('.pvask .go').click();true",
    );
    ok("pick: a plain shell gets nothing typed", await until(async () => /No Claude/.test(await box(".pvaskw")), 9000));
    await ev("Preview.pick(false);true");
    ok(
      "pick: the mark goes with the question",
      await until(async () => (await inPage(form, "document.documentElement.lastElementChild.localName")) === "body"),
    );

    // tabs
    const labels = () => ev("Preview.tabs().map(t=>t.title+(t.on?'*':'')).join('|')");
    await ev("document.querySelector('.vtadd').click();true");
    ok(
      "tabs: a new one is empty and in front",
      await until(async () => /New tab\*$/.test(await labels())),
      await labels(),
    );
    await ev("Preview.go('" + site + "/set-cookie');true");
    ok(
      "tabs: it opens its own page",
      await until(async () => (await shown()) && (await ev("Preview.url()")) === site + "/set-cookie"),
    );
    await ev("document.querySelector('.vtadd').click();true");
    await ev("Preview.go('" + site + "/');true");
    await until(shown);
    await sleep(500);
    ok(
      "tabs: tabs of one session share sign-ins",
      /preview-side/.test(await inPage(site + "/", "document.cookie")),
      await pages(),
    );
    await ev("document.querySelector('.vtab.on .vtx').click();true");
    await until(async () => (await ev("Preview.url()")) === site + "/set-cookie");
    await ev("document.querySelector('.vtab.on .vtx').click();true");
    ok(
      "tabs: closing them leads back to the first",
      await until(
        async () =>
          (await shown()) && (await ev("Preview.url()")) === form && !(await pages()).some(p => p.url.startsWith(site)),
      ),
      [await labels(), (await pages()).map(p => p.url)],
    );
    await ev("closeFile(PVP);true");
    await sleep(500);
    await ev("byId[active.id].pvSeen='http://127.0.0.1:9414/';openPreview();true");
    ok(
      "opened again after closing all tabs: an empty tab, not a dead address",
      await until(
        async () => (await ev("V.path===PVP&&!!document.querySelector('.pv')")) && (await ev("Preview.url()")) === "",
      ),
      await ev("Preview.url()"),
    );

    // a website, when this computer is online
    const online = await fetch("https://example.com/").then(
      r => r.ok,
      () => false,
    );
    if (!online) console.log("NOT RUN: websites (offline)");
    else {
      await ev("Preview.go('example.com',{typed:true});true");
      ok(
        "website: opens",
        await until(async () => (await shown()) && (await ev("Preview.url()")) === "https://example.com/"),
      );
      ok("website: the local page is gone", !(await pages()).some(p => p.url.startsWith(form)));
      const r = await agent.call(profile, { t: "preview.text", session: b });
      ok("website: agents cannot read it", r.ok === false && /website/.test(r.error || ""), r);
      // that it cannot reach this PC: tests/test-preview-full-ui.js (websites run in an engine this test cannot look into)
      await ev("Preview.go('" + site + "/');true");
      ok(
        "back to a local page",
        await until(async () => (await shown()) && (await ev("Preview.url()")) === site + "/"),
      );
    }

    await ev("window.confirmClose=0;closeTab(active);true");
    await sleep(800);
    ok(
      "closing a session ends its preview",
      !(await pages()).some(p => p.url === site + "/"),
      (await pages()).map(p => p.url),
    );
    for (const id of [a, ...more]) await ev(`(activate(byId[${id}]),closeFile(PVP),true)`);
    ok(
      "closing them all leaves no page",
      await until(async () => (await pages()).length === 0),
      (await pages()).map(p => p.url),
    );
    server.close();
    server.closeAllConnections();
  } catch (e) {
    ok("no error: " + e.message, false);
  }
  console.log(`\n${n - fail}/${n} passed`);
  process.exit(fail ? 1 : 0);
})();
