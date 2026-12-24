// chilli-cli, the session host and the window together. Run by scripts/test-agent-cli.ps1.
// Covers what neither side can show alone: "ui" commands through chilli-cli against the window; sending is refused while a
// question is on the screen and works again after it; a session an agent created needs a mouse press of the user first; a killed
// session's id never counts as "known, not asking".
"use strict";
const { connect } = require("./cdp.js");
const ui = require("./ui-client.js");
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const a = process.argv.slice(2),
  arg = (k, d) => {
    const i = a.indexOf(k);
    return i >= 0 ? a[i + 1] : d;
  };
const { profile, port } = require("./test-profile.js")("agentcli");
if (!process.env.CHILLI_GUARD_EXE) {
  console.error("set CHILLI_GUARD_EXE");
  process.exit(2);
}
const cliExe = path.join(path.dirname(process.env.CHILLI_GUARD_EXE), "chilli-cli.exe");
const env = { ...process.env, CHILLI_PROFILE: profile };
const run = (args, json = true) => {
  const r = cp.spawnSync(cliExe, json ? [...args, "--json"] : args, {
    windowsHide: true,
    env,
    encoding: "utf8",
    timeout: 30000,
  });
  let j = null;
  if (json)
    try {
      j = JSON.parse((r.stdout || "").trim());
    } catch (e) {}
  return { code: r.status, out: ((r.stdout || "") + (r.stderr || "")).trim(), j };
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  const l = (c ? "PASS " : "FAIL ") + n + (!c && x !== undefined ? "  " + JSON.stringify(x).slice(0, 500) : "");
  console.log(l);
};
const fence = async id => {
  try {
    const r = await ui.call(profile, { op: "fence", sessions: [id] });
    return r.ok ? r.data.sessions[0] : { error: r.error };
  } catch (e) {
    return { error: String(e.message || e) };
  }
};
async function until(fn, ms = 15000, step = 300) {
  const t = Date.now();
  for (;;) {
    const v = await fn();
    if (v) return v;
    if (Date.now() - t > ms) return v;
    await sleep(step);
  }
}
const screenText = id => {
  const r = run(["capture", String(id)]);
  return r.j && r.j.ok ? (r.j.data.lines || []).join("\n") : "";
};

(async () => {
  const c = await connect(port);
  const E = c.evaluate;
  try {
    // Hello / state through chilli-cli against the real window pipe
    let r = run(["ui", "enabled"]);
    const VER = (fs
      .readFileSync(path.join(__dirname, "../app/Chilli.csproj"), "utf8")
      .match(/<Version>([\d.]+)<\/Version>/) || [])[1];
    ok(
      "ui enabled: real window answers, Chilli " + VER + ", switch on",
      r.code === 0 && r.j.data.app === "Chilli" && r.j.data.appVersion === VER && r.j.data.enabled === true,
      r,
    );
    r = run(["ui", "state"]);
    ok(
      "ui state: tabs + window size",
      r.code === 0 && r.j.data.tabs.length >= 1 && r.j.data.window.width > 0,
      r.out.slice(0, 300),
    );
    const base = r.j.data.activeTab;
    ok("ui state: no terminal text in the reply", !/PS [A-Z]:\\[^"]*>/.test(r.out));
    r = run(["ui", "state"], false);
    ok("ui state (human tree) prints", r.code === 0 && r.out.length > 0, r.out.slice(0, 300));
    await until(() => /PS [A-Z]:\\/.test(screenText(base)), 20000, 500);

    // processes: CLI prints the window's shape
    r = run(["ui", "processes", String(base)], false);
    ok(
      "ui processes (human): 'session N  <shell>.exe  pid P'",
      r.code === 0 && new RegExp("^session " + base + "  (pwsh|powershell)\\.exe  pid \\d+", "m").test(r.out),
      r.out,
    );
    r = run(["ui", "processes", String(base)]);
    ok(
      "ui processes --json: {sessions:[{session,running,process:{pid,name,children}}]}",
      r.code === 0 &&
        r.j.data.sessions[0].session === base &&
        r.j.data.sessions[0].running === true &&
        Array.isArray(r.j.data.sessions[0].process.children),
      r.j,
    );

    // Fence end to end: user-created shell tab
    let f = await fence(base);
    ok("fence: user's shell tab is known and not asking", f.known === true && f.asking === false, f);
    r = run(["send", String(base), "Write-Output ('s0' + '-before')", "--enter"]);
    ok("send: not asking -> typed (exit 0)", r.code === 0, r);
    ok(
      "send: the command ran",
      !!(await until(() => /s0-before/.test(screenText(base)), 10000)),
      screenText(base).slice(-300),
    );
    const prompt = path.join(__dirname, "fake-permission-prompt.js").replace(/'/g, "''");
    r = run(["send", String(base), "node '" + prompt + "' 14000", "--enter"]);
    ok("send: start a program that shows a permission prompt (typed while not asking)", r.code === 0, r);
    f = await until(async () => {
      const x = await fence(base);
      return x.asking === true ? x : null;
    }, 6000);
    ok("fence: window reports asking=true while the prompt is on screen", !!f && f.asking === true, f);
    r = run(["send", String(base), "Write-Output leak-1", "--enter"]);
    ok(
      "send while the prompt shows: refused, exit 3, session_asking",
      r.code === 3 && r.j && r.j.error === "session_asking",
      r,
    );
    r = run(["send", String(base), "--enter"]);
    ok("send --enter alone while the prompt shows: refused, exit 3", r.code === 3, r);
    await sleep(800);
    ok("nothing refused reached the terminal", !/leak-1/.test(screenText(base)));
    f = await until(
      async () => {
        const x = await fence(base);
        return x.known === true && x.asking === false ? x : null;
      },
      25000,
      500,
    );
    ok("fence: asking=false once the prompt is gone", !!f, await fence(base));
    r = run(["send", String(base), "Write-Output ('s0' + '-after')", "--enter"]);
    ok("send after the prompt is gone: typed (exit 0)", r.code === 0, r);
    ok("send after: the command ran", !!(await until(() => /s0-after/.test(screenText(base)), 10000)));
    ok("still no leak after the prompt closed", !/leak-1/.test(screenText(base)));

    // Output held while the user scrolls (web/scrollhold.js)
    {
      const q = p => path.join(__dirname, p).replace(/'/g, "''");
      const term = await E(
        `(()=>{activate(byId[${base}]);const r=byId[${base}].el.getBoundingClientRect();return{x:r.left+r.width/2,y:r.top+r.height/2}})()`,
      );
      const other = await E(
        `(()=>{const e=document.querySelector("#cards")||document.querySelector("#status");const r=e.getBoundingClientRect();return{x:r.left+Math.min(40,r.width/2),y:r.top+Math.min(40,r.height/2)}})()`,
      );
      let wheeling = false;
      const wheelLoop = async (pt, dy) => {
        while (wheeling) {
          await c.send("Input.dispatchMouseEvent", { type: "mouseWheel", x: pt.x, y: pt.y, deltaX: 0, deltaY: dy });
          await sleep(50);
        }
      };
      const st = () =>
        E(
          `(()=>{const t=byId[${base}];return{held:!!t.hq,mine:wheelTab===t,bottom:ScrollHold.atBottom(t.term.buffer.active)}})()`,
        );
      // (a) refinement: the terminal under the wheel, at the bottom, scrolled DOWN: its output keeps flowing
      r = run(["send", String(base), "node '" + q("stream-lines.js") + "' 3000", "--enter"]);
      await until(() => /tick \d/.test(screenText(base)), 8000, 200);
      await E(`(byId[${base}].term.scrollToBottom(),true)`);
      wheeling = true;
      const wl = wheelLoop(term, 100);
      const sa = [];
      for (let i = 0; i < 12; i++) {
        await sleep(100);
        sa.push(await st());
      }
      wheeling = false;
      await wl;
      ok(
        "hold: the wheeled terminal at the bottom is never held while it streams (scroll down)",
        sa.length === 12 && sa.every(s => !s.held) && sa.some(s => s.mine && s.bottom),
        sa.slice(0, 4),
      );
      await sleep(2500);
      // (b) wheel elsewhere (session list): the streaming session is held; then a permission prompt arrives while held
      r = run([
        "send",
        String(base),
        "node '" + q("stream-lines.js") + "' 2500; node '" + q("fake-permission-prompt.js") + "' 9000",
        "--enter",
      ]);
      await until(() => /tick \d/.test(screenText(base)), 8000, 200);
      wheeling = true;
      const wl2 = wheelLoop(other, 100);
      const samples = [];
      let sawHeld = false,
        sentWhileHeld = null;
      const t0 = Date.now();
      while (Date.now() - t0 < 6500) {
        const before = await st();
        const f1 = await fence(base);
        const after = await st();
        const hostPrompt = /Do you want to proceed\?/.test(screenText(base));
        samples.push({
          held: before.held && after.held,
          hostPrompt,
          known: f1.known,
          asking: f1.asking,
          reason: f1.reason,
        });
        if (before.held && after.held && f1.known === false && f1.asking === true && /scroll/.test(f1.reason || ""))
          sawHeld = true;
        if (hostPrompt && sentWhileHeld === null && before.held)
          sentWhileHeld = run(["send", String(base), "Write-Output leak-4", "--enter"]);
        await sleep(120);
      }
      wheeling = false;
      await wl2;
      ok(
        "hold: a session streaming while another place is wheeled gets held (page)",
        samples.some(s => s.held),
        samples.slice(0, 5),
      );
      ok(
        "hold: real window fence on held output = known false, asking true, reason 'paused while the user scrolls'",
        sawHeld,
        samples.filter(s => s.held).slice(0, 5),
      );
      ok(
        "hold: while held the fence never says 'known and not asking'",
        samples.filter(s => s.held).every(s => !(s.known === true && s.asking === false)),
        samples.filter(s => s.held && s.known),
      );
      ok(
        "hold: once the prompt is on the host's screen, no fence answer says 'known and not asking'",
        samples.filter(s => s.hostPrompt).every(s => !(s.known === true && s.asking === false)),
        samples.filter(s => s.hostPrompt).slice(0, 6),
      );
      ok(
        "hold: a send while output is held and the prompt is out: refused, exit 3",
        !!sentWhileHeld && sentWhileHeld.code === 3,
        sentWhileHeld,
      );
      await sleep(700);
      f = await fence(base);
      ok(
        "hold: 0.7 s after the wheel stops: known again and asking (the prompt is now drawn)",
        f.known === true && f.asking === true,
        f,
      );
      await sleep(400);
      ok("hold: nothing refused reached the terminal", !/leak-4/.test(screenText(base)));
      f = await until(
        async () => {
          const x = await fence(base);
          return x.known === true && x.asking === false ? x : null;
        },
        20000,
        500,
      );
      ok("hold: after the prompt is gone the session is normal (known, not asking)", !!f, await fence(base));
    }

    // agent-created session: asking until the user touches it
    r = run(["ui", "split", String(base), "--right"]);
    ok("ui split --right: new session", r.code === 0 && r.j.data.newSession > 0, r);
    const ag = r.j && r.j.data.newSession;
    await until(() => /PS [A-Z]:\\/.test(screenText(ag)), 20000, 500);
    f = await fence(ag);
    ok("fence: agent-created session reports asking=true (user has not touched it)", f.asking === true, f);
    r = run(["send", String(ag), "Write-Output leak-2", "--enter"]);
    ok(
      "send into the agent-created session: refused, exit 3",
      r.code === 3 && r.j && /session_asking|fence_unavailable/.test(r.j.error),
      r,
    );
    const rect = await E(
      `(()=>{const t=byId[${ag}];const r=t&&t.el&&t.el.getBoundingClientRect();return r?{x:r.left+r.width/2,y:r.top+r.height/2}:null})()`,
    );
    ok("agent-created pane is on screen", !!rect, rect);
    if (rect) {
      await c.send("Input.dispatchMouseEvent", {
        type: "mousePressed",
        x: rect.x,
        y: rect.y,
        button: "left",
        clickCount: 1,
      });
      await c.send("Input.dispatchMouseEvent", {
        type: "mouseReleased",
        x: rect.x,
        y: rect.y,
        button: "left",
        clickCount: 1,
      });
    }
    f = await until(async () => {
      const x = await fence(ag);
      return x.asking === false ? x : null;
    }, 5000);
    ok("fence: after a real mouse press it is an ordinary session", !!f, await fence(ag));
    r = run(["send", String(ag), "Write-Output ('s0' + '-agent')", "--enter"]);
    ok("send into it after the user touched it: typed", r.code === 0, r);
    ok("no leak-2 in the agent-created session", !/leak-2/.test(screenText(ag)));
    r = run(["ui", "close-pane", String(ag)]);
    ok(
      "ui close-pane: closed, or refused because the window would ask",
      r.code === 0 || (r.code === 3 && r.j.error === "refused"),
      r,
    );

    // A killed session's id never reads as 'known, not asking'
    const work = path.join(process.env.CHILLI_DATA_DIR, "work");
    fs.mkdirSync(work, { recursive: true });
    r = run(["new", "--cwd", work, "--name", "s0 dead test"]);
    ok("cli new: session started", r.code === 0 && r.j.data.id > 0, r);
    const dead = r.j && r.j.data.id;
    await until(() => /PS [A-Z]:\\/.test(screenText(dead)), 20000, 500);
    r = run(["kill", String(dead)]);
    ok("cli kill", r.code === 0, r);
    await sleep(2500);
    f = await fence(dead);
    ok("fence on the killed id: not 'known + not asking'", !(f.known === true && f.asking === false), f);
    r = run(["send", String(dead), "Write-Output leak-3", "--enter"]);
    ok("send to the killed id: refused (non-zero)", r.code !== 0, r);
    r = run(["new", "--cwd", work, "--name", "s0 after kill"]);
    const again = r.j && r.j.data.id;
    ok("cli new after kill: a session id", r.code === 0 && again > 0, r);
    await sleep(2500);
    if (again === dead) {
      f = await fence(again);
      ok("reused id: fence describes the new live session", f.known === true, f);
    } else {
      f = await fence(dead);
      ok(
        "ids are not reused (" + dead + " -> " + again + "); the old id still fails closed",
        !(f.known === true && f.asking === false),
        f,
      );
    }

    const shotOut = arg("--shot", "");
    if (shotOut) {
      await E(`(activate(byId[${base}]),true)`);
      await sleep(600);
      await c.shot(shotOut);
      ok("proof screenshot written", fs.existsSync(shotOut));
    }
    // Screenshot (second switch on in this profile)
    r = run(["ui", "screenshot"]);
    ok("ui screenshot: owner-only file exists", r.code === 0 && fs.existsSync(r.j.data.path), r);
  } catch (e) {
    ok("no exception", false, String(e.stack || e));
  } finally {
    c.close();
  }
  const sum = pass + "/" + (pass + fail) + " passed";
  console.log(sum);
  process.exit(fail ? 1 : 0);
})();
