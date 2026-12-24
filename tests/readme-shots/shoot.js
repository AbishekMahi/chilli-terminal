// Drives the hidden "pubshots" test window and saves the README pictures. Started by shoot.ps1, not by hand.
"use strict";
const fs = require("fs"),
  path = require("path");
const { connect } = require("../cdp.js");
const { port } = require("../test-profile.js")("pubshots");
const [outDir, goFile] = process.argv.slice(2);
const sleep = ms => new Promise(r => setTimeout(r, ms));
(async () => {
  const c = await connect(port);
  const js = e => c.evaluate(e);
  await c.send("Emulation.setDeviceMetricsOverride", { width: 1440, height: 860, deviceScaleFactor: 1, mobile: false });
  const shot = async n => {
    await sleep(1200);
    await c.shot(path.join(outDir, n + ".png"));
    console.log("shot " + n);
  };
  await js(`(()=>{store.set("toast",false);const first=tabs.slice();
    const mk=(kind,dir,group)=>{const t=newTab(kind,{cwd:"P:\\\\"+dir});TabList.setGroup(t,group);return t};
    window.__s={web:mk("claude","web-shop","Online shop"),sh:mk("shell","web-shop","Online shop"),api:mk("claude","api-server","Online shop"),
      docs:mk("claude","docs-site","Website and app"),app:mk("claude","mobile-app","Website and app")};
    first.forEach(closeTab);activate(__s.web);return true})()`);
  await sleep(17000); // busy / finished detection starts 15 s after the page loads
  await js(`(()=>{post("I"+__s.sh.id+"\\nGet-ChildItem\\r");return true})()`);
  fs.writeFileSync(goFile, "go");
  await sleep(13000);
  await js(`(()=>{activate(__s.web);$("#tq").blur();return true})()`);
  await shot("main-dark");
  await js(`withPanes(p=>p.addTo(__s.web,__s.sh,"right")).then(()=>{activate(__s.web);return true})`);
  await sleep(1500);
  await shot("split-panes");
  await js(
    `withPanes(p=>p.popOut(__s.sh)).then(()=>{activate(__s.web);openFile("P:\\\\web-shop\\\\README.md");return true})`,
  );
  await sleep(1500);
  await shot("file-viewer");
  await js(`(()=>{const i=items().find(x=>x.label==="Claude activity");i.fn();return true})()`);
  await sleep(2500);
  await shot("activity");
  await js(
    `(()=>{const x=items().find(x=>x.label==="Claude activity");x.fn();themeName="light";applyConfig();activate(__s.web);openFile("P:\\\\web-shop\\\\src\\\\checkout.js");return true})()`,
  );
  await sleep(2500);
  await shot("main-light");
  console.log(
    JSON.stringify(
      await js(
        `({title:document.title,cards:[...document.querySelectorAll(".card")].map(c=>c.className+" | "+c.innerText.replace(/\\n/g," "))})`,
      ),
    ),
  );
  c.close();
})().catch(e => {
  console.error(e.message);
  process.exit(1);
});
