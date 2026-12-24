// The explorer sees files that appear, change and go. Run by scripts/test-terminal-features.ps1.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("./cdp.js");
const { profile, port } = require("./test-profile.js")("features");
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log((c ? "PASS " : "FAIL ") + n + (x !== undefined ? "  (" + x + ")" : ""));
};
(async () => {
  const dir = path.resolve(path.join(__dirname, "..", ".test-profile", profile, "work", "watch")).replace(/\//g, "\\");
  fs.mkdirSync(path.join(dir, "sub"), { recursive: true });
  const c = await connect(port);
  const ev = s => c.evaluate(s);
  const names = p => ev(`(EX.cache[${JSON.stringify(p)}]||[]).map(x=>x.n).join(",")`);
  try {
    await ev(
      `(async()=>{active.cwd=${JSON.stringify(dir)};if(!showExp)toggleExp();exSync();exReload();for(let i=0;i<30;i++){await new Promise(r=>setTimeout(r,100));if(EX.cache[${JSON.stringify(dir)}])break}return true})()`,
    );
    await sleep(500);
    ok(
      "root watched (no polling needed)",
      await ev(`EX.want.length===1&&EX.poll&&EX.poll.size===0`),
      await ev(`JSON.stringify([EX.want,[...(EX.poll||[])]])`),
    );
    const t0 = Date.now();
    fs.writeFileSync(path.join(dir, "new-file.txt"), "x");
    let seen = false;
    for (let i = 0; i < 40 && !seen; i++) {
      await sleep(50);
      seen = (await names(dir)).includes("new-file.txt");
    }
    const ms = Date.now() - t0;
    ok("new file appears without polling", seen && ms < 1500, ms + " ms");
    // burst: 200 files -> coalesced
    await ev(
      `window.__ls=0;if(!window.__r1){window.__r1=route;window.route=function(o){if(o.t==="ls")window.__ls++;return window.__r1(o)}}true`,
    );
    for (let i = 0; i < 200; i++) fs.writeFileSync(path.join(dir, "burst-" + i + ".log"), "");
    await sleep(1200);
    const lsN = await ev("window.__ls");
    ok("a burst of 200 files = a few refreshes (debounced)", lsN >= 1 && lsN <= 5, lsN + " ls messages");
    ok("all 200 shown", (await names(dir)).split(",").filter(n => n.startsWith("burst-")).length === 200);
    // expand sub -> watched too
    const sub = path.join(dir, "sub");
    await ev(`EX.open.add(${JSON.stringify(sub)});exLoad(${JSON.stringify(sub)});exRender();true`);
    await sleep(500);
    ok("expanded folder is watched", await ev(`EX.want.includes(${JSON.stringify(sub)})&&EX.poll.size===0`));
    fs.writeFileSync(path.join(sub, "inner.md"), "#");
    await sleep(700);
    ok("file in expanded folder appears", (await names(sub)).includes("inner.md"));
    fs.renameSync(path.join(sub, "inner.md"), path.join(sub, "renamed.md"));
    await sleep(700);
    ok("rename shows", (await names(sub)).includes("renamed.md") && !(await names(sub)).includes("inner.md"));
    await ev(`EX.open.delete(${JSON.stringify(sub)});exRender();true`);
    await sleep(300);
    ok("collapsed folder no longer watched", await ev(`!EX.want.includes(${JSON.stringify(sub)})`));
    await ev(`toggleExp();true`);
    await sleep(300);
    ok("hidden explorer = no watchers", await ev(`EX.want.length===0`));
    await ev(`toggleExp();true`);
    await sleep(300);
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.error(e.message);
  process.exit(1);
});
