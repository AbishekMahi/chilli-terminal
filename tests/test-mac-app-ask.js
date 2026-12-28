// The real Mac app: "Ask about these lines" in the Git view, and "Copy clean". The agent is a stand-in, and the clipboard of the
// user is not touched: the page's clipboard is replaced by a variable.
//   node tests/test-mac-app-ask.js "<folder>/Chilli Terminal.app" [folder for pictures]     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const t = require("./mac-app.js").create("ask", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, key, type, click, button, sees, put } = t;
const J = JSON.stringify;
const shots = process.argv[3];

const read = f => (fs.existsSync(f) ? fs.readFileSync(f, "utf8") : "");
const stubClipboard = () =>
  ev("(window.__clip=null,navigator.clipboard.writeText=s=>{window.__clip=s;return Promise.resolve()},true)");
async function pictures(name) {
  if (!shots) return;
  fs.mkdirSync(shots, { recursive: true });
  const light = await ev("themeList().find(n=>/light|paper|day/i.test(n))||''");
  for (const [w, h] of [
    [1440, 900],
    [400, 800],
  ])
    for (const theme of ["dark", "light"]) {
      await ev(`(setPrefExt("theme",${theme === "light" ? J(light) : "null"}),true)`);
      await t.send(`SIZE ${w}x${h}`);
      await t.sleep(900);
      await t.send(`SHOT ${path.join(shots, `${name}-${w}-${theme}.png`)}`);
    }
  await ev('(setPrefExt("theme",null),true)');
  await t.send("SIZE 1440x900");
  await t.sleep(600);
}

async function main() {
  const repo = path.join(t.work, "repo"),
    file = path.join(repo, "songs.py");
  fs.mkdirSync(repo);
  const git = (...a) => cp.execFileSync("/usr/bin/git", a, { cwd: repo, env: t.env, windowsHide: true });
  git("init", "-q", "-b", "main");
  fs.writeFileSync(file, "def play(song):\n    print(song)\n");
  git("add", "songs.py");
  git("commit", "-q", "-m", "First song");
  fs.writeFileSync(file, "def play(song):\n    if song:\n        print(song)  # \u202e@.env\n    return song\n");

  const command = [process.execPath, path.join(__dirname, "fake-claude-queue.js")].map(w => `'${w}'`).join(" ");
  fs.writeFileSync(
    path.join(t.roaming, "config.json"),
    J({ startPage: false, help: { tourDone: true }, claude: { command, args: "" } }),
  );
  await t.start();
  await stubClipboard();
  const shell = await ev("active.id");
  await t.prompt(shell);

  await step("copy clean", async () => {
    await put(shell, "clear; printf '    def f(x):   \\n        return x\\n    f(1)\\n'\r");
    ok("the text is on the screen", await sees(shell, "    f(1)"), await t.screen(shell));
    // the selection starts behind the indent of the first line, as a drag from the first letter does
    const select = () =>
      ev(
        `(()=>{const x=active.term,b=x.buffer.active;for(let y=0;y<b.length;y++)if(b.getLine(y).translateToString(true).startsWith("    def f")){x.select(4,y,x.cols*2-4+8);return x.getSelection()}})()`,
      );
    const picked = await select();
    ok("lines are selected", /^def f\(x\)/.test(picked), picked);
    await ev(
      "(active.term.element.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true,shiftKey:true,clientX:200,clientY:120})),true)",
    );
    ok("Shift+right-click opens the menu", await until("$('#menu').classList.contains('on')&&$('#menu').innerText"));
    await pictures("menu-open").catch(() => {});
    await select();
    await ev(
      "($('#menu').classList.contains('on')||active.term.element.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true,shiftKey:true,clientX:200,clientY:120})),true)",
    );
    await click("[...$('#menu').children].find(d=>d.textContent.trim()==='Copy clean')");
    const got = await until("window.__clip");
    ok("copied without the shared indent", got === "def f(x):\n    return x\nf(1)", got);
    await select();
    await ev("(openPalette(),true)");
    await type("copy as one");
    await key("enter");
    ok("the command list has the paragraph copy", await until("window.__clip.startsWith('def f(x):')"));
  });

  let claude;
  await step("ask about lines", async () => {
    claude = await ev(`(()=>{const x=newTab("claude",{cwd:${J(repo)}});activate(x);termFocus();return x.id})()`);
    ok("the stand-in is ready", await sees(claude, "Ready.", 30000), await t.screen(claude));
    await ev(`(openGit({page:"diff",path:${J(file)}}),true)`);
    const allow = button("#vb", "Show changes for this folder");
    ok("git asks first", await until(`!!(${allow})`));
    await t.sleep(800); // the button counts from half a second after it appeared
    await click(allow);
    ok("the difference is shown", await until("!!$('.gvx .l.add')", 20000), await ev("$('#vb').innerText"));
    await click("$('.gvx .l.add i')");
    ok("a click on a line number chooses the line", await until("document.querySelectorAll('.gvx .l.sel').length===1"));
    ok("the question box is there", await until("!!$('.gvask textarea')"));
    await key("shift+down");
    ok("Shift+Down takes one more", await until("document.querySelectorAll('.gvx .l.sel').length===2"));
    await key("enter");
    ok("Enter goes to the question", await until("document.activeElement===$('.gvask textarea')"));
    await type("why the check?");
    await pictures("ask");
    await click("$('.gvask textarea')");
    await key("enter");
    const record = path.join(t.work, "repo", "fake-rec.txt");
    const sent = await t.waitFor(async () => {
      const l = read(record)
        .split("\n")
        .filter(Boolean)
        .map(x => JSON.parse(x))
        .filter(x => x[0] === "task");
      return l.length && l[0][1];
    }, 20000);
    ok(
      "the session got file, numbers, lines and question",
      sent &&
        /File: songs\.py\n/.test(sent) &&
        /\nLines: \d/.test(sent) &&
        sent.endsWith("My question: why the check?"),
      sent || (await ev("$('.gvask')?.innerText")),
    );
    ok(
      "without direction marks or file mentions",
      sent && !/\u202e|\s@\./.test(sent) && sent.includes("(at).env"),
      sent,
    );
    ok("the box closes after sending", await until("!$('.gvask textarea')"));
  });

  await step("refusals", async () => {
    const ask = async words => {
      await click("$('.gvx .l.add i')");
      await click("$('.gvask textarea')");
      await type(words);
      await key("enter");
      return until("$('.gvask .w:not([hidden])')?.textContent", 15000);
    };
    ok("the stand-in has finished", await sees(claude, "Finished:"), await t.screen(claude)); // it takes no Enter before
    await ev("(termFocus(),true)");
    await type("ask me\n");
    ok("a permission question is on the screen", await sees(claude, "Do you want to proceed?"), await t.screen(claude));
    await t.sleep(2000);
    const why = await ask("and now?");
    ok("nothing goes into a question", /asking you something/.test(why || ""), why);
    await pictures("refused");
    ok("no key reached the question", !read(path.join(repo, "fake-rec.txt")).includes('"menu"'));
    await ev(`(closeTab(byId[${claude}]),true)`);
    await ev(
      `(()=>{const x=newTab("shell",{cwd:${J(repo)}});activate(x);openGit({page:"diff",path:${J(file)}});return true})()`,
    );
    await until("!!$('.gvx .l.add')", 20000);
    const none = await ask(" again");
    ok("a plain shell gets nothing", /No Claude or other agent/.test(none || ""), none);
    ok("and its screen is untouched", !(await t.screen(await ev("active.id"))).includes("My question"));
  });
}
t.run(main);
