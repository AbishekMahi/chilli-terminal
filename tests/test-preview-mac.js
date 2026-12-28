// The page script of the Mac preview (app-mac/preview-page.js) in a browser without a window: what an agent reads, clicks,
// types and drags. On a Mac the same file runs in WebKit; here a Chromium stands in for it.
"use strict";
const fs = require("fs"),
  os = require("os"),
  path = require("path");
const { spawnSync } = require("child_process");
const { pathToFileURL } = require("url");

const browser = [
  "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
  "C:/Program Files/Google/Chrome/Application/chrome.exe",
  "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
].find(f => fs.existsSync(f));
if (!browser) {
  console.log("skipped: there is no Edge or Chrome here");
  process.exit(0);
}

const PAGE = `<!doctype html><meta charset=utf-8><title>Form page</title><h1>Form</h1>
<form onsubmit="event.preventDefault();out.textContent='sent '+[user.value,color.value,news.checked,b.checked].join('|')">
<label>Name <input id=user name=q placeholder=Name onchange="changes.textContent=+changes.textContent+1"></label>
<label>Color <select id=color><option>Red<option disabled>Blue<option>Green</select></label>
<label><input id=news type=checkbox> News</label>
<label><input type=radio name=r id=a> A</label><label><input type=radio name=r id=b> B</label>
<label>Secret <input type=password id=pw value=abc></label><input type=date id=day aria-label=Day>
<button>Send</button><button disabled id=dead onclick="out.textContent='dead'">Dead</button></form>
<textarea id=long aria-label=Long></textarea><div id=rich contenteditable aria-label=Rich></div>
<div id=drop role=region aria-label="Drop here" style="width:200px;height:60px" ondragover="event.preventDefault()"
 ondrop="event.preventDefault();out.textContent='dropped '+(event.dataTransfer.files.length?event.dataTransfer.files[0].name:event.dataTransfer.getData('text/plain'))">Drop here</div>
<div id=card draggable=true style="width:80px;height:30px" ondragstart="event.dataTransfer.setData('text/plain','card')">Card</div>
<div id=pad style="width:200px;height:60px" onmousedown="out.textContent='down '+event.button+' '+event.shiftKey" onmouseover="over.textContent='yes'">Pad</div>
<div style="position:relative;width:90px;height:30px"><button id=under>Under</button><div style="position:absolute;inset:0"></div></div>
<p id=out>nothing</p><p id=changes>0</p><p id=over>no</p><p style="display:none">Never shown</p><p aria-hidden=true>Not told</p>
<div id=shadow></div><iframe id=frame title=Inner srcdoc="<button onclick='parent.out.textContent=&quot;inner&quot;'>In the frame</button>"></iframe>
<div id=box style="height:50px;overflow:auto"><div style="height:500px"></div></div><div style="height:3000px"></div>`;

// the way the window uses the script (app/PreviewActions.cs)
function drive() {
  const all = {},
    ask = (m, a) => JSON.parse(chilliPage(m, a || {})).is;
  shadow.attachShadow({ mode: "open" }).innerHTML = "<button onclick=\"out.textContent='shade'\">In the shade</button>";
  const nodes = ask("Accessibility.getFullAXTree").nodes;
  const find = name => (nodes.find(x => x.name.value === name) || {}).backendDOMNodeId;
  const place = id => {
    ask("DOM.scrollIntoViewIfNeeded", { backendNodeId: id });
    const q = ask("DOM.getContentQuads", { backendNodeId: id }).quads[0];
    return [(q[0] + q[2]) / 2, (q[1] + q[5]) / 2];
  };
  const send = (type, [x, y], more) =>
    ask("Input.dispatchMouseEvent", { type, x, y, button: "left", buttons: 0, clickCount: 0, modifiers: 0, ...more });
  const click = (id, more) => {
    const at = place(id);
    send("mouseMoved", at);
    send("mousePressed", at, { buttons: 1, clickCount: 1, ...more });
    send("mouseReleased", at, { clickCount: 1, ...more });
  };
  const key = (k, text, more) => {
    for (const type of ["keyDown", "keyUp"])
      ask("Input.dispatchKeyEvent", {
        type,
        key: k,
        code: k,
        windowsVirtualKeyCode: 13,
        text: text || "",
        modifiers: 0,
        ...more,
      });
  };
  const idOf = css => ask("DOM.querySelectorAll", { selector: css }).nodeIds[0];
  const type = (css, text) => {
    ask("DOM.focus", { backendNodeId: idOf(css) });
    key("a", "", { modifiers: 2, commands: ["selectAll"] });
    ask("Input.insertText", { text });
  };
  const top = id => {
    const at = place(id);
    const hit = ask("DOM.getNodeForLocation", { x: at[0] + scrollX, y: at[1] + scrollY }).backendNodeId;
    const node = ask("DOM.describeNode", { backendNodeId: id, depth: -1, pierce: true }).node;
    return hit === id || (node.children || []).some(x => x.backendNodeId === hit);
  };
  const step = (name, f) => {
    try {
      all[name] = f();
    } catch (e) {
      all[name] = "threw: " + e.message;
    }
  };
  all.tree = nodes.map(x => [x.role.value, x.name.value, (x.value || {}).value || ""].join(":"));
  step("type", () => (type("#user", "Ann"), type("#user", "Bea"), user.value));
  step("select", () => {
    ask("DOM.focus", { backendNodeId: idOf("#color") });
    key("Home");
    key("ArrowDown");
    return color.value + " " + changes.textContent;
  });
  step("tick", () => (click(idOf("#news")), click(find("B")), [news.checked, b.checked, a.checked]));
  step("enter", () => (ask("DOM.focus", { backendNodeId: idOf("#user") }), key("Enter", "\r"), out.textContent));
  step("send", () => ((out.textContent = ""), click(find("Send")), out.textContent));
  step("dead", () => ((out.textContent = "still"), click(idOf("#dead")), out.textContent));
  step("date", () => (type("#day", "2026-12-26"), day.value));
  step("badDate", () => type("#day", "tomorrow"));
  step("long", () => (type("#long", "one\ntwo"), key("Enter", "\r"), key("x", "x"), key("Backspace"), long.value));
  step("rich", () => (type("#rich", "words"), rich.innerText));
  step(
    "pad",
    () => (
      click(idOf("#pad"), { button: "right", buttons: 2, modifiers: 8 }),
      out.textContent + " " + over.textContent
    ),
  );
  step("covered", () => [top(idOf("#under")), top(idOf("#pad"))]);
  step("shade", () => (click(find("In the shade")), out.textContent));
  step("frame", () => (click(find("In the frame")), out.textContent));
  step("drag", () => {
    place(idOf("#card"));
    const from = place(idOf("#card")),
      to = place(idOf("#drop"));
    send("mouseMoved", from);
    send("mousePressed", from, { buttons: 1, clickCount: 1 });
    for (let i = 1; i < 5; i++)
      send("mouseMoved", [from[0] + ((to[0] - from[0]) * i) / 4, from[1] + ((to[1] - from[1]) * i) / 4], {
        buttons: 1,
      });
    send("mouseReleased", to, { clickCount: 1 });
    return out.textContent;
  });
  step("file", () => {
    const [x, y] = place(idOf("#drop"));
    for (const type of ["dragEnter", "dragOver", "drop"])
      ask("Input.dispatchDragEvent", {
        type,
        x,
        y,
        data: { items: [], files: [{ name: "a.txt", type: "text/plain", data: "aGk=" }] },
      });
    return out.textContent;
  });
  step("wheel", () => (send("mouseWheel", place(idOf("#box")), { deltaX: 0, deltaY: 120 }), box.scrollTop));
  step("scroll", () => (scrollTo(0, 0), send("mouseWheel", [5, 5], { deltaX: 0, deltaY: 300 }), scrollY));
  step("part", () => {
    const x = ask("Accessibility.getPartialAXTree", { backendNodeId: idOf("#pw") }).nodes[0];
    return x.name.value + " " + x.value.value;
  });
  step(
    "options",
    () =>
      ask("DOM.describeNode", { backendNodeId: idOf("#color"), depth: -1 }).node.children.filter(
        x => x.nodeName === "OPTION",
      ).length,
  );
  step("selector", () => ask("DOM.querySelectorAll", { selector: "###" }));
  step("gone", () => {
    const id = idOf("#pad");
    pad.remove();
    return ask("DOM.focus", { backendNodeId: id });
  });
  // parts that nothing can look into, as a page can make them to hide a list of choices
  const closed = (tag, inner) => {
    const host = document.createElement(tag);
    host.style.cssText = "display:inline-block;width:120px;height:30px";
    host.attachShadow({ mode: "closed" }).innerHTML = inner;
    return host;
  };
  const pick = "<select style='width:120px;height:30px'><option>a</select>";
  document.body.prepend(
    Object.assign(closed("div", pick), { id: "hid1" }),
    Object.assign(closed("span", "<input type=color style='width:120px;height:30px'>"), { id: "hid2" }),
  );
  const inButton = document.createElement("button");
  inButton.id = "hid3";
  inButton.append(closed("span", pick));
  const framed = document.createElement("a");
  framed.href = "#x";
  framed.innerHTML = "<iframe id=frame1 sandbox srcdoc='x' style='width:120px;height:30px'></iframe>";
  const filed = document.createElement("a");
  filed.href = "#x";
  filed.innerHTML = "<input id=file1 type=file style='width:120px;height:30px'>";
  const icon = document.createElement("button");
  icon.innerHTML = "<b id=bold style='display:block;width:40px;height:20px'>B</b>";
  const link = document.createElement("a");
  link.id = "link";
  link.href = "#x";
  link.textContent = "a link";
  document.body.prepend(inButton, framed, filed, icon, link);
  // where a click of an incognito tab of an agent is a real one (app-mac/MacPreviewInput.cs)
  step("real", () => {
    const at = css => {
      const [x, y] = place(idOf(css));
      return ask("realAt", { x, y }).real;
    };
    return [
      "#news",
      "#long",
      "#link",
      "#bold",
      "#under",
      "#drop",
      "#color",
      "#pw",
      "#day",
      "#hid1",
      "#hid2",
      "#hid3",
      "#frame1",
      "#file1",
    ].map(css => css + " " + at(css));
  });
  const pre = document.createElement("pre");
  pre.id = "result";
  pre.textContent =
    "RESULT" + JSON.stringify(all).replace(/</g, "\\u003c").replace(/&/g, "\\u0026").replace(/>/g, "\\u003e") + "END";
  document.body.append(pre);
}

const dir = fs.mkdtempSync(path.join(os.tmpdir(), "chilli-mac-page-"));
let result;
try {
  const file = path.join(dir, "page.html"),
    script = fs.readFileSync(path.join(__dirname, "..", "app-mac", "preview-page.js"), "utf8");
  fs.writeFileSync(file, PAGE + "<script>" + script + "\nonload=" + drive + "</script>");
  const run = spawnSync(
    browser,
    [
      "--headless=new",
      "--disable-gpu",
      "--no-first-run",
      "--window-size=1000,800",
      "--user-data-dir=" + path.join(dir, "profile"),
      "--dump-dom",
      pathToFileURL(file).href,
    ],
    { encoding: "utf8", timeout: 60000, windowsHide: true, maxBuffer: 1e8 },
  );
  const m = /RESULT(\{.*\})END/.exec(run.stdout || "");
  if (!m) throw new Error("no answer from the browser: " + (run.error || (run.stderr || "").slice(-500)));
  result = JSON.parse(m[1]);
} finally {
  try {
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 });
  } catch {} // the browser still holds a file; the folder is in the temporary ones
}

let n = 0,
  bad = 0;
const is = (name, got, want) => {
  n++;
  if (JSON.stringify(got) === JSON.stringify(want)) return;
  bad++;
  console.log("FAIL " + name + "\n  got  " + JSON.stringify(got) + "\n  want " + JSON.stringify(want));
};
const tree = result.tree.join("\n");
for (const line of [
  "RootWebArea:Form page:",
  "heading:Form:",
  "textbox:Name:",
  "combobox:Color:Red",
  "option:Green:",
  "checkbox:News:",
  "radio:B:",
  "textbox:Secret:•••",
  "Date:Day:",
  "button:Send:",
  "button:In the shade:",
  "button:In the frame:",
  "StaticText:nothing:",
])
  is("tree has " + line, tree.includes(line), true);
is("a hidden text is not told", /Never shown|Not told/.test(tree), false);
is("typing replaces", result.type, "Bea");
is("an entry that is off is jumped over, and the field before is finished", result.select, "Green 1");
is("boxes", result.tick, [true, true, false]);
is("enter sends", result.enter, "sent Bea|Green|true|true");
is("the button sends", result.send, "sent Bea|Green|true|true");
is("a button that is off stays off", result.dead, "still");
is("a date", result.date, "2026-12-26");
is("no date", /^threw: this field does not take/.test(result.badDate), true);
is("lines", result.long, "one\ntwo\n");
is("rich text", result.rich, "words");
is("right button and moving", result.pad, "down 2 true yes");
is("what lies over it", result.covered, [false, true]);
is("shadow tree", result.shade, "shade");
is("frame", result.frame, "inner");
is("drag", result.drag, "dropped card");
is("file", result.file, "dropped a.txt");
is("wheel in a box", result.wheel, 120);
is("wheel on the page", result.scroll, 300);
is("a password stays dots", result.part, "Secret •••");
is("entries", result.options, 3);
is("a bad selector", /^threw/.test(result.selector), true);
is("real clicks: only on a plain control", result.real, [
  "#news true",
  "#long true",
  "#link true",
  "#bold true",
  "#under false",
  "#drop false",
  "#color false",
  "#pw false",
  "#day false",
  "#hid1 false",
  "#hid2 false",
  "#hid3 false",
  "#frame1 false",
  "#file1 false",
]);
is("an element that is gone", result.gone, "threw: this element is gone");
console.log(n - bad + " of " + n + " passed");
process.exit(bad ? 1 : 0);
