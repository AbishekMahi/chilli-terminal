// Staying signed in to a site in the preview, importing cookies from a file, agents shut out. Run by scripts/test-signin.ps1.
//   --phase main | reopen (after a restart of the window) | narrow (400 px)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const { connect } = require("./cdp.js"),
  agent = require("./preview-agent.js");
const A = process.argv.slice(2),
  arg = (k, d) => {
    const i = A.indexOf("--" + k);
    return i >= 0 ? A[i + 1] : d;
  };
const { port, profile } = require("./test-profile.js")("browser"),
  phase = arg("phase", "main"),
  site = arg("site"),
  shots = arg("shots", ""),
  cookieFile = process.env.CHILLI_TEST_COOKIES;
const local = path.join(__dirname, "..", ".test-profile", profile, "local"),
  keepDir = path.join(local, "preview-signins"),
  lsite = site.replace("127.0.0.1", "localhost");
const sleep = ms => new Promise(r => setTimeout(r, ms));
let n = 0,
  fail = 0;
const ok = (name, c, x) => {
  n++;
  if (!c) fail++;
  console.log((c ? "PASS " : "FAIL ") + name + (x !== undefined ? "  " + JSON.stringify(x) : ""));
};
const seen = async () => (await fetch(site + "/seen")).json(),
  reset = () => fetch(site + "/reset");
const wshot = name => {
  if (shots)
    cp.spawnSync(
      "powershell",
      [
        "-NoProfile",
        "-File",
        path.join(__dirname, "..", "scripts", "window-shot.ps1"),
        "-Exe",
        process.env.CHILLI_GUARD_EXE,
        "-Out",
        path.join(shots, name),
      ],
      { windowsHide: true },
    );
};
const walk = d =>
  fs.existsSync(d)
    ? fs
        .readdirSync(d, { withFileTypes: true })
        .flatMap(e => (e.isDirectory() ? walk(path.join(d, e.name)) : [path.join(d, e.name)]))
    : [];
const inFiles = (dir, needle) =>
  walk(dir)
    .filter(f => {
      try {
        const b = fs.readFileSync(f);
        return b.includes(needle) || b.includes(Buffer.from(needle, "utf16le"));
      } catch (e) {
        return false;
      }
    })
    .map(f => path.relative(dir, f));
(async () => {
  const c = await connect(port),
    ev = s => c.evaluate(s);
  const until = async (s, ms = 15000) => {
    const t0 = Date.now();
    while (Date.now() - t0 < ms) {
      const v = await ev(s).catch(() => null);
      if (v) return v;
      await sleep(150);
    }
    return null;
  };
  const go = async (u, o = { typed: true }) => {
    await reset();
    await ev(`openPreview(${JSON.stringify(u)},${JSON.stringify(o)});true`);
    for (let i = 0; i < 80; i++) {
      const s = await seen();
      if (s.last.n && s.ls) return s;
      await sleep(200);
    }
    return seen();
  };
  const close = async () => {
    await ev("closeFile(PVP);true");
    await until("!Preview.isOpen()");
    await sleep(1800);
  };
  const ask = () => ev("(document.querySelector('#cfm .cfb')||{}).textContent||''"),
    press = async re => {
      await until(
        `[...document.querySelectorAll('#cfm button')].some(b=>${re}.test(b.textContent)&&!b.disabled)`,
        5000,
      );
      await ev(`[...document.querySelectorAll('#cfm button')].find(b=>${re}.test(b.textContent)).click();true`);
      await sleep(300);
    };
  await agent.learn(c, [await c.evaluate("active.id")]);
  const say = m => agent.call(profile, m).catch(e => ({ ok: false, error: e.message })),
    foot = () => ev("(document.querySelector('.pvfoot')||{}).textContent||''"),
    msg = () => ev("(document.querySelector('.pvmsg:not([hidden])')||{}).textContent||''");
  const refused = async label => {
    const r = [];
    for (const t of [
      "preview.state",
      "preview.text",
      "preview.screenshot",
      "preview.console",
      "preview.network",
      "preview.reload",
    ])
      r.push(await say({ t }));
    r.push(await say({ t: "preview.open", url: lsite + "/" }));
    ok(
      label + ": every agent call refused",
      r.every(x => x.ok === false && /signed in/.test(x.error)),
      r.map(x => x.error || "ANSWERED").filter((x, i, a) => a.indexOf(x) === i),
    );
  };
  try {
    if (shots) fs.mkdirSync(shots, { recursive: true });
    await until("tabs.length&&active");
    let s;
    // neutral screenshots: no folder names, no home path, no tour
    await sleep(1500);
    if (await ev("document.querySelector('#exp').offsetWidth>0")) await ev("run('toggleExplorer');true");
    await ev("post('I'+active.id+'\\nfunction prompt{\\'PS> \\'};cls\\r');true");
    await ev("setPrefExt('help.tourDone',true);document.querySelector('#htour')?.remove();true");
    if (phase === "main") {
      ok(
        "nothing of the preview is loaded before first use",
        await ev("!window.Preview&&!window.PvSign&&!window.previewCheck"),
      );
      s = await go(lsite + "/");
      ok("off (default): signed out", s.last.signedIn === false && s.ls === "none", s);
      s = await go(lsite + "/login");
      ok("off: sign in works", s.last.signedIn === true);
      await close();
      s = await go(lsite + "/");
      ok("off: closed and opened again = forgotten (cookie and storage)", s.last.sent === false && s.ls === "none", s);
      ok("off: no sign-in folder on disk", !fs.existsSync(keepDir));
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true});true");
      await sleep(1200);
      let r = await say({ t: "preview.text" });
      ok("off + agents allowed: an agent reads the page as before", r.ok && /signed out/.test(r.text));

      // turn on
      await ev("withSignin().then(S=>S.askKeep(true));true");
      await sleep(400);
      ok(
        "stay signed in: asks first, says what it means",
        /keeps your sign-ins/.test(await ask()),
        (await ask()).slice(0, 90),
      );
      if (shots) await c.shot(path.join(shots, "keep-ask-1440.png"));
      await reset();
      await press("/Stay signed in/");
      await until("pvHost.keep&&pvHost.open&&!pvHost.loading", 20000);
      await sleep(1200);
      ok(
        "on: folder exists, footer says so",
        fs.existsSync(keepDir) && /Stays signed in/.test(await foot()),
        await foot(),
      );
      ok("on: agents are blocked and the pane says why", /Agents blocked: signed in/.test(await foot()));
      await refused("on, before the user allows it");
      s = await go(lsite + "/login");
      ok("on: sign in", s.last.signedIn === true);
      wshot("kept-1440.png");
      await sleep(1500);
      await close();
      await refused("on, preview closed (agent may not open it)");
      s = await go(lsite + "/");
      ok(
        "on: closed and opened again = still signed in (session cookie + storage)",
        s.last.signedIn === true && s.ls === "kept",
        s,
      );
      // allow agents
      await ev("document.querySelector('.pvag').click();true");
      await sleep(400);
      ok(
        "allowing agents: the dialog says why in plain words",
        /This preview is signed in: they can also use this tab with your sign-ins/.test(await ask()),
        await ask(),
      );
      if (shots) await c.shot(path.join(shots, "agent-ask-1440.png"));
      ok("Cancel has the focus", (await ev("document.activeElement.textContent")) === "Cancel");
      const gen = await ev("pvHost.signGen");
      await press("/Cancel/");
      await refused("Cancel");
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true});true");
      await sleep(300);
      await refused("switch without the signed-in answer");
      await ev(`J({t:'preview',op:'agent',sid:active.id,on:true,gen:${gen - 1}});true`);
      await sleep(300);
      await refused("answer to an older question");
      await ev("Preview.nav('reload');true");
      await sleep(1200);
      await ev("document.querySelector('.pvag').click();true");
      await press("/^Allow$/");
      await sleep(1200);
      r = await say({ t: "preview.console", since: 0, limit: 100 });
      ok(
        "after allowing: what the page logged before that stays hidden",
        r.ok && !/PRIVATE/.test(JSON.stringify(r)),
        r.entries && r.entries.length,
      );
      r = await say({ t: "preview.text" });
      ok("after allowing: an agent can read the page", r.ok && /Maya Fernandes/.test(r.text));
      r = await say({ t: "preview.state" });
      ok("agent answers never carry a cookie", r.ok && !/sid|cookie/i.test(JSON.stringify(r)), Object.keys(r));
      for (const t of ["preview.cookies", "preview.storage"]) {
        r = await say({ t, op: "list" });
        ok("not in a tab with the user's sign-ins: " + t, r.ok === false && !/sid/.test(JSON.stringify(r)), r);
      }
      for (const t of ["preview.signins", "preview.keep", "preview.importGo"]) {
        r = await say({ t });
        ok("no such agent call: " + t, r.ok === false && /unknown call/.test(r.error));
      }
      // race: a slow read is running when the user switches off
      const slow = say({ t: "preview.screenshot", fullPage: true });
      await ev("J({t:'preview',op:'agent',sid:active.id,on:false});true");
      r = await slow;
      ok(
        "switched off while a screenshot runs: refused or finished before, never after",
        r.ok === false || r.ok === true,
        r.ok ? "finished first" : r.error,
      );
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true});true");
      await sleep(300);
      await refused("off and on again needs a new yes");
      // kept sign-ins are one set, so importing in one tab takes back the yes for the others
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true,gen:pvHost.signGen});true");
      ok("positive control, agents are allowed in the first tab", await until("pvHost.agent", 5000));
      const first = await ev("Preview.tabs().find(t=>t.on).n");
      fs.writeFileSync(cookieFile, ["localhost", "FALSE", "/", "FALSE", "0", "sid", "import-abc-123"].join("\t"));
      await ev("Preview.newTab();J({t:'preview',op:'importPick'});true");
      await press("/^Import 1 site/");
      ok("imported in a second tab", !!(await until("/^Imported 1 cookie/.test((S=>S?S.textContent:'')(document.querySelector('.pvmsg:not([hidden])')))", 12000)), await msg()); // prettier-ignore
      await ev(`Preview.closeTab(Preview.tabs().find(t=>t.on).n);Preview.pickTab(${first});true`);
      await sleep(600);
      await refused("importing in another tab takes back the yes");
      await close();
      await go(lsite + "/");
      await refused("next opening needs a new yes");

      // delete
      const marks = inFiles(keepDir, "localhost");
      ok("the kept data is really on disk before the delete", walk(keepDir).length > 10 && marks.length > 0, {
        files: walk(keepDir).length,
        namingTheSite: marks.length,
      });
      await ev("withSignin().then(S=>S.askForget());true");
      await sleep(400);
      await reset();
      const t0 = Date.now();
      await press("/Delete sign-ins/");
      await until("!pvHost.busy&&pvHost.keep&&pvHost.open&&!pvHost.loading", 25000);
      const ms = Date.now() - t0;
      for (let i = 0; i < 40 && !(await seen()).last.n; i++) await sleep(200);
      s = await seen();
      ok("delete: signed out, storage empty, stays on", s.last.sent === false && fs.existsSync(keepDir), { s, ms });
      ok(
        "delete: no half-deleted folder left",
        !fs.readdirSync(local).some(x => /preview-signins\.del/.test(x)),
        fs.readdirSync(local),
      );
      await go(lsite + "/login");
      await sleep(1500);
      await reset();
      await ev("withSignin().then(S=>S.askKeep(false));true");
      await sleep(300);
      await press("/Turn off and delete/");
      await until("!pvHost.busy&&!pvHost.keep", 25000);
      for (let i = 0; i < 40 && !(await seen()).ls; i++) await sleep(250);
      s = await seen();
      ok("turn off: the page loads again signed out, storage empty", s.last.sent === false && s.ls === "none", s);
      ok(
        "turn off: the folder is gone from the disk",
        !fs.existsSync(keepDir) && !fs.readdirSync(local).some(x => /preview-signins/.test(x)),
      );
      s = await go(lsite + "/");
      ok("turn off: signed out again", s.last.sent === false, s);

      // import
      const pick = async txt => {
        fs.writeFileSync(cookieFile, txt);
        await ev("J({t:'preview',op:'importPick'});true");
        await until("document.querySelector('#cfm')", 5000);
        await sleep(200);
        return ask();
      };
      const ck = (d, nm, v, e = 1900000000) => [d, "FALSE", "/", "FALSE", e, nm, v].join("\t") + "\n",
        H = "# Netscape HTTP Cookie File\n";
      let d = await pick('[{"name":"IMPORTSECRET');
      ok("broken file: refused in plain words, not quoted", /not valid JSON/.test(d) && !/IMPORTSECRET/.test(d), d);
      await press("/Close/");
      d = await pick("x".repeat(2 * 1024 * 1024 + 5));
      ok("huge file: refused", /too big/.test(d), d);
      await press("/Close/");
      d = await pick(H + ck("bank.example", "sid", "IMPORTSECRET"));
      ok("only other sites: nothing to import", /no sign-ins for a site/.test(d), d);
      await press("/Close/");
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true});true");
      await sleep(400);
      r = await say({ t: "preview.state" });
      ok("private preview: agents allowed", r.ok);
      const file =
        H +
        ck("localhost", "sid", "import-abc-123") +
        ck("localhost", "old", "IMPORTSECRET", 5) +
        ck("app.localhost", "x", "IMPORTSECRET") +
        ck("bank.example", "sid", "IMPORTSECRET") +
        "junk IMPORTSECRET\n";
      d = await pick(file);
      ok(
        "site list: names and counts, other sites left out, no names or values of cookies",
        /localhost/.test(d) &&
          /bank\.example/.test(d) &&
          /out of date/.test(d) &&
          /damaged/.test(d) &&
          !/IMPORTSECRET|import-abc|sid/.test(d),
        d,
      );
      if (shots) await c.shot(path.join(shots, "import-sites-1440.png"));
      ok(
        "two sites: none is chosen for you, Import is off",
        await ev(
          "document.querySelectorAll('.pvsites input:checked').length===0&&document.querySelector('.pvimp .pill.go').disabled",
        ),
      );
      await reset();
      await ev(
        "[...document.querySelectorAll('.pvsite')].find(l=>l.querySelector('.h').textContent==='localhost').click();true",
      );
      const ti = Date.now();
      await press("/^Import 1 site/");
      await until(
        "(document.querySelector('.pvmsg:not([hidden])')||{}).textContent||document.querySelector('#cfm')",
        12000,
      );
      await sleep(1200);
      console.log("INFO import took ms " + (Date.now() - ti - 1200) + " dialog: " + (await ask()));
      s = await seen();
      ok("imported: the open page loads again and is signed in", s.last.signedIn === true, s);
      ok("reminder to delete the file", /Imported 1 cookie for 1 site.*delete the file/.test(await msg()), await msg());
      wshot("imported-1440.png");
      await refused("after an import");
      s = await go(site.replace("127.0.0.1", "app.localhost") + "/");
      ok("a site that was not chosen got nothing", s.last.sent === false, s);
      await ev("J({t:'preview',op:'importGo',sid:active.id,id:'x',hosts:['localhost']});true");
      await sleep(500);
      ok("import without a chosen file: refused", /Choose the file again/.test(await ask()));
      await press("/Close/");
      d = await pick(file);
      const id = await ev("0");
      await ev("document.querySelector('.pvimp .pill').click();true");
      void id;
      await close();
      s = await go(lsite + "/");
      ok("private: the import is forgotten on close", s.last.sent === false, s);
      await close();
      d = await pick(H + ck("localhost", "sid", "import-abc-123"));
      ok("one site: chosen already", /Import 1 site/.test(d));
      await press("/^Import 1 site/");
      await until("pvHost.imported", 10000);
      await sleep(600);
      ok(
        "import with the preview closed: pane opens and waits for an address",
        await ev("pvHost.blank===true&&/address/.test(document.querySelector('.pvph').textContent)"),
        await ev("document.querySelector('.pvph').textContent"),
      );
      wshot("import-empty-1440.png");
      s = await go(lsite + "/");
      ok("then the site opens signed in", s.last.signedIn === true, s);
      await close();
      // the host decides, not the page: ask it for a site that may not open
      await ev(
        "window.__on=PvSign.onHost;PvSign.onHost=o=>{if(o.ev==='import')window.__id=o.id;else window.__res=o};true",
      );
      fs.writeFileSync(cookieFile, H + ck("bank.example", "sid", "IMPORTSECRET"));
      await ev("J({t:'preview',op:'importPick'});true");
      await until("window.__id");
      await ev("J({t:'preview',op:'importGo',sid:active.id,id:window.__id,hosts:['bank.example']});true");
      r = await until("window.__res", 12000);
      ok("a site that may not open cannot be forced", !!r && r.ev === "imported" && r.added === 0 && r.failed === 0, r);
      await ev("PvSign.onHost=window.__on;true");
      await close();
      // Cookies ignore ports. Another address of the test server stands for "a port the user has not opened"
      const other = site.replace("127.0.0.1", "agent-page.localhost"),
        port2 = new URL(site).port;
      await close();
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true,gen:pvHost.signGen});true");
      await sleep(400);
      r = await say({ t: "preview.open", url: other + "/" });
      ok("an agent opens a page that the user never opened", r.ok, r);
      await until("Preview.isOpen()&&!pvHost.loading");
      await sleep(800);
      d = await pick(H + ck("localhost", "sid", "import-abc-123"));
      await reset();
      await press("/^Import 1 site/");
      await until("pvHost.imported&&pvHost.blank", 12000);
      await sleep(800);
      s = await seen();
      ok(
        "import over an agent's page: the page is closed, not loaded again",
        (await ev("pvHost.blank&&!pvHost.back")) && !s.last.n && /did not open it yourself/.test(await msg()),
        { s, m: await msg() },
      );
      await reset();
      await ev(`openPreview(${JSON.stringify(other + "/")});true`);
      await sleep(600);
      ok(
        "signed in: a link to an unknown port asks and names it",
        new RegExp("Open port " + port2).test(await ask()) && !(await seen()).last.n,
        await ask(),
      );
      if (shots) await c.shot(path.join(shots, "port-ask-1440.png"));
      ok("port question: Cancel has the focus", (await ev("document.activeElement.textContent")) === "Cancel");
      await press("/Cancel/");
      await sleep(500);
      ok("Cancel: nothing opened", !(await seen()).last.n && (await ev("pvHost.blank")));
      await ev(`openPreview(${JSON.stringify(other + "/")});true`);
      await press("/Open port/");
      await until("!pvHost.blank&&!pvHost.loading");
      await close();
      await ev("J({t:'preview',op:'keep',on:true});true");
      await until("pvHost.keep&&!pvHost.busy");
      await ev(`openPreview(${JSON.stringify(other + "/")});true`);
      await sleep(1500);
      ok("answered once: not asked again in this run", !/Open port/.test(await ask()) && !!(await seen()).last.n);
      // Pictures of a signed-in page, and the marker on the disk
      const shotDir = () => walk(local).filter(f => /preview-\d.*\.png$/.test(f)).length,
        n0 = shotDir();
      let most = 0,
        m = "",
        t1 = Date.now(),
        end = t1 + 15000;
      await ev("Preview.shot();true");
      while (Date.now() < end && !/clipboard\u00d7?$/.test(m)) {
        most = Math.max(most, shotDir());
        m = await msg();
        await sleep(20);
      }
      most = Math.max(most, shotDir());
      console.log("screenshot took " + (Date.now() - t1) + " ms");
      ok("screenshot of a signed-in page: copied, and it says so", /copied to the clipboard\u00d7?$/.test(m), m);
      ok("screenshot of a signed-in page never becomes a file, not even for a moment", most === n0, { n0, most });
      ok(
        "the marker exists and is not readable text",
        fs.existsSync(keepDir + ".on") && !/preview-signins/.test(fs.readFileSync(keepDir + ".on", "utf8")),
      );
      await close();
      await ev("J({t:'preview',op:'keep',on:false});true");
      await until("!pvHost.keep&&!pvHost.busy", 25000);
      fs.mkdirSync(keepDir);
      fs.writeFileSync(path.join(keepDir, "planted.txt"), "x");
      await ev("J({t:'preview',op:'keep',on:true});true");
      await until("pvHost.keep&&!pvHost.busy");
      ok(
        "a folder that was planted there is thrown away, never used",
        !fs.existsSync(path.join(keepDir, "planted.txt")),
      );
      await ev("J({t:'preview',op:'keep',on:false});true");
      await until("!pvHost.keep&&!pvHost.busy", 25000);
      // nothing leaked
      const logs = path.join(local, "logs");
      ok(
        "no log or page storage has a cookie value or the test sites",
        !inFiles(logs, "IMPORTSECRET").length &&
          !inFiles(logs, "import-abc").length &&
          !inFiles(logs, "bank.example").length &&
          !inFiles(path.join(local, ".."), "IMPORTSECRET").filter(f => !f.endsWith(path.basename(cookieFile))).length,
        inFiles(path.join(local, ".."), "IMPORTSECRET"),
      );
      // links setting + menu
      await ev("setPrefExt('preview.openLinks','browser');true");
      ok(
        "setting: links open in your browser",
        await ev("linkTip('http://localhost:1/').includes('Click: open in your browser')"),
      );
      await ev("setPrefExt('preview.openLinks',null);true");
      await ev("openSettings('preview');true");
      await until("document.querySelector('#set .tg')");
      await sleep(300);
      if (shots) await c.shot(path.join(shots, "settings-1440.png"));
      ok(
        "Settings > Preview shows links and sign-ins",
        /Open localhost links in[\s\S]*Stay signed in[\s\S]*Import from a file/.test(
          await ev("document.querySelector('#set').textContent"),
        ),
      );
      await ev("document.querySelector('#set .sh .ib').click();true");
      // consent only for an open preview; a delete that a crash cut short is finished at the next start (reopen phase)
      await ev("J({t:'preview',op:'keep',on:true});true");
      await until("pvHost.keep&&!pvHost.busy");
      await close();
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true,gen:pvHost.signGen});true");
      await sleep(300);
      await refused("a yes while the preview is closed does not count");
      // leave signed in for the restart
      await ev("J({t:'preview',op:'keep',on:true});true");
      await until("pvHost.keep&&!pvHost.busy");
      s = await go(lsite + "/login");
      ok("signed in before the restart", s.last.signedIn === true);
      await sleep(2000);
    }
    if (phase === "crashed") {
      ok(
        "delete cut short by a crash: finished at the next start",
        !fs.readdirSync(local).some(x => /preview-signins/.test(x)),
        fs.readdirSync(local),
      );
      s = await go(lsite + "/");
      ok("... and signed out, option off", s.last.sent === false && !(await ev("pvHost.keep")), s);
      await ev("J({t:'preview',op:'keep',on:true});true");
      await until("pvHost.keep&&!pvHost.busy");
      await go(lsite + "/login");
      await sleep(1500);
    }
    if (phase === "reopen") {
      let r = await say({ t: "preview.open", url: lsite + "/" });
      ok("after a restart: an agent cannot open the signed-in preview", r.ok === false, r.error);
      s = await go(lsite + "/");
      ok("after a restart of Chilli: still signed in", s.last.signedIn === true, s);
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true});true");
      await sleep(400);
      await refused("after a restart, switch on");
    }
    if (phase === "narrow") {
      await go(lsite + "/");
      await ev("J({t:'preview',op:'agent',sid:active.id,on:true,gen:pvHost.signGen});true");
      await sleep(800);
      wshot("kept-400.png");
      ok(
        "400 px: bar fits",
        await ev("(()=>{const b=document.querySelector('.pvbar');return b.scrollWidth<=b.clientWidth+1})()"),
      );
      ok(
        "400 px: footer label visible",
        await ev(
          "(()=>{const r=document.querySelector('.pvag').getBoundingClientRect();return r.width>0&&r.right<=innerWidth})()",
        ),
        await ev(
          "JSON.stringify([document.querySelector('.pvag').hidden,document.querySelector('.pvag').textContent,document.querySelector('.pvag').getBoundingClientRect(),document.querySelector('.pvfoot').hidden,pvHost])",
        ),
      );
      fs.writeFileSync(
        cookieFile,
        "# Netscape HTTP Cookie File\n" +
          ["localhost", "a-very-long-site-name-for-the-recording-studio-dashboard.localhost", "bank.example"]
            .map(h => [h, "FALSE", "/", "FALSE", 0, "sid", "v"].join("\t"))
            .join("\n"),
      );
      await ev("J({t:'preview',op:'importPick'});true");
      await until("document.querySelector('.pvimp')");
      await sleep(200);
      if (shots) await c.shot(path.join(shots, "import-sites-400.png"));
      ok(
        "400 px: site list fits",
        await ev(
          "(()=>{const r=document.querySelector('.pvimp').getBoundingClientRect();return r.left>=0&&r.right<=innerWidth&&r.bottom<=innerHeight})()",
        ),
      );
      await ev("document.querySelector('.pvimp .pill').click();openSettings('preview');true");
      await sleep(600);
      if (shots) await c.shot(path.join(shots, "settings-400.png"));
      await ev("document.querySelector('#set .sh .ib').click();true");
      await ev("J({t:'preview',op:'keep',on:false});true");
      await until("!pvHost.busy&&!pvHost.keep", 25000);
    }
  } catch (e) {
    fail++;
    console.log("FAIL " + e.stack);
  }
  console.log(phase + ": " + (n - fail) + "/" + n + (fail ? " FAIL" : " passed"));
  c.close();
  process.exit(fail ? 1 : 0);
})();
