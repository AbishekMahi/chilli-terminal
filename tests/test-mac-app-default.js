// The real Mac app as the default terminal: files and links that macOS hands over, the questions before anything runs, and
// Settings > System. Also the symbols of styled prompts. A test build keeps the default apps in a file of its own, so no
// default of this Mac is read or changed, and no ssh link is ever answered with yes, so nothing connects.
//   node tests/test-mac-app-default.js "<folder>/Chilli Terminal.app" [folder for pictures]     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process"),
  { pathToFileURL } = require("url");
const t = require("./mac-app.js").create("default", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, send, sleep, click, button, sees, put } = t;
const J = JSON.stringify;
const shots = process.argv[3];

const open = url => send("OPEN " + url);
const openFile = f => open(pathToFileURL(f).href);
const asked = () => send("ASKED");
const reply = async yes => {
  await send("REPLY " + (yes ? "yes" : "no"));
  await sleep(300);
};
const question = async () => {
  for (let i = 0; i < 50; i++, await sleep(100)) {
    const q = await asked();
    if (q) return q;
  }
  return null;
};
const sessions = () => ev("tabs.length");
const shot = async name => {
  if (!shots) return;
  fs.mkdirSync(shots, { recursive: true });
  await sleep(700);
  await send("SHOT " + path.join(shots, name + ".png"));
};

// a script that leaves a mark when it runs
function script(name, mode = 0o755) {
  const file = path.join(t.work, name),
    mark = path.join(t.work, "ran-" + name.replace(/\W/g, ""));
  fs.writeFileSync(file, `#!/bin/sh\necho done > '${mark}'\necho RAN-HERE "$PWD"\n`);
  fs.chmodSync(file, mode);
  return { file, ran: () => fs.existsSync(mark) };
}

async function main() {
  await t.start();
  const first = await ev("active.id");
  await t.prompt(first);

  await step("plain sessions load no symbols", async () => {
    await put(first, "clear; echo plain words\r");
    await sees(first, "plain words");
    ok(
      "the symbol font is not loaded",
      await ev("[...document.fonts].filter(f=>/Chilli Symbols/.test(f.family)).every(f=>f.status==='unloaded')"),
    );
  });

  await step("a script runs only after a yes", async () => {
    const s = script("set up.command"),
      before = await sessions();
    await openFile(s.file);
    let q = await question();
    ok("it asks with the full path", q && q.title === "Run this file?" && q.text.includes(s.file), q);
    await sleep(1500);
    ok("nothing runs while it asks", !s.ran() && (await sessions()) === before);
    await reply(false);
    ok("nothing runs after Cancel", !s.ran() && (await sessions()) === before && !(await asked()));
    await openFile(s.file);
    await question();
    await reply(true);
    ok("it runs after Run", !!(await t.waitFor(() => s.ran())));
    ok("in a new session", (await sessions()) === before + 1);
    const id = await ev("active.id");
    ok("in the folder of the file", await sees(id, "RAN-HERE " + t.work), await t.screen(id));
    await sleep(1500);
    const saved = fs.readFileSync(path.join(t.roaming, "tabs.json"), "utf8");
    ok("the saved session holds no command", !/handed|CHILLI_RUN|"cmd"/.test(saved), saved);
  });

  await step("a command file that is a link", async () => {
    const s = script("linked.sh"),
      link = path.join(t.work, "linked.command");
    fs.symlinkSync(s.file, link);
    await openFile(link);
    const q = await question();
    ok("the question names the real file", q && q.text.includes(s.file), q);
    await reply(true);
    ok("and it runs after Run", !!(await t.waitFor(() => s.ran())));
    const id = await ev("active.id");
    await put(id, "echo ID=$CHILLI_SESSION_ID\r");
    ok("the session knows its own number", await sees(id, /ID=\S*\d/), await t.screen(id));
  });

  await step("programs, marks and downloads", async () => {
    const program = script("tool-without-ending");
    await openFile(program.file);
    let q = await question();
    ok("a program is asked about", q && q.title === "Run this file?", q);
    await reply(false);
    ok("and not run without a yes", !program.ran());

    const unmarked = script("notmarked.command", 0o644);
    await openFile(unmarked.file);
    q = await question();
    ok("a file without the mark cannot be run", q && q.title === "This file cannot be run", q);
    await reply(true);
    await sleep(1000);
    ok("and is not", !unmarked.ran());

    const loaded = script("downloaded.command");
    cp.execFileSync("/usr/bin/xattr", ["-w", "com.apple.quarantine", "0083;00000000;Safari;", loaded.file], {
      windowsHide: true,
    });
    await openFile(loaded.file);
    q = await question();
    ok("a download says so", q && q.title === "This file came from the internet" && q.yes === "Show in Finder", q);
    const before = await sessions();
    await reply(true);
    await sleep(1000);
    ok("and is never run by Chilli", !loaded.ran() && (await sessions()) === before);

    const swapped = script("swapped.command");
    await openFile(swapped.file);
    await question();
    fs.appendFileSync(swapped.file, "# changed\n");
    await reply(true);
    await sleep(1000);
    ok("a file that changed while asked is not run", !swapped.ran() && (await sessions()) === before);

    const notes = path.join(t.work, "notes.md");
    fs.writeFileSync(notes, "just text\n");
    await openFile(notes);
    await sleep(1000);
    ok("a text file opens in the viewer as before, without a question", !(await asked()) && !!(await until("V.path")));
  });

  await step("ssh links", async () => {
    const before = await sessions();
    for (const bad of [
      "ssh://-oProxyCommand=x@host.invalid",
      "ssh://-oProxyCommand=x",
      "ssh://me:secret@host.invalid",
      "ssh://host.invalid/run",
      "ssh://host.invalid?x=1",
      "ssh://a%20b@host.invalid",
      "ssh://host.invalid:99999",
      "telnet://host.invalid",
    ]) {
      await open(bad);
      ok("refused: " + bad, !(await asked()));
    }
    await open("ssh://me@host.invalid:2222");
    const q = await question();
    ok(
      "a good link shows user, computer and port",
      q && q.yes === "Connect" && ["me", "host.invalid", "2222"].every(x => q.text.includes(x)),
      q,
    );
    await reply(false);
    ok("no connection without a yes", (await sessions()) === before);
    for (let i = 0; i < 30; i++) await open(`ssh://host${i}.invalid`);
    let waiting = 0;
    while ((await asked()) && waiting < 40) {
      waiting++;
      await reply(false);
    }
    ok("30 links at once leave at most 3 questions", waiting >= 1 && waiting <= 3, waiting);
    ok("and no session", (await sessions()) === before);
  });

  await step("default terminal in Settings", async () => {
    const file = path.join(t.roaming, "test-default-apps.json"),
      now = () => (fs.existsSync(file) ? Object.values(JSON.parse(fs.readFileSync(file, "utf8"))) : []);
    await ev('(openSettings("system"),true)');
    const make = button("#set", "Make Chilli the default");
    ok("the page shows that it is not the default", !!(await until(make)));
    await click(make);
    let q = await question();
    ok("the click asks first", q && q.yes === "Make default", q);
    await reply(false);
    ok("Cancel changes nothing", !now().length);
    await click(make);
    await question();
    await reply(true);
    ok(
      "after the yes the page says so",
      !!(await until("/Chilli is the default terminal/.test($('#set').textContent)")),
    );
    ok("all three are Chilli's", now().length === 3 && now().every(a => a === "io.github.abishekmahi.chilli"), now());
    await shot("default-terminal");
    if (shots) {
      const light = await ev("themeList().find(n=>/light|paper|day/i.test(n))||''");
      await ev(`(setPrefExt("theme",${J(light)}),true)`);
      await send("SIZE 400x800");
      await shot("default-terminal-400-light");
      await send("SIZE 1440x900");
      await ev('(setPrefExt("theme",null),true)');
      await sleep(600);
    }
    await click(button("#set", "Go back to Terminal"));
    q = await question();
    ok("going back asks too", q && q.yes === "Go back", q);
    await reply(true);
    ok("Terminal has them again", !!(await t.waitFor(() => now().every(a => a === "com.apple.Terminal"))), now());
    ok("and the page offers it again", !!(await until(make)));
    await ev("(closeOverlays(),true)");
  });

  await step("symbols of styled prompts", async () => {
    const file = path.join(t.work, "prompt.txt");
    const rows = [
      "powerline  \ue0b6 main \ue0b0 src \ue0b0\ue0b1 ok \ue0b4 \ue0a0",
      "icons      \uf07b folder \uf015 home \ue702 git \uf1d3 \ue718 node \ue73c py \uf179 \uf00c \uf0e7 \u{f024b} \uf418",
      "in a row   |\uf07b\uf015\uf00c\uf0e7| against |MMMM|",
    ];
    fs.writeFileSync(file, rows.join("\n") + "\n");
    const id = await t.newShell();
    await put(id, "clear; cat prompt.txt\r");
    await sees(id, "against");
    ok(
      "the symbol font is loaded and in use",
      await until(
        "[...document.fonts].some(f=>/Chilli Symbols/.test(f.family)&&f.status==='loaded')&&/Chilli Symbols/.test(active.term.options.fontFamily)",
      ),
    );
    ok("drawn by the WebGL renderer", !!(await until("!!active.gl")));
    // a window out of sight gives its drawing surfaces back, and gets them again in the same size
    const cols = await ev("active.term.cols"),
      hide = on =>
        ev(
          `(()=>{glRestMs=50;Object.defineProperty(document,'hidden',{get:()=>${on},configurable:true});document.dispatchEvent(new Event('visibilitychange'));return true})()`,
        );
    await hide(true);
    ok("out of sight: no drawing surface", !!(await until("!tabs.some(t=>t.gl)", 5000)));
    await hide(false);
    ok(
      "in sight again: drawn by WebGL in the same size",
      !!(await until("!!active.gl", 5000)) && (await ev("active.term.cols")) === cols,
      [await ev("active.term.cols"), cols],
    );
    await ev("(()=>{delete document.hidden;return true})()");
    // on Windows the program says it, because the page does not notice that its window was minimized
    const away = on => ev(`(route({t:"windowAway",away:${on}}),true)`);
    await away(true);
    ok("minimized: no drawing surface", !!(await until("!tabs.some(t=>t.gl)", 5000)));
    await away(false);
    ok(
      "back again: drawn by WebGL in the same size",
      !!(await until("!!active.gl", 5000)) && (await ev("active.term.cols")) === cols,
    );
    const width = await ev(
      `(()=>{const c=document.createElement("canvas").getContext("2d");c.font="100px "+active.term.options.fontFamily;return ["\\uf07b","\\uf0e7","M"].map(x=>c.measureText(x).width)})()`,
    );
    ok(
      "an icon is as wide as a letter",
      width.every(w => Math.abs(w - width[2]) < 1),
      width,
    );
    await shot("symbols");
  });
}
t.run(main);
