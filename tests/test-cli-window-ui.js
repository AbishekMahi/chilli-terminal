// chilli-cli with a window: a session started from the command line shows up as a tab, the page keeps its own ids low, capture
// and wait work while the window is attached, resizing is left to the window. Run by scripts/test-cli-window.ps1.
"use strict";
const { connect } = require("./cdp.js");
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const a = process.argv.slice(2),
  arg = (k, d) => {
    const i = a.indexOf(k);
    return i >= 0 ? a[i + 1] : d;
  };
const phase = arg("--phase", "main"),
  shots = arg("--shots", ""),
  { profile, port } = require("./test-profile.js")("cli");
if (!process.env.CHILLI_GUARD_EXE) {
  console.error("set CHILLI_GUARD_EXE");
  process.exit(2);
}
const cliExe = path.join(path.dirname(process.env.CHILLI_GUARD_EXE), "chilli-cli.exe");
const env = { ...process.env, CHILLI_PROFILE: profile };
const cli = (...args) => {
  const r = cp.spawnSync(cliExe, [...args, "--json"], { windowsHide: true, env, encoding: "utf8" });
  let j = null;
  try {
    j = JSON.parse(r.stdout.trim());
  } catch (e) {}
  return { code: r.status, j, out: r.stdout + r.stderr };
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  const l = (c ? "PASS " : "FAIL ") + n + (x !== undefined ? "  " + JSON.stringify(x).slice(0, 400) : "");
  console.log(l);
};
const state = path.join(
  path.dirname(process.env.CHILLI_GUARD_EXE),
  "..",
  ".test-profile",
  profile,
  "cli-window-state.json",
);
(async () => {
  const st = cli("status");
  if (!st.j || st.j.data.profile !== profile) {
    console.error("ABORT: host is not the cli profile's", st.out);
    process.exit(1);
  }
  const c = await connect(port);
  const E = c.evaluate;
  try {
    if (shots) fs.mkdirSync(shots, { recursive: true });
    if (phase === "main") {
      const work = path.join(path.dirname(process.env.CHILLI_GUARD_EXE), "..", ".test-profile", profile, "work");
      fs.mkdirSync(work, { recursive: true }); // a -Fresh profile has no work folder yet
      const before = await E(`({n:tabs.length,next:nextId})`);
      const r = cli("new", "--cwd", work, "--name", "from the CLI");
      ok("cli new while the window is open", r.code === 0 && r.j.data.id >= 1000000, r.j);
      const id = r.j.data.id;
      await sleep(2500);
      let f = await E(`({has:!!byId[${id}],name:byId[${id}]&&tabTitle(byId[${id}]),n:tabs.length,next:nextId})`);
      ok("the window opened a tab for it (adopt)", f.has && f.name === "from the CLI" && f.n === before.n + 1, f);
      ok("the page's own id counter stayed low", f.next === before.next, { before: before.next, after: f.next });
      await E(`(activate(byId[${id}]),true)`);
      await sleep(800);
      // A chilli-cli session is fenced until the user clicks it once (real mouse press, like a person would)
      const rc = await E(
        `(()=>{const r=byId[${id}].el.getBoundingClientRect();return{x:r.left+r.width/2,y:r.top+r.height/2}})()`,
      );
      await c.send("Input.dispatchMouseEvent", {
        type: "mousePressed",
        x: rc.x,
        y: rc.y,
        button: "left",
        clickCount: 1,
      });
      await c.send("Input.dispatchMouseEvent", {
        type: "mouseReleased",
        x: rc.x,
        y: rc.y,
        button: "left",
        clickCount: 1,
      });
      await sleep(500);
      const sent = cli("send", String(id), "Write-Output ('seen' + '-in-window')", "--enter");
      ok("cli send after the user clicked the session: typed", sent.code === 0, sent.j);
      const w = cli("wait", String(id), "--match", "seen-in-window", "--timeout", "15");
      ok("cli wait while the window is attached", w.code === 0, w.j);
      await sleep(500);
      f = await E(
        `(()=>{const b=byId[${id}].term.buffer.active;let s="";for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l)s+=l.translateToString(true)+"\\n"}return s.includes("seen-in-window")})()`,
      );
      ok("the window shows the same output", f === true);
      const cap = cli("capture", String(id), "--lines", "10");
      ok(
        "cli capture while attached (window untouched)",
        cap.code === 0 && cap.j.data.lines.some(l => l === "seen-in-window"),
        cap.j && cap.j.data.lines,
      );
      const rz = cli("resize", String(id), "90", "10");
      const sz = await E(`({c:byId[${id}].term.cols,r:byId[${id}].term.rows})`);
      ok(
        "cli resize is ignored while the window owns the size",
        rz.code === 0 && rz.j.data.ignored === true && sz.r !== 10,
        { rz: rz.j, sz },
      );
      const rn = cli("resize", String(id), "60", "10"); // Below 80 columns is refused while a window is open
      ok(
        "cli resize below 80 columns is refused while the window is open",
        rn.code === 1 && rn.j && rn.j.error === "bad_request",
        rn.j,
      );
      // typing in the window still works (window protocol unchanged)
      await E(`(post("I${id}\\nWrite-Output ('typed' + '-in-window')\\r"),true)`);
      const w2 = cli("wait", String(id), "--match", "typed-in-window", "--timeout", "15");
      ok("typing in the window still reaches the session", w2.code === 0, w2.j);
      // An Enter typed in the window arms the CLI type-ahead guard: a raw send right after it is refused
      await E(`(post("I${id}\\nWrite-Output ('typed' + '-again')\\r"),true)`);
      const raw = await new Promise(res => {
        const s = require("net").connect("\\\\.\\pipe\\Chilli.cli." + profile, () =>
          s.write(JSON.stringify({ op: "send", id, text: "x" }) + "\n"),
        );
        let b = "";
        s.on("data", d => (b += d));
        s.on("end", () => {
          try {
            res(JSON.parse(b));
          } catch (e) {
            res(null);
          }
        });
        s.on("error", () => res(null));
      });
      ok(
        "an Enter typed in the window: a CLI send right after it is refused (still being processed)",
        raw && raw.ok === false && raw.error === "fence_unavailable",
        raw,
      );
      cli("wait", String(id), "--match", "typed-again", "--timeout", "15");
      if (shots) await c.shot(path.join(shots, "cli-adopted-tab-1400.png"));
      fs.writeFileSync(state, JSON.stringify({ id, next: before.next }));
    } else {
      const s = JSON.parse(fs.readFileSync(state, "utf8"));
      let f = await E(`({has:!!byId[${s.id}],next:nextId,ids:tabs.map(t=>t.id)})`);
      ok("after closing and reopening the window the CLI session is a tab again", f.has, f);
      ok("and the page's id counter is still low", f.next < 1000000, f);
      await E(`(activate(byId[${s.id}]),true)`);
      await sleep(1000);
      f = await E(
        `(()=>{const b=byId[${s.id}].term.buffer.active;let s="";for(let i=0;i<b.length;i++){const l=b.getLine(i);if(l)s+=l.translateToString(true)+"\\n"}return s.includes("typed-in-window")})()`,
      );
      ok("its history was replayed into the tab", f === true);
      // a long CLI wait running while the window reattaches does not disturb it
      const k = cli("kill", String(s.id));
      ok("cli kill", k.code === 0, k.j);
      await sleep(1500);
      f = await E(`({ended:!byId[${s.id}]||byId[${s.id}].ended})`);
      ok("the tab of a killed session ends", f.ended === true, f);
    }
  } catch (e) {
    ok("runner error " + e.message, false);
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})();
