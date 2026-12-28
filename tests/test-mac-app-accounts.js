// The real Mac app with account folders, Codex conversations that come back and the setting for Claude's conversations.
// Stand-ins only: a script for claude and a small program called codex that keeps its conversation file open, as Codex does.
//   node tests/test-mac-app-accounts.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process"),
  os = require("os");

const bin = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), "chilli-acc-bin-")));
const t = require("./mac-app.js").create("accounts", {
  config: { startPage: false, help: { tourDone: true } },
  env: { PATH: [bin, path.dirname(process.execPath), "/usr/bin", "/bin", "/usr/sbin", "/sbin"].join(":") },
});
const { ok, step, ev, until, click, sees, put } = t;
const J = JSON.stringify;
const read = f => (fs.existsSync(f) ? fs.readFileSync(f, "utf8") : "");

// writes a record below the account folder, as Claude Code does, and says which account and words it got
const fakeClaude = `"use strict";
const fs = require("fs"), path = require("path");
const a = process.argv.slice(2), at = a.indexOf("--session-id"), back = a.indexOf("--resume");
const sid = a[(at >= 0 ? at : back) + 1];
const dir = process.env.CLAUDE_CONFIG_DIR;
const root = dir ? path.join(dir, "projects") : process.env.CHILLI_CLAUDE_PROJECTS;
const folder = path.join(root, process.cwd().replace(/[^A-Za-z0-9]/g, "-"));
fs.mkdirSync(folder, { recursive: true });
const given = a.indexOf("--settings");
const keep = given >= 0 ? JSON.parse(fs.readFileSync(a[given + 1], "utf8")).cleanupPeriodDays : undefined;
console.log("KEEP=" + (keep || "-"));
fs.appendFileSync(path.join(folder, sid + ".jsonl"), '{"type":"user","message":{"role":"user","content":"hi"}}\\n');
console.log("FAKECLAUDE account=" + (dir ? path.basename(dir) : "-") + " " + (back >= 0 ? "resumed " : "new ") + sid);
setInterval(() => {}, 1 << 30);
`;
const fakeCodex = `
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <sys/stat.h>
int main(int argc, char **argv) {
  const char *set = getenv("CODEX_HOME");
  char home[2000], dir[2200], file[2400], cwd[2000], part[2200];
  snprintf(home, sizeof home, "%s%s", set ? set : getenv("HOME"), set ? "" : "/.codex");
  // Chilli's shell hook may add "-c developer_instructions=..." before the words
  int resumed = argc >= 3 && !strcmp(argv[argc - 2], "resume");
  const char *id = resumed ? argv[argc - 1] : getenv("FAKE_ID") ? getenv("FAKE_ID") : "0199aaaa-0000-7000-8000-000000000001";
  const char *steps[] = {"", "/sessions", "/sessions/2026", "/sessions/2026/12", "/sessions/2026/12/28"};
  for (int i = 0; i < 5; i++) { snprintf(part, sizeof part, "%s%s", home, steps[i]); mkdir(part, 0700); }
  snprintf(dir, sizeof dir, "%s", part);
  snprintf(file, sizeof file, "%s/rollout-2026-12-28T10-00-00-%s.jsonl", dir, id);
  if (resumed && access(file, F_OK)) { puts("FAKECODEX no such conversation"); return 1; }
  FILE *f = fopen(file, "a");
  if (!f || !getcwd(cwd, sizeof cwd)) return 1;
  if (!resumed) fprintf(f, "{\\"type\\":\\"session_meta\\",\\"payload\\":{\\"id\\":\\"%s\\",\\"cwd\\":\\"%s\\",\\"source\\":\\"cli\\"}}\\n", id, cwd);
  fflush(f);
  const char *slash = set ? strrchr(set, '/') : NULL;
  printf("FAKECODEX account=%s %s %s\\n", slash ? slash + 1 : "-", resumed ? "resumed" : "new", id);
  fflush(stdout);
  for (;;) pause();
}
`;
fs.writeFileSync(path.join(bin, "fake-claude.js"), fakeClaude);
fs.writeFileSync(path.join(bin, "codex.c"), fakeCodex);
// Chilli knows Claude by the name of its program, so the script runs below one that is called claude
fs.writeFileSync(
  path.join(bin, "claude.c"),
  `#include <unistd.h>
#include <sys/wait.h>
int main(int argc, char **argv) {
  char *a[64] = {${J(process.execPath)}, ${J(path.join(bin, "fake-claude.js"))}};
  for (int i = 1; i < argc && i < 60; i++) a[i + 1] = argv[i];
  int p = fork();
  if (!p) { execv(a[0], a); _exit(1); }
  waitpid(p, 0, 0);
  return 0;
}`,
);
cp.execFileSync("/usr/bin/cc", ["-o", path.join(bin, "claude"), path.join(bin, "claude.c")], { windowsHide: true });
cp.execFileSync("/usr/bin/cc", ["-o", path.join(bin, "codex"), path.join(bin, "codex.c")], { windowsHide: true });
fs.writeFileSync(
  path.join(t.roaming, "config.json"),
  J({
    startPage: false,
    help: { tourDone: true },
    claude: { command: `'${path.join(bin, "claude")}'`, args: "" },
  }),
);

const folder = name => {
  const d = path.join(t.root, name);
  fs.mkdirSync(d, { recursive: true });
  return d;
};
const saved = () => {
  try {
    return JSON.parse(read(path.join(t.roaming, "tabs.json")));
  } catch {
    return [];
  }
};
const entry = id => saved().find(x => x.id === id) || {};
const launch = l => ev(`(()=>{const x=runLauncher(${J(l)});return x?x.id:0})()`);
const WORK_ID = "0199aaaa-0000-7000-8000-000000000001",
  OWN_ID = "0199bbbb-0000-7000-8000-000000000002";

async function main() {
  const claudeWork = folder("claude-work"),
    claudeGone = folder("claude-gone"),
    codexWork = folder("codex-work"),
    cwd = t.work;
  await t.start();
  const first = await ev("active.id");
  await t.prompt(first);
  let work, gone, codex, plain, sid;

  await step("accounts", async () => {
    work = await launch({ name: "Work", folder: cwd, kind: "claude", cmd: "", account: claudeWork });
    ok("claude gets the account folder", await sees(work, "FAKECLAUDE account=claude-work new "), await t.screen(work));
    sid = /new ([0-9a-f-]{36})/.exec((await t.screen(work)).replace(/\n/g, ""))?.[1];
    ok(
      "the session shows its account",
      await until(`$('#cAccount')?.title===${J("Account folder: " + claudeWork)}`),
      await ev("$('#chips').textContent"),
    );
    const other = await launch({ name: "Mine", folder: cwd, kind: "claude", cmd: "" });
    ok("a session without one keeps the usual account", await sees(other, "FAKECLAUDE account=- new "));
    ok(
      "account and conversation are saved",
      await t.waitFor(() => entry(work).account === claudeWork && entry(work).sid === sid, 30000),
      entry(work),
    );
    const icon = `sessIcon(byId[${other}])`;
    ok("a Claude session has Claude's icon", (await ev(icon)) === "claude");
    await until(`byId[${other}].claudeSeen===true`, 15000);
    await put(other, "\x03");
    ok("Claude has ended: it is a shell now", await until(icon + '==="term"', 25000), await ev(icon));
    ok("and the list says Shell", await until(`ListView.state(byId[${other}])[1]==="Shell"`, 5000));
    await put(other, "claude --session-id " + OWN_ID + "\r");
    ok("Claude runs again: its icon is back", await until(icon + '==="claude"', 15000), await ev(icon));
    gone = await launch({ name: "Old", folder: cwd, kind: "claude", cmd: "", account: claudeGone });
    ok("a second account beside it", await sees(gone, "FAKECLAUDE account=claude-gone new "));
    await t.waitFor(() => entry(gone).sid, 30000);
    const none = await launch({
      name: "None",
      folder: cwd,
      kind: "claude",
      cmd: "",
      account: path.join(t.root, "not-there"),
    });
    ok("a folder that is not there is said", await sees(none, "is not there, so this session was not started"));
    ok("and nothing is started with another account", !(await t.screen(none)).includes("FAKECLAUDE"));
  });

  await step("how long a session Chilli starts keeps conversations", async () => {
    ok(
      "a year when the user's settings say nothing",
      (await t.screen(work)).includes("KEEP=365"),
      await t.screen(work),
    );
    const own = folder("claude-own");
    fs.writeFileSync(path.join(own, "settings.json"), '{"cleanupPeriodDays": 7}');
    const id = await launch({ name: "Own", folder: cwd, kind: "claude", cmd: "", account: own });
    ok("the user's own number counts", await sees(id, "KEEP=-"), await t.screen(id));
  });

  await step("an account is never swapped for the usual one", async () => {
    const before = await ev("tabs.length");
    ok(
      "a launcher whose command is not claude or codex is refused",
      (await launch({ name: "Other", folder: cwd, kind: "command", cmd: "env codex", account: codexWork })) === 0 &&
        (await ev("tabs.length")) === before,
    );
    const config = path.join(t.roaming, "config.json"),
      text = read(config);
    fs.writeFileSync(config, J({ ...JSON.parse(text), shell: "/bin/tcsh" }));
    ok("the other shell is set", await until("CFG.shell==='/bin/tcsh'"));
    const id = await launch({ name: "Tcsh", folder: cwd, kind: "claude", cmd: "", account: claudeWork });
    ok("an account in a shell that may not set it is refused", await sees(id, "needs zsh, bash, fish or sh"));
    ok("and no claude starts", !(await t.screen(id)).includes("FAKECLAUDE"));
    await ev(`(closeTab(byId[${id}]),true)`);
    fs.writeFileSync(config, text);
    await until("CFG.shell!=='/bin/tcsh'");
  });

  await step("another account from the + menu", async () => {
    await ev("(plusMenu($('#bNew')),true)");
    await click("[...document.querySelectorAll('#menu>div')].find(x=>x.textContent==='Claude with another account…')");
    await until("$('#pal').classList.contains('on')");
    await t.type("Side Job");
    await t.key("enter");
    ok("a name is enough: Claude opens with it", await until("active&&active.name==='Claude side-job'", 10000));
    const id = await ev("active.id"),
      made = path.join(t.home, ".claude-side-job");
    ok("with an account of its own", await sees(id, "FAKECLAUDE account=.claude-side-job new "), await t.screen(id));
    ok("only the user can read its folder", (fs.statSync(made).mode & 0o777) === 0o700);
    ok(
      "the folder of the usual account is no other account",
      (await ev("launcherProblem({kind:'claude',account:'~/.claude'})")).includes("usual account"),
    );
    ok("nothing dims the window", !(await ev("$('#veil').classList.contains('on')")));
    await ev("(plusMenu($('#bNew')),true)");
    ok("it stays in the + menu", await ev("$('#menu').textContent.includes('Claude side-job')"));
    await ev(`(document.querySelector('#menu').classList.remove('on'),closeTab(byId[${id}]),true)`);
  });

  await step("codex", async () => {
    codex = await launch({ name: "Codex work", folder: cwd, kind: "command", cmd: "codex", account: codexWork });
    ok("codex gets its account folder", await sees(codex, "FAKECODEX account=codex-work new"), await t.screen(codex));
    plain = await t.newShell(cwd);
    await put(plain, `FAKE_ID=${OWN_ID} codex\r`);
    ok("a codex typed by hand runs", await sees(plain, "FAKECODEX account=- new"), await t.screen(plain));
    ok("its conversation is saved", await t.waitFor(() => entry(plain).codex === OWN_ID, 40000), entry(plain));
    ok(
      "the one of the account too",
      await t.waitFor(() => entry(codex).codex === WORK_ID && entry(codex).account === codexWork, 40000),
      entry(codex),
    );
  });

  await step("they come back after a restart", async () => {
    await t.close();
    for (const pid of t.hostPids()) process.kill(pid);
    await t.waitFor(async () => !t.hostPids().length);
    fs.rmSync(claudeGone, { recursive: true });
    await t.start([]);
    ok(
      "claude resumes in its own account",
      await sees(work, "FAKECLAUDE account=claude-work resumed " + sid.slice(0, 8), 30000),
      await t.screen(work),
    );
    ok(
      "codex resumes the exact conversation, typed by hand",
      await sees(plain, "FAKECODEX account=- resumed " + OWN_ID.slice(0, 8), 30000),
      await t.screen(plain),
    );
    ok(
      "codex resumes in its account",
      await sees(codex, "FAKECODEX account=codex-work resumed " + WORK_ID.slice(0, 8), 30000),
      await t.screen(codex),
    );
    ok("an account folder that is gone is said", await sees(gone, "is not there", 30000), await t.screen(gone));
    ok("and the other account is not used", !(await t.screen(gone)).includes("FAKECLAUDE"));
    ok("its account and conversation are kept", entry(gone).account === claudeGone && !!entry(gone).sid, entry(gone));
  });

  await step("how long claude keeps conversations", async () => {
    const file = path.join(t.home, ".claude", "settings.json"),
      before = '{\n    "model": "x",\n    "permissions": { "allow": [] }\n}\n';
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, before);
    await ev("(openSettings('launch'),true)");
    ok(
      "the value is shown",
      await until("$('#claudeKeep .note')?.textContent.includes('keep conversations for 365 days')"),
      await ev("$('#claudeKeep')?.textContent"),
    );
    const change = "[...document.querySelectorAll('#claudeKeep button')].find(b=>b.textContent==='Change…')";
    ok("no number of days is chosen for the user", await ev(`$("#claudeKeep select").value===""&&${change}.disabled`));
    await ev(
      `(()=>{const s=$("#claudeKeep select");s.value="365";s.dispatchEvent(new Event("change"));return true})()`,
    );
    await click(change);
    ok(
      "the exact change is shown first",
      await until("$('#cfm textarea')?.value==='+ \"cleanupPeriodDays\": 365'"),
      await ev("$('#cfm')?.textContent"),
    );
    ok("nothing is written yet", read(file) === before);
    const yes = t.button("#cfm", "Change");
    await ev(`(${yes}.click(),true)`);
    await t.sleep(1000);
    ok("a click made by a script writes nothing", read(file) === before);
    await click(change);
    await until(`!!${yes}`);
    await click(yes);
    const after = '{\n    "cleanupPeriodDays": 365,\n    "model": "x",\n    "permissions": { "allow": [] }\n}\n';
    ok("your click writes only that key", await t.waitFor(() => read(file) === after), read(file));
    ok("with a copy of the old file", read(file + ".chilli-backup") === before);
    ok("the new value is shown", await until("$('#claudeKeep .note')?.textContent.includes('365 days')"));
  });
}
t.cleanups.push(() => fs.rmSync(bin, { recursive: true, force: true }));
t.run(main);
