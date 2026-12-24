// Live check of terminal links with real mouse clicks (scripts/test-links.ps1). Hyperlinks (OSC 8) and printed addresses,
// one pane and a split, with and without a program that uses the mouse. The host writes what it would open to --log.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const A = process.argv.slice(2),
  arg = (k, d) => {
    const i = A.indexOf("--" + k);
    return i >= 0 ? A[i + 1] : d;
  };
const { port } = require("./test-profile.js")("browser"),
  site = arg("site"),
  log = arg("log"),
  shots = arg("shots", "");
const sleep = ms => new Promise(r => setTimeout(r, ms));
let n = 0,
  fail = 0;
const ok = (name, c, x) => {
  n++;
  if (!c) fail++;
  console.log((c ? "PASS " : "FAIL ") + name + (x !== undefined ? "  " + JSON.stringify(x) : ""));
};
const opened = () => {
  try {
    return fs.readFileSync(log, "utf8").trim().split(/\r?\n/).filter(Boolean);
  } catch (e) {
    return [];
  }
};
(async () => {
  const c = await connect(port),
    ev = s => c.evaluate(s);
  let dialogs = 0;
  await c.send("Page.enable");
  c.on("Page.javascriptDialogOpening", () => {
    dialogs++;
    c.send("Page.handleJavaScriptDialog", { accept: false }).catch(() => {});
  });
  const until = async (s, ms = 9000) => {
    const t0 = Date.now();
    while (Date.now() - t0 < ms) {
      const v = await ev(s).catch(() => null);
      if (v) return v;
      await sleep(150);
    }
    return null;
  };
  // middle of the link text on the row that starts with <key>
  const at = key =>
    ev(
      `(()=>{const t=active,b=t.term.buffer.active;for(let y=0;y<t.term.rows;y++){const l=b.getLine(b.viewportY+y);const s=l?l.translateToString(true):"";if(s.startsWith("<${key}> ")){const r=t.el.querySelector(".xterm-screen").getBoundingClientRect(),w=r.width/t.term.cols,h=r.height/t.term.rows;return{x:r.left+w*(${key.length}+3+5),y:r.top+h*(y+.5),w}}}return null})()`,
    );
  const mouse = (type, x, y, m = 0, extra = {}) =>
    c.send("Input.dispatchMouseEvent", {
      type,
      x,
      y,
      modifiers: m,
      button: type === "mouseMoved" ? "none" : "left",
      clickCount: type === "mouseMoved" ? 0 : 1,
      ...extra,
    });
  const hover = async key => {
    const p = await at(key);
    if (!p) return null;
    await mouse("mouseMoved", p.x + 40, p.y + 60);
    await sleep(60);
    await mouse("mouseMoved", p.x, p.y);
    await sleep(250);
    return p;
  };
  const click = async (key, m = 0) => {
    const p = await hover(key);
    if (!p) throw new Error("row " + key + " not found");
    await mouse("mousePressed", p.x, p.y, m);
    await mouse("mouseReleased", p.x, p.y, m);
    await sleep(500);
  };
  const title = () => ev("active.el.title"),
    toastTx = () =>
      ev("document.querySelector('#toast').classList.contains('on')?document.querySelector('#toast').textContent:''"),
    noToast = () => ev("document.querySelector('#toast').classList.remove('on');true");
  const print = async m => {
    await ev(`post("I"+active.id+"\\nfunction prompt{'PS> '}\\r");true`);
    await sleep(900);
    await ev(
      `post("I"+active.id+"\\n"+${JSON.stringify(`node "${path.join(__dirname, "print-links.js")}" ${site}${m ? " mouse" : ""}\r`)});true`,
    );
    await until(
      "(()=>{const b=active.term.buffer.active;for(let y=0;y<active.term.rows;y++){const l=b.getLine(b.viewportY+y);if(l&&l.translateToString(true).startsWith('READY'))return true}return false})()",
      15000,
    );
    await sleep(300);
  };
  const round = async label => {
    const last = async (key, m) => {
      const k = opened().length;
      await click(key, m);
      const o = opened();
      return o.length === k + 1 ? o[k] : o.length === k ? null : o.slice(k);
    };
    let r = await last("plainweb");
    ok(label + "printed web address, one click: browser gets it", r === "https://example.com/plain?a=1", r);
    r = await last("oscweb");
    ok(label + "hyperlink, one click: browser gets the real address", r === "https://example.com/osc?b=2", r);
    await hover("oscweb");
    let t = await title();
    ok(label + "hyperlink tooltip shows the real address", t.startsWith("https://example.com/osc?b=2\n"), t);
    for (const [k, mark] of [
      ["osclocal", "OSC"],
      ["plainlocal", "PLAIN"],
    ]) {
      r = await last(k);
      const u = await until(`window.Preview&&Preview.url().endsWith("mark=${mark}")&&Preview.url()`);
      ok(label + k + ", one click: opens in the preview, not the browser", !!u && r === null, u);
      if (shots && mark === "OSC") {
        require("child_process").spawnSync(
          "powershell",
          [
            "-NoProfile",
            "-File",
            path.join(__dirname, "..", "scripts", "window-shot.ps1"),
            "-Exe",
            process.env.CHILLI_GUARD_EXE,
            "-Out",
            path.join(shots, "link-preview-" + label.trim().replace(/\W+/g, "") + ".png"),
          ],
          { windowsHide: true },
        );
      }
      await ev("closeFile(PVP);true");
      await sleep(900);
    }
    r = await last("osclocal", 2);
    ok(label + "Ctrl+click on a local link: browser", r === site + "/iframe?mark=OSC", r);
    await ev("window.Preview&&Preview.isOpen()&&closeFile(PVP);true");
    await sleep(300);
    r = await last("oscspoof");
    let d = await ev("(document.querySelector('#cfm .cfb')||{}).textContent||''");
    ok(
      label + "text names another site: asks first, nothing opened",
      r === null && /bank\.example/.test(d) && /evil\.example/.test(d),
      d,
    );
    if (shots) await c.shot(path.join(shots, "link-ask-" + label.trim().replace(/\W+/g, "") + ".png"));
    ok(label + "Cancel has the focus", (await ev("document.activeElement.textContent")) === "Cancel");
    let k = opened().length;
    await ev("document.querySelectorAll('#cfm button')[0].click();true");
    await sleep(300);
    ok(label + "Cancel opens nothing", opened().length === k);
    await click("oscspoof");
    await ev("document.querySelectorAll('#cfm button')[1].click();true");
    await sleep(500);
    ok(label + "Open link opens the real address", opened()[k] === "https://evil.example/login", opened().slice(k));
    for (const [key, re] of [
      ["oscjs", /only web addresses/],
      ["oscmail", /only web addresses/],
      ["oscuser", /user name/],
      ["plainuser", /user name/],
    ]) {
      await noToast();
      r = await last(key);
      t = await toastTx();
      ok(label + key + " refused with a reason", r === null && re.test(t), t);
    }
    await noToast();
    await click("oscfile");
    t = await until("V.path.endsWith('print-links.js')&&V.path");
    ok(label + "file hyperlink opens in the viewer", !!t, t && path.basename(t));
    await ev("closeView(true);true");
    await sleep(300);
    // drag over the link = selecting text
    const p = await hover("oscweb");
    k = opened().length;
    await mouse("mousePressed", p.x - p.w * 3, p.y);
    await mouse("mouseMoved", p.x + p.w * 3, p.y, 0, { button: "left", buttons: 1 });
    await mouse("mouseReleased", p.x + p.w * 3, p.y);
    await sleep(400);
    ok(
      label + "selecting text over a link opens nothing",
      opened().length === k && (await ev("active.term.hasSelection()")),
      await ev("active.term.getSelection()"),
    );
    await ev("active.term.clearSelection();true");
  };
  try {
    if (shots) fs.mkdirSync(shots, { recursive: true });
    await until("tabs.length&&active&&active.term.cols>20", 15000);
    await sleep(1500);
    if (await ev("document.querySelector('#exp')&&document.querySelector('#exp').offsetWidth>0"))
      await ev("run('toggleExplorer');true"); // no folder names in screenshots
    await print();
    await round("");
    await ev("run('splitRight');true");
    await sleep(2500);
    ok("split: two panes shown", (await ev("tabs.filter(t=>t.el.classList.contains('on')).length")) === 2);
    await print();
    await round("split: ");
    await print(true);
    const mode = () => ev("active.term.modes.mouseTrackingMode");
    const got = await mode();
    console.log("INFO mouse mode that reached the terminal through the Windows console: " + got);
    if (got === "none") {
      await ev("new Promise(r=>active.term.write('\\x1b[?1000h\\x1b[?1006h',()=>r(true)))");
    } // the console kept it back: put the same bytes into the terminal itself
    ok("program uses the mouse: mouse reporting is on", (await mode()) !== "none", await mode());
    let k = opened().length;
    await click("oscweb");
    await click("plainweb");
    ok("program uses the mouse: a plain click opens nothing", opened().length === k, opened().slice(k));
    await hover("oscweb");
    ok(
      "program uses the mouse: tooltip says Ctrl+click",
      /Ctrl\+click: open in your browser/.test(await title()),
      await title(),
    );
    await click("oscweb", 2);
    await click("plainweb", 2);
    ok(
      "program uses the mouse: Ctrl+click opens both kinds",
      JSON.stringify(opened().slice(k)) ===
        JSON.stringify(["https://example.com/osc?b=2", "https://example.com/plain?a=1"]),
      opened().slice(k),
    );
    await click("osclocal", 2);
    ok(
      "program uses the mouse: Ctrl+click on a local link opens the preview",
      !!(await until("window.Preview&&Preview.url().endsWith('mark=OSC')")),
    );
    ok("no browser dialog box appeared at any time", dialogs === 0, dialogs);
  } catch (e) {
    fail++;
    console.log("FAIL " + e.stack);
  }
  console.log(n - fail + "/" + n + (fail ? " FAIL" : " passed"));
  c.close();
  process.exit(fail ? 1 : 0);
})();
