// Keep awake, with stand-in agents. Run by scripts/test-awake.ps1.
"use strict";
const fs = require("fs"),
  path = require("path"),
  { connect } = require("./cdp.js"),
  { port } = require("./test-profile.js")("awake");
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
    await ev("openSettings('awake');true");
    await sleep(400);
    ok("settings page with 2 switches", await ev("document.querySelectorAll('#set .tg').length===2"));
    await shot("settings-1440");
    await size(400);
    await shot("settings-400");
    await size(1440);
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
