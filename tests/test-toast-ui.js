// One toast element and one toast() for every kind and for toasts sent by the host. Run by scripts/test-toast.ps1.
"use strict";
const { connect } = require("./cdp.js");
const fs = require("fs"),
  path = require("path");
const a = process.argv.slice(2),
  arg = (k, d) => {
    const i = a.indexOf("--" + k);
    return i >= 0 ? a[i + 1] : d;
  };
const { port } = require("./test-profile.js")("toast"),
  shots = arg("shots", ""),
  tag = arg("tag", "1400");
if (!process.env.CHILLI_GUARD_EXE) {
  console.error("set CHILLI_GUARD_EXE");
  process.exit(2);
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  console.log((c ? "PASS " : "FAIL ") + n + (x !== undefined ? "  " + JSON.stringify(x).slice(0, 300) : ""));
};
(async () => {
  const c = await connect(port);
  const E = c.evaluate;
  try {
    if (!(await E("String(CFG.claude&&CFG.claude.command).includes('fake-claude.js')"))) {
      console.error("refusing: not the toast test profile");
      process.exit(2);
    }
    if (shots) fs.mkdirSync(shots, { recursive: true });
    await E("(document.querySelector('#htour')&&document.querySelector('#htour').classList.remove('on'),true)");
    ok("exactly one #toast element", (await E("document.querySelectorAll('#toast').length")) === 1);
    ok(
      "toast element is a polite live region",
      await E(
        "(()=>{const t=document.querySelector('#toast');return t.getAttribute('role')==='status'&&t.getAttribute('aria-live')==='polite'})()",
      ),
    );
    // one CSS source: every stylesheet rule that targets #toast comes from index.html's style block or the
    // documented preview side rule; no other file restyles it
    const rules = await E(
      `(()=>{const out=[];for(const s of document.styleSheets){let r;try{r=s.cssRules}catch(e){continue}for(const x of r){const t=x.cssText||"";if(/#toast/.test(t))out.push((s.href||"inline").split("/").pop()+": "+t.slice(0,80))}}return out})()`,
    );
    ok(
      "#toast is styled only by index.html [+ preview.css position rule]",
      rules.every(r => /^(inline|index\.html)|^preview\.css: body\.pvside/.test(r)),
      rules,
    );
    const kinds = [
      ["info", "No session is waiting for you", ""],
      ["err", "Launcher not started: --dangerously-skip-permissions is not on the allow-list", "err"],
      ["ok", "Saved README.md", "ok"],
    ];
    for (const [k, text, cls] of kinds) {
      await E(`(toast(${JSON.stringify(text)}),true)`);
      await sleep(350);
      const st = await E(
        `(()=>{const t=document.querySelector('#toast'),cs=getComputedStyle(t),b=getComputedStyle(t,'::before');return{cls:t.className,disp:cs.display,font:cs.fontFamily,bg:cs.backgroundColor,rail:b.backgroundImage+'|'+b.backgroundColor,w:b.width,text:t.textContent}})()`,
      );
      ok(
        "toast " + k + ": shown with the batch-7 style (mono font, rail)",
        st.disp === "block" && /JetBrains Mono/.test(st.font) && st.w === "3px" && st.text === text,
        st,
      );
      ok("toast " + k + ": kind class", cls ? st.cls.split(" ").includes(cls) : !/\b(err|ok)\b/.test(st.cls), st.cls);
      if (shots) await c.shot(path.join(shots, `toast-${k}-${tag}.png`));
    }
    // host path: the C# side posts {t:"toast"} (route) -> same element, same style
    await E(
      `(route({t:"toast",text:"Claude options or first message refused (not allowed); the session started without them"}),true)`,
    );
    await sleep(300);
    ok(
      "host-sent toast goes through toast() (error rail)",
      await E("document.querySelector('#toast').classList.contains('err')"),
    );
    // other paths: pages that call the global toast() (workspaces, remote, preview, help, panes) share it: no own implementation
    ok(
      "no second toast implementation on window",
      await E("typeof window.showToast==='undefined'&&document.querySelectorAll('.toast,[class*=toast]').length===0"),
    );
    await E("(document.querySelector('#toast').click(),true)");
    await sleep(200);
    ok("click dismisses", await E("!document.querySelector('#toast').classList.contains('on')"));
  } catch (e) {
    fail++;
    console.log("FAIL exception " + e.message);
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed (" + tag + ")");
  process.exit(fail ? 1 : 0);
})();
