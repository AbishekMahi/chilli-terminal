/* Quick notes, the small part that is always loaded: the shortcut, the button in the title bar and the palette entries. The notes
   (notes.js, notes.css) load when they are opened for the first time. */
(function () {
  "use strict";
  const NK = { notes: "ctrl+n" }; // the tests read this map
  if (!("notes" in DEFAULTS.keys)) DEFAULTS.keys.notes = NK.notes;
  if (CFG.keys && !("notes" in CFG.keys)) CFG.keys.notes = NK.notes;
  Os.fixKeys(DEFAULTS.keys, CFG.keys);
  let ready = null;
  const withNotes = () =>
    (ready ||= loadScript("notes.js")
      .then(() => window.Notes)
      .catch(e => {
        ready = null;
        toast("Notes could not load. Close Chilli's window and open it again. Your notes are safe.", "err");
        throw e;
      }));
  const go = f =>
    withNotes()
      .then(f)
      .catch(() => {}); // already said in withNotes
  $("#bNote").onclick = () => go(n => n.toggle());

  const run0 = window.run;
  window.run = function (a) {
    if (a === "notes") return void go(n => n.toggle());
    // the note has the keyboard: its panel closes, not the session behind it
    if (a === "closeTab" && window.Notes && Notes.hasFocus()) return Notes.close();
    return run0.apply(this, arguments);
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({ label: "Quick notes", hint: CFG.keys.notes || "", fn: () => go(n => n.open()) });
    L.push({ label: "Quick notes: archived notes", hint: "", fn: () => go(n => n.open(true)) });
    return L;
  };
  const tips0 = window.setTips;
  window.setTips = function () {
    tips0.apply(this, arguments);
    $("#bNote").title = "Quick notes" + (CFG.keys.notes ? "  (" + keyName(CFG.keys.notes) + ")" : "");
  };
  setTips();
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "noteAdded") toast("A note was added from session " + o.session);
    if (o && /^note/.test(o.t) && (o.t === "noteAdded" || window.Notes)) return void (window.Notes && Notes.message(o));
    return route0.apply(this, arguments);
  };
  // text that was typed just before the window ended
  if (Object.keys(store.get("noteDrafts", {}) || {}).length) go(n => n.sendDrafts());
})();
