// The real Mac app and files: links and paths with spaces in the terminal, the explorer, the viewer, the editor, git.
//   node tests/test-mac-app-files.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process");
const t = require("./mac-app.js").create("files");
const { ok, step, ev, until, key, type, click, button, sees, put } = t;
const J = JSON.stringify;

const read = f => {
  try {
    return fs.readFileSync(f, "utf8");
  } catch {
    return "";
  }
};
const write = (name, text) => {
  const f = path.join(t.work, name);
  fs.mkdirSync(path.dirname(f), { recursive: true });
  fs.writeFileSync(f, text);
  return f;
};
const opened = () => read(path.join(t.root, "opened.txt"));
const row = name =>
  `[...document.querySelectorAll('#eb .row')].find(r=>r.querySelector('.nm')?.textContent===${J(name)})`;
const viewing = f => `V.path===${J(f)}`;
const viewText = () => ev("$('#vb').textContent");

// the middle of a word that the terminal shows, as page coordinates
const where = word =>
  `(()=>{const t=active.term,s=t.element.querySelector('.xterm-screen').getBoundingClientRect(),b=t.buffer.active,w=s.width/t.cols,h=s.height/t.rows;` +
  `for(let y=b.viewportY+t.rows-1;y>=b.viewportY;y--){const x=b.getLine(y)?.translateToString(true).indexOf(${J(word)});` +
  `if(x>=0)return{x:s.left+(x+2.5)*w,y:s.top+(y-b.viewportY+.5)*h,h}}return null})()`;
// rests the pointer on a word until it is a link, then clicks it
async function clickWord(word) {
  const p = await until(where(word));
  if (!p) throw new Error("not on the screen: " + word);
  // WebKit drops a pointer that moves over a window that is not the key window, and a test window never is: the page gets the move
  // itself, the click is a real one
  const hover = (x, y) =>
    ev(
      `(document.elementFromPoint(${x},${y}).dispatchEvent(new MouseEvent("mousemove",{bubbles:true,clientX:${x},clientY:${y}})),true)`,
    );
  // xterm keeps what it found for the row the pointer is on, also when the row's text has changed since: every try starts on
  // another row, or a word at the place of an earlier one would never become a link
  let link = null;
  for (let tries = 0; !link && tries < 5; tries++) {
    await hover(p.x + 40, p.y > 300 ? p.y - 80 : p.y + 80);
    await hover(p.x + 40, p.y + p.h); // after "clear" there is no row above the text, only the prompt below it
    await hover(p.x + 40, p.y);
    await hover(p.x, p.y);
    link = await until("!!document.querySelector('.xterm-cursor-pointer')", 2000);
  }
  if (!link) return false;
  await t.send(`CLICK ${p.x} ${p.y}`);
  return true;
}

const REPO = "repo";
function makeRepo() {
  const dir = path.join(t.work, REPO);
  fs.mkdirSync(dir);
  const git = (...a) => cp.execFileSync("/usr/bin/git", a, { cwd: dir, env: t.env, windowsHide: true });
  git("init", "-q", "-b", "main");
  fs.writeFileSync(path.join(dir, "songs.txt"), "one\ntwo\n");
  git("add", "songs.txt");
  git("commit", "-q", "-m", "First songs");
  fs.writeFileSync(path.join(dir, "songs.txt"), "one\ntwo changed\n");
  fs.writeFileSync(path.join(dir, "new file.txt"), "new\n");
  return dir;
}

async function main() {
  const spaced = write("notes and plans/set list final.txt", "Opening song\nSecond song\nThird song\n"),
    doc = write("read me.md", "# Big title\n\nSome **bold** words.\n"),
    code = write("main.js", "const answer = 42;\n"),
    csv = write("table.csv", "name,length\nHarbour,3:58\n"),
    crlf = write("win.txt", "first\r\nsecond\r\n");
  const repo = makeRepo();
  await t.start();
  const sh = await ev("active.id");
  await t.prompt(sh);

  await step("links", async () => {
    await put(sh, "clear; echo https://example.com/some-page\r");
    await sees(sh, /^https:\/\/example\.com\/some-page$/m);
    ok("a web address in the terminal is a link", await clickWord("https://example.com/some-page"));
    ok(
      "a click hands it to the browser",
      await t.waitFor(async () => opened().includes("https://example.com/some-page")),
      opened(),
    );
    await put(sh, "clear; ls -d './notes and plans/set list final.txt'\r");
    await sees(sh, /set list final\.txt$/m);
    ok("a path with spaces is one link", await clickWord("set list final.txt"));
    ok("a click opens that file in the viewer", await until(viewing(spaced)), await ev("V.path"));
    ok("with its text", await until("$('#vb').textContent.includes('Second song')"));
    await ev("(closeView(true),true)");
    await put(sh, "clear; echo './main.js:1'\r");
    await sees(sh, /^\.\/main\.js:1$/m);
    ok("a relative path with a line number is a link", await clickWord("./main.js:1"));
    ok("and opens the file of the session's folder", await until(viewing(code)), await ev("V.path"));
    await ev("(closeView(true),true)");
  });

  await step("picture previews", async () => {
    const png = Buffer.from(
      "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
      "base64",
    );
    const pics = path.join(t.root, "pics"); // no space in it: pictures are looked for in plain paths only
    fs.mkdirSync(pics);
    // only the output may name the file: a path in the typed line would be found before "clear" runs
    const pic = name => {
      fs.writeFileSync(path.join(pics, name + ".png"), png);
      return `ls ${pics}/${name}.p*`;
    };
    await put(sh, `clear; seq 1 12; ${pic("shot-one")}\r`);
    ok("a shell shows a preview beside the line", await until("!!document.querySelector('.ipv img')"));
    const gap = await ev(
      "(()=>{const t=active.term,s=t.element.querySelector('.xterm-screen').getBoundingClientRect(),h=s.height/t.rows;" +
        "return s.top+t.buffer.active.cursorY*h-document.querySelector('.ipv').getBoundingClientRect().bottom})()",
    );
    ok("it ends above the input line", gap >= -1, gap);
    await ev("($('#shots .hd button').click(),true)");
    ok("Clear takes it away", await until("!document.querySelector('.ipv')&&!$('#shots').classList.contains('on')"));
    // as if an agent ran in this session; fixed, because the app looks again which program runs
    await ev("(Object.defineProperty(active,'agentExe',{get:()=>'codex',set(){},configurable:true}),true)");
    await put(sh, `clear; ${pic("shot-two")}\r`);
    ok("an agent's picture is in the corner", await until("$('#shots').classList.contains('on')"));
    ok("and not over its text", !(await ev("!!document.querySelector('.ipv')")));
    await ev("($('#shots .hd button').click(),delete active.agentExe,true)");
    await put(sh, "clear\r");
  });

  await step("explorer", async () => {
    ok(
      "the explorer lists the session's folder",
      await until(`!!${row("read me.md")}`),
      await ev("$('#eb').textContent"),
    );
    await click(row("notes and plans"));
    ok("a folder opens", await until(`!!${row("set list final.txt")}`));
    write("appeared later.txt", "x\n");
    ok("a new file shows by itself", await until(`!!${row("appeared later.txt")}`), await ev("$('#eb').textContent"));
    await key("cmd+p");
    await until("$('#pal').classList.contains('on')&&document.activeElement.id==='pq'");
    await type("set list fin");
    ok("Cmd+P finds a file by name", await until("$('#pl').textContent.includes('set list final.txt')"));
    await key("enter");
    ok("Enter opens it", await until(viewing(spaced)), await ev("V.path"));
  });

  await step("viewer", async () => {
    await click(row("read me.md"));
    ok("markdown is shown formatted", await until("$('#vb h1')?.textContent==='Big title'"), await viewText());
    await click(row("main.js"));
    ok("code is shown with colours", await until("!!$('#vb .hljs-keyword, #vb [class*=hljs-]')"), await viewText());
    await click(row("table.csv"));
    ok(
      "a csv file is shown as a table",
      await until("!!$('#vb table')&&$('#vb table').textContent.includes('Harbour')"),
    );
    ok("each file has its tab", (await ev("document.querySelectorAll('#vtabs .vtab').length")) >= 3);
    await click("$('#vX')");
    ok("the close button closes a file", await until(`!(${viewing(csv)})`), await ev("V.path"));
    await ev("(closeView(true),true)");
    ok(
      "a PDF is given to the system's viewer in the window",
      await (async () => {
        const pdf = write(
          "one.pdf",
          "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj 3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n",
        );
        await ev(`(openFile(${J(pdf)}),true)`);
        return until("(($('#vb iframe,#vb embed')||{}).src||'').startsWith('chilli-media:')");
      })(),
      await ev("$('#vb').innerHTML.slice(0,300)"),
    );
    await ev("(closeView(true),true)");
  });

  await step("editor", async () => {
    await ev(`(openFile(${J(crlf)}),true)`);
    await until(viewing(crlf));
    await until("$('#vb').textContent.includes('second')");
    await click("$('#vEdit')");
    ok("the edit button opens the editor", await until("!!$('#vb .edta')"));
    await click("$('#vb .edta')");
    await ev("(()=>{const a=$('#vb .edta');a.setSelectionRange(a.value.length,a.value.length);return true})()");
    await type("third");
    ok(
      "typed text is in the editor",
      await until("$('#vb .edta').value.endsWith('third')"),
      await ev("$('#vb .edta').value"),
    );
    ok("the tab is marked as not saved", await until("!!$('.vtab.dirty')"));
    await key("cmd+z");
    ok("Cmd+Z takes it back", await until("!$('#vb .edta').value.endsWith('third')"), await ev("$('#vb .edta').value"));
    await key("cmd+shift+z");
    ok("Cmd+Shift+Z puts it back", await until("$('#vb .edta').value.endsWith('third')"));
    await key("cmd+s");
    ok(
      "Cmd+S saves, with the line ends the file had",
      await t.waitFor(async () => read(crlf) === "first\r\nsecond\r\nthird"),
      read(crlf),
    );
    ok("the mark goes away", await until("!$('.vtab.dirty')"));
    await type("!");
    await click("$('#vX')");
    ok("closing a changed file asks", await until("!!$('#cfm')"), await ev("V.path"));
    await click(button("#cfm", "Cancel"));
    ok("Cancel keeps the text", await until("!$('#cfm')&&$('#vb .edta').value.endsWith('third!')"));
    fs.writeFileSync(crlf, "changed by somebody else\r\n");
    await click("$('#vb .edta')");
    await key("cmd+s");
    ok(
      "a file that changed on disk is not overwritten without a word",
      await t.waitFor(
        async () =>
          read(crlf) === "changed by somebody else\r\n" && !!(await ev("!!$('#cfm')||!$('#vb .warn').hidden")),
      ),
      [read(crlf), await ev("($('#cfm')||$('#vb .warn')||{}).textContent")],
    );
    await ev("($('#cfm')&&$('#cfm').remove(),closeView(true),true)");
  });

  await step("git", async () => {
    await put(sh, `clear; cd "${repo}"\r`);
    ok("the session is in the repository", await until(`active.cwd===${J(repo)}`), await ev("active.cwd"));
    await ev("(showExp||toggleExp(),true)");
    await click(`document.querySelector('#eh [data-p="changes"]')`);
    ok(
      "git does not run before you trust the folder",
      await until("!!$('#eb .gta')"),
      await ev("$('#eb').textContent"),
    );
    ok("it names the folder", (await ev("$('#eb .gtp')?.textContent||''")).endsWith(REPO));
    await ev("($('#eb .gta button').click(),true)");
    await t.sleep(800);
    ok("a click made by a script allows nothing", await ev("!!$('#eb .gta')"));
    // the button only counts half a second after it appeared
    await click("$('#eb .gta button')");
    ok(
      "your click allows it and the changes show",
      await until(
        "!$('#eb .gta')&&$('#eb').textContent.includes('songs.txt')&&$('#eb').textContent.includes('new file.txt')",
      ),
      await ev("$('#eb').textContent"),
    );
    ok("with the branch", await ev("$('#eb').textContent.includes('main')"));
    await click("$('#gitHist')");
    ok("History opens with the commit", await until("$('#vb').textContent.includes('First songs')"), await viewText());
    await ev("(closeView(true),true)");
    await click(row("songs.txt"));
    ok(
      "a changed file shows its difference",
      await until("$('#vb').textContent.includes('two changed')"),
      await viewText(),
    );
    await ev("(closeView(true),true)");
    await click(`document.querySelector('#eh [data-p="files"]')`);
    ok(
      "changed files carry a letter in the file list",
      await until(`!!${row("songs.txt")}?.querySelector('.gs')`),
      await ev("$('#eb').textContent"),
    );
    await ev("(openSettings('git'),true)");
    const listed = await until(`$('#set.on')?.textContent.includes(${J(REPO)})`);
    ok("Settings lists the folder you trusted", listed, await ev("$('#set')?.textContent.slice(0,500)"));
    await click(button("#set", "Remove"));
    ok("Remove takes the trust back", await until(`!$('#set .gtl')?.textContent.includes(${J(REPO)})`));
    await key("escape");
  });

  await step("a folder with several git projects", async () => {
    const main = path.join(path.dirname(repo), "all projects"),
      git = (dir, ...a) => cp.execFileSync("/usr/bin/git", a, { cwd: dir, env: t.env, windowsHide: true }),
      text = () => ev("$('#eb').textContent"),
      header = n => `[...document.querySelectorAll('#eb .gproj')].find(r=>r.textContent.includes(${J(n)}))`;
    for (const [name, branch] of [
      ["api", "main"],
      ["clients/site", "design"],
      ["shop", "main"],
    ]) {
      const dir = path.join(main, name);
      fs.mkdirSync(dir, { recursive: true });
      git(dir, "init", "-q", "-b", branch);
      fs.writeFileSync(path.join(dir, "read.txt"), "one\n");
      git(dir, "add", ".");
      git(dir, "commit", "-q", "-m", "First of " + name);
    }
    fs.writeFileSync(path.join(main, "shop", "read.txt"), "one\ntwo changed\n");
    await put(sh, `clear; cd "${main}"\r`);
    ok("the session is in the main folder", await until(`active.cwd===${J(main)}`), await ev("active.cwd"));
    await click(`document.querySelector('#eh [data-p="changes"]')`);
    ok(
      "one question names all three",
      (await until("document.querySelectorAll('#eb .gtrow').length===3")) &&
        (await text()).includes("Allow git in these 3 projects?"),
      await text(),
    );
    ok("nothing about the projects shows before", !(await text()).includes("read.txt"));
    await click("[...document.querySelectorAll('#eb .gtrow')].find(r=>r.textContent.includes('api')).firstChild");
    await t.sleep(700);
    await click("$('#eb .gta button')");
    ok(
      "the ticked ones show with branch and changes, the changed one first",
      await until(
        `document.querySelectorAll('#eb .gproj').length===2&&$('#eb .gproj').textContent.includes('shop')&&$('#eb').textContent.includes('read.txt')&&${header("site")}.textContent.includes('design')`,
      ),
      await text(),
    );
    ok("the one without a tick still asks", (await ev("$('#eb .gtp')?.textContent||''")).endsWith("api"), await text());
    await ev(`(${header("site")}.focus(),true)`);
    await key("enter");
    ok(
      "Enter opens a section",
      await until(
        `${header("site")}.getAttribute('aria-expanded')==='true'&&$('#eb').textContent.includes('No changes')`,
      ),
      await text(),
    );
    const st = await ev("JSON.stringify(UiAgentCtx.snapshot().panels.explorer)");
    ok(
      "agents see the projects, not more than that",
      st.includes('"branch":"design"') && st.includes('"allowed":false'),
      st,
    );
    await click(`${header("site")}.querySelector('.gitHist')`);
    ok(
      "History is that of the project",
      await until("$('#vb').textContent.includes('First of clients/site')"),
      await viewText(),
    );
    ok("the picker names it", (await ev("$('.gvrepo')?.selectedOptions[0].textContent")) === "clients/site");
    await ev(
      "(()=>{const s=$('.gvrepo');s.selectedIndex=[...s.options].findIndex(o=>o.textContent==='shop');s.onchange();return true})()",
    );
    ok(
      "another project is one choice away",
      await until("$('#vb').textContent.includes('First of shop')"),
      await viewText(),
    );
    await ev("(closeView(true),true)");
    await click(row("read.txt"));
    ok(
      "a changed file shows its difference",
      await until("$('#vb').textContent.includes('two changed')"),
      await viewText(),
    );
    await ev("(closeView(true),true)");
    await click(`document.querySelector('#eh [data-p="files"]')`);
    ok(
      "the file list shows the branch of a project and its changes",
      await until(`!!${row("shop")}?.querySelector('.gs')&&${row("shop")}.querySelector('.gbr')?.textContent==='main'`),
      await text(),
    );
  });

  await step("viewer header for a file that is gone", async () => {
    await ev(`(openFile(${J(doc + ".missing")}),true)`);
    ok(
      "a missing file says so",
      await until("/not found|cannot|does not exist|missing/i.test($('#vb').textContent)"),
      await viewText(),
    );
    await ev("(closeView(true),true)");
  });
}

t.run(main);
