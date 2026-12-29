// Ways to put text into a session besides typing: the big text box, speech, files, dropping and pasting.
"use strict";
$("#cRich").onclick = toggleRich;
function toggleRich() {
  const r = $("#rich");
  const on = !r.classList.contains("on");
  r.classList.toggle("on", on);
  $("#cRich").classList.toggle("on", on);
  if (on) {
    $("#rt").focus();
  } else if (active) termFocus();
}
function sendRich() {
  const v = $("#rt").value;
  if (!v.trim() || !active) return;
  active.term.paste(v.replace(/\r?\n/g, "\n"));
  setTimeout(() => post("I" + active.id + "\n\r"), 60);
  $("#rt").value = "";
  toggleRich();
}
// The dictation of the system types into the box (Windows: Win+H, Mac: Dictation). Nothing is sent by itself.
function speak() {
  if (!active) return toast("Open a session first");
  if (!$("#rich").classList.contains("on")) toggleRich();
  $("#rt").focus();
  setTimeout(() => J({ t: "dictate" }), 60);
}
$("#rMic").onclick = speak;
$("#rClip").onclick = () => {
  if (active && active.machine) return attachFiles();
  if (active) J({ t: "pick", id: active.id, cwd: active.cwd, box: true });
};
$("#rs").onclick = sendRich;
$("#rc").onclick = toggleRich;
$("#rt").addEventListener("keydown", e => {
  if (e.key === "Enter" && Os.mod(e)) {
    e.preventDefault();
    sendRich();
  } else if (e.key === "Escape") {
    e.preventDefault();
    toggleRich();
  } else if (e.key === "g" && Os.mod(e)) {
    e.preventDefault();
    toggleRich();
  }
});

// files from the file manager, or rows of the explorer, become paths in the session
let dragN = 0;
const dropOn = v => $("#main").classList.toggle("drop", v);
const hasFiles = e =>
  e.dataTransfer && (e.dataTransfer.types.includes("Files") || e.dataTransfer.types.includes("text/plain"));
addEventListener("dragenter", e => {
  if (!hasFiles(e)) return;
  e.preventDefault();
  dragN++;
  dropOn(true);
});
addEventListener("dragover", e => {
  if (!hasFiles(e)) return;
  e.preventDefault();
  e.dataTransfer.dropEffect = "copy";
});
addEventListener("dragleave", e => {
  if (!hasFiles(e)) return;
  dragN = Math.max(0, dragN - 1);
  if (!dragN) dropOn(false);
});
addEventListener("drop", e => {
  e.preventDefault();
  dragN = 0;
  dropOn(false);
  if (!active || (window.ChatUI && ChatUI.isOpen())) return; // the session is hidden under the chat
  if (active.machine && e.dataTransfer.files.length)
    return toast("To copy files to a machine, drop them on its files in the file explorer");
  if (e.dataTransfer.files.length) host.postMessageWithAdditionalObjects("D" + active.id + "\n", e.dataTransfer.files);
  else {
    const t = e.dataTransfer.getData("text/plain");
    if (t) guardedPaste(active, t);
  }
  termFocus();
});
function attachFiles() {
  if (active && active.machine) return toast("To copy files to a machine, use Upload in the file explorer");
  if (active) J({ t: "pick", id: active.id, cwd: active.cwd });
}
$("#cAttach").onclick = attachFiles;
function pasteInto(t) {
  if (t) J({ t: "clip", id: t.id });
}
// A program without bracketed paste (cmd.exe, Windows PowerShell 5) runs every pasted line at once, also lines that a web page hid
// in the copied text. So the user sees them first. Control characters such as ESC are always dropped.
function guardedPaste(t, text) {
  if (!t || !text) return;
  text = pasteClean(text);
  if (!text) return;
  const br = !!(t.term.modes && t.term.modes.bracketedPasteMode);
  if (!needsPasteConfirm(text, br) || store.get("noConfirmPaste", false)) {
    t.term.paste(text);
    return;
  }
  askPaste(text, () => {
    if (tabs.includes(t) && !t.ended) {
      t.term.paste(text);
      termFocus(t);
    }
  });
}
function copy() {
  if (active.term.hasSelection()) {
    navigator.clipboard.writeText(active.term.getSelection());
    active.term.clearSelection();
  }
}
// The selection without what the screen added to it (copy-clean.js). Normal copy stays as it is.
function copyClean(paragraph) {
  const t = active;
  if (!t || !t.term.hasSelection()) return toast("Select text in the terminal first");
  let text = t.term.getSelection();
  // a selection that begins behind the indent of its first line: that indent is part of the line
  const at = t.term.getSelectionPosition(),
    line = at && at.start.x > 0 && t.term.buffer.active.getLine(at.start.y);
  if (line) {
    const before = line.translateToString(false, 0, at.start.x);
    if (!before.trim()) text = before + text;
  }
  const agent = t.kind === "shell" ? "" : t.kind,
    out = CopyClean[paragraph ? "paragraph" : "clean"](text, agent);
  if (!out) return toast("The selection holds no text");
  navigator.clipboard.writeText(out);
  t.term.clearSelection();
  toast(paragraph ? "Copied as one paragraph" : "Copied clean", "ok");
}
// Shift+right-click in a terminal with a selection. A plain right-click still copies.
function selectionMenu(e, t) {
  const m = $("#menu");
  m.textContent = "";
  m.style.bottom = "";
  for (const [label, fn] of [
    ["Copy", copy],
    ["Copy clean", () => copyClean(false)],
    ["Copy as one paragraph", () => copyClean(true)],
  ]) {
    const d = document.createElement("div");
    d.textContent = label;
    d.onclick = () => {
      m.classList.remove("on");
      if (active !== t) activate(t);
      fn();
      termFocus(t);
    };
    m.appendChild(d);
  }
  m.classList.add("on");
  m.style.left = Math.min(e.clientX, innerWidth - m.offsetWidth - 4) + "px";
  m.style.top = Math.max(4, Math.min(e.clientY, innerHeight - m.offsetHeight - 4)) + "px";
}
