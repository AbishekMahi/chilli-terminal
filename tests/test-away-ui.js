// "While you were away" and keep awake, with stand-in agents. Run by scripts/test-away.ps1.
"use strict";
const fs = require("fs"),
  path = require("path"),
  { connect } = require("./cdp.js"),
  { port } = require("./test-profile.js")("away");
const arg = (k, d) => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : d;
};
const FX = arg("fx"),
  SH = arg("shots"),
  sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log((c ? "PASS " : "FAIL ") + n + (!c && x !== undefined ? "  " + JSON.stringify(x) : ""));
};
const sysHeld = () =>
  require("child_process")
    .execFileSync(
      "powershell",
      [
        "-NoProfile",
        "-c",
        "$t=Add-Type -PassThru -Name P -Namespace W -MemberDefinition '[DllImport(\"powrprof.dll\")] public static extern uint CallNtPowerInformation(int l, IntPtr i, uint n, out uint s, uint z);'; $s=[uint32]0; [void]$t::CallNtPowerInformation(16,[IntPtr]::Zero,0,[ref]$s,4); $s -band 1",
      ],
      { windowsHide: true, encoding: "utf8" },
    )
    .trim() === "1";
(async () => {
  const c = await connect(port),
    ev = s => c.evaluate(s);
  const until = async (e, ms) => {
    for (let t = 0; t < ms; t += 250) {
      if (await ev(e)) return true;
      await sleep(250);
    }
    return false;
  };
  const size = async (w, h) => {
    await c.send("Emulation.setDeviceMetricsOverride", {
      width: w,
      height: h || 860,
      deviceScaleFactor: 1,
      mobile: false,
    });
    await sleep(300);
    await ev(`showSide=${w > 900};showExp=false;applyLayout();true`);
    await sleep(500);
  };
  const shot = async n => {
    if (SH) {
      fs.mkdirSync(SH, { recursive: true });
      await sleep(250);
      await c.shot(path.join(SH, n + ".png"));
    }
  };
  try {
    await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
    await size(1440);
    await ev("document.querySelectorAll('button').forEach(b=>{if(b.textContent==='Skip')b.click()});true");
    const before = sysHeld();
    console.log("note: another program already blocks sleep = " + before);
    ok(
      "nothing loaded or shown at start",
      await ev(
        "!window.AwayModel&&!document.querySelector('#away')&&document.querySelector('#cAway').classList.contains('none')",
      ),
    );
    ok(
      "idle: PC not kept awake, no chip",
      await ev("!Awake.state.held&&document.querySelector('#cAwake').classList.contains('none')"),
    );
    for (const n of ["setlist-app", "tour-site", "encore-api"])
      await ev(
        `newTab("claude",{cwd:${JSON.stringify(path.join(FX, n))},name:${JSON.stringify({ "setlist-app": "Setlist export", "tour-site": "Tour dates page", "encore-api": "Encore API" }[n])},hard:true,background:true});true`,
      );
    ok("agents started", await until("tabs.length===4&&tabs.filter(t=>t.outWall).length>=3", 15000));
    // Keep awake
    const plugged =
      (await ev("true")) &&
      !/Offline|Unknown/.test(
        require("child_process").execFileSync(
          "powershell",
          [
            "-NoProfile",
            "-c",
            "Add-Type -A System.Windows.Forms;[string][System.Windows.Forms.SystemInformation]::PowerStatus.PowerLineStatus",
          ],
          { windowsHide: true, encoding: "utf8" },
        ),
      );
    console.log("note: plugged in = " + plugged);
    if (!plugged) {
      ok("on battery: not held by default", await until("Awake.state.why==='battery'&&!Awake.state.held", 25000));
      await ev("setPrefExt('keepAwake.battery',true);true");
    }
    ok(
      "a working agent keeps the PC awake",
      await until("Awake.state.held&&Awake.state.n===1", 80000),
      await ev("Awake.state"),
    ); // on a busy PC the other two print long enough to count for 60 s
    ok(
      "chip says so",
      await ev(
        "(()=>{const e=document.querySelector('#cAwake');return !e.classList.contains('none')&&e.textContent==='PC stays awake'&&e.title.length>20})()",
      ),
    );
    ok("Windows itself reports a sleep block", sysHeld());
    await ev("setPrefExt('keepAwake.on',false);true");
    ok("switched off: released", await until("!Awake.state.held&&Awake.state.why==='off'", 8000));
    await ev("setPrefExt('keepAwake.on',true);true");
    ok("switched on: held again", await until("Awake.state.held", 8000));
    await ev("tabs.find(t=>t.name==='Encore API').asking=true;drawCards();true");
    ok(
      "waiting for an answer: released",
      await until(
        "(()=>{const t=tabs.find(t=>t.name==='Encore API');t.asking=true;drawCards();return !Awake.state.held})()",
        8000,
      ),
      await ev("Awake.state"),
    ); // set again each time: with no question on screen the next output clears it (real questions: test-inbox)
    await ev("tabs.find(t=>t.name==='Encore API').asking=false;drawCards();true");
    ok("working again: held", await until("Awake.state.held", 8000));
    // A plain shell changes files too; then the user "comes back"
    fs.writeFileSync(path.join(FX, "stage-tools", "lights.py"), "print('on')\n");
    ok("the card opens by itself only when the user wants that", await ev("CFG.away.show===false"));
    await ev("setPrefExt('away.show',true);true");
    await ev("activate(tabs[1]);Away.T.away=1000;true");
    await sleep(300);
    await ev(
      "for(const t of tabs){Away.seen.set(t.id,Date.now()-48*60000);t.outWall=Date.now()}dispatchEvent(new Event('focus'));true",
    );
    ok(
      "the card appears by itself when you come back",
      await until("document.querySelectorAll('#away .awc').length===4", 20000),
    );
    const cards = await ev(
      "[...document.querySelectorAll('#away .awc')].map(d=>({n:d.querySelector('.awg').textContent,h:d.querySelector('.awp b').textContent,t:d.querySelector('.awp').className,s:d.querySelector('.awsum').textContent}))",
    );
    ok(
      "setlist: 2 files after the run",
      /^2 files changed\. Run/.test(
        await ev(
          "[...document.querySelectorAll('#away .awc')].find(d=>/Setlist/.test(d.textContent)).querySelector('.awp small').textContent",
        ),
      ),
    );
    const by = n => cards.find(x => x.n === n) || {};
    ok(
      "4 sessions, failed tests first",
      cards.length === 4 && cards[0].n === "Tour dates page" && /failed/.test(cards[0].h),
      cards,
    );
    ok(
      "passed, then edited: warning",
      /passed at .* but files changed/.test(by("Setlist export").h) && /warn/.test(by("Setlist export").t),
      by("Setlist export"),
    );
    ok("piped run: unknown", by("Encore API").h === "Test result unknown", by("Encore API"));
    ok(
      "shell session: files only, tests unknown",
      cards.some(x => x.h === "Tests: unknown" && /1 file changed/.test(x.s)),
      cards,
    );
    ok("focus stays in the terminal", await ev("!document.querySelector('#away').contains(document.activeElement)"));
    ok(
      "no sideways scrolling, inside the window",
      await ev(
        "(()=>{const a=document.querySelector('#away'),l=a.querySelector('.awl'),r=a.getBoundingClientRect();return l.scrollWidth<=l.clientWidth&&r.right<=innerWidth&&r.bottom<=innerHeight})()",
      ),
    );
    await shot("card-1440");
    await ev(
      "[...document.querySelectorAll('#away .awc')].find(d=>/Setlist/.test(d.textContent)).querySelector('.awsum').click();true",
    );
    await shot("card-open-1440");
    const txt = await ev("document.querySelector('#away').textContent");
    ok(
      "files, commands and errors listed; ls left out",
      /src\\cli\.ts/.test(txt) &&
        /created/.test(txt) &&
        /npm install csv-stringify/.test(txt) &&
        /failed to push/.test(txt) &&
        !/ls src/.test(txt),
      txt,
    );
    await ev(
      "[...document.querySelectorAll('#away .awc')].find(d=>/Encore/.test(d.textContent)).querySelector('.awsum').click();true",
    );
    ok(
      "secret in a command is masked",
      await ev(
        "(()=>{const t=document.querySelector('#away').innerHTML;return t.includes('API_TOKEN')&&!t.includes('abcd1234')})()",
      ),
    );
    ok(
      "every icon-only button has a tooltip and a name",
      await ev(
        "[...document.querySelectorAll('#away button')].every(b=>b.textContent.trim()||(b.title&&b.getAttribute('aria-label')))",
      ),
    );
    await size(400);
    ok(
      "400 px: inside the window, no sideways scrolling, close button visible",
      await ev(
        "(()=>{const a=document.querySelector('#away'),l=a.querySelector('.awl'),r=a.getBoundingClientRect(),x=a.querySelector('.ib').getBoundingClientRect();return l.scrollWidth<=l.clientWidth&&r.left>=0&&r.right<=innerWidth&&x.right<=innerWidth})()",
      ),
    );
    await shot("card-400");
    await size(1440);
    await ev(
      "[...document.querySelectorAll('#away button.awf')].find(b=>/encore\\.md/.test(b.textContent)).click();true",
    );
    ok(
      "clicking a file opens the viewer",
      await until(
        "document.querySelector('#view').classList.contains('on')&&/Harbour Song/.test(document.querySelector('#vb').textContent)",
        6000,
      ),
    );
    await ev("closeView&&closeView(true);true");
    await ev("setPrefExt('theme','light');true");
    await shot("card-light-1440");
    await ev("setPrefExt('theme',null);true");
    await ev("[...document.querySelectorAll('#away .awg')].find(b=>/Tour/.test(b.textContent)).click();true");
    ok(
      "a session name goes there, the rest waits behind the chip",
      await ev(
        "active.name==='Tour dates page'&&!document.querySelector('#away')&&document.querySelector('#cAway').textContent==='While you were away (3)'",
      ),
      await ev("document.querySelector('#cAway').textContent"),
    );
    await shot("chips-1440");
    await ev("document.querySelector('#cAway').click();true");
    ok("opened by hand: focus goes in", await ev("document.querySelector('#away').contains(document.activeElement)"));
    await c.send("Input.dispatchKeyEvent", {
      type: "keyDown",
      key: "Escape",
      code: "Escape",
      windowsVirtualKeyCode: 27,
    });
    await sleep(300);
    ok(
      "Esc closes all, focus back in the terminal",
      await ev(
        "!document.querySelector('#away')&&Away.items.length===0&&active.term.element.contains(document.activeElement)",
      ),
    );
    await ev("for(const t of tabs)if(t.name!=='Encore API')t.outWall=Date.now();Away.T.away=0;true");
    await sleep(1200);
    await ev("Away.back();true");
    await sleep(4000);
    ok(
      "nothing new: no card",
      await ev("!document.querySelector('#away')"),
      await ev("(document.querySelector('#away')||{}).textContent"),
    );
    await ev(
      "Away.T.away=1000;Away.T.idle=800;dispatchEvent(new Event('pointermove'));Away.seen.set(tabs[1].id,Date.now()-3e6);tabs[1].outWall=Date.now();true",
    );
    await sleep(1600);
    ok(
      "away from the PC with the window in front: no card until you touch it",
      await ev("!document.querySelector('#away')"),
    );
    await ev("dispatchEvent(new Event('pointermove'));true");
    ok("first touch after the break brings the card", await until("!!document.querySelector('#away')", 10000));
    await ev("Away.T.idle=600000;Away.dismiss();true");
    await ev(
      "Away.T.away=1000;setPrefExt('away.show',false);Away.seen.set(tabs[2].id,Date.now()-3e6);tabs[2].outWall=Date.now();dispatchEvent(new Event('focus'));true",
    );
    ok(
      "card switched off: only the chip",
      (await until("!document.querySelector('#cAway').classList.contains('none')", 10000)) &&
        (await ev("!document.querySelector('#away')")),
    );
    await ev("setPrefExt('away.show',null);Away.dismiss();true");
    await ev("openSettings('away');true");
    await sleep(400);
    ok("settings page with 3 switches", await ev("document.querySelectorAll('#set .tg').length===3"));
    await shot("settings-1440");
    await size(400);
    await shot("settings-400");
    await size(1440);
    ok(
      "last-looked times are kept for a reopened window, not taken over by a new session",
      await ev(
        "(()=>{Away.tick();const s=store.get('away.seen',{});return Object.keys(s).length===4&&Object.values(s).every(x=>x.at>0)})()",
      ),
    );
    // the agent stops: released after about a minute
    fs.writeFileSync(path.join(FX, "encore-api", "stop"), "");
    const t0 = Date.now();
    ok("all agents finished: released", await until("!Awake.state.held&&Awake.state.why==='idle'", 90000));
    console.log("note: released " + Math.round((Date.now() - t0) / 1000) + " s after the last output");
    if (!before) ok("Windows reports no sleep block any more", !sysHeld());
    ok("chip gone", await ev("document.querySelector('#cAwake').classList.contains('none')"));
    // another agent typed into a plain shell: found by the name of its program
    fs.copyFileSync(process.execPath, path.join(FX, "stage-tools", "codex.exe"));
    const id = await ev("tabs.find(t=>t.kind!=='claude').id");
    await ev(
      `post("I${id}\\n.\\\\codex.exe -e \\"let i=0;setInterval(()=>process.stdout.write('w'+(++i)+' '),200)\\"\\r");true`,
    );
    ok(
      "codex in a plain shell keeps the PC awake",
      await until("Awake.state.held&&Awake.state.n===1", 80000),
      await ev("Awake.state"),
    );
    await ev(`post("I${id}\\n\\x03");true`);
    ok("ended with Ctrl+C: released", await until("!Awake.state.held", 75000));
  } catch (e) {
    fail++;
    console.log("FAIL " + e.stack);
  }
  console.log(pass + " passed, " + fail + " failed");
  c.close();
  process.exit(fail ? 1 : 0);
})();
