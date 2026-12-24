// My machines: page rules without a window. node tests/test-machines.js
"use strict";
if (!globalThis.crypto) globalThis.crypto = require("crypto").webcrypto; // Node 18
const { read, core } = require("./source.js"),
  M = require("../web/machines-model.js");
let pass = 0,
  fail = 0;
const T = (n, ok) => {
  ok ? pass++ : (fail++, console.log("FAIL " + n));
};
const S = "ssh:abcd1234:";
T("parse", M.parse(S + "/a").mid === "abcd1234" && M.parse(S + "/a").path === "/a");
for (const bad of ["", null, "C:\\x", "ssh:ABCD1234:/a", "ssh:abcd1234:a", "ssh:abc:/a", "ssh:abcd12345:/a"])
  T("not a machine path: " + bad, M.parse(bad) === null);
T("join", M.join(S + "/", "b") === S + "/b" && M.join(S + "/a/", "b") === S + "/a/b" && M.join("C:\\x", "b") === "");
T("a backslash is part of the name", M.leaf(S + "/a/b\\c") === "b\\c" && M.dir(S + "/a/b\\c") === S + "/a");
T("dir of the top", M.dir(S + "/a") === S + "/" && M.dir(S + "/") === S + "/");
T(
  "links stay on the machine",
  M.link(S + "/a/b.md", "../../../etc/x") === S + "/etc/x" &&
    M.link(S + "/a/b.md", "c.md") === S + "/a/c.md" &&
    M.link(S + "/a/b.md", "/C:/Windows/x") === S + "/C:/Windows/x",
);
T("ids of machine tabs", M.nextId([]) === M.ID_BASE + 1 && M.nextId([5, M.ID_BASE + 7]) === M.ID_BASE + 8);
T(
  "slots are 6 safe letters",
  [...Array(200)].every(() => /^[a-z0-9]{6}$/.test(M.slot())),
);
T(
  "saved tabs: odd entries dropped",
  M.cleanTabs([
    { mid: "abcd1234", slot: "abc123", name: 5 },
    { mid: "x", slot: "abc123" },
    { mid: "abcd1234", slot: "a;b123" },
    null,
    7,
  ]).length === 1 && M.cleanTabs("x").length === 0,
);
const src = f => read("web/" + f),
  cs = read("app/Machines.cs");
T("same number range as the window", cs.includes("1900000000") && M.ID_BASE === 1900000000);
for (const f of ["machines.js", "machines-boot.js"]) {
  const s = src(f);
  T(
    f + ": innerHTML only for our own icons",
    (s.match(/innerHTML\s*=/g) || []).length === (s.match(/innerHTML\s*=\s*svg\("/g) || []).length &&
      !/insertAdjacentHTML|outerHTML|document\.write/.test(s),
  );
  T(
    f + ": icon buttons have a tooltip and a name",
    (s.match(/innerHTML=svg\(/g) || []).length ===
      (s.match(/setAttribute\("aria-label","(Close"|More actions for ")/g) || []).length,
  );
}
const app = core(),
  ag = src("ui-agent.js");
T("machine tabs are not saved with the PC's tabs", /list:tabs\.filter\((\w+)=>!\1\.machine\)/.test(app));
T("machine folders are not watched by the window", /\.filter\((\w+)=>!MPath\.is\(\1\)\)/.test(app));
T(
  "workspaces and the phone page leave machines out",
  /!(\w+)\.ended&&!\1\.machine/.test(src("workspaces.js")) &&
    (src("remote.js").match(/!(\w+)\.ended&&!\1\.machine/g) || []).length >= 2,
);
T(
  "agents: no machine tab in lists, lookups or snapshots; no picture",
  (ag.match(/!\w+\.machine|\w+\.machine\|\||\.machine\?/g) || []).length >= 5 && ag.includes("Machines.visible()"),
);
console.log(pass + "/" + (pass + fail) + " passed");
process.exit(fail ? 1 : 0);
