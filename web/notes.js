/* Quick notes: a panel of sticky notes above everything. Each text is kept in the page until the window says that it is on the
   disk (app/NotesHost.cs). A deleted note moves to "Deleted" and can be brought back: its file stays ("archived"),
   until the user deletes it there for good. */
(function () {
  "use strict";
  const COLORS = ["", "pink", "green", "blue", "plain"],
    COLOR_NAMES = ["yellow", "pink", "green", "blue", "plain"],
    SAVE_MS = 300, // only for very long notes
    LONG = 20000,
    AGAIN_MS = 5000,
    SHOWN = 40;
  const css = document.createElement("link");
  css.rel = "stylesheet";
  css.href = "notes.css";
  document.head.appendChild(css);

  let notes = [], // {id, text, color, made, archived, fresh}
    drafts = store.get("noteDrafts", {}) || {}, // id: what the disk does not have yet
    max = 100000,
    hidden = 0,
    archive = false,
    notErased = [],
    shown = SHOWN,
    words = "",
    group = null, // the one that is shown, null = all
    loaded = false,
    focusNew = false,
    turn = 0,
    timer = 0,
    again = 0,
    panel = null,
    ui = {};
  const cards = new Map(); // id: {box, area, state, old}

  const el = (tag, cls, text) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text) e.textContent = text;
    return e;
  };
  const button = (icon, label, fn) => {
    const b = el("button", "ib");
    b.innerHTML = svg(icon);
    b.title = label;
    b.setAttribute("aria-label", label);
    b.onclick = fn;
    return b;
  };
  function newId() {
    const h = [...crypto.getRandomValues(new Uint8Array(16))].map(b => b.toString(16).padStart(2, "0")).join("");
    return [h.slice(0, 8), h.slice(8, 12), h.slice(12, 16), h.slice(16, 20), h.slice(20)].join("-");
  }
  const when = ms =>
    new Date(ms).toLocaleString([], { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" });

  // ---------------- saving ----------------
  // half a character, from a strange paste, could not be sent to the window
  const whole = text => new TextDecoder("utf-8", { ignoreBOM: true }).decode(new TextEncoder().encode(text));
  function changed(n, now) {
    if (n.going || (n.fresh && !n.text)) return;
    n.fresh = false;
    if (cards.has(n.id)) cards.get(n.id).del.hidden = false;
    drafts[n.id] = { ...pick(n), turn: ++turn };
    store.set("noteDrafts", drafts);
    say(n.id, "Saving…");
    // at once: the last letters must be on the disk when the window closes right after them
    if (now || n.text.length < LONG) return sendDrafts();
    if (!timer) timer = setTimeout(sendDrafts, SAVE_MS);
  }
  function eraseForGood(list, all) {
    const many = all || list.length > 1;
    const text =
      (many ? "The notes and their earlier versions are" : "The note and its earlier versions are") +
      " removed from the disk. Nothing can bring them back.";
    const go = () => {
      for (const n of list) n.going = true; // a text that is still on its way must not make it again
      sendDrafts();
      // nor may the next start send it again
      for (const n of list) delete drafts[n.id];
      store.set("noteDrafts", drafts);
      for (const n of list) J({ t: "notes", op: "erase", id: n.id });
    };
    choose(
      many ? "Delete everything in the bin (" + list.length + ") forever?" : "Delete this note forever?",
      text,
      [
        ["Keep", ""],
        ["Delete forever", "danger", go],
      ],
      true,
    );
  }
  function sendDrafts() {
    clearTimeout(timer);
    timer = 0;
    for (const id in drafts) {
      const d = drafts[id];
      if (d.sent) continue;
      d.sent = true;
      d.turn = d.turn || ++turn;
      J({ t: "notes", op: "save", id, ...pick(d), text: whole(d.text), group: whole(d.group || ""), turn: d.turn });
    }
  }
  function saved(o) {
    const d = drafts[o.id];
    if (!d || d.turn !== o.turn) return; // a newer text is on its way
    if (o.ok) {
      delete drafts[o.id];
      store.set("noteDrafts", drafts);
      return say(o.id, "Saved");
    }
    d.sent = false;
    say(o.id, "Not on the disk yet. Chilli keeps the text and tries again.", true);
    if (!again)
      again = setTimeout(() => {
        again = 0;
        sendDrafts();
      }, AGAIN_MS);
  }
  function say(id, text, bad) {
    const c = cards.get(id);
    if (!c) return;
    c.state.textContent = text;
    c.state.classList.toggle("bad", !!bad);
  }

  // ---------------- the panel ----------------
  function build() {
    panel = el("div");
    panel.id = "notes";
    panel.setAttribute("role", "dialog");
    panel.setAttribute("aria-label", "Quick notes");
    const head = el("div", "hd");
    ui.title = el("b", "", "Notes");
    ui.add = button("plus", "New note", () => {
      archive = false;
      words = ui.find.value = "";
      fresh();
      draw();
    });
    ui.side = el("button", "lk");
    ui.side.title = "Switch between your notes and the deleted ones";
    ui.side.onclick = () => {
      archive = !archive;
      shown = SHOWN;
      draw();
    };
    head.append(ui.title, ui.side, ui.add, button("close", "Close (the notes stay)", close));
    drag(head);
    ui.find = el("input", "fi");
    ui.find.placeholder = "Find in notes";
    ui.find.setAttribute("aria-label", "Find in notes");
    ui.find.spellcheck = false;
    ui.find.oninput = () => {
      words = ui.find.value.trim().toLowerCase();
      shown = SHOWN;
      draw();
    };
    ui.groups = el("div", "ng");
    ui.groups.setAttribute("role", "group");
    ui.groups.setAttribute("aria-label", "Groups");
    ui.names = el("datalist");
    ui.names.id = "note-groups";
    ui.list = el("div", "ls");
    ui.foot = el("div", "ft");
    ui.info = el("span");
    const folder = el("button", "lk", Os.mac ? "Show in Finder" : "Show in Explorer");
    folder.title = "Your notes are files. This opens their folder, to copy or back them up";
    folder.onclick = () => J({ t: "notes", op: "folder" });
    ui.empty = el("button", "lk", "Empty bin");
    ui.empty.title = "Delete all notes in the bin forever";
    ui.empty.onclick = () =>
      eraseForGood(
        notes.filter(n => n.archived),
        true,
      );
    ui.foot.append(ui.info, ui.empty, folder);
    panel.append(head, ui.find, ui.groups, ui.list, ui.foot, ui.names);
    panel.addEventListener("keydown", e => {
      if (e.key !== "Escape" || e.isComposing) return;
      e.preventDefault();
      e.stopPropagation();
      close();
    });
  }
  // the empty note on top
  function fresh() {
    focusNew = true;
    const old = notes.find(n => n.fresh);
    if (old) old.group = group || "";
    else notes.unshift({ id: newId(), made: Date.now(), ...pick({ text: "", color: "", group }), fresh: true });
  }
  const groupsOf = list => [...new Set(list.map(n => n.group).filter(Boolean))].sort((a, b) => a.localeCompare(b));
  function drawGroups() {
    const names = groupsOf(notes.filter(n => n.archived === archive));
    if (group && !names.includes(group)) group = null;
    ui.groups.hidden = !names.length;
    ui.groups.textContent = "";
    for (const name of [null, ...names]) {
      const b = el("button", "np", name || "All");
      b.title = name ? "Show only " + name : "Show all notes";
      b.setAttribute("aria-pressed", String(name === group));
      b.onclick = () => {
        group = name;
        shown = SHOWN;
        const blank = notes.find(n => n.fresh);
        if (blank) blank.group = group || ""; // what is written now belongs to the group on the screen
        draw();
      };
      ui.groups.append(b);
    }
    ui.names.textContent = "";
    for (const name of groupsOf(notes)) {
      const o = el("option");
      o.value = name;
      ui.names.append(o);
    }
  }
  // an empty note has room to write, the others are as high as their text
  function grow(area) {
    area.style.height = "auto";
    area.style.height = Math.min(400, Math.max(area.value ? 0 : 96, area.scrollHeight)) + "px";
  }
  function card(n) {
    const box = el("div", "nt"),
      area = Object.assign(el("textarea"), { rows: 1 }),
      bar = el("div", "nb"),
      state = el("span", "sy", n.fresh ? "" : when(n.made)),
      old = el("div", "ol");
    const paint = () => (box.dataset.c = n.color);
    paint();
    area.value = n.text;
    area.maxLength = max;
    area.placeholder = "Write a note…";
    area.setAttribute("aria-label", "Note");
    area.oninput = () => {
      n.text = area.value;
      grow(area);
      changed(n);
      if (n.text.length >= max) say(n.id, "This note is full. Start a new one.", true);
    };
    area.onblur = sendDrafts;
    const color = button("dot", "Change the color, now " + COLOR_NAMES[Math.max(0, COLORS.indexOf(n.color))], () => {
      n.color = COLORS[(COLORS.indexOf(n.color) + 1) % COLORS.length];
      color.title = "Change the color, now " + COLOR_NAMES[COLORS.indexOf(n.color)];
      color.setAttribute("aria-label", color.title);
      paint();
      changed(n, true);
    });
    old.hidden = true;
    const field = el("input", "gi");
    field.hidden = true;
    field.maxLength = 40;
    field.placeholder = "Group, for example Work";
    field.setAttribute("aria-label", "Group of this note");
    field.setAttribute("list", "note-groups");
    field.value = n.group;
    const put = () => {
      const name = field.value.replace(/[\u0000-\u001f\u007f-\u009f]/g, "").trim();
      field.hidden = true;
      if (name !== n.group) {
        n.group = name;
        if (group && name !== group) group = name || null; // the note stays on the screen
        changed(n, true);
      }
      draw();
    };
    field.onkeydown = e => {
      if (e.isComposing || (e.key !== "Enter" && e.key !== "Escape")) return;
      e.preventDefault();
      e.stopPropagation();
      if (e.key === "Escape") field.value = n.group;
      put();
    };
    field.onblur = put;
    const label = el("button", "lk gl", n.group);
    label.title = n.group ? "Group: " + n.group + ". Click to change it" : "Change the group";
    label.hidden = !n.group;
    const edit = () => {
      field.hidden = false;
      field.focus();
      field.select();
    };
    label.onclick = edit;
    const c = { box, area, state, old };
    const pin = button("pin", n.pinned ? "Unpin" : "Pin to the top", () => {
      n.pinned = !n.pinned;
      changed(n, true);
      draw();
    });
    pin.setAttribute("aria-pressed", String(n.pinned));
    pin.classList.add("pn");
    const del = button(
      n.archived ? "undo" : "trash",
      n.archived ? "Bring back" : "Delete (you can bring it back)",
      () => {
        n.archived = !n.archived;
        changed(n, true);
        draw();
      },
    );
    del.classList.add("dl");
    const erase = button("trash", "Delete forever", () => eraseForGood([n]));
    erase.classList.add("dl");
    erase.hidden = !n.archived;
    del.hidden = !!n.fresh; // nothing to delete yet
    c.del = del;
    const acts = el("div", "ac");
    bar.append(state, label, acts);
    acts.append(
      color,
      button("folder", "Group", edit),
      button("copy", "Copy the text", () =>
        navigator.clipboard.writeText(n.text).then(
          () => say(n.id, "Copied"),
          () => say(n.id, "Could not copy. Select the text and copy it.", true),
        ),
      ),
      button("clock", "Earlier versions", () => {
        old.hidden = !old.hidden;
        if (old.hidden) return;
        old.textContent = "Loading…";
        sendDrafts();
        J({ t: "notes", op: "versions", id: n.id });
      }),
      pin,
      del,
      erase,
    );
    box.append(area, field, bar, old);
    cards.set(n.id, c);
    return c;
  }
  function draw() {
    if (!panel) return;
    drawGroups();
    const all = notes.filter(
        n =>
          n.archived === archive &&
          (n.fresh ||
            ((!group || n.group === group) && (!words || (n.text + "\n" + n.group).toLowerCase().includes(words)))),
      ),
      put = notes.filter(n => n.archived).length;
    // someone writes: the same note has the keyboard again afterwards
    const at = [...cards].find(([, c]) => c.area === document.activeElement),
      caret = at && [at[1].area.selectionStart, at[1].area.selectionEnd];
    // a field that goes away must not take this for the end of writing
    for (const f of ui.list.querySelectorAll(".gi")) f.onblur = null;
    cards.clear();
    ui.list.textContent = "";
    // the empty one first, then the pinned ones; the rest keeps its place
    all.sort((a, b) => !!b.fresh - !!a.fresh || !!b.pinned - !!a.pinned);
    ui.title.textContent = archive ? "Deleted notes" : "Notes";
    ui.side.textContent = archive ? "Back to notes" : "Deleted (" + put + ")";
    ui.side.hidden = !archive && !put;
    ui.find.hidden = notes.length < 4;
    for (const n of all.slice(0, shown)) ui.list.append(card(n).box);
    if (!all.length)
      ui.list.append(el("p", "no", !loaded ? "Loading…" : words ? "No note has these words." : "Nothing here."));
    if (all.length > shown) {
      const more = el("button", "lk", "Show " + Math.min(SHOWN, all.length - shown) + " more");
      more.onclick = () => {
        shown += SHOWN;
        draw();
      };
      ui.list.append(more);
    }
    ui.info.textContent = hidden
      ? hidden + (hidden === 1 ? " more note is" : " more notes are") + " only in the folder."
      : archive
        ? "You can bring these back."
        : "Deleted notes can be brought back.";
    ui.empty.hidden = !archive || !put;
    for (const c of cards.values()) grow(c.area);
    for (const id in drafts) say(id, "Saving…");
    if (at && cards.has(at[0])) {
      cards.get(at[0]).area.focus();
      cards.get(at[0]).area.setSelectionRange(...caret);
    } else if (focusNew && loaded) {
      focusNew = false;
      const first = all.find(n => n.fresh);
      if (first) cards.get(first.id).area.focus();
    }
  }
  function versions(o) {
    const c = cards.get(o.id),
      n = notes.find(x => x.id === o.id);
    if (!c || !n || c.old.hidden) return;
    c.old.textContent = "";
    if (!o.versions.length)
      c.old.append(el("p", "no", "No earlier version yet. Chilli keeps one when text is changed or removed."));
    for (const v of o.versions) {
      const row = el("div", "ov"),
        text = el("pre", "", v.text),
        back = el("button", "lk", "Bring back");
      back.onclick = () => {
        c.area.value = n.text = v.text;
        c.old.hidden = true;
        grow(c.area);
        changed(n, true);
      };
      row.append(el("time", "", when(v.at)), back, text);
      c.old.append(row);
    }
  }

  // ---------------- moving it ----------------
  function place() {
    const p = store.get("notesAt", null);
    if (!p || !panel) return;
    const r = panel.getBoundingClientRect();
    panel.style.right = "auto";
    panel.style.left = Math.max(8, Math.min(p.x, innerWidth - r.width - 8)) + "px";
    panel.style.top = Math.max(40, Math.min(p.y, innerHeight - 120)) + "px";
  }
  function drag(head) {
    head.addEventListener("pointerdown", e => {
      if (e.button || e.target.closest("button")) return;
      e.preventDefault();
      const r = panel.getBoundingClientRect(),
        dx = e.clientX - r.left,
        dy = e.clientY - r.top;
      head.setPointerCapture(e.pointerId);
      head.onpointermove = m => {
        store.set("notesAt", { x: m.clientX - dx, y: m.clientY - dy });
        place();
      };
      head.onpointerup = head.onpointercancel = () => (head.onpointermove = null);
    });
    head.addEventListener("dblclick", e => {
      if (e.target.closest("button")) return;
      store.set("notesAt", null);
      panel.style.left = panel.style.top = panel.style.right = "";
    });
  }

  const isOpen = () => !!panel && panel.isConnected;
  function open(archived) {
    if (!panel) build();
    archive = !!archived;
    if (!archive) fresh();
    if (!isOpen()) {
      document.body.append(panel);
      place();
      $("#bNote").classList.add("on");
      $("#bNote").setAttribute("aria-pressed", "true");
    }
    sendDrafts();
    J({ t: "notes", op: "list" });
    draw();
  }
  function close() {
    if (!isOpen()) return;
    sendDrafts();
    panel.remove();
    $("#bNote").classList.remove("on");
    $("#bNote").setAttribute("aria-pressed", "false");
    if (active) termFocus();
  }
  function message(o) {
    if (o.t === "noteSaved") saved(o);
    else if (o.t === "noteVersions") versions(o);
    else if (o.t === "noteAdded") {
      if (loaded && !notes.some(n => n.id === o.note.id)) {
        notes.splice(notes.some(n => n.fresh) ? 1 : 0, 0, o.note);
        // someone writes the name of a group: the list is drawn when that is done
        if (isOpen() && !document.activeElement.matches("#notes .gi")) draw();
      }
    } else if (o.t === "noteErased") {
      const n = notes.find(x => x.id === o.id);
      if (n) n.going = false;
      if (o.ok) {
        notes = notes.filter(x => x !== n);
        delete drafts[o.id];
        store.set("noteDrafts", drafts);
      } else {
        notErased.push(o.id);
        if (n) changed(n, true); // what was typed meanwhile
      }
      if (notes.some(x => x.going)) return true; // drawn once, after the last one
      if (!notes.some(x => x.archived)) archive = false;
      draw();
      for (const id of notErased.splice(0)) say(id, "Could not be deleted. Try again.", true);
    } else if (o.t === "notesTrouble") {
      loaded = true;
      if (panel)
        ui.info.textContent = "The notes could not be read from the disk. They are still there: look in their folder.";
    } else if (o.t === "notesAll") {
      max = o.max;
      hidden = o.hidden;
      const mine = new Map(notes.map(n => [n.id, n])),
        ids = new Set(o.notes.map(n => n.id)),
        first = !loaded;
      loaded = true;
      const next = o.notes.map(n => {
        const d = drafts[n.id]; // what is typed here is newer
        return { id: n.id, made: n.made, ...pick(d || n) };
      });
      // typed, but not on the disk yet
      for (const id in drafts)
        if (!ids.has(id)) next.unshift({ id, made: Date.now(), ...(mine.get(id) || {}), ...pick(drafts[id]) });
      const blank = notes.find(n => n.fresh);
      if (blank) next.unshift(blank);
      const same = !first && JSON.stringify(next) === JSON.stringify(notes);
      const typing = panel && panel.contains(document.activeElement) && document.activeElement.tagName === "TEXTAREA";
      if (same) focusNew && draw();
      // a list that arrives while someone writes must not take the text field away
      else if (first || !typing) {
        notes = next;
        draw();
      }
    } else return false;
    return true;
  }
  const pick = d => ({
    text: d.text,
    color: d.color,
    archived: !!d.archived,
    group: d.group || "",
    pinned: !!d.pinned,
  });

  addEventListener("resize", place);
  addEventListener("pagehide", sendDrafts);
  document.addEventListener("visibilitychange", () => document.hidden && sendDrafts());
  for (const id in drafts) delete drafts[id].sent; // the window that was to answer is gone
  for (const id in drafts) delete drafts[id].turn;
  window.Notes = {
    open,
    close,
    toggle: () => (isOpen() ? close() : open()),
    hasFocus: () => isOpen() && panel.contains(document.activeElement),
    message,
    sendDrafts,
  };
})();
