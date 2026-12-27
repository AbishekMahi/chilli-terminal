// The preview of a local site. Run by scripts/test-preview.ps1. The debugging port of the test window is also used to act as the
// page under test (navigate, read cookies).
"use strict";
const path = require("path"),
  fs = require("fs"),
  cp = require("child_process");
const { connect } = require("./cdp.js");
const agent = require("./preview-agent.js");
const A = process.argv.slice(2);
const arg = (k, d) => {
  const i = A.indexOf("--" + k);
  return i >= 0 ? A[i + 1] : d;
};
const phase = arg("phase", "smoke"),
  site = arg("site", "http://127.0.0.1:9412"),
  shots = arg("shots", ""),
  engine = arg("engine", "shared"),
  { port, profile } = require("./test-profile.js")("preview");
const root = path.join(__dirname, ".."),
  exe = path.join(root, "out", "Chilli.exe");
const sleep = ms => new Promise(r => setTimeout(r, ms));
let n = 0,
  fail = 0;
const out = [];
const ok = (name, cond, extra) => {
  n++;
  if (!cond) fail++;
  const line =
    (cond ? "PASS " : "FAIL ") +
    name +
    (extra !== undefined ? "  " + (typeof extra === "string" ? extra : JSON.stringify(extra)) : "");
  out.push(line);
  console.log(line);
};

async function previewTarget() {
  for (let i = 0; i < 40; i++) {
    const list = await (await fetch(`http://127.0.0.1:${port}/json`)).json();
    const t = list.find(p => p.type === "page" && p.url.startsWith(site));
    if (t) {
      const ws = new WebSocket(t.webSocketDebuggerUrl);
      await new Promise((res, rej) => {
        ws.onopen = res;
        ws.onerror = rej;
      });
      let id = 0;
      const wait = new Map();
      ws.onmessage = ev => {
        const m = JSON.parse(ev.data);
        if (m.id && wait.has(m.id)) {
          const w = wait.get(m.id);
          wait.delete(m.id);
          m.error ? w.rej(new Error(m.error.message)) : w.res(m.result);
        }
      };
      const send = (method, params = {}) =>
        new Promise((res, rej) => {
          const k = ++id;
          wait.set(k, { res, rej });
          ws.send(JSON.stringify({ id: k, method, params }));
        });
      const evaluate = async e => {
        const r = await send("Runtime.evaluate", { expression: e, awaitPromise: true, returnByValue: true });
        return r.result.value;
      };
      return { send, evaluate, close: () => ws.close() };
    }
    await sleep(250);
  }
  throw new Error("preview target not found");
}
function ram(label) {
  const f = path.join(process.env.TEMP, "pv-ram-" + label + ".json");
  cp.spawnSync(
    "powershell",
    ["-NoProfile", "-File", path.join(root, "scripts", "measure-ram.ps1"), "-ExePath", exe, "-Json", f],
    { windowsHide: true, encoding: "utf8" },
  );
  const j = JSON.parse(fs.readFileSync(f, "utf8").replace(/^\uFEFF/, ""));
  const parts = j.parts || [];
  const r = {
    label,
    totalMB: j.totalPrivateMB,
    wsMB: j.totalWorkingSetMB,
    renderers: parts.filter(p => /renderer/.test(p.Part)).length,
    browsers: parts.filter(p => /browser/.test(p.Part)).length,
    procs: parts.length,
    window: (parts.find(p => p.Part === "Window") || {}).PrivateMB,
    rendererMB: parts.filter(p => /renderer/.test(p.Part)).map(p => p.PrivateMB),
  };
  console.log("RAM " + JSON.stringify(r));
  return r;
}
function wshot(name) {
  if (!shots) return;
  fs.mkdirSync(shots, { recursive: true });
  const f = path.join(shots, name);
  cp.spawnSync(
    "powershell",
    ["-NoProfile", "-File", path.join(root, "scripts", "window-shot.ps1"), "-Exe", exe, "-Out", f],
    { windowsHide: true, encoding: "utf8" },
  );
  console.log("shot " + f);
}
async function until(c, expr, ms = 8000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) {
    try {
      const v = await c.evaluate(expr);
      if (v) return v;
    } catch (e) {}
    await sleep(200);
  }
  return null;
}

(async () => {
  const c = await connect(port);
  await agent.learn(c, [await c.evaluate("active.id")]);
  const st = () =>
    c
      .evaluate(
        "JSON.stringify({open:Preview.isOpen(),url:Preview.url(),msg:(document.querySelector('.pvmsg')||{}).textContent||'',eng:(document.querySelector('.pveng')||{}).textContent||'',blk:(document.querySelector('.pvblk')||{}).textContent||''})",
      )
      .then(JSON.parse);
  try {
    if (phase === "ram") {
      const runs = [];
      await sleep(15000);
      runs.push(ram("baseline"));
      await c.evaluate(`openPreview('${site}/');true`);
      await until(c, "window.Preview&&Preview.url().startsWith('" + site + "')", 15000);
      await sleep(8000);
      runs.push(ram("open-small"));
      await c.evaluate(`Preview.go('${site}/heavy');true`);
      await until(c, "Preview.url().endsWith('/heavy')", 15000);
      await sleep(10000);
      runs.push(ram("open-heavy"));
      await c.evaluate("closeFile(PVP);true");
      await sleep(12000);
      runs.push(ram("closed"));
      for (let i = 0; i < 3; i++) {
        await c.evaluate(`openPreview('${site}/');true`);
        await until(c, "Preview.url().startsWith('" + site + "')", 15000);
        await sleep(3000);
        await c.evaluate("closeFile(PVP);true");
        await sleep(3000);
      }
      await sleep(12000);
      runs.push(ram("after-3-cycles"));
      // first paint of a trivial page: time from the open request to NavigationCompleted (host loadMs) on a warm engine
      await c.evaluate(`openPreview('${site}/missing');true`);
      const lm = await until(
        c,
        "(()=>{const e=document.querySelector('.pveng');const m=e&&/loaded in (\\d+) ms/.exec(e.textContent);return m?+m[1]:0})()",
        15000,
      );
      console.log("a page that is not there answered in " + lm + " ms");
      await c.evaluate("closeFile(PVP);true");
      const b = runs[0].totalMB,
        o = runs[1].totalMB,
        h = runs[2].totalMB,
        cl = runs[3].totalMB,
        cy = runs[4].totalMB;
      ok("RAM: closing returns near baseline (within 15 MB)", cl - b < 15, {
        baseline: b,
        open: o,
        heavy: h,
        closed: cl,
      });
      ok("RAM: 3 open/close cycles do not leak (within 15 MB of baseline)", cy - b < 15, { cycles: cy });
      ok("RAM: closing removes the preview renderer", runs[3].renderers === runs[0].renderers, {
        before: runs[0].renderers,
        closed: runs[3].renderers,
      });
    }

    if (phase === "smoke") {
      // agent switch off: refused (the pipe exists once a preview was opened; before that a connect error is also a refusal)
      await c.evaluate(`openPreview('${site}/');true`);
      await until(c, "Preview.url().startsWith('" + site + "/')", 15000);
      await sleep(1500);
      let s = await st();
      ok("open: preview shows the local page", s.url.startsWith(site), s.url);
      ok("open: the footer says that nothing is signed in", /Not signed in/.test(s.eng), s.eng);
      ok("other sites: allowed until the user blocks them", !/other sites blocked/.test(s.eng), s.eng);
      await c.evaluate("J({t:'preview',op:'sites',on:false,sid:active.id});Preview.nav('reload');true");
      await sleep(3500);
      s = await st();
      ok("blocked: files from other sites (badge)", /requests? blocked/.test(s.blk), s.blk);
      ok("blocked: the footer says so", /other sites blocked/.test(s.eng), s.eng);
      let r = await agent.call(profile, { t: "preview.state" }).catch(e => ({ ok: false, error: e.message }));
      ok("agent OFF: state refused", r.ok === false && /off/i.test(r.error || ""), r);
      r = await agent
        .call(profile, { t: "preview.screenshot", width: 400 })
        .catch(e => ({ ok: false, error: e.message }));
      ok("agent OFF: screenshot refused", r.ok === false, r);

      // console + network panel
      await c.evaluate("Preview.panel(true);true");
      await sleep(400);
      await c.evaluate("Preview.nav('reload');true");
      await sleep(3500);
      const rows = await c.evaluate(
        "[...document.querySelectorAll('.pvlist .pvrow')].map(e=>e.className+' | '+e.textContent).join('\\n')",
      );
      ok("console: console.error captured", /boom from test page/.test(rows));
      ok("console: uncaught exception captured", /uncaught test error/i.test(rows));
      ok("console: console.log captured", /hello from the test page/.test(rows));
      await c.evaluate("document.querySelectorAll('.pvtab')[1].click();true");
      await sleep(300);
      const net = await c.evaluate(
        "[...document.querySelectorAll('.pvlist .pvrow')].map(e=>e.textContent).join('\\n')",
      );
      ok("network: 404 captured", /404[\s\S]*\/missing/.test(net), net.slice(0, 400));
      ok("network: slow request captured", /\/slow[\s\S]*\d{4} ms/.test(net) || /\/slow/.test(net), "");
      ok("network: blocked third-party request listed", /blocked[\s\S]*(example\.com|jsdelivr|8\.8\.8\.8)/.test(net));
      ok("network: secret query value redacted", !/SECRET123/.test(net) && !/SECRET123/.test(rows), "");
      wshot("1400-console-network.png");
      await c.evaluate("document.querySelectorAll('.pvtab')[0].click();true");
      await c.evaluate("Preview.panel(false);true");

      // allow-list: navigations / popups / redirects / downloads from the page itself. Needs the page under test on the
      // debugging port: only the shared engine has it (a separate engine never gets the test port), so these run there.
      if (engine === "shared") {
        const p = await previewTarget();
        const nav = async (expr, re, label) => {
          await c.evaluate("document.querySelector('.pvc')&&document.querySelector('.pvc').click();true");
          await p.evaluate(expr).catch(() => {});
          const m = await until(
            c,
            "(()=>{const t=(document.querySelector('.pvmsg')||{}).textContent||'';return " + re + ".test(t)?t:''})()",
            6000,
          );
          s = await st();
          ok(label, !!m && s.url.startsWith(site), (m || "") + " | url " + s.url);
        };
        await nav(
          "location.href='https://example.com/';1",
          "/Blocked: https:\\/\\/example\\.com/",
          "block: top-level navigation to another host",
        );
        await nav(
          "window.open('https://example.com/x');1",
          "/new window was blocked/",
          "block: window.open to another host (no new window)",
        );
        await nav(
          "document.getElementById('red').click();1",
          "/redirect was blocked/",
          "block: redirect away from localhost",
        );
        await nav(
          "location.href='/redirect-out?long';1",
          "/redirect was blocked/",
          "block: redirect to a long address",
        );
        s = await c.evaluate("(document.querySelector('.pvmsg')||{}).textContent||''");
        ok("its key is not shown, and no button opens a cut address", !/LONGKEY|Open in your browser/.test(s), s);
        await p.evaluate("location.href='/redir?to='+encodeURIComponent('/?long='+'x'.repeat(5000));1").catch(() => {});
        ok("a redirect to an address of 5,000 characters opens", !!(await until(c, "Preview.url().length>5000", 8000)));
        await p.evaluate("location.href='/';1").catch(() => {});
        await until(c, "Preview.url().length<100&&!pvHost.loading", 8000);
        // an http page cannot open file:// at all (Chromium refuses it before any navigation event): the page stays local
        await p.evaluate("location.href='file:///C:/Windows/win.ini';1").catch(() => {});
        await sleep(1200);
        s = await st();
        ok("block: file:// from a web page (refused by the engine)", s.url.startsWith(site), s.url);
        await nav("location.href='http://192.168.1.1/';1", "/LAN address/", "block: LAN address");
        await c.evaluate("document.querySelector('.pvc')&&document.querySelector('.pvc').click();true");
        await until(c, "!pvHost.loading&&!pvHost.fail", 8000);
        await p.evaluate("window.stays=1");
        await p.evaluate("location.href='/download';1").catch(() => {});
        ok(
          "block: download",
          !!(await until(c, "/Download blocked/.test((document.querySelector('.pvmsg')||{}).textContent||'')", 6000)),
        );
        await sleep(3000);
        s = await c.evaluate("({fail:pvHost.fail,url:Preview.url()})");
        s.stays = await p.evaluate("window.stays===1");
        ok("a refused download leaves the page as it was", s.stays && !s.fail && s.url.startsWith(site), s);
        const fx = await p.evaluate(
          "fetch('https://example.com/data').then(r=>'status '+r.status).catch(e=>'rejected')",
        );
        ok("block: fetch to another host never reaches it", fx === "rejected" || fx === "status 403", fx);
        const perm = await p.evaluate(
          "navigator.permissions?Promise.all(['geolocation','notifications','camera'].map(n=>navigator.permissions.query({name:n}).then(x=>x.state).catch(()=>'n/a'))).then(a=>a.join(',')):'n/a'",
        );
        const geo = await p.evaluate(
          "new Promise(r=>navigator.geolocation.getCurrentPosition(()=>r('granted'),e=>r('denied '+e.code),{timeout:4000}))",
        );
        ok("permissions: geolocation denied", /^denied/.test(geo), geo + " | " + perm);
        // chrome.webview exists (WebView2 injects it) and postMessage does not throw, so prove it end to end: the page posts
        // Chilli's own "set window title" command; if it reached Chilli's handler the window title would change. Host objects: refused.
        const winTitle = () =>
          cp
            .spawnSync(
              "powershell",
              [
                "-NoProfile",
                "-Command",
                `(Get-CimInstance Win32_Process -Filter "Name='Chilli.exe'" | ? { $_.ExecutablePath -ieq '${exe}' -and $_.CommandLine -notmatch '--daemon' } | % { (Get-Process -Id $_.ProcessId).MainWindowTitle })`,
              ],
              { windowsHide: true, encoding: "utf8" },
            )
            .stdout.trim();
        const t0 = winTitle();
        const bridge = await p.evaluate(
          "(async()=>{const w=window.chrome&&window.chrome.webview;if(!w)return 'no chrome.webview';let post;try{w.postMessage('J{\"t\":\"title\",\"text\":\"PWNED-B6\"}');w.postMessage('{\"t\":\"title\",\"text\":\"PWNED-B6\"}');post='posted'}catch(e){post='refused: '+e.message}let ho;try{const x=await Promise.race([w.hostObjects.chilli,new Promise(r=>setTimeout(()=>r(null),1500))]);ho=x?'object':'none'}catch(e){ho='refused: '+e.message}return 'post '+post+' | hostObjects '+ho})()",
        );
        await sleep(800);
        const t1 = winTitle();
        ok(
          "no bridge: a post from the page never reaches Chilli (title unchanged), no host objects",
          !/PWNED/.test(t1) && !/hostObjects object/.test(bridge),
          bridge + " | title before " + JSON.stringify(t0) + " after " + JSON.stringify(t1),
        );
        // URL bar refusals (raw input)
        for (const [u, why] of [
          ["http://localhost@evil.com/", /user name or password/],
          ["http://2130706433/", /non-canonical/],
          ["http://192.168.1.1/", /LAN address/],
          ["javascript:alert(1)", /not allowed/],
        ]) {
          await c.evaluate("Preview.go(" + JSON.stringify(u) + ");true");
          await sleep(250);
          const m = await c.evaluate("(document.querySelector('.pvmsg')||{}).textContent||''");
          ok("URL bar refuses " + u, why.test(m), m);
        }
        // cookie isolation: a cookie set for the same origin in Chilli's own (default) profile is not visible in the preview, and back
        await c.send("Network.setCookie", { name: "mainprofile", value: "secret", url: site + "/" });
        await p.evaluate("location.reload();1");
        await sleep(1500);
        const p2 = await previewTarget();
        const ck = await p2.evaluate("document.cookie");
        ok(
          "isolation: main-profile cookie for the same origin is not visible in the preview",
          !/mainprofile/.test(ck),
          "preview document.cookie=" + JSON.stringify(ck),
        );
        await p2.evaluate("location.href='/set-cookie';1");
        await sleep(1200);
        const p3 = await previewTarget();
        ok("isolation: preview cookie set", /pv=preview-side/.test(await p3.evaluate("document.cookie")));
        const mainCk = await c.send("Network.getCookies", { urls: [site + "/"] });
        ok(
          "isolation: the preview's cookie is not in Chilli's own profile",
          !mainCk.cookies.some(x => x.name === "pv"),
          mainCk.cookies.map(x => x.name).join(","),
        );
        await p3.evaluate("localStorage.setItem('pvls','1');1");
        await c.send("Network.deleteCookies", { name: "mainprofile", url: site + "/" });
        p.close();
        p2.close();
        p3.close();
      }

      // agent on (in the UI this needs the user's confirm; the test sends the confirmed message)
      await c.evaluate(`Preview.go('${site}/');J({t:'preview',op:'agent',sid:active.id,on:true});true`);
      await sleep(2500);
      s = await st();
      ok(
        "agent ON: indicator visible",
        await c.evaluate("!document.querySelector('.pvag').hidden&&document.querySelector('.pvag').textContent"),
      );
      r = await agent.call(profile, { t: "preview.state" });
      ok("agent ON: state", r.ok && r.url.startsWith(site), { url: r.url, engine: r.engine, viewport: r.viewport });
      r = await agent.call(profile, { t: "preview.reload" });
      ok("agent: reload", r.ok, r);
      await sleep(1500);
      r = await agent.call(profile, { t: "preview.console", since: 0, limit: 50 });
      ok("agent: console entries", r.ok && r.entries.some(e => /boom from test page/.test(e.text)), {
        n: r.entries && r.entries.length,
        last: r.last,
      });
      r = await agent.call(profile, { t: "preview.network", since: 0, limit: 50 });
      ok(
        "agent: network entries, no secrets",
        r.ok && r.entries.some(e => /\/missing/.test(e.url)) && !JSON.stringify(r).includes("SECRET123"),
        { n: r.entries && r.entries.length },
      );
      r = await agent.call(profile, { t: "preview.text" });
      ok(
        "agent: text snapshot (accessibility tree, no script)",
        r.ok && /Chilli preview test page/.test(r.text) && r.chars <= 204800,
        (r.text || "").slice(0, 160),
      );
      r = await agent.call(profile, { t: "preview.eval", expr: "1+1" });
      ok("agent: no script in a tab of the user", r.ok === false && r.code === "disabled", r);
      r = await agent.call(profile, { t: "preview.open", url: "https://example.com/" });
      ok("agent: open refuses a non-local URL", r.ok === false && r.code === "disabled" && /websites/.test(r.error), r);
      {
        // Claude opens / reads files only from folders the user opened in the preview
        const folder = path.join(process.env.TEMP, "chilli-test-preview"),
          dA = path.join(folder, "a"),
          dB = path.join(folder, "b");
        fs.mkdirSync(dA, { recursive: true });
        fs.mkdirSync(dB, { recursive: true });
        const fu = p => "file:///" + p.replace(/\\/g, "/");
        fs.writeFileSync(path.join(dA, "one.html"), "<title>Demo one</title><p>Demo page one</p>");
        fs.writeFileSync(path.join(dA, "two.html"), "<title>Demo two</title><p>Demo page two</p>");
        fs.writeFileSync(
          path.join(dB, "other.html"),
          "<title>Demo other</title><p>Demo OTHER FOLDER SECRET</p><script>console.log('Demo OTHER CONSOLE SECRET')</script>",
        );
        fs.writeFileSync(
          path.join(dA, "jump.html"),
          '<meta http-equiv="refresh" content="0;url=' + fu(path.join(dB, "other.html")) + '"><p>jumping</p>',
        );
        r = await agent.call(profile, { t: "preview.open", url: fu(path.join(dA, "one.html")) });
        ok(
          "file in a folder the user never opened is refused",
          r.ok === false && /folder you opened/.test(r.error || ""),
          r,
        );
        await c.evaluate("Preview.go(" + JSON.stringify(fu(path.join(dA, "one.html"))) + ");true");
        await until(c, "Preview.url().endsWith('one.html')", 10000);
        await sleep(800);
        r = await agent.call(profile, { t: "preview.open", url: fu(path.join(dA, "two.html")) });
        ok(
          "after the user opened a page there, another file in that folder opens",
          r.ok === true && /two\.html$/.test(r.url),
          r,
        );
        r = await agent.call(profile, { t: "preview.text" });
        ok("and can be read", r.ok && /Demo page two/.test(r.text), (r.text || r.error || "").slice(0, 80));
        r = await agent.call(profile, { t: "preview.open", url: fu(path.join(dB, "other.html")) });
        ok("a file in another folder is still refused", r.ok === false && /folder you opened/.test(r.error || ""), r);
        await c.evaluate("Preview.go(" + JSON.stringify(fu(path.join(dA, "jump.html"))) + ");true");
        await sleep(3000);
        r = await agent.call(profile, { t: "preview.text" });
        ok(
          "a page that moved the preview to another folder cannot be read",
          r.ok === false && /may not read/.test(r.error || "") && !JSON.stringify(r).includes("SECRET"),
          r,
        );
        r = await agent.call(profile, { t: "preview.screenshot", width: 400 });
        ok("nor screenshotted", r.ok === false, r);
        r = await agent.call(profile, { t: "preview.state" });
        ok(
          "state hides that page's address and title",
          r.ok && r.readable === false && !/other\.html|Demo other/.test(JSON.stringify(r)),
          { url: r.url, title: r.title, readable: r.readable },
        );
        await c.evaluate(`Preview.go('${site}/');true`);
        await until(c, "Preview.url().startsWith('" + site + "/')", 10000);
        await sleep(1500);
        r = await agent.call(profile, { t: "preview.state" });
        ok("localhost readable again", r.ok && r.readable === true && r.url.startsWith(site), { url: r.url });
        await c.evaluate("Preview.panel(true);true");
        await sleep(1200);
        const ownerRows = await c.evaluate(
          "[...document.querySelectorAll('.pvlist .pvrow')].map(e=>e.textContent).join('\\n')",
        );
        await c.evaluate("Preview.panel(false);true");
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        ok(
          "console history from the unreadable page is hidden (the user's panel has it)",
          r.ok &&
            /OTHER CONSOLE SECRET/.test(ownerRows) &&
            !JSON.stringify(r).includes("OTHER CONSOLE SECRET") &&
            !/other\.html/.test(JSON.stringify(r)),
          { n: r.entries && r.entries.length, ownerPanelHasIt: /OTHER CONSOLE SECRET/.test(ownerRows) },
        );
        r = await agent.call(profile, { t: "preview.network", since: 0, limit: 500 });
        ok(
          "network history from the unreadable page is hidden",
          r.ok && !/other\.html|chilli-feat-l5/.test(JSON.stringify(r)),
          { n: r.entries && r.entries.length },
        );

        // Entries are tagged with the page that made them. A: unreadable page (another folder, reached by
        // a meta refresh) fires slow requests (some end after the user moved on), a keepalive fetch on pagehide and console
        // lines; B: readable page. C: readable localhost iframe inside an unreadable top page. D/E: readable top + readable
        // iframe, plain and behind a local redirect (positive controls: Claude still sees those).
        const S = JSON.stringify(site);
        fs.writeFileSync(
          path.join(dB, "race.html"),
          `<title>race A</title><p>race A</p><script>const S=${S};console.log("RACEA console early");
for(let i=0;i<3;i++)fetch(S+"/slowrace?ms=2500&mark=RACEA"+i,{mode:"no-cors"}).catch(()=>{});
fetch(S+"/missing?mark=RACEA404",{mode:"no-cors"}).catch(()=>{});
addEventListener("pagehide",()=>{console.log("RACEA console pagehide");try{fetch(S+"/slowrace?ms=2500&mark=RACEAkeep",{keepalive:true,mode:"no-cors"})}catch(e){}});
setTimeout(()=>console.log("RACEA console late"),1500);</script>`,
        );
        fs.writeFileSync(
          path.join(dA, "jumprace.html"),
          '<meta http-equiv="refresh" content="0;url=' + fu(path.join(dB, "race.html")) + '"><p>jumping</p>',
        );
        fs.writeFileSync(
          path.join(dA, "bpage.html"),
          `<title>race B</title><p>race B</p><script>console.log("RACEB console");fetch(${S}+"/missing?mark=RACEB",{mode:"no-cors"}).catch(()=>{});</script>`,
        );
        fs.writeFileSync(
          path.join(dB, "frametop.html"),
          `<title>frame top C</title><p>unreadable top</p><script>console.log("RACEC top console")</script><iframe src=${JSON.stringify(site + "/iframe?mark=RACEC")}></iframe>`,
        );
        fs.writeFileSync(
          path.join(dA, "jumpframe.html"),
          '<meta http-equiv="refresh" content="0;url=' + fu(path.join(dB, "frametop.html")) + '"><p>jumping</p>',
        );
        const hidden = (res, re) => res.ok && !re.test(JSON.stringify(res));
        await c.evaluate("Preview.go(" + JSON.stringify(fu(path.join(dA, "jumprace.html"))) + ");true");
        await until(c, "Preview.url().endsWith('race.html')", 10000);
        await sleep(700);
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        ok("on the unreadable race page reads are refused", r.ok === false && /may not read/.test(r.error || ""), r);
        r = await agent.call(profile, { t: "preview.open", url: fu(path.join(dA, "bpage.html")) }); // Claude moves the preview on while A's requests are open
        ok(
          "opens the readable page B while A's slow requests are still open",
          r.ok === true && /bpage\.html$/.test(r.url || ""),
          r,
        );
        await sleep(3500); // A's slow requests (2.5 s) and keepalive end now, under B
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        const rc1 = r;
        ok("console has nothing from A (early, late, pagehide)", hidden(r, /RACEA/), {
          n: r.entries && r.entries.length,
        });
        r = await agent.call(profile, { t: "preview.network", since: 0, limit: 500 });
        const rn1 = r;
        ok(
          "network has nothing from A (slow fetches ending under B, keepalive, 404)",
          hidden(r, /RACEA|chilli-feat-l5/),
          { n: r.entries && r.entries.length },
        );
        const again = await agent.call(profile, { t: "preview.reload" });
        await sleep(1500); // B's first load was made while leaving A (hidden); a reload of B is Claude's
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        ok(
          "positive control, B's own console after a reload",
          r.ok && /RACEB console/.test(JSON.stringify(r)) && !/RACEA/.test(JSON.stringify(r)),
          { n: r.entries && r.entries.length, again, last: r.entries && r.entries.slice(-2), error: r.error },
        );
        r = await agent.call(profile, { t: "preview.network", since: 0, limit: 500 });
        ok(
          "positive control, B's own 404",
          r.ok && /mark=RACEB/.test(JSON.stringify(r)) && !/RACEA/.test(JSON.stringify(r)),
          { n: r.entries && r.entries.length },
        );
        // C: readable localhost iframe inside an unreadable top page
        await c.evaluate("Preview.go(" + JSON.stringify(fu(path.join(dA, "jumpframe.html"))) + ");true");
        const atTop = await until(c, "Preview.url().endsWith('frametop.html')", 10000);
        await sleep(2500);
        ok("user: the unreadable top page with the localhost iframe is shown", !!atTop, (await st()).url);
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        ok("refused while it is shown", r.ok === false, r.error);
        await c.evaluate("Preview.panel(true);true");
        await sleep(1200);
        const ocTop = await c.evaluate(
          "[...document.querySelectorAll('.pvlist .pvrow')].map(e=>e.textContent).join('\\n')",
        );
        await c.evaluate("Preview.panel(false);true");
        console.log(
          "info: user panel on the top page: " +
            JSON.stringify((ocTop.match(/RACEC[^\n]{0,40}/g) || []).slice(0, 6)) +
            " rows " +
            ocTop.split("\n").length,
        );
        r = await agent.call(profile, { t: "preview.open", url: site + "/iframe-host?mark=RACED" });
        ok("opens a readable top page with a readable iframe", r.ok === true, r);
        await sleep(1200);
        r = await agent.call(profile, { t: "preview.reload" });
        await sleep(2000);
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        const rc2 = r;
        ok("nothing from the readable iframe that sat in the unreadable top page (console)", hidden(r, /RACEC/), {
          n: r.entries && r.entries.length,
        });
        ok(
          "positive control, readable top + readable iframe console",
          r.ok && /RACED frame console/.test(JSON.stringify(r)),
          (JSON.stringify(r).match(/RACE\w+ frame console/g) || []).join(","),
        );
        r = await agent.call(profile, { t: "preview.network", since: 0, limit: 500 });
        const rn2 = r;
        ok("nothing from that iframe (network)", hidden(r, /RACEC|frametop/), {
          n: r.entries && r.entries.length,
        });
        ok("positive control, readable iframe's 404", r.ok && /mark=RACED/.test(JSON.stringify(r)), "");
        // E: a readable redirect chain still works
        r = await agent.call(profile, {
          t: "preview.open",
          url: site + "/redir?to=" + encodeURIComponent("/iframe-host?mark=RACEE"),
        });
        await sleep(1200);
        ok("readable redirect chain opens", r.ok === true && /iframe-host/.test(r.url || ""), r);
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        ok(
          "positive control, console after a readable redirect",
          r.ok && /RACEE frame console/.test(JSON.stringify(r)) && !/RACEA|RACEC/.test(JSON.stringify(r)),
          "",
        );
        // the user's panel shows everything
        await c.evaluate("Preview.panel(true);true");
        await sleep(1500);
        const oc = await c.evaluate(
          "[...document.querySelectorAll('.pvlist .pvrow')].map(e=>e.textContent).join('\\n')",
        );
        await c.evaluate("document.querySelectorAll('.pvtab')[1].click();true");
        await sleep(400);
        const onet = await c.evaluate(
          "[...document.querySelectorAll('.pvlist .pvrow')].map(e=>e.textContent).join('\\n')",
        );
        await c.evaluate("document.querySelectorAll('.pvtab')[0].click();true");
        await c.evaluate("Preview.panel(false);true");
        // (the localhost iframe in a file:// top page is cross-site, i.e. an out-of-process frame: the preview's CDP session
        // does not attach to it, so neither the user's panel nor Claude gets its own console/requests; logged below)
        ok(
          "user panel: has A's console lines and C's top page line",
          /RACEA console/.test(oc) && /RACEC top console/.test(oc),
          { A: (oc.match(/RACEA console \w+/g) || []).join(","), Ctop: /RACEC top console/.test(oc) },
        );
        ok("user panel: has A's requests (incl. the ones that ended under B)", /mark=RACEA/.test(onet), {
          A: (onet.match(/mark=RACEA\w*/g) || []).join(","),
        });
        console.log(
          "info: out-of-process iframe C in the user's panel: console " +
            /RACEC frame console/.test(oc) +
            ", requests " +
            /mark=RACEC/.test(onet),
        );
        // F: same-process ancestry case: a readable file iframe (user folder dB\sub) inside an UNREADABLE file top page (dB)
        const dS = path.join(dB, "sub");
        fs.mkdirSync(dS, { recursive: true });
        fs.writeFileSync(path.join(dS, "x.html"), "<title>sub x</title><p>user opened</p>");
        fs.writeFileSync(
          path.join(dS, "f.html"),
          `<title>sub f</title><p>readable iframe</p><script>console.log("RACEF frame console");fetch(${S}+"/slowrace?ms=2500&mark=RACEF",{mode:"no-cors"}).catch(()=>{});</script>`,
        );
        fs.writeFileSync(
          path.join(dB, "top2.html"),
          `<title>top2</title><p>unreadable top</p><iframe src="sub/f.html"></iframe>`,
        );
        fs.writeFileSync(
          path.join(dS, "jump2.html"),
          '<meta http-equiv="refresh" content="0;url=' + fu(path.join(dB, "top2.html")) + '"><p>jumping</p>',
        );
        await c.evaluate("Preview.go(" + JSON.stringify(fu(path.join(dS, "x.html"))) + ");true");
        await until(c, "Preview.url().endsWith('x.html')", 10000);
        await sleep(500);
        await c.evaluate("Preview.go(" + JSON.stringify(fu(path.join(dS, "jump2.html"))) + ");true");
        await until(c, "Preview.url().endsWith('top2.html')", 10000);
        await sleep(700);
        r = await agent.call(profile, { t: "preview.open", url: fu(path.join(dA, "one.html")) });
        await sleep(3500); // same (file) process: the iframe's slow fetch ends (cancelled) under the readable page
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        const fc = r;
        r = await agent.call(profile, { t: "preview.network", since: 0, limit: 500 });
        const fnw = r;
        await c.evaluate("Preview.panel(true);true");
        await sleep(1200);
        const ocF = await c.evaluate(
          "[...document.querySelectorAll('.pvlist .pvrow')].map(e=>e.textContent).join('\\n')",
        );
        await c.evaluate("document.querySelectorAll('.pvtab')[1].click();true");
        await sleep(400);
        const onF = await c.evaluate(
          "[...document.querySelectorAll('.pvlist .pvrow')].map(e=>e.textContent).join('\\n')",
        );
        await c.evaluate("document.querySelectorAll('.pvtab')[0].click();true");
        await c.evaluate("Preview.panel(false);true");
        ok(
          "F user panel: the same-process iframe's console line and slow request are there",
          /RACEF frame console/.test(ocF) && /mark=RACEF/.test(onF),
          { console: /RACEF frame console/.test(ocF), net: /mark=RACEF/.test(onF) },
        );
        ok(
          "F agent: nothing from the readable iframe of the unreadable top page",
          hidden(fc, /RACEF/) && hidden(fnw, /RACEF|top2/),
          { c: (fc.entries || []).length, n: (fnw.entries || []).length },
        );
        // G: cold start: a new pane opened by Claude shows its first page's history with no reload (capture is on first)
        await c.evaluate("closeFile(PVP);true");
        await sleep(2500);
        r = await agent.call(profile, { t: "preview.open", url: site + "/" });
        await sleep(2500);
        r = await agent.call(profile, { t: "preview.console", since: 0, limit: 1000 });
        ok(
          "G agent: a fresh pane's first page history is visible without a reload",
          r.ok && /boom from test page/.test(JSON.stringify(r)),
          { n: r.entries && r.entries.length },
        );
        await c.evaluate(`Preview.go('${site}/');true`);
        await until(c, "Preview.url()==='" + site + "/'", 10000);
        await sleep(1500); // back to the test page for the checks below
        console.log(
          "info: A's slow requests listed in the user's panel (ended after B loaded): " +
            (onet.match(/slowrace[^\n]*RACEA\w*/g) || []).length +
            "; agent console n=" +
            (rc1.entries || []).length +
            "/" +
            (rc2.entries || []).length +
            ", network n=" +
            (rn1.entries || []).length +
            "/" +
            (rn2.entries || []).length,
        );
      }
      const pngW = f => {
        const b = fs.readFileSync(f);
        return b.readUInt32BE(16);
      };
      r = await agent.call(profile, { t: "preview.screenshot", width: 400 });
      ok("agent: screenshot at 400", r.ok && fs.existsSync(r.path) && pngW(r.path) === 400, r);
      if (r.ok && shots) fs.copyFileSync(r.path, path.join(shots, "agent-shot-400.png"));
      r = await agent.call(profile, { t: "preview.screenshot", width: 1440, fullPage: true });
      ok("agent: full-page screenshot at 1440", r.ok && fs.existsSync(r.path) && pngW(r.path) === 1440, r);
      if (r.ok && shots) fs.copyFileSync(r.path, path.join(shots, "agent-shot-1440-full.png"));
      if (r.ok) {
        const acl = cp.spawnSync("icacls", [path.dirname(r.path)], { windowsHide: true, encoding: "utf8" }).stdout;
        ok(
          "agent: screenshot folder is owner-only (no inherited entries)",
          !/\(I\)/.test(acl) && !/Users|Everyone|Authenticated/i.test(acl.replace(/^.*?\s/, "")),
          acl.split(/\r?\n/).slice(0, 3).join(" ; "),
        );
      }
      const audit = fs.readFileSync(
        path.join(root, ".test-profile", profile, "local", "logs", "preview-agent.log"),
        "utf8",
      );
      ok(
        "agent: audit log has one line per call, no URLs or content",
        /preview\.state ok/.test(audit) && /refused \(switch off\)/.test(audit) && !/http|SECRET|boom/.test(audit),
        audit.trim().split(/\r?\n/).slice(-3).join(" ; "),
      );

      // hidden -> suspended; shown -> resumed
      await c.evaluate(`openFile(${JSON.stringify(path.join(root, "README.md"))});true`);
      await sleep(2500);
      r = await agent.call(profile, { t: "preview.state" });
      ok("hidden: preview hidden and suspended", r.ok && r.shown === false && r.suspended === true, {
        shown: r.shown,
        suspended: r.suspended,
      });
      await c.evaluate("selectFile(PVP);true");
      await sleep(1200);
      r = await agent.call(profile, { t: "preview.state" });
      ok("shown again: resumed", r.ok && r.shown === true && r.suspended === false, {
        shown: r.shown,
        suspended: r.suspended,
      });
      await c.evaluate(`closeFile(${JSON.stringify(path.join(root, "README.md"))});true`);

      // overlay: the palette hides the native control, closing it shows it again
      await c.evaluate("openPalette();true");
      await sleep(500);
      r = await agent.call(profile, { t: "preview.state" });
      ok("overlay: palette hides the preview", r.shown === false, r.shown);
      await c.evaluate("closeOverlays();true");
      await sleep(500);
      r = await agent.call(profile, { t: "preview.state" });
      ok("overlay: closed palette shows it again", r.shown === true, r.shown);

      // device presets (viewport width inside the page, no script injected by Chilli); separate engine: read through the agent text snapshot
      for (const [k, w] of [
        ["phone", 400],
        ["tablet", 820],
        ["desktop", 1440],
      ]) {
        await c.evaluate(`(()=>{Preview.size('${k}');return true})()`);
        await sleep(900);
        await agent.call(profile, { t: "preview.reload" });
        await sleep(400);
        const tx = (await agent.call(profile, { t: "preview.text" })).text || "";
        const iw = +((/Viewport width: (\d+)/.exec(tx) || [])[1] || 0);
        // a pane narrower than a quarter of the width (WebView2's 25% zoom floor) says "shown at N": then N is what must hold
        const info = await c.evaluate("(document.querySelector('.pvinfo')||{}).textContent||''");
        const sa = /shown at (\d+)/.exec(info);
        const want = sa ? +sa[1] : w;
        ok(
          "preset " + k + ": page lays out at " + want + " px" + (sa ? " (pane too narrow for " + w + ", stated)" : ""),
          Math.abs(iw - want) <= (sa ? 8 : Math.max(2, Math.ceil(100 / (+(/(\d+)%/.exec(info) || [])[1] || 100)))),
          iw + " | " + info,
        ); // at most one device pixel: at 27% that is 4 CSS px
        if (k === "phone") wshot("1400-preset-400.png");
        if (k === "desktop") wshot("1400-preset-1440-scaled.png");
      }
      await c.evaluate("(()=>{Preview.size('fit');return true})()");
      await sleep(600);
      wshot("1400-preview-fit.png");
      // chip: a localhost URL printed in a terminal (never opens anything by itself)
      await c.evaluate("closeFile(PVP);scanFiles(active,'\\x1b[32m  ➜  Local:   " + site + "/\\x1b[0m\\r\\n');true");
      await sleep(1200);
      const chip = await c.evaluate(
        "(()=>{const e=document.getElementById('cPv');return e&&!e.classList.contains('none')?e.textContent:''})()",
      );
      ok(
        "chip: the address of a running server is shown, nothing opened",
        chip.includes(site.replace("http://", "")) && !(await c.evaluate("Preview.isOpen()")),
        chip,
      );
      wshot("1400-chip.png");
      await c.evaluate("J({t:'preview',op:'agent',sid:active.id,on:false});true");
      await sleep(300);
      r = await agent.call(profile, { t: "preview.state" }).catch(e => ({ ok: false, error: e.message }));
      ok("agent OFF again: refused", r.ok === false, r);
    }

    if (phase === "narrow") {
      await c.evaluate(`openPreview('${site}/');true`);
      await until(c, "Preview.url().startsWith('" + site + "/')", 15000);
      await sleep(2000);
      const vw = await c.evaluate(
        "JSON.stringify({w:innerWidth,narrow:document.getElementById('body').classList.contains('narrow'),view:getComputedStyle(document.getElementById('view')).position})",
      );
      ok("narrow (~400 px): the preview takes the viewer overlay", /"narrow":true/.test(vw) && /absolute/.test(vw), vw);
      const r = await agent.call(profile, { t: "preview.state" }).catch(e => ({ ok: false, error: e.message }));
      wshot("400-preview.png");
      await c.evaluate("Preview.panel(true);true");
      await sleep(1500);
      wshot("400-preview-console.png");
      await c.evaluate("Preview.panel(false);closeFile(PVP);true");
    }
  } catch (e) {
    ok("driver error: " + e.message, false);
  } finally {
    c.close();
  }
  console.log(n - fail + "/" + n + " passed (" + phase + ")");
  if (shots)
    fs.appendFileSync(
      path.join(shots, "smoke-output.txt"),
      "== phase " +
        phase +
        " engine " +
        engine +
        " " +
        new Date().toISOString() +
        "\n" +
        out.join("\n") +
        "\n" +
        (n - fail) +
        "/" +
        n +
        " passed\n",
    );
  process.exit(fail ? 1 : 0);
})();
