// --dangerously-skip-permissions and --add-dir work only from the user's own launchers. Run by
// scripts/test-launcher-options.ps1. The stand-in claude writes its arguments to --proj.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { profile, port } = require("./test-profile.js")("launcheroptions");
const arg = (k, d) => {
  const i = process.argv.indexOf("--" + k);
  return i >= 0 ? process.argv[i + 1] : d;
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0,
  finished = false;
process.on("exit", () => {
  if (!finished) {
    console.log("FAIL harness: the test ended early after " + pass + " passes");
    process.exitCode = 1;
  }
});
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log(
    (c ? "PASS " : "FAIL ") +
      n +
      (x !== undefined && !c ? "  (" + (typeof x === "string" ? x : JSON.stringify(x)) + ")" : ""),
  );
};
const FX = arg("fx"),
  PROJ = arg("proj"),
  LOG = arg("log"),
  J = JSON.stringify;
const APP = path.join(FX, "setlist app"),
  SHARED = path.join(FX, "shared assets"),
  TOUR = path.join(FX, "tour-2027");
const HOST1 = path.join(FX, "a&mkdir PWNED"),
  HOST2 = path.join(FX, "it's (x86) & mkdir PWNED2");
const argvFiles = () => fs.readdirSync(PROJ).filter(f => /^argv-.*\.json$/.test(f));
(async () => {
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  await c.send("Emulation.setFocusEmulationEnabled", { enabled: true });
  const shotDir = arg("shots");
  const shot = async n => {
    if (shotDir) {
      fs.mkdirSync(shotDir, { recursive: true });
      await c.shot(path.join(shotDir, n + ".png"));
      console.log("shot " + n);
    }
  };
  const width = async w => {
    await c.send("Emulation.setDeviceMetricsOverride", {
      width: w,
      height: w < 600 ? 860 : 900,
      deviceScaleFactor: 1,
      mobile: false,
    });
    await sleep(400);
    await ev("applyLayout();fitAll();true");
    await sleep(500);
  };
  const until = async (expr, ms) => {
    for (let t = 0; t < ms; t += 150) {
      if (await ev(expr)) return true;
      await sleep(150);
    }
    return false;
  };
  // a real click (gives the page user activation, like the user's mouse)
  const clickSel = async sel => {
    const p = await ev(
      `(()=>{const e=${sel};if(!e)return null;e.scrollIntoView({block:"center"});const r=e.getBoundingClientRect();return{x:r.left+r.width/2,y:r.top+r.height/2}})()`,
    );
    if (!p) return false;
    await sleep(250);
    await c.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: p.x, y: p.y });
    await sleep(80);
    await c.send("Input.dispatchMouseEvent", { type: "mousePressed", x: p.x, y: p.y, button: "left", clickCount: 1 });
    await sleep(50);
    await c.send("Input.dispatchMouseEvent", { type: "mouseReleased", x: p.x, y: p.y, button: "left", clickCount: 1 });
    await sleep(500);
    return true;
  };
  // the next argv file written by the fake claude after `before`
  const nextArgv = async (before, ms = 20000) => {
    for (let t = 0; t < ms; t += 250) {
      const n = argvFiles().filter(f => !before.includes(f));
      if (n.length) {
        await sleep(200);
        return JSON.parse(fs.readFileSync(path.join(PROJ, n[0]), "utf8"));
      }
      await sleep(250);
    }
    return null;
  };
  // The arguments without the three pairs Chilli itself adds to every session.
  const flags = a => {
    const own = (name, value) =>
      name === "--settings" ||
      name === "--session-id" ||
      (name === "--append-system-prompt" && String(value).startsWith("You run inside a session of Chilli Terminal"));
    return (a ? a.argv : []).filter((x, i, l) => !own(x, l[i + 1]) && !own(l[i - 1], x));
  };
  const card = n => `[...document.querySelectorAll("#set .lc")][${n}]`;
  const openLaunchers = async () => {
    await ev(`closeOverlays&&closeOverlays();openSettings("launch");true`);
    await sleep(700);
  };
  const toastText = () => ev("$('#toast').textContent");
  const lastToast = async (re, ms = 6000) => {
    for (let t = 0; t < ms; t += 150) {
      const x = await toastText();
      if (re.test(x)) return x;
      await sleep(150);
    }
    return await toastText();
  };
  const seed = list => ev(`store.set("launchers",${J(list)});true`);
  try {
    await width(1400);
    await ev("for(const t of tabs.slice(1))closeTab(t);true");
    await sleep(800);
    const OPTS = `--model opus --dangerously-skip-permissions --add-dir "${SHARED}" --add-dir ${TOUR}`;
    await seed([
      { id: 1, name: "Gig poster (unattended)", folder: APP, kind: "claude", cmd: OPTS, prompt: "", group: "" },
      {
        id: 2,
        name: "Shared assets only",
        folder: APP,
        kind: "claude",
        cmd: `--add-dir "${SHARED}"`,
        prompt: "",
        group: "",
      },
      { id: 3, name: "Plain launcher", folder: APP, kind: "claude", cmd: "--model opus", prompt: "", group: "" },
    ]);
    await openLaunchers();
    ok("editor: closed launchers show one row", await ev(`${card(0)}.querySelector(".lg").hidden`));
    await clickSel(`${card(0)}.querySelector(".ltog")`);
    ok("editor: a click opens it", await ev(`!${card(0)}.querySelector(".lg").hidden`));
    ok(
      "editor: warning shown for the skip launcher",
      await ev(
        `${card(0)}.querySelector(".lwarn").style.display!=="none"&&${card(0)}.querySelector(".lwarn").textContent.includes("Claude will run commands and edit files without asking you. Only use in folders you trust.")`,
      ),
    );
    ok(
      "editor: safer alternative mentioned",
      await ev(`/Shift\\+Tab|acceptEdits/.test(${card(0)}.querySelector(".lwarn").textContent)`),
    );
    ok(
      "editor: 'I understand' unticked, start refused inline",
      await ev(
        `!${card(0)}.querySelector(".lack input").checked&&/I understand/.test(${card(0)}.querySelector(".lerr").textContent)`,
      ),
    );
    ok(
      "editor: red badge in the launcher list (skip launcher only)",
      await ev(
        `${card(0)}.querySelector(".skipb").style.display!=="none"&&${card(1)}.querySelector(".skipb").style.display==="none"`,
      ),
    );
    ok(
      "editor: allowed options listed",
      await ev(
        `/Allowed: --model/.test(${card(0)}.querySelector(".lhint").textContent)&&/--add-dir/.test(${card(0)}.querySelector(".lhint").textContent)`,
      ),
    );
    // refused without the acknowledgement (no tab)
    let n0 = await ev("tabs.length");
    await clickSel(`${card(0)}.querySelector(".lh .pill")`);
    ok(
      "no ack: Run now refused with a toast, no session",
      /needs "I understand"/.test(await lastToast(/Launcher not started/)) && (await ev("tabs.length")) === n0,
      await toastText(),
    );
    await width(1400);
    await shot("editor-warning-1400");
    await width(400);
    await openLaunchers();
    await shot("editor-warning-400");
    await width(1400);
    await openLaunchers();
    // tick I understand (real click) -> seal from the window
    await clickSel(`${card(0)}.querySelector(".lack input")`);
    ok(
      "ack: seal stored (DPAPI blob, not a boolean)",
      await until(
        `(()=>{const l=store.get("launchers")[0];return typeof l.ackSkipPermissionsSeal==="string"&&l.ackSkipPermissionsSeal.length>100&&!("ackSkipPermissions" in l)})()`,
        8000,
      ),
    );
    ok("ack: inline error cleared", await ev(`${card(0)}.querySelector(".lerr").textContent===""`));
    await shot("editor-acknowledged-1400");
    // start it (real click) -> exact argv
    let before = argvFiles();
    await clickSel(`${card(0)}.querySelector(".lh .pill")`);
    let a = await nextArgv(before);
    ok(
      "start: argv exactly --model opus --dangerously-skip-permissions --add-dir <shared> --add-dir <tour>",
      J(flags(a)) === J(["--model", "opus", "--dangerously-skip-permissions", "--add-dir", SHARED, "--add-dir", TOUR]),
      a,
    );
    ok("start: session folder is the launcher folder", a && a.cwd === APP, a && a.cwd);
    await ev(
      "closeOverlays();document.querySelector('#set')&&document.querySelector('#set').classList.remove('on');true",
    );
    await sleep(400);
    const skipTab = await ev("active&&active.id");
    ok(
      "tab: badge on the session card",
      await until(`!!document.querySelector('#cards .card[data-id="${skipTab}"] .skipb')`, 6000),
    );
    ok(
      "status bar: red chip with tooltip naming the option and folders",
      await until(
        `(()=>{const b=document.querySelector("#cSkip");return!!b&&/skip-permissions/.test(b.title)&&b.title.includes(${J(SHARED)})})()`,
        4000,
      ),
      await ev(`document.querySelector("#cSkip")&&document.querySelector("#cSkip").title`),
    );
    let log = fs.existsSync(LOG) ? fs.readFileSync(LOG, "utf8") : "";
    ok(
      "audit: line with launcher name, option names and folders",
      /launcher "Gig poster \(unattended\)" options: --dangerously-skip-permissions --add-dir x2 dirs: .*shared assets \| .*tour-2027 -> started session/.test(
        log,
      ),
      log,
    );
    ok("audit: no prompt or content", !/Review|prompt/i.test(log));
    await shot("tab-badge-1400");
    // + menu shows the badge too
    await ev(`plusMenu(document.querySelector("#sPlus"));true`);
    await sleep(300);
    ok(
      "+ menu: badge on the skip launcher",
      await ev(
        `[...document.querySelectorAll("#menu div")].some(d=>d.textContent.startsWith("Gig poster")&&d.querySelector(".skipb"))`,
      ),
    );
    await shot("plus-menu-badge-1400");
    await ev("closeOverlays();true");
    await width(400);
    await ev(`setTabPosition("top");true`);
    await sleep(700);
    ok(
      "400 px tab strip: badge on the tab",
      await ev(`!!document.querySelector('#tstrip .card[data-id="${skipTab}"] .skipb')`),
    );
    await shot("tab-badge-400");
    await ev(`setTabPosition("left");true`);
    await width(1400);
    // badge survives a window reload (the session host keeps the flag)

    // --add-dir only launcher: no seal needed, no skip badge
    await openLaunchers();
    before = argvFiles();
    await clickSel(`${card(1)}.querySelector(".lh .pill")`);
    a = await nextArgv(before);
    ok("--add-dir alone: argv has the folder, no skip flag", J(flags(a)) === J(["--add-dir", SHARED]), a);
    ok(
      "--add-dir alone: no skips-permissions badge",
      await until("active&&!active.skipPerms&&active.ldirs&&active.ldirs.length===1", 4000),
    );
    // tampering: launcher text changed after sealing (not through the editor) -> window refuses, session without options
    await ev(
      `(()=>{const L=store.get("launchers");L[0].cmd+=" --add-dir C:\\\\Windows";store.set("launchers",L);return true})()`,
    );
    await openLaunchers();
    before = argvFiles();
    await clickSel(`${card(0)}.querySelector(".lh .pill")`);
    a = await nextArgv(before);
    ok(
      "tampered after sealing: toast 'This launcher changed: tick I understand again'",
      /This launcher changed: tick I understand again/.test(await lastToast(/Launcher options refused/)),
      await toastText(),
    );
    ok(
      "tampered: started without both options",
      a && !a.argv.includes("--dangerously-skip-permissions") && !a.argv.includes("--add-dir"),
      a,
    );
    ok("tampered: no badge", await until("active&&!active.skipPerms", 3000));
    // forged seal and boolean-only ack
    await seed([
      {
        id: 4,
        name: "Forged",
        folder: APP,
        kind: "claude",
        cmd: "--dangerously-skip-permissions",
        prompt: "",
        group: "",
        ackSkipPermissions: true,
      },
      {
        id: 5,
        name: "Forged seal",
        folder: APP,
        kind: "claude",
        cmd: "--dangerously-skip-permissions",
        prompt: "",
        group: "",
        ackSkipPermissionsSeal: "AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAA" + "A".repeat(120),
      },
    ]);
    await openLaunchers();
    n0 = await ev("tabs.length");
    await clickSel(`${card(0)}.querySelector(".lh .pill")`);
    ok(
      "boolean-only ack: refused by the page, no session",
      /needs "I understand"/.test(await lastToast(/Launcher not started/)) && (await ev("tabs.length")) === n0,
    );
    before = argvFiles();
    await clickSel(`${card(1)}.querySelector(".lh .pill")`);
    a = await nextArgv(before);
    ok(
      "forged seal: refused by the window, session without the flag",
      a &&
        !a.argv.includes("--dangerously-skip-permissions") &&
        /tick I understand again/.test(await lastToast(/Launcher options refused/)),
      a,
    );
    // hostile folder names
    await seed([
      {
        id: 6,
        name: "Hostile add-dir",
        folder: APP,
        kind: "claude",
        cmd: `--add-dir "${HOST1}"`,
        prompt: "",
        group: "",
      },
      {
        id: 7,
        name: "Hostile folder",
        folder: HOST2,
        kind: "claude",
        cmd: `--add-dir "${SHARED}"`,
        prompt: "",
        group: "",
      },
      {
        id: 8,
        name: "Not a folder",
        folder: APP,
        kind: "claude",
        cmd: `--add-dir "${path.join(FX, "notes.txt")}"`,
        prompt: "",
        group: "",
      },
      {
        id: 9,
        name: "Missing",
        folder: APP,
        kind: "claude",
        cmd: `--add-dir "${path.join(FX, "gone")}"`,
        prompt: "",
        group: "",
      },
    ]);
    await openLaunchers();
    ok(
      "hostile --add-dir (&): inline error in the editor",
      await ev(`/cannot contain &/.test(${card(0)}.querySelector(".lerr").textContent)`),
    );
    n0 = await ev("tabs.length");
    await clickSel(`${card(0)}.querySelector(".lh .pill")`);
    ok(
      "hostile --add-dir: page refuses, no session",
      /cannot contain &/.test(await lastToast(/Launcher not started/)) && (await ev("tabs.length")) === n0,
    );
    // bypass the page check: the window refuses it too
    before = argvFiles();
    await ev(
      `newTab("claude",{cwd:${J(APP)},name:"bypass",args:"",lopts:{name:"bypass",folder:${J(APP)},opts:${J(`--add-dir "${HOST1}"`)},seal:""}});true`,
    );
    a = await nextArgv(before);
    ok(
      "hostile --add-dir sent straight to the window: refused, started without it",
      a && !a.argv.includes("--add-dir") && /cannot contain &/.test(await lastToast(/Launcher options refused/)),
      a,
    );
    before = argvFiles();
    await clickSel(`${card(1)}.querySelector(".lh .pill")`);
    a = await nextArgv(before);
    ok(
      "hostile launcher FOLDER (it's (x86) & mkdir): argv exact, cwd exact",
      a && J(flags(a)) === J(["--add-dir", SHARED]) && a.cwd === HOST2,
      a,
    );
    before = argvFiles();
    await clickSel(`${card(2)}.querySelector(".lh .pill")`);
    a = await nextArgv(before);
    ok(
      "a file instead of a folder: refused by the window",
      a &&
        !a.argv.includes("--add-dir") &&
        /not found \(or not a folder\)/.test(await lastToast(/Launcher options refused/)),
      a,
    );
    before = argvFiles();
    await clickSel(`${card(3)}.querySelector(".lh .pill")`);
    a = await nextArgv(before);
    ok(
      "missing folder: refused by the window",
      a && !a.argv.includes("--add-dir") && /not found/.test(await lastToast(/Launcher options refused/)),
      a,
    );
    // automated paths keep the strict allow-list
    await seed([
      { id: 10, name: "Auto", folder: APP, kind: "claude", cmd: `--add-dir "${SHARED}"`, prompt: "", group: "" },
    ]);
    await sleep(6500); // let the last real click's user activation expire (about 5 s)
    n0 = await ev("tabs.length");
    await ev(`runLauncher(store.get("launchers")[0]);true`);
    ok(
      "runLauncher without a click (scripted): refused",
      /need a click/.test(await lastToast(/Launcher not started/)) && (await ev("tabs.length")) === n0,
    );
    before = argvFiles();
    await ev(
      `route({t:"newTab",kind:"claude",cwd:${J(APP)},name:"cli",args:"--dangerously-skip-permissions",lopts:{name:"x",folder:${J(APP)},opts:"--dangerously-skip-permissions",seal:"x"}});true`,
    );
    a = await nextArgv(before);
    ok(
      "chilli.cmd-style newTab with the flag in args (and lopts injected): flag refused",
      a && !a.argv.includes("--dangerously-skip-permissions") && /refused/.test(await lastToast(/refused/)),
      a,
    );
    before = argvFiles();
    await ev(`newTab("claude",{cwd:${J(APP)},args:"--add-dir C:\\\\Windows"});true`);
    a = await nextArgv(before);
    ok("restore/workspace-style args with --add-dir: refused", a && !a.argv.includes("--add-dir"), a);
    log = fs.readFileSync(LOG, "utf8");
    ok(
      "audit: refusals logged with the reason",
      /refused: an --add-dir folder cannot contain &/.test(log) && /refused: This launcher changed/.test(log),
      log.split("\n").slice(-8).join("\n"),
    );
    fs.writeFileSync(path.join(shotDir || PROJ, "launcher-audit-sample.log"), log);
    // the window closes, the session keeps running in the host; a new window shows the badge again (host keeps the flag)
    await ev(`J({t:"quit",force:true});true`).catch(() => {});
    await sleep(3000);
    require("child_process").spawnSync(
      "powershell",
      ["-NoProfile", "-File", path.join(__dirname, "..", "scripts", "test-instance.ps1"), "-Profile", profile],
      { windowsHide: true, stdio: "ignore" },
    ); // release: rel* profile
    await sleep(9000);
    const c2 = await connect(port);
    const ev2 = s => c2.evaluate(s);
    ok(
      "window restart: badge comes back from the session host",
      await (async () => {
        for (let t = 0; t < 15000; t += 300) {
          try {
            if (
              await ev2(
                `!!(byId[${skipTab}]&&byId[${skipTab}].skipPerms&&document.querySelector('#cards .card[data-id="${skipTab}"] .skipb'))`,
              )
            )
              return true;
          } catch (e) {}
          await sleep(300);
        }
        return false;
      })(),
    );
    c2.close();
  } catch (e) {
    ok("no exception", false, e.message);
  }
  finished = true;
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exitCode = fail ? 1 : 0;
  c.close();
})();
