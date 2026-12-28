// Small questions in the middle of the window, and who gets the keyboard.
"use strict";
// the terminal never takes the keyboard from an open question or the command list: a passphrase would land in it
const inDialog = () => !!document.querySelector(".b5dlg,#cfm,#qov,#pal.on");
// the only way to give the keyboard to a terminal (a test looks for others)
const termFocus = t => {
  t = t || active;
  if (t && t.term && !inDialog()) t.term.focus();
};
const make = (tag, cls, text) => {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
};
let dropDialog = null;
// Shows title and parts with buttons [[label, class]], and calls onEnd(number of the button). Esc and a click beside it are the first
// button; start = the button that has the keyboard and that Enter presses. A new question takes the place of the old one, whose
// answer is then none at all.
function showDialog(title, parts, buttons, start, onEnd) {
  if (dropDialog) dropDialog();
  const other = $("#cfm");
  if (other) other.remove();
  const back = make("div", "cfm"),
    box = make("div", "cfb"),
    row = make("div", "cfr");
  back.id = "cfm";
  const head = make("h4", "", title);
  head.id = "cfmt";
  box.setAttribute("role", "alertdialog");
  box.setAttribute("aria-modal", "true");
  box.setAttribute("aria-labelledby", head.id);
  const drop = () => {
    document.removeEventListener("keydown", onKey, true);
    back.remove();
    if (dropDialog === drop) dropDialog = null;
  };
  const end = i => {
    drop();
    onEnd(i);
  };
  const els = buttons.map(([label, cls], i) => {
    const b = make("button", "pill" + (cls ? " " + cls : ""), label);
    b.onclick = () => end(i);
    return b;
  });
  const onKey = e => {
    if (!back.isConnected) return drop(); // another part of the page took the question away
    if (e.key === "Tab") {
      // the keyboard stays in the question
      const stops = [...box.querySelectorAll("button,input")],
        here = stops.indexOf(document.activeElement);
      e.preventDefault();
      e.stopPropagation();
      stops[(here + (e.shiftKey ? -1 : 1) + stops.length + (here < 0 && e.shiftKey ? 1 : 0)) % stops.length].focus();
      return;
    }
    if (e.key !== "Escape" && e.key !== "Enter") return;
    e.preventDefault();
    e.stopPropagation();
    const at = els.indexOf(document.activeElement);
    end(e.key === "Escape" ? 0 : at < 0 ? start : at);
  };
  row.append(...els);
  box.append(head, ...parts, row);
  back.appendChild(box);
  back.onclick = e => {
    if (e.target === back) end(0);
  };
  document.body.appendChild(back);
  document.addEventListener("keydown", onKey, true);
  dropDialog = drop;
  setTimeout(() => els[start].focus(), 0);
}
// buttons = [[label, class or null, function or undefined]]. Esc is the first one, Enter the last one. safe: the keyboard starts on
// the first button (Cancel), for a question whose last answer is risky.
function choose(title, text, buttons, safe) {
  showDialog(title, [make("p", "", text)], buttons, safe ? 0 : buttons.length - 1, i => {
    const fn = buttons[i][2];
    if (fn) fn();
    else if (active && !V.path) termFocus();
  });
}
// a question with "Don't ask me again", which is stored under key; go runs when the answer is yes
function askOnce(title, parts, yes, key, go, onNo) {
  const box = make("input"),
    label = make("label", "cfn");
  box.type = "checkbox";
  label.append(box, make("span", "", "Don't ask me again"));
  const buttons = [
    ["Cancel", ""],
    [yes, "danger"],
  ];
  showDialog(title, [...parts, label], buttons, 1, i => {
    if (!i) return onNo && onNo();
    if (box.checked) store.set(key, true);
    go();
  });
}
const PASTE_LINES = 5, // shown in the question
  PASTE_WIDTH = 200;
function askPaste(text, go) {
  const lines = text.replace(/\n$/, "").split("\n"),
    more = lines.length - PASTE_LINES,
    shown = lines.slice(0, PASTE_LINES).map(l => (l.length > PASTE_WIDTH ? l.slice(0, PASTE_WIDTH) + " …" : l));
  if (more > 0) shown.push("… and " + more + " more line" + (more > 1 ? "s" : ""));
  askOnce(
    "Paste " + lines.length + " line" + (lines.length > 1 ? "s" : "") + "?",
    [
      make("p", "", "This program runs each line as soon as it is pasted. Check that this is what you meant to copy."),
      make("pre", "cfpre", shown.join("\n")),
    ],
    "Paste",
    "noConfirmPaste",
    go,
    () => active && termFocus(),
  );
}
