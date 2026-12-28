// The real Mac app: the prompt styles (app-mac/shell/prompt.*) in zsh and bash. Each style: what an empty prompt looks like, that
// chilli-cli may type only then, hostile folder and branch names, and a prompt of the user's own.
//   node tests/test-mac-app-prompt.js "<folder>/Chilli Terminal.app" [folder for pictures]     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path");
const t = require("./mac-app.js").create("prompt", {
  config: { startPage: false, help: { tourDone: true }, prompt: {} },
});
const { ok, step, ev, until, click, sees, put, cli } = t;
const J = JSON.stringify;
const shots = process.argv[3];

const NB = "\u00a0",
  ARROW = "\ue0b0";
// the empty input row of each style, as tests/cs/PromptTests.cs and app/UiFence.cs have it
const EMPTY = {
  clean: new RegExp("^[~/\u2026](?:[^" + NB + "]*[^ " + NB + "])?" + NB + "\u203a$"),
  arrows: new RegExp("^\uf179 [^" + NB + "]+(?:\u2713|\u2717 \\d+)" + NB + ARROW + "$"),
  twolines: new RegExp("^\u2570\u2500" + NB + "\u276f$"),
  blocks: new RegExp("^\u2570\u2500" + NB + "\u276f$"),
};
const STYLES = Object.keys(EMPTY);

// names that would run something or change the prompt, if the prompt took them for more than text
const HOSTILE_FOLDER = "a $(touch PWNED1) `touch PWNED2` %F{1}%n \\u $HOME " + NB + "\u203a x";
const HOSTILE_BRANCH = "x$(touch${IFS}PWNED3)`touch${IFS}PWNED4`%n%F{1}";

function repo(dir, branch, extra = {}) {
  fs.mkdirSync(path.join(dir, ".git"), { recursive: true });
  fs.writeFileSync(path.join(dir, ".git", "HEAD"), "ref: refs/heads/" + branch + "\n");
  for (const [name, text] of Object.entries(extra)) fs.writeFileSync(path.join(dir, name), text);
  return dir;
}

let agent = 0,
  runs = 0;
// a chilli-cli command typed into the session that plays the agent
async function inside(words) {
  const out = path.join(t.root, "out-" + ++runs);
  await put(agent, `chilli-cli ${words} > '${out}.tmp' 2>&1; echo $? > '${out}.code'; mv '${out}.tmp' '${out}'\r`);
  if (!(await t.waitFor(async () => fs.existsSync(out), 30000))) throw new Error("no answer: " + words);
  return { code: +fs.readFileSync(out + ".code", "utf8"), out: fs.readFileSync(out, "utf8").trim() };
}

const lastRow = async id => (await t.screen(id)).split("\n").pop().trim();
const idle = (id, style, ms = 15000) => t.waitFor(async () => EMPTY[style].test(await lastRow(id)), ms);
const count = async (id, text) => (await t.screen(id)).split(text).length - 1;

async function open(cwd) {
  const id = await ev(`(()=>{const x=newTab("shell",{cwd:${J(cwd)}});activate(x);termFocus();return x.id})()`);
  await until(`byId[${id}]?.term.buffer.active.length>0`);
  return id;
}
const end = id => ev(`(closeTab(byId[${id}],true),true)`);
// the user has used the session: only then may a program outside type into it
const use = id => click(`byId[${id}].el.querySelector('.xterm-screen')`);

async function send(id, text) {
  let r;
  await t.waitFor(async () => {
    r = await cli(["send", String(id), text, "--enter"]);
    return r.code === 0;
  }, 12000);
  return r;
}
// refused for as long as we look: nothing may arrive
async function never(id) {
  await t.sleep(2200);
  const r = await cli(["send", String(id), "echo leak-$((1))", "--enter"]);
  return r.code === 3 ? true : r;
}

async function fence(shell, style, dir) {
  const id = await open(dir),
    name = shell + " " + style + ": ";
  ok(name + "the empty prompt has its shape", await idle(id, style), await t.screen(id));
  ok(
    name + "the window reads it as an empty prompt",
    await ev(`AgentStatus.atShell(screenLines(byId[${id}]).map(x=>x.trim()))`),
  );
  await use(id);
  let r = await send(id, "echo ONE-$((1+1))");
  ok(name + "chilli-cli send types at it", r.code === 0 && (await sees(id, "ONE-2")), r);
  r = await send(id, "echo TWO-$((2+2))");
  ok(name + "and again at the next one", r.code === 0 && (await sees(id, "TWO-4")), r);
  await idle(id, style);
  let typed;
  await t.waitFor(async () => {
    typed = await inside(`ui type ${id} --text 'echo THREE-$((3+3))' --enter`);
    // refused while the last output is fresh; every try counts for the limit of 10 a minute, so they are not fired in a row
    if (typed.code) await t.sleep(/rate_limited/.test(typed.out) ? 15000 : 2000);
    return typed.code === 0;
  }, 75000);
  ok(name + "ui type types at it", typed.code === 0 && (await sees(id, "THREE-6")), typed);
  await idle(id, style);
  const waited = await inside(`ui wait ${id} --until idle --timeout 20`);
  ok(name + "ui wait sees it idle", waited.code === 0, waited);

  await put(id, "sleep 30\r");
  await t.sleep(400);
  const busy = await never(id);
  ok(name + "nothing is typed while a command runs", busy === true, busy);
  await put(id, "\x03");
  ok(name + "Ctrl+C gives the prompt back", await idle(id, style), await t.screen(id));
  if (style !== "clean")
    ok(name + "with the cross and the code", (await t.screen(id)).includes("\u2717 130"), await t.screen(id));

  const password = shell === "zsh" ? `read -s "x?Password:"` : `read -s -p "Password:" x`;
  await put(id, password + "\r");
  await sees(id, /Password:$/);
  const secret = await never(id);
  ok(name + "nothing is typed at a password question", secret === true, secret);
  await put(id, "\r");
  await idle(id, style);

  await put(id, "printf 'Continue? (y/n) '; read x\r");
  await sees(id, /\(y\/n\) *$/);
  const yesno = await never(id);
  ok(name + "nor at a yes or no question", yesno === true, yesno);
  await put(id, "\r");
  await idle(id, style);

  // output that looks like the prompt, without its non-breaking space
  const look = { clean: "~/work (main) \u203a", arrows: "\uf179  " + ARROW + " ~ " + ARROW + " \u2713 " + ARROW };
  await put(id, `printf '%s' '${look[style] || "\u2570\u2500 \u276f"}'; sleep 6\r`);
  await t.sleep(600);
  const fake = await never(id);
  ok(name + "nor at output that imitates the prompt", fake === true, fake);
  await put(id, "\x03");
  await idle(id, style);
  ok(name + "nothing leaked", !(await t.screen(id)).includes("leak-"), await t.screen(id));

  await put(id, "clear\r");
  ok(
    name + "clear leaves one prompt",
    await t.waitFor(async () => (await t.screen(id)).split("\n").length <= 2 && EMPTY[style].test(await lastRow(id))),
    await t.screen(id),
  );
  await put(id, "echo 'first\rsecond'\r");
  ok(name + "a command over two lines runs", await sees(id, /\nfirst\nsecond\n/), await t.screen(id));
  await idle(id, style);
  // history search and back
  await put(id, "echo H-$((8*8))\r");
  await sees(id, "H-64");
  await idle(id, style);
  await put(id, "\x12H-$\r");
  ok(
    name + "history search runs the line it found",
    await t.waitFor(async () => (await count(id, "\nH-64")) === 2),
    await t.screen(id),
  );
  await end(id);
}

async function names(shell, style, dir) {
  // by cd: Chilli does not start a session in a folder with such a name, but you can walk into one
  const id = await open(path.dirname(dir)),
    name = shell + " " + style + ": ";
  await idle(id, style);
  await put(id, `clear; cd -- '${path.basename(dir)}'\r`);
  await t.sleep(800);
  ok(name + "hostile names: still an empty prompt", await idle(id, style), await t.screen(id));
  const s = await t.screen(id);
  ok(name + "the branch is shown as text", s.includes("%n%F{1}") || s.includes("{1}"), s);
  const made = fs.readdirSync(dir).filter(f => f.startsWith("PWNED"));
  await put(id, "echo ran-$((1))\r");
  await sees(id, "ran-1");
  ok(name + "and nothing in them was run", !made.length && !fs.readdirSync(dir).some(f => f.startsWith("PWNED")), made);
  await end(id);
}

async function narrow(shell, style, dir) {
  const id = await open(dir),
    name = shell + " " + style + " narrow: ";
  await idle(id, style);
  await t.send("SIZE 400x700");
  await t.sleep(400);
  await ev("(showSide&&toggleSide(),showExp&&toggleExp(),true)");
  await t.sleep(1200);
  const cols = await ev(`byId[${id}].term.cols`);
  await put(id, "clear\r");
  await t.sleep(900);
  const rows = (await t.screen(id)).split("\n");
  ok(
    name + cols + " columns, the prompt fits",
    rows.length <= (/twolines|blocks/.test(style) ? 2 : 1) && EMPTY[style].test(rows.at(-1).trim()),
    rows,
  );
  await pictures(shell + "-" + style + "-narrow", [[400, 700]]);
  await t.send("SIZE 1440x900");
  await t.sleep(400);
  await ev("(showSide||toggleSide(),true)");
  await t.sleep(900);
  ok(name + "wide again it is still an empty prompt", await idle(id, style), await t.screen(id));
  await end(id);
}

async function pictures(name, sizes = [[1100, 620]]) {
  if (!shots) return;
  fs.mkdirSync(shots, { recursive: true });
  const light = await ev("themeList().find(n=>/light|paper|day/i.test(n))||''");
  for (const [w, h] of sizes)
    for (const theme of ["dark", "light"]) {
      await ev(`(setPrefExt("theme",${theme === "light" ? J(light) : "null"}),true)`);
      await t.send(`SIZE ${w}x${h}`);
      await t.sleep(900);
      await t.send(`SHOT ${path.join(shots, `${name}-${theme}.png`)}`);
    }
  await ev('(setPrefExt("theme",null),true)');
}

async function show(shell, style, dir) {
  await t.send("SIZE 1100x620");
  await t.sleep(600);
  const id = await open(dir);
  await idle(id, style);
  for (const c of ["ls", "false", "cd web && ls", "cd .."]) {
    await put(id, c + "\r");
    await t.sleep(700);
    await idle(id, style);
  }
  await put(id, "git commit -m 'a nicer prompt'");
  await t.sleep(500);
  await pictures(shell + "-" + style);
  await put(id, "\x15");
  await end(id);
}

async function setStyle(style) {
  const r = await inside(`ui set prompt.style ${style}`);
  ok("ui set prompt.style " + style, r.code === 0, r);
  await t.sleep(300);
}

async function useShell(file) {
  const config = { startPage: false, help: { tourDone: true }, shell: file };
  fs.writeFileSync(path.join(t.roaming, "config.json"), JSON.stringify(config));
  await until(`CFG.shell===${J(file)}`);
}

async function main() {
  const hostile = repo(path.join(t.work, HOSTILE_FOLDER), HOSTILE_BRANCH, { "package.json": "{}" });
  const nice = repo(path.join(t.home, "projects", "chilli-terminal"), "feature/prompt-styles", {
    "package.json": '{"name":"demo","engines":{"node":">=20.11"}}',
    "README.md": "demo\n",
    "CHANGELOG.md": "demo\n",
  });
  fs.mkdirSync(path.join(nice, "web"));
  for (const f of ["app.js", "themes.js", "style.js"]) fs.writeFileSync(path.join(nice, "web", f), "\n");
  const long = repo(
    path.join(t.work, "a-very-long-folder-name-for-a-project", "and-one-more-that-is-long-too"),
    "feature/a-branch-name-that-goes-on-and-on-and-on",
  );
  // a worktree: .git is a file, and no branch is checked out
  const tree = path.join(t.work, "tree");
  fs.mkdirSync(tree);
  fs.mkdirSync(path.join(nice, ".git", "worktrees", "tree"), { recursive: true });
  fs.writeFileSync(path.join(nice, ".git", "worktrees", "tree", "HEAD"), "0123456789abcdef".repeat(2) + "01234567\n");
  fs.writeFileSync(path.join(tree, ".git"), "gitdir: " + path.join(nice, ".git", "worktrees", "tree") + "\n");

  await t.start();
  agent = await ev("active.id");
  await t.prompt(agent);

  await step("Arrows is the default", async () => {
    const id = await open(nice);
    ok("a new shell has the arrows", await idle(id, "arrows"), await t.screen(id));
    await end(id);
    await setStyle("off");
  });
  await step("off", async () => {
    const id = await open(nice);
    ok("off: the prompt of macOS", await sees(id, /chilli-terminal %$/), await t.screen(id));
    await end(id);
  });

  for (const shell of ["zsh", "bash"]) {
    await step(shell, async () => {
      await useShell("/bin/" + shell);
      for (const style of STYLES) {
        await setStyle(style);
        await step(shell + " " + style, () => fence(shell, style, nice));
        await step(shell + " " + style + " names", () => names(shell, style, hostile));
        await step(shell + " " + style + " narrow", () => narrow(shell, style, long));
        const id = await open(tree);
        await idle(id, style);
        ok(shell + " " + style + ": a worktree without a branch shows the commit", await sees(id, "0123456"));
        await end(id);
        if (shots) await step(shell + " " + style + " pictures", () => show(shell, style, nice));
      }
    });
  }

  await step("the user's own prompt, zsh", async () => {
    await useShell("/bin/zsh");
    await setStyle("arrows");
    const rc = path.join(t.home, ".zshrc");
    const was = fs.readFileSync(rc, "utf8");
    fs.writeFileSync(
      rc,
      "unsetopt beep\nPROMPT='mine %1~ > '\nhooked() { HOOKS=$((HOOKS+1)) }\nprecmd_functions+=(hooked)\n",
    );
    let id = await open(nice);
    ok("zsh: a prompt of your own stays", await sees(id, /mine chilli-terminal >$/), await t.screen(id));
    await put(id, 'echo "hooks=$((HOOKS>0)) prompt=$PROMPT"\r');
    ok("zsh: and your hooks run", await sees(id, "hooks=1 prompt=mine %1~ > "), await t.screen(id));
    await end(id);
    // a theme that sets the prompt in a hook, as most do
    fs.writeFileSync(rc, "unsetopt beep\ntheme() { PROMPT='theme %1~ $ ' }\nprecmd_functions+=(theme)\n");
    id = await open(nice);
    await put(id, "cd web\r");
    ok("zsh: a theme that draws from a hook wins", await sees(id, /theme web \$$/), await t.screen(id));
    await end(id);
    fs.writeFileSync(rc, was);
    id = await open(nice);
    await idle(id, "arrows");
    await put(id, 'PROMPT="(venv) $PROMPT"; cd web\r');
    ok(
      "zsh: what a virtualenv puts in front stays, and the folder follows",
      await t.waitFor(async () => /^\(venv\) +\uf179 .*\/web /.test(await lastRow(id))),
      await t.screen(id),
    );
    await put(id, "PROMPT='later> '; cd ..\r");
    ok("zsh: a prompt you set later is yours", await sees(id, /\nlater>$/), await t.screen(id));
    await end(id);
  });

  await step("the user's own prompt, bash", async () => {
    await useShell("/bin/bash");
    const rc = path.join(t.home, ".bash_profile");
    fs.writeFileSync(rc, "PS1='mine \\W > '\nPROMPT_COMMAND='HOOKS=$((HOOKS+1))'\n");
    let id = await open(nice);
    ok("bash: a prompt of your own stays", await sees(id, /mine chilli-terminal >$/), await t.screen(id));
    await put(id, 'echo "hooks=$((HOOKS>0))"\r');
    ok("bash: and your PROMPT_COMMAND runs", await sees(id, "hooks=1"), await t.screen(id));
    await end(id);
    fs.writeFileSync(rc, "PROMPT_COMMAND='PS1=\"theme \\W $ \"'\n");
    id = await open(nice);
    ok("bash: a theme in PROMPT_COMMAND wins", await sees(id, /theme chilli-terminal \$$/), await t.screen(id));
    await end(id);
    fs.rmSync(rc);
  });
}

t.run(main);
