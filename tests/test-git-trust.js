// Git only in folders the user allowed: the page part (web/git-trust.js) with a tiny fake page, and rules checked as text.
//   node tests/test-git-trust.js
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm"),
  root = path.join(__dirname, "..");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n, x === undefined ? "" : JSON.stringify(x));
};
const { WINDOW, read, raw, ui } = require("./source.js");
class El {
  constructor(t) {
    this.tag = t;
    this.kids = [];
    this.attrs = {};
    this._t = "";
    this.className = "";
  }
  set textContent(v) {
    this._t = String(v);
    this.kids = [];
  }
  get textContent() {
    return this._t + this.kids.map(k => k.textContent).join(" ");
  }
  append(...a) {
    this.kids.push(...a);
  }
  appendChild(a) {
    this.kids.push(a);
  }
  setAttribute(k, v) {
    this.attrs[k] = v;
  }
  all(f) {
    return this.kids.flatMap(k => [...(f(k) ? [k] : []), ...k.all(f)]);
  }
  querySelector(s) {
    const c = s.replace(".", "");
    return this.all(k => (" " + k.className + " ").includes(" " + c + " "))[0] || null;
  }
}
const sent = [],
  toasts = [];
let now = 1000,
  gits = 0,
  passed = 0;
const ctx = {
  document: { createElement: t => new El(t) },
  performance: { now: () => now },
  J: o => sent.push(o),
  cleanText: (s, n) => String(s).slice(0, n),
  leaf: p => p.split("\\").pop(),
  toast: (t, k) => toasts.push([t, k]),
  exGit: () => gits++,
  EX: { panel: "changes", root: "C:\\p" },
  settingsSections: [
    ["appearance", "A"],
    ["keys", "K"],
  ],
  settingsPages: {},
  route: () => {
    passed++;
  },
};
ctx.window = ctx;
vm.createContext(ctx);
vm.runInContext(raw("web/git-trust.js"), ctx);
const box = new El("div");
ctx.gitTrustAsk(box, { top: "C:\\work\\<b>x", nonce: "n1" });
const btn = box.all(k => k.tag === "button")[0];
ok(
  "the question: calm text, the folder as text, one button",
  /Show changes in this folder\?/.test(box.textContent) &&
    /Git can start programs that the folder's own settings name\. Do this only for folders you trust\./.test(
      box.textContent,
    ) &&
    box.textContent.includes("C:\\work\\<b>x") &&
    btn.textContent === "Show changes for this folder",
);
ok("showing it sends nothing", sent.length === 0);
now += 600;
btn.onclick({ isTrusted: false });
ok("a click made by a script does nothing", sent.length === 0);
now = 1200;
btn.onclick({ isTrusted: true });
ok("a click in the first half second does nothing", sent.length === 0);
now = 1600;
btn.onclick({ isTrusted: true });
btn.onclick({ isTrusted: true });
ok(
  "a real click sends the ticket, once",
  sent.length === 1 && sent[0].t === "gitTrust" && sent[0].nonce === "n1" && Object.keys(sent[0]).length === 2,
  sent,
);
{
  const b2 = new El("div");
  now = 1700;
  ctx.gitTrustAsk(b2, { top: "C:\\work\\<b>x", nonce: "n2" });
  b2.all(k => k.tag === "button")[0].onclick({ isTrusted: true });
  ok("drawn again for the same folder: no new waiting time", sent.length === 2 && sent[1].nonce === "n2");
}
{
  const b3 = new El("div");
  ctx.gitTrustAsk(b3, { top: "C:\\other", nonce: "n3" });
  b3.all(k => k.tag === "button")[0].onclick({ isTrusted: true });
  ok("another folder waits again", sent.length === 2);
}
{
  const b4 = new El("div"),
    three = ["a", "b", "c"].map(n => ({ name: n + "/<i>", ask: { top: "C:\\m\\" + n, nonce: "m" + n } })),
    go = b => b.all(k => k.tag === "button")[0],
    n0 = sent.length;
  ctx.gitTrustMany(b4, three);
  ok(
    "several projects: one question, every name as text, a tick for each",
    /Allow git in these 3 projects\?/.test(b4.textContent) &&
      b4.textContent.includes("b/<i>") &&
      b4.all(k => k.tag === "input" && k.checked).length === 3 &&
      go(b4).textContent === "Allow git in 3 projects",
  );
  go(b4).onclick({ isTrusted: true });
  now += 600;
  go(b4).onclick({ isTrusted: false });
  ok("several projects: no early click, no click by a script", sent.length === n0);
  const second = b4.all(k => k.tag === "input")[1];
  second.checked = false;
  second.onchange();
  const b5 = new El("div");
  ctx.gitTrustMany(b5, three);
  ok("a tick that was taken away stays away when drawn again", go(b5).textContent === "Allow git in 2 projects");
  go(b5).onclick({ isTrusted: true });
  go(b5).onclick({ isTrusted: true });
  ok(
    "only the ticked ones are sent, once",
    sent.length === n0 + 1 && JSON.stringify(sent[n0]) === '{"t":"gitTrust","nonces":["ma","mc"]}',
    sent[n0],
  );
  now += 600;
  const b7 = new El("div"),
    put = b7.appendChild;
  b7.appendChild = w => {
    go(w).offsetTop = 300;
    put.call(b7, w);
  };
  ctx.gitTrustMany(b7, three);
  go(b7).onclick({ isTrusted: true });
  ok("the button moved: waits again", sent.length === n0 + 1);
  const b6 = new El("div");
  ctx.gitTrustMany(b6, [...three, { name: "d", ask: { top: "C:\\m\\d", nonce: "md" } }]);
  go(b6).onclick({ isTrusted: true });
  ok("another project in the list: waits again", sent.length === n0 + 1);
}
ctx.route({ t: "gitTrusted", ok: false, why: "the folder has changed" });
ok("refused: said why, asked again", /the folder has changed/.test(toasts[0][0]) && gits === 1);
ctx.route({ t: "other" });
ok("other messages go on", passed === 1);
sent.length = 0;
const pg = ctx.settingsPages.git();
ok(
  "Settings > Git folders asks for the list",
  sent[0].t === "gitTrustList" && ctx.settingsSections.some(s => s[0] === "git" && s[1] === "Git folders"),
);
ctx.route({ t: "gitTrustList", items: [] });
ok("empty list explains itself", /No folders yet/.test(pg.textContent));
ctx.route({ t: "gitTrustList", items: [{ top: "C:\\work\\a" }, { top: 5 }, null] });
const rm = pg.all(k => k.tag === "button");
ok(
  "one row per folder with Remove",
  rm.length === 1 && rm[0].textContent === "Remove" && /C:\\work\\a/.test(pg.textContent),
);
rm[0].onclick({ isTrusted: true });
ok("Remove names the folder", sent.at(-1).t === "gitTrustRemove" && sent.at(-1).top === "C:\\work\\a");

{
  // the start form of a watcher
  sent.length = 0;
  const fb = new El("div");
  fb.isConnected = true;
  let folders = [];
  const fm = ctx.gitTrustForm(fb, () => folders);
  ok("form: another level or no folder asks nothing", sent.length === 0);
  folders = ["C:\\a", "C:\\b"];
  fm.ask();
  ok(
    "form: only asks which folders are open, no permission",
    sent.length === 1 && sent[0].t === "gitAskFor" && sent[0].cwds.length === 2,
  );
  now = 5000;
  ctx.route({ t: "gitAskFor", asks: [{ top: "C:\\a", nonce: "a" }, { top: "C:\\b", nonce: "b" }, null] });
  let bs = fb.all(k => k.tag === "button");
  ok(
    "form: one question per folder, in the form",
    bs.length === 2 && /Do this only for folders you trust/.test(fb.textContent),
  );
  bs[0].onclick({ isTrusted: true });
  now = 5600;
  bs[0].onclick({ isTrusted: false });
  ok("form: too early or by a script does nothing", sent.length === 1);
  bs[0].onclick({ isTrusted: true });
  ok("form: a real click sends that folder's ticket", sent.length === 2 && sent[1].nonce === "a");
  ctx.route({ t: "gitTrusted", ok: true });
  ok("form: asks again what is left", sent.at(-1).t === "gitAskFor");
  ctx.route({ t: "gitAskFor", asks: [{ top: "C:\\b", nonce: "b2" }] });
  bs = fb.all(k => k.tag === "button");
  const n0 = sent.length;
  bs[0].onclick({ isTrusted: true });
  ok("form: a button that moved up waits again", bs.length === 1 && sent.length === n0);
}

// ---- rules in the program text
const cs = ["app", "tools/chilli-cli"].flatMap(d =>
  fs
    .readdirSync(path.join(root, d))
    .filter(f => f.endsWith(".cs"))
    .map(f => [d + "/" + f, read(d + "/" + f)]),
);
// names of the files with such a text; the parts of the window class count as one file
const filesWith = pattern => {
  const names = cs
    .filter(([, text]) => pattern.test(text))
    .map(([f]) => (WINDOW.includes(path.basename(f)) ? "app/Ui.cs" : f));
  return [...new Set(names)].sort().join();
};
ok(
  "only the user's click adds a folder",
  filesWith(/GitTrust\.Add\(/) === "app/GitTrustHost.cs" &&
    (read("app/GitTrustHost.cs").match(/GitTrust\.Add\(a\.r\)/g) || []).length === 1,
);
const h = read("app/GitTrustHost.cs"),
  on = h.slice(h.indexOf("void OnGitTrustMsg"));
ok(
  "the page, the ticket, the window in front and the same folder are checked before it",
  on.indexOf("!uiMsgFromApp") > 0 &&
    [
      "!uiMsgFromApp",
      "remoteDebug && !TestHidden",
      "!OwnerIsHere()",
      "GitAllow(nonce, gate)",
      "gitAsk.Remove(nonce)",
      "gate ?? (",
      "now.Id != a.r.Id",
      "!GitTrust.Add(",
    ].every((k, i, l) => on.indexOf(k) > (i ? on.indexOf(l[i - 1]) : -1)),
);
ok("no agent, pipe or command-line file knows the message", filesWith(/gitTrust"/) === "app/GitTrustHost.cs,app/Ui.cs");
ok(
  "git runs only after the question",
  filesWith(/GitSafe\.(Status|Run)\(/) === "app/GitHistory.cs,app/RepoCheck.cs,app/Ui.cs,app/WorkTree.cs" &&
    /WorkTree\.Print\(cwd, GitTrust\.Has,/.test(read("app/UiDrive.cs")) &&
    /GitSafe\.Status\(cwd, GitTrust\.Has,/.test(ui()),
);
ok("the Git view asks first too", /if \(!GitTrust\.Has\(repo\)\) \{ why = "ask"/.test(read("app/GitHistoryHost.cs")));
ok(
  "the old key is gone",
  !["app", "web"].some(d =>
    fs.readdirSync(path.join(root, d)).some(f => /\.(cs|js|html)$/.test(f) && read(d + "/" + f).includes("trustRepos")),
  ),
);
// (a full path into a system folder of macOS is not a bare name)
const bare = s => s.match(/new ProcessStartInfo\(\s*"(?!\/(?:usr\/)?s?bin\/[\w-]+")[^"]*"/g);
ok(
  "the bare name rule",
  ["git", "sh", "/tmp/x", "/bin/../tmp/x", "/usr/local/bin/git", "./sh", ""].every(p =>
    bare('new ProcessStartInfo("' + p + '")'),
  ) && ["/bin/sh", "/usr/bin/open", "/usr/sbin/lsof"].every(p => !bare('new ProcessStartInfo("' + p + '")')),
);
for (const [f, s] of cs) {
  const m = bare(s);
  ok(f + ": no program is started by its bare name", !m, m);
}
ok(
  "session programs get a full path",
  /commandLine = ProgPath\.CommandLine\(commandLine\);[\s\S]*CreateProcessW\(/.test(read("app/Pty.cs")),
);
{
  const p = read("app/Program.cs");
  ok(
    "window and host leave the start folder, after the launch paths were read",
    (p.match(/ProgPath\.LeaveStartFolder\(\)/g) || []).length === 2 &&
      p.indexOf("LaunchArgs.Parse(args)") < p.lastIndexOf("LeaveStartFolder()") &&
      p.lastIndexOf("LeaveStartFolder()") < p.indexOf("RunUi(req);"),
  );
}
console.log(pass + "/" + (pass + fail) + " passed");
process.exit(fail ? 1 : 0);
