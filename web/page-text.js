// "Use the open page" in the chat: the text that the user sees in the browser of Chilli, without what they typed.
// Runs once in the page, in a script world of its own (app/PreviewRead.cs), and only reads. Never cookies or storage.
(() => {
  "use strict";
  const MOST = 200000, // characters, as many as a message can carry
    NODES = 300000,
    MS = 3000;
  const SKIP =
    /^(script|style|noscript|template|svg|math|canvas|iframe|frame|object|embed|video|audio|input|textarea|select|option|datalist|dialog|head)$/;
  const AROUND = /^(nav|footer|aside)$/;
  const FIELD = /^(textbox|searchbox|combobox|spinbutton)$/;
  const end = performance.now() + MS;
  let seen = 0;

  function read(top, whole) {
    const out = [];
    let size = 0,
      last = "\n";
    const add = s => {
      if (!s || size >= MOST) return;
      out.push(s);
      size += s.length;
      last = s[s.length - 1];
    };
    const line = () => last === "\n" || add("\n");
    // a list instead of calls in calls: a page may be nested very deep
    const todo = [top];
    while (todo.length && size < MOST && ++seen < NODES) {
      if (seen % 500 === 0 && performance.now() > end) break;
      const n = todo.pop();
      if (typeof n === "string") {
        if (n === "\n") line();
        else add(n);
        continue;
      }
      if (n.nodeType === 3) {
        const pre = /^pre/.test(getComputedStyle(n.parentElement || document.body).whiteSpace);
        let s = pre ? n.data : n.data.replace(/\s+/g, " ");
        if (!pre && /\s$/.test(last)) s = s.replace(/^ /, "");
        add(s);
        continue;
      }
      if (n.nodeType !== 1 && n.nodeType !== 11) continue;
      const after = [];
      if (n.nodeType === 1) {
        const tag = n.localName;
        if (SKIP.test(tag) || (!whole && AROUND.test(tag)) || n.getAttribute("aria-hidden") === "true") continue;
        if (n.isContentEditable || FIELD.test(n.getAttribute("role") || "")) continue;
        const cs = getComputedStyle(n);
        if (cs.display === "none" || cs.visibility === "hidden") continue;
        if (tag === "br") {
          add("\n");
          continue;
        }
        if (/^t[dh]$/.test(tag)) after.push(" | ");
        else if (!/^(inline|contents)/.test(cs.display)) {
          line();
          after.push("\n");
          if (/^h[1-6]$/.test(tag)) add("\n" + "#".repeat(+tag[1]) + " ");
          else if (tag === "li") add("- ");
          else if (tag === "p") add("\n");
        }
      }
      // what a web component shows is in its shadow, with the children in its slots
      const from =
        n.localName === "slot" && n.assignedNodes().length ? n.assignedNodes() : (n.shadowRoot || n).childNodes;
      todo.push(...after);
      for (let i = from.length - 1; i >= 0 && todo.length < NODES; i--) todo.push(from[i]);
    }
    return out
      .join("")
      .replace(/[ \t]+\n/g, "\n")
      .replace(/\n{3,}/g, "\n\n")
      .trim();
  }

  const body = document.body;
  if (!body) return JSON.stringify({ title: "", text: "" });
  const main = document.querySelectorAll("main, [role=main]");
  let text = main.length === 1 ? read(main[0], false) : "";
  if (text.length < 200) text = read(body, false);
  if (text.length < 200) text = read(body, true);
  return JSON.stringify({ title: document.title.slice(0, 300), text: text.slice(0, MOST) });
})();
