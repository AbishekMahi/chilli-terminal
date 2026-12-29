// The real Mac app and the quick notes: real keys and clicks, the files on the disk, a new start.
//   node tests/test-mac-app-notes.js "<folder>/Chilli Terminal.app"     (a test build, see tests/mac-app.js)
"use strict";
const fs = require("fs"),
  path = require("path");
const { create } = require("./mac-app.js");
const t = create("notes", { config: { startPage: false, help: { tourDone: true } } });
const { ok, step, ev, until, click, key, type } = t;
const J = JSON.stringify;
const label = (l, n = 0) => `document.querySelectorAll('#notes [aria-label=${J(l)}]')[${n}]`;
const texts = "[...document.querySelectorAll('#notes textarea')].map(a=>a.value)";
const typing = "document.activeElement.matches('#notes textarea')&&document.activeElement.value===''";
const dir = path.join(t.data, "notes");
const disk = () =>
  fs.existsSync(dir)
    ? fs
        .readdirSync(dir)
        .filter(f => f.endsWith(".json"))
        .map(f => JSON.parse(fs.readFileSync(path.join(dir, f), "utf8")))
    : [];
const onDisk = (text, more = () => true) => t.waitFor(async () => disk().some(n => n.text === text && more(n)), 8000);

async function main() {
  await t.start();
  await t.prompt(await ev("active.id"));

  await step("the shortcut", async () => {
    await key("cmd+n");
    ok(
      "opens a new note that has the keyboard",
      await until(typing),
      await ev("document.activeElement.outerHTML.slice(0,99)"),
    );
    await type("milk and bread");
    ok("what is typed is on the disk by itself", await onDisk("milk and bread"), disk());
    ok("and the note says so", await until("/Saved/.test(document.querySelector('#notes .sy').textContent)"));
    ok("the page holds nothing back", await ev("Object.keys(store.get('noteDrafts',{})).length===0"));
  });

  await step("several notes", async () => {
    await click(label("New note"));
    ok("+ gives another one", await until(typing));
    await type("second note");
    ok("both are kept", (await onDisk("second note")) && (await onDisk("milk and bread")), disk());
    await key("cmd+w");
    ok("Cmd+W closes the notes, not the session", await until("!document.querySelector('#notes')&&tabs.length===1"));
    await click("$('#bNote')");
    ok(
      "the button shows them again",
      await until(`${texts}.includes('second note')&&${texts}.includes('milk and bread')`),
      await ev(texts),
    );
  });

  await step("an agent adds a note", async () => {
    const id = await ev("active.id");
    await t.put(id, `chilli-cli ui note 'from the agent' --color pink --group Ideas; echo "CODE-$?"\r`);
    ok("the command says it is saved", await t.sees(id, "CODE-0", 15000), await t.screen(id));
    ok("it is on the disk", await onDisk("from the agent", n => n.color === "pink" && n.group === "Ideas"), disk());
    ok("and in the open list at once", await until(`${texts}.includes('from the agent')`), await ev(texts));
    await click(t.button("#notes", "Ideas"));
    ok(
      "a group shows only its notes",
      await until(`${texts}.length===2&&${texts}.includes('from the agent')`),
      await ev(texts),
    );
    await click(`document.querySelectorAll('#notes [aria-label="Pin to the top"]')[1]`);
    ok("a note can be pinned", await onDisk("from the agent", n => n.pinned), disk());
    await click(t.button("#notes", "All"));
    ok("all are back", await until(`${texts}.includes('second note')`), await ev(texts));
    const r = await t.cli(["ui", "note", "from outside"]);
    ok("a program outside of the sessions cannot", !disk().some(n => n.text === "from outside"), r);
  });

  const gone = async text => {
    for (let i = 0; i < 50 && disk().some(n => n.text === text); i++) await new Promise(r => setTimeout(r, 100));
    return !disk().some(n => n.text === text);
  };
  const made = async () => {
    for (let i = 0; i < 50 && !fs.existsSync(dir); i++) await new Promise(r => setTimeout(r, 100));
    return fs.existsSync(dir);
  };
  await step("the folder opens before the first note is saved", async () => {
    fs.renameSync(dir, dir + "-first");
    await click(t.button("#notes", "Show in Finder"));
    ok("the folder is made", await made());
    for (const f of fs.readdirSync(dir + "-first")) fs.renameSync(path.join(dir + "-first", f), path.join(dir, f));
  });

  await step("nothing is deleted", async () => {
    const at = await ev(`${texts}.indexOf('milk and bread')`);
    await click(label("Delete (you can bring it back)", at));
    ok("a deleted note stays on the disk", await onDisk("milk and bread", n => n.archived), disk());
    ok("and leaves the list", await until(`!${texts}.includes('milk and bread')`));
    await click(t.button("#notes", "Deleted (1)"));
    await click(label("Bring back"));
    ok("it can be put back", await onDisk("milk and bread", n => !n.archived), disk());
    await click(t.button("#notes", "Back to notes"));
    const other = await ev(`${texts}.indexOf('from the agent')`);
    await click(label("Delete (you can bring it back)", other));
    await until(`!${texts}.includes('from the agent')`);
    await click(t.button("#notes", "Deleted (1)"));
    await click(label("Delete forever"));
    await click(t.button(".cfm", "Keep"));
    ok(
      "a No keeps it",
      disk().some(n => n.text === "from the agent"),
    );
    await click(label("Delete forever"));
    await click(t.button(".cfm", "Delete forever"));
    ok("deleted forever: the file is gone", await gone("from the agent"), disk());
    ok("and the notes are shown again", await until(`${texts}.includes('milk and bread')`), await ev(texts));
    await click(label("Delete (you can bring it back)", await ev(`${texts}.indexOf('milk and bread')`)));
    await until(`!${texts}.includes('milk and bread')`);
    await click(t.button("#notes", "Deleted (1)"));
    await click(t.button("#notes", "Empty bin"));
    await click(t.button(".cfm", "Delete forever"));
    ok("the bin can be emptied", await gone("milk and bread"), disk());
    await until(`${texts}.includes('second note')`);
    const second = await ev(`${texts}.indexOf('second note')`);
    await click(`document.querySelectorAll('#notes textarea')[${second}]`);
    await ev("(document.activeElement.select(),true)");
    await type("x");
    ok("text can be replaced", await onDisk("x"), disk());
  });

  await step("the disk refuses", async () => {
    // a file stands where the folder should be
    fs.renameSync(dir, dir + "-away");
    fs.writeFileSync(dir, "");
    await click(label("New note"));
    await until(typing);
    await type("no room");
    ok("the note says that it is not saved", await until("!!document.querySelector('#notes .sy.bad')", 8000));
    await t.send("CLOSE").catch(() => {});
    ok(
      "closing the window asks first",
      await until("/note/i.test(document.querySelector('#cfm')?.textContent||'')", 8000),
    );
    ok("and it stays open", t.running());
    await key("escape");
    fs.rmSync(dir);
    fs.renameSync(dir + "-away", dir);
    ok("later it is saved by itself", await onDisk("no room"), disk());
  });

  await step("the window ends while a note is written", async () => {
    await click(label("New note"));
    await until(typing);
    await type("last words");
    await t.close();
    await t.start();
    ok("its text is on the disk after the next start", await onDisk("last words"), disk());
    await key("cmd+n");
    ok(
      "all notes are there, and what was deleted forever is not",
      await until(`["last words","x"].every(w=>${texts}.includes(w))&&!${texts}.includes("milk and bread")`),
      await ev(texts),
    );
    await key("escape");
    ok("Escape closes them", await until("!document.querySelector('#notes')"));
  });
}

t.run(main);
