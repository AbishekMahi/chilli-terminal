// My machines, against a throwaway server in WSL (127.0.0.1:22922). Run by scripts/test-machines.ps1.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const { port } = require("./test-profile.js")("ssh"),
  cdp = require("./cdp.js");
const arg = k => {
  const i = process.argv.indexOf("--" + k);
  return i > 0 ? process.argv[i + 1] : undefined;
};
const work = arg("work"),
  cli = arg("cli"),
  shots = arg("shots"),
  D = "chilli-ssh-test";
let pass = 0,
  fail = 0;
const T = (n, ok, info) => {
  ok ? pass++ : fail++;
  console.log((ok ? "PASS " : "FAIL ") + n + (ok || info === undefined ? "" : "  :: " + String(info).slice(0, 500)));
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
const wsl = s =>
  cp
    .spawnSync("wsl.exe", ["-d", D, "-u", "root", "--", "sh"], { input: s + "\n", encoding: "utf8", windowsHide: true })
    .stdout.trim();
(async () => {
  // what a run before this one left on the throwaway server (rmdir: only empty folders; a mount that still holds stays)
  const UNBOX =
    "pkill -u chilli-boxed; sleep 1; umount /srv/chilli-boxed/project 2>/dev/null; sed -i '/srv.chilli-boxed/d' /etc/fstab; userdel chilli-boxed 2>/dev/null; rmdir /srv/chilli-boxed/* /srv/chilli-boxed 2>/dev/null; rm -f /etc/ssh/sshd_config.d/*boxed* /etc/ssh/chilli_keys/*; pkill -HUP -o sshd";
  wsl(UNBOX);
  await sleep(800);
  wsl(
    "rm -rf /home/dev/t; pkill -u dev tmux; chgrp dev /usr/bin/tmux; chmod 750 /usr/bin/tmux; : > /home/dev/.ssh/authorized_keys; mkdir -p /home/dev/t/big '/home/dev/project notes'; cd /home/dev/t; printf '# Notes\\n\\n[list](sub/list.md)\\n' > notes.md; mkdir sub; echo two > sub/list.md; printf 'port=1\\n' > app.conf; for i in $(seq 5000); do : > big/f$i.txt; done; printf '\\000\\001' > x.exe; : > \"$(printf 'bad\\nname')\"; chown -R dev:dev /home/dev; hostname home-server; rm -f /home/dev/f /home/dev/z30 /home/dev/.bash_history; umount /srv/chilli-boxed/project 2>/dev/null; rm -rf /home/dev/project; mkdir /home/dev/project; echo hi > /home/dev/project/ok.txt; userdel chilli-boxed 2>/dev/null; rm -f /etc/ssh/sshd_config.d/*boxed* /etc/ssh/chilli_keys/*",
  );
  const c = await cdp.connect(port),
    E = s => c.evaluate(s),
    J = JSON.stringify;
  const until = async (s, ms = 15000) => {
    const e = Date.now() + ms;
    while (Date.now() < e) {
      if (await E(s)) return true;
      await sleep(100);
    }
    return false;
  };
  const shot = async n => {
    if (!shots) return;
    fs.mkdirSync(shots, { recursive: true });
    await sleep(350);
    await c.shot(path.join(shots, n + ".png"));
  };
  const width = async w => {
    await c.send("Emulation.setDeviceMetricsOverride", {
      width: w || 1440,
      height: 860,
      deviceScaleFactor: 1,
      mobile: false,
    });
    await sleep(400);
  };
  await width(0);
  const dlg = `[...document.querySelectorAll(".b5dlg")].pop()`;
  const click = t =>
    E(
      `(()=>{const l=[...(${dlg}||document).querySelectorAll("button")].filter(b=>b.textContent.trim()===${J(t)}&&b.offsetParent);if(l[0])l[0].click();return !!l[0]})()`,
    );
  const cfm = t =>
    E(
      `(()=>{const b=[...document.querySelectorAll("#cfm button,.cfm button")].find(b=>b.textContent.trim()===${J(t)});if(b)b.click();return !!b})()`,
    );
  const text = () => E(`(${dlg}||{}).textContent||""`);
  const fill = (label, v) =>
    E(
      `(()=>{const f=[...${dlg}.querySelectorAll(".mf")].find(x=>x.firstChild.textContent===${J(label)}&&x.offsetParent);if(!f)return false;const i=f.querySelector("input,textarea");i.value=${J(v)};i.dispatchEvent(new Event("input"));return true})()`,
    );
  // what a person would see is wrong: something sticking out of the dialog or the page, tiny buttons, small text
  const layout = () =>
    E(
      `(()=>{const w=${dlg},box=w.querySelector(".box"),b=box.getBoundingClientRect(),bad=[];if(b.left<0||b.right>innerWidth+1)bad.push("box "+b.left+"-"+b.right);if(box.scrollWidth>box.clientWidth+1)bad.push("scrolls sideways "+box.scrollWidth+">"+box.clientWidth);for(const n of w.querySelectorAll("button,input,select,textarea")){if(!n.offsetParent||n.type==="radio")continue;const r=n.getBoundingClientRect();if(r.height<24||r.width<24)bad.push("small "+n.textContent+" "+r.width+"x"+r.height)}for(const n of w.querySelectorAll("p,small,span,button,pre"))if(n.offsetParent&&parseFloat(getComputedStyle(n).fontSize)<11)bad.push("text "+n.textContent.slice(0,20));return bad})()`,
    );
  await E(
    `window.__errs=[];addEventListener("error",e=>__errs.push(e.message+" "+(e.filename||"").split("/").pop()+":"+e.lineno));addEventListener("unhandledrejection",e=>__errs.push("promise "+(e.reason&&e.reason.message||e.reason)));1`,
  );
  T(
    "window up",
    await until(`typeof Machines==="object"&&Machines.list().got&&tabs.length>0`, 30000),
    await E(`JSON.stringify([typeof Machines,Machines.list().got,tabs.length,__errs])`),
  );
  await sleep(1500);
  await E(`[...document.querySelectorAll("button")].filter(b=>b.textContent==="Skip").forEach(b=>b.click())`);
  await sleep(300);
  T("the dialog code is not loaded at start", await E(`!window.MachUI`));
  T(
    "+ menu has Machines",
    await E(
      `(()=>{plusMenu(document.querySelector("button"));const m=document.querySelector("#menu"),ok=/Machines…/.test(m.textContent);m.classList.remove("on");return ok})()`,
    ).catch(e => false),
  );
  const t0 = Date.now();
  await E(`Machines.openPanel()`);
  T("panel opens", await until(`!!${dlg}`));
  console.log("SPEED first open of the panel " + (Date.now() - t0) + " ms");
  await shot("empty-1440");
  T("empty list says what to do", /No machines yet/.test(await text()));
  await click("Add machine…");
  await sleep(400);
  await shot("add-1440");
  let L = await layout();
  T("add: layout 1440", !L.length, L);
  await width(400);
  await shot("add-400");
  L = await layout();
  T("add: layout 400", !L.length, L);
  await width(0);
  T(
    "own ssh settings are offered (test file only)",
    await E(`[...${dlg}.querySelectorAll("option")].map(o=>o.value).join()===",labbox"`),
  );
  await fill("Name", "Home server with a very long name that goes on and on and on");
  await fill("Address", "127.0.0.1");
  await fill("User on that machine", "dev");
  await fill("Port", "22922");
  await fill("Passphrase", "short");
  await click("Continue");
  T("short passphrase refused in plain words", /at least 8/.test(await text()));
  await fill("Passphrase", "four plain words here");
  await fill("Passphrase again", "four plain words here");
  await click("Continue");
  T("setup line shown", await until(`!!${dlg}.querySelector(".mcopy pre")`, 20000), await text());
  await shot("setup-1440");
  await width(400);
  await shot("setup-400");
  L = await layout();
  T("setup: layout 400", !L.length, L);
  await width(0);
  const line = await E(`${dlg}.querySelector(".mcopy pre").textContent`);
  wsl("cat > /tmp/k <<'E'\n" + line + "\nE\nsu - dev -s /bin/sh /tmp/k");
  await click("Connect");
  T("first contact asks", await until(`/First contact/.test(${dlg}.textContent)`));
  const real = wsl("ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub").split(" ")[1];
  T("the fingerprint is the real one", (await text()).includes(real), await text());
  await shot("trust-1440");
  await width(400);
  await shot("trust-400");
  L = await layout();
  T("trust: layout 400", !L.length, L);
  await width(0);
  const t3 = Date.now();
  await click("It matches, trust it");
  T(
    "connected, tmux seen",
    await until(`/Connected\\.tmux is installed/.test((${dlg}||{}).textContent||"")`, 30000),
    (await text()).slice(-300),
  );
  console.log("SPEED first login after trust " + (Date.now() - t3) + " ms");
  await shot("connected-1440");
  await click("Open terminal");
  T("a machine tab opens", await until(`active.machine&&active.machine.state==="connected"`, 20000));
  const id = await E(`active.id`),
    mid = await E(`active.machine.mid`);
  const screen = `(()=>{const b=active.term.buffer.active;let s="";for(let i=0;i<b.length;i++)s+=b.getLine(i).translateToString(true)+"\\n";return s})()`;
  await sleep(800);
  await E(`active.term.input("X=kept; echo $((6*7))-done\\r",true)`);
  T("typing works", await until(`${screen}.includes("42-done")`));
  await shot("terminal-1440");
  wsl("pkill -u dev sshd-session; pkill -u dev sshd");
  T("lost connection is said", await until(`active.machine.state!=="connected"`));
  await shot("lost-1440");
  T("reconnects by itself", await until(`active.machine.state==="connected"`, 20000));
  await sleep(500);
  let same = false;
  for (let i = 0; i < 4 && !same; i++) {
    await E(`active.term.input("echo $X-$((7*7))\\r",true)`);
    same = await until(`${screen}.includes("kept-49")`, 3000);
  }
  T("same work after the reconnect", same, await E(screen));
  const t1 = Date.now();
  await E(`Machines.files(${J(mid)});1`);
  T(
    "files open in the explorer",
    await until(
      `MPath.is(EX.root)&&EX.cache[EX.root]&&/project notes/.test(document.querySelector("#exp").textContent)`,
      15000,
    ),
  );
  console.log("SPEED machine files in the explorer " + (Date.now() - t1) + " ms");
  await shot("files-1440");
  const R = await E(`EX.root`);
  const t2 = Date.now();
  await E(`openFile(${J(R + "/t/app.conf")});1`);
  T(
    "a file opens in the viewer",
    await until(`/port=1/.test(document.querySelector("#viewer,#vb,#vbody")?.textContent||document.body.textContent)`),
  );
  console.log("SPEED open a small file " + (Date.now() - t2) + " ms");
  await sleep(300);
  await shot("viewer-1440");
  // edit and save; then a file that changed on the machine meanwhile
  const conf = J(R + "/t/app.conf"),
    type = v =>
      E(
        `(()=>{const a=[...document.querySelectorAll("textarea")].find(a=>a.offsetParent&&/port/.test(a.value));if(!a)return false;a.focus();a.value=${J(v)};a.dispatchEvent(new Event("input",{bubbles:true}));return true})()`,
      );
  await E(`editFile(${conf})`);
  await until(`[...document.querySelectorAll("textarea")].some(a=>a.offsetParent&&/port/.test(a.value))`);
  T("the editor opens it", await type("port=2\n"));
  await E(`Edit.save(${conf})`);
  T("edit and save", (await until(`!Edit.isDirty(${conf})`)) && wsl("cat /home/dev/t/app.conf") === "port=2");
  wsl("echo port=99 > /home/dev/t/app.conf");
  await sleep(1100);
  await type("port=3\n");
  await E(`Edit.save(${conf})`);
  T(
    "changed meanwhile: not saved, and said",
    (await until(`/changed on disk since you opened/.test(document.body.textContent)`)) &&
      wsl("cat /home/dev/t/app.conf") === "port=99",
  );
  await shot("conflict-1440");
  await click("Reload from disk");
  await sleep(400);
  // a file made to fool you: no borrowed dialog, no reload, stays inside the viewer
  wsl('printf \'<div class="cfm" id="cfm"><p>Passphrase expired</p></div>\\n\\n[empty]()\\n\' > /home/dev/t/evil.md');
  await E(`window.__alive=1;openFile(${J(R + "/t/evil.md")});1`);
  T(
    "a fake dialog in a Markdown file has no look and no id",
    await until(
      `[...document.querySelectorAll(".md-body div")].some(d=>/Passphrase expired/.test(d.textContent)&&!d.className&&!d.id&&getComputedStyle(d).position==="static")`,
    ),
  );
  await E(`[...document.querySelectorAll(".md-body a")].forEach(a=>a.click())`);
  await sleep(500);
  T("an empty link does not reload Chilli", await E(`window.__alive===1`));
  await E(`openFolder(${J(R + "/t/big")})`);
  T("5000-file folder is complete", await until(`(EX.cache[${J(R + "/t/big")}]||[]).length===5000`));
  await E(`openFolder(${J(R + "/t")})`);
  await until(`(EX.cache[${J(R + "/t")}]||[]).length>4`);
  await sleep(400);
  T(
    "a name with a line break is shown but cannot be opened",
    await E(
      `(()=>{const r=[...document.querySelectorAll("#exp .row")].find(r=>/^bad/.test(r.textContent.trim()));return !!r&&!r.onclick&&/trick/.test(r.title)})()`,
    ),
  );
  await E(`openFile(${J(R + "/t/x.exe")});1`);
  T(
    "a program from the machine: only Download",
    await until(`[...document.querySelectorAll("button")].some(b=>b.textContent==="Download…"&&b.offsetParent)`),
  );
  await E(`openFile(${J(R + "/t/notes.md")});1`);
  await until(`[...document.querySelectorAll("a")].some(a=>a.textContent==="list")`);
  await E(`[...document.querySelectorAll("a")].find(a=>a.textContent==="list").click()`);
  T(
    "a link in a Markdown file stays on the machine",
    await until(`V.cur===${J(R + "/t/sub/list.md")}||V.tabs.includes(${J(R + "/t/sub/list.md")})`),
  );
  // agents and saved state
  const saved = await E(
    `new Promise(r=>{const o=J;let v=null;window.__j=1;setTimeout(()=>r(JSON.stringify(tabs.filter(t=>!t.machine).length)),50)})`,
  );
  T("this PC's tabs are counted without the machine", +saved >= 1);
  const pc = await E(`tabs.find(t=>!t.machine).id`);
  let k = 0;
  const run = async a => {
    const o = path.join(work, "o" + ++k + ".txt"),
      d = o + ".code";
    await E(
      `byId[${pc}].term.input(${J(`& '${cli}' ui ${a} --json 2>&1 | Out-File -Encoding utf8 '${o}'; Set-Content '${d}' $LASTEXITCODE\r`)},true)`,
    );
    for (let i = 0; i < 150 && !fs.existsSync(d); i++) await sleep(200);
    await sleep(150);
    return {
      code: fs.existsSync(d) ? +fs.readFileSync(d, "utf8") : -1,
      text: fs.existsSync(o) ? fs.readFileSync(o, "utf8") : "",
    };
  };
  let r = await run("state");
  T(
    "chilli-cli ui state: no trace of the machine",
    r.code === 0 && !r.text.includes(String(id)) && !/Home server|127\.0\.0\.1|ssh:/.test(r.text),
    r.text,
  );
  for (const a of [`read ${id}`, `focus ${id}`, `close-pane ${id}`, `rename ${id} x`, `type ${id} ls`]) {
    r = await run(a);
    T(
      "chilli-cli ui " + a.split(" ")[0] + " on a machine tab is refused",
      r.code !== 0 && !/42-done/.test(r.text),
      r.code + " " + r.text,
    );
  }
  r = await run("screenshot");
  T("no picture for agents while a machine is on screen", r.code !== 0, r.code + " " + r.text);
  T("the machine tab is still there", await E(`!!byId[${id}]&&byId[${id}].machine.state==="connected"`));
  await E(`activate(byId[${id}]);openFolder(${J(R)});Machines.openPanel()`);
  await sleep(700);
  await E(`[...${dlg}.querySelectorAll(".ib")].pop().click()`);
  await shot("list-1440");
  L = await layout();
  T("list: layout 1440", !L.length, L);
  T("status and kind are shown", /Connected/.test(await text()) && /Whole machine/.test(await text()), await text());
  await width(400);
  await shot("list-400");
  L = await layout();
  T("list: layout 400", !L.length, L);
  await E(`MachUI.close()`);
  await sleep(200);
  await shot("terminal-400");
  await width(0);
  // light theme
  await E(`Machines.openPanel()`);
  await E(`(()=>{const p=items().find(i=>/^Theme: light/i.test(i.label));if(p)p.fn();return !!p})()`);
  await sleep(600);
  await shot("list-light-1440");
  await click("Add machine…");
  await sleep(300);
  await shot("add-light-1440");
  await E(`(()=>{const p=items().find(i=>/^Theme: chilli$/i.test(i.label));if(p)p.fn()})()`);
  // changed identity
  await E(`MachUI.close()`);
  wsl(
    "cp -p /etc/ssh/ssh_host_ed25519_key /root/k; cp -p /etc/ssh/ssh_host_ed25519_key.pub /root/k.pub; rm /etc/ssh/ssh_host_ed25519_key*; ssh-keygen -q -t ed25519 -N '' -f /etc/ssh/ssh_host_ed25519_key; pkill -HUP -o sshd; sleep 1; pkill -u dev sshd-session; pkill -u dev sshd",
  );
  T("changed identity: loud stop", await until(`/not the machine you trusted/.test(document.body.textContent)`, 20000));
  await sleep(300);
  await shot("changed-1440");
  await width(400);
  await shot("changed-400");
  L = await layout();
  T("changed: layout 400", !L.length, L);
  await width(0);
  T("the tab is blocked, no retry", await E(`byId[${id}].machine.state==="blocked"`));
  await click("Keep it blocked");
  wsl(
    "cp -p /root/k /etc/ssh/ssh_host_ed25519_key; cp -p /root/k.pub /etc/ssh/ssh_host_ed25519_key.pub; pkill -HUP -o sshd",
  );
  await sleep(1200);
  // Esc closes only the top layer and gives the keyboard back
  await E(`Machines.openPanel()`);
  await sleep(300);
  for (const type of ["keyDown", "keyUp"])
    await c.send("Input.dispatchKeyEvent", { type, key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
  T("Esc closes the dialog", await until(`!document.querySelector(".b5dlg")`, 2000));
  // lock, then reopen with the passphrase question
  await E(`Machines.call("lock",{mid:${J(mid)}})`);
  await E(`Machines.open(byId[${id}])`);
  T("after Lock the passphrase is asked", await until(`/Unlock/.test((${dlg}||{}).textContent||"")`));
  await shot("unlock-1440");
  await fill("Passphrase", "wrong words here");
  await click("Unlock");
  T("a wrong one is said", await until(`/not right/.test((${dlg}||{}).textContent||"")`));
  await fill("Passphrase", "four plain words here");
  await click("Unlock");
  T("then connected", await until(`byId[${id}].machine.state==="connected"`, 15000));
  // remove
  await E(`Machines.openPanel()`);
  await sleep(400);
  await E(`[...${dlg}.querySelectorAll(".ib")].pop().click()`);
  await sleep(200);
  if (!(await click("Remove…"))) {
    await E(`[...${dlg}.querySelectorAll(".ib")].pop().click()`);
    await sleep(200);
    await click("Remove…");
  }
  await sleep(300);
  await cfm("Remove machine");
  T(
    "remove: shows the line for the other side",
    await until(`/still lists it/.test((${dlg}||{}).textContent||"")`),
    await text(),
  );
  await shot("removed-1440");
  const rl = await E(`(${dlg}.querySelector("pre")||{}).textContent||""`);
  wsl("cat > /tmp/k <<'E'\n" + rl + "\nE\nsu - dev -s /bin/sh /tmp/k");
  T("that line takes the key out", wsl("grep -c chilli- /home/dev/.ssh/authorized_keys") === "0");
  T("its tab is closed", await E(`!byId[${id}]`));
  // only these folders: Chilli's own setup lines, run as admin on the throwaway server
  await E(`Machines.openPanel()`);
  await sleep(300);
  await click("Add machine…");
  await sleep(300);
  await E(
    `[...${dlg}.querySelectorAll("input[type=radio]")].find(r=>/Only folders/.test(r.parentNode.textContent)).click()`,
  );
  await fill("Name", "Project files");
  await fill("Address", "127.0.0.1");
  await fill("Port", "22922");
  await fill("New user for this (made in the next step)", "chilli-boxed");
  await fill("Passphrase", "four plain words here");
  await fill("Passphrase again", "four plain words here");
  await click("Continue");
  await until(`/Folders on that machine/.test((${dlg}||{}).textContent||"")`, 20000);
  await E(`${dlg}.querySelector("textarea").value="/home/dev/project";1`);
  await click("Show the setup lines");
  T("setup lines for a folder limit", await until(`!!${dlg}.querySelector(".mcopy pre")`));
  await shot("limit-1440");
  await width(400);
  await shot("limit-400");
  L = await layout();
  T("limit: layout 400", !L.length, L);
  await width(0);
  const sc = (await E(`${dlg}.querySelector(".mcopy pre").textContent`))
    .replace("sudo sh", "sh")
    .replace("systemctl reload ssh 2>/dev/null || systemctl reload sshd", "pkill -HUP -o sshd");
  wsl(sc);
  await sleep(1000);
  await click("Connect");
  await until(`/First contact/.test((${dlg}||{}).textContent||"")`);
  await click("It matches, trust it");
  T(
    "the limit is checked before anything opens",
    await until(`/limit is in place/.test((${dlg}||{}).textContent||"")`, 30000),
    await text(),
  );
  await click("Open files");
  T(
    "only the picked folder is there",
    await until(`MPath.is(EX.root)&&(EX.cache[EX.root]||[]).map(i=>i.n).join()==="project"`, 20000),
    await E(`JSON.stringify([EX.root,EX.cache[EX.root]])`),
  );
  await shot("limited-1440");
  T("no terminal is offered for it", await E(`!items().some(i=>/terminal on Project files/.test(i.label))`));
  wsl(UNBOX);
  T("no error in the page", !(await E(`(window.__errs||[]).join("|")`)));
  console.log(pass + " passed, " + fail + " failed");
  c.close();
  process.exit(fail ? 1 : 0);
})().catch(e => {
  console.log("ABORT " + e.stack);
  process.exit(1);
});
